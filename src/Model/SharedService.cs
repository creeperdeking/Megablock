namespace Megablock;

/// <summary>Simultaneous work reservations, in daily vehicles, on a frozen
/// service plan. Every distinct ten-minute demand profile must fit. Opposing
/// phases and both directions consume the same signal and road resources.</summary>
internal sealed class SharedService
{
    private readonly record struct Period(EdgeVolume Profile,double[] Room);
    private readonly Period[] _periods;
    private readonly AccessRoutes _routes;
    private readonly double[] _out, _back;
    private EdgeVolume[] _reference = null!;
    private bool _ready;
    internal double MaxExcess { get; private set; }
    internal int Binding { get; private set; }
    internal double[] Peak { get; }

    internal SharedService(AccessRoutes routes,TrafficSettings s)
    {
        _routes=routes;
        _out=new double[routes.Gates];
        _back=new double[routes.Gates];
        Peak=new double[routes.Gates];
        var profiles = new List<EdgeVolume>();
        for (int b=0;b<TrafficSettings.Steps;b++)
        {
            var f=new EdgeVolume { WorkOut=TrafficSettings.Fraction(s.ToWork,b),WorkBack=TrafficSettings.Fraction(s.FromWork,b),
                ShopOut=TrafficSettings.Fraction(s.Shopping,b),ShopBack=s.ShoppingReturnFraction(b) };
            if (f.WorkOut+f.WorkBack>0 && !profiles.Contains(f)) profiles.Add(f);
        }
        _periods=profiles.Select(f=>new Period(f,new double[routes.Gates])).ToArray();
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
        foreach (var (f,room) in _periods)
        {
            token.ThrowIfCancellationRequested();
            double Shops(int k) => _reference[k].ShopOut*f.ShopOut+_reference[k].ShopBack*f.ShopBack;
            double Requests(int k) => (Shops(k) + Math.Max(offeredOut[k],_reference[k].WorkOut)*f.WorkOut
                + Math.Max(offeredBack[k],_reference[k].WorkBack)*f.WorkBack)*bins;
            (double,double) Turns(int l) => (Requests(_routes.Left(l)),Requests(_routes.Through(l)));
            for (int l=0;l<_routes.Links;l++)
                room[l]=Math.Max(0,_routes.Graph.Links[l].CapacityPerHour/bins-Shops(l));
            Array.Clear(room,_routes.Links,room.Length-_routes.Links);
            foreach (var junction in _routes.Junctions)
            foreach (var a in IntersectionModel.PhysicalService(junction,static _=>0,Turns))
            {
                if (a.Infeasible) throw new InvalidOperationException("No feasible shared green plan.");
                int left=_routes.Left(a.IncomingLink), through=left+1;
                const double lane=IntersectionModel.SaturationFlowPerLane/bins;
                room[left]=Math.Max(0,lane*IntersectionModel.LeftTurnLanes*a.LeftGreen-Shops(left));
                room[through]=Math.Max(0,lane*IntersectionModel.ThroughLanes*a.ThroughGreen-Shops(through));
            }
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
        foreach (var (f,room) in _periods)
        for (int g=0;g<room.Length;g++)
        {
            double added = f.WorkOut*offeredOut[g]+f.WorkBack*offeredBack[g];
            if (added<=0) continue;
            double left = Math.Max(0,room[g]-f.WorkOut*_out[g]-f.WorkBack*_back[g]);
            if (left>=added) continue;
            double ratio = left/added;
            if (f.WorkOut>0) grantOut[g]=Math.Min(grantOut[g],ratio);
            if (f.WorkBack>0) grantBack[g]=Math.Min(grantBack[g],ratio);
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
        foreach (var (f,room) in _periods)
        for (int g=0;g<room.Length;g++)
        {
            double used = _out[g]*f.WorkOut+_back[g]*f.WorkBack;
            MaxExcess = Math.Max(MaxExcess,used-room[g]);
            if (!(MaxExcess<=1e-7)) throw new InvalidOperationException("Shared service overdrawn.");
            if (room[g]-used<1e-8)
            {
                if(f.WorkOut>0) availableOut[g]=0;
                if(f.WorkBack>0) availableBack[g]=0;
            }
            if (room[g]>0) Peak[g]=Math.Max(Peak[g],used/room[g]);
        }
        foreach (var r in Peak) if (r>=1-1e-8) Binding++;
    }

    internal double Verify(EdgeVolume[] actual)
    {
        double excess=0;
        for (int g=0;g<_out.Length;g++)
        {
            if (!(Math.Abs(actual[g].WorkOut-_out[g])<=1e-6 && Math.Abs(actual[g].WorkBack-_back[g])<=1e-6))
                throw new InvalidOperationException("Repriced work differs from reservations.");
            foreach (var (f,room) in _periods)
            {
                double shopChange=(actual[g].ShopOut-_reference[g].ShopOut)*f.ShopOut
                    +(actual[g].ShopBack-_reference[g].ShopBack)*f.ShopBack;
                double used=_out[g]*f.WorkOut+_back[g]*f.WorkBack;
                excess=Math.Max(excess,used-Math.Max(0,room[g]-shopChange));
            }
        }
        return excess;
    }
}
