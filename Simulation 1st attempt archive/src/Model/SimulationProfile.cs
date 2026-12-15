using System.Diagnostics;
using System.Text;

namespace Megablock;

/// <summary>One synchronous turn, on its calculation thread. No timers, retained
/// events or allocations at disabled call sites. Times include child stages,
/// self columns exclude them. Counters accumulate across all feedback rounds.</summary>
public sealed class SimulationProfile
{
    public sealed class Metric
    {
        public long Calls { get; internal set; }
        public long Bytes { get; internal set; }
        public long SelfBytes { get; internal set; }
        internal long Ticks, SelfTicks;
        public double Seconds => (double)Ticks/Stopwatch.Frequency;
        public double SelfSeconds => (double)SelfTicks/Stopwatch.Frequency;
    }

    [ThreadStatic] private static SimulationProfile? _current;
    private readonly Dictionary<string,Metric> _stages=new();
    private readonly Dictionary<string,long> _counts=new();
    private readonly Stack<(Metric Metric,long Start,long Bytes)> _stack=new();
    private long _last, _allocated;
    private int _started;
    public IReadOnlyDictionary<string,Metric> Stages => _stages;
    public IReadOnlyDictionary<string,long> Counts => _counts;
    public bool Completed { get; private set; }

    public T Measure<T>(Func<T> calculate)
    {
        if (_current!=null || Interlocked.Exchange(ref _started,1)!=0)
            throw new InvalidOperationException("Use one fresh profile per synchronous turn.");
        _current=this;
        try
        {
            using var total=Stage("turn");
            var result=calculate();
            Completed=true;
            return result;
        }
        finally { _current=null; }
    }

    internal static void Count(string name,long value=1)
    {
        if (_current is { } p) p._counts[name]=p._counts.GetValueOrDefault(name)+value;
    }

    internal static Scope Stage(string name) => new(_current,name);
    internal readonly struct Scope : IDisposable
    {
        private readonly SimulationProfile? _owner;
        internal Scope(SimulationProfile? owner,string name)
        {
            _owner=owner;
            owner?.Enter(name);
        }
        internal void Next(string name)
        {
            if (_owner==null) return;
            _owner.Exit();
            _owner.Enter(name);
        }
        public void Dispose() => _owner?.Exit();
    }

    private void Charge()
    {
        long now=Stopwatch.GetTimestamp(), bytes=GC.GetAllocatedBytesForCurrentThread();
        if (_stack.TryPeek(out var frame))
        {
            frame.Metric.SelfTicks+=now-_last;
            frame.Metric.SelfBytes+=bytes-_allocated;
        }
        _last=now;
        _allocated=bytes;
    }

    private void Enter(string name)
    {
        if (!_stages.TryGetValue(name,out var metric)) _stages.Add(name,metric=new());
        Charge();
        metric.Calls++;
        _stack.Push((metric,_last,_allocated));
    }

    private void Exit()
    {
        Charge();
        var (metric,start,bytes)=_stack.Pop();
        metric.Ticks+=_last-start;
        metric.Bytes+=_allocated-bytes;
    }

    public override string ToString()
    {
        var text=new StringBuilder(Completed ? "Completed turn profile" : "Incomplete turn profile");
        text.AppendLine().AppendLine("   Self s   Total s   Self MB  Total MB     Calls  Stage");
        foreach (var (name,m) in _stages.OrderByDescending(x=>x.Value.SelfTicks))
            text.AppendLine(FormattableString.Invariant(
                $"{m.SelfSeconds,9:F4} {m.Seconds,9:F4} {m.SelfBytes/1e6,9:F3} {m.Bytes/1e6,9:F3} {m.Calls,9}  {name}"));
        foreach (var (name,count) in _counts) text.AppendLine($"{count,14}  {name}");
        return text.ToString();
    }
}
