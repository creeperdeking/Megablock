namespace Megablock;

[Flags]
public enum NetworkMode
{
    None=0, Shared=1, Reroute=2, Both=Shared|Reroute, Fixed=4,
    Queued=Shared|8, QueuedBoth=Queued|Reroute, Spillback=16|Reroute
}

/// <summary>One direction of recurring work trips. A compact row exists
/// only for destinations with jobs (AM) or resident workers (PM).</summary>
internal sealed partial class WorkDirection
{
    // Five binary64 values per direction. Reservation methods alone need
    // the last four fields. Large rows can be paged without rounding costs.
    internal readonly struct Leg(TravelTable.Row values,System.Collections.BitArray flags,int slot,int stride)
    {
        private readonly int _offset=slot*stride;
        internal double Direct { get=>values[_offset+0]; set=>values[_offset+0]=value; }
        internal double Detour { get=>values[_offset+1]; set=>values[_offset+1]=value; }
        internal double Share { get=>values[_offset+2]; set=>values[_offset+2]=value; }
        internal double Offered { get=>values[_offset+5]; set=>values[_offset+5]=value; }
        internal double Ratio { get=>values[_offset+3]; set=>values[_offset+3]=value; }
        internal double Response { get=>values[_offset+4]; set=>values[_offset+4]=value; }
        internal double Reserved { get=>values[_offset+6]; set=>values[_offset+6]=value; }
        internal double ViaDetour { get=>values[_offset+7]; set=>values[_offset+7]=value; }
        internal double GrantedShare { get=>values[_offset+8]; set=>values[_offset+8]=value; }
        internal bool CanSplit { get=>flags[slot*2]; set=>flags[slot*2]=value; }
        internal bool HasRoom { get=>flags[slot*2+1]; set=>flags[slot*2+1]=value; }
        internal double Time => Direct+(Detour-Direct)*Share;
    }

    private sealed class Row(WorkTree direct,TravelTable.Row values,WorkPairs.Columns columns,int stride)
    {
        internal readonly WorkTree Direct=direct;
        internal WorkTree? Other;
        internal WorkTree.Paths? Primary,Alternate;
        internal bool TriedPrimary,TriedAlternate;
        internal readonly WorkPairs.Columns Columns=columns;
        private readonly System.Collections.BitArray _flags=new(2*columns.Count);
        internal bool HasRoom(int column) => _flags[Columns.Slot(column)*2+1];
        internal Leg this[int column] => At(Columns.Slot(column));
        internal Leg At(int slot) => new(values,_flags,slot,stride);
    }
    private readonly bool _shared;
    private readonly WorkTree.Storage? _storage;
    private readonly Row[] _rows;
    private readonly int[] _destinations, _origins;
    private readonly int[] _slot;
    private readonly AccessRoutes _routes;
    private readonly double[] _scratch;
    private readonly bool _back;
    private readonly TrafficParcel[] _sites;
    internal readonly double[] Load,Grant;
    internal Leg Get(int h,int j) => _rows[_back?h:j][_slot[_back?j:h]];
    internal bool HasRoom(int h,int j) => _rows[_back?h:j].HasRoom(_slot[_back?j:h]);

    // Workplaces are already grouped by home. Write a single table in that
    // order, then read it by column for the morning and by row for the return.
    // Avoid dirtying both mapped leg tables for every assignment and reload.
    private readonly WorkPairs? _pairs;
    private WorkOffers? _offers;
    internal WorkOffers Offers((int Destination,double Workers)[][] workplaces,CancellationToken token,
        Func<int,int,double,double>? grant=null)
    {
        if (!_back) throw new InvalidOperationException("Expected home destinations.");
        _offers??=new(_destinations.Length,_origins.Length,_storage!=null,_pairs);
        for (int i=0;i<_destinations.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            int h=_destinations[i];
            _offers.Clear(i);
            foreach (var (j,w) in workplaces[h])
                _offers.Set(i,_slot[j],grant==null ? w : grant(h,j,w));
            _offers.Flush(i);
        }
        return _offers;
    }

