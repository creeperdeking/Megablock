using Megablock.Sim;
using Color = System.Drawing.Color;

namespace Megablock;

public enum SimOverlayKind
{
    None, TrafficVc, FlowDiff, Rent, CarOwnership, TransitShare, RailShare, WalkBikeShare,
    CommuteTime, JobAccess, FreightAccess, CommuteOrigins, CommuteDestinations, RentDiff, CarOwnDiff,
    PollutionNoise, Desirability
}

public sealed record SimZoneStats(int Id, int Blocks, double Residents, double Homes, double Jobs,
    double CommuteMin, double Rent, double Wage, double CarOwnership, double TransitShare,
    double RailShare, double WalkBikeShare, double JobAccess, double FreightAccess, double AirportAccess,
    double Desirability, double Coast, double Greenery, double IndustryNuisance, double HighwayNuisance, double HillBonus = 0);

public sealed record SimLegend(string Title, (Color Color, string Label)[] Swatches);

public sealed record SimRaster(byte[] Indices, SimLegend Legend)
{
    // Zero is transparent. The renderer uses the indexed representation (64 KiB).
    public byte[] ToRgba()
    {
        var rgba = new byte[Indices.Length * 4];
        for (int i = 0; i < Indices.Length; i++)
        {
            if (Indices[i] == 0) continue;
            var c = Legend.Swatches[Indices[i] - 1].Color;
            rgba[4 * i] = c.R;
            rgba[4 * i + 1] = c.G;
            rgba[4 * i + 2] = c.B;
            rgba[4 * i + 3] = c.A;
        }
        return rgba;
    }
}

public readonly record struct SimEdge(double X0, double Y0, double X1, double Y1, EdgeLayer Layer);
public readonly record struct SimLine(SimEdge Edge, Color Color, float Width);

/// <summary>One read-only view of a solve. No Godot resources or camera state.</summary>
public sealed class SimulationOverlay
{
    public const int Size = EditorConstants.MapBlocks;
    public CitySimulationResult Result { get; }
    public SimZoneStats[] Zones { get; }
    public int[] BlockZones { get; } = new int[Size * Size];
    public int BusiestZone => Zones.MaxBy(z => z.Jobs)!.Id;

    public static bool NeedsBaseline(SimOverlayKind kind) =>
        kind is SimOverlayKind.RentDiff or SimOverlayKind.CarOwnDiff or SimOverlayKind.FlowDiff;

    public static bool NeedsZone(SimOverlayKind kind) =>
        kind is SimOverlayKind.CommuteOrigins or SimOverlayKind.CommuteDestinations;

    public SimulationOverlay(CitySimulationResult result)
    {
        Result = result;
        Array.Fill(BlockZones, -1);
        int n = result.Zones.Length;
        Zones = new SimZoneStats[n];
        var mm = result.MultiMode;
        var h = result.Housing;
        var env = result.Nuisance;
        foreach (var zone in result.Zones)
        {
            int i = zone.Id;
            double homes = 0, workers = 0, minutes = 0, transit = 0, rail = 0, active = 0;
            foreach (int b in zone.MemberBlocks)
            {
                var block = result.Graph.Blocks[b];
                BlockZones[block.By * Size + block.Bx] = i;
                homes += block.Homes;
            }
            for (int k = i * n; k < (i + 1) * n; k++)
            {
                double trips = h.CommuteOd[k];
                if (trips <= 0) continue;
                for (int m = 0; m < MultiMode.ModeCount; m++)
                {
                    double share = mm.ModeShares[m][k];
                    if (share <= 1e-6 || !double.IsFinite(mm.ModeDoorMin[m][k])) continue;
                    double count = trips * share;
                    workers += count;
                    minutes += count * mm.ModeDoorMin[m][k];
                    switch ((TravelMode)m)
                    {
                        case TravelMode.CommuterRail or TravelMode.UrbanRail:
                            rail += count;
                            transit += count;
                            break;
                        case TravelMode.Bus: transit += count; break;
                        case TravelMode.Walk or TravelMode.Bike: active += count; break;
                    }
                }
            }
            double mean = workers > 0 ? 1 / workers : 0;
            Zones[i] = new(i, zone.BlockCount, zone.Residents, homes, zone.Jobs, minutes * mean,
                h.Rent[i], h.Wage[i], 100 * mm.CarOwnership[i], transit * mean * 100,
                rail * mean * 100, active * mean * 100, h.JobAccess[i],
                result.Freight.FreightAccess[i], result.Freight.AirportAccess[i],
                env.ZoneDesirability[i], 100 * env.ZoneCoastBonus[i], 100 * env.ZoneGreeneryBonus[i],
                100 * env.ZoneIndPenalty[i], 100 * env.ZoneHwyPenalty[i], 100 * env.ZoneHillBonus[i]);
        }
    }

