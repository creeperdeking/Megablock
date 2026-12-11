namespace Megablock;

/// <summary>-1 denotes an external source on entry or a terminal sink on exit.</summary>
public readonly record struct BoundaryService(int From, int To, RatePiece[] Pieces);

internal struct LinkRequest
{
    internal int Index, From, To, Group, Cap;
    internal double Demand, Provisional, Amount;
}

/// <summary>Requests are frozen before applying any grant. No residual redistribution.</summary>
internal sealed class UrbanNodeAllocator
{
    private readonly double[] _receiver, _allowance, _ceiling;
    private readonly RatePiece[][] _caps;
    private readonly int[] _roadCap, _sourceCap;
    private readonly PhysicalRunInput _input;
    private readonly double[] _groups, _missing, _left, _through;
    private readonly int[] _junction;
    private readonly List<int> _touched, _fallback;
    private readonly bool[] _seen;
    private readonly bool _diagnosticTrace;
    private readonly IReadOnlySet<int>? _diagnosticLinks;
    private readonly double[] _traceAfterSignal, _traceAfterService;
    private readonly bool[]? _fallbackApproach;
    private double _traceStepSeconds;
    internal int FallbackSteps, JunctionEvaluations;
    internal readonly LinkRequest[] Requests;
    internal int Count;
    internal long Visits;

    public UrbanNodeAllocator(PhysicalRunInput input, LinkDiagram[] links, BoundaryService[] service,
        bool diagnosticTrace = false, IReadOnlySet<int>? diagnosticLinks = null)
    {
        _input = input;
        _diagnosticTrace = diagnosticTrace;
        _diagnosticLinks = diagnosticLinks;
        _groups = new double[links.Length * 3];
        _missing = new double[_groups.Length];
        _left = new double[links.Length];
        _through = new double[links.Length];
        _junction = input.Demand.Graph.Links.Select(l => input.NodeJunction[l.To]).ToArray();
        _touched = new List<int>(_groups.Length);
        _fallback = new List<int>(input.Demand.Junctions.Length);
        _seen = new bool[input.Demand.Junctions.Length];
        _traceAfterSignal = diagnosticTrace ? new double[input.LinkSlots + input.Queues.Length] : Array.Empty<double>();
        _traceAfterService = diagnosticTrace ? new double[input.LinkSlots + input.Queues.Length] : Array.Empty<double>();
        _fallbackApproach = diagnosticTrace ? new bool[links.Length] : null;
        Requests = new LinkRequest[input.LinkSlots + input.Queues.Length];
        _receiver = new double[links.Length];
        _allowance = new double[service.Length];
        _ceiling = new double[service.Length];
        _caps = service.Select(s => s.Pieces).ToArray();
        if (!RateSchedule.TryPieces(_caps, "service", out var error))
            throw new ArgumentException(error);
        var ids = new Dictionary<(int, int), int>();
        for (int i = 0; i < service.Length; i++)
        {
            var (from, to, _) = service[i];
            if (from < -1 || to < -1 || from >= links.Length || to >= links.Length ||
                (from == -1 && to == -1) || !ids.TryAdd((from, to), i))
                throw new ArgumentException("Invalid or duplicate service boundary.");
            _ceiling[i] = Math.Min(from < 0 ? double.PositiveInfinity : links[from].Capacity,
                to < 0 ? double.PositiveInfinity : links[to].Capacity);
        }
        _roadCap = input.Commodities.Select(c => ids.GetValueOrDefault((c.Link, c.Next), -1)).ToArray();
        _sourceCap = input.Queues.Select(q => ids.GetValueOrDefault((-1, q.Link), -1)).ToArray();
        if (service.Length > 0 && _roadCap.Concat(_sourceCap).Where(i => i >= 0).Distinct().Count() != service.Length)
            throw new ArgumentException("The schedule names an unavailable movement.");
    }

    public void Add(int index, int from, int to, int group, double amount)
    {
        Requests[Count++] = new LinkRequest { Index = index, From = from, To = to,
            Group = group, Demand = amount, Amount = amount, Cap = from < 0 ? _sourceCap[index] : _roadCap[index] };
    }

