using System.Text.Json.Nodes;
using Megablock.Sim;
using Xunit;

namespace Megablock.Tests;

public class NuisanceAndEraTests
{
    [Fact]
    public void Curves_match_breakpoints_and_interpolate_between_them()
    {
        static void Check(Func<int, double> curve, params (int Year, double Value)[] knots)
        {
            foreach (var (year, expected) in knots) Assert.Equal(expected, curve(year), 10);
        }

        Assert.False(EraCurves.CarAvailable(1907));
        Assert.True(EraCurves.CarAvailable(1908));
        Assert.False(EraCurves.BikeAvailable(1887));
        Assert.True(EraCurves.BikeAvailable(1888));
        Check(EraCurves.CarEraCost, (1908, 5.60), (1925, 2.35), (1940, 1.45), (1955, 0.75), (1980, 0.55), (2019, 0.55), (2060, 0.55));
        Check(EraCurves.WalkTauMin, (1860, 11.0), (1908, 11.0), (1924, 8.75), (1940, 6.5), (2019, 6.5), (2060, 6.5));
        Check(EraCurves.ArterialSpeedFactor, (1860, 0.50), (1908, 0.50), (1930, 0.68), (1960, 1.00), (2019, 1.00), (2060, 1.00));
        Check(EraCurves.BikeAccessShare, (1887, 0), (1888, 0), (1894, 0.15), (1900, 0.30), (1935, 0.30), (1950, 0.21), (1955, 0.18), (2060, 0.18));
        Check(EraCurves.IndustrialPollutionMultiplier, (1860, 1.8), (1960, 1.8), (1995, 1), (2060, 0.75));
        Check(EraCurves.HighwayExhaustMultiplier, (1860, 1.35), (1972, 1.35), (1986, 1.175),
            (2000, 1), (2020, 1), (2035, 0.6), (2050, 0.2), (2060, 0.2));
        Check(EraCurves.SurfaceSpeedKmh, (1895, 18), (1915, 21.5), (1935, 25));
        Check(EraCurves.BusSpeedFactor, (1887, 0.36), (1894, 0.54), (1900, 0.72), (1930, 0.72), (1940, 0.65), (1950, 0.58));
        Check(EraCurves.CommuterRailSpeedKmh, (1860, 40), (1885, 46), (1910, 52), (1955, 68), (2019, 68), (2035, 72), (2050, 76));
        Assert.True(double.IsNaN(EraCurves.HighwaySpeedKmh(1907)));
        Check(EraCurves.HighwaySpeedKmh, (1908, 60), (1924, 75), (1940, 90), (1950, 100), (1960, 110), (2060, 110));
        Check(EraCurves.IndustrialShare, (1860, 0.42), (2020, 0.18), (2060, 0.15));
        Check(EraCurves.RetailShare, (1860, 0.34), (2020, 0.32), (2060, 0.31));
        Check(EraCurves.OfficeShare, (1860, 0.24), (2020, 0.50), (2060, 0.54));
        Check(EraCurves.BasePeoplePerRoom, (1860, 1.28), (1920, 1.05), (1970, 0.84), (2020, 0.76), (2060, 0.72));
    }

