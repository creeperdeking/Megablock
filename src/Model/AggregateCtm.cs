using System.Diagnostics;

namespace Megablock;

internal readonly record struct PhysicalStepRequest(bool Source, int QueueIndex, int Slot,
    int FromLink, int ToLink, int Group, int Destination, byte Purpose, byte Leg,
    double Available, double BeforeSignal, double AfterSignal, double AfterService,
    double BeforeReceiver, double Actual);

public sealed record AggregateReport
{
    public TrafficTimeAccounting Time { get; init; } = null!;
    public double[] BinArrivals { get; init; } = Array.Empty<double>();
    public double[] EndQueueByLink { get; init; } = Array.Empty<double>();
    public double[] RoadTime { get; init; } = Array.Empty<double>();
    public bool Failed { get; init; }
    public string Failure { get; init; } = "";
    public bool Cancelled { get; init; }
    public int CompletedBins { get; init; }
    public double StepSeconds { get; init; }
    public int StepsPerBin { get; init; }
    public int CellCount { get; init; }
    public int LinkCount { get; init; }
    public int SlotCount { get; init; }
    public int LinkSlots { get; init; }
    public long EstimatedBytes { get; init; }
    public double SetupSeconds { get; init; }
    public double ElapsedSeconds { get; init; }
    public double ScheduleSeconds { get; init; }
    public double PhysicsSeconds { get; init; }
    public double Scheduled { get; init; }
    public double Initial { get; init; }
    public double Arrivals { get; init; }
    public double Road { get; init; }
    public double Queued { get; init; }
    public double Roundoff { get; init; }
    public double QueueVehicleSeconds { get; init; }
    public double MaxResidual { get; init; }
    public int FallbackSteps { get; init; }
    public int PeakLiveSlots { get; init; }
    public long CommodityVisits { get; init; }
    public long TransitionApplies { get; init; }
    public long NodeRequests { get; init; }
    public int[] LiveAtBin { get; init; } = Array.Empty<int>();
    public double[] Discharge { get; init; } = Array.Empty<double>();
    public double[] Admitted { get; init; } = Array.Empty<double>();
    public double[] VehicleMeters { get; init; } = Array.Empty<double>();
    public double[] VehicleSeconds { get; init; } = Array.Empty<double>();
    public double[] EndStock { get; init; } = Array.Empty<double>();
    public double[] Storage { get; init; } = Array.Empty<double>();
    public double[] ArrivalsByKey { get; init; } = Array.Empty<double>();

    public double Residual => Scheduled + Initial - (Road + Queued + Arrivals + Roundoff);

    public double DischargeOf(int link, int bin) => At(Discharge, link, bin);

    public double AdmittedOf(int link, int bin) => At(Admitted, link, bin);

    public double EndStockOf(int link, int bin) => At(EndStock, link, bin);

    public double DischargePerHour(int link, int bin) => DischargeOf(link, bin) * TrafficSettings.StepsPerHour;
    public double MeanOccupancy(int link, int bin) => (uint)link < (uint)Storage.Length && Storage[link] > 0
        ? At(RoadTime, link, bin) / (RoadFlow.BinSeconds * Storage[link]) : double.NaN;

    public double Arrival(int destination, byte purpose, byte leg)
    {
        var index = ((destination * 2 + purpose) * 2) + leg;
        return (uint)index >= (uint)ArrivalsByKey.Length ? 0d : ArrivalsByKey[index];
    }

    private double At(double[] values, int link, int bin)
    {
        if (bin < 0 || bin >= TrafficSettings.Steps || LinkCount <= 0)
            return 0d;
        var index = link * TrafficSettings.Steps + bin;
        return (uint)index >= (uint)values.Length ? 0d : values[index];
    }
}

public interface IOutboundRun
{
    bool Advance();
    int CompletedBins { get; }
    double PhysicsSeconds { get; }
    AggregateReport Finish();
}

