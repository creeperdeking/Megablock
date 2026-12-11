namespace Megablock;

public enum SinkKind
{
    Arrival,
    Activity,
    Home,
}

public sealed class PqLink
{
    public double Tau { get; init; } = 10d;
    public double Send { get; init; } = double.PositiveInfinity;
    public double Receive { get; init; } = double.PositiveInfinity;
    public double Storage { get; init; } = double.PositiveInfinity;
}

public sealed class PqMove
{
    public int FromLink { get; init; }
    public int ToLink { get; init; } = -1;
    public double Probability { get; init; } = 1d;
    public int Group { get; init; } = -1;
    public RateInterval[] Cap { get; init; } = Array.Empty<RateInterval>();
    public double OpenCap { get; init; } = double.PositiveInfinity;
    public SinkKind Sink { get; init; } = SinkKind.Arrival;
    public int ReturnSource { get; init; } = -1;
    public double CreditDelay { get; init; } = 10d;
}

public sealed class PqSource
{
    public int ToLink { get; init; } = -1;
    public RateInterval[] Offer { get; init; } = Array.Empty<RateInterval>();
    public double Cap { get; init; } = double.PositiveInfinity;
    public bool Endogenous { get; init; }
}

public sealed class PqGroup
{
    public RateInterval[] Cap { get; init; } = Array.Empty<RateInterval>();
    public double OpenCap { get; init; } = double.PositiveInfinity;
}

public sealed class ProfileRun
{
    public StudyClaim Claim { get; init; }
    public double Horizon { get; init; }
    public double Offered { get; init; }
    public double Arrived { get; init; }
    public double Home { get; init; }
    public double Parked { get; init; }
    public double SourceQueue { get; init; }
    public double ExitQueue { get; init; }
    public double InTransit { get; init; }
    public double QueueArea { get; init; }
    public double SourceWait { get; init; }
    public double TransitExposure { get; init; }
    public double Residual { get; init; }
    public int Events { get; init; }
    public int Drains { get; init; }
    public int Allocations { get; init; }
    public bool StorageExceeded { get; init; }
    public bool NegativeStock { get; init; }
    public bool Partial { get; init; }
    public double ClosureServed { get; init; }
    public double Seconds { get; init; }
    public double[] PeakQueue { get; init; } = Array.Empty<double>();
    public double[] Served { get; init; } = Array.Empty<double>();
    public double[] EndQueue { get; init; } = Array.Empty<double>();
    public string[] Flags { get; init; } = Array.Empty<string>();
    public List<(double Time, double Cumulative)> ArrivalKnots { get; init; } = new();
    public List<(double Time, double Cumulative)> HomeKnots { get; init; } = new();

    public double CumulativeAt(IReadOnlyList<(double Time, double Cumulative)> knots, double time)
    {
        if (knots.Count == 0 || time <= knots[0].Time)
            return 0d;
        for (var index = 1; index < knots.Count; index++)
        {
            var right = knots[index];
            if (time > right.Time)
                continue;
            var left = knots[index - 1];
            var span = right.Time - left.Time;
            if (span <= 0d)
                return right.Cumulative;
            var share = (time - left.Time) / span;
            return left.Cumulative + (right.Cumulative - left.Cumulative) * share;
        }

        return knots[^1].Cumulative;
    }
}

/// <summary>
/// Experimental point-queue loader. Virtual queues have unlimited storage and no backward wave.
/// A result from this type is not physical occupancy and is not an LTM run.
/// </summary>
public sealed class PointQueueNetwork
{
    public double Horizon { get; init; } = 86400d;
    public List<PqLink> Links { get; } = new();
    public List<PqMove> Moves { get; } = new();
    public List<PqSource> Sources { get; } = new();
    public List<PqGroup> Groups { get; } = new();

    public ProfileRun Run() => new Engine(this).Execute();

