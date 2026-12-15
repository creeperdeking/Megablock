using P = Megablock.SimulationParameters;

namespace Megablock;

// Shared/queued comparison methods and the reroute comparison's local
// reopening guard. The live solver never constructs this reservation ledger.
internal sealed class ComparisonReservations
{
    private const int Waves=P.Solver.Waves;
    private readonly WorkDirection _out,_back;
    private readonly AccessRoutes _routes;
    private readonly TrafficSettings _settings;
    private readonly int[] _homes;
    private readonly double _vehicles;
    private readonly bool _reroute,_proportionalRetry;
    private readonly List<(double Cost,int Home,int Slot)> _offers=new();

    internal static bool Required(NetworkMode mode) =>
        mode.HasFlag(NetworkMode.Shared) || mode==NetworkMode.Reroute;

    internal ComparisonReservations(NetworkMode mode,AccessRoutes routes,TrafficSettings settings,
        WorkDirection outward,WorkDirection back,int[] homes,double vehicles,bool reroute,bool proportionalRetry)
    {
        _routes=routes;
        _settings=settings;
        _out=outward;
        _back=back;
        _homes=homes;
        _vehicles=vehicles;
        _reroute=reroute;
        _proportionalRetry=proportionalRetry;
        if (mode.HasFlag(NetworkMode.Shared) && vehicles>0)
            Service=new(routes,settings,mode.HasFlag(NetworkMode.Queued));
    }

    internal void Begin(EdgeVolume[] desired)
    {
        Cut=Refilled=0;
        Service?.Begin(desired);
    }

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
        if (_reopening!=null) Service??=new(_routes,_settings,false,_reopening);
    }

    internal bool Guarded(int link) => _reopening?[link]==true;
    internal double Cut { get; private set; }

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
            var a=_out.Get(h,j);
            var b=_back.Get(h,j);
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
                var am=_out.Get(h,j);
                var pm=_back.Get(h,j);
                am.Offered+=w;
                pm.Offered+=w;
            }
            _out.Push(_vehicles,null,token);
            _back.Push(_vehicles,null,token);
            Service.Grants(_out.Load,_back.Load,_out.Grant,_back.Grant,token);
            _out.ApplyGrants(token);
            _back.ApplyGrants(token);
            _out.ClearOffers(token);
            _back.ClearOffers(token);
            double lost=0;
            foreach(int h in _homes)
            foreach(var (k,w) in proposal.ByOrigin[h])
            {
                int j=site(k);
                var a=_out.Get(h,j);
                var b=_back.Get(h,j);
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
