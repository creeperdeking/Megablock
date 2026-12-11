using System.Diagnostics;

namespace Megablock;

public sealed class TourRoute
{
    public int Home { get; init; }
    public int Activity { get; init; }
    public bool Work { get; init; }
    public double Daily { get; init; }
    public (int Link, double Fraction)[] Depart { get; init; } = Array.Empty<(int, double)>();
    public (int Link, double Fraction)[] ReturnDepart { get; init; } = Array.Empty<(int, double)>();
    public Dictionary<int, (int Link, double Fraction)[]> OutAt { get; init; } = new();
    public Dictionary<int, (int Link, double Fraction)[]> BackAt { get; init; } = new();
}

/// <summary>
/// Fixed equal-time routes for one static assignment. Link totals match the static pour.
/// Turn totals at a fork that mixes several destinations can differ from Movement.Daily,
/// which attributes the mixed stream by the product of its marginals.
/// </summary>
public sealed class RoutePlan
{
    public TourRoute[] Tours { get; init; } = Array.Empty<TourRoute>();
    public double[] WorkOut { get; init; } = Array.Empty<double>();
    public double[] WorkBack { get; init; } = Array.Empty<double>();
    public double[] ShopOut { get; init; } = Array.Empty<double>();
    public double[] ShopBack { get; init; } = Array.Empty<double>();
    public double Unserviceable { get; init; }
}

public sealed class DynamicReport
{
    public TrafficStamp Stamp { get; init; }
    public int WarmupDays { get; init; }
    public bool WarmStarted => WarmupDays > 0;
    public double StepSeconds { get; init; }
    public int StepsPerBin { get; init; }
    public int CellCount { get; init; }
    public int LinkCount { get; init; }
    public double ElapsedSeconds { get; init; }
    public double SetupSeconds { get; init; }
    public long TourVisits { get; init; }
    public double ScheduleSeconds { get; init; }
    public double ReleaseSeconds { get; init; }
    public double PhysicsSeconds { get; init; }
    public int PeakRoadPackets { get; init; }
    public int PeakQueuePackets { get; init; }
    public int PeakParkedEntries { get; init; }
    public bool Failed { get; init; }
    public string Failure { get; init; } = "";
    public int FallbackSteps { get; init; }
    public double Scheduled { get; init; }
    public double HomeArrivals { get; init; }
    public double ActivityArrivals { get; init; }
    public double Road { get; init; }
    public double Queued { get; init; }
    public double Parked { get; init; }
    public double PriorDayRequests { get; init; }
    public double ReturnRequests { get; init; }
    public double ReturnReleased { get; init; }
    public double ReturnDue { get; init; }
    public double Roundoff { get; init; }
    public double QueueVehicleSeconds { get; init; }
    public double[] Discharge { get; init; } = Array.Empty<double>();
    public double[] Admitted { get; init; } = Array.Empty<double>();
    public double[] VehicleMeters { get; init; } = Array.Empty<double>();
    public double[] VehicleSeconds { get; init; } = Array.Empty<double>();
    public double[] EndStock { get; init; } = Array.Empty<double>();
    public double[] Storage { get; init; } = Array.Empty<double>();
    public double[] HomeByBin { get; init; } = Array.Empty<double>();

    public double DischargeRate(int link, int bin) => At(Discharge, link, bin) * TrafficSettings.StepsPerHour;

    public double Speed(int link, int bin)
    {
        var seconds = At(VehicleSeconds, link, bin);
        return seconds <= 1e-9 ? double.NaN : At(VehicleMeters, link, bin) / seconds;
    }

    public double RelativeSpeed(int link, int bin, double freeSpeed) =>
        !(freeSpeed > 0d) || double.IsNaN(Speed(link, bin)) ? double.NaN : Speed(link, bin) / freeSpeed;

    public double Occupancy(int link, int bin)
    {
        if ((uint)link >= (uint)Storage.Length || Storage[link] <= 1e-12)
            return double.NaN;
        return At(VehicleSeconds, link, bin) / (RoadFlow.BinSeconds * Storage[link]);
    }

    public double EndOccupancy(int link, int bin) =>
        (uint)link >= (uint)Storage.Length || Storage[link] <= 1e-12 ? double.NaN : At(EndStock, link, bin) / Storage[link];

    public double Active => Queued + Road + Parked + HomeArrivals + Roundoff;

    private double At(double[] values, int link, int bin)
    {
        if (bin < 0 || bin >= TrafficSettings.Steps || LinkCount <= 0)
            return 0d;
        var index = link * TrafficSettings.Steps + bin;
        return (uint)index >= (uint)values.Length ? 0d : values[index];
    }
}

/// <summary>
/// One weekday on the boulevard graph, starting at midnight with empty roads.
/// Routes stay on the compiled equal-time paths. BPR times are not an input.
/// The recorded clock is 144 bins. A positive warmupDays still runs earlier days first.
/// </summary>
/// <summary>
/// Step counter for a run. The solver writes it, and the screen reads it.
/// TotalSteps stays 0 until the road steps are about to start.
/// </summary>
public sealed class DynamicProgress
{
    private int _total;
    private int _completed;
    public int TotalSteps => Volatile.Read(ref _total);
    public int Completed => Volatile.Read(ref _completed);
    public int StepsPerBin { get; private set; }
    public int WarmupBins { get; private set; }

    public void Prepare(int totalSteps, int stepsPerBin, int warmupBins)
    {
        StepsPerBin = stepsPerBin;
        WarmupBins = warmupBins;
        Volatile.Write(ref _total, totalSteps);
    }

    public void AdvanceTo(int completed) => Volatile.Write(ref _completed, completed);
}

public static partial class DynamicDay
{
    public static double ThroughBudget(double green, double dt) => Math.Max(0d, green) * Math.Max(0d, dt);

    public static double LeftBudget(double green, double dt) => 0.5d * ThroughBudget(green, dt);

    public static void ScaleShares(double[] amounts, double limit)
    {
        if (amounts.Length == 0)
            return;
        limit = Math.Max(0d, limit);
        var sum = 0d;
        for (var index = 0; index < amounts.Length; index++)
        {
            if (amounts[index] < 0d)
                amounts[index] = 0d;
            sum += amounts[index];
        }

        if (sum <= limit || sum <= 1e-15)
            return;
        var scale = limit / sum;
        for (var index = 0; index < amounts.Length; index++)
            amounts[index] *= scale;
    }

    /// <summary>Reference solver. A later commodity solver must not replace this until it has passed the same fixtures.</summary>
    public delegate void RoadPacketObserver(int absoluteBin, int cell, int link, int tour, int leg, int next, int cohort, double amount);

