using System.Diagnostics;

namespace Megablock;

internal sealed class LtmOptions
{
    public double StepCap { get; init; } = 10;
    public Action<BoundaryEvent>? Observe { get; init; }
    public int Bins { get; init; } = TrafficSettings.Steps;
    public int WarmupDays { get; init; }
    public bool CheckEveryStep { get; init; }
    public bool DiagnosticTrace { get; init; }
    public IReadOnlySet<int>? DiagnosticLinks { get; init; }
    public bool ReverseRequests { get; init; }
    public BoundaryService[] Service { get; init; } = Array.Empty<BoundaryService>();
    // Optional fixture rates indexed by compiled source queue, replacing bin rates.
    public RatePiece[][]? SourceRates { get; init; }
}

public readonly record struct LtmWork(long Links, long ActiveLinks, long Reads, long Maturities,
    long EligibleVisits, long QueueVisits, long Requests, long Transitions, int Pending, int Eligible,
    int Buckets, double Budgets, double Maturity, double Grants, double Commit, double Diagnostics,
    int FallbackSteps, int JunctionEvaluations);

/// <summary>Cold, outbound link transmission. A slot identifies a destination, purpose,
/// leg and fixed movement. Eligible labels mix proportionally, without chronological FIFO.</summary>
internal sealed class MulticommodityLtmRun
{
    internal readonly ActivityLedger? Activity;
    private readonly Action<int,double> _offer, _complete;
    private readonly double[] _cumulativeArrivals;
    private double _offerError, _arrivalError;
    private double _initial, _startScheduled, _startArrived;
    private readonly PhysicalRunInput _input;
    private readonly LtmOptions _options;
    private readonly LinkBoundaries _links;
    private readonly MaturityCalendar _pending;
    private readonly Action<int, double> _release, _inspect;
    private readonly UrbanNodeAllocator _nodes;
    private readonly TrafficReport _series;
    private readonly int[] _key, _queueKey;
    private readonly double[] _eligible, _eligibleTotal, _held, _available, _source, _transit, _ledger;
    private readonly double[] _matured, _traceAvailable;
    private readonly List<int> _live, _waiting;
    private readonly List<int> _traceRequestIndices = new();
    private readonly Stopwatch _clock = new();
    private readonly int _open;
    private int _step, _peak, _peakEligible;
    private long _scheduleTicks, _budgetTicks, _maturityTicks, _grantTicks, _commitTicks, _checkTicks;
    private long _transitions, _visits, _queues, _activeLinks;
    private double _scheduled, _arrived, _queued, _road, _maxResidual;
    private const int Bins = TrafficSettings.Steps;

    public int CompletedBins => _step / Grid.StepsPerBin;
    public TimeGrid Grid => _links.Grid;
    public double PhysicsSeconds => Seconds(_budgetTicks + _maturityTicks + _grantTicks + _commitTicks);
    public double[] OfferedByKey { get; }
    public double[] HeldByKey { get; }
    public double[] Arrivals => _series.ArrivalsByKey;
    public int Pending => _pending.Resident;
    public int PeakPending => _pending.Peak;
    public int PeakEligible => _peakEligible;
    public long CalendarBytes => _pending.Bytes;
    public long HistoryBytes => _links.HistoryBytes;
    public long Guards => _links.Guards;
    public int JunctionEvaluations => _nodes.JunctionEvaluations;
    public double MaxExcess => _links.MaxExcess;
    public double MaxKeyResidual { get; private set; }
    public double MaxEligibilityError { get; private set; }
    public int Reconciliations { get; private set; }
    public LtmWork[] Work { get; } = new LtmWork[Bins];
    internal LinkBoundaries Boundaries => _links;
    internal ReadOnlySpan<LinkRequest> Requests => _nodes.Requests.AsSpan(0, _nodes.Count);
    internal ReadOnlySpan<double> Eligible => _eligible;
    internal ReadOnlySpan<double> Queues => _source;
    internal ReadOnlySpan<double> Matured => _matured;
    internal double TraceAvailableQueue(int queue) => _available[queue];
    private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    private static int Key(int destination, byte purpose, byte leg) => destination * 4 + purpose * 2 + leg;

