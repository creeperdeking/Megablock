using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>One turn-local shared work allocation. Shopping keeps the
/// original free-flow path policy. No data here funds physical activity.</summary>
internal sealed partial class WorkNetwork
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void Checkpoint(string stage);

    internal const int Limit=P.Solver.NetworkRounds, Waves=P.Solver.Waves;
    private readonly WorkDirection _out,_back;
    private readonly int[] _homes,_jobs;
    private readonly WorkAccess _free;
    private readonly AccessRoutes _routes;
    private readonly double _vehicles;
    private readonly bool _reroute;
    private readonly bool _proportionalRetry;
    private readonly List<(double Cost,int Home,int Slot)> _offers = new();
    internal bool Spillback { get; }
    internal bool Coordinate { get; init; }

    internal double HiringStep(int h,int j) => Coordinate
        ? Math.Min(_out.Get(h,j).Response,_back.Get(h,j).Response) : 1;
    internal double Refilled { get; private set; }
    internal SharedService? Service { get; private set; }
    private bool[]? _reopening;

    // A single link whose delay alone exhausted the whole commute budget
    // can go from full demand to zero in one update. Limit the rebound on
    // those links only, using the existing shared work allocation.
    internal void GuardReopening(GateDelay[] observed)
    {
        if (_vehicles<=0) return;
        for (int l=0;l<_routes.Links;l++)
        {
            if (Math.Max(observed[l].Out,observed[l].Back)<=Commute.Budget) continue;
            _reopening??=new bool[_routes.Links];
            _reopening[l]=true;
        }
        if (_reopening!=null) Service??=new(_routes,_free.Settings,false,_reopening);
    }

    internal bool Guarded(int link) => _reopening?[link]==true;
    internal double Cut { get; private set; }
    internal double Diverted { get; private set; }
    internal double RouteChange { get; private set; }
    internal double Discrepancy { get; private set; }
    internal void Verify(EdgeVolume[] actual)
    {
        _corridors?.Verify(actual);
        if (_initialized && Service!=null) Discrepancy=Service.Verify(actual);
    }
    private bool _initialized;
    private readonly double[][] _previous;
    private readonly double[][] _raw;
    private readonly double[][] _oldShare;

    internal WorkNetwork(WorkAccess free, AccessRoutes routes, NetworkMode mode,CancellationToken token,
        bool proportionalRetry)
    {
        Spillback = mode == NetworkMode.Spillback;
        _free=free;
        _routes=routes;
        _proportionalRetry=proportionalRetry;
        var s=free.Settings;
        _vehicles=TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
        int n=free.Parcels.Length;
        _homes=Enumerable.Range(0,n).Where(h=>free.Workforce[h]>0).ToArray();
        _jobs=Enumerable.Range(0,n).Where(j=>free.Jobs[j]>0).ToArray();
        _out=new(routes,_homes,_jobs,false,token,free.Parcels);
        _back=new(routes,_homes,_jobs,true,token,free.Parcels);
        _reroute=mode.HasFlag(NetworkMode.Reroute) && _vehicles>0;
        if (mode.HasFlag(NetworkMode.Shared) && _vehicles>0)
            Service=new(routes,s,mode.HasFlag(NetworkMode.Queued));
        double[][] Rows(int stride) => free.Workforce.Select(w=>w>0 ? new double[stride*n] : Array.Empty<double>()).ToArray();
        _previous=Rows(1);
        _raw=Rows(1);
        _oldShare=Rows(2);
    }

    // Route changes invalidate the fixed-path inversion used by 6F. Keep
    // both actual OD sums at the pressure used in the latest calculation.
    internal double Raw(int h,int j,bool previous) => (previous?_previous:_raw)[h][j];

    internal void Load(Employment matches,EdgeVolume[] desired,Action<int,int,EdgeVolume> turn,CancellationToken token)
    {
        _out.ClearOffers();
        _back.ClearOffers();
        foreach (int h in _homes)
            foreach (var (j,w) in matches.Workplaces[h])
                _out.Get(h,j).Offered=_back.Get(h,j).Offered=w;
        _out.Push(_vehicles,(l,t,v)=>turn(l,t,new() { WorkOut=v }),token);
        _back.Push(_vehicles,(l,t,v)=>turn(l,t,new() { WorkBack=v }),token);
        // AccessRoutes adds the movement totals once from the turn array.
        for (int l=0;l<_free.Network.Links.Length;l++)
        {
            desired[l].WorkOut=_out.Load[l];
            desired[l].WorkBack=_back.Load[l];
        }
    }

    internal (double[][] Out,double[][] Back) Times(GateDelay[] delays,CancellationToken token,
        bool update=false,bool activeOnly=false)
    {
        // Office-to-office access at the start of a turn and hypothetical
        // catchments for empty blocks still need delays in both directions.
        // Only a private check of assigned commutes can skip that sweep.
        var (a,b)=activeOnly
            ? (_free.Outward.Select(v=>(double[])v.Clone()).ToArray(),
               _free.Homeward.Select(v=>(double[])v.Clone()).ToArray())
            : _routes.Costs(_free,delays,token);
        _out.Times(delays,_free.Outward,a,update,token,update && Coordinate);
        _back.Times(delays,_free.Homeward,b,update,token,update && Coordinate);
        return (a,b);
    }

    // Price the submitted assignment on its actual route shares before
    // changing them. Both the economic check and fractional hiring use this.
    internal GateDelay[] Observe(CongestionEstimate pressure,CancellationToken token)
    {
        var raw=pressure.Resources.Select(r=>r.Delay).ToArray();
        _out.Times(raw,_free.Outward,null,false,token);
        _back.Times(raw,_free.Homeward,null,false,token);
        foreach (int h in _homes)
        foreach (int j in _jobs)
        {
            _previous[h][j]=_out.Get(h,j).Time+_back.Get(h,j).Time;
            _oldShare[h][j*2]=_out.Get(h,j).Share;
            _oldShare[h][j*2+1]=_back.Get(h,j).Share;
        }
        return raw;
    }

    internal (double[][] Out,double[][] Back) Begin(CongestionEstimate pressure,GateDelay[] raw,
        GateDelay[] expected,CancellationToken token)
    {
        Cut=Diverted=RouteChange=Refilled=0;
        if (!_initialized && _reroute)
        {
            _out.FindDetours(raw,token);
            Checkpoint("outward detours");
            _back.FindDetours(raw,token);
        }
        Checkpoint("return detours");
        _initialized=true;
        Service?.Begin(pressure.Desired);
        if (Coordinate)
        {
            _out.SetResponse(raw,expected);
            _back.SetResponse(raw,expected);
        }
        var times=Times(expected,token,true);
        foreach(int h in _homes)
        foreach(int j in _jobs)
        {
            if (!double.IsFinite(_free.Outward[h][j]+_free.Homeward[h][j])) continue;
            ref var a=ref _out.Get(h,j);
            ref var b=ref _back.Get(h,j);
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
        foreach (int j in _jobs)
        {
            ref var a=ref _out.Get(h,j);
            ref var b=ref _back.Get(h,j);
            if (!double.IsFinite(_free.Outward[h][j]+_free.Homeward[h][j])) continue;
            if (a.Reserved>0)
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
        foreach(int h in _homes)
        foreach(int j in _jobs)
            _raw[h][j]=_out.Get(h,j).Time+_back.Get(h,j).Time;
    }

    internal void Measure(Employment matches)
    {
        foreach (int h in _homes)
        foreach (var (j,w) in matches.Workplaces[h])
        {
            double a=_out.Get(h,j).Share,b=_back.Get(h,j).Share;
            Diverted+=w*(a+b);
            RouteChange+=w*(Math.Abs(a-_oldShare[h][j*2])+Math.Abs(b-_oldShare[h][j*2+1]));
        }
    }

    // First distribute access proportionally, then clear the remaining
    // offers in increasing wage-adjusted commute cost. Stocks only decrease
    // during this pass. A rejected path cannot gain room later in the pass.
    private void FillSpare(double[] left,double[] openings,double[] assigned,
        List<(int Destination,double Workers)>?[] hired,Func<int,int> site,
        Func<int,int,bool> eligible,Func<int,int,double> cost,CancellationToken token)
    {
        var pool=Service!;
        pool.PrepareSpare();
        var offers=_offers;
        offers.Clear();
        foreach(int h in _homes)
        {
            token.ThrowIfCancellationRequested();
            if(left[h]<=1e-8) continue;
            for(int k=0;k<openings.Length;k++)
                if(openings[k]>1e-8 && eligible(h,k)) offers.Add((cost(h,k),h,k));
        }
        offers.Sort();
        var am=new List<int>();
        var pm=new List<int>();
        int count=0;
        foreach(var (_,h,k) in offers)
        {
            if ((count++ & 2047)==0) token.ThrowIfCancellationRequested();
            if(left[h]<=1e-8 || openings[k]<=1e-8) continue;
            int j=site(k);
            ref var a=ref _out.Get(h,j);
            ref var b=ref _back.Get(h,j);
            // Prefer the fastest pair, then the cheaper of the two single
            // substitutions. Each individual full day must be eligible.
            bool amFirst=Math.Abs(a.Direct-a.Detour)<=Math.Abs(b.Direct-b.Detour);
            for (int p=0;p<(_reroute?4:1);p++)
            {
                bool da=(a.Detour<a.Direct) ^ ((p & (amFirst?1:2))!=0);
                bool db=(b.Detour<b.Direct) ^ ((p & (amFirst?2:1))!=0);
                if ((da?a.Detour:a.Direct)+(db?b.Detour:b.Direct)>Commute.Budget) continue;
                if (!_out.Path(h,j,da,pool.SpareOut,am) || !_back.Path(h,j,db,pool.SpareBack,pm)) continue;
                double amount=pool.Take(am,pm,Math.Min(left[h],openings[k])*_vehicles)/_vehicles;
                if (amount<=0) continue;
                (hired[h]??=new()).Add((k,amount));
                a.Reserved+=amount;
                b.Reserved+=amount;
                if(da) a.ViaDetour+=amount;
                if(db) b.ViaDetour+=amount;
                assigned[h]+=amount;
                Refilled+=amount;
                left[h]=Math.Max(0,left[h]-amount);
                openings[k]=Math.Max(0,openings[k]-amount);
                if(left[h]<=1e-8 || openings[k]<=1e-8) break;
            }
        }
        pool.CountBinding();
    }

    internal TrafficDemand.Allocation Allocate(double[] workers,double[] capacities,
        Func<int,int> site,Func<int,int,bool> eligible,Func<int,int,double> cost,double tau,CancellationToken token,
        List<PriorityBid>? priority=null)
    {
        if (Service==null)
            return TrafficDemand.AllocateCapacity(workers,capacities,eligible,cost,tau,token,repair:true,priority);
        int n=workers.Length;
        var left=(double[])workers.Clone();
        var openings=(double[])capacities.Clone();
        var assigned=new double[n];
        var hired=new List<(int Destination,double Workers)>?[n];
        bool cleared=false;
        bool Open(int h,int k) => eligible(h,k) && _out.Get(h,site(k)).Ratio>0 && _back.Get(h,site(k)).Ratio>0;
        for(int pass=0;pass<Waves;pass++)
        {
            if (!left.Any(w=>w>1e-8) || !openings.Any(v=>v>1e-8)) break;
            // Preferred proposals still need grants in both directions.
            var proposal=TrafficDemand.AllocateCapacity(left,openings,Open,cost,tau,token,repair:true,pass==0 ? priority : null);
            if (proposal.Assigned.Sum()<=1e-8) break;
            foreach (int h in _homes)
            foreach (var (k,w) in proposal.ByOrigin[h])
            {
                int j=site(k);
                _out.Get(h,j).Offered+=w;
                _back.Get(h,j).Offered+=w;
            }
            _out.Push(_vehicles,null,token);
            _back.Push(_vehicles,null,token);
            Service.Grants(_out.Load,_back.Load,_out.Grant,_back.Grant,token);
            _out.ApplyGrants(token);
            _back.ApplyGrants(token);
            _out.ClearOffers();
            _back.ClearOffers();
            double lost=0;
            foreach(int h in _homes)
            foreach(var (k,w) in proposal.ByOrigin[h])
            {
                int j=site(k);
                ref var a=ref _out.Get(h,j);
                ref var b=ref _back.Get(h,j);
                double take=w*Math.Min(1,Math.Min(a.Ratio,b.Ratio));
                lost+=w-take;
                if(take<=0) continue;
                (hired[h]??=new()).Add((k,take));
                a.Offered+=take;
                b.Offered+=take;
                assigned[h]+=take;
                left[h]=Math.Max(0,left[h]-take);
                openings[k]=Math.Max(0,openings[k]-take);
            }
            if(pass==0) Cut+=lost;
            _out.Reserve();
            _back.Reserve();
            _out.Push(_vehicles,null,token);
            _back.Push(_vehicles,null,token);
            Service.Commit(_out.Load,_back.Load,_out.Grant,_back.Grant);
            _out.Reopen();
            _back.Reopen();
            if (!_proportionalRetry)
            {
                FillSpare(left,openings,assigned,hired,site,eligible,cost,token);
                cleared=true;
                break;
            }
            if(lost<=1e-8) break;
        }
        var result=new (int Destination,double Workers)[n][];
        var residual=new double[n];
        for(int h=0;h<n;h++)
        {
            result[h]=hired[h]?.ToArray() ?? [];
            bool unresolved=left[h]<=1e-8;
            if(!unresolved && !cleared)
                for(int k=0;k<openings.Length;k++)
                    if(openings[k]>1e-8 && Open(h,k)) { unresolved=true; break; }
            if(unresolved) { residual[h]=left[h]; left[h]=0; }
        }
        return new(assigned,left,residual,openings,result,0);
    }
}
