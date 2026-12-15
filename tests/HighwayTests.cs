using Xunit;

namespace Megablock.Tests;

public sealed class HighwayTests
{
    private static readonly HighwayExit West = new(256,128,1,0), East = new(768,128,1,0);

    private static EditorSession Corridor(bool fill = false)
    {
        var city = new CityDocument(2048,2048) { Year=2020 };
        var s = new EditorSession(city);
        s.SetMode(EditorMode.City);
        var homes = new BlockTemplate("home","Homes",256,256);
        homes.ApplyStats(new(0,1000,0,0,Dwellings:400,DwellingsBySize:new HomeMix(120,130,150)));
        var work = new BlockTemplate("job","Work",256,256);
        work.ApplyStats(new(0,0,500,0,500));
        s.Library.Add(homes);
        s.Library.Add(work);
        s.Library.Add(new BlockTemplate("empty","Empty",256,256));
        city.Placements.Add(new("home",0,0));
        city.Placements.Add(new("job",768,0));
        if (fill)
        {
            city.Placements.Add(new("empty",256,0));
            city.Placements.Add(new("empty",512,0));
        }
        city.Traffic.ShoppingVisitsPercent = 0;
        city.Traffic.BoulevardSpeedKmh = 50;
        return s;
    }

    private static BoulevardGraph Graph(EditorSession s) =>
        BoulevardGraph.FromParcels(MapParcels.CaptureParcels(s.City,s.Library),s.City.Traffic,s.ExitPlan());

    private static double Travel(BoulevardGraph g,int from=0,int to=1) => g.TimeTo(g.Route(from,false),to);

    [Fact]
    public void Access()
    {
        var s = Corridor();
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128));
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s))));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        var g = Graph(s);
        double expected = 2*g.Gates[0].ConnectorSeconds + 36 + 1536*3.6/110;
        Assert.Equal(expected,Travel(g),6);
        Assert.Equal(expected,Travel(g,1,0),6);
        Assert.Empty(IntersectionModel.Build(g));
        Assert.Equal(4,g.Links.Count(l => l.Kind==RoadKind.Ramp));
        Assert.All(g.Links.Where(l => l.Kind==RoadKind.Ramp),r => Assert.Equal(1800,r.CapacityPerHour));
        Assert.All(g.Links.Where(l => l.Kind==RoadKind.Highway),h =>
        {
            Assert.Equal(5400,h.CapacityPerHour);
            Assert.Equal(3,h.Lanes);
            Assert.Equal(110,3.6*h.LengthMeters/h.TimeSeconds,6);
        });
        Assert.True(s.ToggleHighwayExit(East));
    }

    [Fact]
    public void Bypass()
    {
        var s = Corridor(fill:true);
        double baseline = Travel(Graph(s));
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.Equal(baseline,Travel(Graph(s)),6);
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(Travel(Graph(s))<baseline);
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
        s.City.Placements.Add(new("empty",384,768));
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        Assert.True(double.IsFinite(Travel(Graph(s))));
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s),0,2)));
        Assert.True(s.SetHighwayJunction(512,128,HighwayJunctionKind.Connected));
        Assert.True(double.IsFinite(Travel(Graph(s),0,2)));
        Assert.Empty(IntersectionModel.Build(Graph(s)));
    }

    [Fact]
    public void DirectionalInterchange()
    {
        var s = Corridor();
        s.City.Placements[1] = new("job",384,768);
        s.City.Placements.Add(new("empty",768,0));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128,new(5,4));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        var baseline = Graph(s);
        double through = Travel(baseline,0,2);
        Assert.True(double.IsPositiveInfinity(Travel(baseline)));
        HighwayTurn south = new(4,2,2), west = new(2,4,1);
        Assert.True(s.SetHighwayTurns(512,128,[south]));
        var oneWay = Graph(s);
        Assert.True(double.IsFinite(Travel(oneWay)));
        Assert.True(double.IsPositiveInfinity(Travel(oneWay,1,0)));
        Assert.Equal(through,Travel(oneWay,0,2),6);
        Assert.Single(oneWay.Links, l => l.Kind == RoadKind.Connector);
        Assert.True(s.SetHighwayTurns(512,128,[south,west]));
        var links = Graph(s).Links;
        var turns = Enumerable.Range(0,links.Length).Where(i=>links[i].Kind==RoadKind.Connector).ToArray();
        Assert.Equal(2,turns.Length);
        int outbound = turns.Single(i=>links[i].Lanes==2);
        Assert.Equal(3600,links[outbound].CapacityPerHour);
        Assert.Equal(2,links[outbound].Lanes);
        Assert.Equal(1800,links[links[outbound].Opposite].CapacityPerHour);
        Assert.Equal(through,Travel(Graph(s),0,2),6);
        Assert.True(s.TryUndo());
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s),1,0)));
        Assert.True(s.TryRedo());
        Assert.True(double.IsFinite(Travel(Graph(s),1,0)));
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
    public void SavedJunctionAndBend()
    {
        var s = Corridor();
        s.City.Placements.Add(new("empty",384,768));
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        s.City.HighwayJunctions.Add(new(512,128,HighwayJunctionKind.Connected));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(new(512,768,0,1)));
        var old = Graph(s);
        Assert.DoesNotContain(old.Links,l => l.Kind == RoadKind.Connector);
        Assert.Equal(2*old.Gates[0].ConnectorSeconds + 36 + (256+640)*3*3.6/110,Travel(old,0,2),6);
        Assert.True(s.SetHighwayTurns(512,128,[new(4,2,2)]));
        Assert.True(double.IsPositiveInfinity(Travel(Graph(s),2,0)));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(512,384));
        Assert.DoesNotContain(s.City.HighwayJunctions,j=>j.Kind==HighwayJunctionKind.Connected);
        Assert.True(s.TryUndo());
        Assert.Single(Graph(s).Links,l => l.Kind==RoadKind.Connector);

        var bend = Corridor();
        bend.City.Placements[1] = new("job",768,768);
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,768,1024);
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,0,128);
        Assert.True(bend.ToggleHighwayExit(West with { Reverse=new(1800,3600) }));
        Assert.True(bend.ToggleHighwayExit(new(768,768,0,1,null,new(900,1800))));
        var g=Graph(bend);
        Assert.True(double.IsFinite(Travel(g)));
        Assert.Equal(Travel(g),Travel(g,1,0),6);
    }

    [Fact]
    public void RampOptions()
    {
        var s = Corridor();
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,1024,128,0,128,new(4,6));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.True(s.ToggleHighwayExit(East));
        var original=Graph(s);
        Assert.True(s.SetHighwayExit(West with { Ramps=new(900,3600) }));
        var graph=Graph(s);
        Assert.Equal(Travel(original),Travel(graph),6);
        var ramps=graph.Links.Where(l=>l.Kind==RoadKind.Ramp).ToArray();
        Assert.Equal(4,ramps.Length);
        Assert.Equal(900,ramps[0].CapacityPerHour);
        Assert.Equal(1,ramps[0].Lanes);
        Assert.Equal(3600,ramps[1].CapacityPerHour);
        Assert.Equal(2,ramps[1].Lanes);
        Assert.True(s.SetHighwayExit(West with { Ramps=new(900,3600),Reverse=new(3600,1800) }));
        Assert.False(s.SetHighwayExit(East with { Ramps=new(999,900) }));
        var links=Graph(s).Links;
        Assert.Equal(6,links.Count(l=>l.Kind==RoadKind.Ramp));
        Assert.True(s.ToggleHighwayExit(West));
        Assert.Single(s.City.HighwayExits);
    }
}
