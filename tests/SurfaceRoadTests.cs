using Xunit;

namespace Megablock.Tests;

public sealed class SurfaceRoadTests
{
    private const InfrastructureKind Road=InfrastructureKind.SurfaceRoad;

    private static EditorSession District()
    {
        var s=new EditorSession(new CityDocument(1024,1024));
        s.City.Placements.Add(new(0,0));
        s.City.Placements.Add(new(768,0));
        s.UseInfrastructure(Road);
        return s;
    }

    private static RoadGraph Graph(EditorSession s) =>
        RoadGraph.FromParcels(MapParcels.CaptureParcels(s.City),s.ExitPlan(),s.City.PerimeterRoads);

    [Fact]
    public void ConnectDistricts()
    {
        var s=District();
        Assert.False(HighwayTests.CanReach(Graph(s)));
        s.DrawingStreetLanes=1;
        Assert.True(s.TryTraceInfrastructure(251,132));
        Assert.True(s.TryTraceInfrastructure(770,128));
        Assert.True(s.FinishTrace());
        var graph=Graph(s);
        Assert.True(HighwayTests.CanReach(graph));
        Assert.True(HighwayTests.CanReach(graph, 1, 0));
        Assert.Equal(2,graph.Incoming.Count(edges => edges.Length >= 3));
        var segment = Assert.Single(graph.Links, link => link.LengthMeters == 1536 && link.From < link.To);
        Assert.Equal(1, segment.Lanes);
        s.DrawingStreetLanes = 4;
        Assert.True(s.SetSurfaceLanes(s.City.Infrastructure.Links().Single()));
        var widened = Graph(s).Links.Where(link => link.LengthMeters == segment.LengthMeters).ToArray();
        Assert.Equal(2, widened.Length);
        Assert.All(widened, link => Assert.Equal(4, link.Lanes));
        Assert.True(s.TryUndo());
        Assert.Equal(graph.Links,Graph(s).Links);
        Assert.True(s.TryUndo());
        Assert.False(HighwayTests.CanReach(Graph(s)));
        Assert.True(s.TryRedo());
        Assert.Equal(graph.Links,Graph(s).Links);
    }

    [Fact]
    public void DiagonalsAndRamps()
    {
        var s=District();
        var net=s.City.Infrastructure;
        Assert.True(net.TryConnect(Road,256,256,768,768,new(1,1)));
        Assert.True(net.TryConnect(Road,256,768,768,256,new(3,3)));
        var g=Graph(s);
        Assert.True(HighwayTests.CanReach(g));
        Assert.Equal(4,net.Links().Length);
        Assert.Contains(g.Incoming, edges => edges.Length == 4);
        Assert.Equal(8,g.Links.Count(l=>Math.Abs(l.LengthMeters-768*Math.Sqrt(2))<1e-6));
        Assert.True(net.TryConnect(InfrastructureKind.Highway,384,0,384,1024));
        var crossing = Assert.Single(s.ExitPlan().Exits);
        Assert.Equal((384d, 384d), (crossing.X, crossing.Y));
        g=Graph(s);
        Assert.Equal(2,g.Links.Count(l=>l.Kind==RoadKind.Ramp));
        var ramp = Assert.Single(g.Links, link => link.Kind == RoadKind.Ramp &&
            g.Outgoing[link.To].Any(i => g.Links[i].Kind == RoadKind.Highway));
        Assert.Equal(2,g.Outgoing[ramp.From].Count(i=>g.Links[i].Kind==RoadKind.Boulevard));
        Assert.Equal(ramp.From, g.Links[ramp.Opposite].To);
        var warnings=new List<string>();
        var loaded=ProjectStore.ParseCity(ProjectStore.CityJson(s.City),warnings);
        Assert.Empty(warnings);
        Assert.Equal(net.Links(),loaded.Infrastructure.Links());
        Assert.Equal(crossing,Assert.Single(new EditorSession(loaded).ExitPlan().Exits));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(256,256));
        Assert.DoesNotContain(crossing, s.ExitPlan().Exits);
        Assert.True(s.TryUndo());
        Assert.Equal(g.Links,Graph(s).Links);
    }

    [Fact]
    public void BulkAndIncrementalCrossingsAgreeAcrossBucketBoundaries()
    {
        var bulk = new InfrastructureNetwork();
        var drawn = new InfrastructureNetwork();
        InfrastructureLink[] links =
        [
            new(Road, 0, 0, 4096, 4096, new(3, 3)),
            new(Road, 0, 2048, 4096, 2048, new(2, 2)),
            new(Road, 3072, 0, 3072, 3072, new(4, 4)),
            new(InfrastructureKind.Highway, 0, 0, 4096, 4096)
        ];
        foreach (var r in links)
        {
            Assert.True(bulk.AddEdge(r.Kind, r.X0, r.Y0, r.X1, r.Y1, r.Lanes));
            Assert.True(drawn.TryConnect(r.Kind, r.X0, r.Y0, r.X1, r.Y1, r.Lanes));
        }
        bulk.SplitCrossings();
        bulk.MergeStraightRuns();
        Assert.Equal(8, bulk.Edges.Count(e => e.Kind == Road));
        Assert.Single(bulk.Edges, e => e.Kind == InfrastructureKind.Highway);
        Assert.True(bulk.Links().ToHashSet().SetEquals(drawn.Links()));
        Assert.False(drawn.TryConnect(Road, 1024, 1024, 4096, 4096));
        var all = drawn.Links();
        foreach (var layout in InfrastructureOffset.PrepareAll(all))
            Assert.Equal(InfrastructureOffset.Stroke(layout.Link, all, 11, 128),
                InfrastructureOffset.Stroke(layout, 11, 128));
    }

    [Fact]
    public void RoadsCanCrossBlocksAndFollowFrontages()
    {
        var s=District();
        Assert.True(s.TryTraceInfrastructure(0,128));
        Assert.True(s.TryTraceInfrastructure(256,128));
        Assert.True(s.FinishTrace());
        Assert.True(s.TryTraceInfrastructure(256,256));
        Assert.True(s.TryTraceInfrastructure(0,256));
        Assert.True(s.FinishTrace());
        Assert.True(s.TryTraceInfrastructure(256,256));
        Assert.True(s.TryTraceInfrastructure(768,256));
        Assert.False(s.TryTraceInfrastructure(384,256));
        Assert.True(s.FinishTrace());
        Assert.True(StampRules.CanPlaceIntoCity(s.City,256,128,out _));
        Assert.True(StampRules.TryPlaceIntoCity(s.City,256,0,out _));
        Assert.NotNull(SurfaceRoad.Check(new(Road,-128,0,128,0),s.City));
        Assert.NotNull(SurfaceRoad.Check(new(Road,0,0,1152,1152),s.City));
        Assert.NotNull(SurfaceRoad.Check(new(Road,0,0,128,256),s.City));
        Assert.False(s.City.Infrastructure.TryConnect(Road,0,0,1152,1152));
        Assert.False(s.City.Infrastructure.TryConnect(Road,0,0,128,256));
        Assert.False(s.City.Infrastructure.TryConnect(Road,512,256,1024,256));
        var graph=Graph(s);
        Assert.Equal(graph.Links.Length,graph.Links.Select(l=>(l.From,l.To)).Distinct().Count());
        Assert.True(HighwayTests.CanReach(graph));
        Assert.False(s.City.Infrastructure.TryConnect(Road,768,256,1024,256,new(5,5)));
    }
}
