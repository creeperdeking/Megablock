using System.Diagnostics;

namespace Megablock;

public enum ScalarNodeKind : byte
{
    Source = 0,
    Sink = 1,
    Connector = 2,
}

/// <summary>One boundary of a scalar corridor. A connector has no storage of its own.</summary>
public readonly struct ScalarNode
{
    public ScalarNodeKind Kind { get; init; }
    public int Upstream { get; init; }
    public int Downstream { get; init; }

    public static ScalarNode Source(int link) => new() { Kind = ScalarNodeKind.Source, Upstream = -1, Downstream = link };
    public static ScalarNode Sink(int link) => new() { Kind = ScalarNodeKind.Sink, Upstream = link, Downstream = -1 };
    public static ScalarNode Connector(int upstream, int downstream) => new() { Kind = ScalarNodeKind.Connector, Upstream = upstream, Downstream = downstream };
}

/// <summary>A constant vehicle rate on a half-open time interval, in veh/s.</summary>
public readonly struct RatePiece
{
    public double StartSeconds { get; init; }
    public double EndSeconds { get; init; }
    public double VehiclesPerSecond { get; init; }
}

/// <summary>One empty-start scalar run. Demand is fixture rates, not a city schedule.</summary>
public sealed class ScalarLtmScenario
{
    public LinkDiagram[] Links { get; init; } = Array.Empty<LinkDiagram>();
    public ScalarNode[] Nodes { get; init; } = Array.Empty<ScalarNode>();
    public RatePiece[][] Offers { get; init; } = Array.Empty<RatePiece[]>();
    public RatePiece[][] Service { get; init; } = Array.Empty<RatePiece[]>();
    public double RequestedStepSeconds { get; init; } = 5d;
    public double HorizonSeconds { get; init; }
    public bool Ring { get; init; } = true;
    public bool ReverseOrder { get; init; }
    public bool Trace { get; init; }
    public bool Invariants { get; init; } = true;
}

public readonly struct ScalarLinkResult
{
    public double Admitted { get; init; }
    public double Discharged { get; init; }
    public double Inventory { get; init; }
    public double VehicleSeconds { get; init; }
    public double MaxInventory { get; init; }
    public double SendingSum { get; init; }
    public double ReceivingSum { get; init; }
    public int CapacitySendingSteps { get; init; }
    public int CapacityReceivingSteps { get; init; }
    public int HistoryEntries { get; init; }
    public double Storage { get; init; }

    public double MeanOccupancy(double horizonSeconds) =>
        Storage > 0d && horizonSeconds > 0d ? VehicleSeconds / (horizonSeconds * Storage) : 0d;
}

public sealed class ScalarLtmReport
{
    public TrafficTimeAccounting Time { get; init; } = null!;
    public string? Failure { get; init; }
    public int GuardHits { get; init; }
    public double Offered { get; init; }
    public double Admitted { get; init; }
    public double Completed { get; init; }
    public double Queued { get; init; }
    public double Road { get; init; }
    public double Residual { get; init; }
    public double RoadVehicleSeconds { get; init; }
    public double QueueVehicleSeconds { get; init; }
    public double PeakQueue { get; init; }
    public double StepSeconds { get; init; }
    public int Steps { get; init; }
    public int StepsPerBin { get; init; }
    public double RequestedStepSeconds { get; init; }
    public double ShortestSeconds { get; init; }
    public int ShortestLink { get; init; }
    public long HistoryEntries { get; init; }
    public long HistoryBytes { get; init; }
    public double SetupSeconds { get; init; }
    public double PhysicsSeconds { get; init; }
    public double BudgetSeconds { get; init; }
    public double GrantSeconds { get; init; }
    public double CommitSeconds { get; init; }
    public ScalarLinkResult[] Links { get; init; } = Array.Empty<ScalarLinkResult>();
    public double[] SourceQueue { get; init; } = Array.Empty<double>();
    public double[] BinAdmitted { get; init; } = Array.Empty<double>();
    public double[] BinDischarged { get; init; } = Array.Empty<double>();
    public double[] BinRoadSeconds { get; init; } = Array.Empty<double>();
    public double[] BinQueueSeconds { get; init; } = Array.Empty<double>();
    public double[] BinEndRoad { get; init; } = Array.Empty<double>();
    public double[] BinEndQueue { get; init; } = Array.Empty<double>();
    public double[] TraceUpstream { get; init; } = Array.Empty<double>();
    public double[] TraceDownstream { get; init; } = Array.Empty<double>();
    public double[] TraceSending { get; init; } = Array.Empty<double>();
    public double[] TraceReceiving { get; init; } = Array.Empty<double>();
    public double[] TraceAdmitted { get; init; } = Array.Empty<double>();
    public double[] TraceDischarged { get; init; } = Array.Empty<double>();
    public double[] TraceQueue { get; init; } = Array.Empty<double>();
    public double[] TraceCompleted { get; init; } = Array.Empty<double>();
}

