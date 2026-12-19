using Megablock.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Megablock.Tests;

public class SimCoreParityTests(ITestOutputHelper output)
{
    private static Zone District(int id, double xCells, double residents = 0, double jobs = 0) =>
        new(id, id, id, xCells, 0, residents, residents / 2, jobs, 1, 400, [id]);

    [Fact]
    public void Highway_congests_then_closing_its_ramp_forces_a_surface_detour()
    {
        // 0 -> 1 -> 2 via ramp and highway, or 0 -> 2 on the surface.
        var graph = new UnifiedGraph(
            nodeX: [0, 100, 4000], nodeY: [0, 0, 0],
            head: [0, 2, 3, 3], from: [0, 0, 1], to: [1, 2, 2],
            lengthMeters: [300, 12000, 11700], freeFlowSec: [60, 1200, 420],
            capacityPerHour: [2000, 2000, 2000],
            layer: [EdgeLayer.Ramp, EdgeLayer.PorousSurface, EdgeLayer.Highway],
            blocks: [], gridToBlock: new int[0, 0]);
        Zone[] zones = [District(0, 0, residents: 4000), District(1, 4000, jobs: 2000) with { CentroidNode = 2 }];
        AssignmentResult Assign(double trips) =>
            TrafficAssignment.SolveFrankWolfe(graph, zones, [0, trips, 0, 0], new());

        var light = Assign(500);
        var peak = Assign(2000);
        Assert.Equal(2000, peak.EdgeFlow[2]);
        Assert.Equal(0, peak.EdgeFlow[1]);
        Assert.True(graph.FreeFlowSec[2] < light.EdgeTimeSec[2]);
        Assert.True(light.EdgeTimeSec[2] < peak.EdgeTimeSec[2]);

        graph.Closed[0] = true;
        var detour = Assign(2000);
        Assert.Equal(0, detour.EdgeFlow[0]);
        Assert.Equal(0, detour.EdgeFlow[2]);
        Assert.Equal(2000, detour.EdgeFlow[1]);
        Assert.True(detour.OdTimeSec[1] > peak.OdTimeSec[1]);

        graph.Closed[1] = true;
        var cut = Assign(2000);
        Assert.All(cut.EdgeFlow, flow => Assert.Equal(0, flow));
        Assert.True(double.IsPositiveInfinity(cut.OdTimeSec[1]));
    }

    [Fact]
    public void Urban_rail_gains_commuters_and_reduces_car_ownership_at_origin()
    {
        Zone[] zones = [District(0, 0, residents: 18000), District(1, 4000, jobs: 9000)];
        double[] seconds = [0, 1800, 1800, 0];
        double[] meters = [400, 12000, 12000, 400];
        var modes = new MultiModeParams();
        MultiModeResult Run(bool rail) => MultiMode.Compute(zones, seconds, meters, seconds, meters,
            rail ? [new RailLink(0, 1, 12000, modes.SubwaySpeedKmh, IsCommuter: false, IsSubway: true)] : [],
            [], [rail, rail], [false, false], new(), modes);

        var before = Run(false);
        var after = Run(true);
        Assert.Equal(0, before.ModeShares[(int)TravelMode.UrbanRail][1]);
        Assert.True(after.ModeShares[(int)TravelMode.UrbanRail][1] > 0);
        Assert.True(after.CarOwnership[0] < before.CarOwnership[0]);
    }

    [Fact]
    public void Freight_rail_diverts_heavy_trucks_between_gateways()
    {
        Zone[] zones = [District(0, 0), District(1, 30000), District(2, 15000, jobs: 5000)];
        List<FreightGateway> gateways = [new("Port", GatewayKind.Seaport, 0, 1),
            new("Border", GatewayKind.BorderPortal, 1, 1)];
        double[] seconds = [0, 5400, 2700, 5400, 0, 2700, 2700, 2700, 0];
        double[] meters = [0, 90000, 45000, 90000, 0, 45000, 45000, 45000, 0];
        FreightResult Run(List<FreightRailLink> links) => FreightModel.SolveDynamic(zones,
            ind: [0, 0, 5000], off: [0, 0, 0], comm: [0, 0, 0], seconds, meters,
            new NetworkParams().SurfaceSpeedKmh, gateways, links, new());

        var road = Run([]);
        Assert.All(road.FreightAccess, value => Assert.True(double.IsFinite(value)));
        Assert.True(road.HeavyTruckVehOd[2] > 0); // Port to industry
        Assert.True(road.HeavyTruckVehOd[1] > 0); // Port to border, no vans or airport cars
        Assert.True(road.TotalFreightPceOd[1] > 0);
        Assert.Equal(0, road.HeavyRailTrips);

        var rail = Run([new(0, 1, 90000)]);
        Assert.True(rail.HeavyRailTrips > 0);
        Assert.True(rail.HeavyTruckTrips < road.HeavyTruckTrips);
        Assert.Equal(road.HeavyTruckTrips, rail.HeavyTruckTrips + rail.HeavyRailTrips, 6);
    }

