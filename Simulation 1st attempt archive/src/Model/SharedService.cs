namespace Megablock;

/// <summary>Simultaneous work reservations, in daily vehicles, on a frozen
/// service plan. Both directions and all qualification tiers consume
/// the same road and signal resources, including any queued work.</summary>
internal sealed class SharedService
{
    internal sealed record Period(EdgeVolume Profile,double PhaseOut,double PhaseBack,double[] Room,double[] Supply);
    private readonly Period[] _periods;
    private readonly List<WorkLimit>[] _limits;
    internal WorkQueue? Queue { get; }
    private readonly AccessRoutes _routes;
    private readonly double[] _out, _back;
    private EdgeVolume[] _reference = null!;
    private bool _ready;
    internal double MaxExcess { get; private set; }
    internal int Binding { get; private set; }
    internal double[] Peak { get; }
    internal readonly double[] SpareOut, SpareBack;
    private readonly double[] _together;
    private readonly bool[] _marked;

    private readonly bool[]? _reopening;

    internal SharedService(AccessRoutes routes,TrafficSettings s,bool queued=false,bool[]? reopening=null)
    {
        _routes=routes;
        _reopening=reopening;
        _out=new double[routes.Gates];
        _back=new double[routes.Gates];
        Peak=new double[routes.Gates];
        SpareOut=new double[routes.Gates];
        SpareBack=new double[routes.Gates];
        _together=new double[routes.Gates];
        _marked=new bool[routes.Gates];
        _limits=Enumerable.Range(0,routes.Gates).Select(_=>new List<WorkLimit>()).ToArray();
        var profiles=new Dictionary<(EdgeVolume,double,double),Period>();
        var bins=new Period[TrafficSettings.Steps];
        EdgeVolume prior=default;
        for (int b=0;b<TrafficSettings.Steps;b++)
        {
            var f=new EdgeVolume { WorkOut=TrafficSettings.Fraction(s.ToWork,b),WorkBack=TrafficSettings.Fraction(s.FromWork,b),
                ShopOut=TrafficSettings.Fraction(s.Shopping,b),ShopBack=s.ShoppingReturnFraction(b) };
            // Retain a phase for work that could clear in the next bin.
            // These rates size the signal only. Arrivals use the original curve.
            double am=queued ? Math.Max(f.WorkOut,prior.WorkOut) : f.WorkOut;
            double pm=queued ? Math.Max(f.WorkBack,prior.WorkBack) : f.WorkBack;
            var key=(f,am,pm);
            if(!profiles.TryGetValue(key,out var period))
                profiles.Add(key,period=new(f,am,pm,new double[routes.Gates],queued ? new double[routes.Gates] : []));
            bins[b]=period;
            prior=f;
        }
        _periods=profiles.Values.Where(p=>p.PhaseOut+p.PhaseBack>0).ToArray();
        if(queued) Queue=new(bins,routes.Gates);
    }

    internal void LimitShopping(EdgeVolume[] proposed,double[] grants)
    {
        if (_ready) Queue?.LimitShopping(proposed,grants);
    }

    internal void Begin(EdgeVolume[] reference)
    {
        _reference=reference;
        Array.Clear(_out);
        Array.Clear(_back);
        Array.Clear(Peak);
        MaxExcess=0;
        Binding=0;
        _ready=false;
    }

    // Fix green splits BEFORE allocating, including in later qualification
    // tiers. Reserve the preceding round's served shopping trips. The final
    // check measures any difference when shops are restaffed.
    private void Freeze(double[] offeredOut, double[] offeredBack, CancellationToken token)
    {
        const double bins=TrafficSettings.StepsPerHour;
        if (_reopening!=null)
        {
            // Protect the previous admitted shopping profile during reopening.
            // New visits are then limited to the remaining actual room.
            for (int l=0;l<_routes.Links;l++)
            {
                _limits[l].Clear();
                if (!_reopening[l]) continue;
                foreach (var p in _periods)
                {
                    var f=p.Profile;
                    double shops=_reference[l].ShopOut*f.ShopOut+_reference[l].ShopBack*f.ShopBack;
                    _limits[l].Add(new(f.WorkOut,f.WorkBack,Math.Max(0,_routes.Graph.Links[l].CapacityPerHour/bins-shops)));
                }
            }
            _ready=true;
            return;
        }
        foreach (var (f,am,pm,room,supply) in _periods)
        {
            token.ThrowIfCancellationRequested();
            double Shops(int k) => _reference[k].ShopOut*f.ShopOut+_reference[k].ShopBack*f.ShopBack;
            double Requests(int k) => (Shops(k) + Math.Max(offeredOut[k],_reference[k].WorkOut)*am
                + Math.Max(offeredBack[k],_reference[k].WorkBack)*pm)*bins;
            void Set(int g,double available)
            {
                if (supply.Length>0) supply[g]=available;
                room[g]=Math.Max(0,available-Shops(g));
            }
            (double,double) Turns(int l) => (Requests(_routes.Left(l)),Requests(_routes.Through(l)));
            for (int l=0;l<_routes.Links;l++)
                Set(l,_routes.Graph.Links[l].CapacityPerHour/bins);
            Array.Clear(room,_routes.Links,room.Length-_routes.Links);
            foreach (var junction in _routes.Junctions)
            foreach (var a in IntersectionModel.SignalService(junction, Turns))
            {
                if (a.Infeasible) throw new InvalidOperationException("No feasible shared green plan.");
                int left=_routes.Left(a.IncomingLink), through=left+1;
                const double lane=IntersectionModel.SaturationFlowPerLane/bins;
                Set(left,lane*IntersectionModel.LeftTurnLanes*a.LeftGreen);
                Set(through,a.ThroughCapacity(lane));
            }
        }
        for(int g=0;g<_limits.Length;g++)
        {
            if((g & 255)==0) token.ThrowIfCancellationRequested();
            var limits=_limits[g];
            limits.Clear();
            if(Queue!=null) Queue.Compile(g,limits);
            else foreach(var p in _periods) limits.Add(new(p.Profile.WorkOut,p.Profile.WorkBack,p.Room[g]));
        }
        _ready=true;
    }

