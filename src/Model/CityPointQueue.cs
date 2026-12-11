using System.Diagnostics;

namespace Megablock;

public enum StudyLegMode
{
    OutboundOnly,
    ExogenousBothLegs,
}

/// <summary>
/// Study budgets for one Candidate C load. These defaults were fixed before any city score.
/// </summary>
public sealed class StudyLoadOptions
{
    public double DemandScale { get; init; } = 1d;
    public double HorizonSeconds { get; init; } = 86400d;
    public double ReviewSeconds { get; init; } = 120d;
    public double AbortSeconds { get; init; } = 300d;
    public long IndexedByteLimit { get; init; } = 512L * 1024 * 1024;
    public long WorkingSetLimit { get; init; } = 1536L * 1024 * 1024;
    public long EventLimit { get; init; } = 100_000_000;
    public int NoProgressLimit { get; init; } = 10_000;
    /// <summary>Replaces compiled bin rates. Used by short fixtures. Direct rates still come from the input.</summary>
    public RateInterval[][]? SourceRates { get; init; }
}

/// <summary>
/// One exogenous point-queue load. Unreached bin samples stay NaN. A measured zero is 0.
/// Queues are virtual and do not spill back.
/// </summary>
public sealed class StudyLoadResult
{
    public string Status { get; set; } = "NOT_RUN";
    public string Reason { get; set; } = "";
    public string MixPolicy { get; set; } = CityPointQueue.MixPolicy;
    public double CutoffSeconds { get; set; }
    public double LastBoundarySeconds { get; set; }
    public double OfferedRoad { get; set; }
    public double OfferedDirect { get; set; }
    public double Arrived { get; set; }
    public double SourceHeld { get; set; }
    public double Transit { get; set; }
    public double VirtualWaiting { get; set; }
    public double Exposure { get; set; }
    public double VirtualWait { get; set; }
    public double SourceWait { get; set; }
    public double TransitExposure { get; set; }
    public double Residual { get; set; }
    public double Created { get; set; }
    public double CreatedSource { get; set; }
    public double CreatedVirtual { get; set; }
    public double CreatedTransit { get; set; }
    public string FirstNegative { get; set; } = "";
    public double MaxGrantExcess { get; set; }
    public bool NegativeStock { get; set; }
    public bool StorageRisk { get; set; }
    public bool ReviewHit { get; set; }
    public long PoppedEvents { get; set; }
    public long PendingEvents { get; set; }
    public long UniqueTimestamps { get; set; }
    public long Coalesced { get; set; }
    public long GeneratedSegments { get; set; }
    public long StaleDrains { get; set; }
    public long MissedDrains { get; set; }
    public long Allocations { get; set; }
    public long FastCommits { get; set; }
    public long PoolEvaluations { get; set; }
    public long CommodityVisits { get; set; }
    public long Unrouted { get; set; }
    public int PeakPending { get; set; }
    public int PeakActiveKeys { get; set; }
    public int MaxSameTime { get; set; }
    public int SlowestBin { get; set; } = -1;
    public double SlowestBinSeconds { get; set; }
    public double SecondsTo9 { get; set; } = double.NaN;
    public double SecondsTo18 { get; set; } = double.NaN;
    public double LoadingSeconds { get; set; }
    public double SetupSeconds { get; set; }
    public long EstimatedBytes { get; set; }
    public long PeakWorkingSet { get; set; }
    public int SlotCount { get; set; }
    public int SourceCount { get; set; }
    public int LinkCount { get; set; }
    public double[] OfferedByBucket { get; set; } = new double[4];
    public double[] ArrivedByBucket { get; set; } = new double[4];
    public double[] DirectByBucket { get; set; } = new double[4];
    public double[] SourceWaitByBucket { get; set; } = new double[4];
    public double[] VirtualWaitByBucket { get; set; } = new double[4];
    public double[] EndSourceByBucket { get; set; } = new double[4];
    public double[] EndVirtualByBucket { get; set; } = new double[4];
    public double[] SourceArea { get; set; } = Array.Empty<double>();
    public double[] BinOffered { get; set; } = Array.Empty<double>();
    public double[] BinArrived { get; set; } = Array.Empty<double>();
    public double[] BinExposure { get; set; } = Array.Empty<double>();
    public double[] BinSource { get; set; } = Array.Empty<double>();
    public double[] BinTransit { get; set; } = Array.Empty<double>();
    public double[] BinVirtual { get; set; } = Array.Empty<double>();
    public int[] TopKeys { get; set; } = Array.Empty<int>();
    public long[] TopVisits { get; set; } = Array.Empty<long>();
    public double EarliestArrival { get; set; } = double.NaN;
    public string[] Limitations { get; set; } = new[] { "NO_SPILLBACK", "VIRTUAL_QUEUE", "EXOGENOUS_OFFERS" };
}

/// <summary>
/// Exogenous point-queue loader on a compiled physical input.
/// Service order matches the fixture loader: pool, signal group, receiver, then the empty-queue clamp.
/// The queue mix is refreshed at every committed timestamp. That is the fixture loader's rule, not a 600 s freeze.
/// </summary>
public static class CityPointQueue
{
    public const string MixPolicy =
        "Event-driven proportional mix, refreshed at every committed timestamp. Inherited from the point-queue loader. Not a 600 s frozen mix.";

    private const byte Mature = 1;
    private const byte Offer = 2;
    private const byte Cap = 3;
    private const byte DrainComm = 4;
    private const byte DrainSource = 5;

    public static StudyLoadResult Load(PhysicalRunInput input, StudyLoadOptions? options = null) =>
        new Engine(input, options ?? new StudyLoadOptions()).Run();

    private readonly struct Ev
    {
        public readonly double T;
        public readonly int Seq;
        public readonly byte Kind;
        public readonly int Id;
        public readonly int Gen;
        public readonly double Value;
        public Ev(double time, int seq, byte kind, int id, int gen, double value)
        {
            T = time;
            Seq = seq;
            Kind = kind;
            Id = id;
            Gen = gen;
            Value = value;
        }
    }

