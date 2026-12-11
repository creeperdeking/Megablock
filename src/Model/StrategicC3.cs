using System.Diagnostics;

namespace Megablock;

/// <summary>
/// Experimental OD delay estimator. It is not a physical loader: gate fits are local,
/// the replay can exceed those fits, and nothing here is road occupancy or a parked credit.
/// </summary>
public sealed class StrategicC3Options
{
    public double DemandScale { get; init; } = 1d;
    public int MaxPaths { get; init; } = 4;
    public int Passes { get; init; } = 3;
    public double BinSeconds { get; init; } = RoadFlow.BinSeconds;
    public double HorizonSeconds { get; init; } = 86400d;
    public double AbortSeconds { get; init; } = 120d;
    public long VisitLimit { get; init; } = 300_000_000L;
    public RateInterval[][]? SourceRates { get; init; }
    public double[]? SourceBacklog { get; init; }
}

public sealed class StrategicC3Result
{
    public string Status { get; set; } = "NOT_RUN";
    public string Reason { get; set; } = "";
    public int PassesRun { get; set; }
    public bool EarlyStop { get; set; }
    public bool SampledPaths { get; set; }
    public int ExactQueues { get; set; }
    public int SampledQueues { get; set; }
    public int PathCount { get; set; }
    public long GateVisits { get; set; }
    public long OfferSegments { get; set; }
    public double Offered { get; set; }
    public double Arrived { get; set; }
    public double Incomplete { get; set; }
    public double Unresolved { get; set; }
    public double Rejected { get; set; }
    public double Direct { get; set; }
    public double Reconciliation { get; set; }
    public double Exposure { get; set; }
    public double FreeFlowExposure { get; set; }
    public double Residual { get; set; }
    public double HistogramL1 { get; set; }
    public double ExposureChange { get; set; }
    public double OverflowSend { get; set; }
    public double OverflowSignal { get; set; }
    public double OverflowReceive { get; set; }
    public double MaxBinOverflow { get; set; }
    public bool SpillbackRisk { get; set; }
    public bool ClosedPassage { get; set; }
    public int ClosedKind { get; set; } = -1;
    public int ClosedId { get; set; } = -1;
    public int ClosedBin { get; set; } = -1;
    public double ClosedServed { get; set; }
    public bool NegativeDelay { get; set; }
    public bool ServiceInconsistent { get; set; }
    public double CompileSeconds { get; set; }
    public double FitSeconds { get; set; }
    public double ReplaySeconds { get; set; }
    public double TotalSeconds { get; set; }
    public int ActiveGates { get; set; }
    public int CurveMovements { get; set; }
    public double QueueArea { get; set; }
    public double MaxBacklog { get; set; }
    public double EarliestArrival { get; set; } = double.PositiveInfinity;
    public double LatestArrival { get; set; }
    public double[] LinkVolume { get; set; } = Array.Empty<double>();
    public double[] LinkPeak { get; set; } = Array.Empty<double>();
    public string[] Flags { get; set; } = Array.Empty<string>();
}

/// <summary>
/// Bounded strategic estimator. A fixed number of OD replays shift demand; gates are fitted locally.
/// </summary>
public static class StrategicC3
{
    public const string Role =
        "C3 is an estimator. Local fits respect declared capacities. The OD replay can disagree with those fits. It does not create physical occupancy, spillback, or parked credits.";

    public static StrategicC3Result Estimate(PhysicalRunInput input, StrategicC3Options? options = null) =>
        new Engine(input, options ?? new StrategicC3Options()).Run();

    /// <summary>Shift an arrival histogram into return credits. Mass past the last bin is unpaid carryover, not a wrap.</summary>
    public static double[] ShiftCredits(double[] arrivals, int delayBins)
    {
        var credits = new double[arrivals.Length];
        if (delayBins < 0)
            delayBins = 0;
        for (var bin = 0; bin < arrivals.Length; bin++)
        {
            var dest = bin + delayBins;
            if (dest < credits.Length)
                credits[dest] += arrivals[bin];
        }

        return credits;
    }

        private struct Seg
        {
            public double T0, T1, F0, Fa, S0, Sa, Cap;
        }

    private sealed class Map
    {
        public Seg[] Segs = Array.Empty<Seg>();
    }

        private struct Res
        {
            public byte Kind;
            public int Id;
            public int Group;
            public int[] Members;
            public double Rate;
        }

    private sealed class Gate
    {
        public int[] Moves = Array.Empty<int>();
        public Res[] Resources = Array.Empty<Res>();
    }

    private struct Path
    {
        public int Queue;
        public int[] Moves;
        public double[] After;
        public double Weight;
    }

    private readonly struct Piece
    {
        public readonly int Queue;
        public readonly double Start;
        public readonly double End;
        public readonly double Mass;
        public Piece(int queue, double start, double end, double mass)
        {
            Queue = queue;
            Start = start;
            End = end;
            Mass = mass;
        }
    }

    private sealed class Engine
    {
        private readonly PhysicalRunInput _input;
        private readonly StrategicC3Options _options;
        private readonly StrategicC3Result _result = new();
        private readonly double _horizon;
        private readonly double _h;
        private readonly int _bins;
        private readonly int _queues;
        private readonly int _slots;
        private readonly int _moves;
        private readonly Stopwatch _clock = new();
        private readonly Stopwatch _fit = new();
        private readonly Stopwatch _replay = new();
        private Gate[] _gates = Array.Empty<Gate>();
        private Path[] _paths = Array.Empty<Path>();
        private Piece[] _pieces = Array.Empty<Piece>();
        private double[] _hist = Array.Empty<double>();
        private double[] _next = Array.Empty<double>();
        private double[] _pass = Array.Empty<double>();
        private Map?[] _maps = Array.Empty<Map?>();
        private double _offeredComp;
        private double _arrivedComp;
        private double _exposureComp;
        private double[] _peak = Array.Empty<double>();
        private double[] _area = Array.Empty<double>();
        private bool _stop;
        private long _visits;
        private int _pathSteps;