    // At most 16 MiB per direction for managed, repeatedly used paths.
    // Large graphs retain shared suffixes and use bounded return readers.
    private int _pathBudget=16*1024*1024/sizeof(int);
    private readonly WorkTree.Cursor? _primaryReader,_alternateReader;

    internal void Request(int h,int j,double vehicles)
    {
        var row=_rows[_back?h:j];
        int origin=_back?j:h;
        double share=row[_slot[origin]].Share;
        if (share!=1)
        {
            if (!row.TriedPrimary)
            {
                row.Primary=row.Direct.CachePaths(ref _pathBudget);
                row.TriedPrimary=true;
            }
            double amount=vehicles*(1-share);
            if (row.Primary!=null)
                foreach (int l in row.Primary.From(origin)) Load[l]+=amount;
            else row.Direct.Bid(origin,amount,Load,Grant,cursor:_primaryReader);
        }
        if (share!=0)
        {
            if (!row.TriedAlternate)
            {
                row.Alternate=row.Other!.CachePaths(ref _pathBudget);
                row.TriedAlternate=true;
            }
            double amount=vehicles*share;
            if (row.Alternate!=null)
                foreach (int l in row.Alternate.From(origin)) Load[l]+=amount;
            else row.Other!.Bid(origin,amount,Load,Grant,cursor:_alternateReader);
        }
    }

    // Both branches are borrowed until the next bid in this direction.
    private readonly List<int> _primaryPath=new(),_alternatePath=new();
    internal readonly ref struct RoadBid(ReadOnlySpan<int> primary,ReadOnlySpan<int> alternate,double share,double ratio)
    {
        internal RoadBid(ReadOnlySpan<int> path,int split,double share,double ratio)
            : this(path[..split],path[split..],share,ratio) {}
        private readonly ReadOnlySpan<int> _primary=primary;
        private readonly ReadOnlySpan<int> _alternate=alternate;
        private readonly double _share=share;
        internal readonly double Ratio=ratio;
        internal void Add(double[] load,double vehicles)
        {
            double a=vehicles*(1-_share),b=vehicles*_share;
            foreach (int l in _primary) load[l]+=a;
            foreach (int l in _alternate) load[l]+=b;
        }
    }

    private ReadOnlySpan<int> Trace(WorkTree tree,WorkTree.Paths? paths,int origin,
        List<int> scratch,WorkTree.Cursor? reader,scoped ref double ratio)
    {
        if (paths!=null)
        {
            var path=paths.From(origin);
            foreach (int l in path) ratio=Math.Min(ratio,Grant[l]);
            return path;
        }
        scratch.Clear();
        ratio=Math.Min(ratio,tree.Bid(origin,0,Load,Grant,scratch,reader));
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(scratch);
    }

    internal RoadBid Bid(int h,int j)
    {
        var row=_rows[_back?h:j];
        int origin=_back?j:h;
        double share=row[_slot[origin]].Share;
        double ratio=1;
        var direct=share==1 ? default : Trace(row.Direct,row.Primary,origin,_primaryPath,_primaryReader,ref ratio);
        var other=share==0 ? default : Trace(row.Other!,row.Alternate,origin,_alternatePath,_alternateReader,ref ratio);
        return new(direct,other,share,ratio);
    }

    internal bool Path(int h,int j,bool detour,double[] spare,List<int> path)
    {
        var row=_rows[_back?h:j];
        var tree=detour ? row.Other : row.Direct;
        return tree!=null && tree.Path(_back?j:h,spare,path);
    }