    private sealed class Engine
    {
        private readonly PhysicalRunInput _input;
        private readonly StudyLoadOptions _options;
        private readonly StudyLoadResult _result;
        private readonly double _horizon;
        private readonly double _scale;
        private readonly int _slots;
        private readonly int _sources;
        private readonly int _links;
        private readonly double[] _tau;
        private readonly double[] _sendCap;
        private readonly double[] _recvCap;
        private readonly double[] _storage;
        private readonly double[] _q;
        private readonly double[] _a;
        private readonly double[] _g;
        private readonly double[] _request;
        private readonly double[] _area;
        private readonly int[] _gen;
        private readonly int[] _stamp;
        private readonly long[] _visits;
        private readonly int[] _bucket;
        private readonly double[] _sq;
        private readonly double[] _sa;
        private readonly double[] _sg;
        private readonly double[] _srequest;
        private readonly double[] _sarea;
        private readonly int[] _sgen;
        private readonly int[] _sstamp;
        private readonly int[] _sbucket;
        private readonly double[] _transit;
        private readonly double[] _transitArea;
        private readonly double[] _entry;
        private readonly double[] _mature;
        private readonly double[] _poolGrant;
        private readonly double[] _groupCap;
        private readonly double[] _groupSumA;
        private readonly double[] _groupGrant;
        private readonly int[][] _groupMembers;
        private readonly int[][] _intoComm;
        private readonly int[][] _intoSource;
        private readonly double[,] _direct;
        private readonly bool[] _poolMark;
        private readonly bool[] _recvMark;
        private readonly bool[] _groupMark;
        private readonly bool[] _sourceMark;
        private readonly List<int> _dirtyPools = new();
        private readonly List<int> _dirtyRecvs = new();
        private readonly List<int> _dirtyGroups = new();
        private readonly List<int> _dirtySources = new();
        private readonly List<int> _recvGrowLinks = new();
        private readonly double[] _recvGrow;
        private readonly List<int> _liveComm = new();
        private readonly List<int> _liveSource = new();
        private readonly List<int> _liveLink = new();
        private readonly int[] _liveCommAt;
        private readonly int[] _liveSourceAt;
        private readonly int[] _liveLinkAt;
        private readonly List<Ev> _batch = new();
        private readonly Stopwatch _setup = new();
        private readonly Stopwatch _load = new();
        private Ev[] _heap;
        private int _count;
        private int _seq;
        private int _batchId;
        private int _backlogged;
        private double _now;
        private double _offered;
        private double _offeredComp;
        private double _arrived;
        private double _arrivedComp;
        private double _directMass;
        private double _created;
        private double _sourceArea;
        private double _virtualArea;
        private bool _stop;
        private bool _clearedTiny;
        private int _sameTime;
        private double _binWall;
        private Process? _process;

        public Engine(PhysicalRunInput input, StudyLoadOptions options)
        {
            _input = input;
            _options = options;
            _result = new StudyLoadResult();
            _horizon = options.HorizonSeconds;
            _scale = options.DemandScale;
            _slots = input.Commodities.Length;
            _sources = input.Queues.Length;
            _links = input.LinkCount;
            _tau = new double[_links];
            _sendCap = new double[_links];
            _recvCap = new double[_links];
            _storage = new double[_links];
            _q = new double[_slots];
            _a = new double[_slots];
            _g = new double[_slots];
            _request = new double[_slots];
            _area = new double[_slots];
            _gen = new int[_slots];
            _stamp = new int[_slots];
            _visits = new long[_slots];
            _bucket = new int[_slots];
            _sq = new double[_sources];
            _sa = new double[_sources];
            _sg = new double[_sources];
            _srequest = new double[_sources];
            _sarea = new double[_sources];
            _sgen = new int[_sources];
            _sstamp = new int[_sources];
            _sbucket = new int[_sources];
            _transit = new double[_links];
            _transitArea = new double[_links];
            _entry = new double[_links];
            _mature = new double[_links];
            _poolGrant = new double[_links];
            _groupCap = new double[_links * 2];
            _groupSumA = new double[_links * 2];
            _groupGrant = new double[_links * 2];
            _groupMembers = new int[_links * 2][];
            _intoComm = new int[_links][];
            _intoSource = new int[_links][];
            _direct = new double[TrafficSettings.Steps, 4];
            _poolMark = new bool[_links];
            _recvMark = new bool[_links];
            _groupMark = new bool[_links * 2];
            _sourceMark = new bool[_sources];
            _liveCommAt = new int[_slots];
            _liveSourceAt = new int[_sources];
            _liveLinkAt = new int[_links];
            Array.Fill(_liveCommAt, -1);
            Array.Fill(_liveSourceAt, -1);
            Array.Fill(_liveLinkAt, -1);
            Array.Fill(_groupCap, double.PositiveInfinity);
            for (var link = 0; link < _links; link++)
            {
                _groupMembers[link * 2] = Array.Empty<int>();
                _groupMembers[link * 2 + 1] = Array.Empty<int>();
                _intoComm[link] = Array.Empty<int>();
                _intoSource[link] = Array.Empty<int>();
            }

            _recvGrow = new double[_links];
            _heap = new Ev[1024];
            _result.BinOffered = Nan();
            _result.BinArrived = Nan();
            _result.BinExposure = Nan();
            _result.BinSource = Nan();
            _result.BinTransit = Nan();
            _result.BinVirtual = Nan();
            _result.SlotCount = _slots;
            _result.SourceCount = _sources;
            _result.LinkCount = _links;
        }

        public StudyLoadResult Run()
        {
            _setup.Start();
            if (_input.Failure != null)
                return Finish("INPUT_REJECTED", _input.Failure, 0d);
            if (!(_horizon > 0d) || !double.IsFinite(_scale) || _scale < 0d)
                return Finish("INPUT_REJECTED", "The horizon and the demand scale must be finite and nonnegative.", 0d);
            var estimate = Estimate(1024);
            if (estimate > _options.IndexedByteLimit)
                return Finish("ABORTED_MEMORY", "Indexed state exceeds the guard before the calendar starts.", 0d);
            BuildTopology();
            if (_stop)
                return Finish(_result.Status, _result.Reason, 0d);
            BuildOffers();
            BuildCaps();
            _setup.Stop();
            _result.SetupSeconds = _setup.Elapsed.TotalSeconds;
            if (_result.SetupSeconds > _options.AbortSeconds)
                return Finish("ABORTED_TIME", "Setup exceeded the loading guard.", 0d);
            _process = Process.GetCurrentProcess();
            var allocated = GC.GetTotalAllocatedBytes(false);
            _load.Start();
            _binWall = 0d;
            Pump();
            _load.Stop();
            _result.LoadingSeconds = _load.Elapsed.TotalSeconds;
            _result.PeakWorkingSet = Math.Max(_result.PeakWorkingSet, _process.WorkingSet64);
            _result.EstimatedBytes = Estimate(_heap.Length);
            _ = allocated;
            if (_result.Status == "NOT_RUN")
                _result.Status = _stop ? _result.Status : "COMPLETED";
            if (_result.Status == "NOT_RUN")
                _result.Status = "COMPLETED";
            return Publish();
        }