    private sealed class Lane
    {
        public int FromLink;
        public int ToLink = -1;
        public int Group = -1;
        public int Source = -1;
        public bool IsSource;
        public bool Endogenous;
        public double Share = 1d;
        public double Cap = double.PositiveInfinity;
        public double PoolCap = double.PositiveInfinity;
        public double Q, A, G, Area, Served, PrevG, Request, Peak;
        public int Gen;
        public SinkKind Sink;
        public int ReturnSource = -1;
        public double CreditDelay = 10d;
    }

    private sealed class Engine
    {
        private readonly PointQueueNetwork _spec;
        private readonly double _horizon;
        private readonly Lane[] _lanes;
        private readonly Lane[][] _fromMoves;
        private readonly List<Lane>[] _pools;
        private readonly int[] _poolKeys;
        private readonly List<Lane>[] _into;
        private readonly double[] _entry;
        private readonly double[] _mature;
        private readonly double[] _transit;
        private readonly double[] _transitArea;
        private readonly double[] _groupCap;
        private readonly List<Event> _heap = new();
        private readonly List<(double Time, double Cumulative)> _arrived = new() { (0d, 0d) };
        private readonly List<(double Time, double Cumulative)> _home = new() { (0d, 0d) };
        private readonly List<string> _flags = new() { "SPILLBACK_OMITTED", "VIRTUAL_QUEUE_NOT_OCCUPANCY" };
        private int _seq, _events, _drains, _allocations;
        private double _now, _offered, _arrivedMass, _homeMass, _parked, _closure, _dust;
        private bool _negative, _storage, _partial;
        private const int EventGuard = 500_000;

        public Engine(PointQueueNetwork spec)
        {
            _spec = spec;
            _horizon = spec.Horizon;
            if (!( _horizon > 0d) || _horizon > 86400d * 2d)
                throw new ArgumentException("The profile horizon must be positive and at most two days.");
            foreach (var link in spec.Links)
            {
                if (!double.IsFinite(link.Tau) || link.Tau <= 1e-6)
                    throw new ArgumentException("Each link needs a positive free-flow travel time.");
            }

            var lanes = new List<Lane>();
            for (var index = 0; index < spec.Sources.Count; index++)
            {
                var source = spec.Sources[index];
                if (source.Endogenous && source.Offer.Length != 0)
                    throw new ArgumentException("An endogenous return source cannot carry an exogenous offer.");
                lanes.Add(new Lane
                {
                    IsSource = true,
                    Source = index,
                    Endogenous = source.Endogenous,
                    ToLink = source.ToLink,
                    PoolCap = SourceCap(source),
                    Sink = SinkKind.Arrival,
                });
            }

            var grouped = spec.Moves.Select((move, index) => (move, index)).GroupBy(item => item.move.FromLink);
            var shares = new double[spec.Moves.Count];
            foreach (var group in grouped)
            {
                if ((uint)group.Key >= (uint)spec.Links.Count)
                    throw new ArgumentException("A movement leaves a link that does not exist.");
                var members = group.OrderBy(item => item.index).ToArray();
                var sum = 0d;
                for (var index = 0; index < members.Length - 1; index++)
                {
                    shares[members[index].index] = members[index].move.Probability;
                    sum += members[index].move.Probability;
                }

                shares[members[^1].index] = members.Length == 1 ? 1d : 1d - sum;
            }

            for (var index = 0; index < spec.Links.Count; index++)
            {
                if (!spec.Moves.Any(move => move.FromLink == index))
                    throw new ArgumentException($"Link {index} has no legal movement.");
            }

            for (var index = 0; index < spec.Moves.Count; index++)
            {
                var move = spec.Moves[index];
                if (move.ReturnSource >= 0)
                {
                    if (move.CreditDelay <= 0d)
                        throw new ArgumentException("A return credit needs a positive delay.");
                    if ((uint)move.ReturnSource >= (uint)spec.Sources.Count || !spec.Sources[move.ReturnSource].Endogenous)
                        throw new ArgumentException("A return credit must name an endogenous source.");
                }

                lanes.Add(new Lane
                {
                    FromLink = move.FromLink,
                    ToLink = move.ToLink,
                    Group = move.Group,
                    Share = shares[index],
                    Sink = move.ToLink >= 0 ? SinkKind.Arrival : move.Sink,
                    ReturnSource = move.ReturnSource,
                    CreditDelay = move.CreditDelay,
                    PoolCap = spec.Links[move.FromLink].Send,
                });
            }

            _lanes = lanes.ToArray();
            _fromMoves = new Lane[spec.Links.Count][];
            for (var link = 0; link < spec.Links.Count; link++)
                _fromMoves[link] = _lanes.Where(lane => !lane.IsSource && lane.FromLink == link).ToArray();
            var pools = new Dictionary<int, List<Lane>>();
            foreach (var lane in _lanes)
            {
                var key = lane.IsSource ? -lane.Source - 1 : lane.FromLink;
                if (!pools.TryGetValue(key, out var list))
                    pools[key] = list = new List<Lane>();
                list.Add(lane);
            }

            _poolKeys = pools.Keys.ToArray();
            Array.Sort(_poolKeys);
            _pools = _poolKeys.Select(key => pools[key]).ToArray();
            _into = new List<Lane>[spec.Links.Count];
            for (var link = 0; link < _into.Length; link++)
                _into[link] = new List<Lane>();
            foreach (var lane in _lanes)
            {
                if ((uint)lane.ToLink < (uint)_into.Length)
                    _into[lane.ToLink].Add(lane);
            }

            _entry = new double[spec.Links.Count];
            _mature = new double[spec.Links.Count];
            _transit = new double[spec.Links.Count];
            _transitArea = new double[spec.Links.Count];
            _groupCap = new double[spec.Groups.Count];
        }