    internal WorkDirection(AccessRoutes routes, int[] homes, int[] jobs, bool back,CancellationToken token,
        TrafficParcel[] sites,WorkTree?[] direct,bool shared,WorkPairs? pairs=null)
    {
        _sites=sites;
        _shared=shared;
        _pairs=pairs;
        if (TravelTable.Large(sites.Length)) _storage=new();
        _routes=routes;
        _back=back;
        if (back && _storage!=null)
        {
            _primaryReader=new();
            _alternateReader=new();
        }
        _origins=back?jobs:homes;
        _destinations=back?homes:jobs;
        _rows=new Row[routes.Graph.Gates.Length];
        _slot=(back ? pairs?.JobSlots : pairs?.HomeSlots) ?? WorkPairs.Slots(_rows.Length,_origins);
        int stride=shared?9:5;
        var columns=back ? pairs?.ByHome : pairs?.ByJob;
        var values=TravelTable.WorkRows(_destinations.Length,_origins.Length,stride,_storage!=null,columns);
        Func<int,WorkTree>? tree=null;
        int index=0;
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var path=direct[d]??=routes.Direct(d) ?? (tree??=routes.WorkTrees(_storage))(d);
            _rows[d]=new(path,values[index],columns?[index] ?? new(_origins.Length),stride);
            index++;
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

    private TurnAccessibility? _detourBounds;
    internal void FindDetours(GateDelay[] delays,CancellationToken token,TurnAccessibility? bounds=null,bool transfers=false,
        TransferAreas? areas=null)
    {
        transfers|=areas!=null;
        if (transfers && bounds!=null) throw new InvalidOperationException("Run the two routing experiments separately.");
        var costs=Values(delays);
        var matrix=transfers ? new DirectionalTransfers(_routes,costs,token,areas:areas) : null;
        _detourBounds=bounds;
        var targets=bounds==null ? null : new DetourTargets(_routes.Graph,bounds.WorkRoute,_origins,_back);
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            _rows[d].Alternate=null;
            _rows[d].TriedAlternate=false;
            _rows[d].Other=matrix?.Search(d,token,_storage) ?? WorkTree.Detour(_routes,d,costs,token,_storage,targets);
        }
    }

    private double[]? _response;
    private double[]? _steps;

    private static void ApplyResponse(Leg v,bool other,double step)
    {
        // Only the current and newly preferred routes can gain traffic together.
        if (!other || v.Share==1 && v.Detour<v.Direct) v.Response=step;
        else if (v.Share>0 || v.Detour<v.Direct) v.Response=Math.Min(v.Response,step);
    }

    internal static double Response(double error) =>
        Math.Clamp(SimulationParameters.Labour.FullResponseSeconds / Math.Abs(error),
            SimulationParameters.Labour.MinimumResponse,1);

    // Every origin using a road or turn sees the same directional step.
    // These are numerical weights only. They never enter travel times.
    internal void SetResponse(GateDelay[] raw,GateDelay[] expected)
    {
        _response??=new double[raw.Length];
        for (int i=0;i<raw.Length;i++)
        {
            double error=_back ? raw[i].Back-expected[i].Back : raw[i].Out-expected[i].Out;
            // An empty road can look stable immediately after a mass withdrawal.
            // Reopen gradually, without slowing any mandatory reduction.
            double previous=_response[i];
            double target=Response(error);
            const double keep=1-SimulationParameters.Solver.NetworkWeight;
            // Repeated shocks signal that the previous step was still too
            // large. Shrink on each miss and grow only after a quiet price.
            _response[i]=previous==0 ? target : target==1 ? Math.Min(1,previous/keep) :
                Math.Max(SimulationParameters.Labour.MinimumResponse,Math.Min(target,previous*keep));
        }
    }

