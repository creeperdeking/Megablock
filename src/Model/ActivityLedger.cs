using System.Diagnostics;

namespace Megablock;

public readonly record struct TourInventory(double OutQueue, double OutRoad, double Parked,
    double Unassigned, double BackQueue, double BackRoad, double Unpaid, double FutureDue,
    double Pending, double Eligible)
{
    public double Live => OutQueue + OutRoad + Parked + Unassigned + BackQueue + BackRoad;
}

public struct ActivityFlow
{
    public double Offered, Admitted, Arrived, Due, Prior, Released, BackAdmitted, Home, DirectOut, DirectBack;
}

public sealed class ActivityReport
{
    public TourInventory Start { get; internal set; }
    public TourInventory End { get; internal set; }
    public ActivityFlow Total;
    public ActivityFlow Window;
    // Absolute bins include the optional warm day. Purpose zero is work.
    public ActivityFlow[][] Flows { get; }
    public TourInventory[] Inventory { get; }
    public double[] SourceGrants { get; }
    public double[] SinkGrants { get; }
    public double[] PendingByKey { get; }
    public double[] EligibleByKey { get; }
    public double MaxBalanceError, MaxKeyError, MaxUnassigned, MixedMass;
    public long Groups, MixedGroups, ClaimVisits, Grants, GuardShortfalls;
    public int WorkKeys, ShopKeys, PeakDue, PeakSources;
    public double ScheduleSeconds, AttributionSeconds;
    public long EstimatedBytes;

    internal ActivityReport(int bins, int queues, int links, int keys)
    {
        Flows = [new ActivityFlow[bins], new ActivityFlow[bins]];
        Inventory = new TourInventory[bins];
        SourceGrants = new double[queues];
        SinkGrants = new double[links * 4];
        PendingByKey = new double[keys];
        EligibleByKey = new double[keys];
    }
}

// Accounting lives outside road slots. After source admission only a statistical claim remains.
internal sealed class ActivityLedger
{
    internal sealed class Account(int tour, int cohort, ServedTour route)
    {
        public readonly int Tour = tour, Cohort = cohort;
        public readonly byte Purpose = (byte)(route.Work ? 0 : 1);
        public readonly int Destination = route.Destination, Home = route.Home;
        public double Offered, Admitted, Attributed, Parked, Due, Unpaid, Released, BackAdmitted;
        public double Eligible, OutQueue, BackQueue;
        public bool Ready;
    }

    private sealed class Pool
    {
        public readonly List<Account> Active = new();
        public double Arriving, Unassigned;
    }

    private readonly record struct Part(Account Owner, double Amount);
    private readonly record struct Access(int Queue, double Share);
    private readonly record struct Due(Account? Owner, byte Purpose, double Amount);
    private readonly List<Part>[] _offers, _waiting, _calendar;
    private readonly List<Due>[] _credits;
    private readonly List<Account> _ready = new();
    private readonly List<Pool> _touched = new();
    private readonly List<(Account Owner, byte Leg, double Amount)> _direct = new();
    private readonly Pool[] _pools;
    private readonly Access[][] _out, _back;
    private readonly int[] _delay;
    private readonly Func<int,int,int>? _earliest;
    private readonly ServiceBound?[]? _bounds;

    // Upper envelope for a source with one mandatory first movement. It limits when
    // claims may become eligible, without reserving any physical capacity.
    private sealed class ServiceBound(int forward, double h, double capacity, RatePiece[] service)
    {
        private int _tick = -1;
        private double _left;

        public (int Tick,double Mass) Next(int admission, int horizon, double amount)
        {
            if (_tick < admission + forward)
            {
                _tick = admission + forward;
                _left = RateSchedule.ServiceAllowance(capacity,service,_tick*h,(_tick+1)*h);
            }
            while (_left <= 0 && _tick < horizon)
            {
                _tick++;
                _left = RateSchedule.ServiceAllowance(capacity,service,_tick*h,(_tick+1)*h);
            }
            if (_tick >= horizon) return (horizon,amount);
            double share = Math.Min(amount,_left);
            _left -= share;
            return (_tick-forward,share);
        }
    }
    private readonly int _horizon;
    private readonly PhysicalRunInput _input;
    private readonly int _perBin, _start;
    private int _step, _bin, _pending, _sources;
    private readonly double[] _actual, _assigned, _admitted;
    internal readonly List<Account> Accounts = new();
    internal readonly ActivityReport Report;
    internal readonly Action<BoundaryEvent> Receive;
    private readonly Action<BoundaryEvent>? _observer;