public sealed class AggregateRun : IOutboundRun
{
    private readonly PhysicalRunInput _input;
    private readonly TrafficTimeAccounting _time;
    private readonly double[] _available, _binArrivals, _endQueue, _roadTime, _startRoad;
    private readonly int _limit;
    private readonly double _timeLimit;
    private readonly bool _detail;
    private readonly IReadOnlySet<int>? _traceLinks;
    private readonly double[][] _stock;
    private readonly int[] _stamp;
    private readonly double[] _total;
    private readonly double[] _send;
    private readonly double[] _receive;
    private readonly double[] _queues;
    private readonly bool[] _queueLive;
    private readonly double[] _arrivals;
    private readonly double[] _granted;
    private readonly int[] _grantedStamp;
    private readonly double[] _groupSum;
    private readonly int[] _groupStamp;
    private readonly double[] _targetSum;
    private readonly int[] _targetStamp;
    private readonly double[]? _leftNow;
    private readonly double[]? _throughNow;
    private readonly List<int> _active = new();
    private readonly List<int> _activeQueues = new();
    private readonly List<int> _traceRequestIndices = new();
    private readonly List<int> _touched = new();
    private readonly List<int> _groupTouched = new();
    private bool[] _fallbackSeen = Array.Empty<bool>();
    private readonly List<int> _targetTouched = new();
    private readonly List<Req> _requests = new();
    private readonly List<GrantView> _grants = new();
    private readonly double[] _traceInternal;
    private readonly (double Stock, double Sending, double Receiving)[] _traceBudget;
    private readonly double[] _traceBeforeSignal, _traceAfterSignal;
    private readonly double[] _discharge;
    private readonly double[] _admitted;
    private readonly double[] _meters;
    private readonly double[] _seconds;
    private readonly double[] _endStock;
    private readonly int[] _liveAtBin;
    private readonly Stopwatch _clock = new();
    private int _cur;
    private int _gen = 1;
    private int _step;
    private int _completed;
    private bool _cancelled;
    private bool _override;
    private double _scheduled;
    private double _initial;
    private double _arrivalTotal;
    private double _roundoff;
    private double _queueSeconds;
    private double _maxResidual;
    private int _fallback;
    private int _peakLive;
    private int _live;
    private long _visits;
    private long _transitions;
    private long _requestCount;
    private long _scheduleTicks;
    private long _physicsTicks;
    private string? _failure;

    private AggregateRun(PhysicalRunInput input, int maxBins, double timeLimitSeconds, bool recordDetail,
        IReadOnlySet<int>? traceLinks)
    {
        if (input.LinkOnly)
            throw new ArgumentException("Aggregate CTM requires cell geometry.");
        _input = input;
        var bins = maxBins > 0 ? Math.Min(maxBins, TrafficSettings.Steps) : TrafficSettings.Steps;
        _limit = bins * Math.Max(1, input.StepsPerBin);
        _timeLimit = timeLimitSeconds;
        _detail = recordDetail;
        _traceLinks = traceLinks;
        _traceBudget = recordDetail ? new (double,double,double)[input.CellCount] : [];
        var slots = Math.Max(1, input.SlotCount);
        _stock = new[] { new double[slots], new double[slots] };
        _stamp = new int[slots];
        _granted = new double[slots];
        _grantedStamp = new int[slots];
        _total = new double[Math.Max(1, input.CellCount)];
        _traceInternal = recordDetail ? new double[Math.Max(1, input.CellCount) * 3] : Array.Empty<double>();
        _traceBeforeSignal = recordDetail ? new double[Math.Max(1, input.LinkSlots + input.Queues.Length)] : Array.Empty<double>();
        _traceAfterSignal = recordDetail ? new double[Math.Max(1, input.LinkSlots + input.Queues.Length)] : Array.Empty<double>();
        _send = new double[Math.Max(1, input.CellCount)];
        _receive = new double[Math.Max(1, input.CellCount)];
        for (var cell = 0; cell < input.CellCount; cell++)
            _receive[cell] = input.Cells[cell].EmptyReceive;
        _queues = new double[Math.Max(1, input.Queues.Length)];
        _queueLive = new bool[Math.Max(1, input.Queues.Length)];
        var blocks = Math.Max(input.Demand.Blocks.Length, input.Demand.Graph.Gates.Length);
        _arrivals = new double[Math.Max(1, blocks * 4)];
        _groupSum = new double[Math.Max(1, input.LinkCount * 3)];
        _groupStamp = new int[Math.Max(1, input.LinkCount * 3)];
        _targetSum = new double[Math.Max(1, input.CellCount)];
        _targetStamp = new int[Math.Max(1, input.CellCount)];
        if (input.LinkCount > 0)
        {
            _leftNow = new double[input.LinkCount];
            _throughNow = new double[input.LinkCount];
        }

        var columns = Math.Max(1, input.LinkCount) * TrafficSettings.Steps;
        _discharge = new double[columns];
        _admitted = new double[columns];
        _meters = new double[columns];
        _seconds = new double[columns];
        _endStock = new double[columns];
        _liveAtBin = new int[TrafficSettings.Steps];
        if (input.InitialStock != null)
        {
            foreach (var amount in input.InitialStock)
                _initial += amount;
            Seed(input.InitialStock);
        }

        _time = new TrafficTimeAccounting(input.Queues.Length, TrafficSettings.Steps, _initial);
        _available = new double[input.Queues.Length];
        _binArrivals = new double[_arrivals.Length * TrafficSettings.Steps];
        _endQueue = new double[columns];
        _roadTime = new double[columns];
        _startRoad = new double[input.LinkCount];
        foreach (var cell in _active)
            _startRoad[input.Cells[cell].Link] += _total[cell];
        _clock.Start();
    }

    public int Step => _step;
    public double PhysicsSeconds => _physicsTicks / (double)Stopwatch.Frequency;
    public int CompletedBins => _completed;
    public bool Cancelled => _cancelled;
    public double Scheduled => _scheduled;
    public double Initial => _initial;
    public double Arrivals => _arrivalTotal;
    public double Roundoff => _roundoff;
    public int FallbackSteps => _fallback;
    public int LiveSlots => _live;
    public string? Failure => _failure;

