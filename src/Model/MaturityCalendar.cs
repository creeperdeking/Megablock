namespace Megablock;

/// <summary>
/// Dense per-slot rings with a sparse list of records due each interval.
/// Only the calendar owns in-transit mass. Entries from adjacent admissions
/// to the same slot and due tick merge before delivery.
/// </summary>
internal sealed class MaturityCalendar
{
    private readonly record struct Lane(int Offset, int Length, int Delay, double Fraction);
    private readonly Lane[] _lanes;
    private readonly int[] _head, _next, _owner, _epoch;
    private readonly double[] _mass;
    private readonly double[]? _residentBySlot;
    private readonly int[]? _slotLink;
    private readonly IReadOnlySet<int>? _residentLinks;
    public int Resident { get; private set; }
    public int Peak { get; private set; }
    public long Delivered { get; private set; }
    public long Bytes { get; }
    public int NonemptyBuckets { get; private set; }

    public MaturityCalendar(CommodityDef[] slots, (long Skip, double Fraction)[] forwardLag, long budget,
        bool trackResidents = false, IReadOnlySet<int>? residentLinks = null)
    {
        if (trackResidents)
        {
            _residentBySlot = new double[slots.Length];
            _slotLink = slots.Select(slot => slot.Link).ToArray();
        }
        _residentLinks = residentLinks;
        _lanes = new Lane[slots.Length];
        var entries = 0;
        var width = 1;
        for (var k = 0; k < slots.Length; k++)
        {
            var lag = forwardLag[slots[k].Link];
            var m = checked((int)lag.Skip + 1);
            var length = checked(m + 2);
            _lanes[k] = new Lane(entries, length, m, lag.Fraction);
            entries = checked(entries + length);
            width = Math.Max(width, length);
        }
        Bytes = 24L * slots.Length + 20L * entries + 4L * width;
        if (Bytes > budget)
            throw new InvalidOperationException($"Maturity storage requires {Bytes} bytes, above remaining budget {budget}.");
        _head = new int[width];
        _next = new int[entries];
        _owner = new int[entries];
        _epoch = new int[entries];
        _mass = new double[entries];
        Array.Fill(_head, -1);
        Array.Fill(_epoch, -1);
    }

    public void Admit(int step, int slot, double grant)
    {
        if (grant == 0) return;
        if (!(grant > 0) || !double.IsFinite(grant))
            throw new InvalidOperationException("Invalid maturity admission.");
        ref readonly var lane = ref _lanes[slot];
        var due = checked(step + lane.Delay);
        var first = grant * (1 - lane.Fraction);
        if (first > 0) Put(slot, due, first, in lane);
        if (grant > first) Put(slot, checked(due + 1), grant - first, in lane);
    }

    private void Put(int slot, int due, double amount, in Lane lane)
    {
        var row = lane.Offset + due % lane.Length;
        if (_epoch[row] == -1)
        {
            var bucket = due % _head.Length;
            if (_head[bucket] == -1) NonemptyBuckets++;
            _next[row] = _head[bucket];
            _head[bucket] = row;
            _owner[row] = slot;
            _epoch[row] = due;
            Peak = Math.Max(Peak, ++Resident);
        }
        else if (_epoch[row] != due)
            throw new InvalidOperationException("Maturity ring would overwrite a pending admission.");
        _mass[row] += amount;
        if (TrackSlot(slot)) _residentBySlot![slot] += amount;
    }

    public void Mature(int step, Action<int, double> release)
    {
        var bucket = step % _head.Length;
        var row = _head[bucket];
        if (row < 0) return;
        NonemptyBuckets--;
        _head[bucket] = -1;
        while (row >= 0)
        {
            if (_epoch[row] != step)
                throw new InvalidOperationException($"Maturity epoch {_epoch[row]} encountered at {step}.");
            release(_owner[row], _mass[row]);
            if (TrackSlot(_owner[row])) _residentBySlot![_owner[row]] -= _mass[row];
            _mass[row] = 0;
            _epoch[row] = -1;
            Resident--;
            Delivered++;
            row = _next[row];
        }
    }

    // Diagnostics only. The ordinary step never scans future buckets.
    public void Inspect(int committedStep, Action<int, double> visit)
    {
        for (var i = 0; i < _epoch.Length; i++)
        {
            if (_epoch[i] < 0) continue;
            if (_epoch[i] <= committedStep || !double.IsFinite(_mass[i]) || _mass[i] <= 0)
                throw new InvalidOperationException("Invalid pending mass or epoch.");
            visit(_owner[i], _mass[i]);
        }
    }

    public double InspectSlot(int committedStep, int slot)
    {
        if ((uint)slot >= (uint)_lanes.Length)
            throw new ArgumentOutOfRangeException(nameof(slot));
        if (TrackSlot(slot)) return _residentBySlot![slot];
        ref readonly var lane = ref _lanes[slot];
        double sum = 0;
        for (int i = 0; i < lane.Length; i++)
        {
            var row = lane.Offset + i;
            if (_epoch[row] < 0) continue;
            if (_owner[row] != slot || _epoch[row] <= committedStep || !double.IsFinite(_mass[row]) || _mass[row] <= 0)
                throw new InvalidOperationException("Invalid pending slot mass or epoch.");
            sum += _mass[row];
        }
        return sum;
    }

    private bool TrackSlot(int slot) => _residentBySlot != null &&
        (_residentLinks == null || _residentLinks.Contains(_slotLink![slot]));
}