    public MulticommodityLtmRun(PhysicalRunInput input, LtmOptions? options = null)
    {
        long start = Stopwatch.GetTimestamp();
        _input = input;
        _options = options ?? new LtmOptions();
        if (input.Failure != null || _options.Bins is < 1 or > Bins)
            throw new ArgumentException(input.Failure ?? "Compile a cold link-only input and select 1–144 bins.");
        if (_options.SourceRates is { } rates)
        {
            if (rates.Length != input.Queues.Length) throw new ArgumentException("Expected one schedule per source.");
            if (!RateSchedule.TryPieces(rates, "offer", out var error)) throw new ArgumentException(error);
        }
        _links = new LinkBoundaries(input.Demand.Graph.Links, _options.StepCap,
            _options.DiagnosticTrace, _options.DiagnosticLinks);
        int n = input.LinkCount, slots = input.LinkSlots, sources = input.Queues.Length;
        _open = _links.Links.Count(l => !l.Closed);
        int keys = Math.Max(input.Demand.Blocks.Length, input.Demand.Graph.Gates.Length) * 4;
        long bytes = input.EstimatedBytes + _links.HistoryBytes + 512L*n + 96L*slots + 160L*sources
            + 8L * (keys * (Bins + 5) + 3L*n*Bins);
        _pending = new MaturityCalendar(input.Commodities, _links.Forward,
            PhysicalRunInput.MemoryCeiling - bytes, _options.DiagnosticTrace, _options.DiagnosticLinks);
        _offer = Offer;
        _complete = CompleteDirect;
        if (_options.WarmupDays is < 0 or > 1 || _options.WarmupDays > 0 && !input.ActivityDay ||
            input.ActivityDay && _options.SourceRates != null) throw new ArgumentException("Invalid day options.");
        if (input.ActivityDay)
        {
            Activity = new ActivityLedger(input,_links,1+_options.WarmupDays,keys,_options.Observe,
                PhysicalRunInput.MemoryCeiling - bytes - _pending.Bytes,_options.Service);
            bytes += Activity.Report.EstimatedBytes;
        }
        _release = Release;
        _inspect = Inspect;
        _nodes = new UrbanNodeAllocator(input, _links.Links, _options.Service,
            _options.DiagnosticTrace, _options.DiagnosticLinks);
        _key = input.Commodities.Select(c => Key(c.Destination, c.Purpose, c.Leg)).ToArray();
        _queueKey = input.Queues.Select(c => Key(c.Destination, c.Purpose, c.Leg)).ToArray();
        ValidateTransitions();
        _live = new List<int>(slots);
        _waiting = new List<int>(sources);
        _eligible = new double[slots];
        _matured = _options.DiagnosticTrace ? new double[slots] : Array.Empty<double>();
        _traceAvailable = _options.DiagnosticTrace ? new double[input.LinkSlots + input.Queues.Length] : Array.Empty<double>();
        _transit = new double[slots];
        _eligibleTotal = new double[n];
        _held = new double[n];
        _source = new double[sources];
        _available = new double[sources];
        OfferedByKey = new double[keys];
        HeldByKey = new double[keys];
        _ledger = new double[slots];
        _series = new TrafficReport {
            Mode = input.ActivityDay ? TrafficMode.ActivityDay : TrafficMode.OutboundOnly,
            WarmupDays = _options.WarmupDays, Activity = Activity?.Report,
            Unserviceable = input.Unserviceable, Intrablock = input.Intrablock, PolicyRejected = input.PolicyRejected,
            Stamp = input.Demand.Stamp, LinkCount = n, LinkSlots = slots, SlotCount = slots, StepSeconds = Grid.StepSeconds,
            LimitingLink = Grid.ShortestLink, StepsPerBin = Grid.StepsPerBin, EstimatedBytes = bytes + _pending.Bytes,
            Time = new TrafficTimeAccounting(sources, Bins), Storage = _links.Links.Select(l => l.Storage).ToArray(),
            EndStock = new double[n*Bins], EndQueueByLink = new double[n*Bins],
            Admitted = new double[n*Bins], Discharge = new double[n*Bins], RoadTime = new double[n*Bins],
            ArrivalsByKey = new double[keys], BinArrivals = new double[keys*Bins], LiveAtBin = new int[Bins]
        };
        _cumulativeArrivals = _options.WarmupDays == 0 ? Arrivals : new double[keys];
        _series = _series with { SetupSeconds = input.SetupSeconds + Seconds(Stopwatch.GetTimestamp() - start) };
    }

