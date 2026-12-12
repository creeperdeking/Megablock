namespace Megablock;

[Flags]
public enum NetworkMode { None=0, Shared=1, Reroute=2, Both=Shared|Reroute }

/// <summary>One direction of recurring work trips. A compact row exists
/// only for destinations with jobs (AM) or resident workers (PM).</summary>
internal sealed class WorkDirection
{
    internal struct Leg
    {
        internal double Direct, Detour, Share, Offered, Reserved, ViaDetour, Ratio, GrantedShare;
        internal bool CanSplit;
        internal readonly double Time => Direct+(Detour-Direct)*Share;
    }

    private sealed class Row(WorkTree direct,int count)
    {
        internal readonly WorkTree Direct=direct;
        internal WorkTree? Other;
        internal readonly Leg[] Legs=new Leg[count];
    }
    private readonly Row[] _rows;
    private readonly int[] _destinations, _origins;
    private readonly int[] _slot;
    private readonly AccessRoutes _routes;
    private readonly double[] _scratch;
    private readonly bool _back;
    internal readonly double[] Load,Grant;
    internal ref Leg Get(int h,int j) => ref _rows[_back?h:j].Legs[_slot[_back?j:h]];

    internal WorkDirection(AccessRoutes routes, int[] homes, int[] jobs, bool back,CancellationToken token)
    {
        _routes=routes;
        _back=back;
        _origins=back?jobs:homes;
        _destinations=back?homes:jobs;
        _rows=new Row[routes.Graph.Gates.Length];
        _slot=new int[_rows.Length];
        for (int i=0;i<_origins.Length;i++) _slot[_origins[i]]=i;
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            _rows[d]=new(routes.WorkTree(d),_origins.Length);
        }
        Load=new double[routes.Gates];
        Grant=new double[routes.Gates];
        _scratch=new double[routes.Links];
    }

    private double[] Values(GateDelay[] delays)
    {
        var costs = new double[_routes.Gates];
        for (int i=0;i<costs.Length;i++)
            costs[i]=(i<_routes.Links ? _routes.Graph.Links[i].TimeSeconds : 0)
                + (_back ? delays[i].Back : delays[i].Out);
        return costs;
    }

    internal void FindDetours(GateDelay[] delays,CancellationToken token)
    {
        var costs=Values(delays);
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            _rows[d].Other=WorkTree.Detour(_routes,d,costs,token);
        }
    }

    internal void Times(GateDelay[] delays, double[][] free, double[][] target, bool update, CancellationToken token)
    {
        var costs=Values(delays);
        var gates=_routes.Graph.Gates;
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            void Sweep(WorkTree tree,bool other)
            {
                tree.Fold(costs,_scratch,false);
                for (int i=0;i<_origins.Length;i++)
                {
                    int h=_origins[i];
                    int a=_back?d:h, b=_back?h:d;
                    double min=free[a][b];
                    if (!double.IsFinite(min)) continue;
                    int l=tree.Entry[h];
                    double seconds=l<0 ? min : gates[h].ConnectorSeconds+gates[d].ConnectorSeconds+_scratch[l];
                    if (!double.IsFinite(seconds) || seconds<min-1e-6) throw new InvalidOperationException("Invalid route time.");
                    ref var v=ref row.Legs[i];
                    if (other) v.Detour=Math.Max(min,seconds);
                    else v.Direct=v.Detour=Math.Max(min,seconds);
                }
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
            for (int i=0;i<_origins.Length;i++)
            {
                int h=_origins[i], a=_back?d:h,b=_back?h:d;
                if (!double.IsFinite(free[a][b])) continue;
                ref var v=ref row.Legs[i];
                if (update)
                {
                    v.Offered=v.Reserved=v.ViaDetour=0;
                    v.Ratio=1;
                    // Damp the response to a cheaper path. Near ties retain
                    // the prior split instead of flipping the entire cohort.
                    if (row.Other!=null && Math.Abs(v.Direct-v.Detour)>1)
                        v.Share+=.5*((v.Detour<v.Direct?1:0)-v.Share);
                }
                target[a][b]=v.Time;
            }
        }
    }

    // Propagate the same shares in the proposal, reservation and price
    // sweeps. Primary and alternate trees can share roads and turns.
    internal void Push(double vehicles,Action<int,int,double>? turns,CancellationToken token)
    {
        Array.Clear(Load);
        Array.Clear(_scratch);
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            void Sweep(WorkTree tree,bool other)
            {
                for (int i=0;i<_origins.Length;i++)
                {
                    ref var v=ref row.Legs[i];
                    if (v.Offered<=0) continue;
                    int l=tree.Entry[_origins[i]];
                    if (l>=0) _scratch[l]+=vehicles*v.Offered*(other?v.Share:1-v.Share);
                }
                tree.Push(_scratch,Load,turns);
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
        }
    }

    internal void ApplyGrants(CancellationToken token)
    {
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            void Sweep(WorkTree tree,bool other)
            {
                tree.Fold(Grant,_scratch,true);
                for (int i=0;i<_origins.Length;i++)
                {
                    int l=tree.Entry[_origins[i]];
                    double ratio=l<0 ? 1 : _scratch[l];
                    ref var v=ref row.Legs[i];
                    if (other)
                    {
                        double take=v.Share*ratio;
                        v.Ratio+=take;
                        v.GrantedShare=v.Ratio>0?take/v.Ratio:0;
                    }
                    else
                    {
                        v.Ratio=(1-v.Share)*ratio;
                        v.GrantedShare=0;
                    }
                }
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
        }
    }

    internal void Reserve()
    {
        foreach (int d in _destinations)
            foreach (ref var v in _rows[d].Legs.AsSpan())
            {
                if (v.Offered>0)
                {
                    v.Reserved+=v.Offered;
                    v.ViaDetour+=v.Offered*v.GrantedShare;
                }
                (v.Share,v.GrantedShare)=(v.GrantedShare,v.Share);
            }
    }

    internal void Reopen()
    {
        foreach (int d in _destinations)
        {
            var row=_rows[d];
            // Recompute access against residual capacity for the next wave,
            // including alternatives that received no initial proposals.
            row.Direct.Fold(Grant,_scratch,true);
            for(int i=0;i<_origins.Length;i++)
            {
                ref var v=ref row.Legs[i];
                (v.Share,v.GrantedShare)=(v.GrantedShare,v.Share);
                v.Offered=0;
                int l=row.Direct.Entry[_origins[i]];
                v.Ratio=l<0 ? 1 : _scratch[l];
            }
            if (row.Other==null) continue;
            row.Other.Fold(Grant,_scratch,true);
            for(int i=0;i<_origins.Length;i++)
            {
                ref var v=ref row.Legs[i];
                int l=row.Other.Entry[_origins[i]];
                double room=l<0 ? 1 : _scratch[l];
                if (!v.CanSplit) { if(v.Share==1) v.Ratio=room; continue; }
                if (v.Ratio==0 && room>0) v.Share=1;
                if (room==0) v.Share=0;
                v.Ratio=Math.Max(v.Ratio,room);
            }
        }
    }

    internal void ClearOffers()
    {
        foreach(int d in _destinations)
            foreach (ref var v in _rows[d].Legs.AsSpan()) v.Offered=0;
    }
}