    public static DynamicReport Run(TrafficDemandResult demand, TrafficSettings settings, int warmupDays = 0, int stepCount = 0, int firstStep = 0, DynamicProgress? progress = null, RoadPacketObserver? observe = null)
    {
        warmupDays = Math.Max(0, warmupDays);
        var clock = Stopwatch.StartNew();
        var plan = TrafficDemand.CompileRoutes(demand, settings);
        var net = Network.Build(demand);
        var greens = GreenTable.Build(demand, settings, net);
        if (greens.Failure != null)
            return Failed(demand, net, warmupDays, greens.Failure);

        var setupSeconds = clock.Elapsed.TotalSeconds;
        var integrate = Stopwatch.StartNew();
        var sim = new Simulator(demand, settings, plan, net, greens, warmupDays, observe);
        var steps = stepCount > 0 ? stepCount : (warmupDays + 1) * TrafficSettings.Steps * net.StepsPerBin;
        progress?.Prepare(steps, net.StepsPerBin, warmupDays * TrafficSettings.Steps);
        for (var step = 0; step < steps; step++)
        {
            sim.Advance(firstStep + step);
            progress?.AdvanceTo(step + 1);
        }
        integrate.Stop();
        return sim.Finish(demand.Stamp, integrate.Elapsed.TotalSeconds, setupSeconds);
    }

    private static DynamicReport Failed(TrafficDemandResult demand, Network net, int warmupDays, string failure) =>
        new()
        {
            Stamp = demand.Stamp,
            WarmupDays = warmupDays,
            StepSeconds = net.StepSeconds,
            StepsPerBin = net.StepsPerBin,
            CellCount = net.Cells.Length,
            LinkCount = net.LinkCount,
            Storage = net.Storage,
            Failed = true,
            Failure = failure,
            HomeByBin = new double[TrafficSettings.Steps],
        };

    private struct Packet
    {
        public int Tour;
        public int Leg;
        public int Next;
        public int Cohort;
        public double Amount;
    }

    private struct Ready : IComparable<Ready>
    {
        public int Tour;
        public int Key;

        public int CompareTo(Ready other)
        {
            var tour = Tour.CompareTo(other.Tour);
            return tour != 0 ? tour : Key.CompareTo(other.Key);
        }
    }

    private struct Request
    {
        public bool Queue;
        public int Cell;
        public int Slot;
        public int Link;
        public int Group;
        public int Target;
        public double Grant;
    }

    private sealed class Network
    {
        public FlowCell[] Cells = Array.Empty<FlowCell>();
        public int[] CellLink = Array.Empty<int>();
        public int[] LinkFirst = Array.Empty<int>();
        public int[] LinkCountCells = Array.Empty<int>();
        public double[] Heading = Array.Empty<double>();
        public double[] Storage = Array.Empty<double>();
        public int[] NodeJunction = Array.Empty<int>();
        public int LinkCount;
        public double StepSeconds = 5;
        public int StepsPerBin = 120;

        public static Network Build(TrafficDemandResult demand)
        {
            var graph = demand.Graph;
            var net = new Network
            {
                LinkCount = graph.Links.Length,
                LinkFirst = new int[graph.Links.Length],
                LinkCountCells = new int[graph.Links.Length],
                Heading = new double[graph.Links.Length],
                Storage = new double[graph.Links.Length],
                NodeJunction = new int[graph.Nodes.Length],
            };
            Array.Fill(net.LinkFirst, -1);
            Array.Fill(net.NodeJunction, -1);
            var cells = new List<FlowCell>();
            var owners = new List<int>();
            for (var link = 0; link < graph.Links.Length; link++)
            {
                var edge = graph.Links[link];
                var from = graph.Nodes[edge.From];
                var to = graph.Nodes[edge.To];
                net.Heading[link] = Math.Atan2(to.YCells - from.YCells, to.XCells - from.XCells);
                var speed = edge.TimeSeconds > 1e-9 ? edge.LengthMeters / edge.TimeSeconds : 0d;
                var parts = RoadFlow.Split(edge.LengthMeters, speed, edge.CapacityPerHour);
                if (parts.Length == 0)
                    continue;
                net.LinkFirst[link] = cells.Count;
                net.LinkCountCells[link] = parts.Length;
                foreach (var part in parts)
                {
                    cells.Add(part);
                    owners.Add(link);
                    net.Storage[link] += part.Storage;
                }
            }

            net.Cells = cells.ToArray();
            net.CellLink = owners.ToArray();
            for (var index = 0; index < demand.Junctions.Length; index++)
                net.NodeJunction[demand.Junctions[index].Node] = index;
            if (net.Cells.Length > 0)
            {
                var step = RoadFlow.ChooseStep(net.Cells);
                net.StepSeconds = step.Dt;
                net.StepsPerBin = step.StepsPerBin;
            }

            return net;
        }
    }

    private sealed class GreenTable
    {
        public double[][] Left = Array.Empty<double[]>();
        public double[][] Through = Array.Empty<double[]>();
        public string? Failure;

        public static GreenTable Build(TrafficDemandResult demand, TrafficSettings settings, Network net)
        {
            var table = new GreenTable
            {
                Left = new double[TrafficSettings.Steps][],
                Through = new double[TrafficSettings.Steps][],
            };
            for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            {
                table.Left[bin] = new double[net.LinkCount];
                table.Through[bin] = new double[net.LinkCount];
                foreach (var junction in demand.Junctions)
                {
                    var service = IntersectionModel.PhysicalService(junction, movement => movement.Daily.VehiclesPerHour(bin, settings));
                    foreach (var approach in service)
                    {
                        if (approach.Infeasible)
                        {
                            table.Failure = "A junction has no usable green under a 150 second cycle.";
                            return table;
                        }

                        table.Left[bin][approach.IncomingLink] = approach.LeftGreen;
                        table.Through[bin][approach.IncomingLink] = approach.ThroughGreen;
                    }
                }
            }

            return table;
        }
    }

    private sealed class MatchedBindings
    {
        public bool OutboundOnly { get; init; }
        public bool RecordGrants { get; init; }
        public double[]? DirectFraction { get; init; }
        public Dictionary<int, (int Link, double Fraction)[]>[]? OutSplits { get; init; }
        public Dictionary<int, (int Link, double Fraction)[]>[]? BackSplits { get; init; }
    }

    private readonly struct GrantNote
    {
        public GrantNote(int link, int next, bool queue, double amount)
        {
            Link = link;
            Next = next;
            Queue = queue;
            Amount = amount;
        }

        public int Link { get; }
        public int Next { get; }
        public bool Queue { get; }
        public double Amount { get; }
    }

    private readonly struct ArrivalNote
    {
        public ArrivalNote(int destination, byte purpose, byte leg, double amount)
        {
            Destination = destination;
            Purpose = purpose;
            Leg = leg;
            Amount = amount;
        }

        public int Destination { get; }
        public byte Purpose { get; }
        public byte Leg { get; }
        public double Amount { get; }
    }