        public ProfileRun Execute()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Schedule();
            Flush(0d);
            var now = 0d;
            while (_heap.Count > 0 && _events < EventGuard)
            {
                var next = _heap[0];
                if (next.Time >= _horizon - 1e-12)
                    break;
                Integrate(now, next.Time);
                now = next.Time;
                Flush(now);
            }

            if (_events >= EventGuard)
            {
                _partial = true;
                _flags.Add("EVENT_GUARD");
            }
            else
            {
                Integrate(now, _horizon);
            }

            var sourceQueue = 0d;
            var exitQueue = 0d;
            var sourceWait = 0d;
            var queueArea = 0d;
            var served = new double[_lanes.Length];
            var endQueue = new double[_lanes.Length];
            var peak = new double[_lanes.Length];
            for (var index = 0; index < _lanes.Length; index++)
            {
                var lane = _lanes[index];
                served[index] = lane.Served;
                endQueue[index] = lane.Q;
                peak[index] = Math.Max(lane.Peak, lane.Q);
                if (lane.IsSource)
                {
                    sourceQueue += lane.Q;
                    sourceWait += lane.Area;
                }
                else
                {
                    exitQueue += lane.Q;
                    queueArea += lane.Area;
                }
            }

            var transit = _transit.Sum();
            var stock = sourceQueue + exitQueue + transit + _parked + _arrivedMass + _homeMass;
            var residual = stock - _offered + _dust;
            if (_storage)
                _flags.Add("STORAGE_UNREPRESENTED");
            var activity = _spec.Moves.Any(move => move.Sink == SinkKind.Activity || move.ReturnSource >= 0);
            return new ProfileRun
            {
                Claim = activity ? StudyClaim.CompleteDayVirtual : StudyClaim.ExogenousLegs,
                Horizon = _horizon,
                Offered = _offered,
                Arrived = _arrivedMass,
                Home = _homeMass,
                Parked = _parked,
                SourceQueue = sourceQueue,
                ExitQueue = exitQueue,
                InTransit = transit,
                QueueArea = queueArea,
                SourceWait = sourceWait,
                TransitExposure = _transitArea.Sum(),
                Residual = residual,
                Events = _events,
                Drains = _drains,
                Allocations = _allocations,
                StorageExceeded = _storage,
                NegativeStock = _negative,
                Partial = _partial,
                ClosureServed = _closure,
                Seconds = clock.Elapsed.TotalSeconds,
                PeakQueue = peak,
                Served = served,
                EndQueue = endQueue,
                Flags = _flags.Distinct().ToArray(),
                ArrivalKnots = _arrived,
                HomeKnots = _home,
            };
        }

