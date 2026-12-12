namespace Megablock;

public enum WorkEligibility { Feasible, OverBudget, Unreachable, Uncertain, NotMeasured }

/// <summary>Expected door-to-door costs in seconds for one home and workplace.</summary>
public readonly record struct Commute(double Out, double Back, bool Uncertain = false)
{
    public const double Budget = 5400;
    public double Total => Out + Back;
    public WorkEligibility Eligibility =>
        double.IsPositiveInfinity(Out) || double.IsPositiveInfinity(Back) ? WorkEligibility.Unreachable :
        double.IsNaN(Out) || double.IsNaN(Back) ? WorkEligibility.NotMeasured :
        Uncertain || Out < 0 || Back < 0 ? WorkEligibility.Uncertain :
        Total > Budget ? WorkEligibility.OverBudget : WorkEligibility.Feasible;
}

public sealed class Catchment
{
    public double InRange { get; private set; }
    public double LastFiveMinutes { get; private set; }
    public double OverBudget { get; private set; }
    public double Unreachable { get; private set; }
    public double Unknown { get; private set; }

    internal void Include(Commute cost, double amount)
    {
        switch (cost.Eligibility)
        {
            case WorkEligibility.Feasible:
                InRange += amount;
                if (cost.Total >= Commute.Budget - 300)
                    LastFiveMinutes += amount;
                break;
            case WorkEligibility.OverBudget: OverBudget += amount; break;
            case WorkEligibility.Unreachable: Unreachable += amount; break;
            default: Unknown += amount; break;
        }
    }
}

public sealed record BandEmployment(double[] QualifiedEmployed, double[] RequiredFilled);

public sealed record Employment(double[] Assigned, double[] Unmatched, double[] Residual, double[] Vacant,
    (int Destination, double Workers)[][] Workplaces, double[] OutSeconds, double[] BackSeconds, double[] AboveBudget,
    double Recovered)
{
    public BandEmployment? Bands { get; init; }
    public double MeanSeconds(int home) => Assigned[home] > 0
        ? (OutSeconds[home] + BackSeconds[home]) / Assigned[home] : double.NaN;

    public double WorkersAt(int home, int job)
    {
        foreach (var (destination, workers) in Workplaces[home])
            if (destination == job) return workers;
        return 0;
    }
}

/// <summary>Read-only planning comparison. Neither assignment creates a vehicle or changes a template.</summary>
public sealed class WorkAccess
{
    private readonly double[][] _out, _back;
    private readonly TrafficSettings _settings;
    internal double[][] Outward => _out;
    internal double[][] Homeward => _back;
    internal TrafficSettings Settings => _settings;
    private readonly BoulevardGraph? _graph;
    internal BoulevardGraph Network => _graph ?? throw new InvalidOperationException("Missing planning network.");
    public CongestionEstimate? Congestion { get; }

    public WorkAccess EstimateCongestion(CancellationToken cancellation = default) =>
        Congestion != null ? this : CongestionEstimate.Calculate(this,
            _graph ?? throw new InvalidOperationException("The forecast needs a road graph."), cancellation);
    public TrafficParcel[] Parcels { get; }
    public double[] Workforce { get; }
    public double[] Jobs { get; }
    public Catchment[] JobsFrom { get; }
    public Catchment[] WorkersFor { get; }
    private readonly Lazy<Employment> _unrestricted;
    public Employment Unrestricted => _unrestricted.Value;
    public Employment Limited { get; private set; }
    public BlockEconomy[]? Economy { get; }
    internal RetailPlan? Shops { get; }
    private readonly Market? _market;
    public RetailReach? ShoppingAccess(int home) =>
        _market != null && Shops != null ? _market.Reach(home,Shops) : null;

    // The experimental allocation uses the same prices and catchments as
    // the full proposal. Keep both inputs immutable.
    internal WorkAccess WithMatches(Employment matches)
    {
        var copy = (WorkAccess)MemberwiseClone();
        copy.Limited = matches;
        return copy;
    }
    public bool UsesQualifications { get; }

    public Commute Cost(int home, int job) => new(_out[home][job], _back[home][job]);

    public static WorkAccess Calculate(TrafficParcel[] parcels, TrafficSettings settings,
        CancellationToken cancellation = default)
    {
        var graph = BoulevardGraph.FromParcels(parcels, settings);
        return Calculate(graph, parcels, settings, cancellation);
    }

    internal static WorkAccess Calculate(BoulevardGraph graph, TrafficParcel[] parcels,
        TrafficSettings settings, CancellationToken cancellation = default)
    {
        int count = parcels.Length;
        var outward = new double[count][];
        var homeward = new double[count][];
        for (int h = 0; h < count; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            var from = graph.Route(h, towardOrigin: false, openOnly: true);
            outward[h] = new double[count];
            homeward[h] = new double[count];
            for (int j = 0; j < count; j++)
                outward[h][j] = graph.TimeTo(from, j);
        }
        // The return j -> h already exists in the directed free-flow table.
        // Congested costs still use distinct departure profiles in each direction.
        for (int h = 0; h < count; h++)
            for (int j = 0; j < count; j++)
                homeward[h][j] = outward[j][h];
        return new WorkAccess(parcels, settings, outward, homeward, cancellation, graph);
    }