    private sealed class Simulator
    {
        private readonly TrafficDemandResult _demand;
        private readonly TrafficSettings _settings;
        internal readonly RoutePlan _plan;
        internal readonly Network _net;
        private readonly GreenTable _greens;
        private readonly int _warmupBins;
        private readonly int _delayBins;
        internal readonly List<Packet>[] _road;
        private readonly List<Packet>[] _next;
        internal readonly List<Packet>[] _queues;
        private readonly Dictionary<int, double>[] _parked;
        private readonly Dictionary<int, double>[] _shopDue;
        private readonly Dictionary<int, double>[] _workDue;
        internal readonly double[] _send;
        internal readonly double[] _stock;
        internal readonly double[] _receive;
        private readonly double[] _emptyReceive;
        private readonly List<Request> _requestBuffer = new();
        private readonly Dictionary<(int Link, int Group), List<int>> _groups = new();
        private readonly Dictionary<int, List<int>> _targets = new();
        private readonly Stack<List<int>> _indexLists = new();
        private readonly List<double> _scratch = new();
        internal readonly double[] _discharge;
        internal readonly double[] _admitted;
        internal readonly double[] _meters;
        internal readonly double[] _seconds;
        internal readonly double[] _endStock;
        private readonly double[] _homeByBin;
        private double[]? _leftNow;
        private double[]? _throughNow;
        private bool _useOverride;
        private int _clock;
        internal double _scheduled;
        internal double _home;
        internal double _activity;
        private double _prior;
        private double _requests;
        private double _released;
        internal double _roundoff;
        internal double _queueSeconds;
        internal int _fallbackSteps;
        private long _tourVisits;
        private long _scheduleTicks;
        private long _releaseTicks;
        private long _physicsTicks;
        private int _peakRoadPackets;
        private int _peakQueuePackets;
        private int _peakParkedEntries;
        private readonly int[][] _outTours = new int[TrafficSettings.Steps][];
        private readonly double[][] _outSlice = new double[TrafficSettings.Steps][];
        private readonly int[][] _creditTours = new int[TrafficSettings.Steps][];
        private readonly double[][] _creditSlice = new double[TrafficSettings.Steps][];
        private readonly List<Ready> _ready = new();
        private readonly HashSet<long> _readySet = new();
        internal readonly List<int> _occupied = new();
        private readonly bool[] _occupiedMark;
        private readonly List<int> _written = new();
        private readonly bool[] _writtenMark;
        private readonly HashSet<int> _fallbackJunctions = new();
        internal readonly List<int> _activeQueues = new();
        private readonly bool[] _queueLive;
        private readonly string? _tracePath;
        private readonly Stopwatch _traceClock = new();
        private readonly RoadPacketObserver? _observe;
        private readonly MatchedBindings? _bindings;
        internal readonly List<GrantNote>? _grants;
        internal readonly List<ArrivalNote>? _arrivals;
        private readonly Dictionary<long, int> _groupOf = new();
        private readonly Dictionary<(int Link, int Group), double> _fallbackExtra = new();
        private const int ReturnCohort = -1;