    [Fact]
    public void Market_clears_jobs_and_charges_more_rent_near_employment()
    {
        Zone[] zones = [District(0, 0, 2000, 1800), District(1, 10000, 2000, 200)];
        var jobs = zones.Select(zone => zone.Jobs).ToArray();
        var market = HousingMarket.Solve(zones, [1000, 1000], jobs, [0, 2400, 2400, 0],
            [1, 1], new NetworkParams().SurfaceSpeedKmh, new());

        Assert.All(market.Rent.Concat(market.Wage), v => Assert.True(double.IsFinite(v) && v > 0));
        Assert.True(market.JobAccess[0] > market.JobAccess[1]);
        Assert.True(market.Rent[0] > market.Rent[1]);
        for (int i = 0; i < zones.Length; i++)
            Assert.InRange(market.JobsFilled[i] / jobs[i], 0.999, 1.001);
        Assert.Equal(jobs.Sum(), market.WorkersHoused.Sum(), 6);
    }

    [Fact]
    public void Native_profiles_survive_splits_cuts_and_save_load()
    {
        var city = new CityDocument(4096, 4096);
        Assert.DoesNotContain("policy", ProjectStore.CityJson(city));
        Assert.DoesNotContain("gateways", ProjectStore.CityJson(city));
        city.Policy = new(0.35, 0.4, 1, 2000, 0.7, 0.8);
        city.Gateways.Add(new("Docks", CityGatewayKind.Seaport, 128, 256, 2.5));
        city.Placements.Add(new(0, 0) { Zoning = new(ResidentialDensityTier.MidRise180,
            BlockUses.Residential | BlockUses.Office) });
        var net = city.Infrastructure;
        const InfrastructureKind kind = InfrastructureKind.Railway;
        Assert.True(net.TryConnect(kind, 0, 512, 2048, 512, rail: new(RailMode.LightRail, 2)));
        Assert.True(net.TryConnect(kind, 512, 0, 512, 2048, rail: new(RailMode.CommuterRail, 6)));
        Assert.True(net.TryConnect(kind, 0, 512, 512, 512, rail: new(RailMode.FreightRail)));
        Assert.True(net.TryConnect(kind, 2048, 512, 3072, 512, rail: new(RailMode.LightRail, 3)));
        Assert.True(net.CutRectangle(1024, 0, 1536, 1024));
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(ProjectStore.CityJson(city), warnings);
        Assert.Empty(warnings);
        Assert.Equal(city.Policy, loaded.Policy);
        Assert.Equal(city.Gateways, loaded.Gateways);
        Assert.Equal(city.Placements, loaded.Placements);
        Assert.Equal(net.Links(), loaded.Infrastructure.Links());
        var rails = loaded.Infrastructure.Edges.Select(e => e.Rail).ToArray();
        Assert.Equal(3, rails.Count(r => r == new RailSpec(RailMode.LightRail, 2)));
        Assert.Contains(new RailSpec(RailMode.LightRail, 3), rails);
        Assert.Equal(2, rails.Count(r => r == new RailSpec(RailMode.CommuterRail, 4)));
        Assert.Contains(new RailSpec(RailMode.FreightRail), rails);
        var legacy = ProjectStore.ParseCity("""
            {"version":3,"width":512,"height":512,"infrastructure":[{"kind":"Railway","x0":0,"y0":0,"x1":256,"y1":256}]}
            """, []);
        Assert.Equal(new RailSpec(RailMode.Subway), Assert.Single(legacy.Infrastructure.Edges).Rail);
        Assert.Equal(CityPolicy.Default, legacy.Policy);
    }