    public void Allocate(int step, int bin, double h, double[] receiving)
    {
        if (_diagnosticTrace) _traceStepSeconds = h;
        if (_seen.Length > 0) Signals(bin, h);
        else if (_diagnosticTrace)
            for (int i = 0; i < Count; i++)
                if (TraceRequest(Requests[i])) _traceAfterSignal[i] = Requests[i].Amount;
        if (_caps.Length != 0)
        {
            Array.Clear(_allowance);
            for (int i = 0; i < Count; i++)
            {
                ref var r = ref Requests[i];
                if (r.Cap >= 0) _allowance[r.Cap] += r.Amount;
            }
            for (int i = 0; i < _caps.Length; i++)
                _allowance[i] = Factor(RateSchedule.ServiceAllowance(_ceiling[i], _caps[i], step*h, (step+1)*h), _allowance[i]);
            for (int i = 0; i < Count; i++)
            {
                ref var r = ref Requests[i];
                if (r.Cap >= 0) r.Amount *= _allowance[r.Cap];
                if (TraceRequest(r)) _traceAfterService[i] = r.Amount;
            }
        }
        Array.Clear(_receiver);
        for (int i = 0; i < Count; i++)
        {
            ref var r = ref Requests[i];
            r.Provisional = r.Amount;
            if (r.To >= 0) _receiver[r.To] += r.Amount;
        }
        for (int i = 0; i < Count; i++)
        {
            ref var r = ref Requests[i];
            if (r.To >= 0) r.Amount *= Factor(receiving[r.To], _receiver[r.To]);
        }
        Visits += Count;
    }

    private void Signals(int bin, double h)
    {
        if (_diagnosticTrace) Array.Clear(_fallbackApproach!);
        var left = _input.LeftGreen[bin];
        var through = _input.ThroughGreen[bin];
        for (int i = 0; i < Count; i++)
        {
            ref readonly var r = ref Requests[i];
            if (r.Group == 0 || r.Amount <= 0) continue;
            int key = r.From * 3 + r.Group;
            if (_groups[key] == 0) _touched.Add(key);
            _groups[key] += r.Amount;
            if (r.Amount <= 1e-8 || (r.Group == 1 ? left : through)[r.From] > 1e-8) continue;
            _missing[key] += r.Amount;
            int j = _junction[r.From];
            if (_seen[j]) continue;
            _seen[j] = true;
            _fallback.Add(j);
        }
        if (_fallback.Count > 0)
        {
            FallbackSteps++;
            JunctionEvaluations += _fallback.Count;
            UpdateGreens(bin, h);
        }
        foreach (int key in _touched)
        {
            int link = key / 3;
            bool useOverride = _seen[_junction[link]];
            if (_diagnosticTrace) _fallbackApproach![link] = useOverride;
            double green = key % 3 == 1
                ? (useOverride ? _left[link] : left[link])
                : (useOverride ? _through[link] : through[link]);
            double budget = key % 3 == 1
                ? TrafficSimulation.LeftBudget(green, h)
                : TrafficSimulation.ThroughBudget(green, h);
            _groups[key] = Factor(budget, _groups[key]);
        }
        for (int i = 0; i < Count; i++)
        {
            ref var r = ref Requests[i];
            if (r.Group != 0) r.Amount *= _groups[r.From * 3 + r.Group];
            if (TraceRequest(r)) _traceAfterSignal[i] = r.Amount;
        }
        foreach (int key in _touched) _groups[key] = _missing[key] = 0;
        foreach (int j in _fallback) _seen[j] = false;
        _touched.Clear();
        _fallback.Clear();
    }

    internal (double Green, double Budget, bool Fallback) TraceSignal(int link, int group, int bin, PhysicalRunInput input)
    {
        bool fallback = _fallbackApproach?[link] ?? false;
        double green = fallback
            ? group == 1 ? _left[link] : _through[link]
            : group == 1 ? input.LeftGreen[bin][link] : input.ThroughGreen[bin][link];
        double budget = group == 1 ? TrafficSimulation.LeftBudget(green, _traceStepSeconds)
            : TrafficSimulation.ThroughBudget(green, _traceStepSeconds);
        return (green, budget, fallback);
    }

    internal double TraceAfterSignal(int index) => _traceAfterSignal[index];
    internal double TraceAfterService(int index) => _caps.Length == 0
        ? _traceAfterSignal[index] : _traceAfterService[index];

    private bool TraceRequest(in LinkRequest request) => _diagnosticTrace &&
        (_diagnosticLinks == null || (request.From >= 0 && _diagnosticLinks.Contains(request.From)) ||
         (request.To >= 0 && _diagnosticLinks.Contains(request.To)));

    // Keep callbacks and the existing phase allocator off the ordinary path.
    private void UpdateGreens(int bin, double h)
    {
        foreach (int j in _fallback)
        {
            var service = IntersectionModel.PhysicalService(_input.Demand.Junctions[j],
                m => m.Daily.VehiclesPerHour(bin, _input.Settings),
                link => (_missing[link*3+1] / h * 3600, _missing[link*3+2] / h * 3600));
            foreach (var a in service)
            {
                _left[a.IncomingLink] = a.LeftGreen;
                _through[a.IncomingLink] = a.ThroughGreen;
            }
        }
    }

    private static double Factor(double supply, double demand) => demand > supply ? supply / demand : 1;
}