    private static List<T>[] Lists<T>(int n) => Enumerable.Range(0,n).Select(_ => new List<T>()).ToArray();

    internal ActivityLedger(PhysicalRunInput input, LinkBoundaries links, int days, int keys,
        Action<BoundaryEvent>? observer, long budget, BoundaryService[] services)
    {
        _input = input;
        _observer = observer;
        Receive = Grant;
        _perBin = links.Grid.StepsPerBin;
        _start = (days - 1) * TrafficSettings.Steps;
        int bins = days * TrafficSettings.Steps;
        Report = new(bins,input.Queues.Length,input.LinkCount,keys);
        _actual = new double[keys];
        _assigned = new double[keys];
        _admitted = new double[keys];
        _pools = Enumerable.Range(0,keys).Select(_ => new Pool()).ToArray();
        _waiting = Lists<Part>(input.Queues.Length);
        _offers = Lists<Part>(bins);
        _credits = Lists<Due>(bins);
        _delay = new int[input.Queues.Length];
        _out = new Access[input.Tours.Length][];
        _back = new Access[input.Tours.Length][];
        var index = new Dictionary<(int,int,int,int),int>();
        var offsets = new int[input.LinkSlots];
        int Minimum(int start, int count)
        {
            int best = int.MaxValue;
            for (int j = start; j < start + count; j++)
            {
                var edge = input.Transitions[j];
                if (edge.Probability <= 0) continue;
                int k = edge.TargetSlot;
                if (offsets[k] == 0)
                {
                    var c = input.Commodities[k];
                    // MaturityCalendar admits in j and first releases in j + Skip + 1.
                    offsets[k] = checked((int)links.Forward[c.Link].Skip + 1 +
                        (c.Next < 0 ? 0 : Minimum(c.TransitionStart,c.TransitionCount)));
                }
                best = Math.Min(best,offsets[k]);
            }
            return best;
        }
        for (int i = 0; i < input.Queues.Length; i++)
        {
            var q = input.Queues[i];
            index.Add((q.Link,q.Destination,q.Purpose,q.Leg),i);
            if (q.Leg == 0) _delay[i] = Minimum(q.TransitionStart,q.TransitionCount);
        }
        int width = checked(_delay.DefaultIfEmpty().Max() + 1);
        _horizon = checked(bins * _perBin);
        // Only prescribed zero-service windows change this lower bound. Partial intervals
        // can still serve mass. A queue behind ordinary congestion remains ambiguous.
        var closures = services.Where(s => s.From >= 0 && s.Pieces.Any(p => p.VehiclesPerSecond == 0))
            .ToDictionary(s => (s.From,s.To),s => s.Pieces);
        if (closures.Count > 0 || links.Links.Any(l => l.Closed))
        {
            double h = links.Grid.StepSeconds;
            int Earliest(int start, int count, int entry)
            {
                int best = _horizon;
                for (int j = start; j < start + count; j++)
                {
                    var edge = input.Transitions[j];
                    if (edge.Probability <= 0) continue;
                    var c = input.Commodities[edge.TargetSlot];
                    if (links.Links[c.Link].Closed) continue;
                    int tick = checked(entry + (int)links.Forward[c.Link].Skip + 1);
                    if (closures.TryGetValue((c.Link,c.Next),out var pieces))
                        foreach (var piece in pieces)
                            if (piece.VehiclesPerSecond == 0 && piece.StartSeconds <= tick*h && piece.EndSeconds >= (tick+1)*h)
                                tick = (int)Math.Min(_horizon,Math.Floor(piece.EndSeconds/h));
                    if (tick >= best) continue;
                    best = Math.Min(best,c.Next < 0 ? tick : Earliest(c.TransitionStart,c.TransitionCount,tick));
                }
                return best;
            }
            _earliest = (q,s) => Earliest(input.Queues[q].TransitionStart,input.Queues[q].TransitionCount,s);
        }
        if (services.Length != 0)
        {
            _bounds = new ServiceBound?[input.Queues.Length];
            for (int q = 0; q < input.Queues.Length; q++)
            {
                var source = input.Queues[q];
                if (source.Leg != 0 || source.TransitionCount != 1) continue;
                var c = input.Commodities[input.Transitions[source.TransitionStart].TargetSlot];
                foreach (var cap in services)
                {
                    if (cap.From != c.Link || cap.To != c.Next) continue;
                    double ceiling = links.Links[c.Link].Capacity;
                    if (c.Next >= 0) ceiling = Math.Min(ceiling,links.Links[c.Next].Capacity);
                    _bounds[q] = new(checked((int)links.Forward[c.Link].Skip+1),links.Grid.StepSeconds,ceiling,cap.Pieces);
                }
            }
        }
        var settings = input.Settings;
        double[] Curve(double[] values) => Enumerable.Range(0,144).Select(b => TrafficSettings.Fraction(values,b)).ToArray();
        var work = Curve(settings.ToWork);
        var shop = Curve(settings.Shopping);
        var back = Curve(settings.FromWork);
        int shift = checked(settings.ShoppingReturnDelayHours * TrafficSettings.StepsPerHour);
        if (shift < 0) throw new ArgumentOutOfRangeException(nameof(settings.ShoppingReturnDelayHours));
        long jobs = input.Tours.Count(t => t.Work);
        long shops = input.Tours.Length - jobs;
        long shoppingKeys = shops * shop.Count(x => x > 0) * days;
        long rows = jobs * days * (work.Count(x => x > 0) + back.Count(x => x > 0)) + 2 * shoppingKeys;
        Report.EstimatedBytes = 160 * (jobs * days + shoppingKeys) + 48 * rows
            + 64L * width * input.Queues.Length + 256L * input.Tours.Length + 128L * keys;
        if (Report.EstimatedBytes > budget) throw new InvalidOperationException("Activity schedules exceed the run memory budget.");
        _calendar = Lists<Part>(_earliest == null && _bounds == null ? width : _horizon + 1);
        for (int i = 0; i < input.Tours.Length; i++)
        {
            var t = input.Tours[i];
            byte p = (byte)(t.Work ? 0 : 1);
            Access[] Split((int Link,double Fraction)[] roads, double direct, int destination, int leg)
            {
                var result = new List<Access>();
                if (direct > 0) result.Add(new(-1,direct));
                foreach (var (link,share) in roads)
                    if (share > 0) result.Add(new(index[(link,destination,p,leg)],share));
                if (Math.Abs(result.Sum(x => x.Share) - 1) > 1e-9) throw new InvalidOperationException("Incomplete access split.");
                return result.ToArray();
            }
            _out[i] = Split(t.Roads,t.ZeroRoad,t.Destination,0);
            var ret = input.Routing.Departure(input.Demand.Graph,t.Destination,t.Home);
            _back[i] = Split(ret.Roads,ret.ZeroRoad,t.Home,1);
            Account? owner = null;
            for (int b = 0; b < bins; b++)
            {
                int clock = b % 144;
                if (t.Work && clock == 0 || !t.Work && shop[clock] > 0)
                {
                    owner = new(i,t.Work ? b / 144 : b,t);
                    Accounts.Add(owner);
                    if (t.Work) Report.WorkKeys++; else Report.ShopKeys++;
                }
                double offer = t.Daily * (t.Work ? work : shop)[clock] / _perBin;
                if (offer > 0) _offers[b].Add(new(owner!,offer));
                if (t.Work && back[clock] > 0) _credits[b].Add(new(owner,p,t.Daily * back[clock] / _perBin));
                if (!t.Work && offer > 0)
                {
                    if (b + shift < bins) _credits[b+shift].Add(new(owner,p,offer));
                }
                if (!t.Work && b < shift)
                {
                    double prior = t.Daily * shop[(clock - shift % 144 + 144) % 144] / _perBin;
                    if (prior > 0) _credits[b].Add(new(null,p,prior));
                }
            }
        }
    }

