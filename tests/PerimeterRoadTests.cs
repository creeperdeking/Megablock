using Xunit;

namespace Megablock.Tests;

public sealed class PerimeterRoadTests
{
    private static readonly PerimeterRoad Shared = new(true, 256, 0, 256, 1);

    private static EditorSession Pair()
    {
        var s = new EditorSession(new CityDocument(1024, 1024));
        s.City.Placements.Add(new(0, 0));
        s.City.Placements.Add(new(256, 0));
        s.SetTool(PaintTool.Perimeter);
        return s;
    }

    [Fact]
    public void SharedEdge()
    {
        var s = Pair();
        var city = s.City;
        var parcels = MapParcels.CaptureParcels(city);
        var original = RoadGraph.FromParcels(parcels);
        Assert.Equal(7, PerimeterRoad.Edges(parcels, null).Count);
        Assert.DoesNotContain("perimeterRoads", ProjectStore.CityJson(city));
        var edge = Shared;
        foreach (int lanes in new[] { 2, 4, 3, 1 })
        {
            Assert.True(s.SetPerimeterLanes(edge, lanes));
            edge = edge with { Lanes = lanes };
            Assert.False(s.SetPerimeterLanes(edge, lanes));
            var graph = RoadGraph.FromParcels(parcels, null, city.PerimeterRoads);
            Assert.Equal(original.Nodes, graph.Nodes);
            Assert.Equal(original.Links.Length, graph.Links.Length);
            int changed = 0;
            for (int i = 0; i < graph.Links.Length; i++)
            {
                var l = graph.Links[i];
                if (graph.Nodes[l.From].XCells != 256 || graph.Nodes[l.To].XCells != 256)
                {
                    Assert.Equal(original.Links[i], l);
                    continue;
                }
                changed++;
                Assert.Equal(lanes, l.Lanes);
                Assert.Equal(original.Links[i].LengthMeters, l.LengthMeters, 6);
                Assert.Equal(i, graph.Links[l.Opposite].Opposite);
            }
            Assert.Equal(4, changed);
        }
        Assert.Empty(city.PerimeterRoads);
        Assert.True(s.TryUndo());
        Assert.Equal(3, Assert.Single(city.PerimeterRoads).Lanes);
        Assert.True(s.TryRedo());
        Assert.Empty(city.PerimeterRoads);
    }

    [Fact]
    public void An_unrelated_edit_keeps_an_arterial_across_unbuilt_blocks()
    {
        var s = Pair();
        var unbuilt = new PerimeterRoad(true, 768, 384, 640, 4);
        s.City.PerimeterRoads.Add(unbuilt);
        Assert.True(s.SetPerimeterLanes(Shared, 3));
        s.UseStamp();
        Assert.True(s.TryRemoveCityBlock(0, 0));
        Assert.Contains(unbuilt, s.City.PerimeterRoads);
    }

    [Fact]
    public void ExitCuts()
    {
        var s = Pair();
        Assert.True(s.SetPerimeterLanes(Shared, 3));
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 256, 64, 1024, 64));
        var graph = RoadGraph.FromParcels(MapParcels.CaptureParcels(s.City),
            s.ExitPlan(), s.City.PerimeterRoads);
        var shared = graph.Links.Where(l => l.Kind == RoadKind.Boulevard &&
            graph.Nodes[l.From].XCells == 256 && graph.Nodes[l.To].XCells == 256).ToArray();
        Assert.Equal(6, shared.Length);
        Assert.All(shared, l => Assert.Equal(3, l.Lanes));
        Assert.Equal(512 * EditorConstants.CellSizeMeters, shared.Sum(l => l.LengthMeters), 6);
        Assert.Contains(graph.Links, l => l.Kind == RoadKind.Ramp);
        Assert.True(s.SetPerimeterLanes(Shared with { Lanes = 3 }, 2));
        Assert.Equal(256, Assert.Single(s.ExitPlan().Exits).X);
    }

    [Fact]
    public void SavedWidths()
    {
        var s = Pair();
        Assert.True(s.SetPerimeterLanes(Shared, 4));
        var json = System.Text.Json.Nodes.JsonNode.Parse(ProjectStore.CityJson(s.City))!;
        var roads = json["perimeterRoads"]!.AsArray();
        roads.Add(roads[0]!.DeepClone());
        roads.Add(new PerimeterRoad(false, 0, 0, 256, 5));
        roads.Add("broken");
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(json.ToJsonString(), warnings);
        Assert.Equal(3, warnings.Count);
        Assert.Equal(s.City.PerimeterRoads, loaded.PerimeterRoads);
        // An offset block replaces both neighbours, removing the shared edge.
        Assert.True(StampRules.TryPlaceIntoCity(s.City, 128, 0, out _));
        Assert.Empty(s.City.PerimeterRoads);
    }

    [Fact]
    public void CrossingRetainsEachApproachWidth()
    {
        MapParcel[] blocks = [new(0,0,256,256), new(256,0,256,256),
            new(0,256,256,256), new(256,256,256,256)];
        var graph = RoadGraph.FromParcels(blocks, null,
            [Shared with { Lanes = 2 }, new(true, 256, 256, 512, 3)]);
        var crossing = Array.FindIndex(graph.Nodes, n => n.XCells == 256 && n.YCells == 256);
        Assert.Equal(new[] { 1, 1, 2, 3 }, graph.Incoming[crossing].Select(i => graph.Links[i].Lanes).Order());
    }

    [Fact]
    public void PartialFrontage()
    {
        var s = Pair();
        s.City.Placements.Add(new(0, 256));
        Assert.False(s.SetPerimeterLanes(Shared with { End = 512 }, 3));
        Assert.False(s.SetPerimeterLanes(Shared, 0));
        Assert.True(s.SetPerimeterLanes(Shared, 3));
        Assert.True(s.SetPerimeterLanes(new(true, 256, 256, 512, 1), 3));
        Assert.Equal(new PerimeterRoad(true, 256, 0, 512, 3), Assert.Single(s.City.PerimeterRoads));
        Assert.True(s.SetPerimeterLanes(Shared with { Lanes = 3 }, 2));
        s.UseStamp();
        Assert.True(s.TryRemoveCityBlock(0, 256));
        Assert.True(s.TryRemoveCityBlock(0, 0));
        Assert.Equal(Shared with { Lanes = 2 }, Assert.Single(s.City.PerimeterRoads));
        Assert.True(s.TryRemoveCityBlock(256, 0));
        Assert.Empty(s.City.PerimeterRoads);
        Assert.True(s.TryUndo());
        Assert.Equal(Shared with { Lanes = 2 }, Assert.Single(s.City.PerimeterRoads));
    }
}
