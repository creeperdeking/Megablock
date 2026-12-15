using Xunit;

namespace Megablock.Tests;

public sealed class SurfaceRoadTests
{
    private const InfrastructureKind Road=InfrastructureKind.SurfaceRoad;

    private static EditorSession District()
    {
        var s=new EditorSession(new CityDocument(1024,1024));
        s.Library.Add(new BlockTemplate("square","Square",256,256));
        s.City.Placements.Add(new("square",0,0));
        s.City.Placements.Add(new("square",768,0));
        s.SetMode(EditorMode.City);
        s.UseInfrastructure(Road);
        return s;
    }

    private static RoadGraph Graph(EditorSession s) =>
        RoadGraph.FromParcels(MapParcels.CaptureParcels(s.City,s.Library),s.ExitPlan(),s.City.PerimeterRoads);

    [Fact]
    public void ConnectDistricts()
    {
        var s=District();
        Assert.False(RoadChecks.CanReach(Graph(s)));
        s.DrawingStreetLanes=1;
        Assert.True(s.TryTraceInfrastructure(251,132));
        Assert.True(s.TryTraceInfrastructure(770,128));
        Assert.True(s.FinishTrace());
        var graph=Graph(s);
        Assert.True(RoadChecks.CanReach(graph));
        Assert.True(RoadChecks.CanReach(graph, 1, 0));
        Assert.Equal(2,graph.Incoming.Count(edges => edges.Length >= 3));
        var segment = Assert.Single(graph.Links, link => link.LengthMeters == 1536 && link.From < link.To);
        Assert.Equal(1, segment.Lanes);
        s.DrawingStreetLanes = 3;
        Assert.True(s.SetSurfaceLanes(s.City.Infrastructure.Links().Single()));
        var widened = Graph(s).Links.Where(link => link.LengthMeters == segment.LengthMeters).ToArray();
        Assert.Equal(2, widened.Length);
        Assert.All(widened, link => Assert.Equal(3, link.Lanes));
        Assert.True(s.TryUndo());
        Assert.Equal(graph.Links,Graph(s).Links);
        Assert.True(s.TryUndo());
        Assert.False(RoadChecks.CanReach(Graph(s)));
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
        Assert.True(RoadChecks.CanReach(g));
        Assert.Equal(4,net.Links().Length);
        Assert.Contains(g.Incoming, edges => edges.Length == 4);
        Assert.Equal(8,g.Links.Count(l=>Math.Abs(l.LengthMeters-768*Math.Sqrt(2))<1e-6));
        Assert.True(net.TryConnect(InfrastructureKind.Highway,384,0,384,1024));
        Assert.DoesNotContain(Graph(s).Links,l=>l.Kind==RoadKind.Ramp);
        var crossing=new HighwayExit(384,384,0,1,new(900,1800));
        Assert.True(s.ToggleHighwayExit(crossing));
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
        Assert.Equal(crossing,Assert.Single(loaded.HighwayExits));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(256,256));
        Assert.Empty(s.City.HighwayExits);
        Assert.True(s.TryUndo());
        Assert.Equal(g.Links,Graph(s).Links);
    }

    [Fact]
    public void OverlappingStreetAndFrontageDoNotDuplicateLinks()
    {
        var s=District();
        Assert.True(s.TryTraceInfrastructure(0,128));
        Assert.False(s.TryTraceInfrastructure(256,128));
        s.CancelTrace();
        Assert.True(s.TryTraceInfrastructure(256,256));
        Assert.False(s.TryTraceInfrastructure(0,256));
        Assert.True(s.TryTraceInfrastructure(768,256));
        Assert.False(s.TryTraceInfrastructure(384,256));
        Assert.True(s.FinishTrace());
        string id=s.City.Placements[0].TemplateId;
        Assert.False(StampRules.CanPlaceIntoCity(s.City,s.Library,id,256,128,out _));
        Assert.True(StampRules.TryPlaceIntoCity(s.City,s.Library,id,256,0,out _));
        var graph=Graph(s);
        Assert.Equal(graph.Links.Length,graph.Links.Select(l=>(l.From,l.To)).Distinct().Count());
        Assert.True(RoadChecks.CanReach(graph));
        Assert.False(s.City.Infrastructure.TryConnect(Road,768,256,1024,256,new(4,4)));
    }
}
