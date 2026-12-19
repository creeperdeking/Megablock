using Megablock.Sim;
using Xunit;

namespace Megablock.Tests;

public class FarmlandAndDepotTests
{
    private const int Size = EditorConstants.BlockCells;

    private static RiverGraph River(float x) => new(
        [new(x / 256, 0), new(x / 256, 1)],
        [new(0, 1, 100, [(x / 256, 0), (x / 256, 1)])]);

    [Fact]
    public void Fertility_uses_segment_distance_centre_height_and_five_sample_relief()
    {
        const int n = 33;
        var samples = Enumerable.Repeat(10f, n * n).ToArray();
        samples[3 * n + 3] = 0.5f;
        samples[8 * n + 2] = 30;
        samples[14 * n + 2] = 30.1f;
        samples[21 * n + 3] = 31;
        var alt = new HalfBlockAltitudes(128, n, n, samples);
        var river = River(1.5f);
        var mask = FarmlandMap.ComputeFertileMask(alt, river);
        var area = FarmlandMap.ComputeFertileKm2(alt, river);
        Assert.Same(area, FarmlandMap.ComputeFertileKm2(alt, river));
        Assert.False(mask[1 * 256 + 1]);
        Assert.Equal(0.589824, area[4 * 256 + 1], 9);
        Assert.False(mask[7 * 256 + 1]);
        Assert.False(mask[10 * 256 + 1]);
        Assert.True(mask[12 * 256 + 7]);
        Assert.False(mask[12 * 256 + 8]);
        Assert.True(FarmlandMap.ComputeFertileMask(alt, River(8.5f))[12 * 256 + 8]);
        Assert.False(FarmlandMap.ComputeFertileMask(null, river)[0]);
    }