        public Simulator(TrafficDemandResult demand, TrafficSettings settings, RoutePlan plan, Network net, GreenTable greens, int warmupDays, RoadPacketObserver? observe = null, MatchedBindings? bindings = null)
        {
            _demand = demand;
            _settings = settings;
            _plan = plan;
            _net = net;
            _greens = greens;
            _warmupBins = warmupDays * TrafficSettings.Steps;
            _observe = observe;
            _bindings = bindings;
            if (bindings is { RecordGrants: true })
            {
                _grants = new List<GrantNote>();
                _arrivals = new List<ArrivalNote>();
            }
            _delayBins = settings.ShoppingReturnDelayHours * TrafficSettings.StepsPerHour;
            var tours = Math.Max(1, plan.Tours.Length);
            _parked = new Dictionary<int, double>[tours];
            _shopDue = new Dictionary<int, double>[tours];
            _workDue = new Dictionary<int, double>[tours];
            _road = new List<Packet>[net.Cells.Length];
            _next = new List<Packet>[net.Cells.Length];
            for (var cell = 0; cell < net.Cells.Length; cell++)
            {
                _road[cell] = new List<Packet>();
                _next[cell] = new List<Packet>();
            }

            _queues = new List<Packet>[net.LinkCount];
            for (var link = 0; link < net.LinkCount; link++)
                _queues[link] = new List<Packet>();
            _send = new double[net.Cells.Length];
            _stock = new double[net.Cells.Length];
            _receive = new double[net.Cells.Length];
            _emptyReceive = new double[net.Cells.Length];
            for (var cell = 0; cell < net.Cells.Length; cell++)
                RoadFlow.SendingReceiving(net.Cells[cell], 0d, net.StepSeconds, out _, out _emptyReceive[cell]);
            Array.Copy(_emptyReceive, _receive, net.Cells.Length);
            var slots = net.LinkCount * TrafficSettings.Steps;
            _discharge = new double[slots];
            _admitted = new double[slots];
            _meters = new double[slots];
            _seconds = new double[slots];
            _endStock = new double[slots];
            _homeByBin = new double[TrafficSettings.Steps];
            _writtenMark = new bool[net.Cells.Length];
            _occupiedMark = new bool[net.Cells.Length];
            _queueLive = new bool[net.LinkCount];
            if (bindings == null && Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") == "1")
            {
                _tracePath = Path.Combine(Path.GetTempPath(), "megablock-day-trace.txt");
                _traceClock.Start();
            }

            BuildSchedule();
        }

        private void BuildSchedule()
        {
            var dt = _net.StepSeconds;
            var toWork = Normalized(_settings.ToWork);
            var fromWork = Normalized(_settings.FromWork);
            var shopping = Normalized(_settings.Shopping);
            var shopBack = new double[TrafficSettings.Steps];
            for (var bin = 0; bin < shopBack.Length; bin++)
                shopBack[bin] = _settings.ShoppingReturnFraction(bin);
            var outbound = new List<(int Tour, double Slice)>[TrafficSettings.Steps];
            var credit = new List<(int Tour, double Slice)>[TrafficSettings.Steps];
            for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            {
                outbound[bin] = new List<(int, double)>();
                credit[bin] = new List<(int, double)>();
            }

            for (var tour = 0; tour < _plan.Tours.Length; tour++)
            {
                var route = _plan.Tours[tour];
                var leave = route.Work ? toWork : shopping;
                var back = route.Work ? fromWork : shopBack;
                for (var bin = 0; bin < TrafficSettings.Steps; bin++)
                {
                    if (leave[bin] > 0d)
                        outbound[bin].Add((tour, route.Daily * leave[bin] * dt / RoadFlow.BinSeconds));
                    if (back[bin] > 0d)
                        credit[bin].Add((tour, route.Daily * back[bin] * dt / RoadFlow.BinSeconds));
                }
            }

            for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            {
                _outTours[bin] = outbound[bin].Select(item => item.Tour).ToArray();
                _outSlice[bin] = outbound[bin].Select(item => item.Slice).ToArray();
                _creditTours[bin] = credit[bin].Select(item => item.Tour).ToArray();
                _creditSlice[bin] = credit[bin].Select(item => item.Slice).ToArray();
            }
        }

        public void Advance(int step)
        {
            var bin = step / _net.StepsPerBin;
            var clock = bin % TrafficSettings.Steps;
            var record = bin >= _warmupBins ? bin - _warmupBins : -1;
            var mark = Stopwatch.GetTimestamp();
            Schedule(bin, clock);
            _scheduleTicks += Stopwatch.GetTimestamp() - mark;
            mark = Stopwatch.GetTimestamp();
            ReleaseReturns(bin, clock);
            _releaseTicks += Stopwatch.GetTimestamp() - mark;
            Measure(record);
            mark = Stopwatch.GetTimestamp();
            Physics(clock, record);
            _physicsTicks += Stopwatch.GetTimestamp() - mark;
            if ((step + 1) % _net.StepsPerBin == 0)
            {
                SamplePeaks();
                if (record >= 0)
                    Snapshot(record);
                if (_tracePath != null)
                    File.AppendAllText(_tracePath, $"{bin}\t{_traceClock.Elapsed.TotalSeconds:0.00}\t{_occupied.Count}\t{_peakRoadPackets}\n");
                if (_observe != null)
                    Observe(bin);
            }
        }

        public DynamicReport Finish(TrafficStamp stamp, double elapsed, double setupSeconds)
        {
            var due = 0d;
            foreach (var table in _shopDue)
                due += Sum(table);
            foreach (var table in _workDue)
                due += Sum(table);
            return new DynamicReport
            {
                Stamp = stamp,
                WarmupDays = _warmupBins / TrafficSettings.Steps,
                StepSeconds = _net.StepSeconds,
                StepsPerBin = _net.StepsPerBin,
                CellCount = _net.Cells.Length,
                LinkCount = _net.LinkCount,
                ElapsedSeconds = elapsed,
                SetupSeconds = setupSeconds,
                TourVisits = _tourVisits,
                ScheduleSeconds = _scheduleTicks / (double)Stopwatch.Frequency,
                ReleaseSeconds = _releaseTicks / (double)Stopwatch.Frequency,
                PhysicsSeconds = _physicsTicks / (double)Stopwatch.Frequency,
                PeakRoadPackets = _peakRoadPackets,
                PeakQueuePackets = _peakQueuePackets,
                PeakParkedEntries = _peakParkedEntries,
                FallbackSteps = _fallbackSteps,
                Scheduled = _scheduled,
                HomeArrivals = _home,
                ActivityArrivals = _activity,
                Road = RoadStock(),
                Queued = QueueStock(),
                Parked = ParkedStock(),
                PriorDayRequests = _prior,
                ReturnRequests = _requests,
                ReturnReleased = _released,
                ReturnDue = due,
                Roundoff = _roundoff,
                QueueVehicleSeconds = _queueSeconds,
                Discharge = _discharge,
                Admitted = _admitted,
                VehicleMeters = _meters,
                VehicleSeconds = _seconds,
                EndStock = _endStock,
                Storage = _net.Storage,
                HomeByBin = _homeByBin,
            };
        }

        private void Schedule(int bin, int clock)
        {
            var tours = _outTours[clock];
            var slices = _outSlice[clock];
            for (var index = 0; index < tours.Length; index++)
            {
                var tour = tours[index];
                var slice = slices[index];
                if (slice <= 0d)
                    continue;
                _tourVisits++;
                _scheduled += slice;
                var cohort = OutboundCohort(_plan.Tours[tour].Work, bin);
                var direct = _bindings?.DirectFraction;
                if (direct != null)
                {
                    var immediate = slice * direct[tour];
                    if (immediate > 1e-15)
                    {
                        _activity += immediate;
                        Add(_parked, tour, cohort, immediate);
                        NoteArrival(tour, 0, immediate);
                    }
                }

                foreach (var (link, fraction) in _plan.Tours[tour].Depart)
                    Enqueue(link, tour, 0, cohort, slice * fraction);
            }
        }

        private void ReleaseReturns(int bin, int clock)
        {
            if (_bindings is { OutboundOnly: true })
                return;
            var day = bin / TrafficSettings.Steps;
            var tours = _creditTours[clock];
            var slices = _creditSlice[clock];
            for (var index = 0; index < tours.Length; index++)
            {
                var tour = tours[index];
                var slice = slices[index];
                if (slice <= 0d)
                    continue;
                _tourVisits++;
                _requests += slice;
                if (_plan.Tours[tour].Work)
                {
                    Add(_workDue, tour, day, slice);
                    NoteEligible(tour, day);
                }
                else
                {
                    var origin = bin - _delayBins;
                    if (origin < 0)
                        _prior += slice;
                    else
                    {
                        Add(_shopDue, tour, origin, slice);
                        NoteEligible(tour, origin);
                    }
                }
            }

            ProcessReady();
        }

        private void NoteEligible(int tour, int key)
        {
            var due = _plan.Tours[tour].Work ? Peek(_workDue, tour, key) : Peek(_shopDue, tour, key);
            if (due > 1e-15 && Peek(_parked, tour, key) > 1e-15)
                MarkReady(tour, key);
        }

        private void MarkReady(int tour, int key)
        {
            var id = ((long)tour << 32) | (uint)key;
            if (_readySet.Add(id))
                _ready.Add(new Ready { Tour = tour, Key = key });
        }

        private void ProcessReady()
        {
            if (_ready.Count == 0)
                return;
            _ready.Sort();
            for (var index = 0; index < _ready.Count; index++)
            {
                var item = _ready[index];
                _readySet.Remove(((long)item.Tour << 32) | (uint)item.Key);
                ReleaseKey(item.Tour, item.Key);
            }

            _ready.Clear();
        }

        private void ReleaseKey(int tour, int key)
        {
            var work = _plan.Tours[tour].Work;
            var want = work ? Peek(_workDue, tour, key) : Peek(_shopDue, tour, key);
            if (want <= 1e-15)
                return;
            var took = TakeParked(tour, key, want);
            if (took <= 0d)
                return;
            if (work)
                Add(_workDue, tour, key, -took);
            else
                Add(_shopDue, tour, key, -took);
            _released += took;
            EnqueueReturn(tour, took);
            NoteEligible(tour, key);
        }

        private void EnqueueReturn(int tour, double amount)
        {
            if (amount <= 0d)
                return;
            foreach (var (link, fraction) in _plan.Tours[tour].ReturnDepart)
                Enqueue(link, tour, 1, ReturnCohort, amount * fraction);
        }

        private static int OutboundCohort(bool work, int absoluteBin) =>
            work ? absoluteBin / TrafficSettings.Steps : absoluteBin;

        private static double[] Normalized(double[] steps)
        {
            var profile = new double[TrafficSettings.Steps];
            for (var bin = 0; bin < profile.Length; bin++)
                profile[bin] = TrafficSettings.Fraction(steps, bin);
            return profile;
        }

        private void Observe(int bin)
        {
            foreach (var cell in _occupied)
            {
                var link = _net.CellLink[cell];
                foreach (var packet in _road[cell])
                {
                    if (packet.Amount <= 0d)
                        continue;
                    _observe!(bin, cell, link, packet.Tour, packet.Leg, packet.Next, packet.Cohort, packet.Amount);
                }
            }

            foreach (var link in _activeQueues)
            {
                foreach (var packet in _queues[link])
                {
                    if (packet.Amount <= 0d)
                        continue;
                    _observe!(bin, -1, link, packet.Tour, packet.Leg, packet.Next, packet.Cohort, packet.Amount);
                }
            }
        }

        private void SamplePeaks()
        {
            var road = 0;
            foreach (var cell in _occupied)
                road += _road[cell].Count;
            var queued = 0;
            foreach (var link in _activeQueues)
                queued += _queues[link].Count;
            var parked = 0;
            foreach (var table in _parked)
                parked += table?.Count ?? 0;
            if (road > _peakRoadPackets)
                _peakRoadPackets = road;
            if (queued > _peakQueuePackets)
                _peakQueuePackets = queued;
            if (parked > _peakParkedEntries)
                _peakParkedEntries = parked;
        }

        private void Measure(int record)
        {
            var dt = _net.StepSeconds;
            if (record >= 0)
            {
                foreach (var cell in _occupied)
                {
                    var stock = _stock[cell];
                    if (stock <= 0d)
                        continue;
                    _seconds[_net.CellLink[cell] * TrafficSettings.Steps + record] += stock * dt;
                }

                foreach (var link in _activeQueues)
                {
                    var waiting = Stock(_queues[link]);
                    if (waiting > 0d)
                        _queueSeconds += waiting * dt;
                }
            }
        }

        private void Physics(int clock, int record)
        {
            _clock = clock;
            _useOverride = false;
            _grants?.Clear();
            foreach (var cell in _occupied)
            {
                var stock = _stock[cell];
                if (stock <= 1e-15)
                {
                    _send[cell] = 0d;
                    _receive[cell] = _emptyReceive[cell];
                    continue;
                }

                RoadFlow.SendingReceiving(_net.Cells[cell], stock, _net.StepSeconds, out _send[cell], out _receive[cell]);
            }

            foreach (var cell in _occupied)
            {
                var link = _net.CellLink[cell];
                if (cell >= _net.LinkFirst[link] + _net.LinkCountCells[link] - 1)
                    continue;
                var flow = Math.Min(_send[cell], _receive[cell + 1]);
                Transfer(cell, cell + 1, flow);
                if (record >= 0 && flow > 0d)
                    _meters[link * TrafficSettings.Steps + record] += _net.Cells[cell].Length * flow;
            }

            var requests = Requests(clock);
            for (var index = 0; index < requests.Count; index++)
            {
                var request = requests[index];
                if (request.Queue)
                {
                    var waiting = _queues[request.Link][request.Slot];
                    var grant = Math.Min(request.Grant, Math.Max(0d, waiting.Amount));
                    waiting.Amount -= grant;
                    _queues[request.Link][request.Slot] = waiting;
                    if (grant > 0d)
                    {
                        NoteGrant(request.Link, -1, true, grant);
                        Place(request.Link, waiting.Tour, waiting.Leg, waiting.Cohort, grant, record);
                    }
                }
                else
                {
                    var riding = _road[request.Cell][request.Slot];
                    var grant = Math.Min(request.Grant, Math.Max(0d, riding.Amount));
                    NoteMove(request.Cell, request.Slot, grant);
                    if (grant <= 0d)
                        continue;
                    var link = _net.CellLink[request.Cell];
                    NoteGrant(link, riding.Next, false, grant);
                    if (record >= 0)
                    {
                        var slot = link * TrafficSettings.Steps + record;
                        _discharge[slot] += grant;
                        _meters[slot] += _net.Cells[request.Cell].Length * grant;
                    }

                    if (request.Target < 0)
                        Arrive(riding.Tour, riding.Leg, riding.Cohort, grant, record);
                    else
                        Place(riding.Next, riding.Tour, riding.Leg, riding.Cohort, grant, record);
                }
            }

            foreach (var cell in _occupied)
            {
                var packets = _road[cell];
                if (packets.Count == 0)
                    continue;
                for (var slot = 0; slot < packets.Count; slot++)
                {
                    var packet = packets[slot];
                    var left = packet.Amount - Moved(cell, slot);
                    if (left <= 1e-15)
                    {
                        _roundoff += Math.Max(0d, left);
                        continue;
                    }

                    packet.Amount = left;
                    Put(cell, packet);
                }

                packets.Clear();
                ClearMoved(cell);
            }

            CommitCells();
            for (var index = _activeQueues.Count - 1; index >= 0; index--)
            {
                var link = _activeQueues[index];
                if (_queues[link].Count == 0)
                {
                    _queueLive[link] = false;
                    _activeQueues.RemoveAt(index);
                    continue;
                }

                Compact(_queues[link]);
                if (_queues[link].Count != 0)
                    continue;
                _queueLive[link] = false;
                _activeQueues.RemoveAt(index);
            }
        }

        private void CommitCells()
        {
            foreach (var cell in _occupied)
            {
                if (!_writtenMark[cell])
                {
                    _send[cell] = 0d;
                    _stock[cell] = 0d;
                    _receive[cell] = _emptyReceive[cell];
                }

                (_road[cell], _next[cell]) = (_next[cell], _road[cell]);
                _next[cell].Clear();
            }

            foreach (var cell in _written)
            {
                if (_occupiedMark[cell])
                    continue;
                (_road[cell], _next[cell]) = (_next[cell], _road[cell]);
                _next[cell].Clear();
            }

            foreach (var cell in _occupied)
                _occupiedMark[cell] = false;
            _occupied.Clear();
            foreach (var cell in _written)
            {
                _writtenMark[cell] = false;
                if (_road[cell].Count == 0)
                    continue;
                _occupiedMark[cell] = true;
                _occupied.Add(cell);
            }

            _written.Clear();
            foreach (var cell in _occupied)
            {
                var packets = _road[cell];
                Merge(packets);
                Compact(packets);
                var sum = 0d;
                for (var index = 0; index < packets.Count; index++)
                    sum += packets[index].Amount;
                _stock[cell] = sum;
            }

            _occupied.Sort();
        }

        private void Put(int cell, Packet packet)
        {
            if (packet.Amount <= 1e-15)
                return;
            if (!_writtenMark[cell])
            {
                _writtenMark[cell] = true;
                _written.Add(cell);
            }

            _next[cell].Add(packet);
        }

        private static void Merge(List<Packet> packets)
        {
            if (packets.Count < 2)
                return;
            packets.Sort(static (left, right) =>
            {
                var tour = left.Tour.CompareTo(right.Tour);
                if (tour != 0)
                    return tour;
                var leg = left.Leg.CompareTo(right.Leg);
                if (leg != 0)
                    return leg;
                var next = left.Next.CompareTo(right.Next);
                return next != 0 ? next : left.Cohort.CompareTo(right.Cohort);
            });
            var write = 1;
            for (var index = 1; index < packets.Count; index++)
            {
                var packet = packets[index];
                var current = packets[write - 1];
                if (packet.Tour == current.Tour && packet.Leg == current.Leg && packet.Next == current.Next && packet.Cohort == current.Cohort)
                {
                    current.Amount += packet.Amount;
                    packets[write - 1] = current;
                    continue;
                }

                packets[write++] = packet;
            }

            if (write < packets.Count)
                packets.RemoveRange(write, packets.Count - write);
        }

        private List<Request> Requests(int clock)
        {
            var requests = _requestBuffer;
            requests.Clear();
            foreach (var cell in _occupied)
            {
                if (_road[cell].Count == 0)
                    continue;
                var link = _net.CellLink[cell];
                if (cell != _net.LinkFirst[link] + _net.LinkCountCells[link] - 1)
                    continue;
                var packets = _road[cell];
                var stock = Stock(packets);
                if (stock <= 1e-15 || _send[cell] <= 0d)
                    continue;
                for (var slot = 0; slot < packets.Count; slot++)
                {
                    var packet = packets[slot];
                    if (packet.Amount <= 0d)
                        continue;
                    var target = packet.Next >= 0 ? _net.LinkFirst[packet.Next] : -1;
                    requests.Add(new Request
                    {
                        Cell = cell,
                        Slot = slot,
                        Link = link,
                        Group = Group(link, packet.Next),
                        Target = target,
                        Grant = _send[cell] * packet.Amount / stock,
                    });
                }
            }

            foreach (var link in _activeQueues)
            {
                if (_net.LinkFirst[link] < 0)
                    continue;
                var waiting = _queues[link];
                for (var slot = 0; slot < waiting.Count; slot++)
                {
                    if (waiting[slot].Amount <= 0d)
                        continue;
                    requests.Add(new Request
                    {
                        Queue = true,
                        Slot = slot,
                        Link = link,
                        Target = _net.LinkFirst[link],
                        Grant = waiting[slot].Amount,
                    });
                }
            }

            ResolveFallback(requests, clock);
            LimitSignals(requests);
            LimitReceivers(requests);
            return requests;
        }

        private void ResolveFallback(List<Request> requests, int clock)
        {
            var extra = _fallbackExtra;
            extra.Clear();
            foreach (var request in requests)
            {
                if (request.Queue || request.Group == 0 || request.Grant <= 1e-8)
                    continue;
                var green = request.Group == 1 ? _greens.Left[clock][request.Link] : _greens.Through[clock][request.Link];
                if (green > 1e-8)
                    continue;
                extra.TryGetValue((request.Link, request.Group), out var soFar);
                extra[(request.Link, request.Group)] = soFar + request.Grant;
            }

            if (extra.Count == 0)
                return;
            _fallbackSteps++;
            _useOverride = true;
            _leftNow ??= new double[_net.LinkCount];
            _throughNow ??= new double[_net.LinkCount];
            Array.Copy(_greens.Left[clock], _leftNow, _net.LinkCount);
            Array.Copy(_greens.Through[clock], _throughNow, _net.LinkCount);
            var junctions = _fallbackJunctions;
            junctions.Clear();
            foreach (var key in extra.Keys)
            {
                var node = _demand.Graph.Links[key.Link].To;
                var junction = _net.NodeJunction[node];
                if (junction >= 0)
                    junctions.Add(junction);
            }

            foreach (var junction in junctions)
            {
                var service = IntersectionModel.PhysicalService(_demand.Junctions[junction], movement =>
                    AssignedPlusFallback(movement, clock, extra));
                foreach (var approach in service)
                {
                    _leftNow[approach.IncomingLink] = approach.LeftGreen;
                    _throughNow[approach.IncomingLink] = approach.ThroughGreen;
                }
            }
        }

        private double AssignedPlusFallback(Movement movement, int clock, Dictionary<(int Link, int Group), double> extra)
        {
            var assigned = Math.Max(0d, movement.Daily.VehiclesPerHour(clock, _settings));
            var link = ApproachOf(movement);
            if (link < 0)
                return assigned;
            var group = movement.Kind is TurnKind.Left or TurnKind.UTurn ? 1 : 2;
            var scheduled = group == 1 ? _greens.Left[clock][link] : _greens.Through[clock][link];
            if (scheduled > 1e-8 || !extra.TryGetValue((link, group), out var vehicles) || vehicles <= 0d)
                return assigned;
            if (!IsFirst(movement, link, group))
                return assigned;
            return assigned + vehicles / _net.StepSeconds * 3600d;
        }

        private bool IsFirst(Movement movement, int link, int group)
        {
            foreach (var junction in _demand.Junctions)
            {
                foreach (var approach in junction.Approaches)
                {
                    if (approach.IncomingLink != link)
                        continue;
                    foreach (var candidate in approach.Movements)
                    {
                        var candidateGroup = candidate.Kind is TurnKind.Left or TurnKind.UTurn ? 1 : 2;
                        if (candidateGroup != group)
                            continue;
                        return ReferenceEquals(candidate, movement);
                    }
                }
            }

            return false;
        }

        private int ApproachOf(Movement movement)
        {
            foreach (var junction in _demand.Junctions)
            {
                foreach (var approach in junction.Approaches)
                {
                    foreach (var candidate in approach.Movements)
                    {
                        if (ReferenceEquals(candidate, movement))
                            return approach.IncomingLink;
                    }
                }
            }

            return -1;
        }

        private void LimitSignals(List<Request> requests)
        {
            for (var index = 0; index < requests.Count; index++)
            {
                var request = requests[index];
                if (request.Queue || request.Group == 0)
                    continue;
                var key = (request.Link, request.Group);
                if (!_groups.TryGetValue(key, out var slots))
                {
                    slots = RentIndexes();
                    _groups.Add(key, slots);
                }

                slots.Add(index);
            }

            foreach (var (key, slots) in _groups)
            {
                var green = key.Group == 1 ? GreenLeft(key.Link) : GreenThrough(key.Link);
                var budget = key.Group == 1 ? LeftBudget(green, _net.StepSeconds) : ThroughBudget(green, _net.StepSeconds);
                ApplyLimit(requests, slots, budget);
                slots.Clear();
                _indexLists.Push(slots);
            }

            _groups.Clear();
        }

        private void LimitReceivers(List<Request> requests)
        {
            for (var index = 0; index < requests.Count; index++)
            {
                var target = requests[index].Target;
                if (target < 0)
                    continue;
                if (!_targets.TryGetValue(target, out var slots))
                {
                    slots = RentIndexes();
                    _targets.Add(target, slots);
                }

                slots.Add(index);
            }

            foreach (var (target, slots) in _targets)
            {
                ApplyLimit(requests, slots, _receive[target]);
                slots.Clear();
                _indexLists.Push(slots);
            }

            _targets.Clear();
        }

        private List<int> RentIndexes() => _indexLists.Count > 0 ? _indexLists.Pop() : new List<int>();

        private void ApplyLimit(List<Request> requests, List<int> slots, double limit)
        {
            _scratch.Clear();
            for (var index = 0; index < slots.Count; index++)
                _scratch.Add(requests[slots[index]].Grant);
            var amounts = _scratch;
            var sum = 0d;
            for (var index = 0; index < amounts.Count; index++)
            {
                if (amounts[index] < 0d)
                    amounts[index] = 0d;
                sum += amounts[index];
            }

            if (sum > limit && sum > 1e-15)
            {
                var scale = Math.Max(0d, limit) / sum;
                for (var index = 0; index < amounts.Count; index++)
                    amounts[index] *= scale;
            }

            for (var index = 0; index < slots.Count; index++)
            {
                var request = requests[slots[index]];
                request.Grant = amounts[index];
                requests[slots[index]] = request;
            }
        }

        private double GreenLeft(int link) => (_useOverride ? _leftNow! : _greens.Left[_clock])[link];

        private double GreenThrough(int link) => (_useOverride ? _throughNow! : _greens.Through[_clock])[link];

        private void Transfer(int cell, int target, double flow)
        {
            var packets = _road[cell];
            var count = packets.Count;
            if (count == 0)
                return;
            var stock = _stock[cell];
            if (stock <= 1e-15)
            {
                packets.Clear();
                return;
            }

            if (flow <= 1e-15)
            {
                for (var slot = 0; slot < count; slot++)
                {
                    var packet = packets[slot];
                    if (packet.Amount <= 1e-15)
                    {
                        _roundoff += Math.Max(0d, packet.Amount);
                        continue;
                    }

                    Put(cell, packet);
                }

                packets.Clear();
                return;
            }

            flow = Math.Min(flow, stock);
            var moved = 0d;
            for (var slot = 0; slot < count; slot++)
            {
                var packet = packets[slot];
                var raw = slot == count - 1 ? flow - moved : packet.Amount * flow / stock;
                var leaving = Math.Clamp(raw, 0d, Math.Max(0d, packet.Amount));
                if (leaving > 0d)
                    moved += leaving;
                if (leaving > 1e-15)
                {
                    var going = packet;
                    going.Amount = leaving;
                    Put(target, going);
                }

                var stay = packet.Amount - leaving;
                if (stay <= 1e-15)
                {
                    _roundoff += Math.Max(0d, stay);
                    continue;
                }

                packet.Amount = stay;
                Put(cell, packet);
            }

            packets.Clear();
        }

        private readonly Dictionary<int, double[]> _moved = new();

        private void NoteMove(int cell, int slot, double amount)
        {
            if (amount <= 0d || slot < 0)
                return;
            if (!_moved.TryGetValue(cell, out var slots) || slots.Length <= slot)
            {
                var grown = new double[Math.Max(slot + 1, _road[cell].Count)];
                if (slots != null)
                    Array.Copy(slots, grown, Math.Min(slots.Length, grown.Length));
                slots = grown;
                _moved[cell] = slots;
            }

            slots[slot] += amount;
        }

        private double Moved(int cell, int slot) =>
            _moved.TryGetValue(cell, out var slots) && (uint)slot < (uint)slots.Length ? slots[slot] : 0d;

        private void ClearMoved(int cell)
        {
            if (_moved.TryGetValue(cell, out var slots))
                Array.Clear(slots);
        }

        private void NoteGrant(int link, int next, bool queue, double amount)
        {
            if (_grants == null || amount <= 0d)
                return;
            _grants.Add(new GrantNote(link, next, queue, amount));
        }

        private (int Link, double Fraction)[]? ResolveSplit(int tour, int leg, int node)
        {
            var route = _plan.Tours[tour];
            if (_bindings == null)
            {
                var own = leg == 0 ? route.OutAt : route.BackAt;
                return own.TryGetValue(node, out var found) ? found : null;
            }

            var tables = leg == 0 ? _bindings.OutSplits : _bindings.BackSplits;
            var block = leg == 0 ? route.Activity : route.Home;
            if (tables != null && (uint)block < (uint)tables.Length && tables[block] != null && tables[block]!.TryGetValue(node, out var shared))
                return shared;
            return null;
        }

        private void Place(int link, int tour, int leg, int cohort, double amount, int record)
        {
            if (amount <= 1e-15 || (uint)link >= (uint)_net.LinkCount || _net.LinkFirst[link] < 0)
            {
                _roundoff += Math.Max(0d, amount);
                return;
            }

            if (record >= 0)
                _admitted[link * TrafficSettings.Steps + record] += amount;
            var node = _demand.Graph.Links[link].To;
            var split = ResolveSplit(tour, leg, node);
            if (split == null || split.Length == 0)
            {
                Put(_net.LinkFirst[link], new Packet { Tour = tour, Leg = leg, Next = -1, Cohort = cohort, Amount = amount });
                return;
            }

            var covered = 0d;
            foreach (var (next, fraction) in split)
            {
                covered += fraction;
                Put(_net.LinkFirst[link], new Packet { Tour = tour, Leg = leg, Next = next, Cohort = cohort, Amount = amount * fraction });
            }

            if (covered < 1d - 1e-8)
                Put(_net.LinkFirst[link], new Packet { Tour = tour, Leg = leg, Next = -1, Cohort = cohort, Amount = amount * (1d - covered) });
        }

        private void NoteArrival(int tour, int leg, double amount)
        {
            if (_arrivals == null || amount <= 0d)
                return;
            var route = _plan.Tours[tour];
            var destination = leg == 0 ? route.Activity : route.Home;
            _arrivals.Add(new ArrivalNote(destination, (byte)(route.Work ? 0 : 1), (byte)leg, amount));
        }

        private void Arrive(int tour, int leg, int cohort, double amount, int record)
        {
            if (amount > 0d)
                NoteArrival(tour, leg, amount);
            if (leg == 0)
            {
                _activity += amount;
                Add(_parked, tour, cohort, amount);
                NoteEligible(tour, cohort);
                return;
            }

            _home += amount;
            if (record >= 0)
                _homeByBin[record] += amount;
        }

        private int Group(int link, int next)
        {
            var id = ((long)link << 32) | (uint)(next + 1);
            if (_groupOf.TryGetValue(id, out var known))
                return known;
            var node = _demand.Graph.Links[link].To;
            var result = 0;
            if (_net.NodeJunction[node] >= 0)
            {
                if (next < 0)
                    result = 2;
                else
                {
                    var kind = IntersectionModel.Classify(_net.Heading[link], _net.Heading[next]);
                    result = kind is TurnKind.Left or TurnKind.UTurn ? 1 : 2;
                }
            }

            _groupOf[id] = result;
            return result;
        }

        private void Enqueue(int link, int tour, int leg, int cohort, double amount)
        {
            if (amount <= 1e-15 || (uint)link >= (uint)_queues.Length)
            {
                _roundoff += Math.Max(0d, amount);
                return;
            }

            Add(_queues[link], new Packet { Tour = tour, Leg = leg, Cohort = cohort, Next = -1, Amount = amount });
            if (_queueLive[link])
                return;
            _queueLive[link] = true;
            _activeQueues.Add(link);
        }

        private double TakeParked(int tour, int key, double want)
        {
            var table = _parked[tour];
            if (table == null || want <= 1e-15 || !table.TryGetValue(key, out var have) || have <= 0d)
                return 0d;
            var part = Math.Min(have, want);
            var left = have - part;
            if (left <= 1e-15)
                table.Remove(key);
            else
                table[key] = left;
            return part;
        }

        private void Snapshot(int record)
        {
            for (var cell = 0; cell < _road.Length; cell++)
                _endStock[_net.CellLink[cell] * TrafficSettings.Steps + record] += Stock(_road[cell]);
        }

        internal double RoadStock()
        {
            var total = 0d;
            foreach (var packets in _road)
                total += Stock(packets);
            return total;
        }

        internal double QueueStock()
        {
            var total = 0d;
            foreach (var packets in _queues)
                total += Stock(packets);
            return total;
        }

        private double ParkedStock()
        {
            var total = 0d;
            foreach (var table in _parked)
                total += Sum(table);
            return total;
        }

        private void Compact(List<Packet> packets)
        {
            var write = 0;
            for (var read = 0; read < packets.Count; read++)
            {
                if (packets[read].Amount <= RoadFlow.RoundoffCutoff)
                {
                    _roundoff += Math.Max(0d, packets[read].Amount);
                    continue;
                }

                packets[write++] = packets[read];
            }

            if (write < packets.Count)
                packets.RemoveRange(write, packets.Count - write);
        }

        private static double Stock(List<Packet> packets)
        {
            var total = 0d;
            for (var index = 0; index < packets.Count; index++)
                total += Math.Max(0d, packets[index].Amount);
            return total;
        }

        private static double Sum(Dictionary<int, double>? table)
        {
            if (table == null)
                return 0d;
            var total = 0d;
            foreach (var amount in table.Values)
                total += amount;
            return total;
        }

        private static double Peek(Dictionary<int, double>[] tables, int tour, int key) =>
            tables[tour] != null && tables[tour].TryGetValue(key, out var amount) ? amount : 0d;

        private static void Add(Dictionary<int, double>[] tables, int tour, int key, double amount)
        {
            if (Math.Abs(amount) <= 1e-18)
                return;
            tables[tour] ??= new Dictionary<int, double>();
            tables[tour].TryGetValue(key, out var soFar);
            var next = soFar + amount;
            if (Math.Abs(next) <= 1e-15)
                tables[tour].Remove(key);
            else
                tables[tour][key] = next;
        }

        private static void Add(List<Packet> packets, Packet packet)
        {
            if (packet.Amount <= 1e-15)
                return;
            for (var index = 0; index < packets.Count; index++)
            {
                var item = packets[index];
                if (item.Tour != packet.Tour || item.Leg != packet.Leg || item.Next != packet.Next || item.Cohort != packet.Cohort)
                    continue;
                item.Amount += packet.Amount;
                packets[index] = item;
                return;
            }

            packets.Add(packet);
        }

        internal void Seed(int cell, int tour, int leg, int next, double amount)
        {
            if (amount <= 1e-15 || (uint)cell >= (uint)_road.Length)
                return;
            Add(_road[cell], new Packet { Tour = tour, Leg = leg, Next = next, Cohort = 0, Amount = amount });
            if (!_occupiedMark[cell])
            {
                _occupiedMark[cell] = true;
                _occupied.Add(cell);
            }

            _stock[cell] = Stock(_road[cell]);
        }

        internal void InjectQueue(int link, int tour, int leg, double amount)
        {
            if (amount <= 1e-15)
                return;
            _scheduled += amount;
            Enqueue(link, tour, leg, 0, amount);
        }

        internal void InjectArrival(int tour, int leg, double amount, int step)
        {
            if (amount <= 1e-15)
                return;
            var bin = step / _net.StepsPerBin;
            var record = bin >= _warmupBins ? bin - _warmupBins : -1;
            _scheduled += amount;
            Arrive(tour, leg, 0, amount, record);
        }
    }

