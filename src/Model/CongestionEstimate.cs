using System.Diagnostics;

namespace Megablock;

public sealed class Pressure
{
    public double PeakRatio { get; internal set; }
    public int PeakBin { get; internal set; }
    public double DesiredPerHour { get; internal set; }
    public double MeteredPerHour { get; internal set; }
    public double ServicePerHour { get; internal set; }
    public double MaxBacklog { get; internal set; }
    public double EndBacklog { get; internal set; }
    public double Deferred { get; internal set; }
    public double ExposureHours { get; internal set; }
    public GateDelay Delay { get; internal set; }
    public GateDelay ShoppingDelay { get; internal set; }
    internal GateDelay WorkExcess { get; set; }
}

/// <summary>
/// Fixed-demand screening. Work and shopping profiles describe requests, never
/// physical admissions. No transfer of modelled arrivals into activity credits.
/// </summary>
public sealed class CongestionEstimate
{
    private readonly AccessRoutes _routes;
    private readonly AccessRoutes.Demand _demand;
    public WorkAccess Free { get; }
    internal AccessRoutes Routes => _routes;
    internal EdgeVolume[] Desired => _demand.Desired;
    public BoulevardGraph Graph => _routes.Graph;
    public Pressure[] Resources { get; }
    public int[] Critical { get; }
    public int Upgrade { get; }
    public int Hotspot { get; private set; } = -1;
    public double OutDelay { get; private set; }
    public double BackDelay { get; private set; }
    public double OverBudgetWorkers { get; private set; }
    public double UnmetShopping => _demand.UnmetShopping;
    public double ResidualOffers { get; private set; }
    public int SpillbackRisks { get; private set; }
    public int Overloaded { get; private set; }
    public double Outstanding { get; private set; }
    public double Deferred { get; private set; }
    public double CompileSeconds { get; private set; }
    public double DemandSeconds { get; private set; }
    public double ProfileSeconds { get; private set; }
    public double CostSeconds { get; private set; }
    public double AllocationSeconds { get; private set; }
    public double MaxServiceExcess { get; private set; }
    public int Periods { get; private set; }
    public bool Unsettled => Outstanding > .01 || ResidualOffers > .01;
    public double FasterWorkers { get; private set; }
    public double SlowerWorkers { get; private set; }
    private WorkAccess _result = null!;
    public int Link(int gate) => gate < _routes.Links ? gate : (gate - _routes.Links) / 2;
    public string Kind(int gate) => gate < _routes.Links ? "Road" :
        gate == _routes.Left(Link(gate)) ? "Left turn" : "Through / right";

    internal static WorkAccess Calculate(WorkAccess free, BoulevardGraph graph, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var routes = new AccessRoutes(graph, token);
        var seconds = clock.Elapsed.TotalSeconds;
        return new CongestionEstimate(free, routes, token) { CompileSeconds = seconds }.Forecast(token);
    }

    private CongestionEstimate(WorkAccess free, AccessRoutes routes, CancellationToken token,
        AccessRoutes.Demand? demand = null, int upgrade = -1)
    {
        Free = free;
        _routes = routes;
        var clock = Stopwatch.StartNew();
        _demand = demand ?? routes.Aggregate(free, free.Settings, token);
        DemandSeconds = clock.Elapsed.TotalSeconds;
        Resources = Enumerable.Range(0, routes.Gates).Select(_ => new Pressure()).ToArray();
        Critical = new int[routes.Links];
        Upgrade = upgrade;
    }

    public WorkAccess UpgradeLink(int link, CancellationToken token = default)
    {
        if ((uint)link >= Critical.Length || Graph.Links[link].CapacityPerHour <= 0)
            throw new ArgumentOutOfRangeException(nameof(link));
        return new CongestionEstimate(Free, _routes, token, _demand, Critical[link]).Forecast(token, _result);
    }

    // Controlled runs retain their frozen shopping demand. Economic turns
    // pass only the visits served under the current staffing constraints.
    internal static CongestionEstimate Price(WorkAccess free, AccessRoutes routes, Employment matches,
        CancellationToken token, RetailPlan? retail = null, WorkNetwork? network = null)
    {
        var clock = Stopwatch.StartNew();
        var demand = routes.Aggregate(free, free.Settings, token, matches, retail,network);
        var estimate = new CongestionEstimate(free, routes, token, demand) { DemandSeconds = clock.Elapsed.TotalSeconds };
        clock.Restart();
        estimate.Profiles(token);
        estimate.ProfileSeconds = clock.Elapsed.TotalSeconds;
        return estimate;
    }