        public Engine(PhysicalRunInput input, StrategicC3Options options)
        {
            _input = input;
            _options = options;
            _horizon = options.HorizonSeconds;
            _h = options.BinSeconds;
            _bins = _h > 0d ? (int)Math.Ceiling(_horizon / _h) : 0;
            _queues = input.Queues.Length;
            _slots = input.SlotCount;
            _moves = _queues + _slots;
        }

        public StrategicC3Result Run()
        {
            _clock.Start();
            if (_input.Failure != null)
                return Done("INPUT_REJECTED", _input.Failure);
            if (!(_horizon > 0d) || !(_h > 0d) || _options.MaxPaths < 1 || _options.Passes < 1)
                return Done("INPUT_REJECTED", "Horizon, bin width, path cap and passes must be positive.");
            if (!double.IsFinite(_options.DemandScale) || _options.DemandScale < 0d)
                return Done("INPUT_REJECTED", "The demand scale must be finite and nonnegative.");
            var compile = Stopwatch.StartNew();
            BuildGates();
            BuildPaths();
            BuildPieces();
            compile.Stop();
            _result.CompileSeconds = compile.Elapsed.TotalSeconds;
            _result.PathCount = _paths.Length;
            _result.OfferSegments = _pieces.Length;
            _hist = new double[_moves * _bins];
            _next = new double[_moves * _bins];
            _pass = new double[_moves * _bins];
            _maps = new Map?[_moves];
            _peak = new double[_moves];
            _area = new double[_moves];
            _result.LinkVolume = new double[_input.Demand.Graph.Links.Length];
            _result.LinkPeak = new double[_input.Demand.Graph.Links.Length];
            if (_stop)
                return Done(_result.Status, _result.Reason);
            Replay(identity: true, expose: false);
            _result.FreeFlowExposure = _result.Exposure;
            var freeArrived = _result.Arrived;
            _ = freeArrived;
            var previousExposure = _result.Exposure;
            var limit = Math.Min(4, _options.Passes);
            for (var pass = 1; pass <= limit && !_stop; pass++)
            {
                _fit.Start();
                Fit();
                _fit.Stop();
                if (_stop)
                    break;
                var before = Snapshot();
                Replay(identity: false, expose: true);
                _result.PassesRun = pass;
                _result.HistogramL1 = L1(before, _hist);
                _result.ExposureChange = previousExposure > 1e-9
                    ? Math.Abs(_result.Exposure - previousExposure) / previousExposure
                    : Math.Abs(_result.Exposure - previousExposure);
                previousExposure = _result.Exposure;
                Audit();
                if (_result.HistogramL1 < 0.02d && _result.ExposureChange < 0.02d && !_result.ServiceInconsistent && !_result.ClosedPassage)
                {
                    _result.EarlyStop = true;
                    break;
                }

                if (pass < limit)
                    (_hist, _next) = (_next, _hist);
            }

            if (_result.PassesRun == 0 && !_stop)
                _result.PassesRun = 0;
            FinishMass();
            if (_result.Status == "NOT_RUN")
                _result.Status = _stop ? _result.Status : "COMPLETED";
            if (_result.Status == "NOT_RUN")
                _result.Status = "COMPLETED";
            if ((_result.NegativeDelay || _result.ClosedPassage || _result.Residual > Tolerance(_result.Offered)) && _result.Status == "COMPLETED")
            {
                _result.Status = "HARD_GATE_FAILED";
                _result.Reason = "A delay, a closure, or the offered-mass identity failed.";
            }

            _result.GateVisits = _visits;
            _result.TotalSeconds = _clock.Elapsed.TotalSeconds;
            _result.FitSeconds = _fit.Elapsed.TotalSeconds;
            _result.ReplaySeconds = _replay.Elapsed.TotalSeconds;
            _result.Flags = Flags();
            return _result;
        }

        private double[] Snapshot()
        {
            var copy = new double[_hist.Length];
            Array.Copy(_hist, copy, _hist.Length);
            return copy;
        }

        private static double L1(double[] left, double[] right)
        {
            var diff = 0d;
            var scale = 0d;
            var n = Math.Min(left.Length, right.Length);
            for (var index = 0; index < n; index++)
            {
                diff += Math.Abs(left[index] - right[index]);
                scale += Math.Abs(left[index]);
            }

            return scale > 1e-9 ? diff / scale : diff;
        }

        private void FinishMass()
        {
            var residual = _result.Offered - (_result.Arrived + _result.Incomplete + _result.Unresolved) - _result.Reconciliation;
            // Unresolved is part of incomplete for the ledger, and also reported alone.
            residual = _result.Offered - (_result.Arrived + _result.Incomplete) - _result.Reconciliation;
            _result.Residual = Math.Abs(residual);
        }

        private double Tolerance(double offered) => Math.Max(1e-7, 1e-10 * Math.Abs(offered));

        private string[] Flags()
        {
            var list = new List<string> { "ESTIMATOR", "NO_SPILLBACK", "VIRTUAL_QUEUE", "EXOGENOUS_OFFERS" };
            if (_result.SampledPaths)
                list.Add("ROUTE_SAMPLING");
            if (_result.ServiceInconsistent)
                list.Add("SERVICE_INCONSISTENT_ESTIMATE");
            if (_result.SpillbackRisk)
                list.Add("SPILLBACK_RISK");
            if (_result.Unresolved > Math.Max(1e-6, 1e-4 * _result.Offered))
                list.Add("UNRESOLVED_AT_HORIZON");
            return list.ToArray();
        }

        private StrategicC3Result Done(string status, string reason)
        {
            _result.Status = status;
            _result.Reason = reason;
            _result.TotalSeconds = _clock.Elapsed.TotalSeconds;
            _result.Flags = Flags();
            return _result;
        }