    private static void UseGreens(GreenTable table, double[][] left, double[][] through)
    {
        table.Left = left;
        table.Through = through;
        table.Failure = null;
    }

    private static Simulator StartSimulator(TrafficDemandResult demand, TrafficSettings settings, RoutePlan plan, double[][] left, double[][] through, MatchedBindings bindings)
    {
        var net = Network.Build(demand);
        var greens = GreenTable.Build(demand, settings, net);
        UseGreens(greens, left, through);
        return new Simulator(demand, settings, plan, net, greens, 0, null, bindings);
    }

    private static void SeedCell(Simulator sim, int cell, int tour, int leg, int next, double amount) =>
        sim.Seed(cell, tour, leg, next, amount);

    private static void SortOccupied(Simulator sim) => sim._occupied.Sort();

    private static void InjectQueued(Simulator sim, int link, int tour, int leg, double amount) =>
        sim.InjectQueue(link, tour, leg, amount);

    private static void InjectArrived(Simulator sim, int tour, int leg, double amount, int step) =>
        sim.InjectArrival(tour, leg, amount, step);

    private static int LinkOfCell(Simulator sim, int cell) => sim._net.CellLink[cell];

    private static int FirstCell(Simulator sim, int link) => sim._net.LinkFirst[link];

    private static double StockAt(Simulator sim, int cell) =>
        (uint)cell < (uint)sim._stock.Length ? sim._stock[cell] : 0d;