/// <summary>
/// Scalar link-transmission runner for one-in/one-out corridors. Budgets are frozen
/// before any cumulative count for the step is written.
/// </summary>
public sealed class ScalarLtmEngine
{
    private readonly LinkDiagram[] _links;
    private readonly ScalarNode[] _nodes;
    private readonly int[] _order;
    private readonly RatePiece[][] _offers;
    private readonly RatePiece[][] _service;
    private readonly int[] _sourceOrdinal;
    private readonly int[] _sourceNode;
    private readonly int[] _sourceLink;
    private readonly double[] _nowA;
    private readonly double[] _nowB;
    private readonly double[] _queue;
    private readonly (long Skip, double Fraction)[] _delayForward;
    private readonly (long Skip, double Fraction)[] _delayBackward;
    private readonly double[] _capacityDt;
    private readonly double[] _storage;
    private readonly int[] _historyOffset;
    private readonly int[] _historyLength;
    private readonly double[] _upstream;
    private readonly double[] _downstream;
    private readonly long[] _historyTag;
    private readonly double[] _sending;
    private readonly double[] _receiving;
    private readonly double[] _admitted;
    private readonly double[] _discharged;
    private readonly double[] _admittedDelayed;
    private readonly double[] _dischargedDelayed;
    private readonly double[] _linkSeconds;
    private readonly double[] _maxInventory;
    private readonly double[] _sendingSum;
    private readonly double[] _receivingSum;
    private readonly int[] _capacitySending;
    private readonly int[] _capacityReceiving;
    private readonly bool _trace;
    private readonly bool _invariants;
    private readonly double _dt;
    private readonly int _steps;
    private readonly int _stepsPerBin;
    private readonly int _bins;
    private readonly TimeGrid _grid;
    private double[] _traceUpstream = Array.Empty<double>();
    private double[] _traceDownstream = Array.Empty<double>();
    private double[] _traceSending = Array.Empty<double>();
    private double[] _traceReceiving = Array.Empty<double>();
    private double[] _traceAdmitted = Array.Empty<double>();
    private double[] _traceDischarged = Array.Empty<double>();
    private double[] _traceQueue = Array.Empty<double>();
    private double[] _traceCompleted = Array.Empty<double>();

