namespace Megablock;

/// <summary>Expected round trips on a workday. All times in seconds.</summary>
public sealed record CommuteDistribution(double Workers, double? Mean, double? P10, double? Median,
    double? P90, double? P95, double? ShareBelow90);

public sealed record CommuteParts(double LocalAccess, double FreeRoad, double? Detour,
    double? Signals, double? Queues,double Search=0,double Walk=0,double ParkingDrive=0);

public sealed record HousingCosts(HomeMix Needed, HomeMix Built, int MissingSizeBlocks, double HouseholdsWithBudget,
    double? MeanBudget, double AffordableFits, double? MeanAskAtFit);

public sealed record BehaviourPoint(int Year, bool Settled, NetworkMode Method, bool Fractional,
    double? Mean, double? P90, double? ShareBelow90, double? EmploymentRate, double? AccessibleJobs,
    double? DailySeconds, double? MeanAskAtFit);

public sealed record BehaviourReport(CommuteDistribution Commute, CommuteParts? Parts,
    CommuteDistribution[] Qualification, CommuteDistribution[] Income, double Workforce,
    double Residents, double ServedVisits, double UnservedVisits, double WorkSecondsPerDay,
    double? ShopSecondsPerDay, HousingCosts Housing, BehaviourPoint[] Trend)
{
    internal BehaviourReport After(BehaviourReport? prior)
    {
        if (prior?.Trend is not { Length: >0 } past || past[^1].Year!=Trend[0].Year-2) return this;
        return this with { Trend=[..past.TakeLast(11),Trend[0]] };
    }
}

// One-second bins over the normal range. Preserve the entire long tail
// without sizing an array from an unsettled queue estimate.
internal sealed class CommuteHistogram
{
    private readonly double[] _bins = new double[10801];
    private SortedDictionary<double,double>? _tail;
    private double _workers, _total, _below;

    internal void Add(double seconds,double workers)
    {
        if (workers<=0) return;
        _workers+=workers;
        _total+=seconds*workers;
        if (seconds<Commute.Budget) _below+=workers;
        double bin=Math.Round(seconds);
        if (bin<_bins.Length) _bins[(int)bin]+=workers;
        else
        {
            _tail ??= new();
            _tail[bin]=_tail.GetValueOrDefault(bin)+workers;
        }
    }

    private double Percentile(double fraction)
    {
        double remaining=_workers*fraction;
        for (int i=0;i<_bins.Length;i++)
            if ((remaining-=_bins[i])<=0) return i;
        if (_tail!=null)
            foreach (var (seconds,workers) in _tail)
                if ((remaining-=workers)<=0) return seconds;
        throw new InvalidOperationException("Incomplete commute histogram.");
    }

    internal CommuteDistribution Read() => _workers==0 ? new(0,null,null,null,null,null,null) :
        new(_workers,_total/_workers,Percentile(.1),Percentile(.5),Percentile(.9),Percentile(.95),_below/_workers);
}

/// <summary>Turn-local observer. Reuse the sparse hiring rows before they are
/// merged and the final independently repriced OD costs. No new path searches.</summary>
internal sealed class BehaviourSample(int count) : IDisposable
{
    private readonly WorkRowFile? _trips=TravelTable.Large(count) ? new WorkRowFile(count*Levels.Count) : null;
    public void Dispose() => _trips?.Dispose();

    private readonly record struct Tier((int Destination,double Workers)[] Trips,Levels Shares);
    private readonly Tier[,] _tiers = new Tier[count,Levels.Count];
    private readonly CommuteHistogram _all = new();
    private readonly CommuteHistogram[] _skills = Enumerable.Range(0,Levels.Count).Select(_=>new CommuteHistogram()).ToArray();
    private readonly CommuteHistogram[] _income = Enumerable.Range(0,5).Select(_=>new CommuteHistogram()).ToArray();
    private CongestionEstimate _pressure = null!;
    private TravelTable _out = null!, _back = null!;
    private double _access, _minimum;
    private double _search, _walk, _drive;

    internal void Reset()
    {
        Array.Clear(_tiers);
        _trips?.Reset();
        _pressure=null!;
        _out=_back=null!;
    }

    internal void Record(int h,int q,(int Destination,double Workers)[] row,Levels shares)
    {
        if (_trips!=null) _trips.Append(h*Levels.Count+q,row);
        _tiers[h,q]=new(_trips==null ? row : [],shares);
    }

    internal void Capture(CongestionEstimate pressure,TravelTable outward,TravelTable homeward) =>
        (_pressure,_out,_back)=(pressure,outward,homeward);

    internal void Observe(int h,SkillEmployment skills,double[,] jobsByBand,bool measured)
    {
        var free=_pressure.Free;
        var gates=_pressure.Graph.Gates;
        Span<double> shares=stackalloc double[5];
        for (int q=0;q<Levels.Count;q++)
        {
            var tier=_tiers[h,q];
            if (tier.Trips==null) continue;
            // Members of a worker tier at this home share its destination
            // mix. Split their jobs by household band, including both earners.
            shares.Clear();
            if (measured)
                for (int t=q;t<Levels.Count;t++)
                    if (skills.Employed[t]>0)
                        for (int b=0;b<5;b++)
                            shares[b]+=tier.Shares[t]*jobsByBand[t,b]/skills.Employed[t];

            ReadOnlySpan<(int Destination,double Workers)> trips=_trips==null ? tier.Trips : _trips.Read(h*Levels.Count+q);
            foreach (var (j,w) in trips)
            {
                double time=_out[h][j]+_back[h][j];
                _all.Add(time,w);
                _minimum+=w*(free.Outward[h][j]+free.Homeward[h][j]);
                if (free.Parcels[h].Parking is { } home && free.Parcels[j].Parking is { } job)
                {
                    double drivers=w*home.WorkCarShare;
                    _search+=drivers*(home.Home.SearchSeconds+job.Day.SearchSeconds);
                    _walk+=2*drivers*(home.Home.WalkSeconds+job.Day.WalkSeconds);
                    _drive+=2*drivers*(home.Home.DriveSeconds+job.Day.DriveSeconds);
                }
                _access+=2*w*(h==j ? gates[h].IntrablockSeconds : gates[h].ConnectorSeconds+gates[j].ConnectorSeconds);
                for (int t=q;t<Levels.Count;t++) _skills[t].Add(time,w*tier.Shares[t]);
                for (int b=0;b<5;b++) _income[b].Add(time,w*shares[b]);
            }
        }
    }