    internal void Times(GateDelay[] delays, TravelTable free, TravelTable? target, bool update, CancellationToken token,
        bool coordinate=false,RouteChanges? changes=null,bool joint=false)
    {
        joint&=coordinate;
        if (joint && changes!=null) throw new InvalidOperationException("Run the routing studies separately.");
        bool unit=joint && !_response!.AsSpan().ContainsAnyExcept(1d);
        if (joint)
        {
            SimulationProfile.Count(unit ? "unit response directions" : "joint response directions");
            if (!unit) _steps??=new double[_routes.Links];
        }
        var costs=Values(delays);
        int peak=_back ? 1 : 0;
        var time=update ? changes?.Expected[peak] : changes?.Observed[peak];
        var response=coordinate ? changes?.Response[peak] : null;
        time?.Begin(_routes,costs);
        response?.Begin(_routes,_response!);
        var gates=_routes.Graph.Gates;
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            void Sweep(WorkTree tree,bool other)
            {
                if (joint && !unit) tree.FoldWithResponse(costs,_scratch,_response!,_steps!);
                else if (time==null) tree.Fold(costs,_scratch,false);
                else tree.FoldChanges(costs,_scratch,false,time);
                // Published prices include excluded destinations. Observations
                // and grant updates need only the retained state.
                var columns=target==null ? row.Columns : new WorkPairs.Columns(_origins.Length);
                foreach (int i in columns)
                {
                    int h=_origins[i];
                    int a=_back?d:h, b=_back?h:d;
                    double min=free[a][b];
                    if (!double.IsFinite(min))
                    {
                        int missing=joint && !other ? row.Columns.Find(i) : -1;
                        if (missing>=0)
                        {
                            var unreachable=row.At(missing);
                            unreachable.Response=1;
                        }
                        continue;
                    }
                    int l=tree.Entry(h);
                    // The primary sweep already priced both fields. A pruned
                    // branch must not give an excluded job a delay-free trip.
                    if (other && l<0 && _detourBounds!=null && !_detourBounds.WorkRoute(a,b)) continue;
                    double seconds=l<0 ? min : gates[h].ConnectorSeconds+gates[d].ConnectorSeconds+_scratch[l];
                    if (!double.IsFinite(seconds) || seconds<min-1e-6) throw new InvalidOperationException("Invalid route time.");
                    if (_sites[a].Parking!=null)
                    {
                        var parking=BlockParking.Costs(_sites[a].Parking,_sites[b].Parking);
                        seconds+=_back ? parking.Back : parking.Out;
                    }
                    seconds=Math.Max(min,seconds);
                    int slot=row.Columns.Find(i);
                    if (slot<0)
                    {
                        // A finite excluded day cannot split. Begin would snap
                        // to the cheaper leg. Preserve its arithmetic, including
                        // rounding, without retaining any per-round history.
                        if (!other) target![a][b]=seconds;
                        else
                        {
                            double direct=target![a][b];
                            if (seconds<direct) target[a][b]=direct+(seconds-direct);
                        }
                        continue;
                    }
                    var v=row.At(slot);
                    if (other) v.Detour=seconds;
                    else v.Direct=v.Detour=seconds;
                    if (joint) ApplyResponse(v,other,unit || l<0 ? 1 : _steps![l]);
                }
                if (!coordinate || joint) return;
                if (response==null) tree.Fold(_response!,_scratch,true);
                else tree.FoldChanges(_response!,_scratch,true,response);
                foreach (int i in row.Columns)
                {
                    int l=tree.Entry(_origins[i]);
                    double step=l<0 ? 1 : _scratch[l];
                    ApplyResponse(row[i],other,step);
                }
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
            if (target==null) continue;
            foreach (int i in row.Columns)
            {
                int h=_origins[i], a=_back?d:h,b=_back?h:d;
                if (!double.IsFinite(free[a][b])) continue;
                var v=row[i];
                if (update)
                {
                    if (_shared) v.Offered=v.Reserved=v.ViaDetour=0;
                    v.Ratio=1;
                    if (!coordinate) v.Response=1;
                    // Damp the response to a cheaper path. Near ties retain
                    // the prior split instead of flipping the entire cohort.
                    if (row.Other!=null && Math.Abs(v.Direct-v.Detour)>1)
                        v.Share+=.5*v.Response*((v.Detour<v.Direct?1:0)-v.Share);
                }
                target[a][b]=v.Time;
            }
        }
        time?.Report();
        response?.Report();
    }