    public int ZoneAt(int x, int y) =>
        (uint)x < Size && (uint)y < Size ? BlockZones[y * Size + x] : -1;

    // Compare the current footprint. Sum source counts by block, average indices over
    // overlapping blocks, and exclude places where no baseline observation exists.
    public SimZoneStats? PreviousStats(int zone, SimulationOverlay baseline)
    {
        int count = 0;
        double residents = 0, jobs = 0, homes = 0, minutes = 0, rent = 0, wage = 0, car = 0,
            transit = 0, rail = 0, active = 0, access = 0, freight = 0, airport = 0;
        foreach (int b in Result.Zones[zone].MemberBlocks)
        {
            var block = Result.Graph.Blocks[b];
            int old = baseline.ZoneAt(block.Bx, block.By);
            if (old < 0) continue;
            var graph = baseline.Result.Graph;
            var source = graph.Blocks[graph.GridToBlock[block.Bx, block.By]];
            var z = baseline.Zones[old];
            count++;
            residents += source.Residents;
            homes += source.Homes;
            jobs += source.Jobs;
            minutes += z.CommuteMin;
            rent += z.Rent;
            wage += z.Wage;
            car += z.CarOwnership;
            transit += z.TransitShare;
            rail += z.RailShare;
            active += z.WalkBikeShare;
            access += z.JobAccess;
            freight += z.FreightAccess;
            airport += z.AirportAccess;
        }
        if (count == 0) return null;
        // Reweight the previous block values over the same footprint, even if the zones changed.
        var env = baseline.Result.Nuisance;
        double desirability = 0, coast = 0, green = 0, hill = 0, industry = 0, highway = 0;
        foreach (int b in Result.Zones[zone].MemberBlocks)
        {
            var block = Result.Graph.Blocks[b];
            int i = block.By * Size + block.Bx;
            if (baseline.BlockZones[i] < 0) continue;
            var graph = baseline.Result.Graph;
            double w = homes > 1 ? graph.Blocks[graph.GridToBlock[block.Bx, block.By]].Homes / homes : 1.0 / count;
            desirability += w * env.BlockDesirability[i];
            coast += w * env.BlockCoastBonus[i];
            green += w * env.BlockGreeneryBonus[i];
            hill += w * env.BlockHillBonus[i];
            industry += w * env.BlockIndPenalty[i];
            highway += w * env.BlockHwyPenalty[i];
        }
        return new(zone, count, residents, homes, jobs, minutes / count,
            rent / count, wage / count, car / count, transit / count, rail / count, active / count,
            access / count, freight / count, airport / count, desirability, 100 * coast, 100 * green,
            100 * industry, 100 * highway, 100 * hill);
    }

    private static Color Rgb(int rgb) => Color.FromArgb(unchecked((int)0xff000000) | rgb);
    private static readonly int[] Blues = [0xe3f2fd, 0x9ecae1, 0x4292c6, 0x2171b5, 0x08306b];
    private static readonly int[] Difference = [0x2166ac, 0x92c5de, 0xf7f7f7, 0xf4a582, 0xb2182b];

    private sealed record Scale(string Title, double[] Cuts, int[] Palette)
    {
        public byte Index(double value)
        {
            int i = 0;
            while (i < Cuts.Length && value >= Cuts[i]) i++;
            return (byte)(i + 1);
        }

