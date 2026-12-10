namespace Megablock;

/// <summary>Daily vehicle journeys on one directed boulevard edge. Fractional vehicles are expected.</summary>
public struct EdgeVolume
{
    public double WorkOut;
    public double WorkBack;
    public double ShopOut;
    public double ShopBack;

    public double VehiclesPerHour(int hour, TrafficSettings settings)
    {
        if (hour < 0 || hour >= TrafficSettings.Hours)
            return 0d;
        return WorkOut * TrafficSettings.Fraction(settings.ToWork, hour)
            + WorkBack * TrafficSettings.Fraction(settings.FromWork, hour)
            + ShopOut * TrafficSettings.Fraction(settings.Shopping, hour)
            + ShopBack * settings.ShoppingReturnFraction(hour);
    }

    public double Daily => WorkOut + WorkBack + ShopOut + ShopBack;
}

public sealed class BlockTrafficReport
{
    public double Workforce { get; init; }
    public double AssignedWorkers { get; init; }
    public double UnmatchedWorkers { get; init; }
    public double IterationResidual { get; init; }
    public double Jobs { get; init; }
    public double VacantJobs { get; init; }
    public double ShoppingVisits { get; init; }
    public double UnmetShopping { get; init; }
    public (int Destination, double Workers)[] Workplaces { get; init; } = Array.Empty<(int, double)>();
    public (int Destination, double Visits)[] Shops { get; init; } = Array.Empty<(int, double)>();
}

/// <summary>
/// Static weekday assignment for one city snapshot. Hourly figures are a weighting of these
/// daily edge totals, so moving the hour does not rebuild paths or the OD matrix.
/// This is assigned departure demand, not measured speed or a queue.
/// </summary>
public sealed class TrafficDemandResult
{
    public required BoulevardGraph Graph { get; init; }
    public required TrafficParcel[] Parcels { get; init; }
    public required EdgeVolume[] Volumes { get; init; }
    public required BlockTrafficReport[] Blocks { get; init; }
    public required double[][] OutwardSeconds { get; init; }
    public required double[][] ReturnSeconds { get; init; }
    public TrafficStamp Stamp { get; init; }

    public int[] Path(int origin, int destination, bool returning)
    {
        if (origin < 0 || destination < 0 || origin >= Graph.Gates.Length || destination >= Graph.Gates.Length)
            return Array.Empty<int>();
        if (returning)
        {
            if (double.IsPositiveInfinity(ReturnSeconds[origin][destination]))
                return Array.Empty<int>();
            return Graph.PathTo(Graph.Route(origin, towardOrigin: true), destination, towardOrigin: true);
        }

        if (double.IsPositiveInfinity(OutwardSeconds[origin][destination]))
            return Array.Empty<int>();
        return Graph.PathTo(Graph.Route(origin, towardOrigin: false), destination, towardOrigin: false);
    }

    public int ParcelAt(double cellX, double cellY)
    {
        for (var index = Parcels.Length - 1; index >= 0; index--)
        {
            var parcel = Parcels[index];
            if (cellX >= parcel.X && cellY >= parcel.Y && cellX < parcel.X + parcel.Width && cellY < parcel.Y + parcel.Height)
                return index;
        }

        return -1;
    }
}

public readonly record struct TrafficStamp(int Geometry, int Demand)
{
    public static TrafficStamp Capture(CityDocument city, TemplateLibrary library, TrafficSettings settings) =>
        new(GeometryOf(city, library), DemandOf(settings));

    public static int DemandOf(TrafficSettings settings)
    {
        var hash = 17;
        hash = Mix(hash, settings.EmployedResidentPercent);
        hash = Mix(hash, settings.WorkplaceAttendancePercent);
        hash = Mix(hash, settings.ShoppingVisitsPercent);
        hash = Mix(hash, settings.WorkCarModePercent);
        hash = Mix(hash, settings.ShoppingCarModePercent);
        hash = Mix(hash, settings.WorkOccupantsPerVehicle);
        hash = Mix(hash, settings.ShoppingOccupantsPerVehicle);
        hash = Mix(hash, settings.TauWorkSeconds);
        hash = Mix(hash, settings.TauShopSeconds);
        hash = Mix(hash, settings.AccessSeconds);
        hash = Mix(hash, settings.IntrablockSeconds);
        hash = Mix(hash, settings.BoulevardSpeedKmh);
        hash = Mix(hash, settings.BoulevardLanesPerDirection);
        hash = Mix(hash, settings.BoulevardVehiclesPerHourPerLane);
        hash = Mix(hash, settings.ShoppingReturnDelayHours);
        return hash;
    }

    public static int GeometryOf(CityDocument city, TemplateLibrary library)
    {
        var hash = 17;
        foreach (var placement in city.Placements.OrderBy(item => item.X).ThenBy(item => item.Y).ThenBy(item => item.TemplateId, StringComparer.Ordinal))
        {
            hash = Mix(hash, placement.X);
            hash = Mix(hash, placement.Y);
            hash = Mix(hash, placement.Symmetry);
            hash = Mix(hash, placement.TemplateId);
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            hash = Mix(hash, template.Width);
            hash = Mix(hash, template.Height);
            hash = Mix(hash, template.Revision);
            hash = Mix(hash, template.Stats.PopulationCapacity);
            hash = Mix(hash, template.Stats.Jobs);
            hash = Mix(hash, template.Stats.CommercialFloorM2);
        }

        return hash;
    }

    private static int Mix(int hash, int value) => unchecked(hash * 397 ^ value);
    private static int Mix(int hash, double value) => Mix(hash, value.GetHashCode());
    private static int Mix(int hash, string value) => Mix(hash, StringComparer.Ordinal.GetHashCode(value));
}

