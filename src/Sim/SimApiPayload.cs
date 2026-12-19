using System.Buffers.Binary;

namespace Megablock.Sim;

public sealed record ApiSolveResponse(string? MapId, string MapName, int Year, CityPolicy Policy,
    double Population, double Homes, double Jobs, int BuiltBlocks, double MeanCommuteMin, double MeanCommuteKm,
    double MetroCarOwnership, double MeanRent, double MeanWelfare, double[] ModeShares, double HighwayVmtShare,
    double ArterialVmtShare, double LocalVmtShare, double SolveMs, ApiExitCounts ExitCounts,
    ApiStationCounts StationCounts, ApiNetworkDto Network, ApiZoneDto[] Zones, ApiBlockGridsDto BlockGrids,
    ApiPumaValidation? PumaValidation);

public sealed record ApiZoneDto(int Id, double CenterXCells, double CenterYCells, int BlockCount,
    double Residents, double Homes, double Workers, double Jobs, double Commercial, double Services,
    double Office, double Industrial, double Rent, double Wage, double Occupancy, double WorkersPerHome,
    double WorkersHoused, double JobsFilled, double JobAccess, double CarOwnership, double CarAccessGain,
    double CommuteMin, double[] ModeShares, double ShopMin, double ShopAccess, double Footfall,
    double FreightAccess, double AirportAccess, double Desirability, double CoastBonus, double HillBonus,
    double GreeneryBonus, double IndPenalty, double HwyPenalty, DevDecision DevDecision);

public sealed record ApiBlockGridsDto(string ZoneIndexBase64, string PollutionPctBase64, string DesirabilityBase64,
    string FarmlandBase64, string ZoningTierBase64, string ElevationBase64);
public sealed record ApiExitCounts(int Total, int Cap1800, int Cap3600);
public sealed record ApiStationCounts(int Commuter, int Light, int Subway, int Freight, int Depots);
public sealed record ApiNetworkDto(ApiRoad[] Highways, ApiRoad[] Arterials, ApiRail[] Rail,
    HighwayExit[] AutoExits, IReadOnlyList<RailStation> Stations, CityGateway[] Gateways);
public sealed record ApiRoad(double X0, double Y0, double X1, double Y1, double PeakFlow,
    double CapacityPerHour, double Vc, double SpeedKmh);
public sealed record ApiRail(int X0, int Y0, int X1, int Y1, RailMode Mode, int LineCount);

public sealed partial class SimApiEngine
{
    private ApiSolveResponse Payload(CityDocument city, CitySimulationResult sim, MapSlot? slot, bool validate = false)
    {
        var network = Network(city, sim);
        var exits = network.AutoExits;
        int Stations(RailMode mode) => sim.Stations.Count(s => s.Mode == mode);
        var zones = sim.Zones.Select(z => ZoneMetrics(sim, z)).ToArray();
        var totals = city.SourceTotals();
        return new(slot?.Id, slot?.Name ?? "city.json", city.Year, city.Policy,
            totals.Residents, totals.Homes, totals.Jobs, city.Placements.Count(p => p.Source is { Homes: > 0 } or { Jobs: > 0 }),
            sim.MeanCommuteMin, sim.MeanCommuteKm, sim.MetroCarOwnership, sim.MeanRent, sim.Housing.MeanWelfare,
            sim.ModeShares, sim.HighwayVmtShare, sim.ArterialVmtShare, sim.LocalVmtShare, sim.SolveMs,
            new(exits.Length, exits.Count(e => e.Ramps?.Entry == 1800), exits.Count(e => e.Ramps?.Entry == 3600)),
            new(Stations(RailMode.CommuterRail), Stations(RailMode.LightRail), Stations(RailMode.Subway),
                Stations(RailMode.FreightRail), city.Gateways.Count(g => g.Kind == CityGatewayKind.RailDepot)),
            network, zones, Grids(city, sim), validate ? PumaValidation.Compute(_dataDir, sim, zones) : null);
    }