        private void BuildTopology()
        {
            var graph = _input.Demand.Graph;
            var commInto = new List<int>[_links];
            var sourceInto = new List<int>[_links];
            var members = new List<int>[_links * 2];
            for (var link = 0; link < _links; link++)
            {
                var edge = graph.Links[link];
                _tau[link] = edge.TimeSeconds;
                var cap = edge.CapacityPerHour / 3600d;
                _sendCap[link] = cap;
                _recvCap[link] = cap;
                _storage[link] = Math.Max(0d, edge.LengthMeters) * IntersectionModel.ThroughLanes * RoadFlow.JamDensityPerLane;
                commInto[link] = new List<int>();
                sourceInto[link] = new List<int>();
                members[link * 2] = new List<int>();
                members[link * 2 + 1] = new List<int>();
            }

            for (var index = 0; index < _slots; index++)
            {
                var commodity = _input.Commodities[index];
                _bucket[index] = commodity.Purpose * 2 + commodity.Leg;
                var next = commodity.Next;
                if (next >= 0)
                {
                    if (!(_tau[next] > 0d))
                    {
                        _stop = true;
                        _result.Status = "INPUT_REJECTED";
                        _result.Reason = "A committed hop has no positive travel time.";
                        return;
                    }

                    commInto[next].Add(index);
                }

                if (commodity.SignalGroup is 1 or 2)
                    members[commodity.Link * 2 + commodity.SignalGroup - 1].Add(index);
            }

            for (var index = 0; index < _sources; index++)
            {
                var source = _input.Queues[index];
                _sbucket[index] = source.Purpose * 2 + source.Leg;
                if ((uint)source.Link >= (uint)_links || !(_tau[source.Link] > 0d))
                {
                    _stop = true;
                    _result.Status = "INPUT_REJECTED";
                    _result.Reason = "A source enters a link with no positive travel time.";
                    return;
                }

                sourceInto[source.Link].Add(index);
            }

            for (var link = 0; link < _links; link++)
            {
                _intoComm[link] = commInto[link].ToArray();
                _intoSource[link] = sourceInto[link].ToArray();
                _groupMembers[link * 2] = members[link * 2].ToArray();
                _groupMembers[link * 2 + 1] = members[link * 2 + 1].ToArray();
            }
        }

        private void BuildOffers()
        {
            if (_options.SourceRates is { } rates)
            {
                if (rates.Length != _sources)
                {
                    _stop = true;
                    _result.Status = "INPUT_REJECTED";
                    _result.Reason = "Source rates do not match the compiled queues.";
                    return;
                }

                for (var source = 0; source < _sources; source++)
                {
                    foreach (var piece in rates[source])
                    {
                        if (!(piece.End > piece.Start) || piece.Rate == 0d || piece.End <= 0d || piece.Start >= _horizon)
                            continue;
                        Push(Math.Max(0d, piece.Start), Offer, source, 0, piece.Rate * _scale);
                        if (piece.End < _horizon)
                            Push(piece.End, Offer, source, 0, -piece.Rate * _scale);
                    }
                }
            }
            else
            {
                var level = new double[_sources];
                var next = new double[_sources];
                var bins = Math.Min(TrafficSettings.Steps, _input.QueueRates.Length);
                for (var bin = 0; bin < bins; bin++)
                {
                    var time = bin * RoadFlow.BinSeconds;
                    if (time >= _horizon)
                        break;
                    Array.Clear(next);
                    var row = _input.QueueRates[bin];
                    for (var index = 0; index < row.Length; index++)
                    {
                        var (queue, rate) = row[index];
                        if ((uint)queue < (uint)_sources)
                            next[queue] += rate * _scale;
                    }

                    for (var source = 0; source < _sources; source++)
                    {
                        var delta = next[source] - level[source];
                        if (Math.Abs(delta) > 1e-15)
                            Push(time, Offer, source, 0, delta);
                        level[source] = next[source];
                    }

                    var direct = _input.DirectRates[bin];
                    for (var index = 0; index < direct.Length; index++)
                    {
                        var item = direct[index];
                        var bucket = item.Purpose * 2 + item.Leg;
                        if ((uint)bucket < 4u)
                            _direct[bin, bucket] += item.PerSecond * _scale;
                    }
                }
            }
        }

        private void BuildCaps()
        {
            for (var link = 0; link < _links; link++)
            {
                for (var group = 1; group <= 2; group++)
                {
                    if (_groupMembers[link * 2 + group - 1].Length == 0)
                        continue;
                    var level = GroupRate(link, group, 0);
                    _groupCap[link * 2 + group - 1] = level;
                    var bins = Math.Min(TrafficSettings.Steps, _input.LeftGreen.Length);
                    for (var bin = 1; bin < bins; bin++)
                    {
                        var time = bin * RoadFlow.BinSeconds;
                        if (time >= _horizon)
                            break;
                        var rate = GroupRate(link, group, bin);
                        if (Math.Abs(rate - level) > 1e-15)
                        {
                            Push(time, Cap, link * 2 + group - 1, 0, rate);
                            level = rate;
                        }
                    }
                }
            }
        }

        private double GroupRate(int link, int group, int bin)
        {
            var green = group == 1 ? _input.LeftGreen[bin][link] : _input.ThroughGreen[bin][link];
            var lanes = group == 1 ? IntersectionModel.LeftTurnLanes : IntersectionModel.ThroughLanes;
            return Math.Max(0d, green) * lanes * IntersectionModel.SaturationFlowPerLane / 3600d;
        }

        private void Pump()
        {
            var rounds = 0;
            while (_count > 0 && !_stop)
            {
                var time = _heap[0].T;
                if (!(time < _horizon))
                    break;
                if (time > _now)
                {
                    Integrate(_now, time);
                    if (_stop)
                        break;
                    rounds = 0;
                }
                else if (++rounds > _options.NoProgressLimit)
                {
                    Abort("ABORTED_NO_PROGRESS", "The same timestamp kept scheduling work.");
                    break;
                }

                _sameTime = Math.Max(_sameTime, rounds);
                _now = time;
                PopBatch(time);
                Apply();
                Commit();
                Guard();
            }

            if (!_stop && _now < _horizon)
                Integrate(_now, _horizon);
        }

