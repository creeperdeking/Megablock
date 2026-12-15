using System.IO.MemoryMappedFiles;
namespace Megablock;

/// <summary>A destination tree in directed link space. Shared suffixes make
/// loading, pricing and finding the tightest grant linear in tree size.</summary>
internal sealed partial class WorkTree
{
    // Large graphs retain only road and suffix index per step. The next
    // road and turn are determined by those two fields. Pack many immutable
    // trees in each mapping to avoid one file handle per destination.
    internal sealed class Storage
    {
        private MemoryMappedViewAccessor? _page;
        private long _end;
        private long[] _words=[];
        internal long[] Buffer(int count)
        {
            if (_words.Length<count) _words=new long[Math.Max(count,2*_words.Length)];
            return _words;
        }
        internal (MemoryMappedViewAccessor Page,long Offset) Allocate(long bytes)
        {
            if (_page==null || bytes>_page.Capacity-_end)
            {
                _page=TravelTable.Map(Math.Max(64L<<20,bytes));
                _end=0;
            }
            long start=_end;
            _end+=bytes;
            return (_page,start);
        }
    }

    private readonly record struct Step(int Road,int Next,int Turn,int Suffix);
    private readonly Step[]? _steps;
    private readonly int[]? _start;
    private readonly AccessRoutes _routes;
    private readonly MemoryMappedViewAccessor? _page;
    private readonly long _first,_origins;
    private readonly int _count;

    internal WorkTree(AccessRoutes routes, int[] entry, int[] next, ReadOnlySpan<int> order, Storage? storage=null)
    {
        _routes=routes;
        _count=order.Length;
        if (storage==null)
        {
            _steps=new Step[_count];
            _start=new int[entry.Length];
        }
        else
        {
            (_page,_first)=storage.Allocate(8L*_count+4L*entry.Length);
            _origins=_first+8L*_count;
        }
        var words=storage?.Buffer(_count);
        for (int i=0;i<order.Length;i++)
        {
            int l=order[i], exit=next[l], suffix=exit<0 ? -1 : next[exit];
            if (_page==null) _steps![i]=new(l,exit,routes.Movement(l,exit),suffix);
            else words![i]=((long)suffix<<32)|(uint)l;
            next[l]=i;
        }
        for(int i=0;i<entry.Length;i++)
        {
            int start=entry[i]<0 ? -1 : next[entry[i]];
            if (_page==null) _start![i]=start;
            else entry[i]=start;
        }
        if (_page!=null)
        {
            if (_count>0) _page.WriteArray(_first,words!,0,_count);
            if (entry.Length>0) _page.WriteArray(_origins,entry,0,entry.Length);
        }
    }

    private int Start(int h) => _page==null ? _start![h] : _page.ReadInt32(_origins+4L*h);
    private int Road(int i) => _page==null ? _steps![i].Road : (int)_page.ReadInt64(_first+8L*i);
    internal int Entry(int h)
    {
        int i=Start(h);
        return i>=0 ? Road(i) : -1;
    }
    private Step At(int i)
    {
        if (_page==null) return _steps![i];
        long word=_page.ReadInt64(_first+8L*i);
        int l=(int)word,suffix=(int)(word>>32);
        int exit=suffix<0 ? -1 : Road(suffix);
        return new(l,exit,_routes.Movement(l,exit),suffix);
    }

    // A small tree serves the same bids across both refill sweeps, all
    // tiers and all rounds. Flatten its road IDs once if they fit the
    // direction's budget. Movements are not part of this road-only test.
    internal sealed class Paths(int[] offset,int[] roads)
    {
        internal ReadOnlySpan<int> From(int h) => roads.AsSpan(offset[h],offset[h+1]-offset[h]);
    }

    internal Paths? CachePaths(ref int remaining)
    {
        if (_start==null || remaining<_start.Length+1) return null;
        var offset=new int[_start.Length+1];
        int length=0;
        for (int h=0;h<_start.Length;h++)
        {
            for (int i=_start[h];i>=0;i=_steps![i].Suffix)
                if (++length>remaining-offset.Length) return null;
            offset[h+1]=length;
        }
        remaining-=length+offset.Length;
        var roads=new int[length];
        int p=0;
        foreach (int start in _start)
            for (int i=start;i>=0;i=_steps![i].Suffix) roads[p++]=_steps![i].Road;
        return new(offset,roads);
    }

