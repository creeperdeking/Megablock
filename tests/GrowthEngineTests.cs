using System.Text.Json.Nodes;
using Megablock.Sim;
using Xunit;

namespace Megablock.Tests;

public class GrowthEngineTests
{
    private const int Size = EditorConstants.BlockCells;
    private static readonly BlockZoning Park = new(ResidentialDensityTier.None, BlockUses.Park);
    private static readonly BlockZoning Homes = new(ResidentialDensityTier.Townhouse42, BlockUses.Residential);

    private static CityDocument Seed()
    {
        var city = new CityDocument(7 * Size, 7 * Size);
        city.Placements.Add(new(3 * Size, 3 * Size) { Source = new(2500, 1000, 1400, 400, 400, 600, 0) });
        return city;
    }

    [Fact]
    public void Frontier_builds_on_profitable_land_and_skips_water_cliffs_and_parks()
    {
        var city = Seed();
        var grid = Enumerable.Repeat(10f, 15 * 15).ToArray();
        grid[7 * 15 + 3] = 0;
        grid[11 * 15 + 7] = 250;
        city.HalfBlockAltitudes = new(128, 15, 15, grid);
        city.LandZoning[(3, 2)] = Park;
        city.LandZoning[(4, 3)] = Homes;
        var turn = CityGrowthEngine.Step(city);
        var next = turn.City;
        var housing = Assert.Single(next.Placements, p => p.X == 4 * Size && p.Y == 3 * Size);
        Assert.True(housing.Source!.Homes >= 3);
        Assert.Equal(Homes, housing.Zoning);
        Assert.False(next.LandZoning.ContainsKey((4, 3)));
        Assert.Equal(Park, next.LandZoning[(3, 2)]);
        foreach (var point in new[] { (1, 3), (3, 5), (3, 4), (3, 2) })
            Assert.DoesNotContain(next.Placements, p => (p.X / Size, p.Y / Size) == point);
        Assert.Equal(0, turn.Simulation.Assignment.Iterations);
        Assert.Equal(0, turn.Summary.CarOwnership);
    }

    [Fact]
    public void Grading_can_make_the_same_project_unprofitable()
    {
        SourceCounts empty = new(0, 0, 0, 0, 0, 0, 0);
        Assert.Equal("Build", CityGrowthEngine.EvaluateSite(empty, Homes, 450, 0).Action);
        Assert.Equal("Wait", CityGrowthEngine.EvaluateSite(empty, Homes, 450, 80).Action);
        Assert.Equal("Wait", CityGrowthEngine.EvaluateSite(empty, Park, 900, 0).Action);
    }

    [Fact]
    public void Local_overrides_win_over_metro_and_station_rules()
    {
        var city = Seed();
        BlockZoning Zone(int level) => CityGrowthEngine.EffectiveZoning(city, 2, 1, null, level);
        Assert.Equal(ResidentialDensityTier.Townhouse42, Zone(2).MaxResidential);
        Assert.True(Zone(0).AllowedUses.HasFlag(BlockUses.Industrial));
        city.Policy = new(DefaultResidentialTier: ResidentialDensityTier.LowRise90,
            TransitStationUpzoning: true, SeparateHeavyIndustry: true);
        Assert.False(Zone(0).AllowedUses.HasFlag(BlockUses.Industrial));
        Assert.Equal(ResidentialDensityTier.LowRise90, Zone(0).MaxResidential);
        Assert.Equal(ResidentialDensityTier.MidRise180, Zone(1).MaxResidential);
        Assert.Equal(ResidentialDensityTier.HighRise360, Zone(2).MaxResidential);
        city.LandZoning[(2, 1)] = Park;
        Assert.Equal(Park, Zone(2));
        Assert.Equal(Homes, CityGrowthEngine.EffectiveZoning(city, 3, 3, Homes, 2));
        Assert.Equal(city.Policy, ProjectStore.ParseCity(ProjectStore.CityJson(city), []).Policy);
    }