        private void Schedule()
        {
            for (var index = 0; index < _spec.Sources.Count; index++)
            {
                if (_spec.Sources[index].Endogenous)
                    continue;
                foreach (var piece in _spec.Sources[index].Offer)
                {
                    if (piece.Start >= _horizon || piece.Rate == 0d)
                        continue;
                    Push(Math.Max(0d, piece.Start), Kind.Offer, index, 0, piece.Rate);
                    if (piece.End < _horizon)
                        Push(piece.End, Kind.Offer, index, 0, -piece.Rate);
                }
            }

            for (var index = 0; index < _spec.Moves.Count; index++)
                ScheduleLevel(_spec.Moves[index].Cap, _spec.Moves[index].OpenCap, Kind.Cap, index);
            for (var index = 0; index < _spec.Groups.Count; index++)
                ScheduleLevel(_spec.Groups[index].Cap, _spec.Groups[index].OpenCap, Kind.GroupCap, index);
        }

        private void ScheduleLevel(RateInterval[] pieces, double open, Kind kind, int id)
        {
            var times = new SortedSet<double> { 0d };
            foreach (var piece in pieces)
            {
                if (piece.Start > 0d && piece.Start < _horizon)
                    times.Add(piece.Start);
                if (piece.End > 0d && piece.End < _horizon)
                    times.Add(piece.End);
            }

            double? previous = null;
            foreach (var time in times)
            {
                var rate = open;
                foreach (var piece in pieces)
                {
                    if (time >= piece.Start && time < piece.End)
                        rate = piece.Rate;
                }

                if (previous is double prior && prior == rate)
                    continue;
                Push(time, kind, id, 0, rate);
                previous = rate;
            }
        }

        private void Flush(double time)
        {
            _now = time;
            var batch = new List<Event>();
            while (_heap.Count > 0 && _heap[0].Time <= time + 1e-9)
                batch.Add(Pop());
            if (batch.Count == 0 && time > 0d)
                return;
            batch.Sort(static (left, right) =>
            {
                var compare = left.Kind.CompareTo(right.Kind);
                return compare != 0 ? compare : left.Seq.CompareTo(right.Seq);
            });
            foreach (var item in batch)
                Apply(item);
            Commit();
        }

        private void Apply(Event item)
        {
            _events++;
            switch (item.Kind)
            {
                case Kind.Mature:
                    _mature[item.Id] += item.Value;
                    var moved = 0d;
                    var exits = _fromMoves[item.Id];
                    for (var index = 0; index < exits.Length; index++)
                    {
                        var part = index == exits.Length - 1 ? item.Value - moved : item.Value * exits[index].Share;
                        exits[index].A += part;
                        moved += part;
                    }

                    break;
                case Kind.Offer:
                    _lanes[item.Id].A += item.Value;
                    break;
                case Kind.Cap:
                    MoveLane(item.Id).Cap = item.Value;
                    break;
                case Kind.GroupCap:
                    _groupCap[item.Id] = item.Value;
                    break;
                case Kind.Drain:
                    _drains++;
                    var lane = _lanes[item.Id];
                    if (lane.Gen != item.Gen)
                        break;
                    if (lane.Q <= 1e-8)
                        lane.Q = 0d;
                    else
                        _flags.Add("DRAIN_MISSED");
                    break;
            }
        }