    private void Ready(Account a)
    {
        if (a.Ready || a.Parked <= 0 || a.Unpaid <= 0) return;
        a.Ready = true;
        _ready.Add(a);
    }

    internal void Begin(int step, Action<int,double> offer)
    {
        long mark = Stopwatch.GetTimestamp();
        _step = step;
        _bin = step / _perBin;
        foreach (var item in _offers[_bin])
        {
            var a = item.Owner;
            a.Offered += item.Amount;
            Report.Flows[a.Purpose][_bin].Offered += item.Amount;
            Enqueue(a,0,item.Amount,offer);
        }
        foreach (var c in _credits[_bin])
        {
            ref var f = ref Report.Flows[c.Purpose][_bin];
            f.Due += c.Amount;
            if (c.Owner is not { } a) { f.Prior += c.Amount; continue; }
            a.Due += c.Amount;
            a.Unpaid += c.Amount;
            Ready(a);
        }
        foreach (var a in _ready)
        {
            double paid = Math.Min(a.Parked,a.Unpaid);
            a.Parked -= paid;
            a.Unpaid -= paid;
            a.Released += paid;
            a.Ready = false;
            Report.Flows[a.Purpose][_bin].Released += paid;
            Enqueue(a,1,paid,offer);
        }
        _ready.Clear();
        Report.PeakSources = Math.Max(Report.PeakSources,_sources);
        Report.ScheduleSeconds += Stopwatch.GetElapsedTime(mark).TotalSeconds;
    }

