namespace Megablock;

/// <summary>One simultaneous admission pass over proposed shopping tours.
/// Work has already been assigned. A shopping car must fit both legs
/// on the same road and movement resources used by the pressure estimate.</summary>
internal sealed class ShoppingRoads
{
    private readonly WorkAccess _free;
    private readonly AccessRoutes _routes;
    private readonly WorkNetwork? _network;
    internal RouteChanges? Changes => _network?.Changes;
    private readonly List<(EdgeVolume Profile,int Bins)> _periods=new();
    private readonly double _share;

    internal ShoppingRoads(WorkAccess free,AccessRoutes routes,WorkNetwork? network)
    {
        _free=free;
        _routes=routes;
        _network=network;
        var s=free.Settings;
        _share=Math.Clamp(s.ShoppingCarModePercent/100,0,1);
        for (int b=TrafficSettings.Steps-1;b>=0;b--)
        {
            var f=new EdgeVolume {
                WorkOut=TrafficSettings.Fraction(s.ToWork,b),WorkBack=TrafficSettings.Fraction(s.FromWork,b),
                ShopOut=TrafficSettings.Fraction(s.Shopping,b),ShopBack=s.ShoppingReturnFraction(b) };
            if (_periods.Count>0 && _periods[^1].Profile.Equals(f))
                _periods[^1]=(f,_periods[^1].Bins+1);
            else _periods.Add((f,1));
        }
    }

    // For a queue to clear by midnight, every suffix of the day must have
    // enough service for its new requests. With constant rates, check the
    // ends of each period. Never use spare capacity from before a request.
    // Green splits are frozen on the proposals. Reopening links additionally
    // protect the work reservation in each individual bin.
    private double[] Grants(EdgeVolume[] demand,CancellationToken token)
    {
        var grants=new double[demand.Length];
        Array.Fill(grants,1);
        var work=new double[demand.Length];
        var shop=new double[demand.Length];
        var remaining=new double[demand.Length];
        var requested=new double[demand.Length];
        int duration=0;
        const double bins=TrafficSettings.StepsPerHour;
        void Limit(int g,double perHour)
        {
            double room=perHour/bins-work[g];
            remaining[g]+=duration*room;
            requested[g]+=duration*shop[g];
            if (requested[g]>0)
                grants[g]=Math.Min(grants[g],Math.Max(0,remaining[g])/requested[g]);
            if (g<_routes.Links && shop[g]>0 && _network?.Reservations?.Guarded(g)==true)
                grants[g]=Math.Min(grants[g],Math.Max(0,room)/shop[g]);
        }
        foreach (var (f,length) in _periods)
        {
            duration=length;
            token.ThrowIfCancellationRequested();
            for (int g=0;g<demand.Length;g++)
            {
                ref var v=ref demand[g];
                work[g]=v.WorkOut*f.WorkOut+v.WorkBack*f.WorkBack;
                shop[g]=v.ShopOut*f.ShopOut+v.ShopBack*f.ShopBack;
                if (g<_routes.Links) Limit(g,_routes.Graph.Links[g].CapacityPerHour);
            }
            double Request(int g)=>(work[g]+shop[g])*bins;
            (double,double) Turns(int l)=>(Request(_routes.Left(l)),Request(_routes.Through(l)));
            foreach (var j in _routes.Junctions)
            {
                foreach (var a in IntersectionModel.SignalService(j,Turns))
                {
                    const double lane=IntersectionModel.SaturationFlowPerLane;
                    Limit(_routes.Left(a.IncomingLink),a.LeftGreen*IntersectionModel.LeftTurnLanes*lane);
                    Limit(_routes.Through(a.IncomingLink),a.ThroughCapacity(lane));
                }
            }
        }
        _network?.Service?.LimitShopping(demand,grants);
        return grants;
    }

    internal RetailPlan Admit(RetailPlan plan,Employment matches,CancellationToken token)
    {
        var rows=plan.ByOrigin;
        var denied=new double[rows.Length];
        plan=plan with { RoadDenied=denied };
        if (_share==0 || !rows.Any(r=>r.Length>0)) return plan;
        using var stage=SimulationProfile.Stage("shopping road loads");
        var offered=_routes.Aggregate(_free,_free.Settings,token,matches,plan,_network);
        stage.Next("shopping service limits");
        var grants=Grants(offered.Desired,token);
        if (!grants.Any(g=>g<1)) return plan;
        stage.Next("shopping path grants");
        var ratios=rows.Select(r=>new double[r.Length]).ToArray();
        _routes.ShoppingGrants(grants,rows,ratios,token,Changes?.Grants);
        stage.Next("shopping road bookings");
        var road=new (int Destination,double Visits)[rows.Length][];
        Array.Clear(plan.Customers);
        for (int h=0;h<rows.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            int served=0;
            road[h]=new (int,double)[rows[h].Length];
            for (int k=0;k<rows[h].Length;k++)
            {
                var (j,v)=rows[h][k];
                double admitted=v*ratios[h][k];
                double lost=(v-admitted)*_share;
                denied[h]+=lost;
                double visits=v-lost;
                if (visits<=0) continue;
                road[h][served]=(j,admitted);
                rows[h][served++]=(j,visits);
                plan.Customers[j]+=visits;
            }
            Array.Resize(ref rows[h],served);
            Array.Resize(ref road[h],served);
            plan.Unmet[h]+=denied[h];
        }
        return plan with { RoadTrips=road };
    }
}