        private void BuildGates()
        {
            var graph = _input.Demand.Graph;
            var nodes = graph.Nodes.Length;
            var members = new List<int>[nodes];
            for (var node = 0; node < nodes; node++)
                members[node] = new List<int>();
            for (var queue = 0; queue < _queues; queue++)
            {
                var link = _input.Queues[queue].Link;
                if ((uint)link >= (uint)graph.Links.Length)
                    continue;
                members[graph.Links[link].From].Add(queue);
            }

            for (var slot = 0; slot < _slots; slot++)
            {
                var link = _input.Commodities[slot].Link;
                if ((uint)link >= (uint)graph.Links.Length)
                    continue;
                members[graph.Links[link].To].Add(_queues + slot);
            }

            _gates = new Gate[nodes];
            var active = 0;
            for (var node = 0; node < nodes; node++)
            {
                if (members[node].Count == 0)
                {
                    _gates[node] = new Gate();
                    continue;
                }

                active++;
                var gate = new Gate { Moves = members[node].ToArray() };
                var resources = new List<Res>();
                var seenSend = new HashSet<int>();
                var seenRecv = new HashSet<int>();
                foreach (var move in gate.Moves)
                {
                    if (move < _queues)
                        seenRecv.Add(_input.Queues[move].Link);
                    else
                    {
                        var commodity = _input.Commodities[move - _queues];
                        seenSend.Add(commodity.Link);
                        if (commodity.Next >= 0)
                            seenRecv.Add(commodity.Next);
                    }
                }

                foreach (var link in seenSend.OrderBy(static id => id))
                {
                    var list = new List<int>();
                    for (var slot = 0; slot < _input.LinkCommodityCount[link]; slot++)
                        list.Add(_queues + _input.LinkCommodityStart[link] + slot);
                    resources.Add(new Res
                    {
                        Kind = 0,
                        Id = link,
                        Members = list.ToArray(),
                        Rate = graph.Links[link].CapacityPerHour / 3600d,
                    });
                    AddGroups(resources, link);
                }

                foreach (var link in seenRecv.OrderBy(static id => id))
                {
                    var list = new List<int>();
                    for (var queue = 0; queue < _queues; queue++)
                    {
                        if (_input.Queues[queue].Link == link)
                            list.Add(queue);
                    }

                    for (var slot = 0; slot < _slots; slot++)
                    {
                        if (_input.Commodities[slot].Next == link)
                            list.Add(_queues + slot);
                    }

                    resources.Add(new Res
                    {
                        Kind = 2,
                        Id = link,
                        Members = list.ToArray(),
                        Rate = graph.Links[link].CapacityPerHour / 3600d,
                    });
                }

                gate.Resources = resources.ToArray();
                _gates[node] = gate;
            }

            _result.ActiveGates = active;
        }

        private void AddGroups(List<Res> resources, int link)
        {
            if (_input.LeftGreen.Length == 0)
                return;
            for (var group = 1; group <= 2; group++)
            {
                var list = new List<int>();
                var start = _input.LinkCommodityStart[link];
                var count = _input.LinkCommodityCount[link];
                for (var local = 0; local < count; local++)
                {
                    if (_input.Commodities[start + local].SignalGroup == group)
                        list.Add(_queues + start + local);
                }

                if (list.Count == 0)
                    continue;
                resources.Add(new Res
                {
                    Kind = 1,
                    Id = link,
                    Group = group,
                    Members = list.ToArray(),
                    Rate = double.NaN,
                });
            }
        }

        private void BuildPaths()
        {
            var list = new List<Path>();
            var cap = _options.MaxPaths;
            for (var queue = 0; queue < _queues; queue++)
            {
                if ((queue & 255) == 0 && _clock.Elapsed.TotalSeconds > _options.AbortSeconds)
                {
                    _stop = true;
                    _result.Status = "ABORTED_TIME";
                    _result.Reason = "The estimator hit its research guard.";
                    break;
                }
                var found = new List<(int[] Moves, double[] After, double Weight)>();
                var overflow = false;
                WalkExact(queue, found, cap, ref overflow);
                if (!overflow && found.Count > 0 && found.Count <= cap)
                {
                    _result.ExactQueues++;
                    foreach (var path in found)
                        list.Add(new Path { Queue = queue, Moves = path.Moves, After = path.After, Weight = path.Weight });
                    continue;
                }

                _result.SampledQueues++;
                _result.SampledPaths = true;
                var merged = new Dictionary<string, (int[] Moves, double[] After, double Weight)>();
                var offset = Unit(queue);
                for (var draw = 0; draw < cap; draw++)
                {
                    var quantile = (draw + offset) / cap;
                    if (!WalkSample(queue, quantile, out var moves, out var after))
                        continue;
                    var key = string.Join(',', moves);
                    if (merged.TryGetValue(key, out var prior))
                        merged[key] = (prior.Moves, prior.After, prior.Weight + 1d / cap);
                    else
                        merged[key] = (moves, after, 1d / cap);
                }

                foreach (var path in merged.Values.OrderBy(static item => string.Join(',', item.Moves)))
                    list.Add(new Path { Queue = queue, Moves = path.Moves, After = path.After, Weight = path.Weight });
            }

            _paths = list.ToArray();
        }

        private void WalkExact(int queue, List<(int[] Moves, double[] After, double Weight)> found, int cap, ref bool overflow)
        {
            var model = _input.Queues[queue];
            if (model.TransitionCount <= 0)
                return;
            var moves = new List<int> { queue };
            var after = new List<double> { LinkTime(model.Link) };
            Branch(model.TransitionStart, model.TransitionCount, 1d, moves, after, found, cap, ref overflow, 0);
        }

        private void Branch(int start, int count, double weight, List<int> moves, List<double> after, List<(int[], double[], double)> found, int cap, ref bool overflow, int depth)
        {
            if (((++_pathSteps) & 8191) == 0 && _clock.Elapsed.TotalSeconds > _options.AbortSeconds)
            {
                _stop = true;
                overflow = true;
                _result.Status = "ABORTED_TIME";
                _result.Reason = "The estimator hit its research guard.";
                return;
            }

            if (overflow || depth > _input.LinkCount + 2)
            {
                overflow = true;
                return;
            }

            var sent = 0d;
            for (var index = 0; index < count; index++)
            {
                var transition = _input.Transitions[start + index];
                var probability = index == count - 1 ? Math.Max(0d, 1d - sent) : transition.Probability;
                if (index < count - 1)
                    sent += transition.Probability;
                if (probability <= 1e-15)
                    continue;
                var slot = transition.TargetSlot;
                if ((uint)slot >= (uint)_slots)
                {
                    overflow = true;
                    return;
                }

                var commodity = _input.Commodities[slot];
                moves.Add(_queues + slot);
                if (commodity.Next < 0)
                {
                    after.Add(0d);
                    if (found.Count >= cap)
                    {
                        overflow = true;
                        moves.RemoveAt(moves.Count - 1);
                        after.RemoveAt(after.Count - 1);
                        return;
                    }

                    found.Add((moves.ToArray(), after.ToArray(), weight * probability));
                    moves.RemoveAt(moves.Count - 1);
                    after.RemoveAt(after.Count - 1);
                    continue;
                }

                after.Add(LinkTime(commodity.Next));
                if (commodity.TransitionCount <= 0)
                {
                    overflow = true;
                    return;
                }

                Branch(commodity.TransitionStart, commodity.TransitionCount, weight * probability, moves, after, found, cap, ref overflow, depth + 1);
                moves.RemoveAt(moves.Count - 1);
                after.RemoveAt(after.Count - 1);
                if (overflow)
                    return;
            }
        }