    // Propagate the same shares in the proposal, reservation and price
    // sweeps. Primary and alternate trees can share roads and turns.
    internal void Push(double vehicles,Action<int,int,double>? turns,CancellationToken token,WorkOffers? offers=null)
    {
        if (offers==null && !_shared) throw new InvalidOperationException("Missing work offers.");
        var read=offers?.Reader(_back);
        int destination=0;
        Array.Clear(Load);
        Array.Clear(_scratch);
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            var offered=read?.Invoke(destination++);
            void Sweep(WorkTree tree,bool other)
            {
                foreach (int i in row.Columns)
                {
                    var v=row[i];
                    double amount=offered==null ? v.Offered : offered[i];
                    if (amount<=0) continue;
                    int l=tree.Entry(_origins[i]);
                    if (l>=0) _scratch[l]+=vehicles*amount*(row.Other==null ? 1 : other?v.Share:1-v.Share);
                }
                tree.Push(_scratch,Load,turns);
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
        }
    }

    // Keep the priced route split fixed. A commuter needs both legs,
    // including each branch carrying a nonzero fraction of a leg.
    private readonly WorkTree.RoadSweep _roads=new();
    internal void CorridorGrants(WorkDirection back,byte[]? room,int changed,CancellationToken token)
    {
        for (int d=0;d<_sites.Length;d++)
        {
            token.ThrowIfCancellationRequested();
            var am=(changed&1)!=0 ? _rows[d] : null;
            var pm=(changed&2)!=0 ? back._rows[d] : null;
            if (am!=null)
            {
                FoldRoads(_roads,am.Direct,room);
                Publish(am,_roads,room);
            }
            if (pm==null) continue;
            if (!ReferenceEquals(am?.Direct,pm.Direct)) back.FoldRoads(_roads,pm.Direct,room);
            back.Publish(pm,_roads,room);
        }
    }

    private void FoldRoads(WorkTree.RoadSweep sweep,WorkTree tree,byte[]? room)
    {
        sweep.Begin(tree,_sites.Length);
        if (room==null) sweep.Fold(Grant);
        else sweep.FoldRoom(room);
    }

    private void Publish(Row row,WorkTree.RoadSweep direct,byte[]? room)
    {
        if (row.Other!=null) FoldRoads(_alternateGrants,row.Other,room);
        int direction=_back ? 2 : 1;
        foreach (int i in row.Columns)
        {
            var v=row[i];
            int origin=_origins[i];
            double share=row.Other==null ? 0 : v.Share;
            if (room!=null)
                v.HasRoom=(share==1 || direct.HasRoom(origin,direction)) &&
                    (share==0 || _alternateGrants.HasRoom(origin,direction));
            else
                v.Ratio=Math.Min(share==1 ? 1 : direct.Ratio(origin),
                    share==0 ? 1 : _alternateGrants.Ratio(origin));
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
                    int l=tree.Entry(_origins[i]);
                    double ratio=l<0 ? 1 : _scratch[l];
                    var v=row[i];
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
            for (int i=0;i<_origins.Length;i++)
            {
                var v=_rows[d][i];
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
                var v=row[i];
                (v.Share,v.GrantedShare)=(v.GrantedShare,v.Share);
                v.Offered=0;
                int l=row.Direct.Entry(_origins[i]);
                v.Ratio=l<0 ? 1 : _scratch[l];
            }
            if (row.Other==null) continue;
            row.Other.Fold(Grant,_scratch,true);
            for(int i=0;i<_origins.Length;i++)
            {
                var v=row[i];
                int l=row.Other.Entry(_origins[i]);
                double room=l<0 ? 1 : _scratch[l];
                if (!v.CanSplit) { if(v.Share==1) v.Ratio=room; continue; }
                if (v.Ratio==0 && room>0) v.Share=1;
                if (room==0) v.Share=0;
                v.Ratio=Math.Max(v.Ratio,room);
            }
        }
    }

    internal void ClearOffers(CancellationToken token)
    {
        foreach(int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            for (int i=0;i<_origins.Length;i++)
            {
                var v=_rows[d][i];
                v.Offered=0;
            }
        }
    }
}
