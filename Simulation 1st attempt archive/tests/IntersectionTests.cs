using Xunit;

namespace Megablock.Tests;

public class IntersectionTests
{
    [Fact]
    public void A_right_hand_grid_classifies_the_four_turns()
    {
        Assert.Equal(TurnKind.Through, IntersectionModel.Classify(0d, 0d));
        Assert.Equal(TurnKind.Left, IntersectionModel.Classify(0d, -Math.PI / 2d));
        Assert.Equal(TurnKind.Right, IntersectionModel.Classify(0d, Math.PI / 2d));
        Assert.Equal(TurnKind.UTurn, IntersectionModel.Classify(0d, Math.PI));
    }

    [Fact]
    public void A_straight_road_has_no_intersection_and_a_crossing_does()
    {
        var straight = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 100d, 10d, 1600d), (1, 0, 100d, 10d, 1600d) },
            new[] { (0, 0), (1, 1) },
            2,
            10,
            30);
        Assert.Empty(IntersectionModel.Build(straight));

        var graph = Plus();
        var routes = new AccessRoutes(graph, default);
        var junction = Assert.Single(routes.Junctions);
        Assert.Equal(4, junction.Approaches.Length);
        int east = junction.Approaches.Single(a => a.Heading == 0).IncomingLink;
        int Gate(int to) => routes.Movement(east, graph.Outgoing[junction.Node].Single(i => graph.Links[i].To == to));
        Assert.Equal(routes.Left(east), Gate(3));
        Assert.Equal(routes.Left(east), Gate(0));
        Assert.Equal(routes.Through(east), Gate(2));
        Assert.Equal(routes.Through(east), Gate(4));
    }

    [Fact]
    public void Boulevard_capacity_is_two_through_lanes_and_the_left_lane_is_only_at_the_crossing()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 10, 10, 0, 0, 0),
            new TrafficParcel(10, 0, 10, 10, 0, 0, 0),
            new TrafficParcel(0, 10, 10, 10, 0, 0, 0),
            new TrafficParcel(10, 10, 10, 10, 0, 0, 0),
        };
        var graph = BoulevardGraph.FromParcels(parcels, new TrafficSettings());
        Assert.All(graph.Links, link => Assert.Equal(IntersectionModel.RunningCapacityPerHour, link.CapacityPerHour));
        Assert.Equal(3600d, IntersectionModel.RunningCapacityPerHour);
        Assert.Contains(IntersectionModel.Build(graph), junction => junction.Approaches.Length == 4);
    }

    private static BoulevardGraph Plus()
    {
        var edges = new List<(int, int, double, double, double)>();
        Both(edges, 0, 1);
        Both(edges, 1, 2);
        Both(edges, 1, 3);
        Both(edges, 1, 4);
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (1d, -1d), (1d, 1d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2,
            10,
            30);
    }

    private static void Both(List<(int, int, double, double, double)> edges, int from, int to)
    {
        edges.Add((from, to, 100d, 10d, 1600d));
        edges.Add((to, from, 100d, 10d, 1600d));
    }
}