        private bool WalkSample(int queue, double quantile, out int[] moves, out double[] after)
        {
            var model = _input.Queues[queue];
            var moveList = new List<int> { queue };
            var afterList = new List<double> { LinkTime(model.Link) };
            var start = model.TransitionStart;
            var count = model.TransitionCount;
            for (var depth = 0; depth <= _input.LinkCount + 2; depth++)
            {
                if (count <= 0 || !Pick(start, count, ref quantile, out var slot))
                {
                    moves = Array.Empty<int>();
                    after = Array.Empty<double>();
                    return false;
                }

                var commodity = _input.Commodities[slot];
                moveList.Add(_queues + slot);
                if (commodity.Next < 0)
                {
                    afterList.Add(0d);
                    moves = moveList.ToArray();
                    after = afterList.ToArray();
                    return true;
                }

                afterList.Add(LinkTime(commodity.Next));
                start = commodity.TransitionStart;
                count = commodity.TransitionCount;
            }

            moves = Array.Empty<int>();
            after = Array.Empty<double>();
            return false;
        }

        private bool Pick(int start, int count, ref double quantile, out int slot)
        {
            var sent = 0d;
            var mark = quantile;
            for (var index = 0; index < count; index++)
            {
                var transition = _input.Transitions[start + index];
                var probability = index == count - 1 ? Math.Max(0d, 1d - sent) : Math.Max(0d, transition.Probability);
                if (index < count - 1)
                    sent += Math.Max(0d, transition.Probability);
                if (probability <= 1e-15)
                    continue;
                if (mark <= probability || index == count - 1)
                {
                    quantile = probability > 0d ? mark / probability : 0d;
                    slot = transition.TargetSlot;
                    return (uint)slot < (uint)_slots;
                }

                mark -= probability;
            }

            slot = -1;
            return false;
        }

        private double LinkTime(int link)
        {
            if ((uint)link >= (uint)_input.Demand.Graph.Links.Length)
                return 0d;
            return Math.Max(0d, _input.Demand.Graph.Links[link].TimeSeconds);
        }

        private static double Unit(int key)
        {
            unchecked
            {
                var x = (uint)key * 16777619u ^ 2166136261u;
                x ^= x >> 13;
                x *= 1274126177u;
                return (x >> 8) * (1d / 16777216d) * 0.998d + 0.001d;
            }
        }

        private void BuildPieces()
        {
            var list = new List<Piece>();
            if (_options.SourceRates is { } rates)
            {
                for (var queue = 0; queue < Math.Min(_queues, rates.Length); queue++)
                {
                    foreach (var piece in rates[queue])
                    {
                        if (!(piece.End > piece.Start) || piece.Rate == 0d || piece.End <= 0d || piece.Start >= _horizon)
                            continue;
                        var start = Math.Max(0d, piece.Start);
                        var end = Math.Min(_horizon, piece.End);
                        list.Add(new Piece(queue, start, end, piece.Rate * (end - start) * _options.DemandScale));
                    }
                }
            }
            else
            {
                var bins = Math.Min(TrafficSettings.Steps, _input.QueueRates.Length);
                var opened = new int[_queues];
                Array.Fill(opened, -1);
                var current = new double[_queues];
                for (var bin = 0; bin <= bins; bin++)
                {
                    var time = Math.Min(_horizon, bin * RoadFlow.BinSeconds);
                    var next = new double[_queues];
                    if (bin < bins && time < _horizon)
                    {
                        foreach (var (queue, rate) in _input.QueueRates[bin])
                        {
                            if ((uint)queue < (uint)_queues && rate > 0d)
                                next[queue] += rate * _options.DemandScale;
                        }
                    }

                    for (var queue = 0; queue < _queues; queue++)
                    {
                        if (Math.Abs(next[queue] - current[queue]) <= 1e-12)
                            continue;
                        if (current[queue] > 0d && opened[queue] >= 0 && time > opened[queue] * RoadFlow.BinSeconds)
                            list.Add(new Piece(queue, opened[queue] * RoadFlow.BinSeconds, time, current[queue] * (time - opened[queue] * RoadFlow.BinSeconds)));
                        current[queue] = next[queue];
                        opened[queue] = next[queue] > 0d ? bin : -1;
                    }
                }
            }

            var directBins = Math.Min(TrafficSettings.Steps, _input.DirectRates.Length);
            for (var bin = 0; bin < directBins; bin++)
            {
                var time = bin * RoadFlow.BinSeconds;
                if (time >= _horizon)
                    break;
                var width = Math.Min(RoadFlow.BinSeconds, _horizon - time);
                foreach (var item in _input.DirectRates[bin])
                {
                    if (item.PerSecond <= 0d)
                        continue;
                    var mass = item.PerSecond * width * _options.DemandScale;
                    Add(_result, mass, arrived: true);
                    _result.Direct += mass;
                }
            }

            _pieces = list.ToArray();
        }

        private void Add(StrategicC3Result result, double mass, bool arrived)
        {
            result.Offered = Accumulate(result.Offered, ref _offeredComp, mass);
            if (arrived)
                result.Arrived = Accumulate(result.Arrived, ref _arrivedComp, mass);
        }

