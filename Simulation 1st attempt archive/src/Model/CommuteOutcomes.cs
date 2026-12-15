using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

// Keep the remaining workers distinct from non-workers after selective exits.
// An explicit change to the city participation setting rebases the scenario.
public sealed record LocalLabour(double Share, double CityPercent, Levels? Remaining = null);

public readonly record struct WorkerDeparture(double TooFar, double NoReturnPath)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Children { get; init; }
    public double Total => TooFar + NoReturnPath;
    [JsonIgnore] public double People => Total+Children;

    // Each child has one statistical home, including in separated families.
    // The share whose parent leaves is the departing fraction of working-age adults.
    internal static void IncludeChildren(TrafficParcel[] original, TrafficParcel[] remaining,
        WorkerDeparture[] exits, PopulationProfile?[] profiles)
    {
        for (int i=0;i<exits.Length;i++)
        {
            double workers=exits[i].Total;
            if (workers<=0 || profiles[i] is not { } p) continue;
            double adults=original[i].Population*p.Share(18,65);
            if (workers>adults+1e-7 || adults<=0) throw new InvalidOperationException("Invalid adult departures.");
            var site=remaining[i];
            double retained=site.Workers(0);
            double children=original[i].Population*p.Share(0,18)*Math.Min(1,workers/adults);
            double people=Math.Max(retained,site.Population-children);
            if (people<1e-9 && retained==0) people=0;
            exits[i]=exits[i] with { Children=site.Population-people };
            remaining[i]=site with { Population=people, ResidentWorkerShare=people>0 ? retained/people : 0 };
        }
    }

    // Prove exclusion using the legal minimum in BOTH directions. An empty
    // market, a skill mismatch, transient queues or competition are not proof.
    internal static (TrafficParcel[] Remaining, WorkerDeparture[] Exits) Screen(
        TrafficParcel[] sites, TravelTable outward, TravelTable homeward, TrafficSettings settings,
        CancellationToken token,IMemberAccess? grid=null)
    {
        int n = sites.Length;
        var exits = new WorkerDeparture[n];
        var remaining = (TrafficParcel[])sites.Clone();
        var employers = Enumerable.Range(0,n).Where(j => sites[j].Jobs > 0).ToArray();
        bool generalJobs = employers.Any(j => sites[j].Skills.RequiredShare < 1);
        var minimum = sites.Select(p => p.Qualifications?.Required.Lowest() ?? 0).ToArray();
        int lowest = employers.Length == 0 ? Levels.Count : employers.Min(j => minimum[j]);
        double cityShare = Math.Clamp(settings.EmployedResidentPercent,0,100)/100;
        for (int h = 0; h < n; h++)
        {
            token.ThrowIfCancellationRequested();
            var site = sites[h];
            double workers = site.Workers(cityShare);
            if (workers <= 0 || employers.Length == 0) continue;
            if (site.Qualifications is { } plan)
            {
                int possible = Levels.Count, path = Levels.Count;
                foreach (int j in employers)
                {
                    var state = new Commute(outward[h][j], homeward[h][j]).Eligibility;
                    if (state == WorkEligibility.Unreachable) continue;
                    path = Math.Min(path,minimum[j]);
                    if (state != WorkEligibility.OverBudget) possible = Math.Min(possible,minimum[j]);
                    if (possible == lowest) break;
                }
                if (grid!=null && possible!=lowest)
                {
                    var detail=grid.CheckExit(h,lowest,token);
                    possible=Math.Min(possible,detail.Possible);
                    path=Math.Min(path,detail.Path);
                }
                if (possible == lowest) continue;
                var kept = new double[Levels.Count];
                double far = 0, cut = 0;
                for (int q=0; q<Levels.Count; q++)
                {
                    double count = workers * plan.Workers[q];
                    if (q < lowest || q >= possible) kept[q] = count;
                    else if (q >= path) far += count;
                    else cut += count;
                }
                if (far + cut <= 0) continue;
                var mix = Levels.From(kept);
                // Sum non-workers and survivors instead of subtracting
                // rounded shares from the original population.
                double people = Math.Max(0,site.Population-workers) + mix.Total;
                remaining[h] = site with
                {
                    Population = people,
                    ResidentWorkerShare = people > 0 ? Math.Clamp(mix.Total/people,0,1) : 0,
                    Qualifications = mix.Total > 0 ? plan with { Workers=mix.Shares() } : plan
                };
                exits[h] = new(far,cut);
                continue;
            }
            bool anyPossible = false, generalPossible = false;
            bool anyPath = false, generalPath = false;
            foreach (int j in employers)
            {
                var eligibility = new Commute(outward[h][j], homeward[h][j]).Eligibility;
                if (eligibility == WorkEligibility.Unreachable) continue;
                bool general = sites[j].Skills.RequiredShare < 1;
                anyPath = true;
                generalPath |= general;
                if (eligibility == WorkEligibility.OverBudget) continue;
                // Unknown costs cannot justify making anyone leave.
                anyPossible = true;
                generalPossible |= general;
                if (generalPossible) break;
            }
            double qualified = workers * site.Skills.QualifiedShare;
            double skilledExit = anyPossible ? 0 : qualified;
            double otherExit = generalJobs && !generalPossible ? workers-qualified : 0;
            if (skilledExit + otherExit == 0) continue;
            var exit = new WorkerDeparture((anyPath ? skilledExit : 0) + (generalPath ? otherExit : 0),
                (anyPath ? 0 : skilledExit) + (generalPath ? 0 : otherExit));
            double residents = Math.Max(0,site.Population-exit.Total);
            double retained = (qualified-skilledExit) + (workers-qualified-otherExit);
            remaining[h] = site with
            {
                Population = residents,
                ResidentWorkerShare = residents > 0 ? Math.Clamp(retained/residents,0,1) : 0,
                Skills = site.Skills with { QualifiedShare = retained > 0 ? (qualified-skilledExit)/retained : 0 }
            };
            exits[h] = exit;
        }
        return (remaining,exits);
    }
}