    public static AggregateRun Start(PhysicalRunInput input, int maxBins = 0, double timeLimitSeconds = 0d,
        bool recordDetail = false, IReadOnlySet<int>? traceLinks = null) =>
        new(input, maxBins, timeLimitSeconds, recordDetail, traceLinks);

    public static AggregateReport Run(PhysicalRunInput input, int maxBins = 0, double timeLimitSeconds = 0d)
    {
        var run = Start(input, maxBins, timeLimitSeconds);
        while (run.Advance())
        {
        }

        return run.Finish();
    }

    public double Cell(int cell) => (uint)cell < (uint)_total.Length ? _total[cell] : 0d;

    public double Receive(int cell) => (uint)cell < (uint)_receive.Length ? _receive[cell] : 0d;

    public double Road()
    {
        var total = 0d;
        foreach (var cell in _active)
            total += _total[cell];
        return total;
    }

    public double Queued()
    {
        var total = 0d;
        foreach (var queue in _activeQueues)
            total += _queues[queue];
        return total;
    }

    public double Arrival(int destination, byte purpose, byte leg)
    {
        var index = ((destination * 2 + purpose) * 2) + leg;
        return (uint)index >= (uint)_arrivals.Length ? 0d : _arrivals[index];
    }

    public bool Advance()
    {
        if (_failure != null || _cancelled || _step >= _limit)
            return false;
        var steps = Math.Max(1, _input.StepsPerBin);
        if (_timeLimit > 0d && _step % steps == 0 && _step > 0 && _clock.Elapsed.TotalSeconds > _timeLimit)
        {
            _cancelled = true;
            return false;
        }

        var bin = _step / steps;
        var clock = bin % TrafficSettings.Steps;
        var mark = Stopwatch.GetTimestamp();
        Offer(clock);
        if (bin < TrafficSettings.Steps)
            Measure(bin);
        _scheduleTicks += Stopwatch.GetTimestamp() - mark;
        mark = Stopwatch.GetTimestamp();
        Integrate(clock, bin);
        _physicsTicks += Stopwatch.GetTimestamp() - mark;
        var road = Road();
        var held = Queued();
        _time.Commit(bin, _input.StepSeconds, road, held);
        var residual = Math.Abs(_scheduled + _initial - (road + held + _arrivalTotal + _roundoff));
        if (residual > _maxResidual)
            _maxResidual = residual;
        _step++;
        if (_step % steps == 0)
        {
            _completed = _step / steps;
            if (bin < TrafficSettings.Steps)
            {
                Snapshot(bin);
                _liveAtBin[bin] = _live;
            }
        }

        return _failure == null;
    }

    public AggregateReport Finish()
    {
        _clock.Stop();
        return new AggregateReport
        {
            Time = _time,
            BinArrivals = _binArrivals,
            EndQueueByLink = _endQueue,
            RoadTime = _roadTime,
            Failed = _failure != null || _input.Failure != null,
            Failure = _failure ?? _input.Failure ?? "",
            Cancelled = _cancelled,
            CompletedBins = _completed,
            StepSeconds = _input.StepSeconds,
            StepsPerBin = _input.StepsPerBin,
            CellCount = _input.CellCount,
            LinkCount = _input.LinkCount,
            SlotCount = _input.SlotCount,
            LinkSlots = _input.LinkSlots,
            EstimatedBytes = _input.EstimatedBytes,
            SetupSeconds = _input.SetupSeconds,
            ElapsedSeconds = _clock.Elapsed.TotalSeconds,
            ScheduleSeconds = _scheduleTicks / (double)Stopwatch.Frequency,
            PhysicsSeconds = _physicsTicks / (double)Stopwatch.Frequency,
            Scheduled = _scheduled,
            Initial = _initial,
            Arrivals = _arrivalTotal,
            Road = Road(),
            Queued = Queued(),
            Roundoff = _roundoff,
            QueueVehicleSeconds = _queueSeconds,
            MaxResidual = _maxResidual,
            FallbackSteps = _fallback,
            PeakLiveSlots = _peakLive,
            CommodityVisits = _visits,
            TransitionApplies = _transitions,
            NodeRequests = _requestCount,
            LiveAtBin = _liveAtBin,
            Discharge = _discharge,
            Admitted = _admitted,
            VehicleMeters = _meters,
            VehicleSeconds = _seconds,
            EndStock = _endStock,
            Storage = _input.Storage,
            ArrivalsByKey = _arrivals,
        };
    }