        private void Replay(bool identity, bool expose)
        {
            _replay.Start();
            Array.Clear(_next);
            Array.Clear(_pass);
            Array.Clear(_result.LinkVolume);
            _result.Arrived = _result.Direct;
            _result.Incomplete = 0d;
            _result.Unresolved = 0d;
            _result.Exposure = 0d;
            _result.Offered = _result.Direct;
            _result.EarliestArrival = double.PositiveInfinity;
            _result.LatestArrival = 0d;
            _arrivedComp = 0d;
            _offeredComp = 0d;
            _exposureComp = 0d;
            var covered = new bool[_queues];
            foreach (var path in _paths)
            {
                if (_stop)
                    break;
                foreach (var piece in _pieces)
                {
                    if (piece.Queue != path.Queue || piece.Mass <= 0d)
                        continue;
                    covered[path.Queue] = true;
                    var mass = piece.Mass * path.Weight;
                    Play(path, piece.Start, piece.End, mass, identity);
                }
            }

            for (var queue = 0; queue < _queues; queue++)
            {
                if (covered[queue])
                    continue;
                var mass = QueueMass(queue);
                if (mass > 0d)
                    _result.Rejected += mass;
            }

            _result.Incomplete += _result.Unresolved;
            _replay.Stop();
            if (!identity)
                Array.Copy(_next, _hist, _next.Length);
            else
                Array.Copy(_next, _hist, _next.Length);
            _ = expose;
        }

        private double QueueMass(int queue)
        {
            var mass = 0d;
            foreach (var piece in _pieces)
            {
                if (piece.Queue == queue)
                    mass += piece.Mass;
            }

            return mass;
        }

        private void Play(Path path, double start, double end, double mass, bool identity)
        {
            _result.Offered = Accumulate(_result.Offered, ref _offeredComp, mass);
            Advance(path, 0, start, end, start, end, mass, identity);
        }

        private void Advance(Path path, int step, double d0, double d1, double x0, double x1, double mass, bool identity)
        {
            if (mass <= 1e-15)
                return;
            if (!(x1 > x0))
                x1 = x0 + 1e-6;
            if (step >= path.Moves.Length)
            {
                Arrive(d0, d1, x0, x1, mass);
                return;
            }

            _visits++;
            if ((_visits & 65535) == 0 && (_clock.Elapsed.TotalSeconds > _options.AbortSeconds || _visits > _options.VisitLimit))
            {
                _stop = true;
                _result.Status = _visits > _options.VisitLimit ? "ABORTED_VISITS" : "ABORTED_TIME";
                _result.Reason = "The estimator hit its research guard.";
                Hold(d0, d1, mass, unresolved: true);
                return;
            }

            var move = path.Moves[step];
            Deposit(_next, move, x0, x1, mass, volume: true);
            var after = path.After[step];
            if (identity || _maps[move] == null)
            {
                Advance(path, step + 1, d0, d1, x0 + after, x1 + after, mass, identity);
                return;
            }

            var span = x1 - x0;
            var depart = d1 - d0;
            var cuts = Cuts(move, x0, x1);
            for (var index = 0; index < cuts.Length - 1; index++)
            {
                var left = cuts[index];
                var right = cuts[index + 1];
                if (!(right > left))
                    continue;
                var share = mass * (right - left) / span;
                var du = d0 + depart * (left - x0) / span;
                var dv = d0 + depart * (right - x0) / span;
                double p0, p1;
                var seg = SegmentAt(move, left);
                    if (seg.Fa <= 1e-8)
                    {
                        var elapsed = Math.Max(0d, left - seg.T0);
                        var backlog = Math.Max(0d, seg.F0 + seg.Fa * elapsed - (seg.S0 + seg.Sa * elapsed));
                        var rate = seg.Cap;
                        if (rate <= 1e-12)
                        {
                            Hold(du, dv, share, unresolved: true);
                            continue;
                        }

                        if (backlog <= 1e-8)
                        {
                            p0 = left;
                            p1 = right;
                        }
                        else
                        {
                            p0 = left + backlog / rate;
                            p1 = p0 + share / rate;
                        }
                    }
                else
                {
                    p0 = Pass(move, left);
                    p1 = Pass(move, Math.Max(left, right - 1e-9));
                }

                if (double.IsPositiveInfinity(p0) || double.IsPositiveInfinity(p1))
                {
                    Hold(du, dv, share, unresolved: true);
                    continue;
                }

                if (p0 + 1e-6 < left || p1 + 1e-6 < p0)
                    _result.NegativeDelay = true;
                DepositOpen(move, p0, p1, share);
                Advance(path, step + 1, du, dv, p0 + after, p1 + after, share, identity);
            }
        }

        private void DepositOpen(int move, double p0, double p1, double share)
        {
            var map = _maps[move];
            if (map == null || !(p1 > p0))
            {
                Deposit(_pass, move, p0, Math.Max(p1, p0 + 1e-6), share, volume: false);
                return;
            }

            var open = 0d;
            foreach (var seg in map.Segs)
            {
                if (seg.Cap <= 1e-9 || seg.T1 <= p0 || seg.T0 >= p1)
                    continue;
                open += Math.Max(0d, Math.Min(p1, seg.T1) - Math.Max(p0, seg.T0));
            }

            if (open <= 1e-12)
                return;
            foreach (var seg in map.Segs)
            {
                if (seg.Cap <= 1e-9 || seg.T1 <= p0 || seg.T0 >= p1)
                    continue;
                var lo = Math.Max(p0, seg.T0);
                var hi = Math.Min(p1, seg.T1);
                if (hi > lo)
                    Deposit(_pass, move, lo, hi, share * (hi - lo) / open, volume: false);
            }
        }

        private double[] Cuts(int move, double x0, double x1)
        {
            var map = _maps[move];
            if (map == null || map.Segs.Length == 0)
                return new[] { x0, x1 };
            var count = 2;
            foreach (var seg in map.Segs)
            {
                if (seg.T0 > x0 && seg.T0 < x1)
                    count++;
                if (seg.T1 > x0 && seg.T1 < x1)
                    count++;
            }

            var cuts = new double[count];
            var cursor = 0;
            cuts[cursor++] = x0;
            foreach (var seg in map.Segs)
            {
                if (seg.T0 > x0 && seg.T0 < x1)
                    cuts[cursor++] = seg.T0;
                if (seg.T1 > x0 && seg.T1 < x1)
                    cuts[cursor++] = seg.T1;
            }

            cuts[cursor++] = x1;
            Array.Sort(cuts, 0, cursor);
            var write = 1;
            for (var index = 1; index < cursor; index++)
            {
                if (cuts[index] - cuts[write - 1] > 1e-9)
                    cuts[write++] = cuts[index];
            }

            if (write == cuts.Length)
                return cuts;
            var trimmed = new double[write];
            Array.Copy(cuts, trimmed, write);
            return trimmed;
        }