    internal BehaviourReport Summarize(EmploymentFeedback turn,int year,CancellationToken token)
    {
        var plan=turn.Plan;
        var review=turn.Review!;
        var s=plan.Settings;
        var free=_pressure.Free;
        double workers=plan.Workforce.Sum(), residents=plan.Parcels.Sum(p=>p.Population);
        double jobs=0, served=0, shopFree=0, nonlocal=0;
        double budgets=0, homes=0, fit=0, asks=0;
        int missingSize=0;
        HomeMix needed=default, built=default;
        for (int h=0;h<count;h++)
        {
            token.ThrowIfCancellationRequested();
            jobs+=plan.Workforce[h]*plan.JobsFrom[h].InRange;
            foreach (var (j,v) in plan.Shops!.ByOrigin[h])
            {
                served+=v;
                var price=BlockParking.Costs(plan.Parcels[h].Parking,plan.Parcels[j].Parking,true);
                shopFree+=v*(free.Outward[h][j]+free.Homeward[h][j]+price.Out+price.Back);
                if (h!=j) nonlocal+=v;
            }
            var census=turn.Census![h];
            if (census?.Housing is { } housing)
            {
                needed+=housing.Demand;
                if (housing.BuiltBySize is { } sizes) built+=sizes;
                else missingSize++;
            }
            else missingSize++;
            if (census?.Income.Budget is { } budget)
            {
                budgets+=budget.Total.HousingLimit;
                homes+=budget.Total.Count;
            }
            void Include(RentQuote? quote)
            {
                if (quote==null) return;
                fit+=quote.Fit;
                asks+=quote.Ask*quote.Fit;
            }
            Include(census?.Rents?.Compact);
            Include(census?.Rents?.Standard);
            Include(census?.Rents?.Family);
        }

        // Desired gate volumes use the same path shares as the final check.
        // Convert vehicle-seconds back to worker/visit seconds exactly once.
        double delays=0, red=0, shopping=0, road=0;
        var links=_pressure.Graph.Links;
        for (int g=0;g<_pressure.Resources.Length;g++)
        {
            var r=_pressure.Resources[g];
            var v=_pressure.Desired[g];
            if (g<links.Length) road+=(v.WorkOut+v.WorkBack)*links[g].TimeSeconds;
            delays+=v.WorkOut*r.Delay.Out+v.WorkBack*r.Delay.Back;
            red+=v.WorkOut*r.RedWait.Out+v.WorkBack*r.RedWait.Back;
            shopping+=v.ShopOut*r.ShoppingDelay.Out+v.ShopBack*r.ShoppingDelay.Back;
        }
        double work=TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
        double shop=TrafficDemand.Vehicles(1,100,s.ShoppingCarModePercent,s.ShoppingOccupantsPerVehicle);
        double? shopTime=shop>0 ? shopFree+shopping/shop : nonlocal>0 ? null : shopFree;
        var commute=_all.Read();
        double filled=review.Filled;
        CommuteParts? parts=null;
        if (filled>0)
        {
            double? delay=work>0 ? delays/work/filled : null;
            double? signal=work>0 ? red/work/filled : null;
            double? extra=work>0 ? (road/work+_access-_minimum)/filled : null;
            if (extra is <0 and >-1e-6) extra=0;
            // Avoid attributing a discrepancy in aggregate path volumes to detours.
            if (extra<0 || (delay+extra is double excess &&
                Math.Abs(excess+(_minimum+_search+_walk+_drive)/filled-review.MeanSeconds!.Value)>1e-6))
                extra=signal=delay=null;
            parts=new(_access/filled,Math.Max(0,(_minimum-_access)/filled),extra,signal,delay-signal,
                _search/filled,_walk/filled,_drive/filled);
        }
        double workTime=(review.MeanSeconds ?? 0)*filled*Math.Clamp(s.WorkplaceAttendancePercent/100d,0,1);
        var costs=new HousingCosts(needed,built,missingSize,homes,homes>0 ? budgets/homes : null,fit,fit>0 ? asks/fit : null);
        var point=new BehaviourPoint(year,turn.Settled,turn.NetworkMode,turn.Fractional,review.MeanSeconds,
            commute.P90,review.ShareBelow90,workers>0 ? Math.Min(1,filled/workers) : null,workers>0 ? jobs/workers : null,
            residents>0 ? (workTime+shopTime)/residents : null,costs.MeanAskAtFit);
        return new(commute,parts,_skills.Select(x=>x.Read()).ToArray(),_income.Select(x=>x.Read()).ToArray(),
            workers,residents,served,review.UnmetShopping,workTime,shopTime,costs,[point]);
    }
}