        private void PopBatch(double time)
        {
            _batch.Clear();
            while (_count > 0 && _heap[0].T == time)
                _batch.Add(Pop());
            _result.PoppedEvents += _batch.Count;
            _result.UniqueTimestamps++;
            if (_batch.Count > _result.MaxSameTime)
                _result.MaxSameTime = _batch.Count;
            if (_result.PoppedEvents > _options.EventLimit)
                Abort("ABORTED_EVENT_LIMIT", "Popped calendar records exceeded the guard.");
        }

        private void Apply()
        {
            _batchId++;
            var merged = 0;
            for (var index = 0; index < _batch.Count; index++)
            {
                var ev = _batch[index];
                if (ev.Kind == Mature)
                {
                    _a[ev.Id] += ev.Value;
                    _mature[_input.Commodities[ev.Id].Link] += ev.Value;
                    var group = _input.Commodities[ev.Id].SignalGroup;
                    if (group is 1 or 2)
                        _groupSumA[_input.Commodities[ev.Id].Link * 2 + group - 1] += ev.Value;
                    _stamp[ev.Id] = _batchId;
                    _visits[ev.Id]++;
                    TouchComm(ev.Id);
                    TouchLink(_input.Commodities[ev.Id].Link);
                    MarkPool(_input.Commodities[ev.Id].Link);
                    merged++;
                }
                else if (ev.Kind == Offer)
                {
                    _sa[ev.Id] += ev.Value;
                    _sstamp[ev.Id] = _batchId;
                    TouchSource(ev.Id);
                    MarkSource(ev.Id);
                }
            }

            if (merged > 1)
                _result.Coalesced += merged - 1;
            for (var index = 0; index < _batch.Count; index++)
            {
                var ev = _batch[index];
                if (ev.Kind == Cap)
                {
                    _groupCap[ev.Id] = ev.Value;
                    MarkGroup(ev.Id);
                }
                else if (ev.Kind == DrainComm)
                {
                    if (ev.Gen != _gen[ev.Id])
                        _result.StaleDrains++;
                    else
                    {
                        _gen[ev.Id]++;
                        if (_q[ev.Id] <= 1e-8)
                            SetCommodityQ(ev.Id, 0d);
                        else
                            _result.MissedDrains++;
                        _stamp[ev.Id] = _batchId;
                        MarkPool(_input.Commodities[ev.Id].Link);
                    }
                }
                else if (ev.Kind == DrainSource)
                {
                    if (ev.Gen != _sgen[ev.Id])
                        _result.StaleDrains++;
                    else
                    {
                        _sgen[ev.Id]++;
                        if (_sq[ev.Id] <= 1e-8)
                            SetSourceQ(ev.Id, 0d);
                        else
                            _result.MissedDrains++;
                        _sstamp[ev.Id] = _batchId;
                        MarkSource(ev.Id);
                    }
                }
            }
        }

        private void Commit()
        {
            if (_dirtyPools.Count == 0 && _dirtySources.Count == 0 && _dirtyGroups.Count == 0)
                return;
            for (var pass = 0; pass < 4; pass++)
            {
                _clearedTiny = false;
                var full = pass > 0 || _dirtyPools.Count > 512;
                if (!full && _backlogged == 0 && _dirtyGroups.Count == 0 && Fast())
                {
                    _result.FastCommits++;
                    break;
                }

                if (!full)
                    Expand();
                if (full || _dirtyPools.Count > 512)
                    AllocateAll();
                else
                    AllocateClosure();
                if (!_clearedTiny)
                    break;
            }

            ClearMarks();
        }

        private void AllocateClosure()
        {
            foreach (var link in _dirtyPools)
                FillPool(link);
            foreach (var source in _dirtySources)
                FillSource(source);
            foreach (var group in _dirtyGroups)
                ScaleGroup(group);
            foreach (var link in _dirtyRecvs)
                ScaleRecv(link);
            foreach (var link in _dirtyPools)
            {
                var start = _input.LinkCommodityStart[link];
                var count = _input.LinkCommodityCount[link];
                for (var local = 0; local < count; local++)
                    AssignCommodity(start + local);
                NoteExcess(link);
            }

            foreach (var source in _dirtySources)
                AssignSource(source);
            _result.Allocations++;
        }

        private bool Fast()
        {
            var fits = true;
            foreach (var link in _dirtyPools)
            {
                if (_mature[link] > _sendCap[link] + 1e-9)
                    fits = false;
                var start = _input.LinkCommodityStart[link];
                var count = _input.LinkCommodityCount[link];
                for (var local = 0; local < count; local++)
                {
                    var commodity = _input.Commodities[start + local];
                    if (commodity.SignalGroup is 1 or 2)
                    {
                        var group = commodity.Link * 2 + commodity.SignalGroup - 1;
                        if (_groupSumA[group] > _groupCap[group] + 1e-9)
                            fits = false;
                    }

                    if (commodity.Next >= 0)
                        AddGrow(commodity.Next, _a[start + local] - _g[start + local]);
                }
            }

            foreach (var source in _dirtySources)
                AddGrow(_input.Queues[source].Link, _sa[source] - _sg[source]);
            foreach (var link in _recvGrowLinks)
            {
                if (_entry[link] + _recvGrow[link] > _recvCap[link] + 1e-9)
                    fits = false;
                _recvGrow[link] = 0d;
            }

            _recvGrowLinks.Clear();
            if (!fits)
                return false;
            foreach (var link in _dirtyPools)
            {
                var start = _input.LinkCommodityStart[link];
                var count = _input.LinkCommodityCount[link];
                for (var local = 0; local < count; local++)
                {
                    _request[start + local] = Math.Max(0d, _a[start + local]);
                    AssignCommodity(start + local);
                }
            }

            foreach (var source in _dirtySources)
            {
                _srequest[source] = Math.Max(0d, _sa[source]);
                AssignSource(source);
            }

            return true;
        }

        private void AddGrow(int link, double grow)
        {
            if (grow == 0d)
                return;
            if (_recvGrow[link] == 0d)
                _recvGrowLinks.Add(link);
            _recvGrow[link] += grow;
        }