        private void Hold(double start, double end, double mass, bool unresolved)
        {
            if (mass <= 0d)
                return;
            if (unresolved)
                _result.Unresolved += mass;
            else
                _result.Incomplete += mass;
            _result.Exposure = Accumulate(_result.Exposure, ref _exposureComp, Wait(start, end, _horizon, _horizon, mass, true));
        }

        private void Arrive(double start, double end, double a0, double a1, double mass)
        {
            if (a0 > a1)
                (a0, a1) = (a1, a0);
            if (a1 <= _horizon)
            {
                _result.Arrived = Accumulate(_result.Arrived, ref _arrivedComp, mass);
                _result.Exposure = Accumulate(_result.Exposure, ref _exposureComp, Wait(start, end, a0, a1, mass, false));
                if (a0 < _result.EarliestArrival)
                    _result.EarliestArrival = a0;
                if (a1 > _result.LatestArrival)
                    _result.LatestArrival = a1;
                return;
            }

            if (a0 >= _horizon)
            {
                _result.Incomplete += mass;
                _result.Exposure = Accumulate(_result.Exposure, ref _exposureComp, Wait(start, end, _horizon, _horizon, mass, true));
                return;
            }

            var span = a1 - a0;
            var fraction = span > 0d ? Math.Clamp((_horizon - a0) / span, 0d, 1d) : 0d;
            _result.Arrived = Accumulate(_result.Arrived, ref _arrivedComp, mass * fraction);
            _result.Incomplete += mass * (1d - fraction);
            _result.Exposure = Accumulate(_result.Exposure, ref _exposureComp, Wait(start, end, a0, _horizon, mass * fraction, false));
            _result.Exposure = Accumulate(_result.Exposure, ref _exposureComp, Wait(start + (end - start) * fraction, end, _horizon, _horizon, mass * (1d - fraction), true));
        }

        private static double Wait(double d0, double d1, double a0, double a1, double mass, bool censored)
        {
            if (mass <= 0d || !(d1 > d0))
                return 0d;
            var lo = d0;
            var hi = censored ? Math.Min(d1, a0) : d1;
            if (!(hi > lo))
                return 0d;
            var span = d1 - d0;
            var density = mass / span;
            if (censored)
                return density * ((a0 - lo) + (a0 - hi)) * 0.5d * (hi - lo);
            var slope = (a1 - a0) / span;
            var s0 = lo - d0;
            var s1 = hi - d0;
            var integral = (a0 - d0) * (s1 - s0) + 0.5d * (slope - 1d) * (s1 * s1 - s0 * s0);
            return density * integral;
        }

        private void Deposit(double[] hist, int move, double start, double end, double mass, bool volume)
        {
            if (mass <= 0d || !(end > start) || (uint)move >= (uint)_moves)
                return;
            if (end < start)
                (start, end) = (end, start);
            var lo = Math.Max(start, 0d);
            var hi = Math.Min(end, _horizon);
            if (!(hi > lo))
                return;
            var portion = mass * (hi - lo) / (end - start);
            var density = portion / (hi - lo);
            var b0 = (int)(lo / _h);
            var b1 = (int)((hi - 1e-12) / _h);
            if (b0 < 0)
                b0 = 0;
            if (b1 >= _bins)
                b1 = _bins - 1;
            if (b0 >= _bins)
                return;
            if (volume && move >= _queues)
            {
                var link = _input.Commodities[move - _queues].Link;
                if ((uint)link < (uint)_result.LinkVolume.Length)
                    _result.LinkVolume[link] += portion;
            }

            if (b0 >= b1)
            {
                hist[move * _bins + b0] += portion;
                return;
            }

            var sent = 0d;
            for (var bin = b0; bin < b1; bin++)
            {
                var left = Math.Max(lo, bin * _h);
                var right = Math.Min(hi, (bin + 1d) * _h);
                var bit = density * Math.Max(0d, right - left);
                hist[move * _bins + bin] += bit;
                sent += bit;
            }

            var rest = portion - sent;
            if (rest > 0d)
                hist[move * _bins + b1] += rest;
        }

        private Seg SegmentAt(int move, double time)
        {
            var map = _maps[move];
            if (map == null || map.Segs.Length == 0)
                return new Seg { T0 = 0d, T1 = _horizon, Fa = 1d, Sa = 1d };
            var segs = map.Segs;
            var index = 0;
            while (index < segs.Length - 1 && segs[index].T1 < time - 1e-12)
                index++;
            return segs[index];
        }

        private double Pass(int move, double time)
        {
            var map = _maps[move];
            if (map == null)
                return time;
            if (time < 0d)
                time = 0d;
            var segs = map.Segs;
            var index = 0;
            while (index < segs.Length && segs[index].T1 < time - 1e-12)
                index++;
            if (index >= segs.Length)
                return double.PositiveInfinity;
            if (time < segs[index].T0)
                time = segs[index].T0;
            var rank = segs[index].F0 + segs[index].Fa * (time - segs[index].T0);
            for (var cursor = index; cursor < segs.Length; cursor++)
            {
                var seg = segs[cursor];
                var s1 = seg.S0 + seg.Sa * (seg.T1 - seg.T0);
                if (s1 + 1e-9 < rank)
                    continue;
                if (seg.Sa <= 1e-15)
                    return seg.S0 + 1e-9 >= rank ? Math.Max(time, seg.T0) : double.PositiveInfinity;
                var at = seg.T0 + (rank - seg.S0) / seg.Sa;
                if (at < seg.T0)
                    at = seg.T0;
                if (at > seg.T1)
                    at = seg.T1;
                var passed = Math.Max(time, at);
                if (passed + 1e-7 < time)
                    _result.NegativeDelay = true;
                return passed;
            }

            return double.PositiveInfinity;
        }

