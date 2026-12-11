using System.Diagnostics;

namespace Megablock;

/// <summary>
/// Cell length and time-step cap for an aggregate run. The standard setting is the
/// production boulevard: about 100 m cells and a 5 s cap. The matched reference
/// always stays on that setting.
/// </summary>
public sealed class CtmResolution
{
    public bool MatchLinkTriangle { get; init; }
    public double CellTargetMeters { get; init; } = RoadFlow.TargetCellMeters;
    public double MaxStepSeconds { get; init; } = 5d;

    public static CtmResolution Standard { get; } = new();

    public bool IsStandard =>
        !MatchLinkTriangle && Math.Abs(CellTargetMeters - RoadFlow.TargetCellMeters) < 1e-9
        && Math.Abs(MaxStepSeconds - 5d) < 1e-12;
}

public sealed class PhysicalOptions
{
    public bool LinkOnly { get; init; }
    public CtmResolution Resolution { get; init; } = CtmResolution.Standard;
    public ExogenousOffer[] Offers { get; init; } = Array.Empty<ExogenousOffer>();
    public GreenPatch[] Greens { get; init; } = Array.Empty<GreenPatch>();
    public StockSeed[] Seeds { get; init; } = Array.Empty<StockSeed>();
    /// <summary>Optional test-only physical lane counts, one per graph link; empty keeps the frozen two-lane geometry.</summary>
    public int[] LaneCountByLink { get; init; } = Array.Empty<int>();
}

/// <summary>Fixed vehicles offered in one 10-minute bin. A return's destination is its home block.</summary>
public readonly record struct ExogenousOffer(int Origin, int Destination, bool Work, bool Returning, int Bin, double Vehicles);

public readonly record struct GreenPatch(int Link, int Bin, double Left, double Through);

/// <summary>Vehicles already committed on a link. Next is the exit they are committed to, or -1 at a sink.</summary>
public readonly record struct StockSeed(int Link, int CellOnLink, int Destination, bool Work, bool Returning, int Next, double Amount);

public readonly record struct ServedTour(int Home, int Destination, bool Work, double Daily, double ZeroRoad, (int Link, double Fraction)[] Roads);

public readonly record struct PlannedInjection(int Tour, int Link, byte Leg, double PerSecond);

public readonly record struct CommodityView(int Cell, int Link, int Destination, byte Purpose, byte Leg, int Next, double Amount);

public readonly record struct GrantView(int Link, int Next, bool Queue, double Amount);

public readonly record struct ArrivalView(int Destination, byte Purpose, byte Leg, double Amount);

public readonly struct CommodityDef
{
    public int Destination { get; init; }
    public int Next { get; init; }
    public int TransitionStart { get; init; }
    public int TransitionCount { get; init; }
    public byte Purpose { get; init; }
    public byte Leg { get; init; }
    public byte SignalGroup { get; init; }
    public int Link { get; init; }
}

public readonly struct SlotTransition
{
    public int TargetSlot { get; init; }
    public double Probability { get; init; }
}

public readonly struct CellModel
{
    public FlowCell Geometry { get; init; }
    public int Link { get; init; }
    public int SlotBase { get; init; }
    public int SlotCount { get; init; }
    public int NextCell { get; init; }
    public double A { get; init; }
    public double B { get; init; }
    public double QStep { get; init; }
    public double EmptyReceive { get; init; }
    public bool Stop { get; init; }
}

public readonly struct QueueModel
{
    public int Link { get; init; }
    public int Destination { get; init; }
    public byte Purpose { get; init; }
    public byte Leg { get; init; }
    public int FirstCell { get; init; }
    public int TransitionStart { get; init; }
    public int TransitionCount { get; init; }
}

/// <summary>
/// One immutable outbound experiment: the served tours, the shared destination policy,
/// the cells, and the indexed commodities. Built once. The step loop only reads it.
/// </summary>
public sealed class PhysicalRunInput
{
    public const long MemoryCeiling = 512L * 1024 * 1024;

    private PhysicalRunInput()
    {
    }

