using P = Megablock.SimulationParameters;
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
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EconomicRound? Outcomes { get; init; }
    public double ShoppingChanged { get; init; }
    public double ShoppingResidual { get; init; }
    public double ReturningWorkers { get; init; }
    public double OtherChanges { get; init; }
    public double RawRejected { get; init; }
    public double QuantityCut { get; init; }
    public double Retained { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? DeferredHires { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CorridorReport? Corridors { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? BelowReservation { get; init; }
    public double PlacementChange { get; init; }
    public double? MeanChangeSeconds { get; init; }
    public double? MeanPayChange { get; init; }
    public double RemainingCostGap { get; init; }
    public int PricedGates { get; init; }
    public double MeanPenalty { get; init; }
    public double MaxPriceChange { get; init; }
    public double FirstWaveDenied { get; init; }
    public double Refilled { get; init; }
    public double DetourLegs { get; init; }
    public double RouteChangeShare { get; init; }
    public int BindingGates { get; init; }
    public double ReservationExcess { get; init; }
    public bool FractionalStable => Stable && RawRejected <= P.Solver.FlowResidual &&
        RemainingCostGap <= P.Solver.CostResidual && MaxPriceChange <= P.Solver.CostResidual;
    public bool Stable => RouteChangeShare <= P.Solver.ShareResidual &&
        ReservationExcess <= P.Solver.ServiceResidual && ShoppingChanged <= P.Solver.ShareResidual &&
        ShoppingResidual <= P.Solver.FlowResidual && ChangedShare <= P.Solver.ShareResidual &&
        OutChange + BackChange <= P.Solver.CostResidual && LostPairs == 0 && RestoredPairs == 0 &&
        RawOverBudget <= P.Solver.FlowResidual && Unresolved <= P.Solver.FlowResidual &&
        OpportunityChange <= P.Solver.CostResidual;
}

public sealed partial record EmploymentFeedback(WorkAccess Plan, TravelExpectations Expectations,
    FeedbackRound[] Rounds, bool Warm, bool ReusedRoutes, double PreparationSeconds)
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void Checkpoint(string stage);

    public const int Limit = P.Solver.FixedRounds;
    internal static int RoundLimit(bool fractional, NetworkMode mode)
    {
        if (fractional)
            return mode == NetworkMode.Spillback ? FractionalHiring.SpillbackLimit : FractionalHiring.Limit;
        return mode == NetworkMode.None ? Limit : WorkNetwork.Limit;
    }
    public SimulationArea[]? Areas { get; init; }
    internal TrafficParcel[]? OriginalSites { get; init; }
    internal Guid[]? ArchivedBlocks { get; init; }
    public WorkerDeparture[] Departures { get; init; } = [];
    public CensusReport?[]? Census { get; init; }
    public DevelopmentPlan? Growth { get; internal init; }
    public double GrowthSeconds { get; internal init; }
    public SimulationRecord? Parameters { get; internal init; }
    internal PopulationProfile?[]? Population { get; init; }
    internal bool DemographyPaused { get; init; }
    internal VitalChange[]? VitalChanges { get; init; }
    public CommuteReview? Review { get; init; }
    public BehaviourReport? Behaviour { get; init; }
    public bool Fractional { get; init; }
    public bool ShadowPricing { get; init; }
    public NetworkMode NetworkMode { get; init; }
    internal double[]? ReservedShare { get; init; }
    internal double[]? ReservedWait { get; init; }
    internal GateDelay[]? HiringPrices { get; init; }
    public EconomicStability? Stability => Rounds[^1].Outcomes?.Window;
    public bool Settled => Rounds[^1].Outcomes!=null
        ? CanStop(Rounds[^1],Plan.Congestion!,Review)
        : Rounds[^1].Stable && !Plan.Congestion!.Unsettled &&
            (!Fractional || Rounds[^1].FractionalStable) &&
            (Review == null || Review.Consistent(Fractional || NetworkMode!=NetworkMode.None));

    internal static bool CanStop(FeedbackRound round,CongestionEstimate pressure,CommuteReview? review) =>
        round.Outcomes?.Window?.Stable==true && round.Unresolved<=P.Solver.FlowResidual && round.ReservationExcess<=P.Solver.ServiceResidual &&
        !pressure.Unsettled && pressure.MaxServiceExcess<=P.Solver.ServiceResidual && review?.PassesEconomicReview==true;

    public static EmploymentFeedback Run(TrafficParcel[] parcels, TrafficSettings settings,
        TravelExpectations? previous = null, EmploymentFeedback? cache = null, CancellationToken token = default,
        bool cityTurn = false, BlockStock[]? stocks = null, bool fractional = false,
        bool shadowPricing = false, NetworkMode networkMode = NetworkMode.None, PopulationProfile?[]? ages = null) =>
        RunCore(null,parcels,settings,previous,cache,token,cityTurn,stocks,fractional,shadowPricing,networkMode,ages);

    internal static EmploymentFeedback RunCore(EconomicMonitor? monitor,TrafficParcel[] parcels,TrafficSettings settings,
        TravelExpectations? previous,EmploymentFeedback? cache,CancellationToken token,bool cityTurn,
        BlockStock[]? stocks,bool fractional,bool shadowPricing,NetworkMode networkMode,PopulationProfile?[]? ages,
        HighwayPlan? highways = null,bool shoppingFeedback=false, IReadOnlyList<PerimeterRoad>? perimeterRoads = null)
    {
        token.ThrowIfCancellationRequested();
        var clock = Stopwatch.StartNew();
        Checkpoint("snapshot");
        var graph = BoulevardGraph.FromParcels(parcels, settings, highways, perimeterRoads);
        return Solve(graph, parcels, settings, previous, cache, token, clock, cityTurn, stocks, fractional, shadowPricing,
            networkMode:networkMode,ages:ages,monitor:monitor,shoppingFeedback:shoppingFeedback);
    }

    internal static EmploymentFeedback Solve(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings,
        TravelExpectations? previous = null, EmploymentFeedback? cache = null, CancellationToken token = default,
        Stopwatch? clock = null, bool cityTurn = false, BlockStock[]? stocks = null,
        bool fractional = false, bool shadowPricing = false, double priceGain = CongestionPrices.DefaultGain,
        NetworkMode networkMode = NetworkMode.None, bool proportionalRetry = false, PopulationProfile?[]? ages = null,
        EconomicMonitor? monitor = null,bool shoppingFeedback=false,AdaptiveGrid? grid=null)
    {
        clock ??= Stopwatch.StartNew();
        fractional |= shadowPricing;
        // The combined trial retains contracts on adaptive paths. It has no
        // reservation ledger or extra congestion-price penalty.
        if (networkMode != NetworkMode.None && (!Enum.IsDefined(networkMode) || !cityTurn || stocks == null ||
            shadowPricing || (fractional && networkMode != NetworkMode.Spillback)))
            throw new InvalidOperationException("Network assignment requires a separate economic turn.");
        if (fractional && (!cityTurn || stocks == null))
            throw new InvalidOperationException("Fractional hiring requires an economic turn.");
        // Ordered gates, all roads (including closures), and departure curves
        // must agree. Neither residents nor active positions affect this key.
        // ProjectStore normalizes saved percentages again on load. Ignore the
        // rounding noise in that conversion only, never in the actual solve.
        var policy = settings.Snapshot();
        foreach (var curve in new[] { policy.ToWork, policy.FromWork, policy.Shopping })
            for (int i = 0; i < curve.Length; i++) curve[i] = Math.Round(curve[i], 10);
        string key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Version = 2, graph.Nodes, graph.Links, graph.Gates, Settings = policy })));
        // Storage prices include held starts and road-level queues. Do not
        // seed either estimator with a different model's saved prices.
        if (networkMode == NetworkMode.Spillback) key += "-spillback-v1";
        bool parking=parcels.Length>0 && parcels[0].Parking!=null;
        if (parking) key+="-parking-v1";
        double serviceRate=ages==null ? Market.LegacyVisits : Market.VisitsPerEmployee;
        if (ages!=null) key+="-retail-v2";
        if (shoppingFeedback && fractional && networkMode == NetworkMode.Spillback) key += "-fractional-v1";
        if (shoppingFeedback) key+="-shopping-feedback-v1";
        bool coordinated=ages!=null && shoppingFeedback && fractional && networkMode==NetworkMode.Spillback;
        if (coordinated) key+="-labour-v1-corridors-v1-pay-bids-v1";
        int n = parcels.Length;
        AccessRoutes routes;
        TravelTable outward, homeward;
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
            homeward = TravelTable.Create(n);
            outward = homeward.Transpose();
            routes = new AccessRoutes(graph, token, outward, homeward, coordinated ? parcels : null);
        }
        Checkpoint("graph and shortest paths");
        // Only a city turn can change population. Controlled comparisons keep the input fixed.
        var original = parcels;
        WorkerDeparture[] exits = [];
        if (cityTurn)
        {
            (parcels, exits) = WorkerDeparture.Screen(original,outward,homeward,settings,token,grid);
            if (ages!=null) WorkerDeparture.IncludeChildren(original,parcels,exits,ages);
            if (parking) parcels=ParkingPlan.Assign(parcels,stocks!,settings,outward,homeward,token,serviceRate);
        }
        Checkpoint("departures and parking");
        var free = new WorkAccess(parcels, settings, outward, homeward, token, routes.Graph, feedback: true);
        Checkpoint("free assignment");
        var network=networkMode==NetworkMode.None ? null : new WorkNetwork(free,routes,networkMode,token,proportionalRetry) { Coordinate=coordinated };
        var prices = shadowPricing ? new CongestionPrices(free,routes.Gates,priceGain) : null;
        using var hiring = fractional ? new FractionalHiring { Prices = prices, Corridors = coordinated ? network!.CreateCorridors() : null } : null;
        bool warm = previous?.Network == key && previous.Delays?.Length == routes.Gates &&
            previous.Delays.All(d => double.IsFinite(d.Out + d.Back) && d.Out >= 0 && d.Back >= 0);
        GateDelay[]? expected = warm ? previous!.Delays : null;
        Checkpoint("network setup");
        var current = free;
        WorkAccess.MarketOpening? opening=null;
        if (expected != null || parking)
        {
            var start = expected==null ? AccessRoutes.InitialCosts(free,false,token) :
                network?.Times(expected,token) ?? routes.Costs(free, expected, token);
            if (stocks!=null) opening=free.OpenMarket(start.Out,start.Back,stocks,token);
            if (opening==null)
                current = new WorkAccess(parcels, settings, start.Out, start.Back, token, routes.Graph, feedback: true);
        }

        Checkpoint("opening assignment");
        Market? market = null;
        GateDelay[]? shopExpected=null;
        if (stocks != null)
        {
            if (!cityTurn || stocks.Length != n)
                throw new InvalidOperationException("Economic inputs require a matching standard turn.");
            // Shopping has its own departure curves. Seed from its own prior review.
            if (warm && previous!.Shopping is { } delays && delays.Length == routes.Gates &&
                delays.All(d => double.IsFinite(d.Out+d.Back) && d.Out >= 0 && d.Back >= 0))
                shopExpected=delays;
            var shopTimes = shopExpected!=null
                ? routes.Costs(free,shopExpected,token,shopping:true) : parking
                    ? AccessRoutes.InitialCosts(free,true,token) : (Out:outward, Back:homeward);
            market = new Market(current,stocks,shopTimes.Out,shopTimes.Back,token,developing:ages!=null,businessDynamics:ages!=null,reservations:coordinated,opening:opening)
                { Roads=shoppingFeedback ? new ShoppingRoads(free,routes,network) : null };
            if (ages!=null) market.Sample = new BehaviourSample(n);
            Checkpoint("market setup");
            current = new WorkAccess(parcels,settings,opening?.Out ?? current.Outward,opening?.Back ?? current.Homeward,token,routes.Graph,
                feedback:true,market:market,hiring:hiring);
        }
        Checkpoint("opening market");
        double preparation = clock.Elapsed.TotalSeconds;
        int limit = RoundLimit(fractional, networkMode);
        var rounds = new List<FeedbackRound>(limit);
        Employment? earlier = null;
        CommuteReview? review = null;
        GateDelay[]? shopping = null;
        // The pressure at the top of iteration k belongs to assignment k.
        // Price the last assignment too, without making a further update.
        for (int k = 0; k <= limit; k++)
        {
            clock.Restart();
            token.ThrowIfCancellationRequested();
            if (k==limit && monitor==null) break;
            Checkpoint("round setup");
            var pressure = CongestionEstimate.Price(free, routes, current.Limited, token, current.Shops,network);
            Checkpoint("finish pricing");
            var rawDelays=network?.Observe(pressure,token);
            Checkpoint("read actual shares");
            if (monitor!=null && k>0)
            {
                var outcomes=monitor.Observe(current,network!,pressure,ages!,exits,token);
                rounds[^1]=rounds[^1] with { Outcomes=outcomes };
                if (k==limit || outcomes.Window?.Stable==true)
                {
                    var check=CommuteReview.Evaluate(free,routes,current,token,out shopping,pressure,network);
                    if (k==limit || CanStop(rounds[^1],current.Congestion!,check))
                    {
                        review=check;
                        break;
                    }
                }
            }
            else if ((fractional || network!=null) && k > 0 && rounds[^1].FractionalStable && !current.Congestion!.Unsettled)
            {
                var check = CommuteReview.Evaluate(free,routes,current,token,out shopping,pressure,network);
                if (check.Consistent(true))
                {
                    review = check;
                    break;
                }
            }
            // The first unconstrained forecast finds bypasses and sizes
            // greens. With reservations its queues predate rationing.
            double weight = network!=null ? (networkMode.HasFlag(NetworkMode.Shared) ? (k==0 ? 0 : P.Solver.ReservedWeight) : P.Solver.NetworkWeight) :
                fractional ? (k==0 ? P.Solver.InitialWeight :
                rounds[^1].ChangedShare <= P.Solver.ShareResidual && rounds[^1].RawRejected <= P.Solver.FlowResidual ? P.Solver.OrdinaryWeight : P.Solver.SlowWeight) :
                expected == null ? 1 : P.Solver.OrdinaryWeight;
            var updated = new GateDelay[routes.Gates];
            for (int i = 0; i < updated.Length; i++)
            {
                var resource=pressure.Resources[i];
                var raw = resource.Delay;
                updated[i] = expected == null ? raw*weight : shoppingFeedback
                    ? Recover(expected[i],raw,weight,resource.MaxBacklog)
                    : raw*weight + expected[i]*(1-weight);
                if (!double.IsFinite(updated[i].Out + updated[i].Back))
                    throw new InvalidOperationException("Non-finite travel delay.");
            }
            expected = updated;
            if (market?.Roads!=null && settings.ShoppingCarModePercent>0)
            {
                shopExpected??=new GateDelay[routes.Gates];
                var nextShopping=new GateDelay[routes.Gates];
                for (int i=0;i<nextShopping.Length;i++)
                {
                    var r=pressure.Resources[i];
                    nextShopping[i]=Recover(shopExpected[i],r.ShoppingDelay,P.Solver.NetworkWeight,r.MaxBacklog);
                }
                shopExpected=nextShopping;
                market.UpdateShopping(routes.Costs(free,shopExpected,token,shopping:true));
            }
            prices?.Update(pressure.Resources);
            if (shoppingFeedback && networkMode is NetworkMode.Reroute or NetworkMode.QueuedBoth)
                network!.GuardReopening(rawDelays!);
            Checkpoint("update expectations and shopping costs");
            var cost = network?.Begin(pressure,rawDelays!,updated,token) ?? routes.Costs(free, updated, token, prices);
            Checkpoint("work routes");
            hiring?.Begin(current,weight);
            var next = new WorkAccess(parcels, settings, cost.Out, cost.Back, token, routes.Graph, pressure,
                feedback:true,market:market,hiring:hiring,network:network);
            Checkpoint("updated market");
            network?.Measure(next.Limited);
            var round = Audit(current, next, weight, token, earlier,network);
            double meanPenalty = prices?.Mean(next.Limited) ?? 0;
            rounds.Add(round with { Seconds = clock.Elapsed.TotalSeconds,
                FirstWaveDenied=network?.Cut??0, Refilled=network?.Refilled??0, BindingGates=network?.Service?.Binding??0,
                ReservationExcess=network?.Service?.MaxExcess??0, DetourLegs=network?.Diverted??0,
                RouteChangeShare=network!=null && round.Placed>0 ? network.RouteChange/(2*round.Placed) : 0,
                PricedGates = prices?.Active ?? 0, MaxPriceChange = prices?.MaxChange ?? 0, MeanPenalty = meanPenalty,
                DeferredHires = coordinated ? hiring!.Deferred : null,
                Corridors = next.Limited.Corridors,
                BelowReservation = next.Limited.BelowReservation?.Sum(),
                QuantityCut = hiring?.LimitedWorkers ?? 0, Retained = hiring?.Retained ?? 0 });
            Checkpoint("audit");
            earlier = current.Limited;
            current = next;
            if (network==null && !fractional && round.Stable) break;
        }
        token.ThrowIfCancellationRequested();
        if (cityTurn && review == null)
            review = CommuteReview.Evaluate(free,routes,current,token,out shopping,network:network);
        return new(current, new(key, expected!, shopping), rounds.ToArray(), warm, reuse, preparation)
        {
            Fractional = fractional, ShadowPricing = shadowPricing,
            HiringPrices = prices?.Gates,
            NetworkMode=networkMode, ReservedShare=network?.Service?.Peak,
            ReservedWait=network?.Service?.Queue?.PeakWait,
            OriginalSites = cityTurn ? original : null,
            Population = ages,
            Departures = exits,
            Review = review
        };
    }

    // A queue that drained by midnight may still have lasted all rush hour.
    // Accelerate only after a full pass without a queue or material delay.
    internal static GateDelay Recover(GateDelay prior,GateDelay raw,double weight,double peakQueue)
    {
        double Update(double old,double now)
        {
            double w=weight>0 && peakQueue<=P.Solver.FlowResidual &&
                now<=P.Solver.CostResidual && old-now>P.Solver.CostResidual
                ? Math.Max(weight,P.Solver.OrdinaryWeight) : weight;
            return now*w+old*(1-w);
        }
        return new(Update(prior.Out,raw.Out),Update(prior.Back,raw.Back));
    }

    internal static FeedbackRound Audit(WorkAccess before, WorkAccess after, double priceWeight, CancellationToken token,
        Employment? earlier = null, WorkNetwork? network = null)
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
                double compatible = after.Compatibility(h,j);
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
                if ((network?.Raw(h,j,true) ?? (a.Total+(b.Total-a.Total)/priceWeight)) > Commute.Budget) rawRejected += w;
            }
            double common = Math.Min(old.Unmatched[h] + old.Residual[h], next.Unmatched[h] + next.Residual[h]);
            double placed = 0;
            foreach (var (j,w) in next.Workplaces[h])
            {
                var b = after.Cost(h,j);
                if (w < 0 || b.HiringEligibility != WorkEligibility.Feasible)
                    throw new InvalidOperationException("Ineligible job assignment.");
                // Recover the undamped cost without a second sweep of the DAG.
                double prior = before.Cost(h,j).Total;
                double raw = network?.Raw(h,j,false) ?? (priceWeight == 1 ? b.Total : prior + (b.Total-prior)/priceWeight);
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
            RemainingCostGap = trips > 0 && network==null ? (outChange+backChange)/trips*(1-priceWeight)/priceWeight : 0,
            MeanChangeSeconds = assigned > 0 && trips > 0 ?
                Math.Abs((next.OutSeconds.Sum()+next.BackSeconds.Sum())/assigned -
                         (old.OutSeconds.Sum()+old.BackSeconds.Sum())/trips) : null,
            ShoppingChanged = after.Shops?.ChangedShare(before.Shops!) ?? 0,
            ShoppingResidual = after.Shops?.Residual.Sum() ?? 0
        };
    }
}
