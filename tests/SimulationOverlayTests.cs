using Megablock.Sim;
using Xunit;

namespace Megablock.Tests;

public class SimulationOverlayTests
{
    [Fact]
    public void Legacy_masks_expand_transport_and_marked_masks_round_trip()
    {
        Assert.Equal(MapLayers.All, MapLayers.FromMask(-2));
        for (int mask = 0; mask < 64; mask++)
        {
            var layers = MapLayers.FromMask(mask);
            Assert.Equal(2048 | (mask & 31) | ((mask & 32) == 0 ? 0 : 992), layers.ToMask());
        }
        for (int mask = 0; mask < 1024; mask++)
        {
            var layers = MapLayers.FromMask(1024 | mask);
            Assert.Equal(2048 | mask, layers.ToMask());
            Assert.False(layers.Zoning || layers.Reference);
            foreach (var layer in Enum.GetValues<MapLayer>())
            {
                Assert.Equal((mask & (1 << (int)layer)) != 0, layers[layer]);
                Assert.Equal(layers, layers.With(layer, !layers[layer]).With(layer, layers[layer]));
            }
        }
        for (int bits = 0; bits < 4096; bits++)
        {
            int mask = 2048 | (bits & 2047) | ((bits & 2048) << 1);
            var layers = MapLayers.FromMask(mask);
            Assert.Equal(mask, layers.ToMask());
            Assert.Equal((bits & 1024) != 0, layers.Zoning);
            Assert.Equal((bits & 2048) != 0, layers.Reference);
            foreach (var layer in Enum.GetValues<MapLayer>())
                Assert.Equal(mask ^ (1 << (int)layer), layers.With(layer, !layers[layer]).ToMask());
        }
        Assert.Equal(MapLayers.Minimal, MapLayers.FromMask(1024 | 1 | 16 | 32 | 256));
    }

