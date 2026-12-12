using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Megablock;

// Gate delays, in seconds, are linear in route costs on fixed paths. Persisting
// these instead of the OD matrix makes the warm start proportional to road count.
public sealed record TravelExpectations(string Network, GateDelay[] Delays, GateDelay[]? Shopping = null);

public sealed record FeedbackRound(double Seconds, double ChangedShare, double OutChange, double BackChange,
    int LostPairs, int RestoredPairs, double RejectedWorkers, double RawOverBudget, double Placed,
    double Unmatched, double Unresolved, double Pending, double MeterResidual, double OpportunityChange)
{
    public double ShoppingChanged { get; init; }
    public double ShoppingResidual { get; init; }
    public double ReturningWorkers { get; init; }
    public double OtherChanges { get; init; }
    public double RawRejected { get; init; }
    public double QuantityCut { get; init; }
    public double Retained { get; init; }
    public double PlacementChange { get; init; }
    public double? MeanChangeSeconds { get; init; }
    public double? MeanPayChange { get; init; }
    public double RemainingCostGap { get; init; }
    public int PricedGates { get; init; }
    public double MeanPenalty { get; init; }
    public double MaxPriceChange { get; init; }
    public bool FractionalStable => Stable && RawRejected <= .01 && RemainingCostGap <= 30 && MaxPriceChange <= 30;
    public bool Stable => ShoppingChanged <= .01 && ShoppingResidual <= .01 &&
        ChangedShare <= .01 && OutChange + BackChange <= 30 &&
        LostPairs == 0 && RestoredPairs == 0 && RawOverBudget <= .01 && Unresolved <= .01 && OpportunityChange <= 30;
}

