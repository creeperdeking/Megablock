using System.Diagnostics;

namespace Megablock;

// GP-184 reduces only the repeated forward sweeps. The detailed movements,
// gate order, signal policy, service checks and road storage stay authoritative.
internal sealed partial class SpillbackStudy
{
    [ThreadStatic] internal static bool UseSections;
    internal sealed class InvalidSection : Exception {}
    internal int Candidates,Pairs,Projected,Retained;
    internal int QueueSkips,SmallQueueSkips,SupplySkips,ServiceSkips;
    internal double CompileSeconds,ProjectSeconds,ExpandSeconds;
    private readonly record struct Pair(int A,int B);
    private Pair[]? _pairs;
    private Pair[]? _joined;
    private int _used;

    partial void CompileSections(AccessRoutes routes,CancellationToken token)
    {
        if (!UseSections) return;
        long start=Stopwatch.GetTimestamp();
        var graph=routes.Graph;
        var keep=DirectionalTransfers.ProtectedRoads(graph,token);
        var access=new bool[graph.Nodes.Length];
        foreach (var gate in graph.Gates)
            foreach (int i in gate.AccessNodes) access[i]=true;
        const int width=4*SimConstants.BlockCells;
        var cell=graph.Nodes.Select(p=>(Math.Floor((double)p.XCells/width),Math.Floor((double)p.YCells/width))).ToArray();
        for (int i=0;i<keep.Length;i++)
        {
            var link=graph.Links[i];
            keep[i]|=link.CapacityPerHour<=0 || cell[link.From]!=cell[link.To];
        }
        var taken=new bool[Roads.Length];
        var pairs=new List<Pair>();
        foreach (int a in _active)
        {
            token.ThrowIfCancellationRequested();
            var first=graph.Links[a];
            var outgoing=Roads[a].Outgoing;
            if (keep[a] || access[first.To] || outgoing.Count==0) continue;
            int b=_moves[outgoing[0]].To;
            if (b<0 || a==b || keep[b] || first.To!=graph.Links[b].From ||
                first.From==graph.Links[b].To || Roads[a].Capacity!=Roads[b].Capacity) continue;
            // Count starts and ends too. Insist on a single shared movement
            // per represented class, with no phase at the internal join.
            if (Roads[b].Incoming.Count!=outgoing.Count) continue;
            int mask=0;
            foreach (int i in outgoing)
            {
                ref var m=ref _moves[i];
                int bit=1<<m.Kind;
                if (m.To!=b || m.Gate>=0 || (mask&bit)!=0) { mask=0; break; }
                mask|=bit;
            }
            if (mask==0) continue;
            Candidates++;
            if (taken[a] || taken[b]) continue;
            taken[a]=taken[b]=true;
            pairs.Add(new(a,b));
        }
        Pairs=pairs.Count;
        _pairs=pairs.ToArray();
        _joined=new Pair[Pairs];
        CompileSeconds=Stopwatch.GetElapsedTime(start).TotalSeconds;
    }

    private bool CanJoin(int a,int b)
    {
        for (int k=0;k<Classes;k++)
        {
            ref var x=ref _state[a*Classes+k];
            ref var y=ref _state[b*Classes+k];
            if (x.Queue!=0 || y.Queue!=0)
            {
                QueueSkips++;
                double queued=0;
                for (int c=k;c<Classes;c++) queued+=_state[a*Classes+c].Queue+_state[b*Classes+c].Queue;
                if (queued<=1e-6) SmallQueueSkips++;
                return false;
            }
            if (x.In<0 || x.In>x.Out || x.Out!=y.In) { SupplySkips++; return false; }
        }
        foreach (int i in Roads[a].Outgoing)
            if (_flows[_moves[i].Slot].Grant!=_moves[i].Pending) { ServiceSkips++; return false; }
        foreach (int i in Roads[b].Outgoing)
            if (_flows[_moves[i].Slot].Grant!=_moves[i].Pending) { ServiceSkips++; return false; }
        return true;
    }

    private void Redirect(int a,int target)
    {
        foreach (int i in Roads[a].Incoming)
        {
            ref var f=ref _flows[_moves[i].Slot];
            f=new Flow(target) { Grant=f.Grant };
        }
    }

    partial void ProjectSections()
    {
        if (_pairs==null) return;
        long start=Stopwatch.GetTimestamp();
        foreach (var p in _pairs)
        {
            if (!CanJoin(p.A,p.B)) { Retained++; continue; }
            _joined![_used++]=p;
            _pending[p.A]=false;
            Redirect(p.A,p.B);
            for (int k=0;k<Classes;k++)
                _state[p.B*Classes+k].In=_state[p.A*Classes+k].In;
        }
        if (_used>0)
        {
            int count=0;
            for (int i=0;i<_count;i++)
                if (_pending[_next[i]]) _next[count++]=_next[i];
            _count=count;
        }
        Projected+=_used;
        ProjectSeconds+=Stopwatch.GetElapsedTime(start).TotalSeconds;
    }

    partial void ExpandSections()
    {
        if (_used==0) return;
        long start=Stopwatch.GetTimestamp();
        foreach (var p in _joined.AsSpan(0,_used))
        {
            Redirect(p.A,p.A);
            foreach (int i in Roads[p.A].Outgoing)
            {
                ref var m=ref _moves[i];
                ref var grant=ref _flows[m.Slot].Grant;
                ref var x=ref _state[p.A*Classes+m.Kind];
                double accepted=_state[p.B*Classes+m.Kind].In;
                // Every change since projection was a cut. No extra service
                // or storage may appear when the internal grant is restored.
                if (!(accepted>=0 && accepted<=x.In && x.In<=grant)) throw new InvalidSection();
                grant=x.In=x.Out=accepted;
            }
        }
        _used=0;
        ExpandSeconds+=Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
}
