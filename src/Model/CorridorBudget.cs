namespace Megablock;

public sealed record CorridorReport(int OversubscribedRoads,double Proposed,double Withheld,
    double RetryDenied,double Accepted);

// One road budget for the complete market. WorkQueue supplies the joint
// AM/PM inequalities for a unit of service per bin. Shopping, signal delays
// and spillback are evaluated on the resulting assignment, not priced here.
internal sealed partial class CorridorBudget
{
    // Benchmark-only replay on frozen requests. No game call or storage.
    partial void AuditRefill((int Destination,double Workers)[][] rows,Func<int,int> site,
        int count,bool constrained,CancellationToken token);
    private readonly WorkDirection _out,_back;
    private readonly double _vehicles;
    private readonly WorkLimit[] _limits;
    private readonly double[] _service,_usedOut,_usedBack;
    private readonly byte[] _room;
    private int _binding;
    private bool _canRefill;
    private RefillBatch? _batch;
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
        _room=new byte[_service.Length];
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
    internal bool Open(int h,int j) => _out.HasRoom(h,j) && _back.HasRoom(h,j);

    // First secure every tier's share before offering any spare capacity.
    // Reload actual grants: on a path through two bottlenecks the tighter
    // grant leaves unused room at the other one.
    internal bool Prepare((int Destination,double Workers)[][] bids,double proposed,CancellationToken token)
    {
        _proposed=proposed;
        _canRefill=false;
        _withheld=_denied=0;
        _binding=0;
        if (_vehicles<=0 || _proposed==0) return false;
        Array.Clear(_usedOut);
        Array.Clear(_usedBack);
        using var stage=SimulationProfile.Stage("corridor offers");
        var offers=_back.Offers(bids,token);
        stage.Next("corridor proposed loads");
        _out.CorridorLoads(_vehicles,offers,token);
        _back.CorridorLoads(_vehicles,offers,token);
        stage.Next("corridor limits");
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
        _out.CorridorGrants(_back,null,3,token);
        stage.Next("corridor accepted offers");
        double Accept(int h,int j,double w)
        {
            double accepted=w*Share(h,j);
            _withheld+=w-accepted;
            return accepted;
        }
        offers=_back.Offers(bids,token,Accept);
        stage.Next("corridor accepted loads");
        _out.CorridorLoads(_vehicles,offers,token);
        _back.CorridorLoads(_vehicles,offers,token);
        stage.Next("corridor grants");
        Array.Copy(_out.Load,_usedOut,_service.Length);
        Array.Copy(_back.Load,_usedBack,_service.Length);
        Refresh(token,initial:true);
        _canRefill=true;
        return true;
    }

    private void Refresh(CancellationToken token,bool initial=false)
    {
        int changed=initial ? 3 : 0;
        for (int l=0;l<_service.Length;l++)
        {
            // Frozen service. Only a road that received a grant can lose
            // room. Still check both peaks for a one-way increment.
            if (!initial && _out.Load[l]==0 && _back.Load[l]==0) continue;
            bool a=Grant(l,1,0)>1e-7,b=Grant(l,0,1)>1e-7;
            byte next=(byte)((a ? 1 : 0)|(b ? 2 : 0));
            changed|=next^_room[l];
            _room[l]=next;
        }
        if (changed!=0) _out.CorridorGrants(_back,_room,changed,token);
    }

