namespace Megablock;

/// <summary>Daily vehicle journeys on one directed boulevard edge. Fractional vehicles are expected.</summary>
public struct EdgeVolume
{
    public double WorkOut;
    public double WorkBack;
    public double ShopOut;
    public double ShopBack;

    public double VehiclesPerHour(int step, TrafficSettings settings)
    {
        if (step < 0 || step >= TrafficSettings.Steps)
            return 0d;
        var departures = WorkOut * TrafficSettings.Fraction(settings.ToWork, step)
            + WorkBack * TrafficSettings.Fraction(settings.FromWork, step)
            + ShopOut * TrafficSettings.Fraction(settings.Shopping, step)
            + ShopBack * settings.ShoppingReturnFraction(step);
        return departures * TrafficSettings.StepsPerHour;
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
/// Static weekday assignment for one city snapshot. Each 10-minute figure is a weighting of these
/// daily edge totals, so moving the clock does not rebuild paths or the OD matrix.
/// This is assigned departure demand, not measured speed or a queue.
/// </summary>
public sealed class TrafficDemandResult
{
    public required BoulevardGraph Graph { get; init; }
    public required TrafficParcel[] Parcels { get; init; }
    public required EdgeVolume[] Volumes { get; init; }
    public required Junction[] Junctions { get; init; }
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

    public int ParcelAt(double cellX, double cellY) => TrafficParcel.Find(Parcels, cellX, cellY);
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
        hash = Mix(hash, settings.ShoppingReturnDelayHours);
        foreach (var curve in new[] { settings.ToWork, settings.FromWork, settings.Shopping })
            foreach (double value in curve) hash = Mix(hash, value);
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
            if (placement.Stock is { } stock)
            {
                hash = Mix(hash, stock.Residents);
                hash = Mix(hash, stock.ActiveJobs.Total);
                hash = Mix(hash, stock.ActiveJobs.Office);
                hash = Mix(hash, stock.ActiveJobs.Commercial);
                hash = Mix(hash, stock.Skills.QualifiedShare);
                hash = Mix(hash, stock.Skills.RequiredShare);
                if (stock.Labour is { } labour)
                {
                    hash = Mix(hash, labour.Share);
                    hash = Mix(hash, labour.CityPercent);
                }
            }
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

    public static TrafficParcel[] CaptureParcels(CityDocument city, TemplateLibrary library)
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
                placement.Stock?.Residents ?? stats.PopulationCapacity,
                placement.Stock?.ActiveJobs.Total ?? stats.Jobs,
                stats.CommercialFloorM2 * (placement.Stock != null && stats.CommercialJobs > 0
                    ? placement.Stock.ActiveJobs.Commercial / stats.CommercialJobs : 1))
                {
                    Skills = placement.Stock?.Skills ?? default,
                    ResidentWorkerShare = placement.Stock?.Labour is { } local &&
                        local.CityPercent == city.Traffic.EmployedResidentPercent ? local.Share : null
                });
        }

        return parcels.ToArray();
    }

    public static TrafficDemandResult Compile(CityDocument city, TemplateLibrary library)
    {
        var parcels = CaptureParcels(city, library);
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
        var forwardSearch = new RouteSearch[count];
        var backSearch = new RouteSearch[count];
        for (var origin = 0; origin < count; origin++)
        {
            var forward = graph.Route(origin, towardOrigin: false);
            var back = graph.Route(origin, towardOrigin: true);
            forwardSearch[origin] = forward;
            backSearch[origin] = back;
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
            workforce[index] = parcels[index].Workers(employed);
            jobs[index] = Math.Max(0d, parcels[index].Jobs);
            shopping[index] = people * shopRate;
        }

        var work = AllocateWorkers(workforce, jobs, outward, homeward, settings);
        var shops = AllocateShopping(shopping, parcels, outward, homeward, settings);
        var junctions = IntersectionModel.Build(graph);
        var volumes = Assign(graph, work.PhysicalTrips!, shops.Trips, settings, forwardSearch, backSearch, junctions);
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
            Junctions = junctions,
            Blocks = reports,
            OutwardSeconds = outward,
            ReturnSeconds = homeward,
            Stamp = stamp,
        };
    }

    internal static Allocation AllocateWorkers(
        double[] workforce,
        double[] jobs,
        double[][] outward,
        double[][] homeward,
        TrafficSettings settings,
        Func<int, int, bool>? eligible = null,
        CancellationToken cancellation = default, bool repair = false)
    {
        // Planning keeps even tiny matches in its ledgers. Preserve the frozen
        // traffic report's historical display threshold for existing callers.
        var tau = settings.TauWorkSeconds > 0 ? settings.TauWorkSeconds : 1200d;
        return AllocateCapacity(workforce, jobs,
            (h,j) => eligible?.Invoke(h,j) ?? RoundTrip(outward,homeward,h,j),
            (h,j) => outward[h][j], tau, cancellation, repair, eligible == null);
    }

    // Same frozen proposal / acceptance rule for rectangular markets. The unit
    // of both margins must agree (workers for employment, visits for retail).
    internal static Allocation AllocateCapacity(double[] workforce, double[] jobs,
        Func<int,int,bool> allowed, Func<int,int,double> cost, double tau,
        CancellationToken cancellation, bool repair, bool legacy = false)
    {
        var count = workforce.Length;
        var remainingWorkers = (double[])workforce.Clone();
        var remainingJobs = (double[])jobs.Clone();
        var trips = new Dictionary<(int Origin, int Destination), double>();
        for (var iteration = 0; iteration < IterationLimit; iteration++)
        {
            var proposals = new List<(int Origin, int Destination, double Amount)>();
            for (var origin = 0; origin < count; origin++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (remainingWorkers[origin] <= Tolerance)
                    continue;
                var weights = new List<(int Destination, double Weight)>();
                var sum = 0d;
                for (var destination = 0; destination < jobs.Length; destination++)
                {
                    if (remainingJobs[destination] <= Tolerance || !allowed(origin, destination))
                        continue;
                    var weight = Gravity(remainingJobs[destination], cost(origin,destination), tau);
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
            var demand = new double[jobs.Length];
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

        var recovered = repair
            ? WorkAccess.Exchange(trips, remainingWorkers, remainingJobs, allowed, cost, cancellation)
            : 0;
        var assigned = new double[count];
        var unmatched = new double[count];
        var residual = new double[count];
        var byOrigin = new (int Destination, double Workers)[count][];
        var lists = new List<(int Destination, double Workers)>[count];
        for (var index = 0; index < count; index++)
            lists[index] = new List<(int, double)>();
        foreach (var (key, amount) in trips)
        {
            if (amount <= 0 || (amount <= Tolerance && legacy))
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
            {
                if (!legacy)
                    residual[origin] = left;
                continue;
            }
            var reachable = false;
            for (var destination = 0; destination < jobs.Length; destination++)
            {
                if (remainingJobs[destination] > Tolerance && allowed(origin, destination))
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

        return new Allocation(legacy ? trips : null, assigned, unmatched, residual, remainingJobs, byOrigin, recovered);
    }

    internal static ShoppingPlan AllocateShopping(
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
        TrafficSettings settings,
        RouteSearch[] forwardSearch,
        RouteSearch[] backSearch,
        Junction[] junctions)
    {
        var volumes = new EdgeVolume[graph.Links.Length];
        var scratch = new EdgeVolume[graph.Links.Length];
        var stamp = new int[graph.Links.Length];
        var generation = 1;
        var count = forwardSearch.Length;
        var workFrom = new List<(int Destination, double Vehicles)>[count];
        var shopFrom = new List<(int Destination, double Vehicles)>[count];
        foreach (var (key, people) in work)
        {
            if (key.Origin == key.Destination || (uint)key.Origin >= (uint)count)
                continue;
            var vehicles = Vehicles(people, settings.WorkplaceAttendancePercent, settings.WorkCarModePercent, settings.WorkOccupantsPerVehicle);
            if (vehicles <= 0d)
                continue;
            (workFrom[key.Origin] ??= new List<(int, double)>()).Add((key.Destination, vehicles));
        }

        foreach (var (key, people) in shops)
        {
            if (key.Origin == key.Destination || (uint)key.Origin >= (uint)count)
                continue;
            var vehicles = Vehicles(people, 100d, settings.ShoppingCarModePercent, settings.ShoppingOccupantsPerVehicle);
            if (vehicles <= 0d)
                continue;
            (shopFrom[key.Origin] ??= new List<(int, double)>()).Add((key.Destination, vehicles));
        }

        for (var origin = 0; origin < count; origin++)
        {
            if (workFrom[origin] == null && shopFrom[origin] == null)
                continue;
            Pour(graph, PathDag.Compile(graph, forwardSearch[origin], towardOrigin: false), workFrom[origin], shopFrom[origin], volumes, outbound: true, junctions, scratch, stamp, generation);
            generation++;
            Pour(graph, PathDag.Compile(graph, backSearch[origin], towardOrigin: true), workFrom[origin], shopFrom[origin], volumes, outbound: false, junctions, scratch, stamp, generation);
            generation++;
        }

        return volumes;
    }

    /// <summary>
    /// Sends every trip from one block along its shortest-path streets, split by how many of those paths use each street.
    /// One walk covers every destination: flow is laid on the destination entrances, then pushed back toward home in proportion to the path counts.
    /// </summary>
    private static void Pour(
        BoulevardGraph graph,
        PathDag dag,
        List<(int Destination, double Vehicles)>? work,
        List<(int Destination, double Vehicles)>? shops,
        EdgeVolume[] volumes,
        bool outbound,
        Junction[] junctions,
        EdgeVolume[] scratch,
        int[] stamp,
        int generation)
    {
        var count = dag.Distance.Length;
        var home = graph.Gates[dag.Home].AccessNodes;
        var ways = dag.TowardOrigin ? dag.PathsTo(home) : dag.PathsFrom(home);
        var loadWork = work == null ? null : new double[count];
        var loadShop = shops == null ? null : new double[count];
        if (work != null && loadWork != null)
        {
            foreach (var (destination, vehicles) in work)
                Deposit(dag, graph, ways, loadWork, destination, vehicles);
        }

        if (shops != null && loadShop != null)
        {
            foreach (var (destination, vehicles) in shops)
                Deposit(dag, graph, ways, loadShop, destination, vehicles);
        }

        var order = dag.Order;
        for (var index = order.Length - 1; index >= 0; index--)
        {
            var node = order[index];
            var weight = ways[node];
            if (weight <= 0d || !double.IsFinite(weight))
                continue;
            var workFlow = loadWork == null ? 0d : loadWork[node];
            var shopFlow = loadShop == null ? 0d : loadShop[node];
            if (workFlow <= 0d && shopFlow <= 0d)
                continue;
            if (dag.TowardOrigin)
            {
                foreach (var (link, to) in dag.Next[node])
                {
                    var share = ways[to] / weight;
                    if (share <= 0d || !double.IsFinite(share))
                        continue;
                    if (workFlow > 0d && loadWork != null)
                    {
                        Note(volumes, scratch, stamp, generation, link, workFlow * share, work: true, outbound);
                        loadWork[to] += workFlow * share;
                    }

                    if (shopFlow > 0d && loadShop != null)
                    {
                        Note(volumes, scratch, stamp, generation, link, shopFlow * share, work: false, outbound);
                        loadShop[to] += shopFlow * share;
                    }
                }
            }
            else if (dag.Prev != null)
            {
                foreach (var (link, from) in dag.Prev[node])
                {
                    var share = ways[from] / weight;
                    if (share <= 0d || !double.IsFinite(share))
                        continue;
                    if (workFlow > 0d && loadWork != null)
                    {
                        Note(volumes, scratch, stamp, generation, link, workFlow * share, work: true, outbound);
                        loadWork[from] += workFlow * share;
                    }

                    if (shopFlow > 0d && loadShop != null)
                    {
                        Note(volumes, scratch, stamp, generation, link, shopFlow * share, work: false, outbound);
                        loadShop[from] += shopFlow * share;
                    }
                }
            }
        }

        AttributeTurns(graph, junctions, scratch, stamp, generation, outbound);
    }

    private static void Note(
        EdgeVolume[] volumes,
        EdgeVolume[] scratch,
        int[] stamp,
        int generation,
        int link,
        double vehicles,
        bool work,
        bool outbound)
    {
        Add(volumes, link, vehicles, work, outbound);
        if (vehicles <= 0d || (uint)link >= (uint)scratch.Length)
            return;
        if (stamp[link] != generation)
        {
            stamp[link] = generation;
            scratch[link] = default;
        }

        if (work && outbound)
            scratch[link].WorkOut += vehicles;
        else if (work)
            scratch[link].WorkBack += vehicles;
        else if (outbound)
            scratch[link].ShopOut += vehicles;
        else
            scratch[link].ShopBack += vehicles;
    }

    private static void AttributeTurns(
        BoulevardGraph graph,
        Junction[] junctions,
        EdgeVolume[] scratch,
        int[] stamp,
        int generation,
        bool outbound)
    {
        foreach (var junction in junctions)
        {
            var workIn = 0d;
            var shopIn = 0d;
            var workOut = 0d;
            var shopOut = 0d;
            foreach (var link in graph.Incoming[junction.Node])
                AddLeg(scratch, stamp, generation, link, outbound, ref workIn, ref shopIn);
            foreach (var link in graph.Outgoing[junction.Node])
                AddLeg(scratch, stamp, generation, link, outbound, ref workOut, ref shopOut);
            var workContinue = Math.Min(workIn, workOut);
            var shopContinue = Math.Min(shopIn, shopOut);
            if (workContinue <= 0d && shopContinue <= 0d)
                continue;
            foreach (var approach in junction.Approaches)
            {
                if (stamp[approach.IncomingLink] != generation)
                    continue;
                var incoming = scratch[approach.IncomingLink];
                var approachWork = outbound ? incoming.WorkOut : incoming.WorkBack;
                var approachShop = outbound ? incoming.ShopOut : incoming.ShopBack;
                foreach (var movement in approach.Movements)
                {
                    if (stamp[movement.ToLink] != generation)
                        continue;
                    var outgoing = scratch[movement.ToLink];
                    var leaveWork = outbound ? outgoing.WorkOut : outgoing.WorkBack;
                    var leaveShop = outbound ? outgoing.ShopOut : outgoing.ShopBack;
                    if (outbound)
                    {
                        movement.Daily.WorkOut += Share(workContinue, approachWork, workIn, leaveWork, workOut);
                        movement.Daily.ShopOut += Share(shopContinue, approachShop, shopIn, leaveShop, shopOut);
                    }
                    else
                    {
                        movement.Daily.WorkBack += Share(workContinue, approachWork, workIn, leaveWork, workOut);
                        movement.Daily.ShopBack += Share(shopContinue, approachShop, shopIn, leaveShop, shopOut);
                    }
                }
            }
        }
    }

    private static void AddLeg(
        EdgeVolume[] scratch,
        int[] stamp,
        int generation,
        int link,
        bool outbound,
        ref double work,
        ref double shop)
    {
        if ((uint)link >= (uint)scratch.Length || stamp[link] != generation)
            return;
        var slot = scratch[link];
        if (outbound)
        {
            work += slot.WorkOut;
            shop += slot.ShopOut;
        }
        else
        {
            work += slot.WorkBack;
            shop += slot.ShopBack;
        }
    }

    private static double Share(double continuing, double incoming, double incomingSum, double outgoing, double outgoingSum)
    {
        if (continuing <= 0d || incoming <= 0d || outgoing <= 0d || incomingSum <= 0d || outgoingSum <= 0d)
            return 0d;
        return continuing * (incoming / incomingSum) * (outgoing / outgoingSum);
    }

    private static void Deposit(PathDag dag, BoulevardGraph graph, double[] ways, double[] load, int destination, double vehicles)
    {
        if (vehicles <= 0d || destination < 0 || destination >= graph.Gates.Length)
            return;
        var accesses = OptimalAccesses(dag.Distance, graph.Gates[destination]);
        var total = 0d;
        foreach (var access in accesses)
        {
            if ((uint)access < (uint)ways.Length && ways[access] > 0d && double.IsFinite(ways[access]))
                total += ways[access];
        }

        if (!double.IsFinite(total) || total <= 1e-12)
            return;
        foreach (var access in accesses)
        {
            if ((uint)access >= (uint)ways.Length || ways[access] <= 0d || !double.IsFinite(ways[access]))
                continue;
            load[access] += vehicles * ways[access] / total;
        }
    }

    private static int[] OptimalAccesses(double[] distance, ParcelGate gate)
    {
        var best = double.PositiveInfinity;
        foreach (var access in gate.AccessNodes)
        {
            if ((uint)access >= (uint)distance.Length || double.IsPositiveInfinity(distance[access]))
                continue;
            best = Math.Min(best, distance[access] + gate.ConnectorSeconds);
        }

        if (double.IsPositiveInfinity(best))
            return Array.Empty<int>();
        var chosen = new List<int>();
        foreach (var access in gate.AccessNodes)
        {
            if ((uint)access >= (uint)distance.Length || double.IsPositiveInfinity(distance[access]))
                continue;
            if (Math.Abs(distance[access] + gate.ConnectorSeconds - best) <= TightSeconds)
                chosen.Add(access);
        }

        return chosen.ToArray();
    }

    private static void Add(EdgeVolume[] volumes, int link, double vehicles, bool work, bool outbound)
    {
        if (vehicles <= 0d || (uint)link >= (uint)volumes.Length)
            return;
        if (work && outbound)
            volumes[link].WorkOut += vehicles;
        else if (work)
            volumes[link].WorkBack += vehicles;
        else if (outbound)
            volumes[link].ShopOut += vehicles;
        else
            volumes[link].ShopBack += vehicles;
    }

    private const double TightSeconds = 1e-4;

    /// <summary>Shortest-path edges in the direction of travel, ordered by free-flow time.</summary>
    private sealed class PathDag
    {
        public required int Home { get; init; }
        public required bool TowardOrigin { get; init; }
        public required double[] Distance { get; init; }
        public required int[] Order { get; init; }
        public required List<(int Link, int To)>[] Next { get; init; }
        public required List<(int Link, int From)>[] Prev { get; init; }

        public static PathDag Compile(BoulevardGraph graph, RouteSearch search, bool towardOrigin)
        {
            var count = graph.Nodes.Length;
            var reachable = new List<int>();
            for (var node = 0; node < count; node++)
            {
                if (!double.IsPositiveInfinity(search.Distance[node]))
                    reachable.Add(node);
            }

            reachable.Sort((left, right) => search.Distance[left].CompareTo(search.Distance[right]));
            var next = new List<(int Link, int To)>[count];
            var prev = new List<(int Link, int From)>[count];
            for (var node = 0; node < count; node++)
            {
                next[node] = new List<(int, int)>();
                prev[node] = new List<(int, int)>();
            }

            for (var link = 0; link < graph.Links.Length; link++)
            {
                var edge = graph.Links[link];
                if (edge.TimeSeconds <= 1e-9)
                    continue;
                var rises = search.Distance[edge.To] > search.Distance[edge.From];
                var alongTrip = !towardOrigin
                    ? rises && Math.Abs(search.Distance[edge.From] + edge.TimeSeconds - search.Distance[edge.To]) <= TightSeconds
                    : !rises && Math.Abs(search.Distance[edge.From] - edge.TimeSeconds - search.Distance[edge.To]) <= TightSeconds;
                if (!alongTrip || double.IsPositiveInfinity(search.Distance[edge.From]) || double.IsPositiveInfinity(search.Distance[edge.To]))
                    continue;
                next[edge.From].Add((link, edge.To));
                prev[edge.To].Add((link, edge.From));
            }

            return new PathDag
            {
                Home = search.Origin,
                TowardOrigin = towardOrigin,
                Distance = search.Distance,
                Order = reachable.ToArray(),
                Next = next,
                Prev = prev,
            };
        }

        public double[] PathsFrom(int[] starts)
        {
            var ways = new double[Distance.Length];
            foreach (var start in starts)
            {
                if ((uint)start < (uint)ways.Length && !double.IsPositiveInfinity(Distance[start]))
                    ways[start] += 1d;
            }

            if (!TowardOrigin)
            {
                foreach (var node in Order)
                {
                    var leaving = ways[node];
                    if (leaving <= 0d)
                        continue;
                    foreach (var (_, to) in Next[node])
                        ways[to] += leaving;
                }
            }
            else
            {
                for (var index = Order.Length - 1; index >= 0; index--)
                {
                    var node = Order[index];
                    var leaving = ways[node];
                    if (leaving <= 0d)
                        continue;
                    foreach (var (_, to) in Next[node])
                        ways[to] += leaving;
                }
            }

            return ways;
        }

        public double[] PathsTo(int[] ends)
        {
            var ways = new double[Distance.Length];
            foreach (var end in ends)
            {
                if ((uint)end < (uint)ways.Length && !double.IsPositiveInfinity(Distance[end]))
                    ways[end] += 1d;
            }

            if (!TowardOrigin)
            {
                for (var index = Order.Length - 1; index >= 0; index--)
                {
                    var node = Order[index];
                    foreach (var (_, to) in Next[node])
                        ways[node] += ways[to];
                }
            }
            else
            {
                foreach (var node in Order)
                {
                    foreach (var (_, to) in Next[node])
                        ways[node] += ways[to];
                }
            }

            return ways;
        }
    }

    public static RoutePlan CompileRoutes(TrafficDemandResult result, TrafficSettings settings)
    {
        var graph = result.Graph;
        var links = graph.Links.Length;
        var workOut = new double[links];
        var workBack = new double[links];
        var shopOut = new double[links];
        var shopBack = new double[links];
        var tours = new List<TourRoute>();
        var unserviceable = 0d;
        for (var origin = 0; origin < result.Blocks.Length; origin++)
        {
            var forward = PathDag.Compile(graph, graph.Route(origin, towardOrigin: false), towardOrigin: false);
            var back = PathDag.Compile(graph, graph.Route(origin, towardOrigin: true), towardOrigin: true);
            foreach (var trip in result.Blocks[origin].Workplaces)
                AddTour(graph, forward, back, origin, trip.Destination, trip.Workers, work: true, settings, workOut, workBack, tours, ref unserviceable);
            foreach (var trip in result.Blocks[origin].Shops)
                AddTour(graph, forward, back, origin, trip.Destination, trip.Visits, work: false, settings, shopOut, shopBack, tours, ref unserviceable);
        }

        return new RoutePlan
        {
            Tours = tours.ToArray(),
            WorkOut = workOut,
            WorkBack = workBack,
            ShopOut = shopOut,
            ShopBack = shopBack,
            Unserviceable = unserviceable,
        };
    }

    private static void AddTour(
        BoulevardGraph graph,
        PathDag forward,
        PathDag back,
        int origin,
        int destination,
        double people,
        bool work,
        TrafficSettings settings,
        double[] outboundVolumes,
        double[] returnVolumes,
        List<TourRoute> tours,
        ref double unserviceable)
    {
        if (destination == origin || people <= 0d)
            return;
        var vehicles = work
            ? Vehicles(people, settings.WorkplaceAttendancePercent, settings.WorkCarModePercent, settings.WorkOccupantsPerVehicle)
            : Vehicles(people, 100d, settings.ShoppingCarModePercent, settings.ShoppingOccupantsPerVehicle);
        if (vehicles <= 1e-9)
            return;
        var outbound = new double[graph.Links.Length];
        var returning = new double[graph.Links.Length];
        Distribute(graph, forward, destination, vehicles, outbound);
        Distribute(graph, back, destination, vehicles, returning);
        var depart = Departures(graph, origin, outbound, vehicles);
        var returns = Departures(graph, destination, returning, vehicles);
        if (depart.Length == 0 || returns.Length == 0)
        {
            unserviceable += vehicles;
            return;
        }

        for (var link = 0; link < outbound.Length; link++)
        {
            outboundVolumes[link] += outbound[link];
            returnVolumes[link] += returning[link];
        }

        tours.Add(new TourRoute
        {
            Home = origin,
            Activity = destination,
            Work = work,
            Daily = vehicles,
            Depart = depart,
            ReturnDepart = returns,
            OutAt = Choices(graph, outbound),
            BackAt = Choices(graph, returning),
        });
    }

    private static void Distribute(BoulevardGraph graph, PathDag dag, int destination, double vehicles, double[] flow)
    {
        var count = dag.Distance.Length;
        var home = graph.Gates[dag.Home].AccessNodes;
        var ways = dag.TowardOrigin ? dag.PathsTo(home) : dag.PathsFrom(home);
        var load = new double[count];
        Deposit(dag, graph, ways, load, destination, vehicles);
        for (var index = dag.Order.Length - 1; index >= 0; index--)
        {
            var node = dag.Order[index];
            var weight = ways[node];
            var moving = load[node];
            if (weight <= 0d || !double.IsFinite(weight) || moving <= 0d)
                continue;
            if (dag.TowardOrigin)
            {
                foreach (var (link, to) in dag.Next[node])
                {
                    var share = ways[to] / weight;
                    if (share <= 0d || !double.IsFinite(share))
                        continue;
                    var part = moving * share;
                    flow[link] += part;
                    load[to] += part;
                }
            }
            else if (dag.Prev != null)
            {
                foreach (var (link, from) in dag.Prev[node])
                {
                    var share = ways[from] / weight;
                    if (share <= 0d || !double.IsFinite(share))
                        continue;
                    var part = moving * share;
                    flow[link] += part;
                    load[from] += part;
                }
            }
        }
    }

    private static (int Link, double Fraction)[] Departures(BoulevardGraph graph, int parcel, double[] flow, double vehicles)
    {
        if (parcel < 0 || parcel >= graph.Gates.Length || vehicles <= 0d)
            return Array.Empty<(int, double)>();
        var incoming = new double[graph.Nodes.Length];
        var outgoing = new double[graph.Nodes.Length];
        var exits = new List<(int Link, double Flow)>[graph.Nodes.Length];
        for (var link = 0; link < flow.Length; link++)
        {
            if (flow[link] <= 1e-9)
                continue;
            var edge = graph.Links[link];
            outgoing[edge.From] += flow[link];
            incoming[edge.To] += flow[link];
            (exits[edge.From] ??= new List<(int, double)>()).Add((link, flow[link]));
        }

        var found = new List<(int, double)>();
        var total = 0d;
        foreach (var access in graph.Gates[parcel].AccessNodes)
        {
            if ((uint)access >= (uint)outgoing.Length || exits[access] == null)
                continue;
            var generated = outgoing[access] - incoming[access];
            if (generated <= 1e-9 || outgoing[access] <= 1e-9)
                continue;
            foreach (var exit in exits[access])
            {
                var share = generated * exit.Flow / outgoing[access];
                found.Add((exit.Link, share));
                total += share;
            }
        }

        if (total <= 1e-9)
            return Array.Empty<(int, double)>();
        var choices = new (int, double)[found.Count];
        for (var index = 0; index < found.Count; index++)
            choices[index] = (found[index].Item1, found[index].Item2 / total);
        return choices;
    }

    private static Dictionary<int, (int Link, double Fraction)[]> Choices(BoulevardGraph graph, double[] flow)
    {
        var incoming = new double[graph.Nodes.Length];
        var outgoing = new double[graph.Nodes.Length];
        for (var link = 0; link < flow.Length; link++)
        {
            if (flow[link] <= 0d)
                continue;
            outgoing[graph.Links[link].From] += flow[link];
            incoming[graph.Links[link].To] += flow[link];
        }

        var exits = new List<(int Link, double Flow)>[graph.Nodes.Length];
        for (var link = 0; link < flow.Length; link++)
        {
            if (flow[link] <= 1e-9)
                continue;
            var node = graph.Links[link].From;
            (exits[node] ??= new List<(int, double)>()).Add((link, flow[link]));
        }

        var result = new Dictionary<int, (int Link, double Fraction)[]>();
        for (var node = 0; node < graph.Nodes.Length; node++)
        {
            if (incoming[node] <= 1e-9)
                continue;
            var choices = new List<(int, double)>();
            var leave = outgoing[node] <= 1e-9 ? 0d : Math.Min(1d, outgoing[node] / incoming[node]);
            if (leave > 1e-8 && exits[node] != null)
            {
                foreach (var exit in exits[node])
                    choices.Add((exit.Link, leave * exit.Flow / outgoing[node]));
            }

            var sink = 1d - leave;
            if (sink > 1e-8)
                choices.Add((-1, sink));
            if (choices.Count > 0)
                result[node] = choices.ToArray();
        }

        return result;
    }

    internal static double Vehicles(double people, double firstPercent, double carPercent, double occupancy)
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

    internal readonly record struct Allocation(
        Dictionary<(int Origin, int Destination), double>? PhysicalTrips,
        double[] Assigned,
        double[] Unmatched,
        double[] Residual,
        double[] Vacant,
        (int Destination, double Workers)[][] ByOrigin,
        double Recovered);

    internal readonly record struct ShoppingPlan(
        Dictionary<(int Origin, int Destination), double> Trips,
        double[] Unmet,
        (int Destination, double Visits)[][] ByOrigin);
}