    private void Enqueue(Account a, byte leg, double mass, Action<int,double> offer)
    {
        var access = (leg == 0 ? _out : _back)[a.Tour];
        double left = mass;
        for (int i = 0; i < access.Length; i++)
        {
            var (q,share) = access[i];
            double x = i == access.Length-1 ? left : Math.Min(left,mass * share);
            left -= x;
            if (x == 0) continue;
            if (q < 0) { _direct.Add((a,leg,x)); continue; }
            var list = _waiting[q];
            int j = list.Count - 1;
            while (j >= 0 && list[j].Owner != a) j--;
            if (j >= 0) list[j] = new(a,list[j].Amount+x);
            else { list.Add(new(a,x)); _sources++; }
            if (leg == 0) a.OutQueue += x; else a.BackQueue += x;
            offer(q,x);
        }
    }

    private void Park(Account owner, double mass)
    {
        owner.Attributed += mass;
        owner.Parked += mass;
        _assigned[owner.Destination*4 + owner.Purpose*2] += mass;
        Ready(owner);
    }

    private void Admit(int q, double grant)
    {
        var list = _waiting[q];
        double available = 0;
        foreach (var part in list) available += part.Amount;
        if (grant > available + 1e-9) throw new InvalidOperationException($"Duplicate grant for queue {q} at {_step}");
        double remaining = grant;
        int live = 0;
        bool outbound = _input.Queues[q].Leg == 0;
        for (int i = 0; i < list.Count; i++)
        {
            var (a,stock) = list[i];
            double x = grant >= available ? stock : Math.Min(stock,i == list.Count-1 ? remaining : Math.Min(remaining,grant * (stock / available)));
            remaining -= x;
            if (stock > x) list[live++] = new(a,stock-x);
            if (x == 0) continue;
            if (outbound)
            {
                a.OutQueue -= x;
                a.Admitted += x;
                double left = x;
                while (left > 0)
                {
                    var (entry,portion) = _bounds?[q]?.Next(_step,_horizon,left) ?? (_step,left);
                    int tick = _earliest?.Invoke(q,entry) ?? entry+_delay[q];
                    if (tick >= _horizon) break; // Still outstanding at the end of the simulated horizon.
                    _calendar[tick % _calendar.Length].Add(new(a,portion));
                    _pending++;
                    left -= portion;
                }
            }
            else { a.BackQueue -= x; a.BackAdmitted += x; }
        }
        _sources -= list.Count-live;
        if (list.Count > live) list.RemoveRange(live,list.Count-live);
        if (Math.Abs(remaining) > 1e-9) throw new InvalidOperationException("Unallocated source grant.");
    }