    private void ValidateTransitions()
    {
        void Validate(int link, int key, int start, int count)
        {
            double sum = 0;
            for (int j = 0; j < count; j++)
            {
                var t = _input.Transitions[start+j];
                if (_key[t.TargetSlot] != key || _input.Commodities[t.TargetSlot].Link != link ||
                    !double.IsFinite(t.Probability) || t.Probability < 0)
                    throw new ArgumentException("Transition changes destination, purpose, leg or committed link.");
                sum += t.Probability;
            }
            if (Math.Abs(1 - sum) > 1e-12) throw new ArgumentException("Incomplete entry split.");
        }
        for (int k = 0; k < _key.Length; k++)
        {
            var c = _input.Commodities[k];
            var node = _input.Demand.Graph.Links[c.Link].To;
            bool legal = false;
            foreach (var (next, p) in _input.Routing.Choices(c.Destination, node))
                if (next == c.Next && p > 0) legal = true;
            if (!legal) throw new ArgumentException("Illegal sink or committed movement.");
            if (c.Next >= 0) Validate(c.Next, _key[k], c.TransitionStart, c.TransitionCount);
        }
        for (int q = 0; q < _queueKey.Length; q++)
        {
            var source = _input.Queues[q];
            Validate(source.Link, _queueKey[q], source.TransitionStart, source.TransitionCount);
        }
    }

    public bool Advance()
    {
        if (CompletedBins >= _options.Bins + Bins*_options.WarmupDays) return false;
        int bin = CompletedBins % Bins;
        if (_step == Bins * Grid.StepsPerBin) BeginWindow();
        if (_options.DiagnosticTrace)
        {
            if (_options.DiagnosticLinks == null) Array.Clear(_matured);
            else foreach (int link in _options.DiagnosticLinks)
                Array.Clear(_matured, _input.LinkCommodityStart[link], _input.LinkCommodityCount[link]);
            _traceRequestIndices.Clear();
        }
        if (_step == 0) _clock.Start();
        var h = Grid.StepSeconds;
        long mark = Stopwatch.GetTimestamp();
        if (Activity != null) Activity.Begin(_step,_offer);
        else if (_options.SourceRates is { } rates)
        {
            for (int q = 0; q < rates.Length; q++)
                Offer(q, RateSchedule.Integral(rates[q], _step*h, (_step+1)*h));
        }
        else
            foreach (var (queue, rate) in _input.QueueRates[bin])
                Offer(queue, h * rate);
        if (Activity == null) foreach (var (d, p, l, rate) in _input.DirectRates[bin])
        {
            var key = Key(d, p, l);
            double amount = h * rate;
            _scheduled += amount;
            _series.Time.Direct += amount;
            OfferedByKey[key] += amount;
            Arrive(key, bin, amount);
        }
        _scheduleTicks += Lap(ref mark);
        _pending.Mature(_step, _release);
        _peakEligible = Math.Max(_peakEligible, _live.Count);
        _maturityTicks += Lap(ref mark);
        _links.Read(_step);
        _budgetTicks += Lap(ref mark);
        Request(bin, h);
        _nodes.Allocate(_step, bin, h, _links.Receiving);
        _grantTicks += Lap(ref mark);
        Apply(bin, h);
        _road = _links.Commit(_step, bin, _series);
        _series.Time.Commit(bin, h, _road, _queued);
        _peak = Math.Max(_peak, _pending.Resident + _live.Count);
        _commitTicks += Lap(ref mark);
        bool boundary = (_step + 1) % Grid.StepsPerBin == 0;
        if (Activity != null)
        {
            long activityStart = Stopwatch.GetTimestamp();
            Publish(Activity.Receive,bin,h);
            Activity.Commit((_step+1)*h,_complete);
            Activity.Report.AttributionSeconds += Stopwatch.GetElapsedTime(activityStart).TotalSeconds;
        }
        else if (_options.Observe is { } observe) Publish(observe,bin,h);
        if (boundary || _options.CheckEveryStep)
        {
            Check();
            Activity?.Audit(OfferedByKey,_cumulativeArrivals,_source,boundary);
        }
        _step++;
        if (boundary)
        {
            foreach (var q in _waiting)
                _series.EndQueueByLink[_input.Queues[q].Link * Bins + bin] += _source[q];
            _series.LiveAtBin[bin] = Pending + _live.Count;
            _checkTicks += Lap(ref mark);
            Work[bin] = new LtmWork((long)_step * _input.LinkCount, _activeLinks, 2L*_step*_open,
                _pending.Delivered, _visits, _queues, _nodes.Visits, _transitions, Pending, _live.Count,
                _pending.NonemptyBuckets, Seconds(_budgetTicks), Seconds(_maturityTicks), Seconds(_grantTicks),
                Seconds(_commitTicks), Seconds(_checkTicks), _nodes.FallbackSteps, _nodes.JunctionEvaluations);
        }
        else if (_options.CheckEveryStep) _checkTicks += Lap(ref mark);
        return true;
    }