    private static double SendAt(Simulator sim, int cell) =>
        (uint)cell < (uint)sim._send.Length ? sim._send[cell] : 0d;

    private static double ReceiveAt(Simulator sim, int cell) =>
        (uint)cell < (uint)sim._receive.Length ? sim._receive[cell] : 0d;

    private static void CopyPackets(Simulator sim, bool queues, List<CommodityView> into)
    {
        if (queues)
        {
            foreach (var link in sim._activeQueues)
            {
                foreach (var packet in sim._queues[link])
                {
                    if (packet.Amount <= 0d)
                        continue;
                    var route = sim._plan.Tours[packet.Tour];
                    into.Add(new CommodityView(
                        -1,
                        link,
                        packet.Leg == 0 ? route.Activity : route.Home,
                        (byte)(route.Work ? 0 : 1),
                        (byte)packet.Leg,
                        packet.Next,
                        packet.Amount));
                }
            }

            return;
        }

        foreach (var cell in sim._occupied)
        {
            var link = sim._net.CellLink[cell];
            foreach (var packet in sim._road[cell])
            {
                if (packet.Amount <= 0d)
                    continue;
                var route = sim._plan.Tours[packet.Tour];
                into.Add(new CommodityView(
                    cell,
                    link,
                    packet.Leg == 0 ? route.Activity : route.Home,
                    (byte)(route.Work ? 0 : 1),
                    (byte)packet.Leg,
                    packet.Next,
                    packet.Amount));
            }
        }
    }