    public TrafficDemandResult Demand { get; private set; } = null!;
    public TrafficSettings Settings { get; private set; } = null!;
    public DestinationRouting Routing { get; private set; } = null!;
    public CtmResolution Resolution { get; private set; } = CtmResolution.Standard;
    public string? Failure { get; private set; }
    public double SetupSeconds { get; private set; }
    public double StepSeconds { get; private set; } = 5d;
    public int StepsPerBin { get; private set; } = 120;
    public int LimitingLink { get; private set; } = -1;
    public double MinCellMeters { get; private set; }
    public double MaxCellMeters { get; private set; }
    public int CellCount { get; private set; }
    public int LinkCount { get; private set; }
    public bool LinkOnly { get; private set; }
    public int LinkSlots { get; private set; }
    public int SlotCount { get; private set; }
    public int TransitionCount { get; private set; }
    public long EstimatedBytes { get; private set; }
    public double Unserviceable { get; private set; }
    public double Intrablock { get; private set; }
    public double PolicyRejected { get; private set; }
    public double ServedVehicles { get; private set; }
    public double ZeroRoadVehicles { get; private set; }
    public int ShortcutMismatches { get; private set; }
    public ServedTour[] Tours { get; private set; } = Array.Empty<ServedTour>();
    public CellModel[] Cells { get; private set; } = Array.Empty<CellModel>();
    public int[] LinkFirst { get; private set; } = Array.Empty<int>();
    public int[] LinkCells { get; private set; } = Array.Empty<int>();
    public int[] LinkCommodityStart { get; private set; } = Array.Empty<int>();
    public int[] LinkCommodityCount { get; private set; } = Array.Empty<int>();
    public double[] Storage { get; private set; } = Array.Empty<double>();
    public CommodityDef[] Commodities { get; private set; } = Array.Empty<CommodityDef>();
    public SlotTransition[] Transitions { get; private set; } = Array.Empty<SlotTransition>();
    public QueueModel[] Queues { get; private set; } = Array.Empty<QueueModel>();
    public (int Queue, double PerSecond)[][] QueueRates { get; private set; } = Array.Empty<(int, double)[]>();
    public (int Destination, byte Purpose, byte Leg, double PerSecond)[][] DirectRates { get; private set; } = Array.Empty<(int, byte, byte, double)[]>();
    public PlannedInjection[][] Injections { get; private set; } = Array.Empty<PlannedInjection[]>();
    public double[][] LeftGreen { get; private set; } = Array.Empty<double[]>();
    public double[][] ThroughGreen { get; private set; } = Array.Empty<double[]>();
        public double[]? InitialStock { get; private set; }
        public StockSeed[] Seeds { get; private set; } = Array.Empty<StockSeed>();
        public int[] NodeJunction { get; private set; } = Array.Empty<int>();

    public static PhysicalRunInput Compile(TrafficDemandResult demand, TrafficSettings settings, PhysicalOptions? options = null)
    {
        options ??= new PhysicalOptions();
        var clock = Stopwatch.StartNew();
        var built = Build(demand, settings, options);
        built.SetupSeconds = clock.Elapsed.TotalSeconds;
        return built;
    }

    public double ArrivalIndex(int destination, byte purpose, byte leg) =>
        ((destination * 2 + purpose) * 2) + leg;