    // All simultaneous proposals using a gate get the same fraction in a
    // given bin. A path can reserve only the minimum along its entire length.
    internal void Grants(double[] offeredOut,double[] offeredBack,double[] grantOut,double[] grantBack,
        CancellationToken token)
    {
        if (!_ready) Freeze(offeredOut,offeredBack,token);
        Array.Fill(grantOut,1);
        Array.Fill(grantBack,1);
        for (int g=0;g<_limits.Length;g++)
        foreach (var (am,pm,room) in _limits[g])
        {
            double added = am*offeredOut[g]+pm*offeredBack[g];
            if (added<=0) continue;
            double left = Math.Max(0,room-am*_out[g]-pm*_back[g]);
            if (left>=added) continue;
            double ratio = left/added;
            if (am>0) grantOut[g]=Math.Min(grantOut[g],ratio);
            if (pm>0) grantBack[g]=Math.Min(grantBack[g],ratio);
        }
    }

    internal void Commit(double[] grantedOut,double[] grantedBack,double[] availableOut,double[] availableBack)
    {
        for (int i=0;i<_out.Length;i++)
        {
            _out[i]+=grantedOut[i];
            _back[i]+=grantedBack[i];
        }
        Binding=0;
        Array.Fill(availableOut,1);
        Array.Fill(availableBack,1);
        for (int g=0;g<_limits.Length;g++)
        foreach (var (am,pm,room) in _limits[g])
        {
            double used = _out[g]*am+_back[g]*pm;
            MaxExcess = Math.Max(MaxExcess,used-room);
            if (!(MaxExcess<=1e-7)) throw new InvalidOperationException("Shared service overdrawn.");
            if (room-used<1e-8)
            {
                if(am>0) availableOut[g]=0;
                if(pm>0) availableBack[g]=0;
            }
            if (room>0) Peak[g]=Math.Max(Peak[g],used/room);
        }
        foreach (var r in Peak) if (r>=1-1e-8) Binding++;
    }

    // Spare capacity in daily vehicles. A directed gate used on both
    // legs must have room for the sum in every overlapping time bin.
    private void UpdateSpare(int g)
    {
        double am=double.PositiveInfinity,pm=double.PositiveInfinity,both=double.PositiveInfinity;
        foreach (var (a,b,room) in _limits[g])
        {
            double used=_out[g]*a+_back[g]*b;
            double left=room-used;
            MaxExcess=Math.Max(MaxExcess,-left);
            if (!(MaxExcess<=1e-7)) throw new InvalidOperationException("Spare capacity overdrawn.");
            if (room>0) Peak[g]=Math.Max(Peak[g],used/room);
            if (left<1e-9) left=0;
            if (a>0) am=Math.Min(am,left/a);
            if (b>0) pm=Math.Min(pm,left/b);
            both=Math.Min(both,left/(a+b));
        }
        SpareOut[g]=am;
        SpareBack[g]=pm;
        _together[g]=both;
    }

    internal void PrepareSpare()
    {
        for(int g=0;g<_out.Length;g++) UpdateSpare(g);
    }

    internal double Take(List<int> outward,List<int> back,double requested)
    {
        double take=requested;
        foreach(int g in outward)
        {
            take=Math.Min(take,SpareOut[g]);
            _marked[g]=true;
        }
        foreach(int g in back) take=Math.Min(take,_marked[g]?_together[g]:SpareBack[g]);
        foreach(int g in outward)
        {
            _marked[g]=false;
            _out[g]+=take;
        }
        foreach(int g in back) _back[g]+=take;
        foreach(int g in outward) UpdateSpare(g);
        foreach(int g in back) UpdateSpare(g);
        return take;
    }

    internal void CountBinding()
    {
        Binding=0;
        foreach (var r in Peak) if (r>=1-1e-8) Binding++;
    }

    internal double Verify(EdgeVolume[] actual)
    {
        double excess=0;
        for (int g=0;g<_out.Length;g++)
        {
            if (!(Math.Abs(actual[g].WorkOut-_out[g])<=1e-6 && Math.Abs(actual[g].WorkBack-_back[g])<=1e-6))
                throw new InvalidOperationException("Repriced work differs from reservations.");
            if(Queue!=null) continue;
            if (_reopening!=null && (g>=_reopening.Length || !_reopening[g])) continue;
            foreach (var (f,_,_,room,_) in _periods)
            {
                if (_reopening!=null)
                {
                    double total=_out[g]*f.WorkOut+_back[g]*f.WorkBack+
                        actual[g].ShopOut*f.ShopOut+actual[g].ShopBack*f.ShopBack;
                    excess=Math.Max(excess,total-_routes.Graph.Links[g].CapacityPerHour/TrafficSettings.StepsPerHour);
                    continue;
                }
                double shopChange=(actual[g].ShopOut-_reference[g].ShopOut)*f.ShopOut
                    +(actual[g].ShopBack-_reference[g].ShopBack)*f.ShopBack;
                double used=_out[g]*f.WorkOut+_back[g]*f.WorkBack;
                excess=Math.Max(excess,used-Math.Max(0,room[g]-shopChange));
            }
        }
        return Queue?.Verify(actual) ?? excess;
    }
}
