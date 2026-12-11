using Xunit;

namespace Megablock.Tests;

public class DestinationRoutingTests
{
    [Fact]
    public void Equal_diamond_splits_in_half_and_every_vehicle_arrives()
    {
        var graph = Diamond(equal: true);
        var routing = DestinationRouting.Compile(graph, new[] { 1 });
        Assert.InRange(routing.MaxSplitError, 0d, 1e-9);
        var depart = routing.Departure(graph, 0, 1);
        Assert.Equal(0d, depart.Unserved);
        Assert.Equal(0d, depart.ZeroRoad, 9);
        Assert.Equal(2, depart.Roads.Length);
        Assert.Equal(0.5, depart.Roads[0].Fraction, 9);
        Assert.Equal(0.5, depart.Roads[1].Fraction, 9);
        var replay = routing.Replay(graph, 0, 1, 80);
        Assert.Equal(80d, replay.Arrived, 9);
        Assert.Equal(0d, replay.Lost, 9);
        Assert.Equal(40d, Flow(replay, graph, 0, 1), 6);
        Assert.Equal(40d, Flow(replay, graph, 0, 2), 6);
        AssertCostsDecrease(graph, routing, 1);
    }

    [Fact]
    public void Three_paths_against_one_split_three_to_one()
    {
        var graph = Diamond(equal: false);
        var routing = DestinationRouting.Compile(graph, new[] { 1 });
        var replay = routing.Replay(graph, 0, 1, 100);
        Assert.Equal(100d, replay.Arrived, 9);
        Assert.Equal(75d, Flow(replay, graph, 0, 1), 6);
        Assert.Equal(25d, Flow(replay, graph, 0, 2), 6);
    }

