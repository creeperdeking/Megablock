using Xunit;

namespace Megablock.Tests;

public class RouteCommodityTests
{
    [Fact]
    public void Identical_remaining_splits_share_a_class_and_a_different_fork_does_not()
    {
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (3d, -1d), (3d, 1d), (4d, 0d) },
            new[]
            {
                Edge(0, 1), Edge(1, 0),
                Edge(1, 2), Edge(2, 1),
                Edge(2, 3), Edge(3, 2),
                Edge(2, 4), Edge(4, 2),
                Edge(3, 5), Edge(5, 3),
                Edge(4, 5), Edge(5, 4),
            },
            new[] { (0, 0), (1, 5) },
            2,
            10,
            30);
        var approach = Link(graph, 0, 1);
        var mid = Link(graph, 1, 2);
        var north = Link(graph, 2, 3);
        var south = Link(graph, 2, 4);
        var northEnd = Link(graph, 3, 5);
        var southEnd = Link(graph, 4, 5);
        var even = Tour(approach, mid, north, south, northEnd, southEnd, 0.5, 0.5);
        var also = Tour(approach, mid, north, south, northEnd, southEnd, 0.5, 0.5);
        var skewed = Tour(approach, mid, north, south, northEnd, southEnd, 0.75, 0.25);
        var other = Tour(approach, mid, north, south, northEnd, southEnd, 0.5, 0.5, activity: 0);

        var same = RouteCommodity.Compile(graph, Plan(even, also));
        Assert.True(same.Acyclic);
        Assert.Equal(0, same.CyclicTours);
        Assert.Equal(same.ClassOf(0, 0, approach, mid), same.ClassOf(1, 0, approach, mid));
        Assert.InRange(same.MaxSplitError, 0d, 1e-9);

        var fork = RouteCommodity.Compile(graph, Plan(even, skewed));
        Assert.NotEqual(fork.ClassOf(0, 0, approach, mid), fork.ClassOf(1, 0, approach, mid));
        Assert.Equal(fork.ClassOf(0, 0, mid, north), fork.ClassOf(1, 0, mid, north));

        var destinations = RouteCommodity.Compile(graph, Plan(even, other));
        Assert.NotEqual(destinations.ClassOf(0, 0, approach, mid), destinations.ClassOf(1, 0, approach, mid));
    }

    [Fact]
    public void Compiled_splits_reproduce_link_flow_including_a_zero_capacity_branch()
    {
        var settings = Open();
        var even = TrafficDemand.CompileRoutes(Solve(Diamond(equal: true), settings), settings);
        AssertReplay(even, Diamond(equal: true));
        Assert.Equal(50d, Flow(even, Diamond(equal: true), 0, 1), 3);
        Assert.Equal(50d, Flow(even, Diamond(equal: true), 0, 2), 3);

        var skewed = TrafficDemand.CompileRoutes(Solve(Diamond(equal: false), settings), settings);
        AssertReplay(skewed, Diamond(equal: false));
        Assert.Equal(75d, Flow(skewed, Diamond(equal: false), 0, 1), 3);
        Assert.Equal(25d, Flow(skewed, Diamond(equal: false), 0, 2), 3);

        var blocked = Diamond(equal: true, blockFirst: true);
        var blockedPlan = TrafficDemand.CompileRoutes(Solve(blocked, settings), settings);
        var commodity = AssertReplay(blockedPlan, blocked);
        Assert.True(commodity.Classes > 0);
        Assert.Equal(50d, Flow(blockedPlan, blocked, 0, 1), 3);
    }

    [Fact]
    public void Departure_fractions_and_node_splits_sum_to_one()
    {
        var settings = Open();
        var plan = TrafficDemand.CompileRoutes(Solve(Diamond(equal: true), settings), settings);
        foreach (var tour in plan.Tours)
        {
            Assert.InRange(Sum(tour.Depart), 1d - 1e-9, 1d + 1e-9);
            Assert.InRange(Sum(tour.ReturnDepart), 1d - 1e-9, 1d + 1e-9);
            foreach (var split in tour.OutAt.Values.Concat(tour.BackAt.Values))
                Assert.InRange(split.Sum(item => item.Fraction), 1d - 1e-6, 1d + 1e-6);
        }
    }

    private static RouteCommodity AssertReplay(RoutePlan plan, BoulevardGraph graph)
    {
        var commodity = RouteCommodity.Compile(graph, plan);
        Assert.True(commodity.Acyclic, $"cyclic tours {commodity.CyclicTours}");
        for (var tour = 0; tour < plan.Tours.Length; tour++)
        {
            var viaClass = commodity.Replay(tour, 0);
            var viaChoice = commodity.ReplayChoices(tour, 0);
            for (var link = 0; link < graph.Links.Length; link++)
                Assert.Equal(viaChoice[link], viaClass[link], 6);
        }

        return commodity;
    }

    private static double Flow(RoutePlan plan, BoulevardGraph graph, int from, int to)
    {
        var commodity = RouteCommodity.Compile(graph, plan);
        var total = 0d;
        for (var tour = 0; tour < plan.Tours.Length; tour++)
        {
            if (!plan.Tours[tour].Work)
                continue;
            var flow = commodity.Replay(tour, 0);
            for (var link = 0; link < graph.Links.Length; link++)
            {
                if (graph.Links[link].From == from && graph.Links[link].To == to)
                    total += flow[link];
            }
        }

        return total;
    }

    private static TourRoute Tour(int approach, int mid, int north, int south, int northEnd, int southEnd, double northShare, double southShare, int activity = 1) => new()
    {
        Home = 0,
        Activity = activity,
        Work = true,
        Daily = 10,
        Depart = new[] { (approach, 1d) },
        ReturnDepart = new[] { (approach, 1d) },
        OutAt = new Dictionary<int, (int Link, double Fraction)[]>
        {
            [1] = new[] { (mid, 1d) },
            [2] = new[] { (north, northShare), (south, southShare) },
            [3] = new[] { (northEnd, 1d) },
            [4] = new[] { (southEnd, 1d) },
            [5] = new[] { (-1, 1d) },
        },
        BackAt = new Dictionary<int, (int Link, double Fraction)[]>(),
    };

    private static RoutePlan Plan(params TourRoute[] tours) => new() { Tours = tours };

    private static (int, int, double, double, double) Edge(int from, int to) => (from, to, 200d, 20d, 3600d);

    private static int Link(BoulevardGraph graph, int from, int to)
    {
        for (var index = 0; index < graph.Links.Length; index++)
        {
            if (graph.Links[index].From == from && graph.Links[index].To == to)
                return index;
        }

        throw new InvalidOperationException($"No link {from}->{to}");
    }

    private static double Sum((int Link, double Fraction)[] split)
    {
        var total = 0d;
        foreach (var (_, fraction) in split)
            total += fraction;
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

    private static TrafficDemandResult Solve(BoulevardGraph graph, TrafficSettings settings) =>
        TrafficDemand.Solve(graph, new[] { new TrafficParcel(0, 0, 1, 1, 100, 0, 0), new TrafficParcel(1, 0, 1, 1, 0, 100, 0) }, settings);

    private static BoulevardGraph Diamond(bool equal, bool blockFirst = false)
    {
        var edges = new List<(int, int, double, double, double)>();
        void Add(int from, int to, double capacity)
        {
            edges.Add((from, to, 200d, 20d, capacity));
            edges.Add((to, from, 200d, 20d, 3600d));
        }

        if (equal)
        {
            Add(0, 1, blockFirst ? 0d : 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }
        else
        {
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }

        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, -1d), (1d, 1d), (2d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2,
            10,
            30);
    }
}
