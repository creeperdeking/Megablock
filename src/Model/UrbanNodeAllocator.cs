namespace Megablock;

/// <summary>-1 denotes an external source on entry or a terminal sink on exit.</summary>
public readonly record struct BoundaryService(int From, int To, RatePiece[] Pieces);

internal struct LinkRequest
{
    internal int Index, From, To, Group, Cap;
    internal double Amount;
}

/// <summary>Requests are frozen before applying any grant. No residual redistribution.</summary>
internal sealed class UrbanNodeAllocator
{
    private readonly double[] _receiver, _allowance, _ceiling;
    private readonly RatePiece[][] _caps;
    private readonly int[] _roadCap, _sourceCap;
    internal readonly LinkRequest[] Requests;
    internal int Count;
    internal long Visits;

    public UrbanNodeAllocator(PhysicalRunInput input, LinkDiagram[] links, BoundaryService[] service)
    {
        Requests = new LinkRequest[input.LinkSlots + input.Queues.Length];
        _receiver = new double[links.Length];
        _allowance = new double[service.Length];
        _ceiling = new double[service.Length];
        _caps = service.Select(s => s.Pieces).ToArray();
        if (!ScalarLtmEngine.TryPieces(_caps, "service", out var error))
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
            Group = group, Amount = amount, Cap = from < 0 ? _sourceCap[index] : _roadCap[index] };
    }

    public void Allocate(int step, int bin, double h, double[] receiving)
    {
        if (_caps.Length != 0)
        {
            Array.Clear(_allowance);
            for (int i = 0; i < Count; i++)
            {
                ref var r = ref Requests[i];
                if (r.Cap >= 0) _allowance[r.Cap] += r.Amount;
            }
            for (int i = 0; i < _caps.Length; i++)
                _allowance[i] = Factor(ScalarLtmEngine.ServiceAllowance(_ceiling[i], _caps[i], step*h, (step+1)*h), _allowance[i]);
            for (int i = 0; i < Count; i++)
            {
                ref var r = ref Requests[i];
                if (r.Cap >= 0) r.Amount *= _allowance[r.Cap];
            }
        }
        Array.Clear(_receiver);
        for (int i = 0; i < Count; i++)
        {
            ref var r = ref Requests[i];
            if (r.To >= 0) _receiver[r.To] += r.Amount;
        }
        for (int i = 0; i < Count; i++)
        {
            ref var r = ref Requests[i];
            if (r.To >= 0) r.Amount *= Factor(receiving[r.To], _receiver[r.To]);
        }
        Visits += Count;
    }

    private static double Factor(double supply, double demand) => demand > supply ? supply / demand : 1;
}