    internal void Grant(BoundaryEvent e)
    {
        int key = e.Destination * 4 + e.Purpose * 2 + e.Leg;
        ref var f = ref Report.Flows[e.Purpose][_bin];
        double x = e.Vehicles;
        Report.Grants++;
        if (e.Kind == BoundaryKind.Admission)
        {
            Admit(e.Slot,x);
            Report.SourceGrants[e.Slot] += x;
            _admitted[key] += x;
            if (e.Leg == 0) f.Admitted += x; else f.BackAdmitted += x;
        }
        else
        {
            _actual[key] += x;
            Report.SinkGrants[4*e.AccessLink+2*e.Purpose+e.Leg] += x;
            if (e.Leg == 1) f.Home += x;
            else
            {
                f.Arrived += x;
                var group = _pools[key];
                if (group.Arriving == 0 && group.Unassigned == 0) _touched.Add(group);
                group.Arriving += x;
            }
        }
        _observer?.Invoke(e);
    }

    internal void Commit(double end, Action<int,double> complete)
    {
        foreach (var (a,leg,x) in _direct)
        {
            ref var f = ref Report.Flows[a.Purpose][_bin];
            int d = leg == 0 ? a.Destination : a.Home;
            int k = d*4+a.Purpose*2+leg;
            complete(k,x);
            _actual[k] += x;
            _admitted[k] += x;
            if (leg == 0)
            {
                a.Admitted += x; f.Admitted += x; f.DirectOut += x; f.Arrived += x;
                Park(a,x);
            }
            else { a.BackAdmitted += x; f.BackAdmitted += x; f.Home += x; f.DirectBack += x; }
            _observer?.Invoke(new(BoundaryKind.DirectArrival,end,-1,d,a.Purpose,leg,x,Step:_step,Tour:a.Tour));
        }
        _direct.Clear();
        Report.PeakDue = Math.Max(Report.PeakDue,_pending);
        var due = _calendar[_step % _calendar.Length];
        foreach (var (a,x) in due)
        {
            var pool = _pools[a.Destination*4+a.Purpose*2];
            if (a.Eligible == 0) pool.Active.Add(a);
            a.Eligible += x;
        }
        _pending -= due.Count;
        due.Clear();
        int retries = 0;
        for (int i = 0; i < _touched.Count; i++)
        {
            var pool = _touched[i];
            Allocate(pool);
            if (pool.Unassigned > 0) _touched[retries++] = pool;
        }
        _touched.RemoveRange(retries,_touched.Count-retries);
    }