    // Refill visits all jobs at a home consecutively. In the return
    // direction they share the same destination tree. Bulk-read its steps
    // once after repeated use, retaining just one tree per route branch.
    internal sealed class Cursor
    {
        private WorkTree? _tree;
        private int _hits;
        private long[] _words=[];
        internal long[]? Read(WorkTree tree)
        {
            if (_tree!=tree)
            {
                _tree=tree;
                _hits=0;
            }
            if (++_hits<16) return null;
            if (_hits==16)
            {
                if (_words.Length<tree._count) _words=new long[Math.Max(tree._count,2*_words.Length)];
                tree._page!.ReadArray(tree._first,_words,0,tree._count);
            }
            return _words;
        }
    }

    internal double Bid(int origin,double vehicles,double[] load,double[] grant,List<int>? trace=null,
        Cursor? cursor=null)
    {
        double ratio=1;
        int i=Start(origin);
        if (i<0) return ratio;
        var words=_page!=null ? cursor?.Read(this) : null;
        while (i>=0)
        {
            int l;
            if (_page==null) { var step=_steps![i]; l=step.Road; i=step.Suffix; }
            else
            {
                long word=words!=null ? words[i] : _page.ReadInt64(_first+8L*i);
                l=(int)word;
                i=(int)(word>>32);
            }
            if (trace==null) load[l]+=vehicles;
            else
            {
                trace.Add(l);
                ratio=Math.Min(ratio,grant[l]);
            }
        }
        return ratio;
    }

    internal bool Path(int origin,double[] spare,List<int> path)
    {
        path.Clear();
        for(int i=Start(origin);i>=0;)
        {
            var s=At(i);
            i=s.Suffix;
            if(spare[s.Road]<=0 || (s.Turn>=0 && spare[s.Turn]<=0)) return false;
            path.Add(s.Road);
            if(s.Turn>=0) path.Add(s.Turn);
        }
        return true;
    }

    // One detour search per active destination and peak. The cost
    // of a turn depends on both links, so a node-only reverse search can
    // incorrectly discard the best legal continuation.
    internal static WorkTree Detour(AccessRoutes routes, int d, double[] costs, CancellationToken token,
        Storage? storage=null,DetourTargets? targets=null)
    {
        var g = routes.Graph;
        targets?.Begin(d);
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
            targets?.Settle(i);
            foreach (int l in g.Incoming[i]) Relax(l,-1,0);
        }
        var order = new int[routes.Links];
        int count=0;
        // Never clip a congested path at the hiring budget. It can become
        // affordable later. Finish the last priority including ties so the
        // original access-node order still breaks ties between entrances.
        double finish=targets?.Complete==true ? 0 : double.PositiveInfinity;
        while (queue.TryDequeue(out int l,out double cost))
        {
            if (cost>finish) break;
            if (cost!=distance[l]) continue;
            if ((count & 1023)==0) token.ThrowIfCancellationRequested();
            order[count++]=l;
            int i=g.Links[l].From;
            if (cost<best[i])
            {
                best[i]=cost;
                first[i]=l;
                if (targets!=null)
                {
                    targets.Settle(i);
                    if (targets.Complete) finish=cost;
                }
            }
            if (best[i]>0)
                foreach (int prev in g.Incoming[i]) Relax(prev,l,cost);
        }