public sealed record EmploymentFeedback(WorkAccess Plan, TravelExpectations Expectations,
    FeedbackRound[] Rounds, bool Warm, bool ReusedRoutes, double PreparationSeconds)
{
    public const int Limit = 3;
    internal TrafficParcel[]? OriginalSites { get; init; }
    public WorkerDeparture[] Departures { get; init; } = [];
    public CommuteReview? Review { get; init; }
    public bool Experimental { get; init; }
    public bool Fractional { get; init; }
    public bool ShadowPricing { get; init; }
    internal GateDelay[]? HiringPrices { get; init; }
    public bool Settled => Rounds[^1].Stable && !Plan.Congestion!.Unsettled &&
        (!Fractional || Rounds[^1].FractionalStable) &&
        (Review == null || Review.Consistent(Fractional)) &&
        (!Experimental || Review?.Response?.Stable == true);

    public static EmploymentFeedback Run(TrafficParcel[] parcels, TrafficSettings settings,
        TravelExpectations? previous = null, EmploymentFeedback? cache = null, CancellationToken token = default,
        bool cityTurn = false, bool adaptive = false, BlockStock[]? stocks = null, bool fractional = false,
        bool shadowPricing = false)
    {
        token.ThrowIfCancellationRequested();
        if (adaptive && parcels.Any(p => p.Skills != default))
            throw new InvalidOperationException("Test averaging supports a single worker group. Use Preview turn for qualification matching.");
        var clock = Stopwatch.StartNew();
        var graph = BoulevardGraph.FromParcels(parcels, settings);
        return Solve(graph, parcels, settings, previous, cache, token, clock, cityTurn, adaptive, stocks, fractional, shadowPricing);
    }

    internal static EmploymentFeedback Solve(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings,
        TravelExpectations? previous = null, EmploymentFeedback? cache = null, CancellationToken token = default,
        Stopwatch? clock = null, bool cityTurn = false, bool adaptive = false, BlockStock[]? stocks = null,
        bool fractional = false, bool shadowPricing = false, double priceGain = CongestionPrices.DefaultGain)
    {
        clock ??= Stopwatch.StartNew();
        fractional |= shadowPricing;
        if (fractional && (adaptive || !cityTurn || stocks == null))
            throw new InvalidOperationException("Fractional hiring requires an economic turn.");
        // Ordered gates, all roads (including closures), and departure curves
        // must agree. Neither residents nor active positions affect this key.
        // ProjectStore normalizes saved percentages again on load. Ignore the
        // rounding noise in that conversion only, never in the actual solve.
        var policy = settings.Snapshot();
        foreach (var curve in new[] { policy.ToWork, policy.FromWork, policy.Shopping })
            for (int i = 0; i < curve.Length; i++) curve[i] = Math.Round(curve[i], 10);
        string key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Version = 1, graph.Nodes, graph.Links, graph.Gates, Settings = policy })));
        int n = parcels.Length;
        AccessRoutes routes;
        double[][] outward, homeward;
        bool reuse = cache?.Expectations.Network == key;
        if (reuse)
        {
            var prior = cache!.Plan.Congestion!;
            routes = prior.Routes;
            outward = prior.Free.Outward;
            homeward = prior.Free.Homeward;
        }
        else
        {
            outward = new double[n][];
            homeward = new double[n][];
            for (int h = 0; h < n; h++)
            {
                outward[h] = new double[n];
                homeward[h] = new double[n];
            }
            routes = new AccessRoutes(graph, token, outward, homeward);
        }
        // Only a city turn can change population. The controlled comparison
        // and physical weekday always retain their own frozen input.
        var original = parcels;
        WorkerDeparture[] exits = [];
        if (cityTurn)
            (parcels, exits) = WorkerDeparture.Screen(original,outward,homeward,settings,token);
        var free = new WorkAccess(parcels, settings, outward, homeward, token, routes.Graph, feedback: true);
        var prices = shadowPricing ? new CongestionPrices(free,routes.Gates,priceGain) : null;
        var hiring = fractional ? new FractionalHiring { Prices = prices } : null;
        bool warm = !adaptive && previous?.Network == key && previous.Delays?.Length == routes.Gates &&
            previous.Delays.All(d => double.IsFinite(d.Out + d.Back) && d.Out >= 0 && d.Back >= 0);
        GateDelay[]? expected = warm ? previous!.Delays : null;
        var current = free;
        if (expected != null)
        {
            var start = routes.Costs(free, expected, token);
            current = new WorkAccess(parcels, settings, start.Out, start.Back, token, routes.Graph, feedback: true);
        }

        Market? market = null;
        if (stocks != null)
        {
            if (!cityTurn || adaptive || stocks.Length != n)
                throw new InvalidOperationException("Economic inputs require a matching standard turn.");
            // Shopping has its own departure curves. Use the previous final
            // review for this turn's access, never the morning work delay.
            var shopTimes = warm && previous!.Shopping is { } delays && delays.Length == routes.Gates &&
                delays.All(d => double.IsFinite(d.Out+d.Back) && d.Out >= 0 && d.Back >= 0)
                ? routes.Costs(free,delays,token) : (Out:outward, Back:homeward);
            market = new Market(current,stocks,shopTimes.Out,shopTimes.Back,token);
            current = new WorkAccess(parcels,settings,current.Outward,current.Homeward,token,routes.Graph,
                feedback:true,market:market,hiring:hiring);
        }
        double preparation = clock.Elapsed.TotalSeconds;
        var retention = adaptive ? new EmploymentRetention(n) : null;
        int limit = fractional ? FractionalHiring.Limit : adaptive ? EmploymentRetention.Limit : Limit;
        var rounds = new List<FeedbackRound>(limit);
        Employment? earlier = null;
        CommuteReview? review = null;
        GateDelay[]? shopping = null;
        for (int k = 0; k < limit; k++)
        {
            clock.Restart();
            token.ThrowIfCancellationRequested();
            var pressure = CongestionEstimate.Price(free, routes, current.Limited, token, current.Shops);
            // A stable update is only a candidate for early exit. If its
            // independent check fails, reuse that price for the next round.
            if (fractional && k > 0 && rounds[^1].FractionalStable && !current.Congestion!.Unsettled)
            {
                var check = CommuteReview.Evaluate(free,routes,current,false,token,out shopping,pressure);
                if (check.Consistent(true))
                {
                    review = check;
                    break;
                }
            }
            double weight = fractional ? (k==0 ? .25 :
                rounds[^1].ChangedShare <= .01 && rounds[^1].RawRejected <= .01 ? .5 : .125) :
                adaptive ? EmploymentRetention.Weight(k) : expected == null ? 1 : .5;
            var updated = new GateDelay[routes.Gates];
            for (int i = 0; i < updated.Length; i++)
            {
                var raw = pressure.Resources[i].Delay;
                updated[i] = expected == null ? raw*weight : raw*weight + expected[i]*(1-weight);
                if (!double.IsFinite(updated[i].Out + updated[i].Back))
                    throw new InvalidOperationException("Non-finite travel delay.");
            }
            expected = updated;
            prices?.Update(pressure.Resources);
            var cost = routes.Costs(free, updated, token, prices);
            hiring?.Begin(current,weight);
            var next = new WorkAccess(parcels, settings, cost.Out, cost.Back, token, routes.Graph, pressure,
                feedback:true,market:market,hiring:hiring);
            if (retention != null)
                next = next.WithMatches(retention.Update(current.Limited,next,token));
            var round = Audit(current, next, weight, token, earlier);
            double meanPenalty = prices?.Mean(next.Limited) ?? 0;
            rounds.Add(round with { Seconds = clock.Elapsed.TotalSeconds,
                PricedGates = prices?.Active ?? 0, MaxPriceChange = prices?.MaxChange ?? 0, MeanPenalty = meanPenalty,
                QuantityCut = hiring?.LimitedWorkers ?? 0, Retained = hiring?.Retained ?? 0 });
            earlier = current.Limited;
            current = next;
            if (!adaptive && !fractional && round.Stable) break;
        }
        token.ThrowIfCancellationRequested();
        if (cityTurn && review == null)
            review = CommuteReview.Evaluate(free,routes,current,adaptive,token,out shopping);
        return new(current, new(key, expected!, shopping), rounds.ToArray(), warm, reuse, preparation)
        {
            Experimental = adaptive, Fractional = fractional, ShadowPricing = shadowPricing,
            HiringPrices = prices?.Gates,
            OriginalSites = cityTurn && !adaptive ? original : null,
            Departures = exits,
            Review = review
        };
    }

    internal static FeedbackRound Audit(WorkAccess before, WorkAccess after, double priceWeight, CancellationToken token,
        Employment? earlier = null)
    {
        var old = before.Limited;
        var next = after.Limited;
        var held = new double[after.Jobs.Length];
        var previous = new double[held.Length];
        double returning = 0, rawRejected = 0;
        var filled = new double[held.Length];
        int lost = 0, restored = 0;
        double changed = 0, outChange = 0, backChange = 0, rejected = 0, rawOver = 0;
        double opportunityChange = 0, opportunities = 0;
        static void Balance(double expected, double observed)
        {
            if (!double.IsFinite(observed) || Math.Abs(expected-observed) > Math.Max(1e-7, expected * 1e-10))
                throw new InvalidOperationException("Employment stocks do not balance.");
        }
        for (int h = 0; h < held.Length; h++)
        {
            token.ThrowIfCancellationRequested();
            if (after.Workforce[h] == 0) continue;
            for (int j = 0; j < held.Length; j++)
            {
                if (after.Jobs[j] == 0) continue;
                if (after.Congestion!.Free.Cost(h,j).Total > Commute.Budget) continue;
                double compatible = after.UsesQualifications
                    ? 1 - (1 - after.Parcels[h].Skills.QualifiedShare) * after.Parcels[j].Skills.RequiredShare : 1;
                if (compatible <= 0) continue;
                double prior = before.Cost(h,j).Total;
                double updated = after.Cost(h,j).Total;
                double weight = after.Workforce[h]*after.Jobs[j]*compatible;
                opportunities += weight;
                opportunityChange += weight * Math.Abs(updated-prior);
                bool was = prior <= Commute.Budget;
                bool now = updated <= Commute.Budget;
                if (was && !now) lost++;
                if (!was && now) restored++;
            }
            if (earlier != null)
                foreach (var (j,w) in earlier.Workplaces[h]) previous[j] = w;
            foreach (var (j,w) in old.Workplaces[h])
            {
                held[j] = w;
                var a = before.Cost(h,j);
                var b = after.Cost(h,j);
                outChange += w * Math.Abs(b.Out - a.Out);
                backChange += w * Math.Abs(b.Back - a.Back);
                if (b.Total > Commute.Budget) rejected += w;
                if (a.Total+(b.Total-a.Total)/priceWeight > Commute.Budget) rawRejected += w;
            }
            double common = Math.Min(old.Unmatched[h] + old.Residual[h], next.Unmatched[h] + next.Residual[h]);
            double placed = 0;
            foreach (var (j,w) in next.Workplaces[h])
            {
                var b = after.Cost(h,j);
                if (w < 0 || b.Eligibility != WorkEligibility.Feasible)
                    throw new InvalidOperationException("Ineligible job assignment.");
                // Recover the undamped cost without a second sweep of the DAG.
                double prior = before.Cost(h,j).Total;
                double raw = priceWeight == 1 ? b.Total : prior + (b.Total-prior)/priceWeight;
                if (raw > Commute.Budget) rawOver += w;
                filled[j] += w;
                placed += w;
                common += Math.Min(w, held[j]);
                returning += Math.Max(0,Math.Min(w,previous[j])-held[j]);
            }
            Balance(next.Assigned[h], placed);
            Balance(after.Workforce[h], placed + next.Unmatched[h] + next.Residual[h]);
            changed += Math.Max(0, after.Workforce[h] - common);
            foreach (var (j,_) in old.Workplaces[h]) held[j] = 0;
            if (earlier != null)
                foreach (var (j,_) in earlier.Workplaces[h]) previous[j] = 0;
        }
        for (int j = 0; j < filled.Length; j++) Balance(after.Jobs[j], filled[j] + next.Vacant[j]);
        var c = after.Congestion!;
        double workers = after.Workforce.Sum(), trips = old.Assigned.Sum();
        double assigned = next.Assigned.Sum();
        return new(0, workers > 0 ? changed / workers : 0, trips > 0 ? outChange / trips : 0,
            trips > 0 ? backChange / trips : 0, lost, restored, rejected, rawOver, assigned,
            next.Unmatched.Sum(), next.Residual.Sum(), c.Outstanding, c.ResidualOffers,
            opportunities > 0 ? opportunityChange / opportunities : 0)
        {
            ReturningWorkers = returning, RawRejected = rawRejected,
            OtherChanges = Math.Max(0,changed-rejected),
            PlacementChange = workers > 0 ? Math.Abs(assigned-trips)/workers : 0,
            MeanPayChange = before.Economy != null && after.Economy != null && assigned>0 && trips>0 ?
                Math.Abs((after.Economy.Sum(b=>b.ResidentPayTotal)/assigned) /
                         (before.Economy.Sum(b=>b.ResidentPayTotal)/trips) - 1) : null,
            // On fixed paths a smoothed step of w leaves (1-w)/w times
            // the observed step outstanding for the previous allocation.
            RemainingCostGap = trips > 0 ? (outChange+backChange)/trips*(1-priceWeight)/priceWeight : 0,
            MeanChangeSeconds = assigned > 0 && trips > 0 ?
                Math.Abs((next.OutSeconds.Sum()+next.BackSeconds.Sum())/assigned -
                         (old.OutSeconds.Sum()+old.BackSeconds.Sum())/trips) : null,
            ShoppingChanged = after.Shops?.ChangedShare(before.Shops!) ?? 0,
            ShoppingResidual = after.Shops?.Residual.Sum() ?? 0
        };
    }
}