    public WorkAccess MoveJobs(int source, int target, double positions, CancellationToken cancellation = default)
    {
        if (Congestion != null)
            return Congestion.Relocate(source, target, positions, cancellation);
        if ((uint)source >= Jobs.Length || (uint)target >= Jobs.Length || source == target ||
            !double.IsFinite(positions) || positions <= 0 || positions > Jobs[source])
            throw new ArgumentOutOfRangeException(nameof(positions));
        var moved = (TrafficParcel[])Parcels.Clone();
        moved[source] = moved[source] with { Jobs = Jobs[source] - positions };
        var targetMix = moved[target].Skills;
        double required = Jobs[target]*targetMix.RequiredShare + positions*moved[source].Skills.RequiredShare;
        moved[target] = moved[target] with { Jobs = Jobs[target] + positions,
            Skills = targetMix with { RequiredShare = Math.Min(1,required / (Jobs[target] + positions)) } };
        return new WorkAccess(moved, _settings, _out, _back, cancellation, _graph);
    }

    internal WorkAccess(TrafficParcel[] parcels, TrafficSettings settings, double[][] outward,
        double[][] homeward, CancellationToken cancellation = default, BoulevardGraph? graph = null,
        CongestionEstimate? congestion = null, bool feedback = false, Market? market = null,
        FractionalHiring? hiring = null)
    {
        _market = market;
        _graph = graph;
        Congestion = congestion;
        Parcels = parcels;
        _settings = settings.Snapshot();
        _out = outward;
        _back = homeward;
        int n = parcels.Length;
        double share = Math.Clamp(settings.EmployedResidentPercent, 0, 100) / 100;
        Workforce = parcels.Select(p => p.Workers(share)).ToArray();
        Jobs = parcels.Select(p => Math.Max(0, p.Jobs)).ToArray();
        if (parcels.Any(p => !p.Skills.Valid())) throw new ArgumentOutOfRangeException(nameof(parcels));
        UsesQualifications = parcels.Any(p => p.Skills != default);
        JobsFrom = parcels.Select(_ => new Catchment()).ToArray();
        WorkersFor = parcels.Select(_ => new Catchment()).ToArray();
        bool binds = false;
        for (int h = 0; h < n; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int j = 0; j < n; j++)
            {
                var cost = Cost(h, j);
                // Mean compatible openings per resident worker and compatible
                // workers per position, before competition for those positions.
                double compatible = UsesQualifications
                    ? 1 - (1 - parcels[h].Skills.QualifiedShare) * parcels[j].Skills.RequiredShare : 1;
                JobsFrom[h].Include(cost, Jobs[j] * compatible);
                WorkersFor[j].Include(cost, Workforce[h] * compatible);
                if (Workforce[h] > 0 && Jobs[j] > 0 && cost.Eligibility == WorkEligibility.OverBudget)
                    binds = true;
            }
        }
        _unrestricted = new Lazy<Employment>(() => Match(false, feedback ? default : cancellation));
        if (feedback)
        {
            var pay = market == null ? null : new Payroll(n);
            Limited = Match(true, cancellation, pay, hiring);
            if (market != null) (Economy, Shops) = market.Trade(Limited,pay!,cancellation);
            return;
        }
        bool exchangePossible = Unrestricted.Unmatched.Any(w => w > 0) && Unrestricted.Vacant.Any(v => v > 0);
        Limited = binds || exchangePossible ? Match(true, cancellation) : Unrestricted;
    }

    private Employment Match(bool limit, CancellationToken cancellation, Payroll? pay = null,
        FractionalHiring? hiring = null)
    {
        bool Eligible(int h, int j) => Cost(h, j).Eligibility switch
        {
            WorkEligibility.Feasible => true,
            WorkEligibility.OverBudget => !limit,
            _ => false
        };
        TrafficDemand.Allocation Allocate(double[] workers, double[] jobs) =>
            _market == null
                ? TrafficDemand.AllocateWorkers(workers,jobs,_out,_back,_settings,Eligible,cancellation,limit)
                : _market.Hire(this,workers,jobs,Eligible,limit,pay ??= new Payroll(Jobs.Length),cancellation,hiring);
        BandEmployment? bands = null;
        var allocation = UsesQualifications ? MatchBands(Allocate, cancellation, out bands) : Allocate(Workforce, Jobs);
        var outward = new double[Parcels.Length];
        var homeward = new double[Parcels.Length];
        var above = new double[Parcels.Length];
        for (int h = 0; h < Parcels.Length; h++)
        {
            foreach (var (j, workers) in allocation.ByOrigin[h])
            {
                var cost = Cost(h, j);
                outward[h] += workers * cost.Out;
                homeward[h] += workers * cost.Back;
                if (cost.Eligibility == WorkEligibility.OverBudget)
                    above[h] += workers;
            }
        }
        return new Employment(allocation.Assigned, allocation.Unmatched, allocation.Residual,
            allocation.Vacant, allocation.ByOrigin, outward, homeward, above, allocation.Recovered) { Bands = bands };
    }

    // Experimental eligibility table. Only qualified workers may fill required
    // posts. Both groups compete equally for general posts after that round.
    // Combine duplicate OD entries before pricing traffic or measuring turnover.
    private TrafficDemand.Allocation MatchBands(Func<double[],double[],TrafficDemand.Allocation> allocate,
        CancellationToken token, out BandEmployment bands)
    {
        int n = Parcels.Length;
        var qualified = new double[n];
        var required = new double[n];
        for (int i = 0; i < n; i++)
        {
            qualified[i] = Workforce[i] * Parcels[i].Skills.QualifiedShare;
            required[i] = Jobs[i] * Parcels[i].Skills.RequiredShare;
        }
        var first = allocate(qualified, required);
        var remaining = new double[n];
        var general = new double[n];
        for (int i = 0; i < n; i++)
        {
            remaining[i] = Math.Max(0, Workforce[i] - first.Assigned[i]);
            general[i] = Jobs[i] - required[i];
        }
        var all = allocate(remaining,general);
        var employed = new double[n];
        var filled = new double[n];
        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            double left = Math.Clamp(qualified[i] - first.Assigned[i], 0, remaining[i]);
            double share = remaining[i] > 0 ? left / remaining[i] : 0;
            employed[i] = first.Assigned[i] + share*all.Assigned[i];
            filled[i] = Math.Max(0, required[i] - first.Vacant[i]);
            all.Assigned[i] += first.Assigned[i];
            all.Vacant[i] += first.Vacant[i];
            // A qualified search stopped by the cap remains unresolved only
            // for workers still without a general job.
            double unresolved = Math.Min(all.Unmatched[i] * share, first.Residual[i]);
            all.Unmatched[i] -= unresolved;
            all.Residual[i] += unresolved;
            if (first.ByOrigin[i].Length == 0) continue;
            var combined = all.ByOrigin[i].ToDictionary(p => p.Destination, p => p.Workers);
            foreach (var (j,w) in first.ByOrigin[i])
            {
                combined[j] = combined.GetValueOrDefault(j) + w;
            }
            all.ByOrigin[i] = combined.OrderByDescending(p => p.Value).Select(p => (p.Key,p.Value)).ToArray();
        }
        bands = new(employed, filled);
        return all with { Recovered = first.Recovered + all.Recovered };
    }

    // A worker who can take an open job may free their current position for an
    // unmatched neighbour. Only original matches are exchangeable. No chain search.
    internal static double Exchange(Dictionary<(int Origin, int Destination), double> trips,
        double[] waiting, double[] vacancies, Func<int,int,bool> allowed, Func<int,int,double> cost,
        CancellationToken cancellation)
    {
        const double tiny = 1e-8;
        if (!waiting.Any(w => w > tiny) || !vacancies.Any(v => v > tiny)) return 0;
        int n = waiting.Length;
        var donors = new List<int>?[vacancies.Length];
        foreach (var (pair, amount) in trips)
            if (amount > tiny && vacancies[pair.Destination] <= tiny)
                (donors[pair.Destination] ??= new()).Add(pair.Origin);

        // A vacancy only shrinks. Each donor's ordered list and each job's list
        // of donors is traversed at most once across all unmatched homes.
        var nextDonor = new int[vacancies.Length];
        var alternatives = new Queue<int>?[n];
        var open = Enumerable.Range(0, vacancies.Length).Where(j => vacancies[j] > tiny).ToArray();
        double recovered = 0;
        for (int h = 0; h < n; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            // Leave any direct matches stopped by the iteration cap in the residual.
            if (waiting[h] <= 1e-4 || open.Any(k => allowed(h, k))) continue;
            var targets = Enumerable.Range(0, vacancies.Length).Where(j => donors[j] != null && allowed(h, j))
                .OrderBy(j => cost(h,j));
            foreach (int j in targets)
            {
                var candidates = donors[j]!;
                while (nextDonor[j] < candidates.Count && waiting[h] > tiny)
                {
                    int d = candidates[nextDonor[j]];
                    var options = alternatives[d] ??= new Queue<int>(
                        open.Where(k => allowed(d, k)).OrderBy(k => cost(d,k)));
                    while (options.Count > 0 && vacancies[options.Peek()] <= tiny) options.Dequeue();
                    if (options.Count == 0 || trips[(d,j)] <= tiny)
                    {
                        nextDonor[j]++;
                        continue;
                    }
                    int k = options.Peek();
                    double moved = Math.Min(waiting[h], Math.Min(vacancies[k], trips[(d,j)]));
                    trips[(d,j)] -= moved;
                    trips[(d,k)] = trips.GetValueOrDefault((d,k)) + moved;
                    trips[(h,j)] = trips.GetValueOrDefault((h,j)) + moved;
                    waiting[h] -= moved;
                    vacancies[k] -= moved;
                    recovered += moved;
                }
                if (waiting[h] <= tiny) break;
            }
        }
        return recovered;
    }
}
