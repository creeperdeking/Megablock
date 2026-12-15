using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>One turn-local shared work allocation. Shopping keeps the
/// original free-flow path policy. No data here funds physical activity.</summary>
internal sealed partial class WorkNetwork
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void Checkpoint(string stage);
    partial void AuditTransfers(GateDelay[] raw,CancellationToken token);

    internal const int Limit=P.Solver.NetworkRounds;
    private readonly WorkDirection _out,_back;
    private readonly int[] _homes,_jobs;
    private readonly WorkAccess _free;
    private readonly AccessRoutes _routes;
    private readonly double _vehicles;
    private readonly bool _reroute;
    internal ComparisonReservations? Reservations { get; }
    internal SharedService? Service => Reservations?.Service;
    private CorridorBudget? _corridors;
    internal CorridorBudget CreateCorridors()
    {
        if (Reservations!=null || _corridors!=null)
            throw new InvalidOperationException("The work network already has a capacity allocator.");
        return _corridors=new(_routes,_free.Settings,_vehicles,_out,_back);
    }

    internal bool Spillback { get; }
    internal bool Coordinate { get; init; }
    internal TurnAccessibility? DetourBounds { get; set; }
    internal bool TransferDetours { get; set; }
    internal bool MergeTransferAreas { get; set; }
    internal RouteChanges? Changes { get; private set; }
    internal void TrackChanges() => Changes=new(_routes);
    internal bool JointResponse { get; set; }

    internal double HiringStep(int h,int j) => Coordinate
        ? Math.Min(_out.Get(h,j).Response,_back.Get(h,j).Response) : 1;
    internal double Diverted { get; private set; }
    internal double RouteChange { get; private set; }
    internal double Discrepancy { get; private set; }
    internal void Verify(EdgeVolume[] actual)
    {
        _corridors?.Verify(actual);
        if (_initialized && Service!=null) Discrepancy=Service.Verify(actual);
    }
    private bool _initialized;
    private readonly TravelTable.Row[] _history;
    private readonly WorkPairs? _pairs;
    internal WorkPairs? Pairs => _pairs;
    private WorkPairs.Columns JobsFor(int h) => _pairs?.ByHome[_homeSlot[h]] ?? new(_jobs.Length);
    private int HistorySlot(int h,int j) => 3*JobsFor(h).Slot(_jobSlot[j]);
    private readonly int[] _homeSlot,_jobSlot;

    internal WorkNetwork(WorkAccess free, AccessRoutes routes, NetworkMode mode,CancellationToken token,
        bool proportionalRetry,TurnAccessibility? sparse=null)
    {
        Spillback = mode == NetworkMode.Spillback;
        _free=free;
        _routes=routes;
        var s=free.Settings;
        _vehicles=TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
        int n=free.Parcels.Length;
        _homes=Enumerable.Range(0,n).Where(h=>free.Workforce[h]>0).ToArray();
        _jobs=Enumerable.Range(0,n).Where(j=>free.Jobs[j]>0).ToArray();
        // The free-flow tie choice depends only on the destination. Both
        // peaks can use the same immutable tree. Detours remain directional.
        var direct=new WorkTree?[n];
        // Reroute may enable its reopening service after the first price.
        bool reserve=ComparisonReservations.Required(mode);
        long rectangle=(long)_homes.Length*_jobs.Length;
        if (sparse!=null)
        {
            if (mode!=NetworkMode.Spillback || Commute.RouteSplitLimit>Commute.HiringLimit)
                throw new InvalidOperationException("Sparse work requires the live commute limits.");
            var pairs=new WorkPairs(_homes,_jobs,sparse,free.Outward,free.Homeward,token);
            if (pairs.Count<rectangle) _pairs=pairs;
        }
        SimulationProfile.Count("active work rectangle",rectangle);
        SimulationProfile.Count("stored work pairs",_pairs?.Count ?? rectangle);
        _out=new(routes,_homes,_jobs,false,token,free.Parcels,direct,reserve,_pairs);
        _back=new(routes,_homes,_jobs,true,token,free.Parcels,direct,reserve,_pairs);
        _reroute=mode.HasFlag(NetworkMode.Reroute) && _vehicles>0;
        if (reserve)
            Reservations=new(mode,routes,s,_out,_back,_homes,_vehicles,_reroute,proportionalRetry);
        _homeSlot=_pairs?.HomeSlots ?? WorkPairs.Slots(n,_homes);
        _jobSlot=_pairs?.JobSlots ?? WorkPairs.Slots(n,_jobs);
        _history=TravelTable.WorkRows(_homes.Length,_jobs.Length,3,TravelTable.Large(n),_pairs?.ByHome);
    }

    // Observe saves the previous pair cost and both shares. Finish prices
    // the new shares in the directional legs immediately before the audit.
    internal double Raw(int h,int j,bool previous) => previous
        ? _history[_homeSlot[h]][HistorySlot(h,j)] : _out.Get(h,j).Time+_back.Get(h,j).Time;

    internal void Load(Employment matches,EdgeVolume[] desired,Action<int,int,EdgeVolume> turn,CancellationToken token)
    {
        var offers=_back.Offers(matches.Workplaces,token);
        _out.Push(_vehicles,(l,t,v)=>turn(l,t,new() { WorkOut=v }),token,offers);
        _back.Push(_vehicles,(l,t,v)=>turn(l,t,new() { WorkBack=v }),token,offers);
        // AccessRoutes adds the movement totals once from the turn array.
        for (int l=0;l<_free.Network.Links.Length;l++)
        {
            desired[l].WorkOut=_out.Load[l];
            desired[l].WorkBack=_back.Load[l];
        }
    }

    internal (TravelTable Out,TravelTable Back) Times(GateDelay[] delays,CancellationToken token,
        bool update=false,bool activeOnly=false)
    {
        // Office-to-office access at the start of a turn and hypothetical
        // catchments for empty blocks still need delays in both directions.
        // Only a private check of assigned commutes can skip that sweep.
        var (a,b)=activeOnly
            ? (_free.Outward.Copy(token),_free.Homeward.Copy(token))
            : _routes.Costs(_free,delays,token,changes:update ? Changes?.Fallback : null);
        // Keep initial and independent review prices on the full sweep.
        var changes=update ? Changes : null;
        _out.Times(delays,_free.Outward,a,update,token,update && Coordinate,changes,JointResponse);
        _back.Times(delays,_free.Homeward,b,update,token,update && Coordinate,changes,JointResponse);
        return (a,b);
    }

    // Independent review and the household sample read assigned pairs only.
    // Freeze both directions before any later route changes. Keep neither
    // a reference to the mutable network nor two square free-flow copies.
    internal Func<int,int,Commute> ReviewPrices(GateDelay[] delays,CancellationToken token)
    {
        if (_pairs==null)
        {
            var times=Times(delays,token,activeOnly:true);
            return (h,j)=>new(times.Out[h][j],times.Back[h][j]);
        }
        _out.Times(delays,_free.Outward,null,false,token);
        _back.Times(delays,_free.Homeward,null,false,token);
        var index=_pairs;
        var homeSlot=_homeSlot;
        var rows=TravelTable.WorkRows(_homes.Length,_jobs.Length,2,TravelTable.Large(_free.Parcels.Length),index.ByHome);
        foreach (int h in _homes)
        {
            token.ThrowIfCancellationRequested();
            var row=rows[homeSlot[h]];
            int slot=0;
            foreach (int column in index.ForHome(h))
            {
                int j=_jobs[column];
                row[slot++]=_out.Get(h,j).Time;
                row[slot++]=_back.Get(h,j).Time;
            }
        }
        return (h,j)=>
        {
            int slot=2*index.JobSlot(h,j);
            var row=rows[homeSlot[h]];
            return new(row[slot],row[slot+1]);
        };
    }

    // Price the submitted assignment on its actual route shares before
    // changing them. Both the economic check and fractional hiring use this.
    internal GateDelay[] Observe(CongestionEstimate pressure,CancellationToken token)
    {
        var raw=pressure.Resources.Select(r=>r.Delay).ToArray();
        ObserveRoutes(raw,token);
        return raw;
    }

    private void ObserveRoutes(GateDelay[] raw,CancellationToken token)
    {
        _out.Times(raw,_free.Outward,null,false,token,changes:Changes);
        _back.Times(raw,_free.Homeward,null,false,token,changes:Changes);
        foreach (int h in _homes)
        {
            token.ThrowIfCancellationRequested();
            var row=_history[_homeSlot[h]];
            int slot=0;
            foreach (int column in JobsFor(h))
            {
                int j=_jobs[column];
                var a=_out.Get(h,j);
                var b=_back.Get(h,j);
                row[slot++]=a.Time+b.Time;
                row[slot++]=a.Share;
                row[slot++]=b.Share;
            }
        }
    }

    internal (TravelTable Out,TravelTable Back) Begin(CongestionEstimate pressure,GateDelay[] raw,
        GateDelay[] expected,CancellationToken token)
    {
        Diverted=RouteChange=0;
        if (!_initialized && _reroute)
        {
            AuditTransfers(raw,token);
            var areas=MergeTransferAreas ? new TransferAreas(_routes.Graph,_homes.Length+_jobs.Length,token) : null;
            using var stage=SimulationProfile.Stage("outward detours");
            _out.FindDetours(raw,token,DetourBounds,TransferDetours,areas);
            Checkpoint("outward detours");
            stage.Next("return detours");
            _back.FindDetours(raw,token,DetourBounds,TransferDetours,areas);
        }
        Checkpoint("return detours");
        using var update=SimulationProfile.Stage(_initialized ? "recurring work route update" : "first work route update");
        _initialized=true;
        Reservations?.Begin(pressure.Desired);
        if (Coordinate)
        {
            _out.SetResponse(raw,expected);
            _back.SetResponse(raw,expected);
        }
        var times=Times(expected,token,true);
        foreach(int h in _homes)
        foreach(int column in JobsFor(h))
        {
            int j=_jobs[column];
            if (!double.IsFinite(_free.Outward[h][j]+_free.Homeward[h][j])) continue;
            var a=_out.Get(h,j);
            var b=_back.Get(h,j);
            // Any combination used for a split must be legal for a full
            // day. Near the cutoff use only the cheapest complete pair.
            a.CanSplit=b.CanSplit=_reroute &&
                Math.Max(a.Direct,a.Detour)+Math.Max(b.Direct,b.Detour)<=Commute.RouteSplitLimit;
            if (!a.CanSplit)
            {
                a.Share=a.Detour<a.Direct?1:0;
                b.Share=b.Detour<b.Direct?1:0;
            }
            times.Out[h][j]=a.Time;
            times.Back[h][j]=b.Time;
        }
        return times;
    }

    internal void Finish(WorkAccess plan, CancellationToken token)
    {
        foreach (int h in _homes)
        foreach (int column in JobsFor(h))
        {
            int j=_jobs[column];
            var a=_out.Get(h,j);
            var b=_back.Get(h,j);
            if (!double.IsFinite(_free.Outward[h][j]+_free.Homeward[h][j])) continue;
            if (Reservations!=null && a.Reserved>0)
            {
                a.Share=Math.Clamp(a.ViaDetour/a.Reserved,0,1);
                b.Share=Math.Clamp(b.ViaDetour/b.Reserved,0,1);
            }
            plan.Outward[h][j]=a.Time;
            plan.Homeward[h][j]=b.Time;
        }
        var delays=plan.Congestion!.Resources.Select(r=>r.Delay).ToArray();
        _out.Times(delays,_free.Outward,null,false,token);
        _back.Times(delays,_free.Homeward,null,false,token);
    }

    internal void Measure(Employment matches)
    {
        foreach (int h in _homes)
        foreach (var (j,w) in matches.Workplaces[h])
        {
            double a=_out.Get(h,j).Share,b=_back.Get(h,j).Share;
            Diverted+=w*(a+b);
            int slot=HistorySlot(h,j);
            RouteChange+=w*(Math.Abs(a-_history[_homeSlot[h]][slot+1])+Math.Abs(b-_history[_homeSlot[h]][slot+2]));
        }
    }
}
