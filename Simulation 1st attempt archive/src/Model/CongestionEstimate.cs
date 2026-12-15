using P = Megablock.SimulationParameters;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Megablock;

public sealed record SpillbackTotals(int FullRoads, int BlockedRoads, double Queued, double Held, double Rounding);

public sealed class Pressure
{
    [JsonInclude]
    public double PeakRatio { get; internal set; }
    [JsonInclude]
    public int PeakBin { get; internal set; }
    [JsonInclude]
    public double DesiredPerHour { get; internal set; }
    [JsonInclude]
    public double MeteredPerHour { get; internal set; }
    [JsonInclude]
    public double ServicePerHour { get; internal set; }
    [JsonInclude]
    public double MaxBacklog { get; internal set; }
    [JsonInclude]
    public double EndBacklog { get; internal set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BlockedEntry { get; internal set; }
    [JsonInclude]
    public double Deferred { get; internal set; }
    [JsonInclude]
    public double ExposureHours { get; internal set; }
    [JsonInclude]
    public GateDelay Delay { get; internal set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GateDelay RedWait { get; internal set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public GateDelay GreenSaving { get; internal set; }
    [JsonInclude]
    public GateDelay ShoppingDelay { get; internal set; }
    [JsonInclude]
    internal GateDelay WorkExcess { get; set; }
}

internal sealed record SavedCongestion(Pressure[] Resources, int[] Critical, int Hotspot,
    AccessRoutes.Demand Demand, double ResidualOffers, int SpillbackRisks, int Overloaded, double Outstanding,
    double Deferred, double DemandSeconds, double ProfileSeconds, double MaxServiceExcess, int Periods, SpillbackTotals? Spillback = null);

/// <summary>
/// Fixed-demand screening. Work and shopping profiles describe requests, never
/// physical admissions. No transfer of modelled arrivals into activity credits.
/// </summary>
public sealed partial class CongestionEstimate
{
    // Only the test assembly implements this probe. The game compiles out the call.
    partial void TraceAssignment(Employment matches, RetailPlan? retail);

    private readonly AccessRoutes? _compiled;
    private AccessRoutes _routes => _compiled ?? throw new InvalidOperationException("Recalculate before changing a saved estimate.");
    private readonly AccessRoutes.Demand _demand;
    public WorkAccess Free { get; }
    internal AccessRoutes Routes => _routes;
    internal EdgeVolume[] Desired => _demand.Desired;
    public BoulevardGraph Graph => _compiled?.Graph ?? Free.Network;
    public Pressure[] Resources { get; }
    public int[] Critical { get; }
    public int Hotspot { get; private set; } = -1;
    public double UnmetShopping => _demand.UnmetShopping;
    public double ResidualOffers { get; private set; }
    public int SpillbackRisks { get; private set; }
    public int Overloaded { get; private set; }
    public double Outstanding { get; private set; }
    public double Deferred { get; private set; }
    public double DemandSeconds { get; private set; }
    public double ProfileSeconds { get; private set; }
    public double MaxServiceExcess { get; private set; }
    public int Periods { get; private set; }
    public SpillbackTotals? Spillback { get; private set; }
    public bool Unsettled => Outstanding > .01 || ResidualOffers > .01;
    internal int Left(int link) => Graph.Links.Length + 2 * link;
    internal int Through(int link) => Left(link) + 1;
    public int Link(int gate) => gate < Graph.Links.Length ? gate : (gate - Graph.Links.Length) / 2;
    public string Kind(int gate)
    {
        if (gate >= Graph.Links.Length) return gate == Left(Link(gate)) ? "Left turn" : "Through / right";
        var edge = Graph.Links[gate];
        return edge.Kind switch
        {
            RoadKind.Highway => "Highway",
            RoadKind.Connector => "Highway connector",
            RoadKind.Ramp => (gate < edge.Opposite ? "On-ramp" : "Off-ramp") +
                (edge.RampSide == 0 ? "" : edge.RampSide > 0 ? " · forward" : " · reverse"),
            RoadKind.Boulevard when edge.BoulevardLanes != 0 => PerimeterRoad.Name(edge.Lanes),
            _ => "Road"
        };
    }

    internal SavedCongestion Save() => new(Resources, Critical, Hotspot, _demand, ResidualOffers,
        SpillbackRisks, Overloaded, Outstanding, Deferred, DemandSeconds, ProfileSeconds, MaxServiceExcess, Periods, Spillback);

    internal CongestionEstimate(WorkAccess free, SavedCongestion saved)
    {
        Free = free;
        (Resources, Critical, Hotspot, _demand, ResidualOffers, SpillbackRisks, Overloaded, Outstanding,
            Deferred, DemandSeconds, ProfileSeconds, MaxServiceExcess, Periods, Spillback) = saved;
        if (Critical.Length != Graph.Links.Length || Resources.Length != Critical.Length * 3 ||
            Critical.Any(i => (uint)i >= Resources.Length) || Hotspot >= Critical.Length)
            throw new InvalidDataException("Archived pressure does not match the network.");
    }

    private CongestionEstimate(WorkAccess free, AccessRoutes routes, AccessRoutes.Demand demand)
    {
        Free = free;
        _compiled = routes;
        _demand = demand;
        Resources = Enumerable.Range(0, routes.Gates).Select(_ => new Pressure()).ToArray();
        Critical = new int[routes.Links];
    }

    // Controlled runs retain their frozen shopping demand. Economic turns
    // pass only the visits served under the current staffing constraints.
    internal static CongestionEstimate Price(WorkAccess free, AccessRoutes routes, Employment matches,
        CancellationToken token, RetailPlan? retail = null, WorkNetwork? network = null)
    {
        var clock = Stopwatch.StartNew();
        var demand = routes.Aggregate(free, free.Settings, token, matches, retail,network);
        network?.Verify(demand.Desired);
        double seconds = clock.Elapsed.TotalSeconds;
        var estimate = PriceFrozen(free, routes, demand, token, network?.Spillback == true);
        estimate.DemandSeconds = seconds;
        estimate.TraceAssignment(matches,retail);
        return estimate;
    }

    internal static CongestionEstimate PriceFrozen(WorkAccess free, AccessRoutes routes,
        AccessRoutes.Demand demand, CancellationToken token, bool spillback = false,
        SignalPolicy policy = SignalPolicy.Coordinated)
    {
        var clock = Stopwatch.StartNew();
        var estimate = new CongestionEstimate(free, routes, demand);
        var timing = policy == SignalPolicy.NoStops ? null : new SignalTiming(routes, demand, free.Settings, policy);
        if (spillback) estimate.StorageProfiles(token, timing);
        else estimate.Profiles(token, timing);
        estimate.ProfileSeconds = clock.Elapsed.TotalSeconds;
        return estimate;
    }

    private void StorageProfiles(CancellationToken token, SignalTiming? timing)
    {
        var study = SpillbackStudy.Run(_routes, _demand, Free.Settings, true, token, Resources, timing);
        if (study.MaxServiceExcess > 1e-7 || study.MaxStorageExcess > 1e-7 ||
            study.Journeys.Any(j => !double.IsFinite(j.Balance) || Math.Abs(j.Balance) > 1e-5))
            throw new InvalidOperationException($"Spillback service excess {study.MaxServiceExcess}, storage excess {study.MaxStorageExcess}, " +
                $"balances [{string.Join(", ", study.Journeys.Select(j => j.Balance))}], rounding {study.Rounding}.");
        Spillback = new(study.Roads.Count(r => r.FullBins > 0), Resources.Count(r => r.BlockedEntry),
            study.Journeys.Sum(j => j.Queued), study.Journeys.Sum(j => j.Held), study.Rounding);
        Outstanding = Spillback.Queued + Spillback.Held;
        MaxServiceExcess = study.MaxServiceExcess;
        Periods = study.Periods;
        FindHotspot(true);
    }

    // Reprice exactly the same requests, independently of live turn calculations.
    internal SpillbackStudy StudyStorage(bool finite, CancellationToken token = default) =>
        SpillbackStudy.Run(_routes, _demand, Free.Settings, finite, token,
            Enumerable.Range(0, _routes.Gates).Select(_ => new Pressure()).ToArray(),
            new SignalTiming(_routes, _demand, Free.Settings, SignalPolicy.Coordinated));

    private const int Sweeps = P.Solver.Sweeps;
    private const double Seconds = TrafficSettings.Minutes * 60;
    private const int PerHour = TrafficSettings.StepsPerHour;

    private static double Weight(in EdgeVolume v, in EdgeVolume fractions) =>
        v.WorkOut*fractions.WorkOut + v.WorkBack*fractions.WorkBack +
        v.ShopOut*fractions.ShopOut + v.ShopBack*fractions.ShopBack;

    // At a signal with an unfinished queue, a temporary short green is not a
    // forecast of all subsequent greens. Integrate the remaining waits of a
    // uniform set of arrivals over the future service curve. Only the part
    // after midnight uses an extrapolation of the final bin's service.
    internal readonly record struct SignalBin(double Initial, double Added, double Service);

    internal static double SignalWait(SignalBin[] bins, int bin)
    {
        var (q, f, cap) = bins[bin];
        // Mean positive part of q + f*t - served over 0 <= t <= 1.
        double Remaining(double served)
        {
            double start = q - served;
            if (start >= 0) return start + f / 2;
            return start + f <= 0 ? 0 : (start + f) * (start + f) / (2 * f);
        }
        double served = cap;
        double queued = Remaining(served);
        double elapsed = (q + (f - cap)/2 - queued) / cap;
        for (int k = bin+1; k < bins.Length && queued > 0; k++)
        {
            cap = bins[k].Service;
            if (cap <= 0)
            {
                if (q + f - served <= 1e-8) return Math.Max(0, elapsed * Seconds);
                throw new InvalidOperationException("Missing service for a queued phase.");
            }
            served += cap;
            double left = Remaining(served);
            elapsed += (queued - left) / cap;
            queued = left;
        }
        return Math.Max(0, (elapsed + queued / cap) * Seconds);
    }

    private void Profiles(CancellationToken token, SignalTiming? timing)
    {
        var s = Free.Settings;
        int n = Resources.Length;
        var wanted = new double[n];
        var offers = new double[n];
        var capacity = new double[n];
        var passed = new double[n];
        var frontier = new int[n];
        var next = new int[n];
        var pending = new bool[n];
        var signalBins = new SignalBin[n][];
        var weights = new EdgeVolume[TrafficSettings.Steps];
        var arcs = _demand.Arcs;
        var offset = _demand.Offset;
        var turns = new double[arcs.Length];
        var active = Enumerable.Range(0,n).Where(g => _demand.Desired[g].Daily > 0).ToArray();
        for (int l = 0; l < _routes.Links; l++)
            capacity[l] = Graph.Links[l].CapacityPerHour / PerHour;

        // PhysicalService accepts veh/h. Plan phases from desired turns, retaining
        // a phase for an outstanding local backlog as its demand subsides.
        double Request(int g)
        {
            var volume = wanted[g] + Resources[g].EndBacklog;
            return volume > 0 ? Math.Max(0.001, volume * PerHour) : 0;
        }
        (double, double) Signals(int l) => (Request(_routes.Left(l)), Request(_routes.Through(l)));

        // Hold one signal plan over each uninterrupted period of identical
        // requested rates. A phase with outstanding demand at the start keeps
        // service. The queue ledger below still advances every ten minutes.
        double MeterPeriod(EdgeVolume fractions)
        {
            Periods++;
            timing?.ResetPlan();
            foreach (int g in active) wanted[g] = Weight(_demand.Desired[g], fractions);
            foreach (var junction in _routes.Junctions)
            {
                bool needed = false;
                foreach (var a in junction.Approaches)
                {
                    var (left, through) = Signals(a.IncomingLink);
                    if (left + through > 0) { needed = true; break; }
                }
                if (!needed) continue;
                foreach (var a in IntersectionModel.SignalService(junction, Signals))
                {
                    if (a.Infeasible) throw new InvalidOperationException("No feasible signal plan for this crossing.");
                    timing?.Plan(a);
                    int left = _routes.Left(a.IncomingLink), through = left + 1;
                    const double lane = IntersectionModel.SaturationFlowPerLane / PerHour;
                    capacity[left] = a.LeftGreen * lane * IntersectionModel.LeftTurnLanes;
                    capacity[through] = a.ThroughCapacity(lane);
                }
            }

            // Start at desired demand. Propagate only reductions to downstream
            // resources using the frozen distribution of turns. An independent
            // queue on every link would count upstream excess repeatedly.
            int count = 0;
            foreach (int g in active)
            {
                offers[g] = wanted[g];
                passed[g] = 1;
                if (offers[g] > capacity[g]) frontier[count++] = g;
            }
            for (int i = 0; i < arcs.Length; i++) turns[i] = Weight(arcs[i].Demand, fractions);
            // Only propagate new reductions. Once a constrained resource
            // absorbs a change, every downstream successor can be skipped.
            for (int sweep = 0; sweep < Sweeps && count > 0; sweep++)
            {
                token.ThrowIfCancellationRequested();
                int nextCount = 0;
                for (int k = 0; k < count; k++)
                {
                    int g = frontier[k];
                    if (wanted[g] <= 0) continue;
                    double fraction = Math.Min(capacity[g], offers[g]) / wanted[g];
                    double delta = passed[g] - fraction;
                    if (delta <= 0) continue;
                    passed[g] = fraction;
                    for (int i = offset[g]; i < offset[g+1]; i++)
                    {
                        int target = arcs[i].To;
                        double reduction = turns[i] * delta;
                        if (reduction <= 0) continue;
                        offers[target] = Math.Max(0, offers[target] - reduction);
                        if (pending[target]) continue;
                        pending[target] = true;
                        next[nextCount++] = target;
                    }
                }
                (next,frontier) = (frontier,next);
                count = nextCount;
                for (int k = 0; k < count; k++) pending[frontier[k]] = false;
            }
            double residual = 0;
            for (int k = 0; k < count; k++)
            {
                int g = frontier[k];
                if (wanted[g] <= 0) continue;
                var gap = passed[g] - Math.Min(capacity[g], offers[g]) / wanted[g];
                for (int i = offset[g]; i < offset[g+1]; i++) residual += gap * turns[i];
            }
            return residual;
        }

        // The metered profile and phase plan stay fixed over a period.
        // A queue present at its start may clear part way through. Only
        // subsequent whole bins qualify for coordinated arrivals.
        void PriceSignals(int bins, EdgeVolume fractions)
        {
            if (timing == null || fractions.Daily <= 0) return;
            int Blocked(int g)
            {
                double prior = Resources[g].EndBacklog;
                if (prior <= 1e-8) return 0;
                double spare = capacity[g] - offers[g];
                return spare <= 0 ? bins : (int)Math.Min(bins, Math.Ceiling((prior-1e-8)/spare));
            }
            foreach (int l in active)
            {
                if (l >= _routes.Links) break;
                int blocked = Math.Max(Blocked(l), Blocked(_routes.Through(l)));
                timing.Road(l, blocked, capacity[l] > 0 ? offers[l]/capacity[l] : 1);
            }
            timing.Accumulate(fractions, offers, capacity, bins);
        }

        for (int bin = 0; bin < weights.Length; bin++)
            weights[bin] = new EdgeVolume {
                WorkOut = TrafficSettings.Fraction(s.ToWork, bin),
                WorkBack = TrafficSettings.Fraction(s.FromWork, bin),
                ShopOut = TrafficSettings.Fraction(s.Shopping, bin),
                ShopBack = s.ShoppingReturnFraction(bin)
            };
        double unresolved = 0;
        int nextPeriod = 0;
        for (int bin = 0; bin < weights.Length; bin++)
        {
            token.ThrowIfCancellationRequested();
            var fractions = weights[bin];
            if (bin == nextPeriod)
            {
                unresolved = MeterPeriod(fractions);
                do nextPeriod++; while (nextPeriod < weights.Length && fractions.Equals(weights[nextPeriod]));
                PriceSignals(nextPeriod-bin, fractions);
            }
            ResidualOffers += unresolved;
            foreach (int g in active)
            {
                var stats = Resources[g];
                double cap = capacity[g];
                double prior = stats.EndBacklog, flow = offers[g];
                if (flow + prior <= 0) continue;
                if (!(cap > 0)) throw new InvalidOperationException("No service for a requested movement.");
                double served = Math.Min(cap, prior + flow);
                MaxServiceExcess = Math.Max(MaxServiceExcess, served - cap);
                double end = prior + flow - served;
                stats.EndBacklog = end;
                stats.MaxBacklog = Math.Max(stats.MaxBacklog, end);
                stats.Deferred += Math.Max(0, flow - cap);
                // Use metered offers after upstream constraints, never the
                // unconstrained request again at every downstream resource.
                if (flow > cap)
                    stats.WorkExcess += new GateDelay(fractions.WorkOut,fractions.WorkBack) * ((flow-cap)/flow);
                // Mean queue under constant rates. During a draining bin the
                // queue occupies only a fraction of the interval.
                double mean = (prior + end) / 2;
                if (flow < cap && prior < cap - flow) mean *= prior / (cap - flow);
                double wait = Seconds * mean / cap;
                if (g < _routes.Links)
                {
                    var running = VolumeDelay.Estimate(Graph.Links[g].LengthMeters, Graph.Links[g].TimeSeconds,
                        cap * PerHour, Math.Min(cap, flow) * PerHour);
                    wait = Math.Max(wait, running.ExtraDelaySeconds);
                }
                if (g >= _routes.Links && (end > 0 || prior > 0))
                {
                    var bins = signalBins[g] ??= new SignalBin[TrafficSettings.Steps];
                    bins[bin] = new SignalBin(prior, flow, cap);
                }
                if (g < _routes.Links || end == 0)
                {
                    stats.ExposureHours += wait * flow / 3600;
                    stats.Delay += new GateDelay(wait * fractions.WorkOut, wait * fractions.WorkBack);
                    stats.ShoppingDelay += new GateDelay(wait * fractions.ShopOut, wait * fractions.ShopBack);
                }
                if (flow / cap > stats.PeakRatio)
                {
                    stats.PeakRatio = flow / cap;
                    stats.PeakBin = bin;
                    stats.DesiredPerHour = wanted[g] * PerHour;
                    stats.MeteredPerHour = flow * PerHour;
                    stats.ServicePerHour = cap * PerHour;
                }
            }
        }
        foreach (int g in active)
        {
            var r = Resources[g];
            if (signalBins[g] is { } bins)
            {
                for (int b = 0; b < bins.Length; b++)
                {
                    var (q, f, service) = bins[b];
                    if (q + f <= service) continue;
                    double wait = SignalWait(bins, b);
                    r.ExposureHours += wait * f / 3600;
                    r.Delay += new GateDelay(wait * weights[b].WorkOut, wait * weights[b].WorkBack);
                    r.ShoppingDelay += new GateDelay(wait * weights[b].ShopOut, wait * weights[b].ShopBack);
                }
            }
            Outstanding += r.EndBacklog;
            Deferred += r.Deferred;
            if (r.PeakRatio > 1 + 1e-8) Overloaded++;
        }
        timing?.Apply(Resources);
        FindHotspot(false);
    }

    private void FindHotspot(bool storageMode)
    {
        double worst = 0;
        for (int l = 0; l < _routes.Links; l++)
        {
            int best = l;
            double storage = Graph.Links[l].LengthMeters * Graph.Links[l].Lanes * RoadFlow.JamDensityPerLane;
            for (int g = _routes.Left(l); g <= _routes.Through(l); g++)
                if (Resources[g].ExposureHours > Resources[best].ExposureHours) best = g;
            if (!storageMode && Math.Max(Resources[l].MaxBacklog, Math.Max(Resources[_routes.Left(l)].MaxBacklog,
                Resources[_routes.Through(l)].MaxBacklog)) > 0.8 * storage) SpillbackRisks++;
            Critical[l] = best;
            if (Resources[best].ExposureHours <= worst) continue;
            worst = Resources[best].ExposureHours;
            Hotspot = l;
        }
    }
}