    // Publish only committed grants. Internal road transfers are neither departures nor arrivals.
    private void Publish(Action<BoundaryEvent> observe, int bin, double h)
    {
        double end = (_step+1) * h;
        if (Activity == null) foreach (var (d, p, l, rate) in _input.DirectRates[bin])
            if (rate > 0) observe(new(BoundaryKind.DirectArrival, end, -1, d, p, l, rate * h, Step: _step));
        foreach (ref readonly var r in Requests)
        {
            if (r.Amount <= 0) continue;
            if (r.From < 0)
            {
                ref readonly var q = ref _input.Queues[r.Index];
                observe(new(BoundaryKind.Admission, end, r.To, q.Destination, q.Purpose, q.Leg, r.Amount, r.Index, _step));
            }
            else if (r.To < 0)
            {
                ref readonly var c = ref _input.Commodities[r.Index];
                observe(new(BoundaryKind.Arrival, end, r.From, c.Destination, c.Purpose, c.Leg, r.Amount, r.Index, _step));
            }
        }
    }

    private static long Lap(ref long mark)
    {
        long start = mark;
        mark = Stopwatch.GetTimestamp();
        return mark - start;
    }

    private void BeginWindow()
    {
        _startScheduled = _scheduled;
        _startArrived = _arrived;
        _initial = _road + _queued;
        _series.Time.BeginWindow();
        Array.Clear(_series.Admitted);
        Array.Clear(_series.Discharge);
        Array.Clear(_series.RoadTime);
        Array.Clear(_series.EndStock);
        Array.Clear(_series.EndQueueByLink);
        Array.Clear(_series.BinArrivals);
        Array.Clear(Arrivals);
        Array.Clear(_series.LiveAtBin);
    }

    private void CompleteDirect(int key, double mass)
    {
        if (Activity == null) _scheduled += mass;
        else Accumulate(ref _scheduled, ref _offerError, mass);
        OfferedByKey[key] += mass;
        _series.Time.Direct += mass;
        Arrive(key, CompletedBins % Bins, mass);
    }

    private void Offer(int q, double mass)
    {
        if (mass == 0) return;
        if (mass < 0 || !double.IsFinite(mass)) throw new InvalidOperationException("Invalid demand.");
        if (_source[q] == 0) _waiting.Add(q);
        _source[q] += mass;
        OfferedByKey[_queueKey[q]] += mass;
        if (Activity == null) _scheduled += mass;
        else Accumulate(ref _scheduled, ref _offerError, mass);
    }

    private void Release(int slot, double mass)
    {
        if (_eligible[slot] == 0) _live.Add(slot);
        _eligible[slot] += mass;
        if (_options.DiagnosticTrace && (_options.DiagnosticLinks == null ||
            _options.DiagnosticLinks.Contains(_input.Commodities[slot].Link))) _matured[slot] += mass;
    }

