using Xunit;

namespace Megablock.Tests;

public class TrafficDemandTests
{
    [Fact]
    public void A_corridor_puts_the_same_daily_journeys_on_every_edge_and_the_return()
    {
        var result = Solve(Corridor(), new[]
        {
            Parcel(0, 0, 600, 0),
            Parcel(4, 0, 0, 600),
        }, Open());

        var settings = Open();
        foreach (var link in result.Graph.Links)
        {
            var volume = result.Volumes[IndexOf(result, link)];
            if (link.From < link.To)
            {
                Assert.Equal(600, volume.WorkOut, 3);
                Assert.Equal(0, volume.WorkBack, 3);
                Assert.Equal(210, volume.VehiclesPerHour(7, settings), 3);
            }
            else
            {
                Assert.Equal(0, volume.WorkOut, 3);
                Assert.Equal(600, volume.WorkBack, 3);
                Assert.Equal(0, volume.VehiclesPerHour(7, settings), 3);
            }
        }

        Assert.Equal(4, result.Path(0, 1, returning: false).Length);
        Assert.Equal(4, result.Path(0, 1, returning: true).Length);
    }

    [Fact]
    public void Hourly_bins_add_back_to_the_daily_assigned_volume()
    {
        var settings = Open();
        var result = Solve(Corridor(), new[]
        {
            Parcel(0, 0, 600, 0, commercial: 0),
            Parcel(4, 0, 0, 600, commercial: 400),
        }, settings);
        settings.ShoppingVisitsPercent = 100;
        var withShop = Solve(Corridor(), new[]
        {
            Parcel(0, 0, 600, 0, commercial: 0),
            Parcel(4, 0, 0, 600, commercial: 400),
        }, settings);

        foreach (var volume in withShop.Volumes)
        {
            var hours = 0d;
            for (var hour = 0; hour < 24; hour++)
                hours += volume.VehiclesPerHour(hour, settings);
            Assert.Equal(volume.Daily, hours, 3);
            Assert.False(double.IsNaN(hours));
        }
    }

    [Fact]
    public void Competing_origins_cannot_exceed_the_jobs()
    {
        var nodes = new[] { (0d, 0d), (0d, 1d), (0d, 2d), (1d, 0d) };
        var edges = new List<(int, int, double, double, double)>();
        for (var origin = 0; origin < 3; origin++)
        {
            edges.Add((origin, 3, 100d, 10d, 1600d));
            edges.Add((3, origin, 100d, 10d, 1600d));
        }

        var graph = BoulevardGraph.FromDirected(nodes, edges.ToArray(), new[] { (0, 0), (1, 1), (2, 2), (3, 3) }, 4, 5, 30);
        var parcels = new[]
        {
            Parcel(0, 0, 100, 0),
            Parcel(0, 1, 100, 0),
            Parcel(0, 2, 100, 0),
            Parcel(1, 0, 0, 150),
        };
        var result = Solve(graph, parcels, Open());

        Assert.Equal(150, result.Blocks.Sum(block => block.AssignedWorkers), 3);
        Assert.Equal(150, result.Blocks.Take(3).Sum(block => block.UnmatchedWorkers), 3);
        Assert.Equal(0, result.Blocks[3].VacantJobs, 3);
        Assert.All(result.Blocks, block => Assert.True(block.AssignedWorkers <= block.Workforce + 1e-6));
        Assert.Equal(150, result.Blocks.Sum(block => block.Workplaces.Where(trip => trip.Destination == 3).Sum(trip => trip.Workers)), 3);
    }

    [Fact]
    public void Same_block_trips_stay_off_the_boulevard()
    {
        var graph = BoulevardGraph.FromDirected(new[] { (0d, 0d) }, Array.Empty<(int, int, double, double, double)>(), new[] { (0, 0) }, 1, 10, 30);
        var result = Solve(graph, new[] { Parcel(0, 0, 80, 100, commercial: 50) }, Open());

        Assert.Equal(80, result.Blocks[0].AssignedWorkers, 3);
        Assert.Equal(20, result.Blocks[0].VacantJobs, 3);
        Assert.Equal(0, result.Blocks[0].UnmatchedWorkers, 3);
        Assert.Equal(0, result.Blocks[0].UnmetShopping, 3);
        Assert.Equal(80, result.Blocks[0].Workplaces.Single(trip => trip.Destination == 0).Workers, 3);
        Assert.All(result.Volumes, volume => Assert.Equal(0, volume.Daily, 3));
    }