        private void Commit()
        {
            for (var pass = 0; pass < 4; pass++)
            {
                Allocate();
                if (!ClearTiny())
                    break;
            }

            var proposed = new double[_entry.Length];
            foreach (var lane in _lanes)
            {
                if ((uint)lane.ToLink < (uint)proposed.Length)
                    proposed[lane.ToLink] += lane.G;
            }

            for (var link = 0; link < proposed.Length; link++)
            {
                var delta = proposed[link] - _entry[link];
                if (Math.Abs(delta) <= 1e-12)
                    continue;
                _entry[link] = proposed[link];
                Push(_now + _spec.Links[link].Tau, Kind.Mature, link, 0, delta);
            }

            foreach (var lane in _lanes)
            {
                if (lane.IsSource || lane.ReturnSource < 0)
                    continue;
                var delta = lane.G - lane.PrevG;
                lane.PrevG = lane.G;
                if (Math.Abs(delta) > 1e-12)
                    Push(_now + lane.CreditDelay, Kind.Offer, lane.ReturnSource, 0, delta);
            }
        }

        private bool ClearTiny()
        {
            var again = false;
            foreach (var lane in _lanes)
            {
                lane.Gen++;
                if (!(lane.G > lane.A + 1e-15) || !(lane.Q > 0d))
                    continue;
                var span = lane.Q / (lane.G - lane.A);
                if (span < 1e-8)
                {
                    _dust += lane.Q;
                    lane.Q = 0d;
                    again = true;
                }
                else
                {
                    Push(_now + span, Kind.Drain, IndexOf(lane), lane.Gen, 0d);
                }
            }

            return again;
        }

        private void Allocate()
        {
            _allocations++;
            foreach (var lane in _lanes)
                lane.Request = 0d;
            for (var pool = 0; pool < _pools.Length; pool++)
            {
                var members = _pools[pool];
                var queued = 0d;
                foreach (var lane in members)
                    queued += lane.Q;
                var cap = members[0].PoolCap;
                var finite = double.IsFinite(cap);
                var sum = 0d;
                foreach (var lane in members)
                {
                    if (queued <= 1e-15)
                        lane.Request = Math.Max(0d, lane.A);
                    else if (finite)
                        lane.Request = Math.Max(0d, lane.A) + cap * lane.Q / queued;
                    else
                        lane.Request = Math.Max(0d, lane.A) + lane.Q / 1e-3;
                    sum += lane.Request;
                }

                if (finite && sum > cap && sum > 0d)
                {
                    var scale = cap / sum;
                    foreach (var lane in members)
                        lane.Request *= scale;
                }
            }

            foreach (var lane in _lanes)
            {
                if (!lane.IsSource && lane.Cap <= 0d)
                    lane.Request = 0d;
                else if (!lane.IsSource && double.IsFinite(lane.Cap) && lane.Request > lane.Cap)
                    lane.Request = lane.Cap;
            }

            for (var group = 0; group < _groupCap.Length; group++)
            {
                var cap = _groupCap[group];
                if (!double.IsFinite(cap))
                    continue;
                var members = _lanes.Where(lane => !lane.IsSource && lane.Group == group).ToArray();
                var sum = members.Sum(lane => lane.Request);
                if (sum > cap && sum > 0d)
                {
                    var scale = Math.Max(0d, cap) / sum;
                    foreach (var lane in members)
                        lane.Request *= scale;
                }
            }

            for (var link = 0; link < _into.Length; link++)
            {
                var cap = _spec.Links[link].Receive;
                if (!double.IsFinite(cap))
                    continue;
                var sum = _into[link].Sum(lane => lane.Request);
                if (sum > cap && sum > 0d)
                {
                    var scale = Math.Max(0d, cap) / sum;
                    foreach (var lane in _into[link])
                        lane.Request *= scale;
                }
            }

            foreach (var lane in _lanes)
            {
                if (lane.Q <= 1e-12 && lane.Request > lane.A)
                    lane.Request = Math.Max(0d, lane.A);
                lane.G = Math.Max(0d, lane.Request);
            }
        }