    [Fact]
    public void Zoning_stroke_and_growth_are_separately_undoable_and_round_trip()
    {
        var city = Seed();
        var session = new EditorSession(city) { DrawingZoning = Park };
        session.SetTool(PaintTool.Zoning);
        session.BeginZoningStroke();
        Assert.True(session.TryPaintZoning(0, 0));
        Assert.True(session.TryPaintZoning(3 * Size, 3 * Size));
        session.EndZoningStroke();
        Assert.Equal(Park, city.Snapshot().LandZoning[(0, 0)]);
        Assert.True(session.TryUndo());
        Assert.Empty(city.LandZoning);
        Assert.Null(city.Placements[0].Zoning);
        Assert.True(session.TryRedo());
        Assert.True(session.TryPaintZoning(0, 0, clear: true));
        Assert.Empty(city.LandZoning);
        Assert.True(session.TryUndo());
        var next = CityGrowthEngine.Step(city).City;
        session.ApplyGrowthStep(next);
        Assert.Equal(1862, city.Year);
        Assert.True(session.TryUndo());
        Assert.Equal(1860, city.Year);
        Assert.Single(city.Placements);
        Assert.True(session.TryRedo());
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(ProjectStore.CityJson(city), warnings);
        Assert.Empty(warnings);
        Assert.Equal(1862, loaded.Year);
        Assert.Equal(Park, loaded.LandZoning[(0, 0)]);
        Assert.Equal(next.Placements, loaded.Placements);
    }

    [Fact]
    public void Legacy_counts_and_policies_keep_defaults()
    {
        var root = JsonNode.Parse(ProjectStore.CityJson(Seed()))!;
        var stock = root["placements"]![0]!["source"]!.AsObject();
        stock.Remove("rooms");
        stock.Remove("homeAge");
        root["policy"] = new JsonObject { ["walkBonus"] = 0.5 };
        var city = ProjectStore.ParseCity(root.ToJsonString(), []);
        Assert.Equal(0, city.Placements[0].Source!.Rooms);
        Assert.Equal(15, city.Placements[0].Source!.HomeAge);
        Assert.Equal(CityPolicy.Default with { WalkBonus = 0.5 }, city.Policy);
    }

    [Fact]
    public void Step_is_repeatable_finite_cancellable_and_does_not_save()
    {
        var city = Seed();
        string before = ProjectStore.CityJson(city);
        var file = Path.GetFullPath("data/city.json");
        var stamp = File.GetLastWriteTimeUtc(file);
        var first = CityGrowthEngine.Step(city);
        Assert.Equal(before, ProjectStore.CityJson(city));
        Assert.Equal(1862, first.City.Year);
        Assert.Equal(first.City.Placements, CityGrowthEngine.Step(city).City.Placements);
        var second = CityGrowthEngine.Step(first.City, warm: first.Warm);
        Assert.Equal(1864, second.City.Year);
        Assert.Equal(2, second.Warm.History.Count);
        Assert.Single(first.Warm.History);
        Assert.Equal(second.Simulation.Zones.Length, second.ZoneDecisions.Length);
        Assert.All(second.ZoneDecisions, d =>
        {
            Assert.Contains(d.Action, new[] { "Build", "Redevelop", "Wait" });
            Assert.NotEmpty(d.Reason);
            Assert.True(double.IsFinite(d.NetLandValuePerHa));
        });
        foreach (var p in second.City.Placements)
        {
            var s = p.Source!;
            foreach (double value in new[] { s.Homes, s.Jobs, s.Residents, s.Rooms, s.HomeAge, s.Office, s.Industrial, s.Commercial })
                Assert.True(value >= 0 && double.IsFinite(value));
        }
        city.Year = 2059;
        Assert.Equal(2060, CityGrowthEngine.Step(city).City.Year);
        Assert.Throws<OperationCanceledException>(() => CityGrowthEngine.Step(city, ct: new CancellationToken(true)));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
    }
}