        public SimLegend Legend()
        {
            string Label(int i) => i == 0 ? $"< {Cuts[0]:0.##}" :
                i == Cuts.Length ? $"≥ {Cuts[^1]:0.##}" : $"{Cuts[i-1]:0.##} – {Cuts[i]:0.##}";
            return new(Title, Palette.Select((c, i) => (Rgb(c), Label(i))).ToArray());
        }
    }

    public SimRaster Raster(SimOverlayKind kind, int selected = -1, SimulationOverlay? baseline = null)
    {
        if (NeedsBaseline(kind)) ArgumentNullException.ThrowIfNull(baseline);
        if (NeedsZone(kind) && (uint)selected >= Zones.Length) throw new ArgumentOutOfRangeException(nameof(selected));
        Scale scale = kind switch
        {
            SimOverlayKind.PollutionNoise => new("Pollution & noise · % penalty", [1, 3, 7, 12, 18],
                [0xf8f8ee, 0xffef99, 0xffbe38, 0xf57422, 0xd4284c, 0x810054]),
            SimOverlayKind.Desirability => new("Desirability · amenity index", [0.85, 0.95, 1.05, 1.15],
                [0xc94039, 0xff994f, 0xfff3d9, 0x83dfcf, 0x008a76]),
            SimOverlayKind.Rent => new("Rent · $/room/mo", [300, 400, 500, 650],
                [0xfff3ce, 0xffd166, 0xff9f1c, 0xed5527, 0xad1238]),
            SimOverlayKind.CarOwnership => new("Car ownership · %", [65, 80, 90, 95],
                [0x00796b, 0x74c9ad, 0xfff3af, 0xf7a65a, 0xb34320]),
            SimOverlayKind.TransitShare => new("Transit share · %", [2, 5, 10, 20], Blues),
            SimOverlayKind.RailShare => new("Rail share · %", [0.5, 1, 3, 8],
                [0xf2eeff, 0xc4b5fd, 0x9b75dc, 0x6844b9, 0x342276]),
            SimOverlayKind.WalkBikeShare => new("Walk + bike · %", [2, 5, 10, 20],
                [0xe5f5e0, 0xa1d99b, 0x58bd73, 0x23964c, 0x005a32]),
            SimOverlayKind.CommuteTime => new("Mean commute · min", [20, 25, 30, 40],
                [0x3288bd, 0x99d5d0, 0xfff5ac, 0xfdae61, 0xd53e4f]),
            SimOverlayKind.JobAccess => new("Job access · index (thousands)", [50, 150, 300, 600],
                [0xfff7bc, 0xfee391, 0xfec44f, 0xe99312, 0x994c00]),
            SimOverlayKind.FreightAccess => new("Freight access · index", [0.5, 0.9, 1.1, 1.5],
                [0x00695c, 0x52b9ad, 0xf4edc1, 0xffc04b, 0xde7900]),
            SimOverlayKind.CommuteOrigins => new($"Workers going to zone #{selected}", [1, 25, 100, 500], Blues),
            SimOverlayKind.CommuteDestinations => new($"Workers from zone #{selected}", [1, 25, 100, 500], Blues),
            SimOverlayKind.RentDiff => new("Rent change · $/room/mo", [-25, -1, 1, 25], Difference),
            SimOverlayKind.CarOwnDiff => new("Car ownership change · pp", [-3, -0.1, 0.1, 3], Difference),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var pixels = new byte[BlockZones.Length];
        for (int b = 0; b < pixels.Length; b++)
        {
            int i = BlockZones[b];
            if (i < 0) continue;
            var z = Zones[i];
            int old = baseline?.BlockZones[b] ?? -1;
            if (NeedsBaseline(kind) && old < 0) continue;
            double value = kind switch
            {
                SimOverlayKind.PollutionNoise => 100 * Result.Nuisance.BlockTotalNuisance[b],
                SimOverlayKind.Desirability => Result.Nuisance.BlockDesirability[b],
                SimOverlayKind.Rent => z.Rent,
                SimOverlayKind.CarOwnership => z.CarOwnership,
                SimOverlayKind.TransitShare => z.TransitShare,
                SimOverlayKind.RailShare => z.RailShare,
                SimOverlayKind.WalkBikeShare => z.WalkBikeShare,
                SimOverlayKind.CommuteTime => z.CommuteMin,
                SimOverlayKind.JobAccess => z.JobAccess / 1000,
                SimOverlayKind.FreightAccess => z.FreightAccess,
                SimOverlayKind.CommuteOrigins => Result.Housing.CommuteOd[i * Zones.Length + selected],
                SimOverlayKind.CommuteDestinations => Result.Housing.CommuteOd[selected * Zones.Length + i],
                SimOverlayKind.RentDiff => z.Rent - baseline!.Zones[old].Rent,
                SimOverlayKind.CarOwnDiff => z.CarOwnership - baseline!.Zones[old].CarOwnership,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            pixels[b] = scale.Index(value);
        }
        return new(pixels, scale.Legend());
    }

    private static readonly SimLegend Traffic = new("Peak traffic · v/c",
        [(Rgb(0x2f9e44), "< 0.60"), (Rgb(0xf08c00), "0.60 – 0.95"),
         (Rgb(0xe03131), "0.95 – 1.35"), (Rgb(0x862e9c), "> 1.35")]);
    private static readonly SimLegend FlowChange = new("Largest flow change · veh/h",
        [(Rgb(0x1864ab), "≤ −500"), (Rgb(0x74c0fc), "−500 to −1"), (Rgb(0x868e96), "Within ±1"),
         (Rgb(0xff922b), "+1 to +500"), (Rgb(0xe03116), "≥ +500")]);

    public static Color TrafficColor(double vc) =>
        Traffic.Swatches[vc < 0.6 ? 0 : vc < 0.95 ? 1 : vc <= 1.35 ? 2 : 3].Color;

    public (SimLine[] Lines, SimLegend Legend) Flows(SimulationOverlay? baseline)
    {
        var edges = new Dictionary<SimEdge, (double Flow, double Capacity)>();
        void Accumulate(CitySimulationResult result, int sign)
        {
            var g = result.Graph;
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (g.Layer[e] is not (EdgeLayer.Highway or EdgeLayer.MajorArterial)) continue;
                int a = g.From[e], b = g.To[e];
                var key = new SimEdge(g.NodeX[a], g.NodeY[a], g.NodeX[b], g.NodeY[b], g.Layer[e]);
                var (flow, capacity) = edges.GetValueOrDefault(key);
                edges[key] = (flow + sign * result.Assignment.EdgeFlow[e], capacity + g.CapacityPerHour[e]);
            }
        }
        Accumulate(Result, 1);
        if (baseline != null) Accumulate(baseline.Result, -1);
        // Compare directions only after summing parallel links and subtracting the baseline.
        var peaks = new Dictionary<SimEdge, (SimEdge Direction, double Value)>();
        foreach (var (edge, (flow, capacity)) in edges)
        {
            var corridor = (edge.X0, edge.Y0).CompareTo((edge.X1, edge.Y1)) <= 0 ? edge
                : new SimEdge(edge.X1, edge.Y1, edge.X0, edge.Y0, edge.Layer);
            double value = baseline == null ? flow / Math.Max(1, capacity) : flow;
            if (!peaks.TryGetValue(corridor, out var peak) || Math.Abs(value) > Math.Abs(peak.Value))
                peaks[corridor] = (edge, value);
        }
        var lines = new List<SimLine>(peaks.Count);
        foreach (var (edge, flow) in peaks.Values)
        {
            var color = baseline == null ? TrafficColor(flow) :
                FlowChange.Swatches[flow <= -500 ? 0 : flow <= -1 ? 1 : flow < 1 ? 2 : flow < 500 ? 3 : 4].Color;
            lines.Add(new(edge, color, edge.Layer == EdgeLayer.Highway ? 2.4f : 1.35f));
        }
        return (lines.OrderBy(l => l.Width).ToArray(), baseline == null ? Traffic : FlowChange);
    }
}