        private void Integrate(double start, double end)
        {
            var span = end - start;
            if (span <= 1e-15)
                return;
            foreach (var lane in _lanes)
            {
                var next = lane.Q + (lane.A - lane.G) * span;
                if (next < -1e-7)
                    _negative = true;
                if (next < 0d)
                {
                    _dust -= next;
                    next = 0d;
                }

                lane.Area += (lane.Q + next) * span / 2d;
                lane.Served += lane.G * span;
                lane.Peak = Math.Max(lane.Peak, Math.Max(lane.Q, next));
                lane.Q = next;
                if (lane.IsSource && !lane.Endogenous)
                    _offered += Math.Max(0d, lane.A) * span;
                if (!lane.IsSource && lane.Cap <= 1e-15 && lane.G > 0d)
                    _closure += lane.G * span;
            }

            for (var link = 0; link < _transit.Length; link++)
            {
                var next = _transit[link] + (_entry[link] - _mature[link]) * span;
                if (next < -1e-7)
                    _negative = true;
                if (next < 0d)
                {
                    _dust -= next;
                    next = 0d;
                }

                _transitArea[link] += (_transit[link] + next) * span / 2d;
                _transit[link] = next;
                var resident = next;
                foreach (var lane in _fromMoves[link])
                    resident += lane.Q;
                if (double.IsFinite(_spec.Links[link].Storage) && resident > _spec.Links[link].Storage + 1e-6)
                    _storage = true;
            }

            var activity = 0d;
            var release = 0d;
            var arrived = 0d;
            var home = 0d;
            foreach (var lane in _lanes)
            {
                if (lane.IsSource && lane.Endogenous)
                    release += Math.Max(0d, lane.A);
                if (lane.IsSource || lane.ToLink >= 0)
                    continue;
                if (lane.Sink == SinkKind.Home)
                    home += lane.G;
                else if (lane.Sink == SinkKind.Activity)
                    activity += lane.G;
                else
                    arrived += lane.G;
            }

            _parked += (activity - release) * span;
            _arrivedMass += arrived * span;
            _homeMass += home * span;
            _arrived.Add((end, _arrivedMass));
            _home.Add((end, _homeMass));
        }

        private Lane MoveLane(int move) => _lanes[_spec.Sources.Count + move];

        private int IndexOf(Lane lane)
        {
            for (var index = 0; index < _lanes.Length; index++)
            {
                if (ReferenceEquals(_lanes[index], lane))
                    return index;
            }

            return 0;
        }

        private double SourceCap(PqSource source)
        {
            if (double.IsFinite(source.Cap))
                return source.Cap;
            if ((uint)source.ToLink < (uint)_spec.Links.Count && double.IsFinite(_spec.Links[source.ToLink].Receive))
                return _spec.Links[source.ToLink].Receive;
            return double.PositiveInfinity;
        }

        private void Push(double time, Kind kind, int id, int generation, double value)
        {
            if (time < -1e-9)
                return;
            _heap.Add(new Event(time, ++_seq, kind, id, generation, value));
            var index = _heap.Count - 1;
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (Compare(_heap[index], _heap[parent]) >= 0)
                    break;
                (_heap[index], _heap[parent]) = (_heap[parent], _heap[index]);
                index = parent;
            }
        }

        private Event Pop()
        {
            var root = _heap[0];
            var last = _heap[^1];
            _heap.RemoveAt(_heap.Count - 1);
            if (_heap.Count == 0)
                return root;
            _heap[0] = last;
            var index = 0;
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= _heap.Count)
                    break;
                var right = left + 1;
                var child = right < _heap.Count && Compare(_heap[right], _heap[left]) < 0 ? right : left;
                if (Compare(_heap[index], _heap[child]) <= 0)
                    break;
                (_heap[index], _heap[child]) = (_heap[child], _heap[index]);
                index = child;
            }

            return root;
        }

        private static int Compare(Event left, Event right)
        {
            var compare = left.Time.CompareTo(right.Time);
            if (compare != 0)
                return compare;
            compare = left.Kind.CompareTo(right.Kind);
            return compare != 0 ? compare : left.Seq.CompareTo(right.Seq);
        }

        private readonly record struct Event(double Time, int Seq, Kind Kind, int Id, int Gen, double Value);

        private enum Kind
        {
            Mature = 0,
            Offer = 1,
            Cap = 2,
            GroupCap = 3,
            Drain = 4,
        }
    }
}