        private void Expand()
        {
            var poolScan = 0;
            var recvScan = 0;
            var groupScan = 0;
            while (poolScan < _dirtyPools.Count || recvScan < _dirtyRecvs.Count || groupScan < _dirtyGroups.Count)
            {
                while (poolScan < _dirtyPools.Count)
                {
                    var link = _dirtyPools[poolScan++];
                    var start = _input.LinkCommodityStart[link];
                    var count = _input.LinkCommodityCount[link];
                    for (var local = 0; local < count; local++)
                    {
                        var commodity = _input.Commodities[start + local];
                        if (commodity.SignalGroup is 1 or 2)
                            MarkGroup(commodity.Link * 2 + commodity.SignalGroup - 1);
                        if (commodity.Next >= 0)
                            MarkRecv(commodity.Next);
                    }
                }

                while (recvScan < _dirtyRecvs.Count)
                {
                    var link = _dirtyRecvs[recvScan++];
                    foreach (var commodity in _intoComm[link])
                        MarkPool(_input.Commodities[commodity].Link);
                    foreach (var source in _intoSource[link])
                        MarkSource(source);
                }

                while (groupScan < _dirtyGroups.Count)
                {
                    var group = _dirtyGroups[groupScan++];
                    foreach (var commodity in _groupMembers[group])
                        MarkPool(_input.Commodities[commodity].Link);
                }
            }
        }

        private void AllocateAll()
        {
            for (var link = 0; link < _links; link++)
            {
                if (_input.LinkCommodityCount[link] > 0)
                    FillPool(link);
            }

            for (var source = 0; source < _sources; source++)
                FillSource(source);
            for (var group = 0; group < _groupMembers.Length; group++)
                ScaleGroup(group);
            for (var link = 0; link < _links; link++)
                ScaleRecv(link);
            for (var index = 0; index < _slots; index++)
                AssignCommodity(index);
            for (var source = 0; source < _sources; source++)
                AssignSource(source);
            _result.Allocations++;
        }

        private void FillPool(int link)
        {
            var start = _input.LinkCommodityStart[link];
            var count = _input.LinkCommodityCount[link];
            if (count <= 0)
                return;
            var queued = 0d;
            for (var local = 0; local < count; local++)
                queued += _q[start + local];
            var cap = _sendCap[link];
            var finite = double.IsFinite(cap);
            var sum = 0d;
            for (var local = 0; local < count; local++)
            {
                var id = start + local;
                var request = queued <= 1e-15
                    ? Math.Max(0d, _a[id])
                    : finite
                        ? Math.Max(0d, _a[id]) + cap * _q[id] / queued
                        : Math.Max(0d, _a[id]) + _q[id] / 1e-3;
                _request[id] = request;
                sum += request;
            }

            if (finite && sum > cap && sum > 0d)
            {
                var scale = cap / sum;
                for (var local = 0; local < count; local++)
                    _request[start + local] *= scale;
            }

            _result.PoolEvaluations++;
            _result.CommodityVisits += count;
        }

        private void FillSource(int source)
        {
            var cap = _recvCap[_input.Queues[source].Link];
            var finite = double.IsFinite(cap);
            var queued = _sq[source];
            var request = queued <= 1e-15
                ? Math.Max(0d, _sa[source])
                : finite
                    ? Math.Max(0d, _sa[source]) + cap
                    : Math.Max(0d, _sa[source]) + queued / 1e-3;
            if (finite && request > cap && request > 0d)
                request *= cap / request;
            _srequest[source] = request;
            _result.PoolEvaluations++;
        }

        private void ScaleGroup(int group)
        {
            var members = _groupMembers[group];
            if (members.Length == 0)
                return;
            var cap = _groupCap[group];
            if (!double.IsFinite(cap))
                return;
            var sum = 0d;
            foreach (var member in members)
                sum += _request[member];
            if (sum > cap && sum > 0d)
            {
                var scale = Math.Max(0d, cap) / sum;
                foreach (var member in members)
                    _request[member] *= scale;
            }
        }

        private void ScaleRecv(int link)
        {
            var cap = _recvCap[link];
            if (!double.IsFinite(cap))
                return;
            var sum = 0d;
            foreach (var commodity in _intoComm[link])
                sum += _request[commodity];
            foreach (var source in _intoSource[link])
                sum += _srequest[source];
            if (sum > cap && sum > 0d)
            {
                var scale = Math.Max(0d, cap) / sum;
                foreach (var commodity in _intoComm[link])
                    _request[commodity] *= scale;
                foreach (var source in _intoSource[link])
                    _srequest[source] *= scale;
            }
        }

        private void AssignCommodity(int id)
        {
            var request = _request[id];
            if (_q[id] <= 1e-12 && request > _a[id])
                request = Math.Max(0d, _a[id]);
            if (request < 0d)
                request = 0d;
            var delta = request - _g[id];
            var changed = _stamp[id] == _batchId || delta != 0d;
            if (delta != 0d)
            {
                _g[id] = request;
                var link = _input.Commodities[id].Link;
                _poolGrant[link] += delta;
                var group = _input.Commodities[id].SignalGroup;
                if (group is 1 or 2)
                    _groupGrant[link * 2 + group - 1] += delta;
                var next = _input.Commodities[id].Next;
                if (next >= 0)
                {
                    _entry[next] += delta;
                    TouchLink(next);
                    if (Math.Abs(delta) > 1e-15)
                        Emit(_input.Commodities[id].TransitionStart, _input.Commodities[id].TransitionCount, delta, _now + _tau[next]);
                }
                else if (request > 1e-8 && double.IsNaN(_result.EarliestArrival))
                    _result.EarliestArrival = _now;

                TouchComm(id);
                _visits[id]++;
            }

            if (changed)
                RefreshCommodity(id);
        }

        private void AssignSource(int source)
        {
            var request = _srequest[source];
            if (_sq[source] <= 1e-12 && request > _sa[source])
                request = Math.Max(0d, _sa[source]);
            if (request < 0d)
                request = 0d;
            var delta = request - _sg[source];
            var changed = _sstamp[source] == _batchId || delta != 0d;
            if (delta != 0d)
            {
                _sg[source] = request;
                var link = _input.Queues[source].Link;
                _entry[link] += delta;
                TouchLink(link);
                if (Math.Abs(delta) > 1e-15)
                    Emit(_input.Queues[source].TransitionStart, _input.Queues[source].TransitionCount, delta, _now + _tau[link]);
                TouchSource(source);
            }

            if (changed)
                RefreshSource(source);
        }