    [Fact]
    public void Snapshot_owns_every_editable_collection_and_nested_array()
    {
        var city = new CityDocument(1024, 1024)
        {
            Year = 2019, Policy = new(BikeAccessShare: 0.6),
            HalfBlockAltitudes = new(128, 2, 1, [5, 6])
        };
        city.Placements.Add(new(0, 0) { Source = new(100, 50, 20, 0, 0, 0, 0) });
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128));
        city.HighwayJunctions.Add(new(128, 128, HighwayJunctionKind.Connected, [new(0, 1, 2)]));
        city.PerimeterRoads.Add(new(true, 256, 0, 256, 2));
        city.Gateways.Add(new("Port", CityGatewayKind.Seaport, 128, 256, 3));
        var snapshot = city.Snapshot();
        city.Placements.Clear();
        city.Infrastructure.Restore([], []);
        city.HighwayJunctions[0].Turns![0] = default;
        city.HighwayJunctions.Clear();
        city.PerimeterRoads.Clear();
        city.Gateways.Clear();
        city.HalfBlockAltitudes.Meters[0] = 50;
        city.Policy = CityPolicy.Default;
        city.Year++;
        Assert.Equal(2019, snapshot.Year);
        Assert.Equal(100, Assert.Single(snapshot.Placements).Source!.Residents);
        Assert.Equal(2, snapshot.Infrastructure.Nodes.Count);
        Assert.Single(snapshot.Infrastructure.Edges);
        Assert.Equal(2, Assert.Single(snapshot.HighwayJunctions).Turns![0].Lanes);
        Assert.Single(snapshot.PerimeterRoads);
        Assert.Equal(3, Assert.Single(snapshot.Gateways).CapacityWeight);
        Assert.Equal(5, snapshot.HalfBlockAltitudes!.Meters[0]);
        Assert.Equal(0.6, snapshot.Policy.BikeAccessShare);
    }

    // Two neighbouring blocks, optionally merged, with the right block first in the split run.
    internal static SimulationOverlay Fixture(bool split)
    {
        var blocks = new BlockInfo[]
        {
            new(0, 4, 2, 0, 1152, 640, 20, 10, 4),
            new(1, 5, 2, 1, 1408, 640, 40, 20, 6)
        };
        var grid = new int[256, 256];
        grid[5, 2] = 1;
        var graph = new UnifiedGraph([100, 200, 300], [50, 50, 50], [0, 1, 2, 2],
            [0, 1], [1, 2], [300, 300], [30, 30], [1000, 1000],
            [EdgeLayer.Highway, split ? EdgeLayer.MajorArterial : EdgeLayer.Highway], blocks, grid);
        Zone[] zones = split
            ? [new(0, 1, 1, 1408, 640, 40, 20, 6, 1, 500, [1]),
               new(1, 0, 0, 1152, 640, 20, 10, 4, 1, 500, [0])]
            : [new(0, 0, 0, 1280, 640, 60, 30, 10, 2, 500, [0, 1])];
        var assignment = new AssignmentResult([600, 800], [], [], [], 0, 0, 0, 0);
        double[][] Matrix(double value) => Enumerable.Range(0, 6)
            .Select(_ => Enumerable.Repeat(value, zones.Length * zones.Length).ToArray()).ToArray();
        var mm = new MultiModeResult([], Matrix(1.0 / 6), Matrix(30), split ? [0.9, 0.6] : [0.75],
            [], [], [], [], [], 0);
        var housing = new MarketEquilibrium(split ? [500, 300] : [400], [1, 1], [], [], [], [],
            split ? [0, 30, 800, 0] : [830], [100, 100], 0, 0, 0);
        var freight = new FreightResult([], [], [], [], [1, 1], [1, 1], 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return new(new CitySimulationResult(graph, zones, [], assignment, mm, housing,
            new([], [], [], [], 0, 0, 0, 0), freight, [], 30, 10, 0.75, [], 0, 0, 0, 400, 0,
            new NuisanceResult(zones.Length)));
    }

    [Theory]
    [InlineData(SimOverlayKind.RentDiff, "$/room/mo")]
    [InlineData(SimOverlayKind.CarOwnDiff, "pp")]
    public void Block_diffs_follow_geography_when_zones_split_or_merge(SimOverlayKind kind, string unit)
    {
        var split = Fixture(true);
        var merged = Fixture(false);
        var map = split.Raster(kind, baseline: merged);
        const int left = 2 * 256 + 4;
        Assert.Equal(65536, map.Indices.Length);
        Assert.Contains(unit, map.Legend.Title);
        Assert.Equal(1, map.Indices[left]);
        Assert.Equal(5, map.Indices[left + 1]);
        var rgba = map.ToRgba();
        Assert.Equal(0, rgba[0 * 4 + 3]);
        Assert.Equal(255, rgba[left * 4 + 3]);
        Assert.True(rgba[left * 4 + 2] > rgba[left * 4]);
        Assert.True(rgba[left * 4 + 4] > rgba[left * 4 + 6]);
        var reverse = merged.Raster(kind, baseline: split);
        Assert.Equal(5, reverse.Indices[left]);
        Assert.Equal(1, reverse.Indices[left + 1]);
        var previous = merged.PreviousStats(0, split)!;
        Assert.Equal(400, previous.Rent);
        Assert.Equal(30, previous.Homes);
    }

    [Fact]
    public void Commutes_use_the_selected_column_for_origins_and_row_for_destinations()
    {
        var data = Fixture(true);
        Assert.Equal(0, data.BusiestZone);
        Assert.Equal(50, data.Zones[0].TransitShare, 5);
        Assert.Equal(30, data.Zones[0].CommuteMin, 5);
        Assert.Equal(5, data.Raster(SimOverlayKind.CommuteOrigins, 0).Indices[516]);
        Assert.Equal(3, data.Raster(SimOverlayKind.CommuteDestinations, 0).Indices[516]);
    }

    [Fact]
    public void Peak_direction_uses_vc_for_traffic_and_largest_signed_change_for_diffs()
    {
        var current = Fixture(false);
        var baseline = Fixture(false);
        foreach (var data in new[] { current, baseline })
        {
            data.Result.Graph.To[1] = 0;
            data.Result.Graph.CapacityPerHour[0] = 500;
            data.Result.Graph.CapacityPerHour[1] = 2000;
        }
        // 600/500 beats 800/2000, despite having fewer vehicles.
        var peak = Assert.Single(current.Flows(null).Lines);
        Assert.Equal(100, peak.Edge.X0);
        Assert.Equal(SimulationOverlay.TrafficColor(1.2), peak.Color);

        baseline.Result.Assignment.EdgeFlow[0] = 300;
        baseline.Result.Assignment.EdgeFlow[1] = 1500;
        var (lines, legend) = current.Flows(baseline);
        var loss = Assert.Single(lines);
        Assert.Equal(200, loss.Edge.X0);
        Assert.Equal(legend.Swatches[0].Color, loss.Color);
        Assert.Equal(legend.Swatches[4].Color, Assert.Single(baseline.Flows(current).Lines).Color);
    }

    [Fact]
    public void Flow_diff_keeps_removed_and_added_layers_at_identical_coordinates()
    {
        var data = Fixture(true);
        var (lines, legend) = data.Flows(Fixture(false));
        Assert.Contains("veh/h", legend.Title);
        Assert.Equal(3, lines.Length);
        Assert.Equal(legend.Swatches[2].Color, lines.Single(l => l.Edge.X0 == 100).Color);
        Assert.Equal(legend.Swatches[0].Color, lines.Single(l => l.Edge.X0 == 200 && l.Edge.Layer == EdgeLayer.Highway).Color);
        Assert.Equal(legend.Swatches[4].Color, lines.Single(l => l.Edge.Layer == EdgeLayer.MajorArterial).Color);
        Assert.Contains("v/c", data.Flows(null).Legend.Title);
        Assert.Equal(0x2f9e44, SimulationOverlay.TrafficColor(0.59).ToArgb() & 0xffffff);
        Assert.Equal(0xf08c00, SimulationOverlay.TrafficColor(0.6).ToArgb() & 0xffffff);
        Assert.Equal(0xe03131, SimulationOverlay.TrafficColor(0.95).ToArgb() & 0xffffff);
        Assert.Equal(0xe03131, SimulationOverlay.TrafficColor(1.35).ToArgb() & 0xffffff);
        Assert.Equal(0x862e9c, SimulationOverlay.TrafficColor(1.36).ToArgb() & 0xffffff);
    }
}
