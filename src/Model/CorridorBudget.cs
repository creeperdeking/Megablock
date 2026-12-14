namespace Megablock;

public sealed record CorridorReport(int OversubscribedRoads,double Proposed,double Withheld,
    double RetryDenied,double Accepted);

internal sealed partial class WorkNetwork
{
    private CorridorBudget? _corridors;
    internal CorridorBudget CreateCorridors() =>
        _corridors=new(_routes,_free.Settings,_vehicles,_out,_back);
}

// One road budget for the complete market. WorkQueue supplies the joint
// AM/PM inequalities for a unit of service per bin. Shopping, signal delays
// and spillback are evaluated on the resulting assignment, not priced here.
internal sealed class CorridorBudget
{
    private readonly WorkDirection _out,_back;
    private readonly double _vehicles;
    private readonly WorkLimit[] _limits;
    private readonly double[] _service,_usedOut,_usedBack;
    private readonly bool[] _openOut,_openBack;
    private int _binding;
    private double _proposed,_withheld,_denied;

    internal static WorkLimit[] Windows(TrafficSettings settings)
    {
        var bins=new SharedService.Period[TrafficSettings.Steps];
        for (int i=0;i<bins.Length;i++)
        {
            var profile=new EdgeVolume { WorkOut=TrafficSettings.Fraction(settings.ToWork,i),
                WorkBack=TrafficSettings.Fraction(settings.FromWork,i) };
            bins[i]=i>0 && bins[i-1].Profile.Equals(profile) ? bins[i-1] : new(profile,0,0,[1],[]);
        }
        var limits=new List<WorkLimit>();
        new WorkQueue(bins,1).Compile(0,limits);
        return limits.ToArray();
    }

    internal CorridorBudget(AccessRoutes routes,TrafficSettings settings,double vehicles,
        WorkDirection outward,WorkDirection back)
    {
        _vehicles=vehicles;
        _out=outward;
        _back=back;
        _limits=Windows(settings);
        _service=routes.Graph.Links.Select(l=>l.CapacityPerHour/(double)TrafficSettings.StepsPerHour).ToArray();
        _openOut=new bool[_service.Length];
        _openBack=new bool[_service.Length];
        _usedOut=new double[_service.Length];
        _usedBack=new double[_service.Length];
    }

    private double Grant(int l,double am,double pm)
    {
        double ratio=1;
        foreach (var w in _limits)
        {
            double bid=am*w.Out+pm*w.Back;
            if (bid<=0) continue;
            double room=_service[l]*w.Room-_usedOut[l]*w.Out-_usedBack[l]*w.Back;
            ratio=Math.Min(ratio,Math.Max(0,room)/bid);
        }
        return ratio;
    }

    internal double Share(int h,int j) => Math.Min(_out.Get(h,j).Ratio,_back.Get(h,j).Ratio);
    internal bool Open(int h,int j) => _out.Get(h,j).HasRoom && _back.Get(h,j).HasRoom;

    // First secure every tier's share before offering any spare capacity.
    // Reload actual grants: on a path through two bottlenecks the tighter
    // grant leaves unused room at the other one.
    internal bool Prepare(Employment bids,CancellationToken token)
    {
        _proposed=bids.Assigned.Sum();
        _withheld=_denied=0;
        _binding=0;
        if (_vehicles<=0 || _proposed==0) return false;
        Array.Clear(_usedOut);
        Array.Clear(_usedBack);
        var offers=_back.Offers(bids,token);
        _out.Push(_vehicles,null,token,offers);
        _back.Push(_vehicles,null,token,offers);
        Array.Fill(_out.Grant,1);
        Array.Fill(_back.Grant,1);
        for (int l=0;l<_service.Length;l++)
        {
            double fraction=Grant(l,_out.Load[l],_back.Load[l]);
            if (fraction>=1-1e-12) continue;
            _binding++;
            _out.Grant[l]=_back.Grant[l]=fraction;
        }
        if (_binding==0) return false;
        _out.CorridorGrants(false,token);
        _back.CorridorGrants(false,token);
        double Accept(int h,int j,double w)
        {
            double accepted=w*Share(h,j);
            _withheld+=w-accepted;
            return accepted;
        }
        offers=_back.Offers(bids,token,Accept);
        _out.Push(_vehicles,null,token,offers);
        _back.Push(_vehicles,null,token,offers);
        Array.Copy(_out.Load,_usedOut,_service.Length);
        Array.Copy(_back.Load,_usedBack,_service.Length);
        Refresh(token,initial:true);
        return true;
    }