    [Fact]
    public void Two_origins_share_the_downstream_split()
    {
        var graph = MeetingFork();
        var settings = Open();
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 1, 1, 70, 0, 0),
            new TrafficParcel(1, 0, 1, 1, 30, 0, 0),
            new TrafficParcel(2, 0, 1, 1, 0, 100, 0),
        };
        var plan = TrafficDemand.CompileRoutes(TrafficDemand.Solve(graph, parcels, settings), settings);
        Assert.Equal(2, plan.Tours.Length);
        var routing = DestinationRouting.Compile(graph, new[] { 2 });
        foreach (var tour in plan.Tours)
        {
            Assert.True(tour.OutAt.TryGetValue(2, out var old));
            var north = Fraction(old, Link(graph, 2, 3));
            var south = Fraction(old, Link(graph, 2, 4));
            Assert.Equal(2d / 3d, north, 9);
            Assert.Equal(1d / 3d, south, 9);
            var shared = routing.Choices(2, 2);
            Assert.Equal(north, Probability(shared, Link(graph, 2, 3)), 9);
            Assert.Equal(south, Probability(shared, Link(graph, 2, 4)), 9);
            var replay = routing.Replay(graph, tour.Home, tour.Activity, tour.Daily);
            Assert.Equal(tour.Daily, replay.Arrived, 6);
            Assert.Equal(0d, replay.Lost, 6);
        }
    }

    [Fact]
    public void A_shorter_bypass_is_the_only_departure()
    {
        var graph = Bypass();
        var routing = DestinationRouting.Compile(graph, new[] { 2 });
        var through = routing.Departure(graph, 0, 2);
        var throughRoad = Assert.Single(through.Roads);
        Assert.Equal(Link(graph, 0, 2), throughRoad.Link);
        Assert.Equal(0.5, Probability(routing.Choices(2, 2), Link(graph, 2, 3)), 9);
        Assert.Equal(0.5, Probability(routing.Choices(2, 2), Link(graph, 2, 4)), 9);
        var bypass = routing.Departure(graph, 1, 2);
        var bypassRoad = Assert.Single(bypass.Roads);
        Assert.Equal(Link(graph, 1, 5), bypassRoad.Link);
        Assert.Equal(1d, bypassRoad.Fraction, 9);
    }

    [Fact]
    public void Near_tie_is_kept_and_a_longer_road_is_not()
    {
        var tied = Parallel(10d, 10.00005);
        var routing = DestinationRouting.Compile(tied, new[] { 1 });
        var depart = routing.Departure(tied, 0, 1);
        Assert.Equal(2, depart.Roads.Length);
        Assert.Equal(0.5, depart.Roads[0].Fraction, 6);
        Assert.Equal(0.5, depart.Roads[1].Fraction, 6);

        var longer = Parallel(10d, 10.001);
        var only = DestinationRouting.Compile(longer, new[] { 1 }).Departure(longer, 0, 1);
        var onlyRoad = Assert.Single(only.Roads);
        Assert.Equal(1d, onlyRoad.Fraction, 9);
        Assert.True(longer.Links[onlyRoad.Link].TimeSeconds < 10.0005);
    }

    [Fact]
    public void Many_equal_paths_stay_uniform_past_the_mantissa()
    {
        var graph = WideGrid(layers: 22, width: 6);
        var sink = 1 + 22 * 6;
        var routing = DestinationRouting.Compile(graph, new[] { 1 });
        var depart = routing.Departure(graph, 0, 1);
        Assert.Equal(6, depart.Roads.Length);
        foreach (var (_, fraction) in depart.Roads)
            Assert.Equal(1d / 6d, fraction, 9);
        var replay = routing.Replay(graph, 0, 1, 12);
        Assert.Equal(12d, replay.Arrived, 6);
        Assert.Equal(0d, replay.Lost, 6);
        Assert.Equal(240d, routing.RemainingSeconds(1, 0), 6);
        Assert.Equal(10d, routing.RemainingSeconds(1, sink), 6);
    }

    [Fact]
    public void Shared_access_is_a_zero_road_transfer_and_same_block_is_unserved()
    {
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { Edge(0, 1, 10d), Edge(1, 0, 10d) },
            new[] { (0, 0), (1, 0) },
            2,
            10,
            30);
        var routing = DestinationRouting.Compile(graph, new[] { 0, 1 });
        var shared = routing.Departure(graph, 0, 1);
        Assert.Empty(shared.Roads);
        Assert.Equal(1d, shared.ZeroRoad, 9);
        Assert.Equal(0d, shared.Unserved);
        var same = routing.Departure(graph, 1, 1);
        Assert.Equal(1d, same.Unserved);
        var replay = routing.Replay(graph, 0, 1, 5);
        Assert.Equal(5d, replay.Arrived, 9);
        Assert.Equal(5d, replay.ZeroRoad, 9);
        Assert.Equal(0d, replay.Flow.Sum(), 9);
    }

    [Fact]
    public void Unreachable_origin_loses_nothing_silently()
    {
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d) },
            new[] { Edge(1, 2, 10d) },
            new[] { (0, 0), (1, 2) },
            2,
            10,
            30);
        var routing = DestinationRouting.Compile(graph, new[] { 1 });
        var depart = routing.Departure(graph, 0, 1);
        Assert.Equal(1d, depart.Unserved);
        var replay = routing.Replay(graph, 0, 1, 4);
        Assert.Equal(0d, replay.Arrived, 9);
        Assert.Equal(4d, replay.Lost, 9);
    }

    [Fact]
    public void Old_origin_splits_match_the_shared_policy_on_the_diamond()
    {
        var settings = Open();
        foreach (var equal in new[] { true, false })
        {
            var graph = Diamond(equal);
            var plan = TrafficDemand.CompileRoutes(TrafficDemand.Solve(graph, TwoBlocks(), settings), settings);
            var routing = DestinationRouting.Compile(graph, new[] { 1 });
            Assert.NotEmpty(plan.Tours);
            foreach (var tour in plan.Tours)
            {
                var replay = routing.Replay(graph, tour.Home, tour.Activity, tour.Daily);
                Assert.Equal(tour.Daily, replay.Arrived, 6);
                for (var link = 0; link < graph.Links.Length; link++)
                {
                    var old = 0d;
                    if (tour.OutAt.Count > 0)
                        old = LinkFlow(plan, tour, graph, link);
                    Assert.Equal(old, replay.Flow[link], 5);
                }
            }
        }
    }

    [Fact]
    public void Saved_city_policy_diagnosis()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data"));
        var loaded = ProjectStore.Load(data);
        var city = loaded.Session.City;
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        var routes = System.Diagnostics.Stopwatch.StartNew();
        var plan = TrafficDemand.CompileRoutes(demand, city.Traffic);
        routes.Stop();
        var destinations = new HashSet<int>();
        foreach (var tour in plan.Tours)
        {
            destinations.Add(tour.Activity);
            destinations.Add(tour.Home);
        }

        var compile = System.Diagnostics.Stopwatch.StartNew();
        var routing = DestinationRouting.Compile(demand.Graph, destinations);
        compile.Stop();
        var sameBits = 0;
        var bitNoise = 0;
        var shifted = 0;
        var support = 0;
        var compared = 0;
        var maxDiff = 0d;
        var reference = new Dictionary<(int Node, int Destination), (int Link, double Fraction)[]>();
        var refSame = 0;
        var refNoise = 0;
        var refShift = 0;
        var refSupport = 0;
        var refCompared = 0;
        var zeroRoad = 0d;
        var unserved = 0d;
        var arrived = 0d;
        var lost = 0d;
        var oldMass = 0d;
        var newMass = 0d;
        var graph = demand.Graph;
        var abs = new double[graph.Links.Length];
        var oldWork = plan.WorkOut;
        var newWork = new double[graph.Links.Length];
        var newShop = new double[graph.Links.Length];
        var newBack = new double[graph.Links.Length];
        var backSame = 0;
        var backNoise = 0;
        var backShift = 0;
        var backSupport = 0;
        var backCompared = 0;
        var backMax = 0d;
        string? example = null;
        foreach (var tour in plan.Tours)
        {
            oldMass += tour.Daily;
            foreach (var (node, split) in tour.OutAt)
            {
                var key = (node, tour.Activity);
                if (!reference.TryGetValue(key, out var first))
                {
                    reference[key] = split;
                }
                else
                {
                    refCompared++;
                    Tally(first, split, ref maxDiff, ref refSame, ref refNoise, ref refShift, ref refSupport);
                }

                compared++;
                var policy = routing.Choices(tour.Activity, node);
                var diff = Difference(split, policy);
                maxDiff = Math.Max(maxDiff, diff.Abs);
                if (!diff.SameSupport)
                    support++;
                else if (diff.Abs == 0d)
                    sameBits++;
                else if (diff.Abs < 1e-9)
                    bitNoise++;
                else
                    shifted++;
                if (example == null && !diff.SameSupport)
                    example = $"tour {tour.Home}->{tour.Activity} node {node} old {Format(split)} policy {Format(policy)}";
            }

            foreach (var (node, split) in tour.BackAt)
            {
                backCompared++;
                var backDiff = Difference(split, routing.Choices(tour.Home, node));
                backMax = Math.Max(backMax, backDiff.Abs);
                if (!backDiff.SameSupport)
                    backSupport++;
                else if (backDiff.Abs == 0d)
                    backSame++;
                else if (backDiff.Abs < 1e-9)
                    backNoise++;
                else
                    backShift++;
            }

            var replay = routing.Replay(graph, tour.Home, tour.Activity, tour.Daily);
            var back = routing.Replay(graph, tour.Activity, tour.Home, tour.Daily);
            arrived += replay.Arrived + back.Arrived;
            zeroRoad += replay.ZeroRoad + back.ZeroRoad;
            lost += replay.Lost + back.Lost;
            if (replay.Lost > 0d || back.Lost > 0d || replay.ZeroRoad > 0d || back.ZeroRoad > 0d)
                unserved += tour.Daily;
            for (var link = 0; link < graph.Links.Length; link++)
            {
                if (tour.Work)
                    newWork[link] += replay.Flow[link];
                else
                    newShop[link] += replay.Flow[link];
                newBack[link] += back.Flow[link];
            }
        }

        for (var link = 0; link < graph.Links.Length; link++)
        {
            abs[link] = Math.Abs(newWork[link] - oldWork[link]);
            newMass += oldWork[link];
        }

        var absSum = 0d;
        var shopAbs = 0d;
        var shopBase = 0d;
        var backAbs = 0d;
        var backBase = 0d;
        for (var link = 0; link < graph.Links.Length; link++)
        {
            absSum += abs[link];
            shopAbs += Math.Abs(newShop[link] - plan.ShopOut[link]);
            shopBase += plan.ShopOut[link];
            var oldBack = plan.WorkBack[link] + plan.ShopBack[link];
            backAbs += Math.Abs(newBack[link] - oldBack);
            backBase += oldBack;
        }

        var note = $"destinations {routing.Destinations} splitError {routing.MaxSplitError:0.000e0} routeCompile {routes.Elapsed.TotalSeconds:0.00}s policyCompile {compile.Elapsed.TotalSeconds:0.00}s tours {plan.Tours.Length} oldMass {oldMass:0.0} arrived {arrived:0.0} zeroRoad {zeroRoad:0.0} lost {lost:0.0} changedService {unserved:0.0} oldVsPolicy same {sameBits} bitNoise {bitNoise} shifted {shifted} support {support} compared {compared} maxDiff {maxDiff:0.000e0} originPairs same {refSame} bitNoise {refNoise} shifted {refShift} support {refSupport} compared {refCompared} workAbs {absSum:0.0} workBase {newMass:0.0} ratio {(newMass <= 0d ? 0d : absSum / newMass):0.0000} shopAbs {shopAbs:0.0} shopBase {shopBase:0.0} shopRatio {(shopBase <= 0d ? 0d : shopAbs / shopBase):0.0000} backAbs {backAbs:0.0} backBase {backBase:0.0} backRatio {(backBase <= 0d ? 0d : backAbs / backBase):0.0000} backChoices same {backSame} bitNoise {backNoise} shifted {backShift} support {backSupport} compared {backCompared} maxDiff {backMax:0.000e0} example {example}";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-policy.txt"), note);
        Assert.True(routing.Destinations > 0, note);
        Assert.InRange(routing.MaxSplitError, 0d, 1e-6);
        Assert.Equal(0d, lost, 3);
    }

    private static void Tally(
        (int Link, double Fraction)[] left,
        (int Link, double Fraction)[] right,
        ref double maxDiff,
        ref int same,
        ref int noise,
        ref int shifted,
        ref int support)
    {
        var diff = Measure(left, right);
        maxDiff = Math.Max(maxDiff, diff.Abs);
        if (!diff.SameSupport)
            support++;
        else if (diff.Abs == 0d)
            same++;
        else if (diff.Abs < 1e-9)
            noise++;
        else
            shifted++;
    }

    private readonly record struct SplitDiff(bool SameSupport, double Abs);

    private static SplitDiff Difference((int Link, double Fraction)[] left, ReadOnlySpan<(int Link, double Probability)> right)
    {
        Span<(int Link, double Fraction)> copy = stackalloc (int, double)[right.Length];
        for (var index = 0; index < right.Length; index++)
            copy[index] = (right[index].Link, right[index].Probability);
        return Measure(left, copy);
    }

    private static SplitDiff Measure((int Link, double Fraction)[] left, ReadOnlySpan<(int Link, double Fraction)> right)
    {
        var support = left.Length == right.Length;
        var abs = 0d;
        foreach (var (link, fraction) in left)
        {
            var found = false;
            foreach (var other in right)
            {
                if (other.Link != link)
                    continue;
                found = true;
                abs = Math.Max(abs, Math.Abs(fraction - other.Fraction));
            }

            if (!found)
                support = false;
        }

        if (support)
        {
            foreach (var other in right)
            {
                var found = false;
                foreach (var (link, _) in left)
                    found |= link == other.Link;
                if (!found)
                    support = false;
            }
        }

        return new SplitDiff(support, abs);
    }

    private static string Format((int Link, double Fraction)[] split)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (link, fraction) in split)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(link).Append(':').Append(fraction.ToString("0.###"));
        }

        return text.ToString();
    }

    private static string Format(ReadOnlySpan<(int Link, double Probability)> split)
    {
        var copy = new (int Link, double Fraction)[split.Length];
        for (var index = 0; index < split.Length; index++)
            copy[index] = (split[index].Link, split[index].Probability);
        return Format(copy);
    }

    private static double LinkFlow(RoutePlan plan, TourRoute tour, BoulevardGraph graph, int link)
    {
        var commodity = RouteCommodity.Compile(graph, plan);
        var index = Array.IndexOf(plan.Tours, tour);
        var flow = commodity.Replay(index, 0);
        return flow[link];
    }

    private static void AssertCostsDecrease(BoulevardGraph graph, DestinationRouting routing, int destination)
    {
        for (var node = 0; node < graph.Nodes.Length; node++)
        {
            foreach (var (link, _) in routing.Choices(destination, node))
            {
                if (link < 0)
                    continue;
                var edge = graph.Links[link];
                var here = routing.RemainingSeconds(destination, node);
                var next = routing.RemainingSeconds(destination, edge.To);
                Assert.True(here > next);
                Assert.InRange(Math.Abs(here - (edge.TimeSeconds + next)), 0d, DestinationRouting.TieSeconds + 1e-6);
            }
        }
    }

    private static double Flow(FlowReplay replay, BoulevardGraph graph, int from, int to)
    {
        var total = 0d;
        for (var link = 0; link < graph.Links.Length; link++)
        {
            if (graph.Links[link].From == from && graph.Links[link].To == to)
                total += replay.Flow[link];
        }

        return total;
    }

    private static double Fraction((int Link, double Fraction)[] split, int link)
    {
        var total = 0d;
        foreach (var (candidate, fraction) in split)
        {
            if (candidate == link)
                total += fraction;
        }

        return total;
    }

    private static double Probability(ReadOnlySpan<(int Link, double Probability)> split, int link)
    {
        var total = 0d;
        foreach (var (candidate, probability) in split)
        {
            if (candidate == link)
                total += probability;
        }

        return total;
    }

    private static TrafficSettings Open() => new()
    {
        EmployedResidentPercent = 100,
        WorkplaceAttendancePercent = 100,
        ShoppingVisitsPercent = 0,
        WorkCarModePercent = 100,
        ShoppingCarModePercent = 100,
        WorkOccupantsPerVehicle = 1,
        ShoppingOccupantsPerVehicle = 1,
        TauWorkSeconds = 100000,
        TauShopSeconds = 100000,
    };

    private static TrafficParcel[] TwoBlocks() => new[]
    {
        new TrafficParcel(0, 0, 1, 1, 100, 0, 0),
        new TrafficParcel(1, 0, 1, 1, 0, 100, 0),
    };

    private static BoulevardGraph Diamond(bool equal)
    {
        var edges = new List<(int, int, double, double, double)>();
        void Add(int from, int to)
        {
            edges.Add(Edge(from, to, 10d));
            edges.Add(Edge(to, from, 10d));
        }

        if (equal)
        {
            Add(0, 1);
            Add(1, 3);
            Add(0, 2);
            Add(2, 3);
        }
        else
        {
            Add(0, 1);
            Add(0, 1);
            Add(0, 1);
            Add(1, 3);
            Add(0, 2);
            Add(2, 3);
        }

        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, -1d), (1d, 1d), (2d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2,
            10,
            30);
    }

    private static BoulevardGraph MeetingFork()
    {
        var edges = new List<(int, int, double, double, double)>
        {
            Edge(0, 2, 10d),
            Edge(2, 0, 10d),
            Edge(1, 2, 10d),
            Edge(1, 2, 10d),
            Edge(1, 2, 10d),
            Edge(2, 1, 10d),
            Edge(2, 3, 10d),
            Edge(3, 2, 10d),
            Edge(2, 4, 10d),
            Edge(4, 2, 10d),
            Edge(3, 5, 10d),
            Edge(3, 5, 10d),
            Edge(5, 3, 10d),
            Edge(4, 5, 10d),
            Edge(5, 4, 10d),
        };
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (0d, 1d), (1d, 0d), (2d, -1d), (2d, 1d), (3d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 1), (2, 5) },
            3,
            10,
            30);
    }

    private static BoulevardGraph Bypass()
    {
        var edges = new List<(int, int, double, double, double)>
        {
            Edge(0, 2, 10d),
            Edge(2, 3, 10d),
            Edge(2, 4, 10d),
            Edge(3, 5, 10d),
            Edge(4, 5, 10d),
            Edge(1, 2, 30d),
            Edge(1, 5, 10d),
        };
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (0d, 2d), (1d, 0d), (2d, -1d), (2d, 1d), (3d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 1), (2, 5) },
            3,
            10,
            30);
    }

    private static BoulevardGraph Parallel(double first, double second) =>
        BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { Edge(0, 1, first), Edge(0, 1, second), Edge(1, 0, first) },
            new[] { (0, 0), (1, 1) },
            2,
            10,
            30);

    private static BoulevardGraph WideGrid(int layers, int width)
    {
        var sink = 1 + layers * width;
        var nodes = new (double, double)[sink + 1];
        nodes[0] = (0d, 0d);
        nodes[sink] = (layers + 1d, 0d);
        var edges = new List<(int, int, double, double, double)>();
        for (var layer = 0; layer < layers; layer++)
        {
            for (var lane = 0; lane < width; lane++)
            {
                var node = 1 + layer * width + lane;
                nodes[node] = (layer + 1d, lane);
                if (layer == 0)
                    edges.Add(Edge(0, node, 10d));
                if (layer + 1 == layers)
                {
                    edges.Add(Edge(node, sink, 10d));
                    continue;
                }

                for (var next = 0; next < width; next++)
                    edges.Add(Edge(node, 1 + (layer + 1) * width + next, 10d));
            }
        }

        return BoulevardGraph.FromDirected(nodes, edges.ToArray(), new[] { (0, 0), (1, sink) }, 2, 10, 30);
    }

    private static (int, int, double, double, double) Edge(int from, int to, double seconds) =>
        (from, to, seconds * 20d, 20d, 3600d);

    private static int Link(BoulevardGraph graph, int from, int to)
    {
        for (var index = 0; index < graph.Links.Length; index++)
        {
            if (graph.Links[index].From == from && graph.Links[index].To == to)
                return index;
        }

        throw new InvalidOperationException($"No link {from}->{to}");
    }
}