    private ScalarLtmEngine(ScalarLtmScenario scenario, TimeGrid grid, int steps, long setupStart)
    {
        _links = scenario.Links;
        _nodes = scenario.Nodes;
        _offers = scenario.Offers;
        _service = scenario.Service;
        _grid = grid;
        _dt = grid.StepSeconds;
        _steps = steps;
        _stepsPerBin = grid.StepsPerBin;
        _bins = 1 + (steps - 1) / _stepsPerBin;
        _trace = scenario.Trace;
        _invariants = scenario.Invariants;

        var count = _links.Length;
        _delayForward = new (long, double)[count];
        _delayBackward = new (long, double)[count];
        _capacityDt = new double[count];
        _storage = new double[count];
        _historyOffset = new int[count];
        _historyLength = new int[count];
        _sending = new double[count];
        _receiving = new double[count];
        _admitted = new double[count];
        _discharged = new double[count];
        _admittedDelayed = new double[count];
        _dischargedDelayed = new double[count];
        _linkSeconds = new double[count];
        _maxInventory = new double[count];
        _sendingSum = new double[count];
        _receivingSum = new double[count];
        _capacitySending = new int[count];
        _capacityReceiving = new int[count];

        var entries = 0;
        for (var link = 0; link < count; link++)
        {
            var diagram = _links[link];
            var length = scenario.Ring
                ? CumulativeHistory.RingLength(diagram.ForwardDelay, diagram.BackwardDelay, _dt)
                : checked(steps + 1);
            if (!diagram.Closed)
            {
                _delayForward[link] = CumulativeHistory.SplitDelay(diagram.ForwardDelay / _dt - 1d);
                _delayBackward[link] = CumulativeHistory.SplitDelay(diagram.BackwardDelay / _dt - 1d);
                _capacityDt[link] = diagram.Capacity * _dt;
                _storage[link] = diagram.Storage;
            }
            else
            {
                length = Math.Max(length, 2);
            }

            _historyOffset[link] = entries;
            _historyLength[link] = length;
            entries = checked(entries + length);
        }

        HistoryEntries = entries;
        HistoryBytes = (long)entries * (2 * sizeof(double) + sizeof(long));
        _upstream = new double[entries];
        _downstream = new double[entries];
        _historyTag = new long[entries];

        _sourceOrdinal = new int[_nodes.Length];
        var sources = 0;
        for (var node = 0; node < _nodes.Length; node++)
        {
            if (_nodes[node].Kind == ScalarNodeKind.Source)
                _sourceOrdinal[node] = sources++;
            else
                _sourceOrdinal[node] = -1;
        }

        _sourceNode = new int[sources];
        _sourceLink = new int[sources];
        _queue = new double[sources];
        _nowA = new double[count];
        _nowB = new double[count];
        for (var node = 0; node < _nodes.Length; node++)
        {
            var source = _sourceOrdinal[node];
            if (source < 0)
                continue;
            _sourceNode[source] = node;
            _sourceLink[source] = _nodes[node].Downstream;
        }

        _order = new int[_nodes.Length];
        for (var index = 0; index < _order.Length; index++)
            _order[index] = scenario.ReverseOrder ? _order.Length - 1 - index : index;

        if (_trace)
        {
            var points = (steps + 1) * count;
            _traceUpstream = new double[points];
            _traceDownstream = new double[points];
            _traceSending = new double[steps * count];
            _traceReceiving = new double[steps * count];
            _traceAdmitted = new double[steps * count];
            _traceDischarged = new double[steps * count];
            _traceQueue = new double[(steps + 1) * sources];
            _traceCompleted = new double[steps + 1];
        }

        SetupTicks = Stopwatch.GetTimestamp() - setupStart;
    }

    public long SetupTicks { get; }
    public long HistoryEntries { get; }
    public long HistoryBytes { get; }
    public TimeGrid Grid => _grid;
    public int Steps => _steps;

    public static bool TryPrepare(ScalarLtmScenario scenario, out ScalarLtmEngine? engine, out string? failure)
    {
        engine = null;
        var started = Stopwatch.GetTimestamp();
        if (scenario.Links.Length == 0)
        {
            failure = "A run needs at least one link.";
            return false;
        }

        if (scenario.Nodes.Length == 0)
        {
            failure = "A run needs a source and a sink.";
            return false;
        }

        if (scenario.Offers.Length != scenario.Nodes.Length || scenario.Service.Length != scenario.Nodes.Length)
        {
            failure = "Offer and service schedules must line up with the nodes.";
            return false;
        }

        if (!double.IsFinite(scenario.HorizonSeconds) || scenario.HorizonSeconds <= 0d)
        {
            failure = "The horizon must be positive and finite.";
            return false;
        }

        if (!TimeGrid.TryCompile(scenario.Links, scenario.RequestedStepSeconds, out var grid, out failure))
            return false;

        var steps = (int)Math.Round(scenario.HorizonSeconds / grid.StepSeconds);
        if (steps < 1 || Math.Abs(steps * grid.StepSeconds - scenario.HorizonSeconds) > 1e-6 * Math.Max(1d, scenario.HorizonSeconds))
        {
            failure = $"The horizon {scenario.HorizonSeconds} s is not an integer number of {grid.StepSeconds} s steps.";
            return false;
        }

        if (scenario.Trace)
        {
            var samples = (steps + 1L) * scenario.Links.Length;
            if (samples > 20_000_000)
            {
                failure = "The diagnostic trace would store more than 20 million samples.";
                return false;
            }
        }

        if (!TryTopology(scenario, out failure))
            return false;
        if (!TryPieces(scenario.Offers, "offer", out failure) || !TryPieces(scenario.Service, "service", out failure))
            return false;

        try
        {
            engine = new ScalarLtmEngine(scenario, grid, steps, started);
        }
        catch (Exception error) when (error is OverflowException or InvalidOperationException)
        {
            failure = error.Message;
            return false;
        }

        failure = null;
        return true;
    }