        private void Fit()
        {
            Array.Fill(_maps, null);
            Array.Clear(_area);
            Array.Clear(_peak);
            _result.MaxBacklog = 0d;
            _result.SpillbackRisk = false;
            var curves = 0;
            var backlog = new double[_moves];
            if (_options.SourceBacklog != null)
            {
                for (var queue = 0; queue < Math.Min(_queues, _options.SourceBacklog.Length); queue++)
                    backlog[queue] = Math.Max(0d, _options.SourceBacklog[queue]);
            }

            var request = new double[64];
            for (var node = 0; node < _gates.Length; node++)
            {
                var gate = _gates[node];
                if (gate.Moves.Length == 0)
                    continue;
                if (request.Length < gate.Moves.Length)
                    request = new double[gate.Moves.Length];
                var built = new List<Seg>?[_moves];
                for (var bin = 0; bin < _bins && !_stop; bin++)
                {
                    if ((bin & 3) == 0 && _clock.Elapsed.TotalSeconds > _options.AbortSeconds)
                    {
                        _stop = true;
                        _result.Status = "ABORTED_TIME";
                        _result.Reason = "The estimator hit its research guard.";
                        break;
                    }
                    var t0 = bin * _h;
                    var t1 = Math.Min(_horizon, t0 + _h);
                    var dur = t1 - t0;
                    if (dur <= 1e-12)
                        break;
                    for (var local = 0; local < gate.Moves.Length; local++)
                    {
                        var move = gate.Moves[local];
                        request[local] = backlog[move] + _hist[move * _bins + bin];
                    }

                    Scale(gate, request, t0, dur);
                    for (var local = 0; local < gate.Moves.Length; local++)
                    {
                        var move = gate.Moves[local];
                        var arrival = Math.Max(0d, _hist[move * _bins + bin]);
                        var stock = Math.Max(0d, backlog[move]);
                        var available = stock + arrival;
                        var grant = request[local] <= 0d ? 0d : Math.Min(request[local], available);
                        var isolated = Isolated(gate, move, backlog, bin);
                        var cap = Tight(gate, move, t0);
                        var rate = isolated ? cap : grant / dur;
                        if (isolated)
                            grant = Math.Min(available, Math.Max(0d, cap) * dur);
                        if (cap <= 1e-12)
                            grant = 0d;
                        var next = stock + arrival - grant;
                        if (next < -1e-7)
                            _result.Reconciliation += -next;
                        if (next < 0d)
                            next = 0d;
                        NoteStock(move, stock, next, arrival / dur, isolated ? cap : double.NaN, dur);
                        Append(built, move, t0, t1, stock, arrival, grant, dur, isolated, cap);
                        backlog[move] = next;
                    }
                }

                for (var local = 0; local < gate.Moves.Length; local++)
                {
                    var move = gate.Moves[local];
                    var segs = built[move];
                    if (segs == null || segs.Count == 0 || Identity(segs))
                        continue;
                    _maps[move] = new Map { Segs = segs.ToArray() };
                    curves++;
                }
            }

            _result.CurveMovements = curves;
            FlagStorage();
        }

        private void NoteStock(int move, double stock, double next, double arrivalRate, double capRate, double dur)
        {
            var kink = false;
            var clear = dur;
            if (!double.IsNaN(capRate) && !double.IsPositiveInfinity(capRate) && stock > 1e-10 && arrivalRate < capRate)
            {
                clear = stock / (capRate - arrivalRate);
                kink = clear < dur;
            }

            if (kink)
                _area[move] += 0.5d * stock * clear;
            else
                _area[move] += 0.5d * (stock + next) * dur;
            var peak = kink ? stock : Math.Max(stock, next);
            if (peak > _peak[move])
                _peak[move] = peak;
            if (peak > _result.MaxBacklog)
                _result.MaxBacklog = peak;
        }

        private void FlagStorage()
        {
            var graph = _input.Demand.Graph;
            var load = new double[graph.Links.Length];
            for (var queue = 0; queue < _queues; queue++)
            {
                var link = _input.Queues[queue].Link;
                if ((uint)link < (uint)load.Length)
                    load[link] += _peak[queue];
            }

            for (var slot = 0; slot < _slots; slot++)
            {
                var link = _input.Commodities[slot].Link;
                if ((uint)link < (uint)load.Length)
                    load[link] += _peak[_queues + slot];
            }

            var queueArea = 0d;
            for (var move = 0; move < _moves; move++)
                queueArea += _area[move];
            _result.QueueArea = queueArea;
            _result.LinkPeak = load;
            for (var link = 0; link < load.Length; link++)
            {
                var storage = Math.Max(0d, graph.Links[link].LengthMeters) * IntersectionModel.ThroughLanes * RoadFlow.JamDensityPerLane;
                if (storage > 0d && load[link] >= 0.8d * storage)
                    _result.SpillbackRisk = true;
            }
        }

        private static bool Identity(List<Seg> segs)
        {
            foreach (var seg in segs)
            {
                if (Math.Abs(seg.Fa - seg.Sa) > 1e-8)
                    return false;
                if (Math.Abs(seg.F0 - seg.S0) > 1e-8)
                    return false;
            }

            return true;
        }

        private void Append(List<Seg>?[] built, int move, double t0, double t1, double stock, double arrival, double grant, double dur, bool isolated, double cap)
        {
            built[move] ??= new List<Seg>();
            var list = built[move]!;
            var f0 = Cumulative(list, service: false);
            var s0 = Cumulative(list, service: true);
            var a = arrival / dur;
            var stored = double.IsPositiveInfinity(cap) ? 1e9 : Math.Max(0d, cap);
            if (!isolated)
            {
                list.Add(new Seg { T0 = t0, T1 = t1, F0 = f0, Fa = a, S0 = s0, Sa = grant / dur, Cap = stored });
                return;
            }

            var c = Math.Max(0d, cap);
            if (double.IsPositiveInfinity(c))
                c = a;
            if (stock <= 1e-10 && a <= c + 1e-10)
            {
                list.Add(new Seg { T0 = t0, T1 = t1, F0 = f0, Fa = a, S0 = s0, Sa = a, Cap = stored });
                return;
            }

            if (a < c && stock > 0d)
            {
                var clear = stock / (c - a);
                if (clear < dur)
                {
                    list.Add(new Seg { T0 = t0, T1 = t0 + clear, F0 = f0, Fa = a, S0 = s0, Sa = c, Cap = stored });
                    var f1 = f0 + a * clear;
                    var s1 = s0 + c * clear;
                    list.Add(new Seg { T0 = t0 + clear, T1 = t1, F0 = f1, Fa = a, S0 = s1, Sa = a, Cap = stored });
                    return;
                }
            }

            list.Add(new Seg { T0 = t0, T1 = t1, F0 = f0, Fa = a, S0 = s0, Sa = c, Cap = stored });
            _ = grant;
        }