public static class TrafficDemand
{
    private const double Tolerance = 1e-4;
    private const int IterationLimit = 48;

    public static TrafficDemandResult Compile(CityDocument city, TemplateLibrary library)
    {
        var parcels = new List<TrafficParcel>(city.Placements.Count);
        foreach (var placement in city.Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            var (width, height) = BlockSymmetry.OrientedSize(template.Width, template.Height, placement.Symmetry);
            var stats = template.Stats;
            parcels.Add(new TrafficParcel(
                placement.X,
                placement.Y,
                width,
                height,
                stats.PopulationCapacity,
                stats.Jobs,
                stats.CommercialFloorM2));
        }

        return Solve(
            BoulevardGraph.FromParcels(parcels, city.Traffic),
            parcels,
            city.Traffic,
            TrafficStamp.Capture(city, library, city.Traffic));
    }

    public static TrafficDemandResult Solve(
        BoulevardGraph graph,
        IReadOnlyList<TrafficParcel> parcels,
        TrafficSettings settings,
        TrafficStamp stamp = default)
    {
        var count = parcels.Count;
        var outward = new double[count][];
        var homeward = new double[count][];
        for (var origin = 0; origin < count; origin++)
        {
            var forward = graph.Route(origin, towardOrigin: false);
            var back = graph.Route(origin, towardOrigin: true);
            outward[origin] = new double[count];
            homeward[origin] = new double[count];
            for (var destination = 0; destination < count; destination++)
            {
                outward[origin][destination] = graph.TimeTo(forward, destination);
                homeward[origin][destination] = graph.TimeTo(back, destination);
            }
        }

        var workforce = new double[count];
        var jobs = new double[count];
        var shopping = new double[count];
        var employed = Math.Clamp(settings.EmployedResidentPercent, 0d, 100d) / 100d;
        var shopRate = Math.Clamp(settings.ShoppingVisitsPercent, 0d, 100d) / 100d;
        for (var index = 0; index < count; index++)
        {
            var people = Math.Max(0d, parcels[index].Population);
            workforce[index] = people * employed;
            jobs[index] = Math.Max(0d, parcels[index].Jobs);
            shopping[index] = people * shopRate;
        }

        var work = AllocateWorkers(workforce, jobs, outward, homeward, settings);
        var shops = AllocateShopping(shopping, parcels, outward, homeward, settings);
        var volumes = Assign(graph, work.Trips, shops.Trips, settings);
        var reports = new BlockTrafficReport[count];
        for (var index = 0; index < count; index++)
        {
            reports[index] = new BlockTrafficReport
            {
                Workforce = workforce[index],
                AssignedWorkers = work.Assigned[index],
                UnmatchedWorkers = work.Unmatched[index],
                IterationResidual = work.Residual[index],
                Jobs = jobs[index],
                VacantJobs = work.Vacant[index],
                ShoppingVisits = shopping[index],
                UnmetShopping = shops.Unmet[index],
                Workplaces = work.ByOrigin[index],
                Shops = shops.ByOrigin[index],
            };
        }

        return new TrafficDemandResult
        {
            Graph = graph,
            Parcels = parcels.ToArray(),
            Volumes = volumes,
            Blocks = reports,
            OutwardSeconds = outward,
            ReturnSeconds = homeward,
            Stamp = stamp,
        };
    }