    public ScalarLtmReport Execute()
    {
        Reset();
        var budgetTicks = 0L;
        var grantTicks = 0L;
        var commitTicks = 0L;
        var physicsStart = Stopwatch.GetTimestamp();
        var offered = 0d;
        var offeredError = 0d;
        var admittedTotal = 0d;
        var completed = 0d;
        var guardHits = 0;
        var peakQueue = 0d;
        var roadSeconds = 0d;
        var queueSeconds = 0d;
        var binAdmitted = new double[_bins];
        var binDischarged = new double[_bins];
        var binRoad = new double[_bins];
        var binQueue = new double[_bins];
        var binEndRoad = new double[_bins];
        var binEndQueue = new double[_bins];
        string? failure = null;
        var linkCount = _links.Length;
        var accounting = new TrafficTimeAccounting(_queue.Length, _bins);

        for (var step = 0; step < _steps && failure == null; step++)
        {
            var time = step * _dt;
            var end = (step + 1) * _dt;
            var bin = step / _stepsPerBin;
            var queueNow = 0d;
            for (var source = 0; source < _queue.Length; source++)
            {
                var offer = Integral(_offers[_sourceNode[source]], time, end);
                if (offer < 0d || !double.IsFinite(offer))
                {
                    failure = $"Source {source} produced a negative offer at {time} s.";
                    break;
                }

                _queue[source] += offer;
                Kahan(ref offered, ref offeredError, offer);
                queueNow += _queue[source];
                queueSeconds += _queue[source] * _dt;
                binQueue[bin] += _queue[source] * _dt;
            }

            if (failure != null)
                break;

            if (queueNow > peakQueue)
                peakQueue = queueNow;

            var mark = Stopwatch.GetTimestamp();
            for (var link = 0; link < linkCount; link++)
            {
                var admittedNow = _nowA[link];
                var dischargedNow = _nowB[link];
                var inventory = admittedNow - dischargedNow;
                _linkSeconds[link] += inventory * _dt;
                roadSeconds += inventory * _dt;
                binRoad[bin] += inventory * _dt;

                if (_links[link].Closed)
                {
                    _sending[link] = 0d;
                    _receiving[link] = 0d;
                    _admittedDelayed[link] = 0d;
                    _dischargedDelayed[link] = 0d;
                }
                else
                {
                    var offset = _historyOffset[link];
                    var length = _historyLength[link];
                    var current = step % length;
                    var admittedDelayed = CumulativeHistory.Sample(_upstream, _historyTag, offset, length, current, step, _delayForward[link]);
                    var dischargedDelayed = CumulativeHistory.Sample(_downstream, _historyTag, offset, length, current, step, _delayBackward[link]);
                    if (_invariants)
                    {
                        _admittedDelayed[link] = admittedDelayed;
                        _dischargedDelayed[link] = dischargedDelayed;
                    }
                    var tolerance = LinkTolerance.Link(Math.Max(admittedNow, admittedDelayed), Math.Max(dischargedNow, dischargedDelayed), _storage[link]);
                    if (!LinkBudget.TryCompute(admittedDelayed, dischargedNow, dischargedDelayed, admittedNow, _capacityDt[link], _storage[link], tolerance, out var budget, out var guard, out var budgetFailure))
                    {
                        failure = $"Link {link} at {time} s: {budgetFailure}";
                        break;
                    }

                    if (guard)
                        guardHits++;
                    _sending[link] = budget.Sending;
                    _receiving[link] = budget.Receiving;
                    _sendingSum[link] += budget.Sending;
                    _receivingSum[link] += budget.Receiving;
                    if (_capacityDt[link] > 0d && budget.Sending >= _capacityDt[link] - 1e-12)
                        _capacitySending[link]++;
                    if (_capacityDt[link] > 0d && budget.Receiving >= _capacityDt[link] - 1e-12)
                        _capacityReceiving[link]++;
                }

                if (_trace)
                {
                    var sample = step * linkCount + link;
                    _traceSending[sample] = _sending[link];
                    _traceReceiving[sample] = _receiving[link];
                }
            }

            budgetTicks += Stopwatch.GetTimestamp() - mark;
            if (failure != null)
                break;

            mark = Stopwatch.GetTimestamp();
            // Topology validation guarantees one writer per boundary every step.
            for (var index = 0; index < _order.Length; index++)
            {
                var nodeIndex = _order[index];
                var node = _nodes[nodeIndex];
                var pieces = _service[nodeIndex];
                var cap = pieces.Length == 0 ? double.PositiveInfinity : StepCap(node, pieces, time, end);
                if (cap < 0d || double.IsNaN(cap))
                {
                    failure = $"Node {nodeIndex} has a negative service cap at {time} s.";
                    break;
                }

                if (node.Kind == ScalarNodeKind.Source)
                {
                    var source = _sourceOrdinal[nodeIndex];
                    var grant = Min3(_queue[source], _receiving[node.Downstream], cap);
                    _admitted[node.Downstream] = grant;
                }
                else if (node.Kind == ScalarNodeKind.Sink)
                {
                    var grant = Math.Min(_sending[node.Upstream], cap);
                    _discharged[node.Upstream] = grant;
                }
                else
                {
                    var grant = Min3(_sending[node.Upstream], _receiving[node.Downstream], cap);
                    _discharged[node.Upstream] = grant;
                    _admitted[node.Downstream] = grant;
                }
            }

            grantTicks += Stopwatch.GetTimestamp() - mark;
            if (failure != null)
                break;

            mark = Stopwatch.GetTimestamp();
            var roadEnd = 0d;
            for (var link = 0; link < linkCount; link++)
            {
                var entering = _admitted[link];
                var leaving = _discharged[link];
                if (entering < 0d || leaving < 0d || !double.IsFinite(entering) || !double.IsFinite(leaving))
                {
                    failure = $"Link {link} at {time} s received a negative grant.";
                    break;
                }

                if (entering > _receiving[link] + 1e-12 || leaving > _sending[link] + 1e-12)
                {
                    failure = $"Link {link} at {time} s was granted more than its budget.";
                    break;
                }

                var admittedNow = _nowA[link];
                var dischargedNow = _nowB[link];
                var nextAdmitted = admittedNow + entering;
                var nextDischarged = dischargedNow + leaving;
                _nowA[link] = nextAdmitted;
                _nowB[link] = nextDischarged;
                var held = nextAdmitted - nextDischarged;
                roadEnd += held;
                if (held > _maxInventory[link])
                    _maxInventory[link] = held;
                // Commit both boundaries together before publishing their shared tick.
                var slot = _historyOffset[link] + (step + 1) % _historyLength[link];
                _upstream[slot] = nextAdmitted;
                _downstream[slot] = nextDischarged;
                _historyTag[slot] = step + 1;
                if (_trace)
                {
                    var point = (step + 1) * linkCount + link;
                    _traceUpstream[point] = nextAdmitted;
                    _traceDownstream[point] = nextDischarged;
                    var flow = step * linkCount + link;
                    _traceAdmitted[flow] = entering;
                    _traceDischarged[flow] = leaving;
                }

                binAdmitted[bin] += entering;
                binDischarged[bin] += leaving;

                if (!_invariants)
                    continue;
                var inventory = nextAdmitted - nextDischarged;
                var tolerance = LinkTolerance.Link(nextAdmitted, nextDischarged, _storage[link]);
                if (inventory < -tolerance || inventory > _storage[link] + tolerance)
                {
                    failure = $"Link {link} at {time + _dt} s holds {inventory} vehicles, outside 0 to {_storage[link]}.";
                    break;
                }

                if (!_links[link].Closed)
                {
                    if (nextDischarged > _admittedDelayed[link] + tolerance)
                    {
                        failure = $"Link {link} at {time + _dt} s discharged {nextDischarged}, ahead of the vehicles that could have arrived ({_admittedDelayed[link]}).";
                        break;
                    }

                    if (nextAdmitted > _dischargedDelayed[link] + _storage[link] + tolerance)
                    {
                        failure = $"Link {link} at {time + _dt} s admitted {nextAdmitted}, beyond storage plus the delayed discharge.";
                        break;
                    }
                }
            }

            commitTicks += Stopwatch.GetTimestamp() - mark;
            if (failure != null)
                break;

            var queueEnd = 0d;
            for (var source = 0; source < _queue.Length; source++)
            {
                var link = _sourceLink[source];
                var available = _queue[source];
                _queue[source] -= _admitted[link];
                admittedTotal += _admitted[link];
                if (_queue[source] < 0d && _queue[source] > -1e-9)
                    _queue[source] = 0d;
                accounting.Queue(bin, source, _dt, available, _queue[source]);
                queueEnd += _queue[source];
                if (_invariants && _queue[source] < -1e-8)
                {
                    failure = $"Source queue {source} became {_queue[source]} at {time} s.";
                    break;
                }
            }

            if (failure != null)
                break;
            accounting.Commit(bin, _dt, roadEnd, queueEnd);
            for (var node = 0; node < _nodes.Length; node++)
            {
                if (_nodes[node].Kind == ScalarNodeKind.Sink)
                    completed += _discharged[_nodes[node].Upstream];
            }

            if (_trace)
            {
                for (var source = 0; source < _queue.Length; source++)
                    _traceQueue[(step + 1) * _queue.Length + source] = _queue[source];
                _traceCompleted[step + 1] = completed;
            }

            if ((step + 1) % _stepsPerBin == 0 || step + 1 == _steps)
            {
                binEndRoad[bin] = RoadStock();
                binEndQueue[bin] = QueueStock();
            }

            if (_invariants)
            {
                var stepResidual = Math.Abs(offered - (QueueStock() + RoadStock() + completed));
                if (stepResidual > LinkTolerance.Network(offered))
                {
                    failure = $"Mass residual {stepResidual} at {time + _dt} s exceeds {LinkTolerance.Network(offered)}.";
                    break;
                }
            }
        }

        var physics = Stopwatch.GetTimestamp() - physicsStart;
        var road = RoadStock();
        var queued = QueueStock();
        var residual = offered - (queued + road + completed);
        if (failure == null && Math.Abs(residual) > LinkTolerance.Network(offered))
            failure = $"Mass residual {residual} exceeds {LinkTolerance.Network(offered)}.";

        var results = new ScalarLinkResult[linkCount];
        for (var link = 0; link < linkCount; link++)
        {
            var admitted = _nowA[link];
            var discharged = _nowB[link];
            results[link] = new ScalarLinkResult
            {
                Admitted = admitted,
                Discharged = discharged,
                Inventory = admitted - discharged,
                VehicleSeconds = _linkSeconds[link],
                MaxInventory = Math.Max(_maxInventory[link], Math.Max(0d, admitted - discharged)),
                SendingSum = _sendingSum[link],
                ReceivingSum = _receivingSum[link],
                CapacitySendingSteps = _capacitySending[link],
                CapacityReceivingSteps = _capacityReceiving[link],
                HistoryEntries = _historyLength[link],
                Storage = _links[link].Closed ? 0d : _links[link].Storage,
            };
        }

        var frequency = Stopwatch.Frequency;
        accounting.SourceAdmitted = admittedTotal;
        return new ScalarLtmReport
        {
            Time = accounting,
            Failure = failure,
            GuardHits = guardHits,
            Offered = offered,
            Admitted = admittedTotal,
            Completed = completed,
            Queued = queued,
            Road = road,
            Residual = residual,
            RoadVehicleSeconds = roadSeconds,
            QueueVehicleSeconds = queueSeconds,
            PeakQueue = peakQueue,
            StepSeconds = _dt,
            Steps = _steps,
            StepsPerBin = _stepsPerBin,
            RequestedStepSeconds = _grid.RequestedSeconds,
            ShortestSeconds = _grid.ShortestSeconds,
            ShortestLink = _grid.ShortestLink,
            HistoryEntries = HistoryEntries,
            HistoryBytes = HistoryBytes,
            SetupSeconds = SetupTicks / (double)frequency,
            PhysicsSeconds = physics / (double)frequency,
            BudgetSeconds = budgetTicks / (double)frequency,
            GrantSeconds = grantTicks / (double)frequency,
            CommitSeconds = commitTicks / (double)frequency,
            Links = results,
            SourceQueue = (double[])_queue.Clone(),
            BinAdmitted = binAdmitted,
            BinDischarged = binDischarged,
            BinRoadSeconds = binRoad,
            BinQueueSeconds = binQueue,
            BinEndRoad = binEndRoad,
            BinEndQueue = binEndQueue,
            TraceUpstream = _traceUpstream,
            TraceDownstream = _traceDownstream,
            TraceSending = _traceSending,
            TraceReceiving = _traceReceiving,
            TraceAdmitted = _traceAdmitted,
            TraceDischarged = _traceDischarged,
            TraceQueue = _traceQueue,
            TraceCompleted = _traceCompleted,
        };
    }

