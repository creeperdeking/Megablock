using Xunit;

namespace Megablock.Tests;

public sealed class SurfaceRoadTests
{
    private const InfrastructureKind Road=InfrastructureKind.SurfaceRoad;

    private static EditorSession District()
    {
        var s=ReferenceCities.Start(4,2);
        ReferenceCities.Place(s,0,0,residents:500,homes:200);
        ReferenceCities.Place(s,3,0,offices:300,shops:50);
        s.UseInfrastructure(Road);
        return s;
    }

    private static BoulevardGraph Graph(EditorSession s) =>
        BoulevardGraph.FromParcels(TrafficDemand.CaptureParcels(s.City,s.Library),s.City.Traffic,s.ExitPlan(),s.City.PerimeterRoads);

    private static double Travel(BoulevardGraph g,int from=0,int to=1) => g.TimeTo(g.Route(from,false),to);

    [Fact]
    public void ConnectDistricts()
    {
        var s=District();
        var before=new TurnSnapshot(s.City,s.Library);
        var closed=before.Calculate(evolve:true);
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s))));
        Assert.Equal(0,closed.Review!.Filled);
        s.DrawingStreetLanes=1;
        Assert.True(s.TryTraceInfrastructure(251,132));
        Assert.True(s.TryTraceInfrastructure(770,128));
        Assert.True(s.FinishTrace());
        var graph=Graph(s);
        Assert.False(before.Current(s.City,s.Library));
        Assert.True(double.IsFinite(Travel(graph)));
        Assert.Equal(Travel(graph),Travel(graph,1,0),6);
        Assert.Equal(2,IntersectionModel.Build(graph).Length);
        var link=Assert.Single(graph.Links,l=>l.LengthMeters==1536 && l.From<l.To);
        Assert.Equal(1800,link.CapacityPerHour);
        Assert.Equal(1536*3.6/s.City.Traffic.BoulevardSpeedKmh,link.TimeSeconds,6);
        var snapshot=new TurnSnapshot(s.City,s.Library);
        var open=snapshot.Calculate(closed,evolve:true);
        Assert.True(open.Fractional && open.NetworkMode==NetworkMode.Spillback && open.Parameters!.ShoppingFeedback);
        Assert.True(open.Review!.Filled>0);
        Assert.InRange(open.Plan.Congestion!.MaxServiceExcess,0,1e-7);
        Assert.NotEqual(open.Expectations.Network,closed.Expectations.Network);
        s.DrawingStreetLanes=3;
        Assert.True(s.SetSurfaceLanes(s.City.Infrastructure.Links().Single()));
        Assert.False(snapshot.Current(s.City,s.Library));
        Assert.Equal(2,Graph(s).Links.Count(l=>l.CapacityPerHour==5400));
        Assert.True(s.TryUndo());
        Assert.Equal(graph.Links,Graph(s).Links);
        Assert.True(s.TryUndo());
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s))));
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
        Assert.True(double.IsFinite(Travel(g)));
        Assert.Equal(4,net.Links().Length);
        Assert.Contains(IntersectionModel.Build(g),j=>j.Approaches.Length==4);
        Assert.Equal(8,g.Links.Count(l=>Math.Abs(l.LengthMeters-768*Math.Sqrt(2))<1e-6));
        Assert.True(net.TryConnect(InfrastructureKind.Highway,384,0,384,1024));
        Assert.DoesNotContain(Graph(s).Links,l=>l.Kind==RoadKind.Ramp);
        var crossing=new HighwayExit(384,384,0,1,new(900,1800));
        Assert.True(s.ToggleHighwayExit(crossing));
        g=Graph(s);
        Assert.Equal(2,g.Links.Count(l=>l.Kind==RoadKind.Ramp));
        var ramp=g.Links.Single(l=>l.Kind==RoadKind.Ramp && l.CapacityPerHour==900);
        Assert.Equal(2,g.Outgoing[ramp.From].Count(i=>g.Links[i].Kind==RoadKind.Boulevard));
        Assert.Contains(g.Outgoing[ramp.To],i=>g.Links[i].Kind==RoadKind.Highway);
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
    public void NoParallelCapacity()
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
        Assert.True(double.IsFinite(Travel(graph)));
        Assert.False(s.City.Infrastructure.TryConnect(Road,768,256,1024,256,new(4,4)));
    }
}
