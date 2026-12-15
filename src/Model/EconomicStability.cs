using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>One assignment priced on its own traffic. Only the aggregate
/// measurements and window statistics survive a turn.</summary>
public sealed record EconomicRound(double Employed,double? MeanSeconds,double? P90Seconds,
    double? Below90,double DelayHours,EconomicStability? Window=null)
{
    public double? CoveredRent { get; init; }
}

/// <summary>Peak-to-peak changes over five assignments with identical stocks.
/// Rates are fractions. A missing measurement cannot certify stability.</summary>
public sealed record EconomicStability(double? EmploymentChange,double? MeanSeconds,double? P90Seconds,
    double? Below90Change,double? StableWorkerShare,double? StableHomeShare,double? DelayChange)
{
    public const int Length=P.Solver.Window;
    public bool Stable => EmploymentChange is < P.Solver.EmploymentSpread &&
        MeanSeconds is < P.Solver.MeanSpread && P90Seconds is < P.Solver.TailSpread &&
        Below90Change is < P.Solver.CoverageSpread && StableWorkerShare is >= P.Solver.StableShare &&
        StableHomeShare is >= P.Solver.StableShare && DelayChange is < P.Solver.DelaySpread;
}

internal readonly record struct BlockOutcome(double Workers,double? EmploymentRate,double Occupied,double? LandValue);

internal sealed class EconomicWindow
{
    private const int Size=EconomicStability.Length;
    private readonly EconomicRound[] _city=new EconomicRound[Size];
    private readonly BlockOutcome[][] _local=new BlockOutcome[Size][];
    private int _count;

    private struct Range
    {
        private double _low,_high;
        private int _samples;
        public void Add(double? amount)
        {
            if (amount is not double x || !double.IsFinite(x) || x<0) return;
            if (_samples++==0) _low=_high=x;
            else { _low=Math.Min(_low,x); _high=Math.Max(_high,x); }
        }
        public readonly double? Spread => _samples==Size ? _high-_low : null;
        // A transition from zero is unbounded. Constant zero is stable.
        public readonly double? Relative => _low>0 ? Spread/_low : _high==0 ? Spread : null;
    }

    internal EconomicRound Add(EconomicRound city,BlockOutcome[] blocks)
    {
        int index=_count++%Size;
        _city[index]=city;
        _local[index]=blocks;
        if (_count<Size) return city;
        Range jobs=default,mean=default,tail=default,below=default,delay=default;
        foreach (var m in _city)
        {
            jobs.Add(m.Employed);
            mean.Add(m.MeanSeconds);
            tail.Add(m.P90Seconds);
            below.Add(m.Below90);
            delay.Add(m.DelayHours);
        }
        double workers=0,stableWorkers=0,homes=0,stableHomes=0;
        bool unknown=false;
        for (int h=0;h<blocks.Length;h++)
        {
            var b=blocks[h];
            Range rate=default,value=default;
            foreach (var row in _local)
            {
                rate.Add(row[h].EmploymentRate);
                value.Add(row[h].LandValue);
            }
            workers+=b.Workers;
            if (rate.Spread is < P.Solver.LocalEmployment) stableWorkers+=b.Workers;
            if (b.Occupied<0) { unknown=true; continue; }
            homes+=b.Occupied;
            if (value.Relative is < P.Solver.LocalValue) stableHomes+=b.Occupied;
        }
        var window=new EconomicStability(jobs.Relative,mean.Spread,tail.Spread,below.Spread,
            workers>0 ? stableWorkers/workers : null,
            !unknown && homes>0 ? stableHomes/homes : null,delay.Relative);
        return city with { Window=window };
    }
}

/// <summary>Read-only observation of developing fractional spillback turns.
/// Reuse the route costs already needed for the next update. No extra loading.</summary>
internal sealed partial class EconomicMonitor(BlockStock[] stocks,int year,HomeMix?[]? floor,VitalChange[] events,bool rentResponsive=true,
    HousingPolicy policy=HousingPolicy.Equity)
{
    // Only the test assembly implements this observation. Never feed projected
    // closing stocks back into a round or mutate the live assignment.
    partial void TraceRound(WorkAccess plan,WorkNetwork network,CongestionEstimate pressure,
        PopulationProfile?[] ages,WorkerDeparture[] exits,BlockOutcome[] blocks,EconomicRound outcome);

    private readonly EconomicWindow _window=new();
    private HouseholdBasis?[]? _basis;
    // The final census can reuse the bid lists after the last observation.
    // Estimate clears them before collecting a new distribution.
    internal RentMarket?[] RentBuffers { get; }=new RentMarket?[stocks.Length];

    internal EconomicRound Observe(WorkAccess plan,WorkNetwork network,CongestionEstimate pressure,
        PopulationProfile?[] ages,WorkerDeparture[] exits,CancellationToken token)
    {
        var commute=new CommuteHistogram();
        _basis??=HouseholdBasis.Prepare(plan,stocks,year,ages,exits,true,token);
        var estimates=HouseholdEstimate.Calculate(plan,stocks,year,_basis,events,floor,RentBuffers,
            token,true,true,rentResponsive,policy);
        using var indicators=SimulationProfile.Stage("economic indicators");
        var blocks=new BlockOutcome[stocks.Length];
        double? rent=null;
        for (int h=0;h<blocks.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in plan.Limited.Workplaces[h])
                commute.Add(network.Raw(h,j,previous:true),w);
            var estimate=estimates[h];
            var land=estimate?.ObserveLand(plan.Parcels[h],RentBuffers[h],stocks[h].Last?.Census,policy);
            if (land!=null) rent=(rent ?? 0)+land.Before;
            double workers=plan.Workforce[h];
            blocks[h]=new(workers,workers>0 ? plan.Limited.Assigned[h]/workers : null,
                estimate?.Housing.Occupied ?? (plan.Parcels[h].Population>0 ? -1 : 0),land?.BeforePerM2);
        }
        var trips=commute.Read();
        var outcome=_window.Add(new(trips.Workers,trips.Mean,trips.P90,trips.ShareBelow90,
            pressure.Resources.Sum(r=>r.ExposureHours)) { CoveredRent=rent },blocks);
        TraceRound(plan,network,pressure,ages,exits,blocks,outcome);
        return outcome;
    }
}
