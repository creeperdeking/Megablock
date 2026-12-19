using System.Buffers.Binary;
using System.Text.Json;
using Megablock.Sim;
using Xunit;

namespace Megablock.Tests;

public sealed class WebApiParityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("megablock-web-").FullName;
    private const int Size = EditorConstants.BlockCells;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private CityDocument Seed()
    {
        var city = new CityDocument(8 * Size, 8 * Size);
        for (int x = 2; x < 5; x++)
        for (int y = 2; y < 5; y++)
            city.Placements.Add(new(x * Size, y * Size) { Source = new(2500, 1000, 1400, 400, 400, 600, 0) });
        city.LandZoning[(1, 1)] = new(ResidentialDensityTier.None, BlockUses.Park);
        city.LandZoning[(1, 2)] = new(ResidentialDensityTier.LowRise90, BlockUses.Residential);
        string json = ProjectStore.CityJson(city);
        Directory.CreateDirectory(Path.Combine(_dir, "maps", "seed"));
        File.WriteAllText(Path.Combine(_dir, "maps", "seed", "city.json"), json);
        File.WriteAllText(Path.Combine(_dir, "city.json"), json);
        File.WriteAllText(Path.Combine(_dir, "maps.json"), """
            {"current":"seed","maps":[{"id":"seed","name":"Small city"}]}
            """);
        foreach (var path in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch);
        return city;
    }

    private (string, DateTime, string)[] Files() => Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)
        .Order().Select(p => (p, File.GetLastWriteTimeUtc(p), File.ReadAllText(p))).ToArray();

    [Fact]
    public void EraCurves_endpoint_matches_EraCurves_Charts_exactly()
    {
        var json = JsonSerializer.Serialize(new SimApiEngine(_dir).GetEraCurves());
        var dto = JsonSerializer.Deserialize<ApiEraCurvesDto>(json)!;
        Assert.Equal(6, dto.Charts.Length);
        Assert.Equal(Enumerable.Range(0, 101).Select(i => 1860 + i * 2), dto.Years);
        foreach (var (chart, actual) in EraCurves.Charts.Zip(dto.Charts))
        {
            Assert.Equal((chart.Title, chart.Unit, chart.MinY, chart.MaxY),
                (actual.Title, actual.Unit, actual.MinY, actual.MaxY));
            Assert.Equal(chart.Milestones, actual.Milestones);
            Assert.Equal(chart.Series.Length, actual.Series.Length);
            foreach (var (spec, series) in chart.Series.Zip(actual.Series))
            {
                Assert.Equal((spec.Name, spec.HexColor, spec.UnlockYear, spec.ValueFormat),
                    (series.Name, series.HexColor, series.UnlockYear, series.ValueFormat));
                Assert.Equal(dto.Years.Length, series.Values.Length);
                foreach (var (year, value) in dto.Years.Zip(series.Values))
                {
                    double expected = spec.Value(year);
                    if (double.IsNaN(expected)) Assert.Null(value);
                    else Assert.Equal(expected, value);
                }
            }
        }
        Assert.Empty(Files());
    }

    [Fact]
    public void Solve_matches_CitySimulation_Solve_bit_for_bit()
    {
        var city = Seed();
        var before = Files();
        var engine = new SimApiEngine(_dir);
        city.Year = 2019;
        city.Policy = new(WalkBonus: 0.3);
        var actual = engine.Solve(new("unknown", 8, UseLiveCityJson: true, YearOverride: 2019, Policy: city.Policy));
        Compare(CitySimulation.Solve(city, new(8)), actual);
        Assert.Null(actual.PumaValidation);
        var tiers = Convert.FromBase64String(actual.BlockGrids.ZoningTierBase64);
        Assert.Equal(7, tiers[257]);
        Assert.Equal(4, tiers[513]);
        Assert.Equal(255, tiers[514]);
        Assert.Equal(before, Files());

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "data", "maps.json"))) root = root.Parent;
        Assert.NotNull(root);
        var data = Path.Combine(root.FullName, "data");
        var la = MapCatalog.Open(data, readOnly: true).Maps.Single(m => m.Name == "Los Angeles 2019");
        var native = ProjectStore.ParseCity(File.ReadAllText(Path.Combine(data, "maps", la.Id, "city.json")), []);
        var result = new SimApiEngine(data).Solve(new(la.Id, 400));
        Assert.Equal(400, result.Zones.Length);
        Compare(CitySimulation.Solve(native, new(400)), result);
        var rivers = RiverStore.Load(Path.Combine(data, "terrain", "rivers.json"));
        var fields = FarmlandMap.RemainingKm2(native, rivers);
        var farmBytes = Convert.FromBase64String(result.BlockGrids.FarmlandBase64);
        var heightBytes = Convert.FromBase64String(result.BlockGrids.ElevationBase64);
        Assert.Equal(65536, farmBytes.Length);
        Assert.Equal(65536, heightBytes.Length);
        for (int i = 0; i < 65536; i++)
        {
            Assert.Equal((byte)Math.Clamp(Math.Round(fields[i] / NuisanceModel.BlockAreaKm2 * 255), 0, 255), farmBytes[i]);
            Assert.True(native.HalfBlockAltitudes!.TryAt(2 * (i % 256) + 1, 2 * (i / 256) + 1, out float meters));
            Assert.Equal(meters <= 0.5 ? 0 : (int)Math.Clamp(1 + Math.Round(meters / 8.0), 1, 255), heightBytes[i]);
        }
    }

    private static void Compare(CitySimulationResult sim, ApiSolveResponse api)
    {
        static void Same(double expected, double actual) => Assert.Equal(expected, actual, 1e-9);
        Same(sim.MeanCommuteMin, api.MeanCommuteMin);
        Same(sim.MeanCommuteKm, api.MeanCommuteKm);
        Same(sim.MetroCarOwnership, api.MetroCarOwnership);
        Same(sim.MeanRent, api.MeanRent);
        Same(sim.HighwayVmtShare, api.HighwayVmtShare);
        Same(sim.ArterialVmtShare, api.ArterialVmtShare);
        Same(sim.LocalVmtShare, api.LocalVmtShare);
        Assert.Equal(sim.ModeShares, api.ModeShares);
        Assert.Equal(sim.Zones.Length, api.Zones.Length);
        Assert.Equal(sim.Stations, api.Network.Stations);
        Assert.Equal(api.ExitCounts.Total, api.ExitCounts.Cap1800 + api.ExitCounts.Cap3600);
        Assert.Equal(api.Network.AutoExits.Length, api.ExitCounts.Total);
        static byte Pack(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
        Assert.Equal(sim.Nuisance.BlockTotalNuisance.Select(v => Pack(v * 1000)),
            Convert.FromBase64String(api.BlockGrids.PollutionPctBase64));
        Assert.Equal(sim.Nuisance.BlockDesirability.Select(v => Pack((v - 0.50) / 1.15 * 255)),
            Convert.FromBase64String(api.BlockGrids.DesirabilityBase64));
        var indices = Convert.FromBase64String(api.BlockGrids.ZoneIndexBase64);
        Assert.Equal(131072, indices.Length);
        Assert.Equal(ushort.MaxValue, BinaryPrimitives.ReadUInt16LittleEndian(indices));
        foreach (var z in sim.Zones)
        {
            var zone = api.Zones[z.Id];
            Same(sim.Housing.Rent[z.Id], zone.Rent);
            Same(sim.MultiMode.CarOwnership[z.Id], zone.CarOwnership);
            Same(sim.Nuisance.ZoneDesirability[z.Id], zone.Desirability);
            Assert.Equal(sim.ZoneDecisions![z.Id], zone.DevDecision);
            foreach (int k in z.MemberBlocks)
            {
                var b = sim.Graph.Blocks[k];
                Assert.Equal(z.Id, BinaryPrimitives.ReadUInt16LittleEndian(indices.AsSpan(2 * (256 * b.By + b.Bx))));
            }
        }
    }

    [Fact]
    public void Growth_session_matches_CityGrowthEngine_Step_and_never_writes_disk()
    {
        var city = Seed();
        var before = Files();
        var engine = new SimApiEngine(_dir);
        var start = engine.StartGrowth(new());
        var policy = new CityPolicy(TransitStationUpzoning: true, DefaultResidentialTier: ResidentialDensityTier.LowRise90);
        var result = engine.StepGrowth(new(start.SessionId, 2, policy));
        city.Policy = policy;
        var first = CityGrowthEngine.Step(city, rivers: RiverGraph.Empty);
        var second = CityGrowthEngine.Step(first.City, warm: first.Warm, rivers: RiverGraph.Empty);
        Assert.Equal(3, result.Timeline.Length);
        foreach (var (expected, turn) in new[] { first.Summary, second.Summary }.Zip(result.Timeline.Skip(1)))
        {
            Assert.Equal((expected.Year, expected.Population, expected.Homes, expected.Jobs, expected.BuiltBlocks),
                (turn.Year, turn.Population, turn.Homes, turn.Jobs, turn.BuiltBlocks));
        }
        Assert.Equal(start.Latest, engine.GetGrowthSnapshot(start.SessionId, 1860));
        Assert.Equal(result.Latest, engine.GetGrowthSnapshot(start.SessionId, 1864));
        Assert.Equal(second.Summary.Population, result.Latest.Population);
        Assert.Throws<KeyNotFoundException>(() => engine.GetGrowthSnapshot(start.SessionId, 1862));
        Assert.Throws<ArgumentException>(() => engine.StepGrowth(new(start.SessionId, 101)));
        Assert.Equal(before, Files());
    }

    [Fact]
    public void ListMaps_reports_existing_slots_without_modifying_catalog()
    {
        var city = Seed();
        var engine = new SimApiEngine(_dir);
        var before = Files();
        var slot = Assert.Single(engine.ListMaps());
        Assert.True(slot.IsCurrent);
        Assert.Equal(("seed", "Small city", 1860, 9), (slot.Id, slot.Name, slot.Year, slot.Blocks));
        Assert.Equal(city.SourceTotals(), (slot.Residents, slot.Homes, slot.Jobs));
        Assert.Throws<KeyNotFoundException>(() => engine.Solve(new("../")));
        Assert.Equal(before, Files());

        // Normal editor startup would repair both the current ID and the missing working copy.
        File.Delete(Path.Combine(_dir, "city.json"));
        File.WriteAllText(Path.Combine(_dir, "maps.json"), """
            {"current":"missing","maps":[{"id":"seed","name":"Small city"},{"id":"../","name":"invalid"}]}
            """);
        before = Files();
        Assert.False(Assert.Single(engine.ListMaps()).IsCurrent);
        Assert.Equal(1, engine.Health().MapCount);
        Assert.Equal(before, Files());
    }

    [Fact]
    public void Growth_keeps_decades_and_evicts_the_least_recently_used_session()
    {
        Seed();
        var engine = new SimApiEngine(_dir);
        var ids = Enumerable.Range(0, 8).Select(_ => engine.StartGrowth(new()).SessionId).ToArray();
        engine.StepGrowth(new(ids[0], 6));
        engine.StartGrowth(new());
        Assert.Throws<KeyNotFoundException>(() => engine.GetGrowthSnapshot(ids[1], 1860));
        Assert.Equal(1870, engine.GetGrowthSnapshot(ids[0], 1870).Year);
        Assert.Equal(1872, engine.GetGrowthSnapshot(ids[0], 1872).Year);
    }
}
