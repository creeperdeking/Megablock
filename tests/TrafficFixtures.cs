namespace Megablock.Tests;

internal static class TrafficFixtures
{
    internal static TrafficDemandResult Quiet(BoulevardGraph graph, int blocks)
    {
        var parcels = new TrafficParcel[blocks];
        for (var index = 0; index < blocks; index++)
            parcels[index] = new TrafficParcel(index, 0, 1, 1, 0, 0, 0);
        return Solve(graph, parcels, Open());
    }

    private static TrafficDemandResult Solve(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings) =>
        TrafficDemand.Solve(graph, parcels, settings);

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

    private static TrafficParcel Parcel(int x, double population, double jobs) =>
        new(x, 0, 1, 1, population, jobs, 0);

    internal static BoulevardGraph Diamond(bool equal, bool blockFirst = false)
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
            2, 10, 30);
    }

    internal static (BoulevardGraph Graph, int Incoming, int Through, int Left) SignalArms()
    {
        var edges = new List<(int, int, double, double, double)>();
        void Both(int from, int to)
        {
            edges.Add((from, to, 50d, 10d, 20000d));
            edges.Add((to, from, 50d, 10d, 20000d));
        }

        Both(0, 1);
        Both(1, 2);
        Both(1, 3);
        Both(1, 4);
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (1d, -1d), (1d, 1d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 2), (2, 3) },
            3, 10, 30);
        return (graph, Link(graph, 0, 1), Link(graph, 1, 2), Link(graph, 1, 3));
    }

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