    private static CityDocument Grid(int width, int height, double residents = 100)
    {
        var city = new CityDocument(width * 256, height * 256);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            city.Placements.Add(new(x * 256, y * 256) { Source = new(residents, residents / 2, 100, 0, 0, 0, 0) });
        return city;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Arterial_capacity_is_shared_only_between_existing_pairs(int lanes)
    {
        var np = new NetworkParams();
        foreach (bool vertical in new[] { true, false })
        foreach (bool both in new[] { true, false })
        {
            var city = Grid(vertical && !both ? 1 : 2, !vertical && !both ? 1 : 2);
            city.PerimeterRoads.Add(new(vertical, 256, 128, 384, lanes));
            var (g, zones, _) = QuadGraphBuilder.Build(city, np, 10);
            Assert.Equal(city.Placements.Count, zones.Length);
            var arterial = Enumerable.Range(0, g.EdgeCount).Where(e => g.Layer[e] == EdgeLayer.MajorArterial).ToArray();
            Assert.Equal(lanes == 1 ? 0 : both ? 4 : 2, arterial.Length);
            Assert.All(arterial, e =>
            {
                Assert.Equal(lanes * np.ArterialLaneCapacity / (both ? 2 : 1), g.CapacityPerHour[e]);
                Assert.Equal(vertical, g.NodeX[g.From[e]] == g.NodeX[g.To[e]]);
            });
        }
    }

    [Theory]
    [InlineData(0, 0, 512, 512)]
    [InlineData(0, 512, 512, 0)]
    public void Diagonal_boulevards_link_opposite_leaves_once(int x, int y, int endX, int endY)
    {
        var city = Grid(2, 2);
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.SurfaceRoad, x, y, endX, endY, new(3, 3)));
        var np = new NetworkParams();
        var (g, zones, _) = QuadGraphBuilder.Build(city, np, 4);
        Assert.Equal(4, zones.Length);
        var edges = Enumerable.Range(0, g.EdgeCount).Where(e => g.Layer[e] == EdgeLayer.MajorArterial).ToArray();
        Assert.Equal(2, edges.Length);
        Assert.All(edges, e =>
        {
            Assert.NotEqual(g.NodeX[g.From[e]], g.NodeX[g.To[e]]);
            Assert.NotEqual(g.NodeY[g.From[e]], g.NodeY[g.To[e]]);
            Assert.Equal(3 * np.ArterialLaneCapacity, g.CapacityPerHour[e]);
        });
    }

    [Fact]
    public void A_continuous_boulevard_keeps_only_the_gap_as_an_explicit_chain()
    {
        var city = Grid(5, 1);
        city.Placements.RemoveAt(2);
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.SurfaceRoad, 0, 128, 1280, 128, new(2, 2)));
        var (g, zones, _) = QuadGraphBuilder.Build(city, new(), 10);
        Assert.Equal(4, zones.Length);
        var edges = Enumerable.Range(0, g.EdgeCount).Where(e => g.Layer[e] == EdgeLayer.MajorArterial).ToArray();
        Assert.Equal(4, edges.Count(e => g.From[e] < zones.Length && g.To[e] < zones.Length));
        Assert.Equal(4, edges.Count(e => g.From[e] >= zones.Length && g.To[e] >= zones.Length));
    }

    [Theory]
    [InlineData(1, 50)]
    [InlineData(2, 48)]
    [InlineData(3, 54)]
    [InlineData(4, 58)]
    public void Gap_roads_use_the_selected_street_class(int lanes, double speed)
    {
        var city = Grid(3, 1);
        city.Placements.RemoveAt(1);
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.SurfaceRoad, 256, 128, 512, 128, new(lanes, lanes)));
        var np = new NetworkParams();
        var (g, zones, _) = QuadGraphBuilder.Build(city, np, 10);
        Assert.Equal(2, zones.Length);
        var links = Enumerable.Range(0, g.EdgeCount).Where(e =>
            g.Layer[e] is EdgeLayer.MajorArterial or EdgeLayer.GapRoad).ToArray();
        Assert.Equal(4, links.Length);
        Assert.All(links, e =>
        {
            Assert.Equal(lanes == 1 ? EdgeLayer.GapRoad : EdgeLayer.MajorArterial, g.Layer[e]);
            Assert.Equal(speed, g.LengthMeters[e] * 3.6 / g.FreeFlowSec[e], 6);
            if (lanes >= 2) Assert.Equal(lanes * np.ArterialLaneCapacity, g.CapacityPerHour[e]);
        });
    }

    [Fact]
    public void Automatic_stops_follow_density_and_keep_junctions_transfers_and_yards()
    {
        RailNetwork Line(RailMode mode, double residents)
        {
            var city = Grid(32, 1, residents);
            city.Infrastructure.TryConnect(InfrastructureKind.Railway, 128, 128, 8064, 128, rail: new(mode, 3));
            var (graph, zones, _) = QuadGraphBuilder.Build(city, new(), 40);
            return RailStations.Build(city, graph, zones, new());
        }
        var dense = Line(RailMode.Subway, 20000);
        var sparse = Line(RailMode.CommuterRail, 100);
        Assert.True(dense.Stations.Count > Line(RailMode.Subway, 100).Stations.Count);
        Assert.True(dense.Stations.Count > sparse.Stations.Count);
        Assert.NotEmpty(sparse.CommuterLinks);
        Assert.NotEmpty(dense.UrbanLinks);
        Assert.All(dense.UrbanLinks, l => Assert.Equal(3, l.LineCount));
        Assert.Contains(sparse.Stations, s => s.XCells == 128);
        Assert.Contains(sparse.Stations, s => s.XCells == 8064);

        var city = Grid(8, 8);
        const InfrastructureKind kind = InfrastructureKind.Railway;
        city.Infrastructure.TryConnect(kind, 128, 640, 1920, 640);
        city.Infrastructure.TryConnect(kind, 640, 640, 640, 1920);
        city.Infrastructure.TryConnect(kind, 1408, 128, 1408, 1920, rail: new(RailMode.FreightRail));
        var (graph, zones, _) = QuadGraphBuilder.Build(city, new(), 80);
        var rail = RailStations.Build(city, graph, zones, new());
        Assert.Contains(rail.Stations, s => s.IsHub && s.XCells == 640 && s.YCells == 640);
        Assert.Equal(2, rail.Stations.Count(s => s.IsHub && s.XCells == 1408 && s.YCells == 640));
        Assert.NotEmpty(rail.FreightLinks);
    }

    [Fact]
    public void Native_LA_congested_equilibrium_matches_milestone_without_sidecars()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "data", "city.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText(Path.Combine(dir.FullName, "data", "city.json")), warnings);
        Assert.Empty(warnings);
        Assert.Equal(2019, city.Year);
        var r = CitySimulation.Solve(city, new CitySimOptions(TargetZones: 400));
        output.WriteLine($"LA {r.Zones.Length} zones: {r.MeanCommuteMin:F2} min, {r.MetroCarOwnership:P2} ownership, " +
            $"VMT {r.HighwayVmtShare:P2}/{r.ArterialVmtShare:P2}/{r.LocalVmtShare:P2}");
        Assert.InRange(r.MeanCommuteMin, 26, 36);
        Assert.InRange(r.MetroCarOwnership, 0.85, 0.97);
        Assert.InRange(r.HighwayVmtShare, 0.42, 0.62);
        Assert.InRange(r.ArterialVmtShare, 0.24, 0.48);
        Assert.InRange(r.LocalVmtShare, 0.04, 0.22);
        Assert.Equal(6, r.ModeShares.Length);
        Assert.All(r.ModeShares, share => Assert.True(share > 0));
        Assert.Equal(1, r.ModeShares.Sum(), 6);
        Assert.True(r.Freight.HeavyTruckTrips > 0 && r.Freight.HeavyRailTrips > 0);
        AssertFinite(r.ModeShares, r.MultiMode.CarOwnership, r.Assignment.EdgeFlow,
            r.Housing.Rent, r.Housing.Wage, r.Housing.CommuteOd, r.Shopping.PeakShopOd, r.Freight.TotalFreightPceOd,
            r.MultiMode.CompositeImpedance, r.MultiMode.CarAccessGain, r.Housing.JobAccess, r.Housing.Occupancy,
            r.Housing.WorkersHoused, r.Housing.WorkersPerHome, r.Housing.JobsFilled);
        AssertFinite(r.MultiMode.ModeShares);
        Assert.True(double.IsFinite(r.Housing.MeanWelfare));
        for (int m = 0; m < MultiMode.ModeCount; m++)
        for (int k = 0; k < r.Housing.CommuteOd.Length; k++)
            if (r.MultiMode.ModeShares[m][k] > 0)
                Assert.True(double.IsFinite(r.MultiMode.ModeDoorMin[m][k]));
    }

    private static void AssertFinite(params double[][] arrays)
    {
        foreach (var values in arrays)
            Assert.DoesNotContain(values, value => !double.IsFinite(value));
    }
}