    private void Request(int bin, double h)
    {
        _nodes.Count = 0;
        Array.Clear(_eligibleTotal);
        foreach (int k in _live) _eligibleTotal[_input.Commodities[k].Link] += _eligible[k];
        for (int i = 0; i < _input.LinkCount; i++)
        {
            var total = _eligibleTotal[i];
            if (total > 0 || _links.A[i] != _links.B[i]) _activeLinks++;
            var gap = Math.Abs(total - _links.Uncapped[i]);
            MaxEligibilityError = Math.Max(MaxEligibilityError, gap);
            var tol = LinkTolerance.Link(_links.A[i], _links.B[i], _links.Links[i].Storage);
            if (gap > tol) throw new InvalidOperationException($"Link {i} step {_step}: eligibility error {gap}.");
            // Subtracting large cumulative counts can leave a last-bit shortfall.
            // Use the independently conserved stock only when capacity also permits it.
            double send = _links.Sending[i];
            if (send < total && total <= _links.Links[i].Capacity * h && total - send <= tol)
            {
                send = total;
                Reconciliations++;
            }
            _eligibleTotal[i] = send < total ? send / total : 1;
        }
        _visits += _live.Count;
        _queues += _waiting.Count;
        foreach (int k in _live)
        {
            ref readonly var c = ref _input.Commodities[k];
            int requestIndex = _nodes.Count;
            _nodes.Add(k, c.Link, c.Next, c.SignalGroup, _eligible[k] * _eligibleTotal[c.Link]);
            if (_options.DiagnosticTrace && (_options.DiagnosticLinks == null ||
                _options.DiagnosticLinks.Contains(c.Link) || (c.Next >= 0 && _options.DiagnosticLinks.Contains(c.Next))))
            {
                _traceAvailable[requestIndex] = _eligible[k];
                _traceRequestIndices.Add(requestIndex);
            }
        }
        foreach (int q in _waiting)
        {
            _available[q] = _source[q];
            int requestIndex = _nodes.Count;
            _nodes.Add(q, -1, _input.Queues[q].Link, 0, _source[q]);
            if (_options.DiagnosticTrace && (_options.DiagnosticLinks == null ||
                _options.DiagnosticLinks.Contains(_input.Queues[q].Link)))
            {
                _traceAvailable[requestIndex] = _source[q];
                _traceRequestIndices.Add(requestIndex);
            }
        }
        if (_options.ReverseRequests)
        {
            Array.Reverse(_nodes.Requests, 0, _nodes.Count);
            if (_options.DiagnosticTrace)
            {
                Array.Reverse(_traceAvailable, 0, _nodes.Count);
                for (int i = 0; i < _traceRequestIndices.Count; i++)
                    _traceRequestIndices[i] = _nodes.Count - 1 - _traceRequestIndices[i];
            }
        }
    }

    private void Apply(int bin, double h)
    {
        foreach (ref readonly var r in Requests)
        {
            var a = r.Amount;
            if (a == 0) continue;
            if (r.From < 0)
            {
                ref readonly var q = ref _input.Queues[r.Index];
                _source[r.Index] -= a;
                _series.Time.SourceAdmitted += a;
                Branch(q.TransitionStart, q.TransitionCount, a);
            }
            else
            {
                ref readonly var c = ref _input.Commodities[r.Index];
                _eligible[r.Index] -= a;
                if (_options.CheckEveryStep) _ledger[r.Index] -= a;
                _links.Leave[r.From] += a;
                if (r.To < 0) Arrive(_key[r.Index], bin, a);
                else Branch(c.TransitionStart, c.TransitionCount, a);
            }
            if (r.To >= 0) _links.Enter[r.To] += a;
        }
        _queued = 0;
        for (int j = 0; j < _waiting.Count; j++)
        {
            int q = _waiting[j];
            _series.Time.Queue(bin, q, h, _available[q], _source[q]);
            _queued += _source[q];
        }
        Compact(_waiting, _source);
        Compact(_live, _eligible);
    }

    private static void Compact(List<int> live, double[] stock)
    {
        int write = 0;
        for (int i = 0; i < live.Count; i++)
        {
            int k = live[i];
            if (stock[k] == 0) continue;
            if (!(stock[k] > 0) || !double.IsFinite(stock[k])) throw new InvalidOperationException("Invalid slot mass.");
            live[write++] = k;
        }
        live.RemoveRange(write, live.Count - write);
    }

    // Full days add many small cohort shares. Compensate global totals without changing physical grants.
    private static void Accumulate(ref double sum, ref double error, double mass)
    {
        double y = mass - error;
        double next = sum + y;
        error = (next - sum) - y;
        sum = next;
    }

    private void Arrive(int key, int bin, double amount)
    {
        if (Activity == null) _arrived += amount;
        else Accumulate(ref _arrived, ref _arrivalError, amount);
        Arrivals[key] += amount;
        if (_options.WarmupDays != 0) _cumulativeArrivals[key] += amount;
        _series.BinArrivals[key * Bins + bin] += amount;
    }

    private void Branch(int start, int count, double amount)
    {
        var remaining = amount;
        for (int j = 0; j < count; j++)
        {
            ref readonly var t = ref _input.Transitions[start + j];
            var part = j == count - 1 ? remaining : Math.Min(remaining, amount * t.Probability);
            remaining -= part;
            _pending.Admit(_step, t.TargetSlot, part);
            if (_options.CheckEveryStep) _ledger[t.TargetSlot] += part;
            _transitions++;
        }
        if (remaining != 0) throw new InvalidOperationException("Missing downstream split.");
    }

    private void Inspect(int k, double value) => _transit[k] += value;

    internal void VisitPending(Action<int, double> visit) => _pending.Inspect(_step - 1, visit);

    internal double PendingForSlot(int slot) => _pending.InspectSlot(_step - 1, slot);