        private void Emit(int start, int count, double delta, double when)
        {
            if (!(when < _horizon) || Math.Abs(delta) <= 1e-15)
                return;
            if (count <= 0)
            {
                _result.Unrouted++;
                return;
            }

            var sent = 0d;
            var transitions = _input.Transitions;
            for (var index = 0; index < count - 1; index++)
            {
                var part = delta * transitions[start + index].Probability;
                sent += part;
                if (Math.Abs(part) > 1e-15)
                    Push(when, Mature, transitions[start + index].TargetSlot, 0, part);
            }

            var last = delta - sent;
            if (Math.Abs(last) > 1e-15)
                Push(when, Mature, transitions[start + count - 1].TargetSlot, 0, last);
            _result.GeneratedSegments++;
        }

        private void RefreshCommodity(int id)
        {
            _gen[id]++;
            if (!(_g[id] > _a[id] + 1e-15) || !(_q[id] > 1e-12))
                return;
            var span = _q[id] / (_g[id] - _a[id]);
            if (span < 1e-8)
            {
                _created -= _q[id];
                SetCommodityQ(id, 0d);
                _clearedTiny = true;
                if (_g[id] > _a[id] + 1e-15)
                {
                    _request[id] = Math.Max(0d, _a[id]);
                    AssignCommodity(id);
                }
            }
            else
                Push(_now + span, DrainComm, id, _gen[id], 0d);
        }

        private void RefreshSource(int source)
        {
            _sgen[source]++;
            if (!(_sg[source] > _sa[source] + 1e-15) || !(_sq[source] > 1e-12))
                return;
            var span = _sq[source] / (_sg[source] - _sa[source]);
            if (span < 1e-8)
            {
                _created -= _sq[source];
                SetSourceQ(source, 0d);
                _clearedTiny = true;
                if (_sg[source] > _sa[source] + 1e-15)
                {
                    _srequest[source] = Math.Max(0d, _sa[source]);
                    AssignSource(source);
                }
            }
            else
                Push(_now + span, DrainSource, source, _sgen[source], 0d);
        }

        private void Integrate(double start, double end)
        {
            while (start < end && !_stop)
            {
                var boundary = (Math.Floor(start / RoadFlow.BinSeconds) + 1d) * RoadFlow.BinSeconds;
                var stop = Math.Min(end, boundary);
                IntegrateSpan(start, stop);
                if (stop == boundary && stop <= _horizon)
                    Snapshot(stop);
                start = stop;
                Guard();
            }

            _now = start;
        }

        private void IntegrateSpan(double start, double end)
        {
            var span = end - start;
            if (span <= 1e-15)
                return;
            for (var index = _liveSource.Count - 1; index >= 0; index--)
            {
                var id = _liveSource[index];
                var was = _sq[id] > 1e-12;
                var next = _sq[id] + (_sa[id] - _sg[id]) * span;
                if (next < -1e-7)
                    NoteNegative("source", id, end, _sq[id], _sa[id], _sg[id], span, next);
                if (next < 0d)
                {
                    var created = -next;
                    _created += created;
                    _result.CreatedSource += created;
                    next = 0d;
                }

                var trap = (_sq[id] + next) * span / 2d;
                _sarea[id] += trap;
                _sourceArea += trap;
                _result.SourceWaitByBucket[_sbucket[id]] += trap;
                Accumulate(ref _offered, ref _offeredComp, Math.Max(0d, _sa[id]) * span);
                _result.OfferedByBucket[_sbucket[id]] += Math.Max(0d, _sa[id]) * span;
                _sq[id] = next;
                NoteBacklog(was, next > 1e-12);
                if (_sa[id] == 0d && _sg[id] == 0d && next == 0d)
                    UntouchSource(index);
            }

            for (var index = _liveComm.Count - 1; index >= 0; index--)
            {
                var id = _liveComm[index];
                var was = _q[id] > 1e-12;
                var next = _q[id] + (_a[id] - _g[id]) * span;
                if (next < -1e-7)
                    NoteNegative("virtual", id, end, _q[id], _a[id], _g[id], span, next);
                if (next < 0d)
                {
                    var created = -next;
                    _created += created;
                    _result.CreatedVirtual += created;
                    next = 0d;
                }

                var trap = (_q[id] + next) * span / 2d;
                _area[id] += trap;
                _virtualArea += trap;
                _result.VirtualWaitByBucket[_bucket[id]] += trap;
                if (_input.Commodities[id].Next < 0)
                {
                    var moved = Math.Max(0d, _g[id]) * span;
                    Accumulate(ref _arrived, ref _arrivedComp, moved);
                    _result.ArrivedByBucket[_bucket[id]] += moved;
                }

                _q[id] = next;
                NoteBacklog(was, next > 1e-12);
                if (_a[id] == 0d && _g[id] == 0d && next == 0d)
                    UntouchComm(index);
            }

            for (var index = _liveLink.Count - 1; index >= 0; index--)
            {
                var link = _liveLink[index];
                var next = _transit[link] + (_entry[link] - _mature[link]) * span;
                if (next < -1e-7)
                    NoteNegative("transit", link, end, _transit[link], _entry[link], _mature[link], span, next);
                if (next < 0d)
                {
                    var created = -next;
                    _created += created;
                    _result.CreatedTransit += created;
                    next = 0d;
                }

                _transitArea[link] += (_transit[link] + next) * span / 2d;
                _transit[link] = next;
                if (_entry[link] == 0d && _mature[link] == 0d && next == 0d)
                    UntouchLink(index);
            }

            var bin = (int)(start / RoadFlow.BinSeconds);
            if ((uint)bin < (uint)TrafficSettings.Steps)
            {
                for (var bucket = 0; bucket < 4; bucket++)
                {
                    var rate = _direct[bin, bucket];
                    if (rate == 0d)
                        continue;
                    var mass = rate * span;
                    _directMass += mass;
                    _result.DirectByBucket[bucket] += mass;
                }
            }
        }