    [Fact]
    public void A_one_way_street_does_not_invent_the_return_trip()
    {
        var edges = new (int, int, double, double, double)[]
        {
            (0, 1, 100, 10, 1600),
            (1, 2, 100, 10, 1600),
        };
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d) },
            edges,
            new[] { (0, 0), (1, 2) },
            2,
            10,
            30);
        var result = Solve(graph, new[] { Parcel(0, 0, 40, 0), Parcel(2, 0, 0, 40) }, Open());

        Assert.Equal(40, result.Blocks[0].UnmatchedWorkers, 3);
        Assert.Equal(0, result.Blocks[0].AssignedWorkers, 3);
        Assert.All(result.Volumes, volume => Assert.Equal(0, volume.Daily, 3));
        Assert.NotEmpty(result.Path(0, 1, returning: false));
        Assert.Empty(result.Path(0, 1, returning: true));
    }

    [Fact]
    public void Separated_blocks_record_unreachable_demand_instead_of_inventing_a_road()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 10, 10, 50, 0, 0),
            new TrafficParcel(30, 0, 10, 10, 0, 50, 80),
        };
        var result = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, Open()), parcels, Open());

        Assert.Equal(50, result.Blocks[0].UnmatchedWorkers, 3);
        Assert.Equal(50, result.Blocks[0].UnmetShopping, 3);
        Assert.All(result.Volumes, volume => Assert.Equal(0, volume.Daily, 3));
        Assert.All(result.Volumes, volume => Assert.False(double.IsNaN(volume.VehiclesPerHour(8, Open()))));
    }

    [Fact]
    public void A_path_between_blocks_does_not_cross_the_block_in_between()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 100, 100, 10, 0, 0),
            new TrafficParcel(100, 0, 100, 100, 0, 0, 0),
            new TrafficParcel(200, 0, 100, 100, 0, 10, 0),
        };
        var result = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, Open()), parcels, Open());
        var path = result.Path(0, 2, returning: false);

        Assert.NotEmpty(path);
        foreach (var link in path)
        {
            foreach (var node in new[] { result.Graph.Nodes[result.Graph.Links[link].From], result.Graph.Nodes[result.Graph.Links[link].To] })
            {
                Assert.False(node.XCells > 100 && node.XCells < 200 && node.YCells > 0 && node.YCells < 100);
            }
        }
    }

    [Fact]
    public void Adjacent_blocks_share_one_copy_of_the_boulevard_between_them()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 100, 100, 0, 0, 0),
            new TrafficParcel(100, 0, 100, 100, 0, 0, 0),
        };
        var graph = BoulevardGraph.FromParcels(parcels, Open());
        var seen = new HashSet<int>();
        var length = 0d;
        for (var index = 0; index < graph.Links.Length; index++)
        {
            var link = graph.Links[index];
            if (!seen.Add(link.RoadId))
                continue;
            var from = graph.Nodes[link.From];
            var to = graph.Nodes[link.To];
            if (Math.Abs(from.XCells - 100) < 1e-3 && Math.Abs(to.XCells - 100) < 1e-3)
                length += link.LengthMeters;
        }

        Assert.Equal(300, length, 1);
    }

    [Fact]
    public void Morning_and_evening_use_opposite_directions()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 100, 100, 1000, 0, 0),
            new TrafficParcel(100, 0, 100, 100, 0, 0, 0),
            new TrafficParcel(200, 0, 100, 100, 0, 1000, 0),
        };
        var settings = Open();
        var result = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
        var outbound = -1;
        for (var index = 0; index < result.Graph.Links.Length; index++)
        {
            var link = result.Graph.Links[index];
            var from = result.Graph.Nodes[link.From];
            var to = result.Graph.Nodes[link.To];
            if (to.XCells > from.XCells + 1 && result.Volumes[index].WorkOut > 1)
            {
                outbound = index;
                break;
            }
        }

        Assert.True(outbound >= 0);
        var back = result.Graph.Links[outbound].Opposite;
        Assert.True(result.Volumes[outbound].VehiclesPerHour(7, settings) > 1);
        Assert.Equal(0, result.Volumes[outbound].VehiclesPerHour(17, settings), 3);
        Assert.Equal(0, result.Volumes[back].VehiclesPerHour(7, settings), 3);
        Assert.True(result.Volumes[back].VehiclesPerHour(17, settings) > 1);
    }

    [Fact]
    public void Empty_profiles_and_missing_capacity_do_not_produce_NaN()
    {
        var settings = Open();
        Array.Clear(settings.ToWork);
        var result = Solve(Corridor(), new[] { Parcel(0, 0, 0, 0), Parcel(4, 0, 0, 0) }, settings);
        Assert.All(result.Volumes, volume => Assert.Equal(0, volume.VehiclesPerHour(7, settings)));
        Assert.All(result.Blocks, block => Assert.Equal(0, block.AssignedWorkers));

        var closed = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 100d, 10d, 0d), (1, 0, 100d, 10d, 0d) },
            new[] { (0, 0), (1, 1) },
            2,
            10,
            30);
        var demand = Solve(closed, new[] { Parcel(0, 0, 10, 0), Parcel(1, 0, 0, 10) }, Open());
        Assert.All(demand.Graph.Links, link => Assert.Null(Saturation(demand.Volumes[0].VehiclesPerHour(7, Open()), link.CapacityPerHour)));
    }

    [Fact]
    public void Changing_only_the_hour_shape_keeps_the_daily_assignment()
    {
        var parcels = new[] { Parcel(0, 0, 600, 0), Parcel(4, 0, 0, 600) };
        var first = Solve(Corridor(), parcels, Open());
        var shifted = Open();
        TrafficSettings.SetShare(shifted.ToWork, 7, 10);
        var second = Solve(Corridor(), parcels, shifted);

        Assert.Equal(first.Volumes.Sum(volume => volume.WorkOut), second.Volumes.Sum(volume => volume.WorkOut), 3);
        Assert.NotEqual(
            first.Volumes.Sum(volume => volume.VehiclesPerHour(7, Open())),
            second.Volumes.Sum(volume => volume.VehiclesPerHour(7, shifted)),
            1);
    }

    private static TrafficDemandResult Solve(BoulevardGraph graph, IReadOnlyList<TrafficParcel> parcels, TrafficSettings settings) =>
        TrafficDemand.Solve(graph, parcels, settings);

    private static BoulevardGraph Corridor()
    {
        var nodes = new[] { (0d, 0d), (1d, 0d), (2d, 0d), (3d, 0d), (4d, 0d) };
        var edges = new List<(int From, int To, double Length, double Speed, double Capacity)>();
        for (var index = 0; index < 4; index++)
        {
            edges.Add((index, index + 1, 100, 10, 1600));
            edges.Add((index + 1, index, 100, 10, 1600));
        }

        return BoulevardGraph.FromDirected(nodes, edges.ToArray(), new[] { (0, 0), (1, 4) }, 2, 10, 30);
    }

    private static TrafficParcel Parcel(int x, int y, double population, double jobs, double commercial = 0) =>
        new(x, y, 1, 1, population, jobs, commercial);

    private static TrafficSettings Open()
    {
        var settings = new TrafficSettings
        {
            EmployedResidentPercent = 100,
            WorkplaceAttendancePercent = 100,
            ShoppingVisitsPercent = 100,
            WorkCarModePercent = 100,
            ShoppingCarModePercent = 100,
            WorkOccupantsPerVehicle = 1,
            ShoppingOccupantsPerVehicle = 1,
            TauWorkSeconds = 100000,
            TauShopSeconds = 100000,
        };
        return settings;
    }

    private static int IndexOf(TrafficDemandResult result, TrafficLink link)
    {
        for (var index = 0; index < result.Graph.Links.Length; index++)
        {
            if (result.Graph.Links[index].From == link.From && result.Graph.Links[index].To == link.To)
                return index;
        }

        throw new InvalidOperationException("Missing link.");
    }

    private static double? Saturation(double demand, double capacity) =>
        capacity > 0d && double.IsFinite(demand) ? demand / capacity : null;
}