    internal WorkAccess Relocate(int from, int to, double jobs, CancellationToken token) =>
        new CongestionEstimate(Free.MoveJobs(from, to, jobs, token), _routes, token).Forecast(token);

    private WorkAccess Forecast(CancellationToken token, WorkAccess? compare = null)
    {
        var clock = Stopwatch.StartNew();
        Profiles(token);
        ProfileSeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var (outward, homeward) = _routes.Costs(Free, Resources.Select(r => r.Delay).ToArray(), token);
        // Price exactly the same jobs before considering changes to eligibility.
        // Do not reward losing the longest commutes through a smaller denominator.
        double workers = 0;
        for (int h = 0; h < Free.Parcels.Length; h++)
        foreach (var (j,w) in Free.Limited.Workplaces[h])
        {
            workers += w;
            OutDelay += w * (outward[h][j] - Free.Outward[h][j]);
            BackDelay += w * (homeward[h][j] - Free.Homeward[h][j]);
            if (outward[h][j] + homeward[h][j] > Commute.Budget) OverBudgetWorkers += w;
            if (compare != null)
            {
                double delta = outward[h][j] + homeward[h][j] - compare.Cost(h,j).Total;
                if (delta >= 1) SlowerWorkers += w;
                if (delta <= -1) FasterWorkers += w;
            }
        }
        OutDelay = workers > 0 ? OutDelay / workers : double.NaN;
        BackDelay = workers > 0 ? BackDelay / workers : double.NaN;
        CostSeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var result = new WorkAccess(Free.Parcels, Free.Settings, outward, homeward, token, Graph, this);
        AllocationSeconds = clock.Elapsed.TotalSeconds;
        _result = result;
        return result;
    }

    private const int Sweeps = 192;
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

    private void Profiles(CancellationToken token)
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
            capacity[l] = Graph.Links[l].CapacityPerHour / PerHour * (Upgrade == l ? 1.5 : 1);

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
                foreach (var a in IntersectionModel.PhysicalService(junction, static _ => 0, Signals))
                {
                    if (a.Infeasible) throw new InvalidOperationException("No feasible signal plan for this crossing.");
                    int left = _routes.Left(a.IncomingLink), through = left + 1;
                    const double lane = IntersectionModel.SaturationFlowPerLane / PerHour;
                    capacity[left] = a.LeftGreen * lane * IntersectionModel.LeftTurnLanes * (Upgrade == left ? 1.5 : 1);
                    capacity[through] = a.ThroughGreen * lane * IntersectionModel.ThroughLanes * (Upgrade == through ? 1.5 : 1);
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

        double unresolved = 0;
        for (int bin = 0; bin < TrafficSettings.Steps; bin++)
        {
            token.ThrowIfCancellationRequested();
            var fractions = weights[bin] = new EdgeVolume {
                WorkOut = TrafficSettings.Fraction(s.ToWork, bin),
                WorkBack = TrafficSettings.Fraction(s.FromWork, bin),
                ShopOut = TrafficSettings.Fraction(s.Shopping, bin),
                ShopBack = s.ShoppingReturnFraction(bin)
            };
            if (bin == 0 || !fractions.Equals(weights[bin-1]))
                unresolved = MeterPeriod(fractions);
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
        double worst = 0;
        for (int l = 0; l < _routes.Links; l++)
        {
            int best = l;
            double storage = Graph.Links[l].LengthMeters * RoadFlow.ThroughLanes * RoadFlow.JamDensityPerLane;
            for (int g = _routes.Left(l); g <= _routes.Through(l); g++)
                if (Resources[g].ExposureHours > Resources[best].ExposureHours) best = g;
            if (Math.Max(Resources[l].MaxBacklog, Math.Max(Resources[_routes.Left(l)].MaxBacklog,
                Resources[_routes.Through(l)].MaxBacklog)) > 0.8 * storage) SpillbackRisks++;
            Critical[l] = best;
            if (Resources[best].ExposureHours <= worst) continue;
            worst = Resources[best].ExposureHours;
            Hotspot = l;
        }
    }
}