        private void Snapshot(double time)
        {
            var index = (int)Math.Round(time / RoadFlow.BinSeconds) - 1;
            if (index < 0 || index >= TrafficSettings.Steps || !double.IsNaN(_result.BinOffered[index]))
                return;
            var source = 0d;
            var virtualWaiting = 0d;
            var transit = 0d;
            for (var id = 0; id < _sources; id++)
                source += _sq[id];
            for (var id = 0; id < _slots; id++)
                virtualWaiting += _q[id];
            var transitArea = 0d;
            for (var link = 0; link < _links; link++)
            {
                transit += _transit[link];
                transitArea += _transitArea[link];
                if (!_result.StorageRisk && _transit[link] > 0.8d * _storage[link])
                    _result.StorageRisk = true;
            }

            _result.BinOffered[index] = _offered;
            _result.BinArrived[index] = _arrived;
            _result.BinSource[index] = source;
            _result.BinTransit[index] = transit;
            _result.BinVirtual[index] = virtualWaiting;
            _result.BinExposure[index] = _sourceArea + _virtualArea + transitArea;
            _result.LastBoundarySeconds = time;
            var active = _liveComm.Count + _liveSource.Count;
            if (active > _result.PeakActiveKeys)
                _result.PeakActiveKeys = active;
            var wall = _load.Elapsed.TotalSeconds;
            var step = wall - _binWall;
            if (step > _result.SlowestBinSeconds)
            {
                _result.SlowestBinSeconds = step;
                _result.SlowestBin = index;
            }

            _binWall = wall;
            if (index == 53 && double.IsNaN(_result.SecondsTo9))
                _result.SecondsTo9 = wall;
            if (index == 107 && double.IsNaN(_result.SecondsTo18))
                _result.SecondsTo18 = wall;
            var residual = Math.Abs(_offered - (source + transit + virtualWaiting + _arrived) + _created);
            if (residual > _result.Residual)
                _result.Residual = residual;
            if (residual > Math.Max(1e-7, 1e-10 * Math.Abs(_offered)) || _result.NegativeStock)
                Abort("HARD_GATE_FAILED", GapReport(residual));
        }

        private static void Accumulate(ref double sum, ref double compensation, double mass)
        {
            var adjusted = mass - compensation;
            var total = sum + adjusted;
            compensation = (total - sum) - adjusted;
            sum = total;
        }

        private string GapReport(double residual)
        {
            var granted = new double[_links];
            var arriving = new double[_links];
            for (var source = 0; source < _sources; source++)
                granted[_input.Queues[source].Link] += _sg[source];
            for (var id = 0; id < _slots; id++)
            {
                arriving[_input.Commodities[id].Link] += _a[id];
                var next = _input.Commodities[id].Next;
                if (next >= 0)
                    granted[next] += _g[id];
            }

            var entry = 0d;
            var mature = 0d;
            for (var link = 0; link < _links; link++)
            {
                entry += _entry[link] - granted[link];
                mature += _mature[link] - arriving[link];
            }

            var duplicate = 0;
            var broken = 0;
            var seen = new bool[_slots];
            for (var index = 0; index < _liveComm.Count; index++)
            {
                var id = _liveComm[index];
                if (seen[id])
                    duplicate++;
                seen[id] = true;
                if (_liveCommAt[id] != index)
                    broken++;
            }

            return FormattableString.Invariant(
                $"Mass or a nonnegative stock failed at a reporting boundary. residual {residual:0.####e+0} entryGap {entry:0.####e+0} matureGap {mature:0.####e+0} duplicateLive {duplicate} brokenIndex {broken}");
        }

        private void Guard()
        {
            if (_stop)
                return;
            var elapsed = _load.Elapsed.TotalSeconds;
            if (!_result.ReviewHit && elapsed >= _options.ReviewSeconds)
                _result.ReviewHit = true;
            if (elapsed >= _options.AbortSeconds)
            {
                Abort("ABORTED_TIME", "Wall time exceeded the loading guard.");
                return;
            }

            var bytes = Estimate(_heap.Length);
            if (bytes > _result.EstimatedBytes)
                _result.EstimatedBytes = bytes;
            if (bytes > _options.IndexedByteLimit)
            {
                Abort("ABORTED_MEMORY", "Indexed state exceeded the guard.");
                return;
            }

            if ((_result.UniqueTimestamps & 31) == 0 && _process != null)
            {
                var working = _process.WorkingSet64;
                if (working > _result.PeakWorkingSet)
                    _result.PeakWorkingSet = working;
                if (working > _options.WorkingSetLimit)
                    Abort("ABORTED_MEMORY", "The process working set exceeded the guard.");
            }
        }

        private void Abort(string status, string reason)
        {
            _stop = true;
            _result.Status = status;
            _result.Reason = reason;
        }

        private void NoteNegative(string kind, int id, double time, double stock, double inbound, double outbound, double span, double next)
        {
            _result.NegativeStock = true;
            if (_result.FirstNegative.Length > 0)
                return;
            _result.FirstNegative =
                $"{kind} {id} at {time:0.###}s stock {stock:0.####} inbound {inbound:0.####} outbound {outbound:0.####} span {span:0.####} next {next:0.####}";
        }

        private void NoteBacklog(bool was, bool now)
        {
            if (was == now)
                return;
            _backlogged += now ? 1 : -1;
        }

        private void SetCommodityQ(int id, double value)
        {
            NoteBacklog(_q[id] > 1e-12, value > 1e-12);
            _q[id] = value;
        }

        private void SetSourceQ(int id, double value)
        {
            NoteBacklog(_sq[id] > 1e-12, value > 1e-12);
            _sq[id] = value;
        }

        private void NoteExcess(int link)
        {
            var cap = _sendCap[link];
            if (!double.IsFinite(cap))
                return;
            var start = _input.LinkCommodityStart[link];
            var sum = 0d;
            for (var local = 0; local < _input.LinkCommodityCount[link]; local++)
                sum += _g[start + local];
            if (sum > cap)
                _result.MaxGrantExcess = Math.Max(_result.MaxGrantExcess, sum - cap);
        }

        private void MarkPool(int link)
        {
            if ((uint)link >= (uint)_links || _poolMark[link])
                return;
            _poolMark[link] = true;
            _dirtyPools.Add(link);
        }

        private void MarkRecv(int link)
        {
            if ((uint)link >= (uint)_links || _recvMark[link])
                return;
            _recvMark[link] = true;
            _dirtyRecvs.Add(link);
        }

        private void MarkGroup(int group)
        {
            if ((uint)group >= (uint)_groupMark.Length || _groupMark[group])
                return;
            _groupMark[group] = true;
            _dirtyGroups.Add(group);
        }

        private void MarkSource(int source)
        {
            if (_sourceMark[source])
                return;
            _sourceMark[source] = true;
            _dirtySources.Add(source);
            MarkRecv(_input.Queues[source].Link);
        }

        private void ClearMarks()
        {
            foreach (var link in _dirtyPools)
                _poolMark[link] = false;
            foreach (var link in _dirtyRecvs)
                _recvMark[link] = false;
            foreach (var group in _dirtyGroups)
                _groupMark[group] = false;
            foreach (var source in _dirtySources)
                _sourceMark[source] = false;
            _dirtyPools.Clear();
            _dirtyRecvs.Clear();
            _dirtyGroups.Clear();
            _dirtySources.Clear();
        }