    [Theory]
    [InlineData(RailMode.CommuterRail, 39.6)]
    [InlineData(RailMode.FreightRail, 55)]
    [InlineData(RailMode.LightRail, 0)]
    [InlineData(RailMode.Subway, 0)]
    public void Yard_splits_freight_links_only(RailMode mode, double speed)
    {
        var city = new CityDocument(8 * Size, Size);
        for (int x = 0; x < 8; x++)
            city.Placements.Add(new(x * Size, 0) { Source = new(100, 50, 20, 0, 0, 20, 0) });
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 128, 128, 1920, 128, rail: new(mode));
        var (graph, zones, _) = QuadGraphBuilder.Build(city, new(), 16);
        RailNetwork Solve() => RailStations.Build(city, graph, zones, new());
        var before = Solve();
        city.Gateways.Add(new("Yard", CityGatewayKind.RailDepot, 896, 128));
        var after = Solve();
        Assert.Equal(before.CommuterLinks, after.CommuterLinks);
        Assert.Equal(before.UrbanLinks, after.UrbanLinks);
        if (speed == 0)
        {
            Assert.NotEmpty(after.UrbanLinks);
            Assert.Empty(after.FreightLinks);
            return;
        }
        Assert.Single(before.FreightLinks);
        int yard = graph.Blocks[3].NodeId;
        Assert.Equal(2, after.FreightLinks.Count);
        Assert.All(after.FreightLinks, link =>
        {
            Assert.True(link.FromZone == yard || link.ToZone == yard);
            Assert.Equal(speed, link.SpeedKmh, 6);
        });
    }

    [Fact]
    public void Rail_only_yard_reaches_the_market_until_the_last_link_is_cut()
    {
        Zone[] zones =
        [
            new(0, 0, 0, 0, 0, 1000, 500, 500, 1, 450, [0]),
            new(1, 1, 1, 14000, 0, 0, 0, 50, 1, 450, [1])
        ];
        double[] disconnected = [0, double.PositiveInfinity, double.PositiveInfinity, 0];
        FreightResult Run(List<FreightRailLink> links) => FreightModel.SolveDynamic(zones,
            [0, 50], [500, 0], [0, 0], disconnected, disconnected, 35,
            [new("Market", GatewayKind.Seaport, 0, 1)], links, new());
        var connected = Run([new(0, 1, 42000, 39.6)]);
        var cut = Run([]);
        Assert.True(connected.HeavyRailTrips > 0);
        Assert.True(double.IsFinite(connected.MarketMinutes[1]));
        Assert.Equal(0, connected.HeavyTruckVehOd[1]);
        Assert.Equal(0, cut.HeavyRailTrips);
        Assert.True(double.IsPositiveInfinity(cut.MarketMinutes[1]));
    }

    [Theory]
    [InlineData(RailMode.CommuterRail)]
    [InlineData(RailMode.FreightRail)]
    public void Depot_snaps_within_three_blocks_and_survives_history_and_restore(RailMode mode)
    {
        var city = new CityDocument(8 * Size, 8 * Size);
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 0, 128, 1792, 128, rail: new(mode));
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 0, 1024, 1792, 1024, rail: new(RailMode.Subway));
        var session = new EditorSession(city) { DrawingGateway = CityGatewayKind.RailDepot };
        session.SetTool(PaintTool.Gateway);
        Assert.False(session.TryGateway(611, 897));
        Assert.Equal("Place a Rail Depot on a commuter or freight railway.", session.Status);
        Assert.Empty(city.Gateways);
        Assert.True(session.TryGateway(611, 896));
        var depot = Assert.Single(city.Gateways);
        Assert.Equal((611, 128, 1.0), (depot.X, depot.Y, depot.CapacityWeight));
        Assert.True(session.TryUndo());
        Assert.Empty(city.Gateways);
        Assert.True(session.TryRedo());
        var saved = ProjectStore.ParseCity(ProjectStore.CityJson(city), []);
        Assert.Equal(depot, Assert.Single(saved.Gateways));
        Assert.True(session.TryGateway(611, 128, remove: true));
        Assert.Equal(depot, Assert.Single(ReferenceCity.BuildDiff(city, saved).MissingGateways));
        Assert.True(ReferenceCity.RestoreArea(city, saved, 0, 0, 1024, 512, RestoreScope.Gateways));
        Assert.Equal(depot, Assert.Single(city.Gateways));
    }

    [Fact]
    public void Rural_reserve_allows_a_project_below_the_urban_threshold()
    {
        var zoning = new BlockZoning(ResidentialDensityTier.Detached15, BlockUses.Residential);
        var decision = CityGrowthEngine.EvaluateSite(new(0, 0, 0, 0, 0, 0, 0), zoning, 340, 0);
        Assert.InRange(decision.NetLandValuePerHa, 100000, 350000);
        Assert.Equal("Build", decision.Action);
    }

    private static CityDocument Valley(int yard = 9)
    {
        int width = yard + 3, columns = 2 * width + 1;
        var city = new CityDocument(width * Size, 7 * Size)
        {
            HalfBlockAltitudes = new(128, columns, 15, Enumerable.Repeat(10f, columns * 15).ToArray())
        };
        city.Placements.Add(new(2 * Size, 3 * Size) { Source = new(25000, 9000, 15000, 4000, 5000, 6000, 0) });
        int x = yard * Size + Size / 2;
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 640, 896, x, 896, rail: new(RailMode.CommuterRail));
        city.Gateways.Add(new("Valley", CityGatewayKind.RailDepot, x, 896));
        return city;
    }

    [Fact]
    public void Collection_concentrates_jobs_at_the_yard_and_opens_empty_land_to_housing()
    {
        var city = Valley();
        var river = River(9.5f);
        var turn = CityGrowthEngine.Step(city, rivers: river);
        var dry = CityGrowthEngine.Step(city, rivers: RiverGraph.Empty);
        static SourceCounts Yard(GrowthStepResult step) => step.City.Placements
            .Single(p => p.X == 9 * Size && p.Y == 3 * Size).Source!;
        Assert.True(Yard(turn).Homes > 0);
        double gain = Yard(turn).Industrial - Yard(dry).Industrial;
        Assert.True(gain > 0);
        Assert.True(gain <= 0.24 * turn.Warm.TargetWorkers * EraCurves.IndustrialShare(city.Year) * 0.10);
        Assert.True(Yard(turn).Industrial > turn.City.Placements.Where(p => p.X == 8 * Size)
            .Max(p => p.Source!.Industrial));
    }

    [Fact]
    public void Distant_yard_gets_jobs_before_housing_only_the_fertile_valley_builds_homes()
    {
        // At 41 km the rail connection alone cannot support housing by 1868.
        const int yard = 55;
        static double Run(RiverGraph rivers)
        {
            var city = Valley(yard);
            GrowthWarmState? warm = null;
            while (city.Year < 1868)
            {
                var step = CityGrowthEngine.Step(city, warm: warm, rivers: rivers);
                city = step.City;
                warm = step.Warm;
                if (city.Year == 1862)
                {
                    Assert.Equal(0, Homes(city));
                    if (rivers.Edges.Count > 0) Assert.Contains(city.Placements, p =>
                        p.X == yard * Size && p.Y == 3 * Size && p.Source!.Industrial > 0);
                }
            }
            return Homes(city);
        }
        static double Homes(CityDocument city) => city.Placements
            .SingleOrDefault(p => p.X == yard * Size && p.Y == 3 * Size)?.Source?.Homes ?? 0;
        Assert.True(Run(River(yard + 0.5f)) > 0);
        Assert.Equal(0, Run(RiverGraph.Empty));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Covered_or_protected_fields_supply_no_jobs(bool park)
    {
        var city = Valley();
        for (int y = 0; y < 7; y++)
        for (int x = 3; x < 12; x++)
        {
            if (park) city.LandZoning[(x, y)] = new(ResidentialDensityTier.None, BlockUses.Park);
            else city.Placements.Add(new(x * Size, y * Size) { Source = new(1200, 500, 0, 0, 0, 0, 0) });
        }
        var river = River(9.5f);
        Assert.Equal(0, FarmlandMap.RemainingKm2(city, river).Sum());
        var wet = CityGrowthEngine.Step(city, rivers: river);
        var dry = CityGrowthEngine.Step(city, rivers: RiverGraph.Empty);
        Assert.Equal(dry.City.Placements, wet.City.Placements);
    }

    [Fact]
    public void Farmland_uses_a_new_bit_and_is_opt_in_for_all_old_masks()
    {
        Assert.False(MapLayers.All.Farmland);
        Assert.False(MapLayers.Minimal.Farmland);
        for (int mask = -1; mask < 8192; mask++)
        {
            var old = MapLayers.FromMask(mask);
            Assert.False(old.Farmland);
            var visible = old.With(MapLayer.Farmland, true);
            Assert.Equal(old.ToMask() | 8192, visible.ToMask());
            Assert.Equal(old, MapLayers.FromMask(visible.ToMask()) with { Farmland = false });
        }
    }
}
