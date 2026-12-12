namespace Megablock;

// Keep the remaining workers distinct from non-workers after selective exits.
// An explicit change to the city participation setting rebases the scenario.
public sealed record LocalLabour(double Share, double CityPercent);

public readonly record struct WorkerDeparture(double TooFar, double NoReturnPath)
{
    public double Total => TooFar + NoReturnPath;

    // Prove exclusion using the legal minimum in BOTH directions. An empty
    // market, a skill mismatch, transient queues or competition are not proof.
    internal static (TrafficParcel[] Remaining, WorkerDeparture[] Exits) Screen(
        TrafficParcel[] sites, double[][] outward, double[][] homeward, TrafficSettings settings,
        CancellationToken token)
    {
        int n = sites.Length;
        var exits = new WorkerDeparture[n];
        var remaining = (TrafficParcel[])sites.Clone();
        var employers = Enumerable.Range(0,n).Where(j => sites[j].Jobs > 0).ToArray();
        bool generalJobs = employers.Any(j => sites[j].Skills.RequiredShare < 1);
        double cityShare = Math.Clamp(settings.EmployedResidentPercent,0,100)/100;
        for (int h = 0; h < n; h++)
        {
            token.ThrowIfCancellationRequested();
            var site = sites[h];
            double workers = site.Workers(cityShare);
            if (workers <= 0 || employers.Length == 0) continue;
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
public sealed record CommuteReview(double Filled, double Positions, double Below90, double Above90,
    double? OutSeconds, double? BackSeconds, double Pending, double MeterResidual, double Deferred,
    int SpillbackRisks, double UnmetShopping)
{
    public double? MeanSeconds => OutSeconds + BackSeconds;
    public double? ShareBelow90 => Filled > 0 ? Below90 / Filled : null;
    public double? PositionCoverage => Positions > 0 ? Below90 / Positions : null;
    public bool? Reaches90Percent => ShareBelow90 is double share ? share >= .9 : null;
    public bool? NearHour => MeanSeconds is double seconds ? seconds is >= 3300 and <= 3900 : null;
    public FeedbackRound? Response { get; init; }
    public double? MeanAbsoluteError { get; init; }

    internal bool Consistent(bool fractional) =>
        Above90 <= .01 && Pending <= .01 && MeterResidual <= .01 &&
        (!fractional || MeanAbsoluteError is null or <= 30);

    internal static CommuteReview Evaluate(WorkAccess free, AccessRoutes routes, WorkAccess final,
        bool checkResponse, CancellationToken token, out GateDelay[]? shoppingDelays,
        CongestionEstimate? priced = null)
    {
        var matches = final.Limited;
        var pressure = priced ?? CongestionEstimate.Price(free, routes, matches, token, final.Shops);
        shoppingDelays = final.Shops == null ? null : pressure.Resources.Select(r => r.ShoppingDelay).ToArray();
        var times = routes.Costs(free,pressure.Resources.Select(r => r.Delay).ToArray(),token);
        double filled=0, below=0, above=0, am=0, pm=0, difference=0;
        for (int h=0;h<matches.Assigned.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in matches.Workplaces[h])
            {
                double a = times.Out[h][j], b = times.Back[h][j];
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
            { MeanAbsoluteError = filled>0 ? difference/filled : null };
        if (!checkResponse) return result;

        // Check the ordinary half-step response with no worker retention.
        // Reuse the now-disposable raw cost rows. Do not install the result.
        for (int h = 0; h < times.Out.Length; h++)
        for (int j = 0; j < times.Out.Length; j++)
        {
            times.Out[h][j] = (times.Out[h][j] + final.Outward[h][j])*.5;
            times.Back[h][j] = (times.Back[h][j] + final.Homeward[h][j])*.5;
        }
        var proposed = new WorkAccess(free.Parcels,free.Settings,times.Out,times.Back,token,
            routes.Graph,pressure,feedback:true);
        return result with { Response = EmploymentFeedback.Audit(final,proposed,.5,token) };
    }
}