        // Retain only suffixes used from a legal parcel entry point.
        var used = new bool[routes.Links];
        var entry = new int[g.Gates.Length];
        Array.Fill(entry,-1);
        for (int h=0;h<entry.Length;h++)
        {
            if (h==d || targets!=null && !targets.Includes(h)) continue;
            double min=double.PositiveInfinity;
            foreach (int i in g.Gates[h].AccessNodes)
                if (best[i]<min) { min=best[i]; entry[h]=first[i]; }
            for (int l=entry[h];l>=0 && !used[l];l=next[l]) used[l]=true;
        }
        int keep=0;
        for (int i=0;i<count;i++) if (used[order[i]]) order[keep++]=order[i];
        SimulationProfile.Count(targets==null ? "full detour settled links" : "bounded detour settled links",count);
        SimulationProfile.Count(targets==null ? "full detour retained links" : "bounded detour retained links",keep);
        return new(routes,entry,next,order.AsSpan(0,keep),storage);
    }

    // The corridor market constrains roads only. Read one destination at
    // a time, in tree order, without resolving junction movements or
    // issuing a mapped read for every link of every bid. The ordinary
    // Push and Fold below still include movements for routing and pricing.
    internal sealed class RoadSweep
    {
        private long[] _packed=[];
        private int[] _entries=[];
        private int[] _start=[];
        private Step[]? _steps;
        private int _count;
        private double[] _value=[];
        private byte[] _room=[];

        internal void Begin(WorkTree tree,int sites)
        {
            _count=tree._count;
            if (_value.Length<_count) _value=new double[_count];
            _steps=tree._steps;
            if (tree._page==null)
            {
                _start=tree._start!;
                return;
            }
            if (_packed.Length<_count) _packed=new long[Math.Max(_count,2*_packed.Length)];
            if (_entries.Length<sites) _entries=new int[sites];
            _start=_entries;
            if (_count>0) tree._page.ReadArray(tree._first,_packed,0,_count);
            if (sites>0) tree._page.ReadArray(tree._origins,_entries,0,sites);
        }

        // Each suffix index precedes its children. Index by tree step so a
        // shared tail is reduced once, including when several sites enter it.
        internal void Clear() => Array.Clear(_value,0,_count);

        internal void Add(int origin,double vehicles)
        {
            int i=_start[origin];
            if (i>=0) _value[i]+=vehicles;
        }

        internal void Push(double[] loads,RefillBatch.Trace? trace=null)
        {
            for (int i=_count-1;i>=0;i--)
            {
                double amount=_value[i];
                if (amount<=0) continue;
                var (road,suffix)=Edge(i);
                loads[road]+=amount;
                trace?.Record(road,amount);
                if (suffix>=0) _value[suffix]+=amount;
            }
        }

        internal void Fold(double[] grants)
        {
            for (int i=0;i<_count;i++)
            {
                var (road,suffix)=Edge(i);
                _value[i]=suffix<0 ? grants[road] : Math.Min(grants[road],_value[suffix]);
            }
        }

        // A single traversal propagates outward and return availability.
        // Bit 0 is morning, bit 1 evening. No road means no constraint.
        internal void FoldRoom(byte[] room)
        {
            if (_room.Length<_count) _room=new byte[_count];
            for (int i=0;i<_count;i++)
            {
                var (road,suffix)=Edge(i);
                _room[i]=suffix<0 ? room[road] : (byte)(room[road]&_room[suffix]);
            }
        }

        internal bool HasRoom(int origin,int direction)
        {
            int i=_start[origin];
            return i<0 || (_room[i]&direction)!=0;
        }

        internal double Ratio(int origin)
        {
            int i=_start[origin];
            return i<0 ? 1 : _value[i];
        }

        private (int Road,int Suffix) Edge(int i)
        {
            if (_steps!=null) return (_steps[i].Road,_steps[i].Suffix);
            long word=_packed[i];
            return ((int)word,(int)(word>>32));
        }
    }

    internal void Fold(double[] values,double[] scratch,bool minimum)
    {
        SimulationProfile.Count("work fold links",_count);
        for (int i=0;i<_count;i++)
        {
            var s=At(i);
            double v = values[s.Road];
            if (s.Turn>=0) v = minimum ? Math.Min(v,values[s.Turn]) : v+values[s.Turn];
            if (s.Next>=0) v = minimum ? Math.Min(v,scratch[s.Next]) : v+scratch[s.Next];
            scratch[s.Road]=v;
        }
    }

    // Both operations use the same immutable successor and turn. Preserve
    // the addition order and the minimum over the entire remaining path.
    internal void FoldWithResponse(double[] costs,double[] times,double[] response,double[] steps)
    {
        SimulationProfile.Count("work fold links",_count);
        for (int i=0;i<_count;i++)
        {
            var s=At(i);
            double time=costs[s.Road],step=response[s.Road];
            if (s.Turn>=0)
            {
                time+=costs[s.Turn];
                step=Math.Min(step,response[s.Turn]);
            }
            if (s.Next>=0)
            {
                time+=times[s.Next];
                step=Math.Min(step,steps[s.Next]);
            }
            times[s.Road]=time;
            steps[s.Road]=step;
        }
    }

    internal void FoldChanges(double[] values,double[] scratch,bool minimum,RouteChanges.Track<double,WorkTree> track)
    {
        var previous=track.Read(this,_count,out bool valid);
        if (previous==null) { Fold(values,scratch,minimum); return; }
        int reused=0;
        for (int i=0;i<_count;i++)
        {
            var s=At(i);
            double old=previous[i];
            if (valid && (!track.Any || !track.Gate[s.Road] && (s.Turn<0 || !track.Gate[s.Turn]) &&
                (s.Next<0 || !track.Changed[s.Next])))
            {
                scratch[s.Road]=old;
                track.Changed[s.Road]=false;
                reused++;
                continue;
            }
            double v=values[s.Road];
            if (s.Turn>=0) v=minimum ? Math.Min(v,values[s.Turn]) : v+values[s.Turn];
            if (s.Next>=0) v=minimum ? Math.Min(v,scratch[s.Next]) : v+scratch[s.Next];
            track.Changed[s.Road]=v!=old;
            previous[i]=scratch[s.Road]=v;
        }
        track.Store(this,reused);
    }

    internal void Push(double[] scratch, double[] loads, Action<int,int,double>? turns)
    {
        for (int i=_count-1;i>=0;i--)
        {
            var s=At(i);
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