    private void Reset()
    {
        Array.Fill(_historyTag, -1L);
        Array.Clear(_queue);
        Array.Clear(_nowA);
        Array.Clear(_nowB);
        Array.Clear(_linkSeconds);
        Array.Clear(_maxInventory);
        Array.Clear(_sendingSum);
        Array.Clear(_receivingSum);
        Array.Clear(_capacitySending);
        Array.Clear(_capacityReceiving);
        for (var link = 0; link < _links.Length; link++)
        {
            var slot = _historyOffset[link];
            _upstream[slot] = _downstream[slot] = 0d;
            _historyTag[slot] = 0;
        }
    }

    private double RoadStock()
    {
        var sum = 0d;
        var error = 0d;
        for (var link = 0; link < _links.Length; link++)
            Kahan(ref sum, ref error, _nowA[link] - _nowB[link]);
        return sum;
    }

    private double QueueStock()
    {
        var sum = 0d;
        for (var source = 0; source < _queue.Length; source++)
            sum += _queue[source];
        return sum;
    }

    private static bool TryTopology(ScalarLtmScenario scenario, out string? failure)
    {
        var links = scenario.Links.Length;
        var admit = new int[links];
        var discharge = new int[links];
        Array.Fill(admit, -1);
        Array.Fill(discharge, -1);
        var next = new int[links];
        Array.Fill(next, -1);
        for (var index = 0; index < scenario.Nodes.Length; index++)
        {
            var node = scenario.Nodes[index];
            if (node.Kind != ScalarNodeKind.Source && scenario.Offers[index] is { Length: > 0 })
            {
                failure = $"Node {index} has an offer but is not a source.";
                return false;
            }

            if (node.Kind == ScalarNodeKind.Source)
            {
                if ((uint)node.Downstream >= (uint)links)
                {
                    failure = $"Source {index} does not point at a link.";
                    return false;
                }

                if (admit[node.Downstream] >= 0)
                {
                    failure = $"Link {node.Downstream} has two upstream nodes. Diverges and merges are not part of this stage.";
                    return false;
                }

                admit[node.Downstream] = index;
            }
            else if (node.Kind == ScalarNodeKind.Sink)
            {
                if ((uint)node.Upstream >= (uint)links)
                {
                    failure = $"Sink {index} does not point at a link.";
                    return false;
                }

                if (discharge[node.Upstream] >= 0)
                {
                    failure = $"Link {node.Upstream} has two downstream nodes. Diverges and merges are not part of this stage.";
                    return false;
                }

                discharge[node.Upstream] = index;
            }
            else if (node.Kind == ScalarNodeKind.Connector)
            {
                if ((uint)node.Upstream >= (uint)links || (uint)node.Downstream >= (uint)links || node.Upstream == node.Downstream)
                {
                    failure = $"Connector {index} must join two distinct links.";
                    return false;
                }

                if (discharge[node.Upstream] >= 0 || admit[node.Downstream] >= 0)
                {
                    failure = $"Connector {index} meets another node on the same side of a link. Diverges and merges are not part of this stage.";
                    return false;
                }

                discharge[node.Upstream] = index;
                admit[node.Downstream] = index;
                next[node.Upstream] = node.Downstream;
            }
            else
            {
                failure = $"Node {index} has an unknown kind.";
                return false;
            }
        }

        var color = new byte[links];
        for (var start = 0; start < links; start++)
        {
            if (color[start] != 0)
                continue;
            var cursor = start;
            var guard = 0;
            while (cursor >= 0)
            {
                if (color[cursor] == 1)
                {
                    failure = $"Link {cursor} is on a directed cycle. This runner only accepts corridors.";
                    return false;
                }

                if (color[cursor] == 2)
                    break;
                color[cursor] = 1;
                cursor = next[cursor];
                if (++guard > links)
                {
                    failure = "A directed cycle was found. This runner only accepts corridors.";
                    return false;
                }
            }

            cursor = start;
            while (cursor >= 0 && color[cursor] == 1)
            {
                color[cursor] = 2;
                cursor = next[cursor];
            }
        }

        for (var link = 0; link < links; link++)
        {
            if (admit[link] < 0 || discharge[link] < 0)
            {
                failure = $"Link {link} needs both an upstream and a downstream node.";
                return false;
            }
        }

        failure = null;
        return true;
    }