    private static void CopyGrantNotes(Simulator sim, List<GrantView> into)
    {
        if (sim._grants == null)
            return;
        foreach (var grant in sim._grants)
            into.Add(new GrantView(grant.Link, grant.Next, grant.Queue, grant.Amount));
    }

    private static void CopyArrivalNotes(Simulator sim, List<ArrivalView> into)
    {
        if (sim._arrivals == null)
            return;
        foreach (var note in sim._arrivals)
            into.Add(new ArrivalView(note.Destination, note.Purpose, note.Leg, note.Amount));
    }

    private readonly struct SimTotals
    {
        public double Scheduled { get; init; }
        public double Activity { get; init; }
        public double Home { get; init; }
        public double Road { get; init; }
        public double Queued { get; init; }
        public double Roundoff { get; init; }
        public double QueueSeconds { get; init; }
        public int Fallback { get; init; }
        public int Cells { get; init; }
        public int Links { get; init; }
        public int StepsPerBin { get; init; }
        public double Dt { get; init; }
        public int RoadPackets { get; init; }
    }

    private static SimTotals Totals(Simulator sim)
    {
        var packets = 0;
        foreach (var cell in sim._occupied)
        {
            foreach (var packet in sim._road[cell])
            {
                if (packet.Amount > 0d)
                    packets++;
            }
        }

        return new SimTotals
        {
            Scheduled = sim._scheduled,
            Activity = sim._activity,
            Home = sim._home,
            Road = sim.RoadStock(),
            Queued = sim.QueueStock(),
            Roundoff = sim._roundoff,
            QueueSeconds = sim._queueSeconds,
            Fallback = sim._fallbackSteps,
            Cells = sim._net.Cells.Length,
            Links = sim._net.LinkCount,
            StepsPerBin = sim._net.StepsPerBin,
            Dt = sim._net.StepSeconds,
            RoadPackets = packets,
        };
    }

    private static double LinkColumn(Simulator sim, int kind, int link, int bin)
    {
        var index = link * TrafficSettings.Steps + bin;
        var source = kind switch
        {
            1 => sim._admitted,
            2 => sim._meters,
            3 => sim._seconds,
            4 => sim._endStock,
            _ => sim._discharge,
        };
        return (uint)index < (uint)source.Length ? source[index] : 0d;
    }

    private static DynamicReport FinishSimulator(Simulator sim, TrafficStamp stamp, double elapsed, double setup) =>
        sim.Finish(stamp, elapsed, setup);
}
