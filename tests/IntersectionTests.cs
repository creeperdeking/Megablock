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

        var crossing = IntersectionModel.Build(Plus());
        var junction = Assert.Single(crossing);
        Assert.Equal(4, junction.Approaches.Length);
        var eastbound = Approach(junction, 0d);
        Assert.Equal(TurnKind.Left, eastbound.Movements.Single(movement => movement.Kind == TurnKind.Left).Kind);
        Assert.Contains(eastbound.Movements, movement => movement.Kind == TurnKind.Through);
        Assert.Contains(eastbound.Movements, movement => movement.Kind == TurnKind.Right);
        Assert.Contains(eastbound.Movements, movement => movement.Kind == TurnKind.UTurn);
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

    [Fact]
    public void Opposing_traffic_shares_a_phase_and_a_cross_street_or_a_left_raises_saturation()
    {
        var junction = Assert.Single(IntersectionModel.Build(Plus()));
        var east = IntersectionModel.Evaluate(junction, movement => Volume(junction, movement, 0d, TurnKind.Through, 1800d));
        var bothWays = IntersectionModel.Evaluate(junction, movement =>
            Volume(junction, movement, 0d, TurnKind.Through, 1800d)
            + Volume(junction, movement, Math.PI, TurnKind.Through, 1800d));
        Assert.Equal(15d / 28d, east.Saturation, 6);
        Assert.Equal(east.Saturation, bothWays.Saturation, 6);
        Assert.Equal(1, east.Phases);

        var withCross = IntersectionModel.Evaluate(junction, movement =>
            Volume(junction, movement, 0d, TurnKind.Through, 1800d)
            + Volume(junction, movement, Math.PI, TurnKind.Through, 1800d)
            + Volume(junction, movement, -Math.PI / 2d, TurnKind.Through, 900d));
        Assert.Equal(0.85d, withCross.Saturation, 6);
        Assert.Equal(2, withCross.Phases);

        var left = IntersectionModel.Evaluate(junction, movement => Volume(junction, movement, 0d, TurnKind.Left, 900d));
        var through = IntersectionModel.Evaluate(junction, movement => Volume(junction, movement, 0d, TurnKind.Through, 900d));
        Assert.Equal(15d / 28d, left.Saturation, 6);
        Assert.Equal(15d / 56d, through.Saturation, 6);

        var bothAxes = IntersectionModel.Evaluate(junction, movement =>
            movement.Kind == TurnKind.Through ? 1800d : 0d);
        Assert.True(double.IsPositiveInfinity(bothAxes.Saturation));
    }

    [Fact]
    public void Assigned_turns_follow_the_path_through_the_crossing()
    {
        var settings = new TrafficSettings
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
        var result = TrafficDemand.Solve(
            Plus(),
            new[] { new TrafficParcel(0, 0, 1, 1, 600, 0, 0), new TrafficParcel(1, -1, 1, 1, 0, 600, 0) },
            settings);
        var junction = Assert.Single(result.Junctions);
        var eastbound = Approach(junction, 0d);
        var left = eastbound.Movements.Single(movement => movement.Kind == TurnKind.Left);
        Assert.Equal(600d, left.Daily.WorkOut, 3);
        Assert.Equal(600d, junction.Approaches.Sum(approach => approach.Movements.Sum(movement => movement.Daily.WorkOut)), 3);

        var southbound = Approach(junction, Math.PI / 2d);
        var right = southbound.Movements.Single(movement => movement.Kind == TurnKind.Right);
        Assert.Equal(600d, right.Daily.WorkBack, 3);
        Assert.Equal(600d, junction.Approaches.Sum(approach => approach.Movements.Sum(movement => movement.Daily.WorkBack)), 3);

        var timing = IntersectionModel.Evaluate(junction, movement => movement.Daily.VehiclesPerHour(TrafficSettings.StepOf(7), settings));
        Assert.True(timing.Saturation > 0d);
        Assert.Contains(timing.Approaches, approach => approach.LeftPerHour > 1d);
    }

    private static double Volume(Junction junction, Movement movement, double heading, TurnKind kind, double vehicles)
    {
        foreach (var approach in junction.Approaches)
        {
            if (Math.Abs(Normalize(approach.Heading) - Normalize(heading)) > 0.05)
                continue;
            if (approach.Movements.Contains(movement) && movement.Kind == kind)
                return vehicles;
        }

        return 0d;
    }

    private static Approach Approach(Junction junction, double heading) =>
        junction.Approaches.Single(approach => Math.Abs(Normalize(approach.Heading) - Normalize(heading)) < 0.05);

    private static double Normalize(double heading)
    {
        var turn = heading % (Math.PI * 2d);
        if (turn > Math.PI)
            turn -= Math.PI * 2d;
        if (turn <= -Math.PI)
            turn += Math.PI * 2d;
        return turn;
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