    public void CopyRoad(List<CommodityView> into)
    {
        into.Clear();
        var current = _stock[_cur];
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            var start = _input.LinkCommodityStart[model.Link];
            for (var local = 0; local < model.SlotCount; local++)
            {
                var amount = current[model.SlotBase + local];
                if (amount <= 0d)
                    continue;
                var commodity = _input.Commodities[start + local];
                into.Add(new CommodityView(cell, model.Link, commodity.Destination, commodity.Purpose, commodity.Leg, commodity.Next, amount));
            }
        }
    }

    public (int Positive, double Mass, double Largest) StockBands(double[] upper, long[] counts, double[] mass, bool queues)
    {
        Array.Clear(counts);
        Array.Clear(mass);
        var positive = 0;
        var total = 0d;
        var largest = 0d;
        if (queues)
        {
            foreach (var index in _activeQueues)
                AddBand(_queues[index], upper, counts, mass, ref positive, ref total, ref largest);
            return (positive, total, largest);
        }

        var current = _stock[_cur];
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            var origin = model.SlotBase;
            for (var local = 0; local < model.SlotCount; local++)
                AddBand(current[origin + local], upper, counts, mass, ref positive, ref total, ref largest);
        }

        return (positive, total, largest);
    }

    private static void AddBand(double amount, double[] upper, long[] counts, double[] mass, ref int positive, ref double total, ref double largest)
    {
        if (amount <= 0d)
            return;
        positive++;
        total += amount;
        if (amount > largest)
            largest = amount;
        var band = upper.Length - 1;
        for (var index = 0; index < upper.Length; index++)
        {
            if (amount <= upper[index])
            {
                band = index;
                break;
            }
        }

        counts[band]++;
        mass[band] += amount;
    }

    public void CopyQueues(List<CommodityView> into)
    {
        into.Clear();
        foreach (var index in _activeQueues)
        {
            if (_queues[index] <= 0d)
                continue;
            var queue = _input.Queues[index];
            into.Add(new CommodityView(-1, queue.Link, queue.Destination, queue.Purpose, queue.Leg, -1, _queues[index]));
        }
    }

    public void CopyGrants(List<GrantView> into)
    {
        into.Clear();
        into.AddRange(_grants);
    }

    internal double TraceSlot(int cell, int local) =>
        _stock[_cur][_input.Cells[cell].SlotBase + local];
    internal IReadOnlySet<int>? TraceLinks => _traceLinks;

    internal (double Stock, double Sending, double Receiving) TraceCellBudget(int cell) =>
        _traceBudget[cell];

    internal double TraceInternalFlow(int cell, int group) => _traceInternal[cell * 3 + group];

    internal void TraceRequests(Action<PhysicalStepRequest> visit)
    {
        foreach (var index in _traceRequestIndices)
        {
            var request = _requests[index];
            int destination, slot;
            byte purpose, leg;
            if (request.Queue)
            {
                var source = _input.Queues[request.Slot];
                destination = source.Destination;
                purpose = source.Purpose;
                leg = source.Leg;
                slot = -1;
            }
            else
            {
                var local = request.Slot - _input.Cells[_input.LinkFirst[request.Link] + _input.LinkCells[request.Link] - 1].SlotBase;
                var commodity = _input.Commodities[_input.LinkCommodityStart[request.Link] + local];
                destination = commodity.Destination;
                purpose = commodity.Purpose;
                leg = commodity.Leg;
                slot = local;
            }
            visit(new PhysicalStepRequest(request.Queue, request.Queue ? request.Slot : -1, slot,
                request.Queue ? -1 : request.Link, request.Queue ? _input.Cells[request.Target].Link : request.Next,
                request.Group, destination, purpose, leg, request.Amount, _traceBeforeSignal[index],
                _traceAfterSignal[index], _traceAfterSignal[index], _traceAfterSignal[index],
                Math.Min(Math.Max(0d, request.Grant), Math.Max(0d, request.Amount))));
        }
    }

    internal double TraceQueue(int queue) => _queues[queue];
    internal double TraceAvailable(int queue) => _available[queue];
    internal double TraceRoundoff => _roundoff;

    internal (double Admitted, double Discharged) TraceCumulative(int link)
    {
        double admitted = 0, discharged = 0;
        int offset = link * TrafficSettings.Steps;
        for (int bin = 0; bin < TrafficSettings.Steps; bin++)
        {
            admitted += _admitted[offset + bin];
            discharged += _discharge[offset + bin];
        }
        return (admitted, discharged);
    }

    internal (double Green, double Budget, bool Fallback) TraceSignal(int link, int group, int bin)
    {
        if (group == 0) return (0, 0, false);
        var junction = _input.NodeJunction[_input.Demand.Graph.Links[link].To];
        var fallback = _override && junction >= 0 && _fallbackSeen[junction];
        var green = group == 1
            ? (fallback ? _leftNow![link] : _input.LeftGreen[bin][link])
            : (fallback ? _throughNow![link] : _input.ThroughGreen[bin][link]);
        var budget = group == 1 ? DynamicDay.LeftBudget(green, _input.StepSeconds)
            : DynamicDay.ThroughBudget(green, _input.StepSeconds);
        return (green, budget, fallback);
    }

    private void Seed(double[] initial)
    {
        var count = Math.Min(initial.Length, _stock[0].Length);
        Array.Copy(initial, _stock[0], count);
        for (var cell = 0; cell < _input.CellCount; cell++)
        {
            var model = _input.Cells[cell];
            var sum = 0d;
            for (var local = 0; local < model.SlotCount; local++)
                sum += _stock[0][model.SlotBase + local];
            if (sum <= 1e-15)
                continue;
            _total[cell] = sum;
            _active.Add(cell);
        }

        _active.Sort();
        _live = CountLive();
        _peakLive = _live;
    }

    private void Offer(int clock)
    {
        var dt = _input.StepSeconds;
        foreach (var (queue, perSecond) in _input.QueueRates[clock])
        {
            var add = perSecond * dt;
            if (add <= 0d)
                continue;
            _scheduled += add;
            _queues[queue] += add;
            if (_queueLive[queue])
                continue;
            _queueLive[queue] = true;
            _activeQueues.Add(queue);
        }

        foreach (var (destination, purpose, leg, perSecond) in _input.DirectRates[clock])
        {
            var add = perSecond * dt;
            if (add <= 1e-15)
                continue;
            _scheduled += add;
            _time.Direct += add;
            Arrive(destination, purpose, leg, add);
        }
    }

    private void Measure(int bin)
    {
        var dt = _input.StepSeconds;
        foreach (var cell in _active)
        {
            var stock = _total[cell];
            if (stock <= 0d)
                continue;
            _seconds[_input.Cells[cell].Link * TrafficSettings.Steps + bin] += stock * dt;
        }

        foreach (var queue in _activeQueues)
        {
            var waiting = _queues[queue];
            _available[queue] = waiting;
            if (waiting > 0d)
                _queueSeconds += waiting * dt;
        }
    }

    private void Integrate(int clock, int bin)
    {
        if (_detail)
        {
            _grants.Clear();
            if (_traceLinks == null) Array.Clear(_traceInternal);
            else
                foreach (int link in _traceLinks)
                    for (int offset = 0; offset < _input.LinkCells[link]; offset++)
                        Array.Clear(_traceInternal, (_input.LinkFirst[link] + offset) * 3, 3);
        }
        var current = _stock[_cur];
        foreach (var cell in _active)
        {
            var stock = _total[cell];
            if (stock <= 1e-15)
            {
                _send[cell] = 0d;
                _receive[cell] = _input.Cells[cell].EmptyReceive;
                continue;
            }

            PhysicalRunInput.Sending(_input.Cells[cell], stock, out _send[cell], out _receive[cell]);
        }

        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            if (model.Stop || model.NextCell < 0 || model.SlotCount == 0)
                continue;
            var stock = _total[cell];
            if (stock <= 1e-15)
                continue;
            var flow = Math.Min(_send[cell], _receive[model.NextCell]);
            if (flow < 0d)
                flow = 0d;
            if (flow > stock)
                flow = stock;
            var nextBase = _input.Cells[model.NextCell].SlotBase;
            var moved = 0d;
            var last = -1;
            for (var local = 0; local < model.SlotCount; local++)
            {
                if (current[model.SlotBase + local] > 0d)
                    last = local;
            }

            var actual = 0d;
            for (var local = 0; local < model.SlotCount; local++)
            {
                var amount = current[model.SlotBase + local];
                if (amount <= 0d)
                    continue;
                _visits++;
                var leaving = local == last ? flow - moved : amount * flow / stock;
                if (leaving < 0d)
                    leaving = 0d;
                if (leaving > amount)
                    leaving = amount;
                moved += leaving;
                if (leaving > 1e-15)
                {
                    Add(nextBase + local, leaving);
                    actual += leaving;
                    if (_detail && (_traceLinks == null || _traceLinks.Contains(model.Link)))
                    {
                        var group = _input.Commodities[_input.LinkCommodityStart[model.Link] + local].SignalGroup;
                        _traceInternal[cell * 3 + group] += leaving;
                    }
                }
                else if (leaving > 0d)
                {
                    _roundoff += leaving;
                }

                var stay = amount - leaving;
                if (stay > 1e-15)
                    Add(model.SlotBase + local, stay);
                else if (stay > 0d)
                    _roundoff += stay;
            }

            if (bin < TrafficSettings.Steps && actual > 0d)
                _meters[model.Link * TrafficSettings.Steps + bin] += model.Geometry.Length * actual;
        }

        // Commit resets the working budgets before the post-step observer runs.
        if (_detail)
        {
            void Save(int j) => _traceBudget[j] = (_total[j], _send[j], _receive[j]);
            if (_traceLinks == null)
                for (int j = 0; j < _input.CellCount; j++) Save(j);
            else foreach (int i in _traceLinks)
                for (int j = 0; j < _input.LinkCells[i]; j++) Save(_input.LinkFirst[i] + j);
        }
        Collect(current);
        _requestCount += _requests.Count;
        ResolveFallback(clock);
        LimitSignals(clock);
        LimitReceivers();
        Apply(bin);
        SweepStops(current);
        Commit(bin);
    }

    private void Collect(double[] current)
    {
        _requests.Clear();
        if (_detail) _traceRequestIndices.Clear();
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            if (!model.Stop)
                continue;
            var stock = _total[cell];
            var send = _send[cell];
            if (stock <= 1e-15 || send <= 0d || model.SlotCount == 0)
                continue;
            var start = _input.LinkCommodityStart[model.Link];
            for (var local = 0; local < model.SlotCount; local++)
            {
                var amount = current[model.SlotBase + local];
                if (amount <= 0d)
                    continue;
                var commodity = _input.Commodities[start + local];
                var target = commodity.Next >= 0 ? _input.LinkFirst[commodity.Next] : -1;
                _requests.Add(new Req
                {
                    Slot = model.SlotBase + local,
                    Link = model.Link,
                    Group = commodity.SignalGroup,
                    Target = target,
                    Next = commodity.Next,
                    Amount = amount,
                    Grant = send * amount / stock,
                    TransitionStart = commodity.TransitionStart,
                    TransitionCount = commodity.TransitionCount,
                });
                if (_detail)
                {
                    int index = _requests.Count - 1;
                    _traceBeforeSignal[index] = send * amount / stock;
                    if ((_traceLinks == null || _traceLinks.Contains(model.Link)) ||
                        (commodity.Next >= 0 && (_traceLinks == null || _traceLinks.Contains(commodity.Next))))
                        _traceRequestIndices.Add(index);
                }
            }
        }

        foreach (var index in _activeQueues)
        {
            var amount = _queues[index];
            if (amount <= 0d)
                continue;
            var queue = _input.Queues[index];
            _requests.Add(new Req
            {
                Queue = true,
                Slot = index,
                Link = queue.Link,
                Target = queue.FirstCell,
                Next = -1,
                Amount = amount,
                Grant = amount,
                TransitionStart = queue.TransitionStart,
                TransitionCount = queue.TransitionCount,
            });
            if (_detail)
            {
                int requestIndex = _requests.Count - 1;
                _traceBeforeSignal[requestIndex] = amount;
                if (_traceLinks == null || _traceLinks.Contains(queue.Link)) _traceRequestIndices.Add(requestIndex);
            }
        }
    }

    private void ResolveFallback(int clock)
    {
        _override = false;
        _groupTouched.Clear();
        foreach (var request in _requests)
        {
            if (request.Queue || request.Group == 0 || request.Grant <= 1e-8)
                continue;
            var green = Green(clock, request.Link, request.Group);
            if (green > 1e-8)
                continue;
            TouchGroup(request.Link, request.Group, request.Grant);
        }

        if (_groupTouched.Count == 0)
            return;
        _fallback++;
        _override = true;
        Array.Copy(_input.LeftGreen[clock], _leftNow!, _input.LinkCount);
        Array.Copy(_input.ThroughGreen[clock], _throughNow!, _input.LinkCount);
        if (_fallbackSeen.Length < _input.Demand.Junctions.Length)
            _fallbackSeen = new bool[_input.Demand.Junctions.Length];
        else
            Array.Clear(_fallbackSeen);
        foreach (var key in _groupTouched)
        {
            var link = key / 3;
            var node = _input.Demand.Graph.Links[link].To;
            var junction = _input.NodeJunction[node];
            if (junction < 0 || _fallbackSeen[junction])
                continue;
            _fallbackSeen[junction] = true;
            var service = IntersectionModel.PhysicalService(_input.Demand.Junctions[junction],
                movement => movement.Daily.VehiclesPerHour(clock, _input.Settings),
                link => (FallbackPerHour(link, 1), FallbackPerHour(link, 2)));
            foreach (var approach in service)
            {
                _leftNow![approach.IncomingLink] = approach.LeftGreen;
                _throughNow![approach.IncomingLink] = approach.ThroughGreen;
            }
        }

        foreach (var key in _groupTouched)
            _groupStamp[key] = 0;
    }

    private double FallbackPerHour(int link, int group)
    {
        var key = link * 3 + group;
        return _groupStamp[key] == _gen ? _groupSum[key] / _input.StepSeconds * 3600d : 0d;
    }

    private void LimitSignals(int clock)
    {
        _groupTouched.Clear();
        for (var index = 0; index < _requests.Count; index++)
        {
            var request = _requests[index];
            if (request.Queue || request.Group == 0)
                continue;
            TouchGroup(request.Link, request.Group, request.Grant);
        }

        foreach (var key in _groupTouched)
        {
            var link = key / 3;
            var group = key % 3;
            var green = _override
                ? (group == 1 ? _leftNow![link] : _throughNow![link])
                : Green(clock, link, group);
            var budget = group == 1 ? DynamicDay.LeftBudget(green, _input.StepSeconds) : DynamicDay.ThroughBudget(green, _input.StepSeconds);
            var sum = _groupSum[key];
            _groupSum[key] = sum > budget && sum > 1e-15 ? Math.Max(0d, budget) / sum : 1d;
        }

        for (var index = 0; index < _requests.Count; index++)
        {
            var request = _requests[index];
            if (request.Queue || request.Group == 0)
                continue;
            var scale = _groupSum[request.Link * 3 + request.Group];
            if (scale >= 1d)
                continue;
            request.Grant *= scale;
            _requests[index] = request;
        }
        if (_detail)
            foreach (var index in _traceRequestIndices)
                _traceAfterSignal[index] = _requests[index].Grant;
    }

    private void LimitReceivers()
    {
        _targetTouched.Clear();
        for (var index = 0; index < _requests.Count; index++)
        {
            var target = _requests[index].Target;
            if (target < 0)
                continue;
            if (_targetStamp[target] != _gen)
            {
                _targetStamp[target] = _gen;
                _targetSum[target] = 0d;
                _targetTouched.Add(target);
            }

            _targetSum[target] += Math.Max(0d, _requests[index].Grant);
        }

        foreach (var target in _targetTouched)
        {
            var sum = _targetSum[target];
            var room = target < _receive.Length ? _receive[target] : 0d;
            _targetSum[target] = sum > room && sum > 1e-15 ? Math.Max(0d, room) / sum : 1d;
        }

        for (var index = 0; index < _requests.Count; index++)
        {
            var request = _requests[index];
            if (request.Target < 0 || _targetStamp[request.Target] != _gen)
                continue;
            var scale = _targetSum[request.Target];
            if (scale >= 1d)
                continue;
            request.Grant *= scale;
            _requests[index] = request;
        }
    }

    private void Apply(int bin)
    {
        for (var index = 0; index < _requests.Count; index++)
        {
            var request = _requests[index];
            var grant = Math.Min(Math.Max(0d, request.Grant), Math.Max(0d, request.Amount));
            if (!request.Queue)
            {
                _grantedStamp[request.Slot] = _gen;
                _granted[request.Slot] = grant;
            }

            if (grant <= 0d)
                continue;
            if (_detail)
                _grants.Add(new GrantView(request.Link, request.Queue ? -1 : request.Next, request.Queue, grant));
            if (request.Queue)
            {
                _queues[request.Slot] -= grant;
                _time.SourceAdmitted += grant;
                if (_queues[request.Slot] <= 1e-15)
                {
                    _time.QueueCleanup += Math.Max(0d, _queues[request.Slot]);
                    _roundoff += Math.Max(0d, _queues[request.Slot]);
                    _queues[request.Slot] = 0d;
                }
            }
            else if (bin < TrafficSettings.Steps)
            {
                var column = request.Link * TrafficSettings.Steps + bin;
                _discharge[column] += grant;
                _meters[column] += _input.Cells[_input.LinkFirst[request.Link] + _input.LinkCells[request.Link] - 1].Geometry.Length * grant;
            }

            if (!request.Queue && request.Next < 0)
            {
                var commodity = CommodityAt(request.Link, request.Slot);
                Arrive(commodity.Destination, commodity.Purpose, commodity.Leg, grant);
                continue;
            }

            if (bin < TrafficSettings.Steps)
            {
                var entered = request.Queue ? request.Link : request.Next;
                if ((uint)entered < (uint)_input.LinkCount)
                    _admitted[entered * TrafficSettings.Steps + bin] += grant;
            }

            Branch(grant, request.TransitionStart, request.TransitionCount);
        }
    }

    private void SweepStops(double[] current)
    {
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            if (!model.Stop)
                continue;
            for (var local = 0; local < model.SlotCount; local++)
            {
                var slot = model.SlotBase + local;
                var amount = current[slot];
                if (amount <= 0d)
                    continue;
                _visits++;
                var taken = _grantedStamp[slot] == _gen ? _granted[slot] : 0d;
                var stay = amount - taken;
                if (stay > 1e-15)
                    Add(slot, stay);
                else if (stay > 0d)
                    _roundoff += stay;
            }
        }
    }

    private void Branch(double grant, int start, int count)
    {
        if (count <= 0 || grant <= 0d)
        {
            _roundoff += Math.Max(0d, grant);
            return;
        }

        var moved = 0d;
        var last = start + count - 1;
        for (var index = start; index < start + count; index++)
        {
            var probability = _input.Transitions[index].Probability;
            var part = index == last ? grant - moved : grant * probability;
            if (part < 0d)
                part = 0d;
            moved += part;
            if (part <= 1e-15)
            {
                if (part > 0d)
                    _roundoff += part;
                continue;
            }

            Add(_input.Transitions[index].TargetSlot, part);
            _transitions++;
        }
    }

    private void Commit(int bin)
    {
        var other = 1 - _cur;
        var written = _stock[other];
        foreach (var cell in _active)
        {
            // Generation stamps initialize writes, but readers scan the whole cell.
            // Clear vacated slots before this buffer becomes writable again.
            var model = _input.Cells[cell];
            Array.Clear(_stock[_cur], model.SlotBase, model.SlotCount);
            _total[cell] = 0d;
            _send[cell] = 0d;
            _receive[cell] = _input.Cells[cell].EmptyReceive;
        }

        _active.Clear();
        foreach (var slot in _touched)
        {
            var amount = written[slot];
            if (amount <= RoadFlow.RoundoffCutoff)
            {
                _roundoff += Math.Max(0d, amount);
                written[slot] = 0d;
                continue;
            }

            if (amount < -1e-8)
            {
                _failure = $"A stock went negative ({amount}).";
                return;
            }

            var cell = CellOf(slot);
            if (cell < 0)
                continue;
            if (_total[cell] == 0d)
                _active.Add(cell);
            _total[cell] += amount;
        }

        for (var index = _active.Count - 1; index >= 0; index--)
        {
            var cell = _active[index];
            if (_total[cell] > _input.Cells[cell].Geometry.Storage + 1e-4)
            {
                _failure = $"Cell {cell} holds {_total[cell]} vehicles, above its storage.";
                return;
            }

            if (_total[cell] > RoadFlow.RoundoffCutoff)
                continue;
            _roundoff += Math.Max(0d, _total[cell]);
            _total[cell] = 0d;
            _active.RemoveAt(index);
        }

        _touched.Clear();
        _cur = other;
        _gen += 2;
        if (_gen > int.MaxValue - 4)
        {
            Array.Clear(_stamp);
            Array.Clear(_grantedStamp);
            Array.Clear(_groupStamp);
            Array.Clear(_targetStamp);
            _gen = 1;
        }

        for (var index = _activeQueues.Count - 1; index >= 0; index--)
        {
            var queue = _activeQueues[index];
            var held = _queues[queue] > RoadFlow.RoundoffCutoff ? _queues[queue] : 0d;
            _time.Queue(bin, queue, _input.StepSeconds, _available[queue], held);
            if (_queues[queue] > RoadFlow.RoundoffCutoff)
                continue;
            _time.QueueCleanup += Math.Max(0d, _queues[queue]);
            _roundoff += Math.Max(0d, _queues[queue]);
            _queues[queue] = 0d;
            _queueLive[queue] = false;
            _activeQueues.RemoveAt(index);
        }

        _live = CountLive();
        if (_live > _peakLive)
            _peakLive = _live;
    }

    private int CountLive()
    {
        var count = 0;
        var current = _stock[_cur];
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            for (var local = 0; local < model.SlotCount; local++)
            {
                if (current[model.SlotBase + local] > RoadFlow.RoundoffCutoff)
                    count++;
            }
        }

        return count;
    }

    private void Add(int slot, double amount)
    {
        var other = 1 - _cur;
        if (_stamp[slot] != _gen)
        {
            _stamp[slot] = _gen;
            _stock[other][slot] = 0d;
            _touched.Add(slot);
        }

        _stock[other][slot] += amount;
    }

    private void Arrive(int destination, byte purpose, byte leg, double amount)
    {
        if (amount <= 0d)
            return;
        _arrivalTotal += amount;
        var index = ((destination * 2 + purpose) * 2) + leg;
        if ((uint)index < (uint)_arrivals.Length)
        {
            _arrivals[index] += amount;
            _binArrivals[index * TrafficSettings.Steps + _step / _input.StepsPerBin] += amount;
        }
    }

    private void TouchGroup(int link, int group, double amount)
    {
        var key = link * 3 + group;
        if ((uint)key >= (uint)_groupSum.Length)
            return;
        if (_groupStamp[key] != _gen)
        {
            _groupStamp[key] = _gen;
            _groupSum[key] = 0d;
            _groupTouched.Add(key);
        }

        _groupSum[key] += Math.Max(0d, amount);
    }

    private double Green(int clock, int link, int group)
    {
        if (_override)
            return group == 1 ? _leftNow![link] : _throughNow![link];
        return group == 1 ? _input.LeftGreen[clock][link] : _input.ThroughGreen[clock][link];
    }

    private CommodityDef CommodityAt(int link, int slot)
    {
        var count = _input.LinkCommodityCount[link];
        var origin = _input.Cells[_input.LinkFirst[link]].SlotBase;
        var local = count <= 1 ? 0 : (slot - origin) % count;
        return _input.Commodities[_input.LinkCommodityStart[link] + local];
    }

    private int CellOf(int slot)
    {
        var cells = _input.Cells;
        var low = 0;
        var high = cells.Length - 1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            var cell = cells[mid];
            if (slot < cell.SlotBase)
                high = mid - 1;
            else if (slot >= cell.SlotBase + cell.SlotCount)
                low = mid + 1;
            else
                return mid;
        }

        return -1;
    }

    private void Snapshot(int bin)
    {
        foreach (var cell in _active)
        {
            var model = _input.Cells[cell];
            if (_total[cell] > 0d)
                _endStock[model.Link * TrafficSettings.Steps + bin] += _total[cell];
        }

        foreach (var queue in _activeQueues)
            _endQueue[_input.Queues[queue].Link * TrafficSettings.Steps + bin] += _queues[queue];
        for (var link = 0; link < _input.LinkCount; link++)
        {
            var column = link * TrafficSettings.Steps + bin;
            _roadTime[column] = TrafficTimeAccounting.Trapezoid(_seconds[column], _input.StepSeconds,
                _startRoad[link], _endStock[column]);
            _startRoad[link] = _endStock[column];
        }
    }

    private struct Req
    {
        public bool Queue;
        public int Slot;
        public int Link;
        public int Group;
        public int Target;
        public int Next;
        public double Amount;
        public double Grant;
        public int TransitionStart;
        public int TransitionCount;
    }
}