    private void Allocate(Pool pool)
    {
        var list = pool.Active;
        double total = 0;
        bool mixed = false;
        foreach (var a in list)
        {
            total += a.Eligible;
            mixed |= a.Home != list[0].Home;
        }
        if (pool.Arriving > 0)
        {
            Report.Groups++;
            if (mixed) { Report.MixedGroups++; Report.MixedMass += pool.Arriving; }
        }
        Report.ClaimVisits += list.Count;
        double target = pool.Unassigned + pool.Arriving;
        pool.Arriving = 0;
        double left = Math.Min(total,target);
        pool.Unassigned = target-left;
        if (pool.Unassigned > 0)
        {
            Report.GuardShortfalls++;
            Report.MaxUnassigned = Math.Max(Report.MaxUnassigned,pool.Unassigned);
            if (pool.Unassigned > 1e-7) throw new InvalidOperationException($"Insufficient causal claims at {_step}: {pool.Unassigned}");
        }
        int live = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            double weight = a.Eligible;
            double x = target >= total ? weight : Math.Min(weight,i == list.Count-1 ? left : Math.Min(left,target * (weight / total)));
            left -= x;
            a.Eligible -= x;
            if (x > 0) Park(a,x);
            if (a.Eligible > 0) list[live++] = a;
        }
        if (live < list.Count) list.RemoveRange(live,list.Count-live);
        if (left > 0) pool.Unassigned += left;
    }

    private ActivityFlow Sum(int first)
    {
        ActivityFlow sum = default;
        foreach (var purpose in Report.Flows)
            for (int i = first; i <= _bin; i++)
            {
                ref var f = ref purpose[i];
                sum.Offered += f.Offered; sum.Admitted += f.Admitted; sum.Arrived += f.Arrived;
                sum.Due += f.Due; sum.Prior += f.Prior; sum.Released += f.Released;
                sum.BackAdmitted += f.BackAdmitted; sum.Home += f.Home;
                sum.DirectOut += f.DirectOut; sum.DirectBack += f.DirectBack;
            }
        return sum;
    }

    private void Balance(double expected, double actual, string label, double scale)
    {
        double gap = Math.Abs(expected-actual);
        Report.MaxBalanceError = Math.Max(Report.MaxBalanceError,gap);
        if (!(gap <= LinkTolerance.Network(scale)))
            throw new InvalidOperationException($"{label} step {_step}: {expected:R} vs {actual:R}");
    }

    internal void Audit(double[] offers, double[] arrivals, double[] sources, bool endBin)
    {
        double parked = 0, unpaid = 0, future = 0, unassigned = 0;
        double qo = 0, qb = 0, road = 0, back = 0;
        var pending = Report.PendingByKey;
        var eligible = Report.EligibleByKey;
        foreach (var a in Accounts)
        {
            double gap = Math.Max(Math.Abs(a.Offered-a.Admitted-a.OutQueue),Math.Abs(a.Released-a.BackAdmitted-a.BackQueue));
            gap = Math.Max(gap,Math.Max(Math.Abs(a.Parked+a.Released-a.Attributed),Math.Abs(a.Unpaid+a.Released-a.Due)));
            gap = Math.Max(gap,Math.Max(a.Attributed-a.Admitted,Math.Max(a.BackAdmitted-a.Released,a.Released-a.Due)));
            if (!(gap <= LinkTolerance.Network(a.Offered)) || a.Parked < 0 || a.Unpaid < 0)
                throw new InvalidOperationException($"Tour {a.Tour}/{a.Cohort} at {_step}: {gap}");
            Report.MaxKeyError = Math.Max(Report.MaxKeyError,gap);
            parked += a.Parked;
            unpaid += a.Unpaid;
            future += Math.Max(0,a.Offered-a.Due);
        }
        for (int q = 0; q < sources.Length; q++)
        {
            double stock = 0;
            foreach (var part in _waiting[q]) stock += part.Amount;
            Balance(sources[q],stock,"Access stock",sources[q]);
            if (_input.Queues[q].Leg == 0) qo += sources[q]; else qb += sources[q];
        }
        for (int k = 0; k < offers.Length; k++)
        {
            double mass = pending[k]+eligible[k];
            Balance(arrivals[k],_actual[k],"Sink events",offers[k]);
            Balance(_admitted[k],mass+arrivals[k],"Admission events",offers[k]);
            if ((k & 1) != 0) { back += mass; continue; }
            road += mass;
            unassigned += _pools[k].Unassigned;
            Balance(arrivals[k],_assigned[k]+_pools[k].Unassigned,"Arrival claims",offers[k]);
        }
        var total = Report.Total = Sum(0);
        var end = Report.End = new(qo,road,parked,unassigned,qb,back,unpaid,future,pending.Sum(),eligible.Sum());
        Balance(total.Offered,end.Live+total.Home,"Tour balance",total.Offered);
        Balance(total.Due,total.Prior+total.Released+unpaid,"Credits",total.Due);
        Balance(total.Offered+total.Released,offers.Sum(),"Physical offers",total.Offered+total.Released);
        if (endBin)
        {
            Report.Inventory[_bin] = end;
            if (_bin+1 == _start) Report.Start = end;
        }
        if (_bin >= _start)
        {
            var window = Report.Window = Sum(_start);
            Balance(Report.Start.Live+window.Offered,end.Live+window.Home,"Window",window.Offered+Report.Start.Live);
            Balance(Report.Start.Unpaid+window.Due,window.Prior+window.Released+unpaid,"Window credits",window.Due+Report.Start.Unpaid);
        }
    }
}