    private static PhysicalRunInput Build(TrafficDemandResult demand, TrafficSettings settings, PhysicalOptions options)
    {
        var graph = demand.Graph;
        var input = new PhysicalRunInput
        {
            Demand = demand,
            Settings = settings,
            Resolution = options.Resolution,
            LinkCount = graph.Links.Length,
            LinkOnly = options.LinkOnly,
            Seeds = options.Seeds,
        };
        var plan = TrafficDemand.CompileRoutes(demand, settings);
        input.Unserviceable = plan.Unserviceable;
        input.Intrablock = CountIntrablock(demand, settings);
        var destinations = new HashSet<int>();
        foreach (var tour in plan.Tours)
        {
            destinations.Add(tour.Home);
            destinations.Add(tour.Activity);
        }

        foreach (var offer in options.Offers)
        {
            destinations.Add(offer.Origin);
            destinations.Add(offer.Destination);
        }

        foreach (var seed in options.Seeds)
            destinations.Add(seed.Destination);
        input.Routing = DestinationRouting.Compile(graph, destinations);

        var failure = new List<string>();
        var tours = new List<ServedTour>();
        foreach (var tour in plan.Tours)
        {
            var depart = input.Routing.Departure(graph, tour.Home, tour.Activity);
            if (depart.Unserved > 0d)
            {
                input.PolicyRejected += tour.Daily;
                continue;
            }

            if (depart.Roads.Any(road => road.Fraction < -1e-9) || depart.ZeroRoad < -1e-9)
            {
                failure.Add($"A departure fraction for {tour.Home}->{tour.Activity} is negative.");
                continue;
            }

            input.ServedVehicles += tour.Daily;
            input.ZeroRoadVehicles += tour.Daily * Math.Max(0d, depart.ZeroRoad);
            tours.Add(new ServedTour(tour.Home, tour.Activity, tour.Work, tour.Daily, Math.Max(0d, depart.ZeroRoad), depart.Roads));
        }

        foreach (var offer in options.Offers)
        {
            if (offer.Bin < 0 || offer.Bin >= TrafficSettings.Steps || offer.Vehicles < 0d || !double.IsFinite(offer.Vehicles))
            {
                failure.Add("An exogenous offer is outside the day or is not a finite mass.");
                continue;
            }

            var depart = input.Routing.Departure(graph, offer.Origin, offer.Destination);
            if (depart.Unserved > 0d || (depart.Roads.Length == 0 && depart.ZeroRoad <= 0d))
            {
                failure.Add($"An exogenous offer {offer.Origin}->{offer.Destination} has no path.");
                continue;
            }

            var home = offer.Returning ? offer.Destination : offer.Origin;
            var activity = offer.Returning ? offer.Origin : offer.Destination;
            if (!tours.Any(tour => tour.Home == home && tour.Destination == activity && tour.Work == offer.Work))
                tours.Add(new ServedTour(home, activity, offer.Work, 0d, 0d, Array.Empty<(int, double)>()));
        }

        foreach (var seed in options.Seeds)
        {
            if (seed.Amount < 0d || !double.IsFinite(seed.Amount))
            {
                failure.Add("A stock seed is not a finite mass.");
                continue;
            }

            var home = seed.Returning ? seed.Destination : seed.Destination;
            var activity = seed.Destination;
            if (!tours.Any(tour => tour.Destination == seed.Destination && tour.Work == seed.Work && (seed.Returning ? tour.Home == seed.Destination : true)))
                tours.Add(new ServedTour(home, activity, seed.Work, 0d, 0d, Array.Empty<(int, double)>()));
        }

        input.Tours = tours.ToArray();
        if (input.LinkOnly)
        {
            if (options.Seeds.Length != 0)
                failure.Add("A cold link run cannot seed stock without admission history.");
            input.LinkFirst = Enumerable.Range(0, input.LinkCount).ToArray();
            input.NodeJunction = Enumerable.Repeat(-1, graph.Nodes.Length).ToArray();
            for (int j = 0; j < demand.Junctions.Length; j++)
                input.NodeJunction[demand.Junctions[j].Node] = j;
        }
        else
            BuildGeometry(input, options.Resolution, options.LaneCountByLink, failure);
        BuildGreens(input, failure);
        foreach (var patch in options.Greens)
        {
            if ((uint)patch.Link >= (uint)input.LinkCount || patch.Bin < 0 || patch.Bin >= TrafficSettings.Steps)
            {
                failure.Add("A green patch does not name a link and a bin.");
                continue;
            }

            input.LeftGreen[patch.Bin][patch.Link] = patch.Left;
            input.ThroughGreen[patch.Bin][patch.Link] = patch.Through;
        }

        if (failure.Count == 0)
            BuildCommodities(input, options, failure);
        if (failure.Count > 0)
            input.Failure = string.Join(" ", failure.Distinct());
        return input;
    }

