namespace Megablock;

/// <summary>A destination tree in directed link space. Shared suffixes make
/// loading, pricing and finding the tightest grant linear in tree size.</summary>
internal sealed class WorkTree
{
    internal readonly int[] Entry;
    private readonly record struct Step(int Road,int Next,int Turn,int Suffix);
    private readonly Step[] _steps;
    private readonly int[] _start;

    internal WorkTree(AccessRoutes routes, int[] entry, int[] next, int[] order)
    {
        Entry = entry;
        _steps = new Step[order.Length];
        for (int i=0;i<order.Length;i++)
        {
            int l=order[i], exit=next[l];
            // The temporary next array becomes a link-to-step index as
            // each suffix is finalized in destination-first order.
            _steps[i] = new(l,exit,routes.Movement(l,exit),exit<0 ? -1 : next[exit]);
            next[l]=i;
        }
        _start=new int[entry.Length];
        for(int i=0;i<entry.Length;i++) _start[i]=entry[i]<0 ? -1 : next[entry[i]];
    }

    // Sparse refill visits only paths with a bid. Read the tightest
    // grant or add the branch's weighted volume, without a path copy.
    internal double Bid(int origin,double vehicles,double[] load,double[] grant)
    {
        double ratio=1;
        for (int i=_start[origin];i>=0;i=_steps[i].Suffix)
        {
            int l=_steps[i].Road;
            if (vehicles>0) load[l]+=vehicles;
            else ratio=Math.Min(ratio,grant[l]);
        }
        return ratio;
    }

    internal bool Path(int origin,double[] spare,List<int> path)
    {
        path.Clear();
        for(int i=_start[origin];i>=0;i=_steps[i].Suffix)
        {
            var s=_steps[i];
            if(spare[s.Road]<=0 || (s.Turn>=0 && spare[s.Turn]<=0)) return false;
            path.Add(s.Road);
            if(s.Turn>=0) path.Add(s.Turn);
        }
        return true;
    }

    // One bounded detour search per active destination and peak. The cost
    // of a turn depends on both links, so a node-only reverse search can
    // incorrectly discard the best legal continuation.
    internal static WorkTree Detour(AccessRoutes routes, int d, double[] costs, CancellationToken token)
    {
        var g = routes.Graph;
        var distance = new double[routes.Links];
        Array.Fill(distance,double.PositiveInfinity);
        var next = new int[routes.Links];
        var queue = new PriorityQueue<int,double>();
        void Relax(int l,int exit,double suffix)
        {
            if (!(g.Links[l].CapacityPerHour > 0)) return;
            int turn = routes.Movement(l,exit);
            double candidate = costs[l] + suffix + (turn<0 ? 0 : costs[turn]);
            if (candidate>=distance[l]) return;
            distance[l]=candidate;
            next[l]=exit;
            queue.Enqueue(l,candidate);
        }
        var best = new double[g.Nodes.Length];
        Array.Fill(best,double.PositiveInfinity);
        var first = new int[g.Nodes.Length];
        Array.Fill(first,-1);
        foreach (int i in g.Gates[d].AccessNodes)
        {
            best[i]=0;
            foreach (int l in g.Incoming[i]) Relax(l,-1,0);
        }
        var order = new int[routes.Links];
        int count=0;
        while (queue.TryDequeue(out int l,out double cost))
        {
            if (cost!=distance[l]) continue;
            if ((count & 1023)==0) token.ThrowIfCancellationRequested();
            order[count++]=l;
            int i=g.Links[l].From;
            if (cost<best[i]) { best[i]=cost; first[i]=l; }
            if (best[i]>0)
                foreach (int prev in g.Incoming[i]) Relax(prev,l,cost);
        }

        // Retain only suffixes used from a legal parcel entry point.
        var used = new bool[routes.Links];
        var entry = new int[g.Gates.Length];
        Array.Fill(entry,-1);
        for (int h=0;h<entry.Length;h++)
        {
            if (h==d) continue;
            double min=double.PositiveInfinity;
            foreach (int i in g.Gates[h].AccessNodes)
                if (best[i]<min) { min=best[i]; entry[h]=first[i]; }
            for (int l=entry[h];l>=0 && !used[l];l=next[l]) used[l]=true;
        }
        int keep=0;
        for (int i=0;i<count;i++) if (used[order[i]]) order[keep++]=order[i];
        Array.Resize(ref order,keep);
        return new(routes,entry,next,order);
    }

    internal void Fold(double[] values,double[] scratch,bool minimum)
    {
        foreach (var s in _steps)
        {
            double v = values[s.Road];
            if (s.Turn>=0) v = minimum ? Math.Min(v,values[s.Turn]) : v+values[s.Turn];
            if (s.Next>=0) v = minimum ? Math.Min(v,scratch[s.Next]) : v+scratch[s.Next];
            scratch[s.Road]=v;
        }
    }

    internal void Push(double[] scratch, double[] loads, Action<int,int,double>? turns)
    {
        for (int i=_steps.Length-1;i>=0;i--)
        {
            var s=_steps[i];
            double v=scratch[s.Road];
            if (v<=0) continue;
            scratch[s.Road]=0;
            loads[s.Road]+=v;
            if (s.Turn>=0) loads[s.Turn]+=v;
            if (s.Next<0) continue;
            scratch[s.Next]+=v;
            turns?.Invoke(s.Road,s.Next,v);
        }
    }
}
