using Xunit;

namespace Megablock.Tests;

public sealed class HighwayTests
{
    private static EditorSession Corridor()
    {
        var city = new CityDocument(2048, 2048);
        var s = new EditorSession(city);
        city.Placements.Add(new(0, 0));
        city.Placements.Add(new(768, 0));
        return s;
    }

    private static RoadGraph Graph(EditorSession s) =>
        RoadGraph.FromParcels(MapParcels.CaptureParcels(s.City),s.ExitPlan());

    [Fact]
    public void BuiltEndpointsConnectBothDistrictsAndRegenerateAfterUndo()
    {
        var s = Corridor();
        Assert.False(CanReach(Graph(s)));
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128));
        Assert.Equal(new double[] { 0, 1024 }, s.ExitPlan().Exits.Select(e => e.X).Order());
        var graph = Graph(s);
        Assert.True(CanReach(graph));
        Assert.True(CanReach(graph, 1, 0));
        Assert.Equal(4, graph.Links.Count(link => link.Kind == RoadKind.Ramp));
        Assert.All(graph.Links.Where(link => link.Kind == RoadKind.Highway),
            link => Assert.Equal(HighwayLanes.Standard.Forward, link.Lanes));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(512, 128));
        Assert.Empty(s.ExitPlan().Exits);
        Assert.True(s.TryUndo());
        Assert.Equal(graph.Links, Graph(s).Links);
    }

    private static EditorSession UniformCorridor(double? activity)
    {
        var city = new CityDocument(8192, 2048);
        for (int x = 0; x < 32; x++)
        for (int y = 0; y < 7; y++)
        {
            var p = new Placement(x * 256, y * 256);
            if (activity is double a) p = p with { Source = new(a / 2, 0, a / 2, 0, 0, 0, 0) };
            city.Placements.Add(p);
        }
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 896, 28 * 256, 896));
        return new EditorSession(city);
    }

    [Theory]
    [InlineData(24000.0, 2, 3600)] // 1.536 km
    [InlineData(150.0, 7, 1800)]   // 5.376 km
    [InlineData(null, 7, 1800)]  // undeveloped player blocks
    public void SpacingAndSymmetricCapacityFollowActivity(double? activity, int blocks, int capacity)
    {
        var s = UniformCorridor(activity);
        var exits = s.ExitPlan().Exits.OrderBy(e => e.X).ToArray();
        Assert.Equal(28 / blocks + 1, exits.Length);
        for (int i = 0; i < exits.Length; i++)
        {
            Assert.Equal(i * blocks * 256, exits[i].X);
            Assert.Equal(new RampPair(capacity, capacity), exits[i].Ramps);
        }
    }

    [Fact]
    public void ImportedZeroCountsDoNotGetTheUndevelopedFallback()
    {
        Assert.Empty(UniformCorridor(0).ExitPlan().Exits);
    }

    [Theory]
    [InlineData(1, 512)]
    [InlineData(2, 640)]
    public void OnlyAnArterialAttractsAnExitWithinLookahead(int lanes, int expected)
    {
        var s = UniformCorridor(24000);
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.SurfaceRoad, 640, 768, 640, 1024, new(lanes, lanes)));
        Assert.Equal(expected, s.ExitPlan().Exits.OrderBy(e => e.X).ElementAt(1).X);
    }

    [Fact]
    public void MinimumSpacingFollowsBendsAndAllowsLongDiagonals()
    {
        var bend = Corridor();
        var road = bend.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway, 0, 128, 128, 128);
        road.TryConnect(InfrastructureKind.Highway, 128, 128, 128, 256);
        Assert.Single(bend.ExitPlan().Exits); // 768 m via the bend

        var diagonal = Corridor();
        diagonal.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 0, 256, 256);
        Assert.Equal(2, diagonal.ExitPlan().Exits.Count());
        Assert.Equal(768 * Math.Sqrt(2), Graph(diagonal).Links.First(l => l.Kind == RoadKind.Highway).LengthMeters, 6);
    }

    [Fact]
    public void NearbyExitsOnSeparateDecksCompeteOnlyAfterConnectingTheJunction()
    {
        var s = Corridor();
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128));
        // Stop inside the block so the vertical deck has just one eligible frontage.
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 128, 0, 128, 192));
        int Nearby() => s.ExitPlan().Exits.Count(e => e.X <= 128 && e.Y <= 128);
        Assert.Equal(2, Nearby());
        Assert.True(s.SetHighwayJunction(128, 128, HighwayJunctionKind.Connected));
        Assert.Equal(1, Nearby()); // 384 m on each approach
        Assert.True(s.TryUndo());
        Assert.Equal(2, Nearby());
    }

    [Theory]
    [InlineData(5499.0, 1800)]
    [InlineData(5501.0, 3600)]
    public void RampTierUsesActivityPerSquareKilometre(double density, int capacity)
    {
        var exits = UniformCorridor(density * 0.768 * 0.768).ExitPlan().Exits;
        Assert.NotEmpty(exits);
        Assert.All(exits, e => Assert.Equal(new RampPair(capacity, capacity), e.Ramps));
    }

    [Fact]
    public void LegacyExitsAreIgnoredWithoutWarningsAndNeverSaved()
    {
        var s = Corridor();
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128);
        var json = System.Text.Json.Nodes.JsonNode.Parse(ProjectStore.CityJson(s.City))!;
        json["highwayExits"] = new System.Text.Json.Nodes.JsonArray("obsolete");
        json["infrastructure"]!["exits"] = new System.Text.Json.Nodes.JsonArray("invalid");
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(json.ToJsonString(), warnings);
        Assert.Empty(warnings);
        Assert.Equal(s.ExitPlan().Exits, new EditorSession(loaded).ExitPlan().Exits);
        string saved = ProjectStore.CityJson(loaded);
        Assert.DoesNotContain("\"highwayExits\"", saved);
        Assert.DoesNotContain("\"exits\"", saved);
    }

    [Fact]
    public void Junction()
    {
        var s = Corridor();
        s.City.Placements.Add(new(384,768) { Source = new(800, 0, 0, 0, 0, 0, 0) });
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(CanReach(Graph(s)));
        Assert.False(CanReach(Graph(s), 0, 2));
        Assert.True(s.SetHighwayJunction(512,128,HighwayJunctionKind.Connected));
        Assert.True(CanReach(Graph(s), 0, 2));
    }

    [Fact]
    public void DirectionalInterchange()
    {
        var s = Corridor();
        s.City.Placements[1] = new(384,768) { Source = new(800, 0, 0, 0, 0, 0, 0) };
        s.City.Placements.Add(new(768,0));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128,new(5,4));
        s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        var baseline = Graph(s);
        Assert.True(CanReach(baseline, 0, 2));
        Assert.False(CanReach(baseline));
        HighwayTurn south = new(4,2,2), west = new(2,4,1);
        Assert.True(s.SetHighwayTurns(512,128,[south]));
        var oneWay = Graph(s);
        Assert.True(CanReach(oneWay));
        Assert.False(CanReach(oneWay, 1, 0));
        Assert.True(CanReach(oneWay, 0, 2));
        Assert.Single(oneWay.Links, l => l.Kind == RoadKind.Connector);
        Assert.True(s.SetHighwayTurns(512,128,[south,west]));
        var links = Graph(s).Links;
        var turns = Enumerable.Range(0,links.Length).Where(i=>links[i].Kind==RoadKind.Connector).ToArray();
        Assert.Equal(2,turns.Length);
        int outbound = turns.Single(i => links[i].Lanes == south.Lanes);
        Assert.Equal(west.Lanes, links[links[outbound].Opposite].Lanes);
        Assert.True(CanReach(Graph(s), 0, 2));
        Assert.True(s.TryUndo());
        Assert.False(CanReach(Graph(s), 1, 0));
        Assert.True(s.TryRedo());
        Assert.True(CanReach(Graph(s), 1, 0));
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
        var first = road.Links().Single(l=>l.X0==0);
        Assert.False(s.SetHighwayLanes(first,new(8,3)));
        Assert.True(s.SetHighwayLanes(first,new(2,7)));
        Assert.Single(road.Links());
        Assert.True(s.TryUndo());
        Assert.Equal(2,road.Links().Length);
        Assert.True(road.TryConnect(InfrastructureKind.Highway,256,0,256,1024));
        Assert.Equal(2,road.Links().Count(l=>l.Lanes==new HighwayLanes(5,4)));
        Assert.True(s.SetHighwayTurns(256,128,[new(0,2,3)]));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            ProjectStore.Save(s,folder.FullName);
            var result=ProjectStore.Load(folder.FullName);
            Assert.Empty(result.Warnings);
            var saved=result.Session;
            Assert.Equal(road.Links(),saved.City.Infrastructure.Links());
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
        s.City.Placements.Add(new(384,768) { Source = new(800, 0, 0, 0, 0, 0, 0) });
        var road = s.City.Infrastructure;
        road.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        road.TryConnect(InfrastructureKind.Highway,512,0,512,1024);
        Assert.True(s.SetHighwayJunction(512,128,HighwayJunctionKind.Connected));
        var connected = Graph(s);
        Assert.Contains(connected.Links, link => link.Kind == RoadKind.Connector);
        Assert.True(CanReach(connected, 0, 2));
        Assert.True(CanReach(connected, 2, 0));
        Assert.True(s.SetHighwayTurns(512,128,[new(4,2,2)]));
        Assert.False(CanReach(Graph(s), 2, 0));
        s.UseAreaDelete();
        Assert.True(s.TryDeleteRun(512,384));
        Assert.DoesNotContain(s.City.HighwayJunctions,j=>j.Kind==HighwayJunctionKind.Connected);
        Assert.True(s.TryUndo());
        Assert.Single(Graph(s).Links,l => l.Kind==RoadKind.Connector);

        var bend = Corridor();
        bend.City.Placements[1] = new(768,768) { Source = new(800, 0, 0, 0, 0, 0, 0) };
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,768,1024);
        bend.City.Infrastructure.TryConnect(InfrastructureKind.Highway,768,128,0,128);
        var g=Graph(bend);
        Assert.True(CanReach(g));
        Assert.True(CanReach(g, 1, 0));
    }

    // Connectivity depends only on the directed links between block frontages.
    internal static bool CanReach(RoadGraph graph, int from = 0, int to = 1)
    {
        var visited = new HashSet<int>(graph.AccessNodes[from]);
        var pending = new Stack<int>(visited);
        while (pending.TryPop(out int node))
        {
            if (graph.AccessNodes[to].Contains(node)) return true;
            foreach (int index in graph.Outgoing[node])
            {
                int next = graph.Links[index].To;
                if (visited.Add(next)) pending.Push(next);
            }
        }
        return false;
    }
}