    internal static bool TryPieces(RatePiece[][] schedules, string name, out string? failure)
    {
        for (var index = 0; index < schedules.Length; index++)
        {
            var pieces = schedules[index] ?? Array.Empty<RatePiece>();
            schedules[index] = pieces;
            var previous = double.NegativeInfinity;
            for (var piece = 0; piece < pieces.Length; piece++)
            {
                var item = pieces[piece];
                if (!double.IsFinite(item.StartSeconds) || !double.IsFinite(item.EndSeconds) || !double.IsFinite(item.VehiclesPerSecond))
                {
                    failure = $"A {name} on node {index} is not finite.";
                    return false;
                }

                if (item.EndSeconds <= item.StartSeconds)
                {
                    failure = $"A {name} on node {index} ends before it starts.";
                    return false;
                }

                if (item.VehiclesPerSecond < 0d)
                {
                    failure = $"A {name} on node {index} is negative.";
                    return false;
                }

                if (item.StartSeconds < previous)
                {
                    failure = $"The {name} pieces on node {index} overlap or are out of order.";
                    return false;
                }

                previous = item.EndSeconds;
            }
        }

        failure = null;
        return true;
    }

    internal static double Integral(RatePiece[] pieces, double start, double end)
    {
        var sum = 0d;
        for (var index = 0; index < pieces.Length; index++)
        {
            var piece = pieces[index];
            var from = start > piece.StartSeconds ? start : piece.StartSeconds;
            var to = end < piece.EndSeconds ? end : piece.EndSeconds;
            if (to > from)
                sum += (to - from) * piece.VehiclesPerSecond;
        }

        return sum;
    }