        private void TouchComm(int id)
        {
            if (_liveCommAt[id] >= 0)
                return;
            _liveCommAt[id] = _liveComm.Count;
            _liveComm.Add(id);
        }

        private void TouchSource(int id)
        {
            if (_liveSourceAt[id] >= 0)
                return;
            _liveSourceAt[id] = _liveSource.Count;
            _liveSource.Add(id);
        }

        private void TouchLink(int link)
        {
            if (_liveLinkAt[link] >= 0)
                return;
            _liveLinkAt[link] = _liveLink.Count;
            _liveLink.Add(link);
        }

        private void UntouchComm(int index)
        {
            var id = _liveComm[index];
            var last = _liveComm[^1];
            _liveComm[index] = last;
            _liveCommAt[last] = index;
            _liveComm.RemoveAt(_liveComm.Count - 1);
            _liveCommAt[id] = -1;
        }

        private void UntouchSource(int index)
        {
            var id = _liveSource[index];
            var last = _liveSource[^1];
            _liveSource[index] = last;
            _liveSourceAt[last] = index;
            _liveSource.RemoveAt(_liveSource.Count - 1);
            _liveSourceAt[id] = -1;
        }

        private void UntouchLink(int index)
        {
            var id = _liveLink[index];
            var last = _liveLink[^1];
            _liveLink[index] = last;
            _liveLinkAt[last] = index;
            _liveLink.RemoveAt(_liveLink.Count - 1);
            _liveLinkAt[id] = -1;
        }

        private void Push(double time, byte kind, int id, int gen, double value)
        {
            if (time < _now - 1e-9 || !(time < _horizon) || !double.IsFinite(time))
                return;
            if (_count == _heap.Length)
            {
                var bytes = Estimate(_heap.Length * 2);
                if (bytes > _options.IndexedByteLimit)
                {
                    Abort("ABORTED_MEMORY", "The calendar would exceed the indexed-state guard.");
                    return;
                }

                Array.Resize(ref _heap, _heap.Length * 2);
            }

            _heap[_count] = new Ev(time, ++_seq, kind, id, gen, value);
            SiftUp(_count++);
            if (_count > _result.PeakPending)
                _result.PeakPending = _count;
        }

        private Ev Pop()
        {
            var item = _heap[0];
            _count--;
            if (_count > 0)
            {
                _heap[0] = _heap[_count];
                SiftDown(0);
            }

            return item;
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (Before(_heap[parent], _heap[index]))
                    break;
                (_heap[index], _heap[parent]) = (_heap[parent], _heap[index]);
                index = parent;
            }
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= _count)
                    return;
                var right = left + 1;
                var child = right < _count && Before(_heap[right], _heap[left]) ? right : left;
                if (Before(_heap[index], _heap[child]))
                    return;
                (_heap[index], _heap[child]) = (_heap[child], _heap[index]);
                index = child;
            }
        }

        private static bool Before(in Ev left, in Ev right)
        {
            var compare = left.T.CompareTo(right.T);
            return compare < 0 || (compare == 0 && left.Seq < right.Seq);
        }

        private long Estimate(int heap) =>
            (long)_slots * 96 + (long)_sources * 64 + (long)_links * 96 + (long)heap * 40;

        private StudyLoadResult Finish(string status, string reason, double cutoff)
        {
            _result.Status = status;
            _result.Reason = reason;
            _result.CutoffSeconds = cutoff;
            _result.SetupSeconds = _setup.Elapsed.TotalSeconds;
            return _result;
        }

        private StudyLoadResult Publish()
        {
            var source = 0d;
            var virtualWaiting = 0d;
            var transit = 0d;
            var transitArea = 0d;
            for (var id = 0; id < _sources; id++)
            {
                source += _sq[id];
                _result.EndSourceByBucket[_sbucket[id]] += _sq[id];
            }

            for (var id = 0; id < _slots; id++)
            {
                virtualWaiting += _q[id];
                _result.EndVirtualByBucket[_bucket[id]] += _q[id];
            }

            for (var link = 0; link < _links; link++)
            {
                transit += _transit[link];
                transitArea += _transitArea[link];
            }

            _result.CutoffSeconds = _stop && _result.Status.StartsWith("ABORTED", StringComparison.Ordinal) ? _now : _horizon;
            if (_result.Status == "HARD_GATE_FAILED")
                _result.CutoffSeconds = _now;
            _result.OfferedRoad = _offered;
            _result.OfferedDirect = _directMass;
            _result.Arrived = _arrived;
            _result.SourceHeld = source;
            _result.Transit = transit;
            _result.VirtualWaiting = virtualWaiting;
            _result.SourceWait = _sourceArea;
            _result.VirtualWait = _virtualArea;
            _result.TransitExposure = transitArea;
            _result.Exposure = _sourceArea + _virtualArea + transitArea;
            _result.Created = _created;
            var residual = Math.Abs(_offered - (source + transit + virtualWaiting + _arrived) + _created);
            _result.Residual = Math.Max(_result.Residual, residual);
            if ((_result.Status == "COMPLETED") && (residual > Math.Max(1e-7, 1e-10 * Math.Abs(_offered)) || _result.NegativeStock || _result.MaxGrantExcess > 1e-6))
            {
                _result.Status = "HARD_GATE_FAILED";
                _result.Reason = "The final mass, stock, or grant check failed.";
            }

            _result.PendingEvents = _count;
            _result.MaxSameTime = Math.Max(_result.MaxSameTime, _sameTime);
            _result.EstimatedBytes = Math.Max(_result.EstimatedBytes, Estimate(_heap.Length));
            _result.SourceArea = _sarea;
            var top = new (long Visits, int Key)[10];
            for (var index = 0; index < top.Length; index++)
                top[index] = (0, -1);
            for (var id = 0; id < _slots; id++)
            {
                var visits = _visits[id];
                if (visits <= top[9].Visits)
                    continue;
                top[9] = (visits, id);
                Array.Sort(top, static (left, right) => right.Visits.CompareTo(left.Visits));
            }

            _result.TopKeys = top.Select(item => item.Key).ToArray();
            _result.TopVisits = top.Select(item => item.Visits).ToArray();
            return _result;
        }

        private static double[] Nan()
        {
            var values = new double[TrafficSettings.Steps];
            Array.Fill(values, double.NaN);
            return values;
        }
    }
}
