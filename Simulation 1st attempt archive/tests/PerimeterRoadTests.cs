using Xunit;

namespace Megablock.Tests;

public sealed class PerimeterRoadTests
{
    private static readonly PerimeterRoad Shared = new(true, 256, 0, 256, 2);

    private static EditorSession Pair()
    {
        var s = new EditorSession(new CityDocument(1024, 1024));
        s.Library.Add(new BlockTemplate("square", "Square", 256, 256));
        s.City.Placements.Add(new("square", 0, 0));
        s.City.Placements.Add(new("square", 256, 0));
        s.SetMode(EditorMode.City);
        s.SetTool(PaintTool.Perimeter);
        return s;
    }

    [Fact]
    public void SharedEdge()
    {
        var s = Pair();
        var city = s.City;
        var parcels = TrafficDemand.CaptureParcels(city, s.Library);
        var original = BoulevardGraph.FromParcels(parcels, city.Traffic);
        Assert.Equal(7, PerimeterRoad.Edges(parcels, null).Count);
        Assert.DoesNotContain("perimeterRoads", ProjectStore.CityJson(city));
        var input = new TurnSnapshot(city, s.Library);
        var edge = Shared;
        foreach (int lanes in new[] { 1, 3, 2 })
        {
            Assert.True(s.SetPerimeterLanes(edge, lanes));
            edge = edge with { Lanes = lanes };
            Assert.False(s.SetPerimeterLanes(edge, lanes));
            Assert.Equal(lanes == 2, input.Current(city, s.Library));
            var graph = BoulevardGraph.FromParcels(parcels, city.Traffic, null, city.PerimeterRoads);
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
                Assert.Equal(1800d * lanes, l.CapacityPerHour, 6);
                Assert.Equal(original.Links[i].TimeSeconds, l.TimeSeconds, 6);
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
    public void ExitCuts()
    {
        var s = Pair();
        Assert.True(s.SetPerimeterLanes(Shared, 3));
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 64, 1024, 64));
        Assert.True(s.ToggleHighwayExit(new(256,64,1,0)));
        var graph = BoulevardGraph.FromParcels(TrafficDemand.CaptureParcels(s.City, s.Library),
            s.City.Traffic, s.ExitPlan(), s.City.PerimeterRoads);
        var shared = graph.Links.Where(l => l.Kind == RoadKind.Boulevard &&
            graph.Nodes[l.From].XCells == 256 && graph.Nodes[l.To].XCells == 256).ToArray();
        Assert.Equal(6, shared.Length);
        Assert.All(shared, l => Assert.Equal(5400, l.CapacityPerHour));
        Assert.Equal(512 * SimConstants.CellSizeMeters, shared.Sum(l => l.LengthMeters), 6);
        Assert.Contains(graph.Links, l => l.Kind == RoadKind.Ramp && l.CapacityPerHour == 1800);
        Assert.True(s.SetPerimeterLanes(Shared with { Lanes = 3 }, 2));
        Assert.Single(s.City.HighwayExits);
    }

    [Fact]
    public void SavedWidths()
    {
        var s = Pair();
        Assert.True(s.SetPerimeterLanes(Shared, 1));
        var json = System.Text.Json.Nodes.JsonNode.Parse(ProjectStore.CityJson(s.City))!;
        var roads = json["perimeterRoads"]!.AsArray();
        roads.Add(roads[0]!.DeepClone());
        roads.Add(new PerimeterRoad(false, 0, 0, 256, 4));
        roads.Add("broken");
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(json.ToJsonString(), warnings);
        Assert.Equal(3, warnings.Count);
        Assert.Equal(s.City.PerimeterRoads, loaded.PerimeterRoads);
        s.Library.Add(new BlockTemplate("double", "Double", 512, 256));
        Assert.True(StampRules.TryPlaceIntoCity(s.City, s.Library, "double", 0, 0, out _));
        Assert.Empty(s.City.PerimeterRoads);
    }

    [Fact]
    public void SignalService()
    {
        TrafficParcel[] blocks = [new(0,0,256,256,0,0,0), new(256,0,256,256,0,0,0),
            new(0,256,256,256,0,0,0), new(256,256,256,256,0,0,0)];
        var graph = BoulevardGraph.FromParcels(blocks, new(), null,
            [Shared with { Lanes = 1 }, new(true, 256, 256, 512, 3)]);
        var crossing = IntersectionModel.Build(graph).Single(j => j.Approaches.Length == 4);
        var service = IntersectionModel.SignalService(crossing, _ => (0, 450));
        var narrow = service.Single(a => a.ThroughLanes == 1);
        var wide = service.Single(a => a.ThroughLanes == 3);
        var other = service.First(a => a.ThroughLanes == 2);
        Assert.Equal(narrow.ThroughGreen, wide.ThroughGreen, 6);
        Assert.Equal(2, narrow.ThroughGreen / other.ThroughGreen, 6);
        Assert.Equal(3, wide.ThroughCapacity(1800) / narrow.ThroughCapacity(1800), 6);
    }

    [Fact]
    public void PartialFrontage()
    {
        var s = Pair();
        s.Library.Add(new BlockTemplate("long", "Long", 256, 512));
        s.City.Placements[0] = new("long", 0, 0);
        Assert.False(s.SetPerimeterLanes(Shared with { End = 512 }, 3));
        Assert.False(s.SetPerimeterLanes(Shared, 0));
        Assert.True(s.SetPerimeterLanes(Shared, 3));
        Assert.True(s.SetPerimeterLanes(new(true, 256, 256, 512, 2), 3));
        Assert.Equal(new PerimeterRoad(true, 256, 0, 512, 3), Assert.Single(s.City.PerimeterRoads));
        Assert.True(s.SetPerimeterLanes(Shared with { Lanes = 3 }, 1));
        s.UseStamp("square");
        Assert.True(s.TryRemoveCityBlock(0, 0));
        Assert.Equal(Shared with { Lanes = 1 }, Assert.Single(s.City.PerimeterRoads));
        Assert.True(s.TryRemoveCityBlock(256, 0));
        Assert.Empty(s.City.PerimeterRoads);
        Assert.True(s.TryUndo());
        Assert.Equal(Shared with { Lanes = 1 }, Assert.Single(s.City.PerimeterRoads));
    }
}
