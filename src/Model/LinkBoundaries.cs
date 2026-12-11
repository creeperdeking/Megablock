namespace Megablock;

/// <summary>Paired cumulative counts and frozen physical budgets for a cold link network.</summary>
internal sealed class LinkBoundaries
{
    internal readonly LinkDiagram[] Links;
    internal readonly TimeGrid Grid;
    internal readonly (long Skip, double Fraction)[] Forward;
    private readonly (long Skip, double Fraction)[] _backward;
    private readonly int[] _offset, _length;
    private readonly double[] _in, _out;
    private readonly long[] _tag;
    public readonly double[] A, B, Sending, Receiving, Uncapped, Enter, Leave;
    public long HistoryBytes => 24L * _tag.Length;
    public long Guards { get; private set; }
    public double MaxExcess { get; private set; }

    internal LinkBoundaries(TrafficLink[] edges, double cap)
    {
        int count = edges.Length;
        Links = new LinkDiagram[count];
        for (int i = 0; i < count; i++)
        {
            var e = edges[i];
            if (e.CapacityPerHour < 0 || !double.IsFinite(e.CapacityPerHour))
                throw new ArgumentException($"Invalid capacity on link {i}.");
            Links[i] = e.CapacityPerHour == 0 ? LinkDiagram.ClosedLink(e.LengthMeters) :
                LinkDiagram.Capped(e.LengthMeters, e.LengthMeters / e.TimeSeconds, RoadFlow.WaveSpeed,
                    RoadFlow.ThroughLanes * RoadFlow.JamDensityPerLane, e.CapacityPerHour / 3600d);
        }
        if (!TimeGrid.TryCompile(Links, cap, out Grid, out var failure))
            throw new ArgumentException(failure);
        Forward = new (long, double)[count];
        _backward = new (long, double)[count];
        _offset = new int[count];
        _length = new int[count];
        int size = 0;
        for (int i = 0; i < count; i++)
        {
            var l = Links[i];
            Forward[i] = CumulativeHistory.SplitDelay(l.ForwardDelay / Grid.StepSeconds - 1);
            _backward[i] = CumulativeHistory.SplitDelay(l.BackwardDelay / Grid.StepSeconds - 1);
            _offset[i] = size;
            _length[i] = CumulativeHistory.RingLength(l.ForwardDelay, l.BackwardDelay, Grid.StepSeconds);
            size = checked(size + _length[i]);
        }
        if (24L * size > PhysicalRunInput.MemoryCeiling)
            throw new InvalidOperationException("Paired histories exceed the solver array ceiling.");
        _in = new double[size];
        _out = new double[size];
        _tag = new long[size];
        Array.Fill(_tag, -1);
        foreach (var first in _offset) _tag[first] = 0;
        A = new double[count];
        B = new double[count];
        Uncapped = new double[count];
        Sending = new double[count];
        Receiving = new double[count];
        Enter = new double[count];
        Leave = new double[count];
    }

    public void Read(int step)
    {
        for (int i = 0; i < Links.Length; i++)
        {
            ref readonly var l = ref Links[i];
            Enter[i] = Leave[i] = 0;
            if (l.Closed) continue;
            int length = _length[i], current = step % length, offset = _offset[i];
            var a = CumulativeHistory.Sample(_in, _tag, offset, length, current, step, Forward[i]);
            var b = CumulativeHistory.Sample(_out, _tag, offset, length, current, step, _backward[i]);
            Uncapped[i] = a - B[i];
            if (!LinkBudget.TryCompute(a, B[i], b, A[i], l.Capacity * Grid.StepSeconds, l.Storage,
                LinkTolerance.Link(A[i], B[i], l.Storage), out var budget, out var guard, out var failure))
                throw new InvalidOperationException($"Link {i} at step {step}: {failure}");
            if (guard) Guards++;
            Sending[i] = budget.Sending;
            Receiving[i] = budget.Receiving;
        }
    }

    public double Commit(int step, int bin, AggregateReport report)
    {
        var road = 0d;
        for (int i = 0; i < Links.Length; i++)
        {
            double enter = Enter[i], leave = Leave[i], before = A[i] - B[i];
            double a = A[i] + enter, b = B[i] + leave, held = a - b;
            var excess = Math.Max(Math.Max(enter - Receiving[i], leave - Sending[i]),
                Math.Max(-held, held - Links[i].Storage));
            MaxExcess = Math.Max(MaxExcess, excess);
            if (enter < 0 || leave < 0 || !double.IsFinite(held) || excess > LinkTolerance.Link(a, b, Links[i].Storage))
                throw new InvalidOperationException($"Invalid boundary grant on link {i}, step {step}, excess {excess}.");
            int slot = _offset[i] + (step + 1) % _length[i];
            _in[slot] = A[i] = a;
            _out[slot] = B[i] = b;
            _tag[slot] = step + 1;
            road += held;
            int column = i * TrafficSettings.Steps + bin;
            report.Admitted[column] += enter;
            report.Discharge[column] += leave;
            report.RoadTime[column] += (before + held) * 0.5 * Grid.StepSeconds;
            report.EndStock[column] = held;
        }
        return road;
    }
}