    private void Refresh(CancellationToken token,bool initial=false)
    {
        bool am=initial,pm=initial;
        for (int l=0;l<_service.Length;l++)
        {
            bool a=Grant(l,1,0)>1e-7,b=Grant(l,0,1)>1e-7;
            am|=a!=_openOut[l];
            pm|=b!=_openBack[l];
            _openOut[l]=a;
            _openBack[l]=b;
            _out.Grant[l]=a ? 1 : 0;
            _back.Grant[l]=b ? 1 : 0;
        }
        if (am) _out.CorridorGrants(true,token);
        if (pm) _back.CorridorGrants(true,token);
    }

    // Simultaneous refill within a qualification tier. No worker or job
    // is debited for a rejected portion. Both legs use the same grant.
    internal bool Refill(TrafficDemand.Allocation a,Func<int,int> site,CancellationToken token,PayBids? bids)
    {
        if (!a.Assigned.Any(x=>x>0)) return false;
        Array.Clear(_out.Load);
        Array.Clear(_back.Load);
        for (int h=0;h<a.ByOrigin.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (k,w) in a.ByOrigin[h])
            {
                int j=site(k);
                _out.Request(h,j,w*_vehicles);
                _back.Request(h,j,w*_vehicles);
            }
        }
        bool constrained=false;
        for (int l=0;l<_service.Length;l++)
        {
            double ratio=Grant(l,_out.Load[l],_back.Load[l]);
            _out.Grant[l]=_back.Grant[l]=ratio;
            constrained|=ratio<1;
        }
        if (!constrained)
        {
            Commit(token);
            return false;
        }
        Array.Clear(_out.Load);
        Array.Clear(_back.Load);
        for (int h=0;h<a.ByOrigin.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var row=a.ByOrigin[h];
            int count=0;
            foreach (var (k,w) in row)
            {
                int j=site(k);
                var am=_out.Bid(h,j);
                var pm=_back.Bid(h,j);
                double accepted=w*Math.Min(am.Ratio,pm.Ratio);
                double cut=w-accepted;
                bids?.Book(h,k,-cut);
                _denied+=cut;
                a.Assigned[h]-=cut;
                a.Unmatched[h]+=cut;
                a.Vacant[k]+=cut;
                if (accepted<=0) continue;
                row[count++]=(k,accepted);
                am.Add(_out.Load,accepted*_vehicles);
                pm.Add(_back.Load,accepted*_vehicles);
            }
            if (count<row.Length) a.ByOrigin[h]=row[..count];
        }
        Commit(token);
        return true;
    }

    private void Commit(CancellationToken token)
    {
        for (int l=0;l<_service.Length;l++)
        {
            _usedOut[l]+=_out.Load[l];
            _usedBack[l]+=_back.Load[l];
        }
        Refresh(token);
    }

    internal CorridorReport Report(Employment m) => new(_binding,_proposed,_withheld,_denied,m.Assigned.Sum());

    internal void Verify(EdgeVolume[] actual)
    {
        for (int l=0;l<_service.Length;l++)
        foreach (var w in _limits)
            if (actual[l].WorkOut*w.Out+actual[l].WorkBack*w.Back>_service[l]*w.Room+1e-7)
                throw new InvalidOperationException($"Work exceeds the corridor budget on road {l}.");
    }
}