    private static double CountIntrablock(TrafficDemandResult demand, TrafficSettings settings)
    {
        var total = 0d;
        for (var origin = 0; origin < demand.Blocks.Length; origin++)
        {
            foreach (var (destination, workers) in demand.Blocks[origin].Workplaces)
            {
                if (destination == origin)
                    total += Vehicles(workers, settings.WorkplaceAttendancePercent, settings.WorkCarModePercent, settings.WorkOccupantsPerVehicle);
            }

            foreach (var (destination, visits) in demand.Blocks[origin].Shops)
            {
                if (destination == origin)
                    total += Vehicles(visits, 100d, settings.ShoppingCarModePercent, settings.ShoppingOccupantsPerVehicle);
            }
        }

        return total;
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

    private static void BuildGeometry(PhysicalRunInput input, CtmResolution resolution,
        int[] laneCountByLink, List<string> failure)
    {
        var graph = input.Demand.Graph;
        if (laneCountByLink.Length != 0 && laneCountByLink.Length != graph.Links.Length)
        {
            failure.Add("A lane-count override must name every graph link.");
            return;
        }
        if (laneCountByLink.Any(lanes => lanes < 1))
        {
            failure.Add("Every physical lane-count override must be positive.");
            return;
        }
        var cells = new List<FlowCell>();
        var owners = new List<int>();
        input.LinkFirst = new int[graph.Links.Length];
        input.LinkCells = new int[graph.Links.Length];
        input.Storage = new double[graph.Links.Length];
        Array.Fill(input.LinkFirst, -1);
        var minLength = double.PositiveInfinity;
        var maxLength = 0d;
        var limiting = -1;
        var limitingTime = double.PositiveInfinity;
        for (var link = 0; link < graph.Links.Length; link++)
        {
            var edge = graph.Links[link];
            var speed = edge.TimeSeconds > 1e-9 ? edge.LengthMeters / edge.TimeSeconds : 0d;
            var lanes = laneCountByLink.Length == 0 ? RoadFlow.ThroughLanes : laneCountByLink[link];
            var parts = RoadFlow.Split(edge.LengthMeters, speed, edge.CapacityPerHour,
                resolution.CellTargetMeters, lanes);
            if (resolution.MatchLinkTriangle && parts.Length > 0 && parts[0].Capacity > 0)
            {
                var part = parts[0];
                var triangle = LinkDiagram.Capped(edge.LengthMeters, speed, part.Wave, part.JamDensity, part.Capacity);
                Array.Fill(parts, FlowCell.CreateForLanes(part.Length, speed, triangle.Capacity,
                    lanes, wave: triangle.WaveSpeed));
            }
            if (parts.Length == 0)
                continue;
            input.LinkFirst[link] = cells.Count;
            input.LinkCells[link] = parts.Length;
            foreach (var part in parts)
            {
                cells.Add(part);
                owners.Add(link);
                input.Storage[link] += part.Storage;
                minLength = Math.Min(minLength, part.Length);
                maxLength = Math.Max(maxLength, part.Length);
                var safe = part.Length / Math.Max(part.FreeSpeed, part.Wave);
                if (safe > 0d && safe < limitingTime)
                {
                    limitingTime = safe;
                    limiting = link;
                }
            }
        }

        input.CellCount = cells.Count;
        input.LimitingLink = limiting;
        input.MinCellMeters = cells.Count == 0 ? 0d : minLength;
        input.MaxCellMeters = maxLength;
        if (cells.Count > 0)
        {
            var chosen = RoadFlow.ChooseStep(cells, resolution.MaxStepSeconds);
            input.StepSeconds = chosen.Dt;
            input.StepsPerBin = chosen.StepsPerBin;
            var guard = 0;
            while (guard++ < 8 && !CflHolds(cells, input.StepSeconds))
            {
                input.StepsPerBin++;
                input.StepSeconds = RoadFlow.BinSeconds / input.StepsPerBin;
            }

            if (!CflHolds(cells, input.StepSeconds))
                failure.Add("The time step still breaks the CFL limit.");
        }

        input.NodeJunction = new int[graph.Nodes.Length];
        Array.Fill(input.NodeJunction, -1);
        for (var index = 0; index < input.Demand.Junctions.Length; index++)
            input.NodeJunction[input.Demand.Junctions[index].Node] = index;

        var models = new CellModel[cells.Count];
        for (var index = 0; index < cells.Count; index++)
        {
            var cell = cells[index];
            var link = owners[index];
            var stop = index == input.LinkFirst[link] + input.LinkCells[link] - 1;
            models[index] = new CellModel
            {
                Geometry = cell,
                Link = link,
                NextCell = stop ? -1 : index + 1,
                A = cell.Length > 0d ? cell.FreeSpeed * input.StepSeconds / cell.Length : 0d,
                B = cell.Length > 0d ? cell.Wave * input.StepSeconds / cell.Length : 0d,
                QStep = cell.Capacity * input.StepSeconds,
                Stop = stop,
            };
        }

        input.Cells = models;
        input.ShortcutMismatches = CountShortcutMismatches(models, input.StepSeconds);
        if (input.ShortcutMismatches > 0)
            failure.Add($"The sending shortcut disagrees with RoadFlow on {input.ShortcutMismatches} cells.");
    }

    private static bool CflHolds(List<FlowCell> cells, double dt)
    {
        foreach (var cell in cells)
        {
            if (cell.Length <= 0d)
                return false;
            if (cell.FreeSpeed * dt / cell.Length > 1d + 1e-8)
                return false;
            if (cell.Wave * dt / cell.Length > 1d + 1e-8)
                return false;
        }

        return true;
    }

    public static void Sending(in CellModel cell, double stock, out double send, out double receive)
    {
        var amount = Math.Max(0d, stock);
        send = Math.Max(0d, Math.Min(amount, Math.Min(cell.A * amount, cell.QStep)));
        var room = cell.Geometry.Storage - amount;
        receive = Math.Max(0d, Math.Min(room, Math.Min(cell.B * room, cell.QStep)));
    }

    private static int CountShortcutMismatches(CellModel[] cells, double dt)
    {
        var mismatches = 0;
        foreach (var cell in cells)
        {
            foreach (var stock in new[] { 0d, cell.Geometry.Storage * 0.5d, cell.Geometry.Storage })
            {
                Sending(cell, stock, out var send, out var receive);
                RoadFlow.SendingReceiving(cell.Geometry, stock, dt, out var expectedSend, out var expectedReceive);
                if (Math.Abs(send - expectedSend) > 1e-8 || Math.Abs(receive - expectedReceive) > 1e-8)
                    mismatches++;
            }
        }

        return mismatches;
    }

    private static void BuildGreens(PhysicalRunInput input, List<string> failure)
    {
        var left = new double[TrafficSettings.Steps][];
        var through = new double[TrafficSettings.Steps][];
        for (var bin = 0; bin < TrafficSettings.Steps; bin++)
        {
            left[bin] = new double[input.LinkCount];
            through[bin] = new double[input.LinkCount];
            foreach (var junction in input.Demand.Junctions)
            {
                var service = IntersectionModel.PhysicalService(junction, movement => movement.Daily.VehiclesPerHour(bin, input.Settings));
                foreach (var approach in service)
                {
                    if (approach.Infeasible)
                    {
                        failure.Add("A junction has no usable green under a 150 second cycle.");
                        input.LeftGreen = left;
                        input.ThroughGreen = through;
                        return;
                    }

                    left[bin][approach.IncomingLink] = approach.LeftGreen;
                    through[bin][approach.IncomingLink] = approach.ThroughGreen;
                }
            }
        }

        input.LeftGreen = left;
        input.ThroughGreen = through;
    }

    private static void BuildCommodities(PhysicalRunInput input, PhysicalOptions options, List<string> failure)
    {
        var graph = input.Demand.Graph;
        var routing = input.Routing;
        var reached = new HashSet<long>();
        var stack = new Stack<long>();
        void Mark(int link, int destination, byte purpose, byte leg)
        {
            if ((uint)link >= (uint)graph.Links.Length)
            {
                failure.Add("A route names a link that is not in the graph.");
                return;
            }

            if (link >= (1 << 20) || destination >= (1 << 20))
            {
                failure.Add("A link or block id is outside the indexed range.");
                return;
            }

            var key = Reach(link, destination, purpose, leg);
            if (!reached.Add(key))
                return;
            stack.Push(key);
        }

        var workCurve = Curve(input.Settings.ToWork);
        var shopCurve = Curve(input.Settings.Shopping);
        var injections = new List<PlannedInjection>[TrafficSettings.Steps];
        for (var bin = 0; bin < injections.Length; bin++)
            injections[bin] = new List<PlannedInjection>();

        for (var index = 0; index < input.Tours.Length; index++)
        {
            var tour = input.Tours[index];
            if (tour.Daily <= 0d)
                continue;
            var curve = tour.Work ? workCurve : shopCurve;
            var purpose = (byte)(tour.Work ? 0 : 1);
            for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            {
                if (curve[bin] <= 0d)
                    continue;
                var scale = tour.Daily * curve[bin] / RoadFlow.BinSeconds;
                if (tour.ZeroRoad > 0d)
                    injections[bin].Add(new PlannedInjection(index, -1, 0, scale * tour.ZeroRoad));
                foreach (var (link, fraction) in tour.Roads)
                {
                    if (fraction <= 0d)
                        continue;
                    injections[bin].Add(new PlannedInjection(index, link, 0, scale * fraction));
                    Mark(link, tour.Destination, purpose, 0);
                }
            }
        }

        foreach (var offer in options.Offers)
        {
            if (offer.Vehicles <= 0d || offer.Bin < 0 || offer.Bin >= TrafficSettings.Steps)
                continue;
            var depart = routing.Departure(graph, offer.Origin, offer.Destination);
            var home = offer.Returning ? offer.Destination : offer.Origin;
            var activity = offer.Returning ? offer.Origin : offer.Destination;
            var tour = IndexOf(input.Tours, home, activity, offer.Work, offer.Returning);
            if (tour < 0)
            {
                failure.Add("An exogenous offer lost its tour.");
                continue;
            }

            var purpose = (byte)(offer.Work ? 0 : 1);
            var leg = (byte)(offer.Returning ? 1 : 0);
            var destination = offer.Destination;
            var scale = offer.Vehicles / RoadFlow.BinSeconds;
            if (depart.ZeroRoad > 0d)
                injections[offer.Bin].Add(new PlannedInjection(tour, -1, leg, scale * depart.ZeroRoad));
            foreach (var (link, fraction) in depart.Roads)
            {
                if (fraction <= 0d)
                    continue;
                injections[offer.Bin].Add(new PlannedInjection(tour, link, leg, scale * fraction));
                Mark(link, destination, purpose, leg);
            }
        }

        foreach (var seed in options.Seeds)
        {
            if (seed.Amount <= 0d)
                continue;
            Mark(seed.Link, seed.Destination, (byte)(seed.Work ? 0 : 1), (byte)(seed.Returning ? 1 : 0));
        }

        while (stack.Count > 0 && failure.Count == 0)
        {
            var key = stack.Pop();
            UnpackReach(key, out var link, out var destination, out var purpose, out var leg);
            var choices = routing.Choices(destination, graph.Links[link].To);
            if (choices.IsEmpty)
            {
                failure.Add($"Link {link} has no continuation toward block {destination}.");
                break;
            }

            var sum = 0d;
            foreach (var (next, probability) in choices)
            {
                if (probability < -1e-12 || !double.IsFinite(probability))
                {
                    failure.Add($"A transition probability on link {link} is not finite.");
                    break;
                }

                sum += Math.Max(0d, probability);
                if (next >= 0 && probability > 0d)
                {
                    var edge = graph.Links[next];
                    var here = routing.RemainingSeconds(destination, edge.From);
                    var there = routing.RemainingSeconds(destination, edge.To);
                    if (!(here > there))
                        failure.Add($"Link {next} does not reduce the remaining time toward block {destination}.");
                    Mark(next, destination, purpose, leg);
                }
            }

            if (Math.Abs(sum - 1d) > 1e-6)
                failure.Add($"Transition probabilities on link {link} sum to {sum:0.000000}.");
        }

        var drafts = new List<Draft>[graph.Links.Length];
        foreach (var key in reached)
        {
            UnpackReach(key, out var link, out var destination, out var purpose, out var leg);
            if (input.LinkFirst[link] < 0)
            {
                failure.Add($"Link {link} carries a route but has no physical cells.");
                continue;
            }

            var choices = routing.Choices(destination, graph.Links[link].To);
            drafts[link] ??= new List<Draft>();
            foreach (var (next, probability) in choices)
            {
                if (probability <= 0d)
                    continue;
                drafts[link].Add(new Draft(destination, next, purpose, leg, Group(input, link, next)));
            }
        }

        if (failure.Count > 0)
            return;

        var commodities = new List<CommodityDef>();
        input.LinkCommodityStart = new int[graph.Links.Length];
        input.LinkCommodityCount = new int[graph.Links.Length];
        Array.Fill(input.LinkCommodityStart, -1);
        var localOf = new Dictionary<long, int>();
        for (var link = 0; link < drafts.Length; link++)
        {
            var list = drafts[link];
            if (list == null || list.Count == 0)
                continue;
            list.Sort(static (left, right) =>
            {
                var dest = left.Destination.CompareTo(right.Destination);
                if (dest != 0)
                    return dest;
                var purpose = left.Purpose.CompareTo(right.Purpose);
                if (purpose != 0)
                    return purpose;
                var leg = left.Leg.CompareTo(right.Leg);
                return leg != 0 ? leg : left.Next.CompareTo(right.Next);
            });
            input.LinkCommodityStart[link] = commodities.Count;
            input.LinkCommodityCount[link] = list.Count;
            for (var local = 0; local < list.Count; local++)
            {
                var draft = list[local];
                localOf[Pack(link, draft.Destination, draft.Next, draft.Purpose, draft.Leg)] = local;
                commodities.Add(new CommodityDef
                {
                    Destination = draft.Destination,
                    Next = draft.Next,
                    Purpose = draft.Purpose,
                    Leg = draft.Leg,
                    SignalGroup = draft.Group,
                    Link = link,
                });
            }
        }

        var slot = 0;
        var models = input.Cells;
        for (var index = 0; index < models.Length; index++)
        {
            var link = models[index].Link;
            var count = input.LinkCommodityCount[link];
            var cell = models[index];
            models[index] = new CellModel
            {
                Geometry = cell.Geometry,
                Link = link,
                SlotBase = slot,
                SlotCount = count,
                NextCell = cell.NextCell,
                A = cell.A,
                B = cell.B,
                QStep = cell.QStep,
                EmptyReceive = ReceiveEmpty(cell),
                Stop = cell.Stop,
            };
            slot += count;
        }

        input.Cells = models;
        input.SlotCount = input.LinkOnly ? commodities.Count : slot;
        input.LinkSlots = commodities.Count;
        var transitions = new List<SlotTransition>();
        for (var index = 0; index < commodities.Count; index++)
        {
            var commodity = commodities[index];
            if (commodity.Next < 0)
                continue;
            var (start, count) = AppendSplit(input, localOf, transitions, commodity.Next, commodity.Destination, commodity.Purpose, commodity.Leg, failure);
            commodities[index] = new CommodityDef
            {
                Destination = commodity.Destination,
                Next = commodity.Next,
                TransitionStart = start,
                TransitionCount = count,
                Purpose = commodity.Purpose,
                Leg = commodity.Leg,
                SignalGroup = commodity.SignalGroup,
                Link = commodity.Link,
            };
        }

        var queueIndex = new Dictionary<long, int>();
        var queues = new List<QueueModel>();
        foreach (var binList in injections)
        {
            foreach (var injection in binList)
            {
                if (injection.Link < 0 || injection.PerSecond <= 0d)
                    continue;
                var tour = input.Tours[injection.Tour];
                var destination = injection.Leg == 0 ? tour.Destination : tour.Home;
                var purpose = (byte)(tour.Work ? 0 : 1);
                var key = Reach(injection.Link, destination, purpose, injection.Leg);
                if (queueIndex.ContainsKey(key))
                    continue;
                if (input.LinkFirst[injection.Link] < 0)
                {
                    failure.Add($"Queue on link {injection.Link} has no physical cells.");
                    continue;
                }

                var (start, count) = AppendSplit(input, localOf, transitions, injection.Link, destination, purpose, injection.Leg, failure);
                queueIndex[key] = queues.Count;
                queues.Add(new QueueModel
                {
                    Link = injection.Link,
                    Destination = destination,
                    Purpose = purpose,
                    Leg = injection.Leg,
                    FirstCell = input.LinkFirst[injection.Link],
                    TransitionStart = start,
                    TransitionCount = count,
                });
            }
        }

        var queueByBin = new (int Queue, double PerSecond)[TrafficSettings.Steps][];
        var directByBin = new (int Destination, byte Purpose, byte Leg, double PerSecond)[TrafficSettings.Steps][];
        var injectionByBin = new PlannedInjection[TrafficSettings.Steps][];
        for (var bin = 0; bin < TrafficSettings.Steps; bin++)
        {
            var direct = new Dictionary<long, double>();
            var queued = new Dictionary<int, double>();
            foreach (var injection in injections[bin])
            {
                if (injection.PerSecond <= 0d)
                    continue;
                if (injection.Link < 0)
                {
                    var tour = input.Tours[injection.Tour];
                    var destination = injection.Leg == 0 ? tour.Destination : tour.Home;
                    var purpose = (byte)(tour.Work ? 0 : 1);
                    var key = Reach(0, destination, purpose, injection.Leg);
                    direct[key] = direct.GetValueOrDefault(key) + injection.PerSecond;
                    continue;
                }

                var owner = input.Tours[injection.Tour];
                var sink = injection.Leg == 0 ? owner.Destination : owner.Home;
                var kind = (byte)(owner.Work ? 0 : 1);
                var id = queueIndex[Reach(injection.Link, sink, kind, injection.Leg)];
                queued[id] = queued.GetValueOrDefault(id) + injection.PerSecond;
            }

            var queueRows = new (int, double)[queued.Count];
            var cursor = 0;
            foreach (var pair in queued)
                queueRows[cursor++] = (pair.Key, pair.Value);
            Array.Sort(queueRows, static (left, right) => left.Item1.CompareTo(right.Item1));
            queueByBin[bin] = queueRows;
            var directRows = new (int, byte, byte, double)[direct.Count];
            cursor = 0;
            foreach (var pair in direct)
            {
                UnpackReach(pair.Key, out _, out var destination, out var purpose, out var leg);
                directRows[cursor++] = (destination, purpose, leg, pair.Value);
            }

            directByBin[bin] = directRows;
            injectionByBin[bin] = injections[bin].Where(item => item.PerSecond > 0d).ToArray();
        }

        input.Commodities = commodities.ToArray();
        input.Transitions = transitions.ToArray();
        input.TransitionCount = transitions.Count;
        input.Queues = queues.ToArray();
        input.QueueRates = queueByBin;
        input.DirectRates = directByBin;
        input.Injections = injectionByBin;
        input.EstimatedBytes = Estimate(input);
        if (input.EstimatedBytes > MemoryCeiling || input.SlotCount < 0)
            failure.Add($"Indexed storage estimates {input.EstimatedBytes} bytes, above the {MemoryCeiling} byte ceiling.");

        if (options.Seeds.Length == 0 || failure.Count > 0)
            return;
        var initial = new double[Math.Max(1, input.SlotCount)];
        foreach (var seed in options.Seeds)
        {
            if (seed.Amount <= 0d)
                continue;
            if ((uint)seed.Link >= (uint)graph.Links.Length || input.LinkFirst[seed.Link] < 0)
            {
                failure.Add($"Seed link {seed.Link} has no cells.");
                continue;
            }

            if ((uint)seed.CellOnLink >= (uint)input.LinkCells[seed.Link])
            {
                failure.Add($"Seed cell {seed.CellOnLink} is outside link {seed.Link}.");
                continue;
            }

            var purpose = (byte)(seed.Work ? 0 : 1);
            var leg = (byte)(seed.Returning ? 1 : 0);
            if (!localOf.TryGetValue(Pack(seed.Link, seed.Destination, seed.Next, purpose, leg), out var local))
            {
                failure.Add($"Seed on link {seed.Link} commits to exit {seed.Next}, which is not a legal continuation.");
                continue;
            }

            var cell = input.LinkFirst[seed.Link] + seed.CellOnLink;
            initial[input.Cells[cell].SlotBase + local] += seed.Amount;
        }

        input.InitialStock = initial;
    }

    private static (int Start, int Count) AppendSplit(
        PhysicalRunInput input,
        Dictionary<long, int> localOf,
        List<SlotTransition> transitions,
        int link,
        int destination,
        byte purpose,
        byte leg,
        List<string> failure)
    {
        var choices = input.Routing.Choices(destination, input.Demand.Graph.Links[link].To);
        var start = transitions.Count;
        var rows = new List<(int Next, double Probability)>();
        var sum = 0d;
        foreach (var (next, probability) in choices)
        {
            if (probability <= 0d)
                continue;
            rows.Add((next, probability));
            sum += probability;
        }

        if (rows.Count == 0)
        {
            failure.Add($"Link {link} has an empty entry split toward block {destination}.");
            return (start, 0);
        }

        var covered = 0d;
        for (var index = 0; index < rows.Count; index++)
        {
            var probability = index == rows.Count - 1 ? 1d - covered : rows[index].Probability;
            if (index != rows.Count - 1)
                covered += probability;
            if (probability < 0d)
                probability = 0d;
            if (!localOf.TryGetValue(Pack(link, destination, rows[index].Next, purpose, leg), out var local))
            {
                failure.Add($"Link {link} is missing a slot for exit {rows[index].Next}.");
                continue;
            }

            var target = (input.LinkOnly ? input.LinkCommodityStart[link] : input.Cells[input.LinkFirst[link]].SlotBase) + local;
            transitions.Add(new SlotTransition { TargetSlot = target, Probability = probability });
        }

        if (Math.Abs(sum - 1d) > 1e-5)
            failure.Add($"Entry probabilities on link {link} sum to {sum:0.000000}.");
        return (start, transitions.Count - start);
    }

    private static double ReceiveEmpty(in CellModel cell)
    {
        Sending(cell, 0d, out _, out var receive);
        return receive;
    }

    private static byte Group(PhysicalRunInput input, int link, int next)
    {
        var node = input.Demand.Graph.Links[link].To;
        if (input.NodeJunction[node] < 0)
            return 0;
        if (next < 0)
            return 2;
        var from = input.Demand.Graph.Nodes[input.Demand.Graph.Links[link].From];
        var at = input.Demand.Graph.Nodes[node];
        var inbound = Math.Atan2(at.YCells - from.YCells, at.XCells - from.XCells);
        var edge = input.Demand.Graph.Links[next];
        var start = input.Demand.Graph.Nodes[edge.From];
        var end = input.Demand.Graph.Nodes[edge.To];
        var outbound = Math.Atan2(end.YCells - start.YCells, end.XCells - start.XCells);
        var kind = IntersectionModel.Classify(inbound, outbound);
        return kind is TurnKind.Left or TurnKind.UTurn ? (byte)1 : (byte)2;
    }

    private static int IndexOf(ServedTour[] tours, int home, int activity, bool work, bool returning)
    {
        for (var index = 0; index < tours.Length; index++)
        {
            var tour = tours[index];
            if (tour.Work != work || tour.Home != home)
                continue;
            if (!returning && tour.Destination == activity)
                return index;
            if (returning && (tour.Destination == activity || tour.Destination == home))
                return index;
        }

        return -1;
    }

    private static long Estimate(PhysicalRunInput input)
    {
        checked
        {
            var bytes = 0L;
            bytes += (long)input.SlotCount * 2 * sizeof(double);
            bytes += (long)input.CellCount * 4 * sizeof(double);
            bytes += (long)input.TransitionCount * 16;
            bytes += (long)input.Commodities.Length * 32;
            bytes += (long)input.LinkCount * TrafficSettings.Steps * 5 * sizeof(double);
            bytes += (long)input.Queues.Length * sizeof(double);
            bytes += (long)Math.Max(1, input.Demand.Blocks.Length) * 4 * sizeof(double);
            return bytes;
        }
    }

    private static double[] Curve(double[] steps)
    {
        var curve = new double[TrafficSettings.Steps];
        for (var bin = 0; bin < curve.Length; bin++)
            curve[bin] = TrafficSettings.Fraction(steps, bin);
        return curve;
    }

    private static long Reach(int link, int destination, int purpose, int leg) =>
        ((long)link << 24) | ((long)destination << 4) | ((long)purpose << 1) | (uint)leg;

    private static long Pack(int link, int destination, int next, int purpose, int leg) =>
        ((long)link << 44) | ((long)destination << 24) | ((long)(next + 1) << 4) | ((long)purpose << 1) | (uint)leg;

    private static void UnpackReach(long key, out int link, out int destination, out byte purpose, out byte leg)
    {
        leg = (byte)(key & 1);
        purpose = (byte)((key >> 1) & 1);
        destination = (int)((key >> 4) & ((1 << 20) - 1));
        link = (int)(key >> 24);
    }

    private readonly struct Draft
    {
        public Draft(int destination, int next, byte purpose, byte leg, byte group)
        {
            Destination = destination;
            Next = next;
            Purpose = purpose;
            Leg = leg;
            Group = group;
        }

        public int Destination { get; }
        public int Next { get; }
        public byte Purpose { get; }
        public byte Leg { get; }
        public byte Group { get; }
    }
}