        private static double Cumulative(List<Seg> list, bool service)
        {
            if (list.Count == 0)
                return 0d;
            var last = list[^1];
            var span = last.T1 - last.T0;
            return service ? last.S0 + last.Sa * span : last.F0 + last.Fa * span;
        }

        private bool Isolated(Gate gate, int move, double[] backlog, int bin)
        {
            foreach (var resource in gate.Resources)
            {
                var uses = false;
                var active = 0;
                foreach (var member in resource.Members)
                {
                    if (member == move)
                        uses = true;
                    if (backlog[member] + _hist[member * _bins + bin] > 1e-9)
                        active++;
                }

                if (uses && active > 1)
                    return false;
            }

            return true;
        }

        private double Tight(Gate gate, int move, double time)
        {
            var rate = double.PositiveInfinity;
            foreach (var resource in gate.Resources)
            {
                var uses = false;
                foreach (var member in resource.Members)
                {
                    if (member == move)
                        uses = true;
                }

                if (!uses)
                    continue;
                var value = ResourceRate(resource, time);
                if (value < rate)
                    rate = value;
            }

            return rate;
        }

        private void Scale(Gate gate, double[] request, double time, double dur)
        {
            foreach (var resource in gate.Resources)
            {
                var budget = ResourceRate(resource, time) * dur;
                if (double.IsPositiveInfinity(budget))
                    continue;
                var sum = 0d;
                foreach (var member in resource.Members)
                    sum += RequestOf(gate, request, member);
                if (sum > budget && sum > 0d)
                {
                    var scale = Math.Max(0d, budget) / sum;
                    foreach (var member in resource.Members)
                    {
                        var local = IndexOf(gate, member);
                        if (local >= 0)
                            request[local] *= scale;
                    }
                }
            }
        }

        private static double RequestOf(Gate gate, double[] request, int move)
        {
            var local = IndexOf(gate, move);
            return local >= 0 ? request[local] : 0d;
        }

        private static int IndexOf(Gate gate, int move)
        {
            for (var index = 0; index < gate.Moves.Length; index++)
            {
                if (gate.Moves[index] == move)
                    return index;
            }

            return -1;
        }

        private double ResourceRate(Res resource, double time)
        {
            if (resource.Kind != 1)
                return resource.Rate;
            var link = resource.Id;
            var group = resource.Group;
            // Id was link*2+group with group 1 or 2, so id%2==0 means group 2.
            var bin = (int)(time / RoadFlow.BinSeconds);
            if (bin < 0)
                bin = 0;
            if (bin >= _input.LeftGreen.Length)
                bin = _input.LeftGreen.Length - 1;
            if (bin < 0 || (uint)link >= (uint)_input.LeftGreen[bin].Length)
                return 0d;
            var green = group == 1 ? _input.LeftGreen[bin][link] : _input.ThroughGreen[bin][link];
            var lanes = group == 1 ? IntersectionModel.LeftTurnLanes : IntersectionModel.ThroughLanes;
            return Math.Max(0d, green) * lanes * IntersectionModel.SaturationFlowPerLane / 3600d;
        }

        private void Audit()
        {
            _result.OverflowSend = 0d;
            _result.OverflowSignal = 0d;
            _result.OverflowReceive = 0d;
            _result.MaxBinOverflow = 0d;
            _result.ClosedPassage = false;
            foreach (var gate in _gates)
            {
                foreach (var resource in gate.Resources)
                {
                    for (var bin = 0; bin < _bins; bin++)
                    {
                        var time = bin * _h;
                        var dur = Math.Min(_h, _horizon - time);
                        if (dur <= 0d)
                            break;
                        var budget = ResourceRate(resource, time) * dur;
                        var served = 0d;
                        foreach (var member in resource.Members)
                        {
                            if ((uint)member < (uint)_moves)
                                served += _pass[member * _bins + bin];
                        }

                        var excess = served - budget;
                        if (budget <= 1e-9 && served > 1e-6 && !_result.ClosedPassage)
                        {
                            _result.ClosedPassage = true;
                            _result.ClosedKind = resource.Kind;
                            _result.ClosedId = resource.Id;
                            _result.ClosedBin = bin;
                            _result.ClosedServed = served;
                        }
                        if (excess > 1e-6)
                        {
                            if (resource.Kind == 0)
                                _result.OverflowSend += excess;
                            else if (resource.Kind == 1)
                                _result.OverflowSignal += excess;
                            else
                                _result.OverflowReceive += excess;
                            var share = budget > 1e-6 ? excess / budget : 1d;
                            if (share > _result.MaxBinOverflow)
                                _result.MaxBinOverflow = share;
                        }
                    }
                }
            }

            var passage = _result.Arrived + _result.Incomplete;
            var overflow = _result.OverflowSend + _result.OverflowSignal + _result.OverflowReceive;
            if (passage > 1e-6 && overflow > 0.01d * passage)
                _result.ServiceInconsistent = true;
            if (_result.MaxBinOverflow > 0.10d && _result.OverflowSend + _result.OverflowSignal + _result.OverflowReceive > 1e-4)
                _result.ServiceInconsistent = true;
        }
    }

    private static double Accumulate(double sum, ref double compensation, double mass)
    {
        var adjusted = mass - compensation;
        var total = sum + adjusted;
        compensation = (total - sum) - adjusted;
        return total;
    }
}