    [Fact]
    public void Charts_cover_the_whole_timeline_and_only_cars_have_a_gap()
    {
        Assert.Equal(1860, EraCurves.MinYear);
        Assert.Equal(2060, EraCurves.MaxYear);
        Assert.Equal(6, EraCurves.Charts.Count);
        foreach (int y in new[] { 1888, 1908, 1960, 1972, 2020, 2050 })
            Assert.Contains(y, EraCurves.Charts.SelectMany(c => c.Milestones));
        foreach (var chart in EraCurves.Charts)
        {
            Assert.NotEmpty(chart.Title);
            Assert.NotEmpty(chart.Unit);
            Assert.NotEmpty(chart.Series);
            foreach (var series in chart.Series)
            {
                Assert.NotEmpty(series.Name);
                Assert.Matches("^#[0-9a-fA-F]{6}$", series.HexColor);
                for (int year = 1860; year <= 2060; year++)
                {
                    double v = series.Value(year);
                    if (series.UnlockYear == 1908 && year < 1908) Assert.True(double.IsNaN(v));
                    else Assert.InRange(v, chart.MinY, chart.MaxY);
                    Assert.NotEmpty(v.ToString(series.ValueFormat));
                }
            }
        }
        for (int year = 1860; year <= 2060; year++)
        {
            Assert.Equal(1, EraCurves.IndustrialShare(year) + EraCurves.RetailShare(year) + EraCurves.OfficeShare(year), 12);
            Assert.Equal(0.45 + 0.55 * EraCurves.HighwayExhaustMultiplier(year), EraCurves.HighwayNuisanceMultiplier(year), 12);
            Assert.Equal(year < 1908, double.IsNaN(EraCurves.CarEraCost(year)));
            if (year == 1860) continue;
            if (year > 1908) Assert.True(EraCurves.CarEraCost(year) <= EraCurves.CarEraCost(year - 1));
            if (year > 1900) Assert.True(EraCurves.BikeAccessShare(year) <= EraCurves.BikeAccessShare(year - 1));
            Assert.True(EraCurves.IndustrialPollutionMultiplier(year) <= EraCurves.IndustrialPollutionMultiplier(year - 1));
            Assert.True(EraCurves.HighwayExhaustMultiplier(year) <= EraCurves.HighwayExhaustMultiplier(year - 1));
            Assert.True(EraCurves.BasePeoplePerRoom(year) <= EraCurves.BasePeoplePerRoom(year - 1));
            Assert.True(EraCurves.IndustrialShare(year) <= EraCurves.IndustrialShare(year - 1));
            Assert.True(EraCurves.RetailShare(year) <= EraCurves.RetailShare(year - 1));
            Assert.True(EraCurves.OfficeShare(year) >= EraCurves.OfficeShare(year - 1));
        }
    }

    [Fact]
    public void Wind_is_map_specific_and_legacy_saves_use_onshore_breeze()
    {
        var city = new CityDocument(1024, 1024) { Wind = new(-0.2, 0.9) };
        var snapshot = city.Snapshot();
        city.Wind = new(0, -1);
        Assert.Equal("S → N", city.Wind.CompassLabel(0));
        Assert.Equal(new PrevailingWind(-0.2, 0.9), snapshot.Wind);
        var json = JsonNode.Parse(ProjectStore.CityJson(snapshot))!.AsObject();
        Assert.Equal(-0.2, json["wind"]!["dx"]!.GetValue<double>());
        Assert.Equal(0.9, json["wind"]!["dy"]!.GetValue<double>());
        var warnings = new List<string>();
        Assert.Equal(snapshot.Wind, ProjectStore.ParseCity(json.ToJsonString(), warnings).Wind);
        Assert.True(json.Remove("wind"));
        var legacy = ProjectStore.ParseCity(json.ToJsonString(), warnings);
        Assert.Empty(warnings);
        Assert.Equal(PrevailingWind.Default, legacy.Wind);
        Assert.Equal("WSW → ENE", legacy.Wind.CompassLabel(49));
    }

    // One highway block with two directed links, plus a parallel non-highway control.
    private const int Center = 32 * 256 + 32;
    private static NuisanceResult Sample(int year = 2019, double jobs = 10000, double traffic = 0,
        double wind = 1, double homes = 30, bool park = false, double reverse = 0)
    {
        var city = new CityDocument(65536, 65536) { Year = year, Wind = new(wind, 0) };
        city.Placements.Add(new(8192, 8192));
        city.Placements.Add(new(8448, 8192));
        if (park) city.Placements.Add(new(8192, 8448)
            { Zoning = new(ResidentialDensityTier.None, BlockUses.Park | BlockUses.Commercial) });
        var graph = new UnifiedGraph([8192, 8448], [8320, 8320], [0, 2, 3],
            [0, 0, 1], [1, 1, 0], [768, 768, 768], [30, 30, 30], [1000, 1000, 1000],
            [EdgeLayer.Highway, EdgeLayer.MajorArterial, EdgeLayer.Highway],
            [new(0, 32, 32, 0, 8320, 8320, 60, homes, jobs, Industrial: 6000),
             new(1, 33, 32, 1, 8576, 8320, 20, homes / 3, 0)], new int[256, 256]);
        Zone[] zones = [new(0, 0, 0, 8320, 8320, 80, 40, jobs, 2, 500, [0, 1])];
        return NuisanceModel.Compute(city, graph, zones, [traffic, 90000, reverse]);
    }

