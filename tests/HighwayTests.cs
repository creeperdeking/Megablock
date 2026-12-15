using Xunit;

namespace Megablock.Tests;

public sealed class HighwayTests
{
    private static readonly HighwayExit West = new(256,128,1,0), East = new(768,128,1,0);

    private static EditorSession Corridor(bool fill = false)
    {
        var city = new CityDocument(2048, 2048);
        var s = new EditorSession(city);
        s.SetMode(EditorMode.City);
        s.Library.Add(new BlockTemplate("block", "Block", 256, 256));
        city.Placements.Add(new("block", 0, 0));
        city.Placements.Add(new("block", 768, 0));
        if (fill)
        {
            city.Placements.Add(new("block",256,0));
            city.Placements.Add(new("block",512,0));
        }
        return s;
    }

    private static RoadGraph Graph(EditorSession s) =>
        RoadGraph.FromParcels(MapParcels.CaptureParcels(s.City,s.Library),s.ExitPlan());

    [Fact]
    public void HighwayConnectsBothBlocksOnlyWithBothExits()
    {
        var s = Corridor();
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128));
        Assert.False(RoadChecks.CanReach(Graph(s)));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.False(RoadChecks.CanReach(Graph(s)));
        Assert.True(s.ToggleHighwayExit(East));
        var graph = Graph(s);
        Assert.True(RoadChecks.CanReach(graph));
        Assert.True(RoadChecks.CanReach(graph, 1, 0));
        Assert.Equal(4, graph.Links.Count(link => link.Kind == RoadKind.Ramp));
        Assert.All(graph.Links.Where(link => link.Kind == RoadKind.Highway),
            link => Assert.Equal(HighwayLanes.Standard.Forward, link.Lanes));
        Assert.True(s.ToggleHighwayExit(East));
        Assert.False(RoadChecks.CanReach(Graph(s)));
    }

    [Fact]
    public void Spacing()
    {
        var s = Corridor();
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128));
        Assert.False(s.ToggleHighwayExit(new(128,128,1,0)));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.False(s.ToggleHighwayExit(new(0,128,1,0))); // 768 m
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(s.TryUndo());
        Assert.Single(s.City.HighwayExits);
        Assert.True(s.TryRedo());
        Assert.Equal(2,s.City.HighwayExits.Count);
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(512,128));
        Assert.Empty(s.City.HighwayExits);
        Assert.True(s.TryUndo());
        Assert.Equal(2,s.City.HighwayExits.Count);

        // A 128-cell bend on each side still totals only 768 m.
        var bend = Corridor();
        var road = bend.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,128,128);
        road.TryConnect(InfrastructureKind.Highway,128,128,128,384);
        Assert.True(bend.ToggleHighwayExit(new(0,128,1,0)));
        Assert.False(bend.ToggleHighwayExit(new(128,256,0,1)));
        // Connecting separate levels must not silently erase the second exit.
        var cross = Corridor(fill:true);
        cross.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        cross.City.Infrastructure.TryConnect(InfrastructureKind.Highway,384,0,384,512);
        Assert.True(cross.ToggleHighwayExit(West));
        Assert.True(cross.ToggleHighwayExit(new(384,256,0,1)));
        Assert.False(cross.SetHighwayJunction(384,128,HighwayJunctionKind.Connected));
        Assert.Empty(cross.City.HighwayJunctions);
        Assert.Equal(2,cross.City.HighwayExits.Count);
        Assert.True(cross.TryUndo());
        Assert.Single(cross.City.HighwayExits);

        // A single diagonal across a 768 m block exceeds 800 m.
        var diagonal = Corridor();
        diagonal.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,0,256,256);
        Assert.True(diagonal.ToggleHighwayExit(new(0,0,1,1)));
        Assert.True(diagonal.ToggleHighwayExit(new(256,256,1,1)));
        Assert.Equal(768*Math.Sqrt(2),Graph(diagonal).Links.First(l => l.Kind==RoadKind.Highway).LengthMeters,6);
    }

    [Fact]
    public void Junction()
    {
        var s = Corridor();
        s.City.Placements.Add(new("block",384,768));
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        Assert.True(RoadChecks.CanReach(Graph(s)));
        Assert.False(RoadChecks.CanReach(Graph(s), 0, 2));
        Assert.True(s.SetHighwayJunction(512,128,HighwayJunctionKind.Connected));
        Assert.True(RoadChecks.CanReach(Graph(s), 0, 2));
    }

    [Fact]
    public void DirectionalInterchange()
    {
        var s = Corridor();
        s.City.Placements[1] = new("block",384,768);
        s.City.Placements.Add(new("block",768,0));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128,new(5,4));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        var baseline = Graph(s);
        Assert.True(RoadChecks.CanReach(baseline, 0, 2));
        Assert.False(RoadChecks.CanReach(baseline));
        HighwayTurn south = new(4,2,2), west = new(2,4,1);
        Assert.True(s.SetHighwayTurns(512,128,[south]));
        var oneWay = Graph(s);
        Assert.True(RoadChecks.CanReach(oneWay));
        Assert.False(RoadChecks.CanReach(oneWay, 1, 0));
        Assert.True(RoadChecks.CanReach(oneWay, 0, 2));
        Assert.Single(oneWay.Links, l => l.Kind == RoadKind.Connector);
        Assert.True(s.SetHighwayTurns(512,128,[south,west]));
        var links = Graph(s).Links;
        var turns = Enumerable.Range(0,links.Length).Where(i=>links[i].Kind==RoadKind.Connector).ToArray();
        Assert.Equal(2,turns.Length);
        int outbound = turns.Single(i => links[i].Lanes == south.Lanes);
        Assert.Equal(west.Lanes, links[links[outbound].Opposite].Lanes);
        Assert.True(RoadChecks.CanReach(Graph(s), 0, 2));
        Assert.True(s.TryUndo());
        Assert.False(RoadChecks.CanReach(Graph(s), 1, 0));
        Assert.True(s.TryRedo());
        Assert.True(RoadChecks.CanReach(Graph(s), 1, 0));
        Assert.False(s.SetHighwayTurns(512,128,[south,south]));
        Assert.False(s.SetHighwayTurns(512,128,[new(0,4,2)]));
        Assert.False(s.SetHighwayTurns(512,128,[new(0,2,4)]));
    }

    [Fact]
    public void SectionEdits()
    {
        var s = Corridor();
        var road = s.City.Infrastructure;
        s.UseInfrastructure(InfrastructureKind.Highway);
        s.SetDrawingLanes(new(5,4));
        Assert.True(s.TryTraceInfrastructure(0,128));
        Assert.True(s.TryTraceInfrastructure(512,128));
        s.SetDrawingLanes(new(2,7));
        Assert.True(s.TryTraceInfrastructure(1024,128));
        Assert.True(s.FinishTrace());
        Assert.Equal(2,road.Links().Length);
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        var first = road.Links().Single(l=>l.X0==0);
        Assert.False(s.SetHighwayLanes(first,new(8,3)));
        Assert.True(s.SetHighwayLanes(first,new(2,7)));
        Assert.Single(road.Links());
        Assert.True(s.TryUndo());
        Assert.Equal(2,road.Links().Length);
        Assert.True(road.TryConnect(InfrastructureKind.Highway,256,0,256,1024));
        Assert.Equal(2,road.Links().Count(l=>l.Lanes==new HighwayLanes(5,4)));
        Assert.True(s.SetHighwayTurns(256,128,[new(0,2,3)]));
        Assert.True(s.SetHighwayExit(East with { Ramps=new(900,3600), Reverse=new(1800,900) }));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            ProjectStore.Save(s,folder.FullName);
            var result=ProjectStore.Load(folder.FullName);
            Assert.Empty(result.Warnings);
            var saved=result.Session;
            Assert.Equal(road.Links(),saved.City.Infrastructure.Links());
            Assert.Equal(s.City.HighwayExits,saved.City.HighwayExits);
            Assert.Equal(s.City.HighwayJunctions.Single().Turns,saved.City.HighwayJunctions.Single().Turns);
            Assert.Equal(Graph(s).Links,Graph(saved).Links);
        }
        finally { folder.Delete(true); }

        var other = new InfrastructureNetwork();
        other.TryConnect(InfrastructureKind.Highway,512,128,0,128,new(4,5));
        other.TryConnect(InfrastructureKind.Highway,512,128,1024,128,new(5,4));
        var merged = Assert.Single(other.Links());
        Assert.Equal(merged.X0 == 0 ? new(5,4) : new HighwayLanes(4,5),merged.Lanes);
        Assert.True(other.CutRectangle(256,0,768,256));
        Assert.All(other.Links(),l=>Assert.Equal(merged.Lanes,l.Lanes));
    }

    [Fact]
    public void DirectionalJunctionAndBend()
    {
        var s = Corridor();
        s.City.Placements.Add(new("block",384,768));
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.SetHighwayJunction(512,128,HighwayJunctionKind.Connected));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        var connected = Graph(s);
        Assert.Contains(connected.Links, link => link.Kind == RoadKind.Connector);
        Assert.True(RoadChecks.CanReach(connected, 0, 2));
        Assert.True(RoadChecks.CanReach(connected, 2, 0));
        Assert.True(s.SetHighwayTurns(512,128,[new(4,2,2)]));
        Assert.False(RoadChecks.CanReach(Graph(s), 2, 0));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(512,384));
        Assert.DoesNotContain(s.City.HighwayJunctions,j=>j.Kind==HighwayJunctionKind.Connected);
        Assert.True(s.TryUndo());
        Assert.Single(Graph(s).Links,l => l.Kind==RoadKind.Connector);

        var bend = Corridor();
        bend.City.Placements[1] = new("block",768,768);
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,768,1024);
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,0,128);
        Assert.True(bend.ToggleHighwayExit(West with { Reverse=new(1800,3600) }));
        Assert.True(bend.ToggleHighwayExit(new(768,768,0,1,null,new(900,1800))));
        var g=Graph(bend);
        Assert.True(RoadChecks.CanReach(g));
        Assert.True(RoadChecks.CanReach(g, 1, 0));
    }

    [Fact]
    public void RampOptions()
    {
        var s = Corridor();
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,1024,128,0,128,new(4,6));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        var profile = new RampPair(900, 3600);
        Assert.True(s.SetHighwayExit(West with { Ramps = profile }));
        Assert.Equal(profile, s.City.HighwayExits.Single(e => e.Site == West).Ramps);
        var graph = Graph(s);
        Assert.Equal(4, graph.Links.Count(link => link.Kind == RoadKind.Ramp));
        Assert.True(RoadChecks.CanReach(graph));
        Assert.True(RoadChecks.CanReach(graph, 1, 0));
        Assert.True(s.SetHighwayExit(West with { Ramps=profile,Reverse=new(3600,1800) }));
        Assert.False(s.SetHighwayExit(East with { Ramps=new(999,900) }));
        var links=Graph(s).Links;
        Assert.Equal(6,links.Count(l=>l.Kind==RoadKind.Ramp));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.Single(s.City.HighwayExits);
    }
}