    // Simultaneous refill within a qualification tier. No worker or job
    // is debited for a rejected portion. Both legs use the same grant.
    // Consume a batch in place. The caller owns slot lookup and reconciliation
    // of cuts. Keep the requested rows until both directions have been priced.
    internal bool Refill((int Destination,double Workers)[][] rows,Func<int,int> site,
        Action<int,int,double> release,CancellationToken token)
    {
        if (!_canRefill) throw new InvalidOperationException("Refill requires a constrained first pass.");
        using var stage=SimulationProfile.Stage("refill requests");
        long count=0;
        foreach (var row in rows) count+=row.Length;
        SimulationProfile.Count("refill requests",count);
        // Keep short or sparse retries on the existing path walk. Building
        // a destination index and visiting whole trees has a fixed cost.
        bool batch=count>=32L*rows.Length && count>0 && count<=Array.MaxLength;
        if (batch)
        {
            SimulationProfile.Count("batched refill requests",count);
            _batch??=new(rows.Length);
            _batch.Index(rows,site,(int)count,token);
            _out.SweepRefill(_batch,rows,site,_vehicles,WorkDirection.RefillPass.Request,token);
            _back.SweepRefill(_batch,rows,site,_vehicles,WorkDirection.RefillPass.Request,token);
        }
        else
        {
            Array.Clear(_out.Load);
            Array.Clear(_back.Load);
            for (int h=0;h<rows.Length;h++)
            {
                token.ThrowIfCancellationRequested();
                foreach (var (k,w) in rows[h])
                {
                    int j=site(k);
                    _out.Request(h,j,w*_vehicles);
                    _back.Request(h,j,w*_vehicles);
                }
            }
        }
        stage.Next("refill limits");
        bool constrained=false;
        for (int l=0;l<_service.Length;l++)
        {
            double ratio=Grant(l,_out.Load[l],_back.Load[l]);
            _out.Grant[l]=_back.Grant[l]=ratio;
            constrained|=ratio<1;
        }
        stage.Next("refill grants and reload");
        if (batch) AuditRefill(rows,site,(int)count,constrained,token);
        if (!constrained)
        {
            Commit(token);
            return false;
        }
        if (batch)
        {
            // Keep the initial all-tier guarantees intact. The per-bid
            // minimum is private to this simultaneous refill.
            Array.Fill(_batch!.Ratios,1d,0,(int)count);
            _out.RefillGrants(_batch,rows,site,token,_back);
            _out.SweepRefill(_batch,rows,site,_vehicles,WorkDirection.RefillPass.Reload,token);
            _back.SweepRefill(_batch,rows,site,_vehicles,WorkDirection.RefillPass.Reload,token);
        }
        else
        {
            Array.Clear(_out.Load);
            Array.Clear(_back.Load);
        }
        for (int h=0;h<rows.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var row=rows[h];
            int kept=0;
            for (int i=0;i<row.Length;i++)
            {
                var (k,w)=row[i];
                double accepted;
                if (batch) accepted=w*_batch!.Ratios[_batch.Homes[h]+i];
                else
                {
                    int j=site(k);
                    var am=_out.Bid(h,j);
                    var pm=_back.Bid(h,j);
                    accepted=w*Math.Min(am.Ratio,pm.Ratio);
                    if (accepted>0)
                    {
                        am.Add(_out.Load,accepted*_vehicles);
                        pm.Add(_back.Load,accepted*_vehicles);
                    }
                }
                double cut=w-accepted;
                release(h,k,cut);
                _denied+=cut;
                if (accepted>0) row[kept++]=(k,accepted);
            }
            if (kept<row.Length) rows[h]=row[..kept];
        }
        Commit(token);
        return true;
    }

    private void Commit(CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("refill commit");
        for (int l=0;l<_service.Length;l++)
        {
            _usedOut[l]+=_out.Load[l];
            _usedBack[l]+=_back.Load[l];
        }
        Refresh(token);
    }

    internal CorridorReport Report(double accepted) => new(_binding,_proposed,_withheld,_denied,accepted);

    internal void Verify(EdgeVolume[] actual)
    {
        for (int l=0;l<_service.Length;l++)
        foreach (var w in _limits)
            if (actual[l].WorkOut*w.Out+actual[l].WorkBack*w.Back>_service[l]*w.Room+1e-7)
                throw new InvalidOperationException($"Work exceeds the corridor budget on road {l}.");
    }
}