    [Fact]
    public void Wind_reverses_asymmetry_and_industrial_dominance_matters_at_equal_job_count_in_industry()
    {
        var east = Sample(traffic: 12000);
        var west = Sample(traffic: 12000, wind: -1);
        var mixed = Sample(jobs: 120000);
        Assert.True(east.BlockIndPenalty[Center + 2] > east.BlockIndPenalty[Center - 2]);
        Assert.True(east.BlockHwyPenalty[Center + 1] > east.BlockHwyPenalty[Center - 1]);
        Assert.Equal(east.BlockIndPenalty[Center + 2], west.BlockIndPenalty[Center - 2], 12);
        Assert.Equal(east.BlockHwyPenalty[Center + 1], west.BlockHwyPenalty[Center - 1], 12);
        Assert.True(mixed.BlockIndPenalty[Center] < east.BlockIndPenalty[Center] / 20);
    }

    [Fact]
    public void Only_highway_flow_counts_and_both_directions_add_before_saturation()
    {
        var none = Sample();
        var light = Sample(traffic: 6000);
        var heavy = Sample(traffic: 12000);
        var both = Sample(traffic: 6000, reverse: 6000);
        Assert.Equal(0, none.BlockHwyPenalty[Center]);
        Assert.InRange(light.BlockHwyPenalty[Center], 1e-6, 0.07);
        Assert.True(heavy.BlockHwyPenalty[Center] > light.BlockHwyPenalty[Center]);
        Assert.Equal(heavy.BlockHwyPenalty[Center], both.BlockHwyPenalty[Center], 12);
        Assert.True(heavy.BlockDesirability[Center] < light.BlockDesirability[Center]);
    }

    [Fact]
    public void Reassigning_flow_clears_previous_traffic_without_changing_industry()
    {
        var fixture = SimulationOverlayTests.Fixture(false).Result;
        var city = new CityDocument(2048, 2048) { Year = 2019 };
        var graph = fixture.Graph;
        graph.Blocks[0] = graph.Blocks[0] with { Industrial = 5000, Jobs = 5000 };
        var model = new NuisanceModel(city, graph, fixture.Zones);
        const int block = 2 * 256 + 4;
        double original = model.Result.BlockDesirability[block];
        Assert.True(model.Result.BlockIndPenalty[block] > 0);
        Assert.Equal(0, model.Result.BlockHwyPenalty[0]);
        model.UpdateTraffic([12000, 12000]);
        Assert.True(model.Result.BlockHwyPenalty[0] > 0);
        Assert.True(model.Result.BlockDesirability[block] < original);
        model.UpdateTraffic([0, 0]);
        Assert.Equal(0, model.Result.BlockHwyPenalty[0]);
        Assert.Equal(original, model.Result.BlockDesirability[block]);
    }

    [Fact]
    public void Cleaner_eras_reduce_both_signals_and_zone_averaging_preserves_block_products()
    {
        var old = Sample(1920, traffic: 10000);
        var now = Sample(2019, traffic: 10000);
        var future = Sample(2055, traffic: 10000);
        Assert.True(old.BlockIndPenalty[Center] > now.BlockIndPenalty[Center]);
        Assert.True(now.BlockIndPenalty[Center] > future.BlockIndPenalty[Center]);
        Assert.True(old.BlockHwyPenalty[Center] > now.BlockHwyPenalty[Center]);
        Assert.True(now.BlockHwyPenalty[Center] > future.BlockHwyPenalty[Center]);
        double retained = (1 - now.BlockIndPenalty[Center]) * (1 - now.BlockHwyPenalty[Center]);
        Assert.Equal(1 - retained, now.BlockTotalNuisance[Center], 12);
        Assert.Equal((1 + now.BlockCoastBonus[Center]) * retained, now.BlockDesirability[Center], 12);
        Assert.Equal(0.75 * now.BlockDesirability[Center] + 0.25 * now.BlockDesirability[Center + 1], now.ZoneDesirability[0], 12);
        var uniform = Sample(homes: 0);
        Assert.Equal((uniform.BlockIndPenalty[Center] + uniform.BlockIndPenalty[Center + 1]) / 2, uniform.ZoneIndPenalty[0], 12);
    }