/// <summary>Raw costs from one evaluation of the final allocation's own demand.
/// The evaluation never proposes a new allocation or changes eligibility.</summary>
public sealed partial record CommuteReview(double Filled, double Positions, double Below90, double Above90,
    double? OutSeconds, double? BackSeconds, double Pending, double MeterResidual, double Deferred,
    int SpillbackRisks, double UnmetShopping)
{
    static partial void AuditDecision(WorkAccess final,CongestionEstimate pressure,Func<int,int,Commute> read);
    public double? MeanSeconds => OutSeconds + BackSeconds;
    public double? ShareBelow90 => Filled > 0 ? Below90 / Filled : null;
    public double? PositionCoverage => Positions > 0 ? Below90 / Positions : null;
    public bool? Reaches90Percent => ShareBelow90 is double share ? share >= P.Review.BelowBudgetShare : null;
    public bool? NearHour => MeanSeconds is double seconds ? seconds is >= P.Review.MinimumCommute and <= P.Review.MaximumCommute : null;
    public double? MeanAbsoluteError { get; init; }
    public double ShoppingOverlap { get; init; }
    public SpillbackTotals? Spillback { get; init; }
    public WorkQueueReview? Queue { get; init; }

    private bool CapacityConsistent =>
        Pending <= P.Solver.FlowResidual && MeterResidual <= P.Solver.FlowResidual && ShoppingOverlap <= P.Solver.ServiceResidual &&
        (Queue==null || (Queue.EndBacklog<=P.Solver.ServiceResidual && Queue.DeadlineExcess<=P.Solver.ServiceResidual && Queue.PeakSeconds<=WorkQueue.Seconds+1e-6));

    // Apply the tolerance only after repricing jobs accepted under the daily budget.
    internal bool PassesEconomicReview => CapacityConsistent &&
        Above90 <= Filled * P.Convergence.OverBudgetShare &&
        (MeanAbsoluteError < P.Convergence.PredictionError || (Filled == 0 && MeanAbsoluteError is null));

    internal bool Consistent(bool fractional) =>
        CapacityConsistent && Above90 <= P.Solver.FlowResidual &&
        (!fractional || MeanAbsoluteError is null or <= P.Solver.CostResidual);

    internal static CommuteReview Evaluate(WorkAccess free, AccessRoutes routes, WorkAccess final,
        CancellationToken token, out GateDelay[]? shoppingDelays,
        CongestionEstimate? priced = null, WorkNetwork? network = null)
    {
        var matches = final.Limited;
        var pressure = priced ?? CongestionEstimate.Price(free, routes, matches, token, final.Shops,network);
        shoppingDelays = final.Shops == null ? null : pressure.Resources.Select(r => r.ShoppingDelay).ToArray();
        var delays=pressure.Resources.Select(r => r.Delay).ToArray();
        Func<int,int,Commute> read;
        if (network!=null) read=network.ReviewPrices(delays,token);
        else
        {
            var times=routes.Costs(free,delays,token);
            read=(h,j)=>new(times.Out[h][j],times.Back[h][j]);
        }
        final.Sample?.Capture(pressure,read);
        AuditDecision(final,pressure,read);
        double filled=0, below=0, above=0, am=0, pm=0, difference=0;
        for (int h=0;h<matches.Assigned.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in matches.Workplaces[h])
            {
                var price=read(h,j);
                double a=price.Out,b=price.Back;
                if (!double.IsFinite(a+b) || a < free.Outward[h][j] || b < free.Homeward[h][j])
                    throw new InvalidOperationException("Invalid repriced commute.");
                am+=w*a;
                pm+=w*b;
                filled+=w;
                difference+=w*(Math.Abs(a-final.Outward[h][j])+Math.Abs(b-final.Homeward[h][j]));
                if (a+b<Commute.Budget) below+=w;
                if (a+b>Commute.Budget) above+=w;
            }
        }
        var result = new CommuteReview(filled,free.Jobs.Sum(),below,above,filled>0 ? am/filled : null,filled>0 ? pm/filled : null,
            pressure.Outstanding,pressure.ResidualOffers,pressure.Deferred,pressure.SpillbackRisks,pressure.UnmetShopping)
            { MeanAbsoluteError = filled>0 ? difference/filled : null, ShoppingOverlap=network?.Discrepancy ?? 0,
                Queue=network?.Service?.Queue?.Review, Spillback=pressure.Spillback };
        return result;
    }
}