    private static ApiZoneDto ZoneMetrics(CitySimulationResult sim, Zone z)
    {
        int i = z.Id;
        var h = sim.Housing;
        var mm = sim.MultiMode;
        var n = sim.Nuisance;
        var shop = sim.Shopping;
        var members = z.MemberBlocks.Select(k => sim.Graph.Blocks[k]);
        // Use the same OD weights and unavailable-mode filter as MultiMode.SummarizeModes.
        var shares = new double[MultiMode.ModeCount];
        double minutes = 0, trips = 0;
        for (int d = 0; d < sim.Zones.Length; d++)
        {
            int k = i * sim.Zones.Length + d;
            if (h.CommuteOd[k] <= 0) continue;
            for (int m = 0; m < shares.Length; m++)
            {
                double share = mm.ModeShares[m][k], time = mm.ModeDoorMin[m][k];
                if (share <= 1e-6 || !double.IsFinite(time)) continue;
                double weight = h.CommuteOd[k] * share;
                shares[m] += weight;
                trips += weight;
                minutes += weight * time;
            }
        }
        if (trips > 0) for (int m = 0; m < shares.Length; m++) shares[m] /= trips;
        return new(i, z.CenterXCells, z.CenterYCells, z.BlockCount, z.Residents, members.Sum(b => b.Homes),
            z.Workers, z.Jobs, z.Commercial, z.Services, members.Sum(b => b.Office), members.Sum(b => b.Industrial),
            h.Rent[i], h.Wage[i], h.Occupancy[i], h.WorkersPerHome[i], h.WorkersHoused[i], h.JobsFilled[i],
            h.JobAccess[i], mm.CarOwnership[i], mm.CarAccessGain[i], trips > 0 ? minutes / trips : 0, shares,
            shop.ZoneShopMin[i], shop.ShopAccess[i], shop.Footfall[i], sim.Freight.FreightAccess[i],
            sim.Freight.AirportAccess[i], n.ZoneDesirability[i], n.ZoneCoastBonus[i], n.ZoneHillBonus[i],
            n.ZoneGreeneryBonus[i], n.ZoneIndPenalty[i], n.ZoneHwyPenalty[i], sim.ZoneDecisions![i]);
    }

    // Directed links. All network coordinates are editor cells.
    private static ApiNetworkDto Network(CityDocument city, CitySimulationResult sim)
    {
        var g = sim.Graph;
        var highways = new List<ApiRoad>();
        var arterials = new List<ApiRoad>();
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] is not (EdgeLayer.Highway or EdgeLayer.MajorArterial)) continue;
            int a = g.From[e], b = g.To[e];
            double flow = sim.Assignment.EdgeFlow[e], capacity = g.CapacityPerHour[e], sec = sim.Assignment.EdgeTimeSec[e];
            var links = g.Layer[e] == EdgeLayer.Highway ? highways : arterials;
            links.Add(new(g.NodeX[a], g.NodeY[a], g.NodeX[b], g.NodeY[b], flow, capacity,
                capacity > 0 ? flow / capacity : 0, sec > 0 ? 3.6 * g.LengthMeters[e] / sec : 0));
        }
        var rail = city.Infrastructure.Links().Where(l => l.Kind == InfrastructureKind.Railway).Select(l =>
        {
            var spec = RailSpec.Normalize(l.Rail);
            return new ApiRail(l.X0, l.Y0, l.X1, l.Y1, spec.Mode, spec.LineCount);
        }).ToArray();
        var plan = HighwayPlan.Capture(city, MapParcels.CaptureParcels(city));
        return new(highways.ToArray(), arterials.ToArray(), rail, plan.Exits.ToArray(), sim.Stations, [.. city.Gateways]);
    }

    private ApiBlockGridsDto Grids(CityDocument city, CitySimulationResult sim)
    {
        const int area = NuisanceModel.Area, side = NuisanceModel.Side, size = EditorConstants.BlockCells;
        static byte Pack(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        static byte Tier(BlockZoning z) => z.AllowedUses.HasFlag(BlockUses.Park) ? (byte)7 : (byte)z.MaxResidential;
        var zones = new byte[area * 2];
        var pollution = new byte[area];
        var desirability = new byte[area];
        var fields = new byte[area];
        var tiers = new byte[area];
        var elevation = new byte[area];
        Array.Fill(zones, byte.MaxValue);
        Array.Fill(tiers, byte.MaxValue);
        foreach (var b in sim.Graph.Blocks)
        {
            // Growth also evaluates vacant frontier lots. They are not built blocks.
            if (b.NodeId < 0 || (b.Homes <= 0 && b.Jobs <= 0 && b.Residents <= 0)) continue;
            BinaryPrimitives.WriteUInt16LittleEndian(zones.AsSpan(2 * (b.By * side + b.Bx)), checked((ushort)b.NodeId));
        }
        foreach (var (key, z) in city.LandZoning) tiers[key.By * side + key.Bx] = Tier(z);
        foreach (var p in city.Placements)
            if (p.Zoning is { } z) tiers[p.Y / size * side + p.X / size] = Tier(z);
        var remaining = FarmlandMap.RemainingKm2(city, _rivers);
        for (int i = 0; i < area; i++)
        {
            pollution[i] = Pack(sim.Nuisance.BlockTotalNuisance[i] * 1000);
            desirability[i] = Pack((sim.Nuisance.BlockDesirability[i] - 0.50) / 1.15 * 255);
            fields[i] = Pack(remaining[i] / NuisanceModel.BlockAreaKm2 * 255);
            int x = i % side * size + size / 2, y = i / side * size + size / 2;
            if (city.HalfBlockAltitudes is { } alt && alt.TryAt(x / alt.Step, y / alt.Step, out float meters) && meters > 0.5)
                elevation[i] = (byte)Math.Clamp(1 + Math.Round(meters / 8.0), 1, 255);
        }
        return new(Convert.ToBase64String(zones), Convert.ToBase64String(pollution), Convert.ToBase64String(desirability),
            Convert.ToBase64String(fields), Convert.ToBase64String(tiers), Convert.ToBase64String(elevation));
    }
}