    [Fact]
    public void Parks_and_unbuilt_land_create_halos_but_ocean_and_built_land_do_not()
    {
        var park = Sample(park: true);
        Assert.True(park.BlockGreeneryBonus[Center + 256] > park.BlockGreeneryBonus[Center]);
        Assert.True(park.BlockGreeneryBonus[Center] > 0);
        Assert.Equal(0, park.BlockGreeneryBonus[Center + 5]);
        Assert.True(park.ZoneDesirability[0] > Sample().ZoneDesirability[0]);

        var meters = new float[129 * 129];
        meters[67 * 129 + 65] = 2;
        var city = new CityDocument(16384, 16384) { HalfBlockAltitudes = new(128, 129, 129, meters) };
        var graph = new UnifiedGraph([], [], [0], [], [], [], [], [], [], [], new int[256, 256]);
        var open = NuisanceModel.Compute(city, graph, [], []);
        Assert.Equal(0.75 * park.BlockGreeneryBonus[Center], open.BlockGreeneryBonus[Center], 12);
        Assert.Equal(0.16, open.BlockCoastBonus[Center], 12);
        Assert.Equal(0.16 * Math.Exp(-0.768 / 12), open.BlockCoastBonus[Center + 256], 12);
        city.Placements.Add(new(8192, 8448));
        var built = NuisanceModel.Compute(city, graph, [], []);
        Assert.Equal(0, built.BlockGreeneryBonus[Center]);
        meters[67 * 129 + 65] = 0;
        var flooded = NuisanceModel.Compute(city, graph, [], []);
        Assert.Equal(0.16, flooded.BlockCoastBonus[Center + 256], 12);
        Assert.True(built.BlockCoastBonus[Center + 256] < flooded.BlockCoastBonus[Center + 256]);
    }

    [Fact]
    public void Local_drop_rewards_a_hill_but_not_a_high_plateau()
    {
        var grid = Enumerable.Repeat(500f, 129 * 129).ToArray();
        var city = new CityDocument(16384, 16384) { HalfBlockAltitudes = new(128, 129, 129, grid) };
        var graph = new UnifiedGraph([], [], [0], [], [], [], [], [], [],
            [new(0, 32, 32, 0, 8320, 8320, 10, 5, 0)], new int[256, 256]);
        Zone[] zones = [new(0, 0, 0, 8320, 8320, 10, 5, 0, 1, 450, [0])];
        var plateau = NuisanceModel.Compute(city, graph, zones, []);
        Assert.Equal(0, plateau.BlockHillBonus[Center]);
        grid[67 * 129 + 67] = 410; // Diagonal drop of 90 metres.
        var hill = NuisanceModel.Compute(city, graph, zones, []);
        Assert.Equal(90 / Math.Sqrt(2), hill.BlockSlope[Center], 10);
        Assert.Equal(0.10 * (1 - Math.Exp(-Math.Sqrt(2))), hill.BlockHillBonus[Center], 10);
        Assert.Equal(hill.BlockHillBonus[Center], hill.ZoneHillBonus[0]);
        Assert.True(hill.ZoneDesirability[0] > plateau.ZoneDesirability[0]);
        Assert.Equal(hill.BlockSlope[Center], NuisanceModel.BlockSlopes(city.HalfBlockAltitudes)[Center]);
    }

    [Fact]
    public void Rasters_preserve_contrasts_inside_one_zone_and_mask_unbuilt_blocks()
    {
        var overlay = SimulationOverlayTests.Fixture(false);
        var env = overlay.Result.Nuisance;
        const int left = 2 * 256 + 4;
        env.BlockTotalNuisance[left] = 0.005;
        env.BlockTotalNuisance[left + 1] = 0.19;
        env.BlockDesirability[left] = 0.82;
        env.BlockDesirability[left + 1] = 1.16;
        var pollution = overlay.Raster(SimOverlayKind.PollutionNoise);
        var desirability = overlay.Raster(SimOverlayKind.Desirability);
        Assert.Equal(65536, pollution.Indices.Length);
        Assert.Equal(0, pollution.Indices[0]);
        Assert.Equal(0, desirability.Indices[0]);
        Assert.Equal(1, pollution.Indices[left]);
        Assert.Equal(6, pollution.Indices[left + 1]);
        Assert.Equal(1, desirability.Indices[left]);
        Assert.Equal(5, desirability.Indices[left + 1]);
        Assert.Equal(255, pollution.ToRgba()[4 * (left + 1) + 3]);
    }
}