    private static Allocation AllocateWorkers(
        double[] workforce,
        double[] jobs,
        double[][] outward,
        double[][] homeward,
        TrafficSettings settings)
    {
        var count = workforce.Length;
        var remainingWorkers = (double[])workforce.Clone();
        var remainingJobs = (double[])jobs.Clone();
        var trips = new Dictionary<(int Origin, int Destination), double>();
        var tau = settings.TauWorkSeconds > 0 ? settings.TauWorkSeconds : 1200d;
        for (var iteration = 0; iteration < IterationLimit; iteration++)
        {
            var proposals = new List<(int Origin, int Destination, double Amount)>();
            for (var origin = 0; origin < count; origin++)
            {
                if (remainingWorkers[origin] <= Tolerance)
                    continue;
                var weights = new List<(int Destination, double Weight)>();
                var sum = 0d;
                for (var destination = 0; destination < count; destination++)
                {
                    if (remainingJobs[destination] <= Tolerance || !RoundTrip(outward, homeward, origin, destination))
                        continue;
                    var weight = Gravity(remainingJobs[destination], outward[origin][destination], tau);
                    if (weight <= 0d)
                        continue;
                    weights.Add((destination, weight));
                    sum += weight;
                }

                if (sum <= 0d)
                    continue;
                foreach (var (destination, weight) in weights)
                    proposals.Add((origin, destination, remainingWorkers[origin] * weight / sum));
            }

            if (proposals.Count == 0)
                break;
            var demand = new double[count];
            foreach (var proposal in proposals)
                demand[proposal.Destination] += proposal.Amount;
            var jobSnapshot = (double[])remainingJobs.Clone();
            var accepted = 0d;
            foreach (var proposal in proposals)
            {
                var total = demand[proposal.Destination];
                var factor = total > 0d ? Math.Min(1d, jobSnapshot[proposal.Destination] / total) : 0d;
                var take = proposal.Amount * factor;
                if (take <= 0d)
                    continue;
                accepted += take;
                var key = (proposal.Origin, proposal.Destination);
                trips[key] = trips.GetValueOrDefault(key) + take;
                remainingWorkers[proposal.Origin] = Math.Max(0d, remainingWorkers[proposal.Origin] - take);
                remainingJobs[proposal.Destination] = Math.Max(0d, remainingJobs[proposal.Destination] - take);
            }

            if (accepted <= Tolerance)
                break;
        }

        var assigned = new double[count];
        var unmatched = new double[count];
        var residual = new double[count];
        var byOrigin = new (int Destination, double Workers)[count][];
        var lists = new List<(int Destination, double Workers)>[count];
        for (var index = 0; index < count; index++)
            lists[index] = new List<(int, double)>();
        foreach (var (key, amount) in trips)
        {
            if (amount <= Tolerance)
                continue;
            assigned[key.Origin] += amount;
            lists[key.Origin].Add((key.Destination, amount));
        }

        for (var origin = 0; origin < count; origin++)
        {
            lists[origin].Sort((left, right) => right.Workers.CompareTo(left.Workers));
            byOrigin[origin] = lists[origin].ToArray();
            var left = remainingWorkers[origin];
            if (left <= Tolerance)
                continue;
            var reachable = false;
            for (var destination = 0; destination < count; destination++)
            {
                if (remainingJobs[destination] > Tolerance && RoundTrip(outward, homeward, origin, destination))
                {
                    reachable = true;
                    break;
                }
            }

            if (reachable)
                residual[origin] = left;
            else
                unmatched[origin] = left;
        }

        return new Allocation(trips, assigned, unmatched, residual, remainingJobs, byOrigin);
    }

    private static ShoppingPlan AllocateShopping(
        double[] demand,
        IReadOnlyList<TrafficParcel> parcels,
        double[][] outward,
        double[][] homeward,
        TrafficSettings settings)
    {
        var count = demand.Length;
        var tau = settings.TauShopSeconds > 0 ? settings.TauShopSeconds : 480d;
        var trips = new Dictionary<(int Origin, int Destination), double>();
        var unmet = new double[count];
        var byOrigin = new (int Destination, double Visits)[count][];
        for (var origin = 0; origin < count; origin++)
        {
            var list = new List<(int Destination, double Visits)>();
            if (demand[origin] <= Tolerance)
            {
                byOrigin[origin] = Array.Empty<(int, double)>();
                continue;
            }

            var weights = new List<(int Destination, double Weight)>();
            var sum = 0d;
            for (var destination = 0; destination < count; destination++)
            {
                var floor = parcels[destination].CommercialFloorM2;
                if (floor <= Tolerance || !RoundTrip(outward, homeward, origin, destination))
                    continue;
                var weight = Gravity(floor, outward[origin][destination], tau);
                if (weight <= 0d)
                    continue;
                weights.Add((destination, weight));
                sum += weight;
            }

            if (sum <= 0d)
            {
                unmet[origin] = demand[origin];
                byOrigin[origin] = Array.Empty<(int, double)>();
                continue;
            }

            foreach (var (destination, weight) in weights)
            {
                var visits = demand[origin] * weight / sum;
                if (visits <= Tolerance)
                    continue;
                trips[(origin, destination)] = visits;
                list.Add((destination, visits));
            }

            list.Sort((left, right) => right.Visits.CompareTo(left.Visits));
            byOrigin[origin] = list.ToArray();
        }

        return new ShoppingPlan(trips, unmet, byOrigin);
    }