    private double StepCap(ScalarNode node, RatePiece[] pieces, double start, double end)
    {
        // Gaps run at physical capacity. A high service rate during one interval
        // cannot make up for a closure during another interval in the same step.
        var capacity = node.Kind switch
        {
            ScalarNodeKind.Source => _links[node.Downstream].Capacity,
            ScalarNodeKind.Sink => _links[node.Upstream].Capacity,
            _ => Math.Min(_links[node.Upstream].Capacity, _links[node.Downstream].Capacity),
        };
        return ServiceAllowance(capacity, pieces, start, end);
    }

    internal static double ServiceAllowance(double capacity, RatePiece[] pieces, double start, double end)
    {
        var covered = 0d;
        var allowance = 0d;
        var span = end - start;
        for (var index = 0; index < pieces.Length; index++)
        {
            var piece = pieces[index];
            var from = start > piece.StartSeconds ? start : piece.StartSeconds;
            var to = end < piece.EndSeconds ? end : piece.EndSeconds;
            if (to <= from)
                continue;
            covered += to - from;
            allowance += (to - from) * Math.Min(capacity, piece.VehiclesPerSecond);
        }

        return allowance + Math.Max(0d, span - covered) * capacity;
    }

    private static double Min3(double left, double middle, double right)
    {
        var grant = left < middle ? left : middle;
        return grant < right ? grant : right;
    }

    private static void Kahan(ref double sum, ref double error, double add)
    {
        // The rounded result is sum. The error is subtracted from the next term.
        var corrected = add - error;
        var next = sum + corrected;
        error = (next - sum) - corrected;
        sum = next;
    }
}