    internal void TraceRequests(Action<PhysicalStepRequest> visit)
    {
        var requests = Requests;
        foreach (int index in _traceRequestIndices)
        {
            ref readonly var request = ref requests[index];
            int destination, slot;
            byte purpose, leg;
            if (request.From < 0)
            {
                var source = _input.Queues[request.Index];
                destination = source.Destination;
                purpose = source.Purpose;
                leg = source.Leg;
                slot = -1;
            }
            else
            {
                var commodity = _input.Commodities[request.Index];
                destination = commodity.Destination;
                purpose = commodity.Purpose;
                leg = commodity.Leg;
                slot = request.Index - _input.LinkCommodityStart[request.From];
            }
            double available = _traceAvailable[index];
            visit(new PhysicalStepRequest(request.From < 0, request.From < 0 ? request.Index : -1,
                slot, request.From, request.To, request.Group, destination, purpose, leg,
                available, request.Demand, _nodes.TraceAfterSignal(index),
                _nodes.TraceAfterService(index),
                request.Provisional, request.Amount));
        }
    }

    internal (double DelayedAdmitted, double DelayedDischarged, double RawSending, double RawReceiving,
        double Sending, double Receiving) TraceBudgets(int link) =>
        (_links.DelayedAdmitted[link], _links.DelayedDischarged[link], _links.RawSending[link],
            _links.RawReceiving[link], _links.Sending[link], _links.Receiving[link]);

    internal (double Green, double Budget, bool Fallback) TraceSignal(int link, int group, int bin) =>
        _nodes.TraceSignal(link, group, bin, _input);

    private void Check()
    {
        Array.Clear(_transit);
        Array.Clear(_held);
        Array.Clear(HeldByKey);
        _pending.Inspect(_step, _inspect);
        if (Activity != null)
        {
            Array.Clear(Activity.Report.PendingByKey);
            Array.Clear(Activity.Report.EligibleByKey);
        }
        for (int k = 0; k < _key.Length; k++)
        {
            var stock = _transit[k] + _eligible[k];
            if (Activity != null)
            {
                Activity.Report.PendingByKey[_key[k]] += _transit[k];
                Activity.Report.EligibleByKey[_key[k]] += _eligible[k];
            }
            if (_options.CheckEveryStep && Math.Abs(stock - _ledger[k]) > 1e-9)
                throw new InvalidOperationException($"Slot {k} step {_step} disagrees with its admission ledger.");
            _held[_input.Commodities[k].Link] += stock;
            HeldByKey[_key[k]] += stock;
        }
        for (int i = 0; i < _held.Length; i++)
        {
            var diff = Math.Abs(_held[i] - (_links.A[i] - _links.B[i]));
            if (diff > LinkTolerance.Link(_links.A[i], _links.B[i], _links.Links[i].Storage))
                throw new InvalidOperationException($"Link {i} step {_step} stock error {diff}.");
        }
        foreach (var q in _waiting) HeldByKey[_queueKey[q]] += _source[q];
        for (int k = 0; k < HeldByKey.Length; k++)
        {
            var gap = Math.Abs(OfferedByKey[k] - (HeldByKey[k] + _cumulativeArrivals[k]));
            MaxKeyResidual = Math.Max(MaxKeyResidual, gap);
            if (!(gap <= LinkTolerance.Network(OfferedByKey[k])))
                throw new InvalidOperationException($"Destination key {k} step {_step} residual {gap}.");
        }
        var residual = Math.Abs(_scheduled - (_queued + _road + _arrived));
        _maxResidual = Math.Max(_maxResidual, residual);
        if (!(residual <= LinkTolerance.Network(_scheduled)))
            throw new InvalidOperationException($"Network residual {residual} at step {_step}.");
    }

    public TrafficReport Finish()
    {
        _clock.Stop();
        return _series with {
            CompletedBins = Math.Max(0,CompletedBins - Bins*_options.WarmupDays), Initial = _initial,
            Scheduled = _scheduled - _startScheduled, Arrivals = _arrived - _startArrived, Road = _road, Queued = _queued,
            FallbackSteps = _nodes.FallbackSteps,
            MaxResidual = _maxResidual,
            ElapsedSeconds = _clock.Elapsed.TotalSeconds, ScheduleSeconds = Seconds(_scheduleTicks),
            PhysicsSeconds = PhysicsSeconds, CommodityVisits = _visits, NodeRequests = _nodes.Visits,
            TransitionApplies = _transitions, PeakLiveSlots = _peak
        };
    }
}