    private static EdgeVolume[] Assign(
        BoulevardGraph graph,
        Dictionary<(int Origin, int Destination), double> work,
        Dictionary<(int Origin, int Destination), double> shops,
        TrafficSettings settings)
    {
        var volumes = new EdgeVolume[graph.Links.Length];
        var origins = new HashSet<int>();
        foreach (var key in work.Keys)
            origins.Add(key.Origin);
        foreach (var key in shops.Keys)
            origins.Add(key.Origin);
        foreach (var origin in origins)
        {
            RouteSearch? forward = null;
            RouteSearch? back = null;
            foreach (var (key, people) in work)
            {
                if (key.Origin != origin || key.Origin == key.Destination)
                    continue;
                var vehicles = Vehicles(people, settings.WorkplaceAttendancePercent, settings.WorkCarModePercent, settings.WorkOccupantsPerVehicle);
                if (vehicles <= 0d)
                    continue;
                forward ??= graph.Route(origin, towardOrigin: false);
                back ??= graph.Route(origin, towardOrigin: true);
                Add(volumes, graph.PathTo(forward, key.Destination, towardOrigin: false), vehicles, work: true, outbound: true);
                Add(volumes, graph.PathTo(back, key.Destination, towardOrigin: true), vehicles, work: true, outbound: false);
            }

            foreach (var (key, people) in shops)
            {
                if (key.Origin != origin || key.Origin == key.Destination)
                    continue;
                var vehicles = Vehicles(people, 100d, settings.ShoppingCarModePercent, settings.ShoppingOccupantsPerVehicle);
                if (vehicles <= 0d)
                    continue;
                forward ??= graph.Route(origin, towardOrigin: false);
                back ??= graph.Route(origin, towardOrigin: true);
                Add(volumes, graph.PathTo(forward, key.Destination, towardOrigin: false), vehicles, work: false, outbound: true);
                Add(volumes, graph.PathTo(back, key.Destination, towardOrigin: true), vehicles, work: false, outbound: false);
            }
        }

        return volumes;
    }

    private static void Add(EdgeVolume[] volumes, int[] path, double vehicles, bool work, bool outbound)
    {
        foreach (var link in path)
        {
            if (work && outbound)
                volumes[link].WorkOut += vehicles;
            else if (work)
                volumes[link].WorkBack += vehicles;
            else if (outbound)
                volumes[link].ShopOut += vehicles;
            else
                volumes[link].ShopBack += vehicles;
        }
    }

    private static double Vehicles(double people, double firstPercent, double carPercent, double occupancy)
    {
        if (people <= 0d || occupancy <= 0d)
            return 0d;
        return people
            * Math.Clamp(firstPercent, 0d, 100d) / 100d
            * Math.Clamp(carPercent, 0d, 100d) / 100d
            / occupancy;
    }

    private static bool RoundTrip(double[][] outward, double[][] homeward, int origin, int destination) =>
        !double.IsPositiveInfinity(outward[origin][destination]) && !double.IsPositiveInfinity(homeward[origin][destination]);

    private static double Gravity(double attraction, double seconds, double tau)
    {
        if (attraction <= 0d || tau <= 0d || double.IsInfinity(seconds))
            return 0d;
        var decay = Math.Exp(-seconds / tau);
        return double.IsFinite(decay) ? attraction * decay : 0d;
    }

    private readonly record struct Allocation(
        Dictionary<(int Origin, int Destination), double> Trips,
        double[] Assigned,
        double[] Unmatched,
        double[] Residual,
        double[] Vacant,
        (int Destination, double Workers)[][] ByOrigin);

    private readonly record struct ShoppingPlan(
        Dictionary<(int Origin, int Destination), double> Trips,
        double[] Unmet,
        (int Destination, double Visits)[][] ByOrigin);
}
