namespace Megablock;

// Opt-in experiment. One owner per solve, even if a new turn reuses
// the same compiled graph. Only suffix values count against this budget.
internal sealed class RouteChanges
{
    private long _remaining;
    internal sealed class Track<T,TKey>(RouteChanges owner,string name) where T:unmanaged where TKey:notnull
    {
        private readonly record struct Row(T[] Values,int Pass);
        private readonly Dictionary<TKey,Row> _rows=new();
        private T[]? _prior;
        private int _pass;
        private long _cold,_checked,_saved,_missed;
        internal bool[] Gate { get; private set; }=[];
        internal bool[] Changed { get; private set; }=[];
        internal bool Any { get; private set; }

        internal void Begin(AccessRoutes graph,T[] inputs)
        {
            if (!ReferenceEquals(graph,owner.Graph) || inputs.Length!=graph.Gates)
                throw new InvalidOperationException("Rebuild route state for the new graph.");
            _pass++;
            _cold=_checked=_saved=_missed=0;
            if (_prior==null)
            {
                Gate=new bool[inputs.Length];
                Changed=new bool[Math.Max(graph.Graph.Nodes.Length,graph.Links)];
                _prior=new T[inputs.Length];
            }
            int different=0;
            for (int i=0;i<inputs.Length;i++)
            {
                bool change=_pass==1 || !EqualityComparer<T>.Default.Equals(_prior[i],inputs[i]);
                Gate[i]=change;
                if (change) different++;
            }
            Any=different!=0;
            // Response values in particular are updated in place.
            inputs.CopyTo(_prior,0);
            if (_pass>1)
            {
                SimulationProfile.Count(name+" gate comparisons",inputs.Length);
                SimulationProfile.Count(name+" changed gates",different);
            }
        }

        // A destination skipped on the preceding pass may have missed a
        // change. It must start cold even when the latest inputs match.
        internal T[]? Read(TKey key,int length,out bool valid,int? visited=null)
        {
            valid=false;
            if (!_rows.TryGetValue(key,out var row))
            {
                long size=(long)length*System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
                if (size>owner._remaining) { _missed+=visited??length; return null; }
                owner._remaining-=size;
                SimulationProfile.Count("route suffix bytes",size);
                row=new(new T[length],-1);
                _rows.Add(key,row);
            }
            valid=row.Pass==_pass-1;
            if (valid) _checked+=visited??length;
            else _cold+=visited??length;
            return row.Values;
        }

        internal void Store(TKey key,int reused)
        {
            _rows[key]=_rows[key] with { Pass=_pass };
            _saved+=reused;
        }

        internal void Report()
        {
            SimulationProfile.Count(name+" cold suffixes",_cold);
            SimulationProfile.Count(name+" checked suffixes",_checked);
            SimulationProfile.Count(name+" reused suffixes",_saved);
            SimulationProfile.Count(name+" uncached suffixes",_missed);
        }
    }

    private readonly AccessRoutes Graph;
    internal readonly Track<GateDelay,int> Shops,Fallback;
    internal readonly Track<double,int> Grants;
    internal readonly Track<double,WorkTree>[] Observed,Expected,Response;

    internal RouteChanges(AccessRoutes routes,long bytes=64L<<20)
    {
        _remaining=bytes;
        Graph=routes;
        Shops=new(this,"shopping costs");
        Fallback=new(this,"general work costs");
        Grants=new(this,"shopping grants");
        Observed=Pair("observed work");
        Expected=Pair("expected work");
        Response=Pair("work response");
        Track<double,WorkTree>[] Pair(string name) => [new(this,name+" out"),new(this,name+" back")];
    }
}
