using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

public enum WorkEligibility { Feasible, OverBudget, Unreachable, Uncertain, NotMeasured }

/// <summary>Expected door-to-door costs in seconds for one home and workplace.</summary>
public readonly partial record struct Commute(double Out, double Back, bool Uncertain = false)
{
    public const double Budget = P.Employment.Budget;
    public double Total => Out + Back;
    // GP-137 can remove the hiring limit only in the test assembly.
    // Keep reports, departure screening and the end-of-turn rules on Budget.
    static partial void StudyLimit(ref double seconds,bool split);
    internal static double HiringLimit => Limit(false);
    internal static double RouteSplitLimit => Limit(true);
    private static double Limit(bool split)
    {
        double seconds=Budget;
        StudyLimit(ref seconds,split);
        return seconds;
    }
    public WorkEligibility Eligibility => Classify(Budget);
    internal WorkEligibility HiringEligibility => Classify(HiringLimit);
    internal bool CanHire(bool limit) => HiringEligibility switch
    {
        WorkEligibility.Feasible => true,
        WorkEligibility.OverBudget => !limit,
        _ => false
    };
    private WorkEligibility Classify(double limit) =>
        double.IsPositiveInfinity(Out) || double.IsPositiveInfinity(Back) ? WorkEligibility.Unreachable :
        double.IsNaN(Out) || double.IsNaN(Back) ? WorkEligibility.NotMeasured :
        Uncertain || Out < 0 || Back < 0 ? WorkEligibility.Uncertain :
        Total > limit ? WorkEligibility.OverBudget : WorkEligibility.Feasible;
}

public sealed class Catchment
{
    [JsonInclude]
    public double InRange { get; private set; }
    [JsonInclude]
    public double LastFiveMinutes { get; private set; }
    [JsonInclude]
    public double OverBudget { get; private set; }
    [JsonInclude]
    public double Unreachable { get; private set; }
    [JsonInclude]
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

internal readonly record struct CommuteDelay(int Home, int Job, double Workers, double ExtraSeconds)
{
    public double WorkerSeconds => Workers * ExtraSeconds;
}

public sealed record Employment(double[] Assigned, double[] Unmatched, double[] Residual, double[] Vacant,
    (int Destination, double Workers)[][] Workplaces, double[] OutSeconds, double[] BackSeconds, double[] AboveBudget,
    double Recovered)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double[]? BelowReservation { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CorridorReport? Corridors { get; init; }
    public BandEmployment? Bands { get; init; }
    public SkillEmployment[]? BySkill { get; init; }
    public double MeanSeconds(int home) => Assigned[home] > 0
        ? (OutSeconds[home] + BackSeconds[home]) / Assigned[home] : double.NaN;

    public double WorkersAt(int home, int job)
    {
        foreach (var (destination, workers) in Workplaces[home])
            if (destination == job) return workers;
        return 0;
    }
}

internal sealed record SavedAssignment(Employment Limited, Catchment[] JobsFrom, Catchment[] WorkersFor)
{
    internal static SavedAssignment From(WorkAccess access) =>
        new(access.Limited, access.JobsFrom, access.WorkersFor);
}

/// <summary>Read-only planning comparison. Neither assignment creates a vehicle or changes a template.</summary>
public sealed partial class WorkAccess
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void TierBalance(int level,double[,] pending,double[,] hired,ReservationWages.Pool pool);

    private readonly TravelTable _out, _back;
    private readonly TrafficSettings _settings;
    internal TravelTable Outward => _out;
    internal TravelTable Homeward => _back;
    internal TrafficSettings Settings => _settings;
    private readonly BoulevardGraph? _graph;
    internal BoulevardGraph Network => _graph ?? throw new InvalidOperationException("Missing planning network.");
    public CongestionEstimate? Congestion { get; }

    public TrafficParcel[] Parcels { get; }
    public double[] Workforce { get; }
    public double[] Jobs { get; }
    public Catchment[] JobsFrom { get; }
    public Catchment[] WorkersFor { get; }
    private readonly Lazy<Employment> _unrestricted;
    public Employment Unrestricted => _unrestricted.Value;
    public Employment Limited { get; private set; } = null!;
    public BlockEconomy[]? Economy { get; private set; }
    internal RetailPlan? Shops { get; private set; }
    internal SectorPay[]? WorkplacePay { get; private set; }
    internal double RetailRate => _market?.ServiceRate ?? Market.LegacyVisits;
    internal bool ShoppingFeedback => _market?.Roads!=null;
    internal bool BusinessDynamics => _market?.BusinessDynamics==true;
    private readonly Market? _market;
    internal ChoiceLedger? Choices { get; private set; }
    internal BehaviourSample? Sample => _market?.Sample;
    internal void ReleaseSample()
    {
        if (_market==null) return;
        _market.Sample?.Dispose();
        _market.Sample=null;
    }
    private readonly RetailReach?[]? _savedReach;
    private readonly TravelTable? _savedShopTimes;
    internal double ShopTime(int h,int j) => _market?.ShopTime(h,j) ?? _savedShopTimes?[h][j] ?? double.NaN;
    public RetailReach? ShoppingAccess(int home) =>
        _market != null && Shops != null ? _market.Reach(home,Shops) : _savedReach?[home];

    // Historical views use the original matches, including unassigned opportunities.
    // No rerouting, matching or stock changes while reading a report.
    internal WorkAccess(SavedAssignment saved, TrafficParcel[] sites, TrafficSettings settings,
        BoulevardGraph graph, TravelTable outward, TravelTable homeward, CongestionEstimate? congestion = null,
        BlockEconomy[]? economy = null, RetailPlan? shops = null, RetailReach?[]? reach = null,
        TravelTable? shopping = null)
    {
        int n = sites.Length;
        if (saved.Limited.Assigned.Length != n || saved.JobsFrom.Length != n || saved.WorkersFor.Length != n ||
            saved.Limited.Workplaces.Length != n || saved.Limited.Workplaces.Any(row =>
                row.Any(pair => (uint)pair.Destination >= n)))
            throw new InvalidDataException("Archived employment does not match the map.");
        Parcels = sites;
        _settings = settings;
        _graph = graph;
        _out = outward;
        _back = homeward;
        Workforce = sites.Select(p => p.Workers(Math.Clamp(settings.EmployedResidentPercent, 0, 100) / 100)).ToArray();
        Jobs = sites.Select(p => Math.Max(0, p.Jobs)).ToArray();
        _five = sites.Any(p => p.Qualifications != null);
        UsesQualifications = _five || sites.Any(p => p.Skills != default);
        JobsFrom = saved.JobsFrom;
        WorkersFor = saved.WorkersFor;
        Limited = saved.Limited;
        _unrestricted = new Lazy<Employment>(() => Match(false, default));
        Congestion = congestion;
        Economy = economy;
        Shops = shops;
        _savedReach = reach;
        _savedShopTimes = shopping;
    }

    public bool UsesQualifications { get; }
    private readonly bool _five;

    public double Compatibility(int h, int j) => _five
        ? Parcels[h].Qualifications!.Compatible(Parcels[j].Qualifications!)
        : UsesQualifications ? 1 - (1-Parcels[h].Skills.QualifiedShare)*Parcels[j].Skills.RequiredShare : 1;

    public Commute Cost(int home, int job) => new(_out[home][job], _back[home][job]);

    // Frozen during a single hire or wage sweep. Read both directions once
    // per home even when multiple slots, net pay and bids use the same site.
    internal Func<int,int,Commute> CostReader() => CostReader(_out,_back);

    internal static Func<int,int,Commute> CostReader(TravelTable amTable,TravelTable pmTable)
    {
        var outward=amTable.RowReader();
        var homeward=pmTable.RowReader();
        int home=-1;
        double[] am=[],pm=[];
        return (h,j)=>{
            if (home!=h)
            {
                am=outward(h);
                pm=homeward(h);
                home=h;
            }
            return new(am[j],pm[j]);
        };
    }

    // Hold the match fixed so changing workplaces doesn't count as queue delay.
    // Employment already combines qualifications and sectors into one row per pair.
    internal CommuteDelay[] TopDelays(WorkAccess free, int selected, bool origins)
    {
        IEnumerable<CommuteDelay> Connections()
        {
            double Extra(int h, int j) => Cost(h,j).Total - free.Cost(h,j).Total;
            if (origins)
            {
                for (int h = 0; h < Parcels.Length; h++)
                {
                    double workers = Limited.WorkersAt(h, selected);
                    if (h != selected && workers > 0)
                        yield return new(h, selected, workers, Extra(h, selected));
                }
            }
            else
            {
                foreach (var (j, workers) in Limited.Workplaces[selected])
                    if (j != selected && workers > 0)
                        yield return new(selected, j, workers, Extra(selected, j));
            }
        }

        return Connections().Where(d => d.ExtraSeconds > 0 && double.IsFinite(d.WorkerSeconds))
            .OrderByDescending(d => d.WorkerSeconds).ThenBy(d => origins ? d.Home : d.Job)
            .Take(3).ToArray();
    }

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
        var outward=TravelTable.Create(count);
        var homeward=outward.Transpose();
        var distance=new double[graph.Nodes.Length];
        var queue=new PriorityQueue<int,double>();
        for (int h=0;h<count;h++)
        {
            cancellation.ThrowIfCancellationRequested();
            var from=graph.Route(h,false,distance,queue);
            for (int j=0;j<count;j++) outward[h][j]=graph.TimeTo(from,j);
        }
        return Evaluate(parcels, settings, outward, homeward, cancellation, graph);
    }

    internal static WorkAccess Evaluate(TrafficParcel[] parcels, TrafficSettings settings, TravelTable outward,
        TravelTable homeward, CancellationToken cancellation = default, BoulevardGraph? graph = null,
        CongestionEstimate? congestion = null, bool feedback = false, Market? market = null,
        FractionalHiring? hiring = null, WorkNetwork? network = null,TurnWorkspace? workspace=null)
    {
        var plan=new WorkAccess(parcels,settings,outward,homeward,graph,congestion,market,
            cancellation,feedback,workspace);
        plan.RunStages(feedback,cancellation,hiring,network,workspace);
        return plan;
    }

    private WorkAccess(TrafficParcel[] parcels,TrafficSettings settings,TravelTable outward,
        TravelTable homeward,BoulevardGraph? graph,CongestionEstimate? congestion,Market? market,
        CancellationToken cancellation,bool feedback,TurnWorkspace? workspace)
    {
        _market = market;
        _graph = graph;
        Congestion = congestion;
        Parcels = parcels;
        _settings = settings.Snapshot();
        _out = outward;
        _back = homeward;
        double share = Math.Clamp(settings.EmployedResidentPercent, 0, 100) / 100;
        Workforce = workspace?.Workforce ?? parcels.Select(p => p.Workers(share)).ToArray();
        Jobs = workspace?.Jobs ?? parcels.Select(p => Math.Max(0, p.Jobs)).ToArray();
        if (parcels.Any(p => !p.Skills.Valid())) throw new ArgumentOutOfRangeException(nameof(parcels));
        _five = parcels.Any(p => p.Qualifications != null);
        if (_five && parcels.Any(p => p.Qualifications is not { } q || !q.Workers.Valid() ||
            !q.Required.Valid() || Math.Abs(q.Workers.Total-1)>1e-10 || Math.Abs(q.Required.Total-1)>1e-10))
            throw new ArgumentException("Expected normalized skills on every planning site.");
        UsesQualifications = _five || parcels.Any(p => p.Skills != default);
        _unrestricted = new Lazy<Employment>(() => Match(false, feedback ? default : cancellation));
        JobsFrom = parcels.Select(_ => new Catchment()).ToArray();
        WorkersFor = parcels.Select(_ => new Catchment()).ToArray();
    }

    // Optional benchmark checkpoint before pricing trade. Omitted from player builds.
    static partial void AuditClearing(WorkAccess current,CancellationToken token);
    private void RunStages(bool feedback,CancellationToken token,FractionalHiring? hiring,
        WorkNetwork? network,TurnWorkspace? workspace)
    {
        if (feedback)
        {
            if (_market==null)
            {
                using var stage=SimulationProfile.Stage("employment matching");
                Limited=Match(true,token,null,hiring,network,workspace);
            }
            else
            {
                var candidates=_five && hiring!=null && _market.Reservations!=null
                    ? new EmploymentCandidates(_out,_back,workspace?.Access,token,hiring.Corridors!=null) : null;
                var (jobs,pay)=LabourMarket.Clear(Parcels.Length,_five,hiring,
                    ledger=>Match(true,token,ledger,hiring,network,workspace,candidates),token);
                Limited=jobs;
                Choices=pay.Choices;
                WorkplacePay=pay.Workplace;
                AuditClearing(this,token);
                using var trade=SimulationProfile.Stage("trade and shopping");
                (Economy,Shops)=_market.Trade(jobs,pay,token,workspace?.Access);
            }
        }
        bool binds=TurnAccessibility.MeasureCatchments(this,token);
        if (feedback) return;
        bool exchangePossible = Unrestricted.Unmatched.Any(w => w > 0) && Unrestricted.Vacant.Any(v => v > 0);
        Limited = binds || exchangePossible ? Match(true, token) : Unrestricted;
    }

    // A cold market reads only workplace totals by qualification from the
    // neutral opening. On subsequent turns, last turn's economy supplies them.
    // The full free-flow comparison remains available to maps and archives.
    internal sealed record MarketOpening(TravelTable Out,TravelTable Back,SkillEmployment[]? Skills);
    internal MarketOpening? OpenMarket(TravelTable outward,TravelTable homeward,BlockStock[] stocks,
        CancellationToken token,TurnWorkspace? workspace=null)
    {
        if (!_five) return null;
        if (!Market.Cold(stocks)) return new(outward,homeward,null);
        using var offers=new NeutralOffers(outward,homeward,Jobs,true,TrafficDemand.WorkTau(_settings));
        bool Eligible(int h,int j) => new Commute(outward[h][j],homeward[h][j]).CanHire(true);
        TrafficDemand.Allocation Allocate(int level,double[] workers,double[] jobs) =>
            TrafficDemand.AllocateWorkers(workers,jobs,outward,_settings,Eligible,token,true,offers,
                deferSort:true,scratch:workspace?.Proposals);
        MatchLevels(Allocate,null,token,out var skills,null,null,totalsOnly:true,workspace:workspace);
        return new(outward,homeward,skills);
    }

    private Employment Match(bool limit, CancellationToken cancellation, Payroll? pay = null,
        FractionalHiring? hiring = null, WorkNetwork? network = null,TurnWorkspace? workspace=null,
        EmploymentCandidates? candidates=null)
    {
        bool Eligible(int h, int j) => Cost(h,j).CanHire(limit);
        using var offers=_market==null && _five
            ? new NeutralOffers(_out,_back,Jobs,limit,TrafficDemand.WorkTau(_settings))
            : null;
        if (_market!=null) pay ??= new Payroll(Jobs.Length);
        TrafficDemand.Allocation Allocate(int level, double[] workers, double[] jobs) =>
            _market == null
                ? TrafficDemand.AllocateWorkers(workers,jobs,_out,_settings,Eligible,cancellation,limit,offers,deferSort:_five,scratch:workspace?.Proposals)
                : _market.Hire(this,workers,jobs,limit,pay!,cancellation,hiring,network,level,workspace,candidates);
        BandEmployment? bands = null;
        SkillEmployment[]? skills = null;
        var allocation = _five ? MatchLevels(Allocate,pay,cancellation,out skills,limit ? Sample : null,hiring!=null ? _market?.Reservations : null,workspace:workspace) :
            UsesQualifications ? MatchBands((w,j)=>Allocate(-1,w,j), cancellation, out bands) :
            Allocate(-1,Workforce,Jobs);
        // Corridor clearing preserves route shares and the observed costs.
        if (hiring?.Clearing!=true) network?.Finish(this,cancellation);
        var outward = new double[Parcels.Length];
        var homeward = new double[Parcels.Length];
        var above = new double[Parcels.Length];
        var readOut=_out.RowReader();
        var readBack=_back.RowReader();
        for (int h = 0; h < Parcels.Length; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (allocation.ByOrigin[h].Length==0) continue;
            var am=readOut(h);
            var pm=readBack(h);
            foreach (var (j, workers) in allocation.ByOrigin[h])
            {
                var cost = new Commute(am[j],pm[j]);
                outward[h] += workers * cost.Out;
                homeward[h] += workers * cost.Back;
                if (cost.Eligibility == WorkEligibility.OverBudget)
                    above[h] += workers;
            }
        }
        return new Employment(allocation.Assigned, allocation.Unmatched, allocation.Residual,
            allocation.Vacant, allocation.ByOrigin, outward, homeward, above, allocation.Recovered)
            { Bands = bands, BySkill = skills, BelowReservation = pay?.Applicants is { } pool
                ? allocation.Unmatched.Select((w,h)=>Math.Min(w,pool.Outside(h))).ToArray() : null };
    }

    // Highest minimum first. Split hires pro rata within each willing
    // applicant pool, retaining the original split for uniform preferences.
    private TrafficDemand.Allocation MatchLevels(Func<int,double[],double[],TrafficDemand.Allocation> allocate,
        Payroll? pay, CancellationToken token, out SkillEmployment[] skills, BehaviourSample? sample,ReservationWages? reference,
        bool totalsOnly=false,TurnWorkspace? workspace=null)
    {
        int n = Parcels.Length;
        var scratch=workspace?.BeginMatching() ?? new TurnWorkspace.TierScratch(n);
        var hired=scratch.Hired;
        var wages=scratch.Wages;
        var filled=scratch.Filled;
        var pending=scratch.Pending;
        var available=workspace?.Available ?? Workforce.Select((w,i)=>w*(Parcels[i].Parking?.WorkerShare ?? 1)).ToArray();
        var pool=reference!=null
            ? new ReservationWages.Pool(reference,Parcels,available,hired) : null;
        if (pay!=null) pay.Applicants=pool;
        var supply = scratch.Supply;
        var dynamicPositions = workspace==null ? new double[n] : null;
        var assigned = new double[n];
        var vacant = new double[n];
        var unmatched = new double[n];
        var unresolved = new double[n];
        var flows = new (int Destination,double Workers)[n][];
        var sums = scratch.Sums;
        var active = scratch.Active;
        double recovered = 0;
        skills = new SkillEmployment[n];
        sample?.Reset();
        Span<double> shares = stackalloc double[Levels.Count];
        for (int q=Levels.Count-1; q>=0; q--)
        {
            token.ThrowIfCancellationRequested();
            var positions=workspace?.Positions[q] ?? dynamicPositions!;
            for (int i=0; i<n; i++)
            {
                var plan = Parcels[i].Qualifications!;
                if (workspace==null) positions[i] = Jobs[i]*plan.Required[q];
                supply[i] = 0;
                for (int t=q; t<Levels.Count; t++)
                    supply[i] += Math.Max(0,available[i]*plan.Workers[t]-hired[i,t]);
            }
            if (!positions.Any(x => x>0)) continue;
            var a = allocate(q,supply,positions);
            recovered += a.Recovered;
            for (int i=0; i<n; i++)
            {
                token.ThrowIfCancellationRequested();
                assigned[i] += a.Assigned[i];
                vacant[i] += a.Vacant[i];
                filled[i,q] = Math.Max(0,positions[i]-a.Vacant[i]);
                if (supply[i]<=0) continue;
                shares.Clear();
                for (int t=q; t<Levels.Count; t++)
                {
                    double left = Math.Max(0,available[i]*Parcels[i].Qualifications!.Workers[t]-hired[i,t]);
                    double share = left/supply[i];
                    double taken=pool?.Taken[i,t] ?? a.Assigned[i]*share;
                    shares[t] = pool==null ? share : a.Assigned[i]>0 ? taken/a.Assigned[i] : 0;
                    hired[i,t] += taken;
                    wages[i,t] += pool?.Earnings[i,t] ?? (pay?.TierWages[i] ?? 0)*share;
                    // A worker unresolved at a higher level may take a lower job.
                    double open=Math.Max(0,(pool?.Supply[i,t] ?? left)-taken);
                    double residual=pool==null ? a.Residual[i]*share :
                        Math.Min(open,a.Residual[i]*open/Math.Max(1e-12,a.Residual[i]+a.Unmatched[i]));
                    pending[i,t] = Math.Min(Math.Max(0,left-taken),Math.Max(pending[i,t],residual));
                }
                if (totalsOnly || a.ByOrigin[i].Length == 0) continue;
                if (_market==null && flows[i]==null) AssignmentRows.Sort(a.ByOrigin[i]);
                if (pool==null) pay?.Choices?.Record(i,q,shares);
                sample?.Record(i,q,a.ByOrigin[i],Levels.From(shares));
                if (flows[i] == null) { flows[i] = a.ByOrigin[i]; continue; }
                void Add((int Destination,double Workers)[] row)
                {
                    foreach (var (j,w) in row)
                    {
                        if (sums[j]==0) active.Add(j);
                        sums[j] += w;
                    }
                }
                Add(flows[i]);
                // A neutral row contains each site once. Only newly appearing
                // sites affect insertion order. Sort the entire original row
                // if any appear to preserve ties and later sum order.
                if (_market==null)
                    foreach (var (j,_) in a.ByOrigin[i])
                        if (sums[j]==0) { AssignmentRows.Sort(a.ByOrigin[i]); break; }
                Add(a.ByOrigin[i]);
                // Behaviour sampling retains individual tier rows. Only
                // reuse a previous total when no sample can still reference it.
                var merged = sample==null && flows[i].Length==active.Count
                    ? flows[i] : new (int,double)[active.Count];
                for (int k=0; k<active.Count; k++)
                {
                    int j = active[k];
                    merged[k] = (j,sums[j]);
                    sums[j] = 0;
                }
                active.Clear();
                flows[i] = merged;
            }
            if (pool!=null) TierBalance(q,pending,hired,pool);
        }
        static Levels Row(double[,] values,int i) => new(values[i,0],values[i,1],values[i,2],values[i,3],values[i,4]);
        for (int i=0; i<n; i++)
        {
            var p = Parcels[i].Qualifications!;
            flows[i] ??= [];
            var s = skills[i] = new(p.Workers*Workforce[i],Row(hired,i),p.Required*Jobs[i],Row(filled,i),Row(wages,i));
            unresolved[i] = Row(pending,i).Total;
            unmatched[i] = Math.Max(0,Workforce[i]-assigned[i]-unresolved[i]);
            if (Math.Abs(s.Employed.Total-assigned[i])>1e-7 || Math.Abs(s.Filled.Total+vacant[i]-Jobs[i])>1e-7)
                throw new InvalidOperationException("Qualification totals do not balance.");
        }
        return new(assigned,unmatched,unresolved,vacant,flows,recovered);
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
    internal static double Exchange(AssignmentRows trips,
        double[] waiting, double[] vacancies, Func<int,int,bool> allowed, Func<int,int,double> cost,
        CancellationToken cancellation,PayBids? bids=null,NeutralOffers? offers=null,
        EmploymentCandidates? index=null)
    {
        const double tiny = 1e-8;
        if (!waiting.Any(w => w > 1e-4) || !vacancies.Any(v => v > tiny)) return 0;
        int n = waiting.Length;
        var possible=bids==null ? offers?.CanReachVacancies(vacancies,tiny) : null;
        if (possible!=null)
        {
            // A home able to take an original opening is excluded from
            // repair even if another transfer later consumes that vacancy.
            bool needsSwap=false;
            for (int h=0;h<n;h++)
                if (waiting[h]>1e-4 && !possible[h]) { needsSwap=true; break; }
            if (!needsSwap) return 0;
            allowed=offers!.Eligible;
        }
        // Delay indexing the accepted offers until at least one waiting
        // home has no direct alternative. A pay-limited home must still
        // test its current bookings, which can change during an exchange.
        List<int>?[]? donors=null;

        // A vacancy only shrinks. Each donor's ordered list and each job's list
        // of donors is traversed at most once across all unmatched homes.
        var nextDonor = new int[vacancies.Length];
        var alternatives = new Queue<int>?[n];
        var open = Enumerable.Range(0, vacancies.Length).Where(j => vacancies[j] > tiny).ToArray();
        var targets=new List<(double Cost,int Slot)>();
        index?.Open(vacancies,tiny);
        int vacanciesLeft=open.Length;
        double recovered = 0;
        for (int h = 0; h < n; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            // Leave any direct matches stopped by the iteration cap in the residual.
            bool CanTake(int k) => allowed(h,k) && (bids==null || bids.Room(h,k)>tiny);
            if (waiting[h] <= 1e-4) continue;
            bool HasDirectOffer()
            {
                var scan=new EmploymentCandidates.Scan(index,h,open,open.Length);
                while (scan.Next(out int k))
                    if (CanTake(k)) return true;
                return false;
            }
            if (possible?[h] ?? HasDirectOffer()) continue;
            if (donors==null)
            {
                donors=new List<int>?[vacancies.Length];
                trips.CollectDonors(donors,vacancies,tiny,possible,bids);
            }
            // Rank once from the same frozen choices. A slot ID resolves
            // equal costs in the order of the original stable enumeration.
            targets.Clear();
            for (int j=0;j<vacancies.Length;j++)
                if (donors[j] is {} list && nextDonor[j]<list.Count && CanTake(j))
                    targets.Add((cost(h,j),j));
            targets.Sort();
            foreach (var (_,j) in targets)
            {
                var candidates = donors[j]!;
                while (nextDonor[j] < candidates.Count && waiting[h] > tiny)
                {
                    int d = candidates[nextDonor[j]];
                    var options = alternatives[d] ??= new Queue<int>(
                        open.Where(k => allowed(d, k)).OrderBy(k => cost(d,k)));
                    while (options.Count > 0 && vacancies[options.Peek()] <= tiny) options.Dequeue();
                    double available=options.Count==0 ? 0 : trips.Get(d,j);
                    if (available<=tiny)
                    {
                        nextDonor[j]++;
                        continue;
                    }
                    int k = options.Peek();
                    double moved = Math.Min(waiting[h], Math.Min(vacancies[k], available));
                    if (bids!=null)
                    {
                        double room=bids.Room(h,j);
                        if (room<=tiny) break;
                        double swap=bids.Room(d,k,j);
                        if (swap<=tiny)
                        {
                            nextDonor[j]++;
                            continue;
                        }
                        moved=Math.Min(moved,Math.Min(room,swap));
                        bids.Book(d,j,-moved);
                        bids.Book(d,k,moved);
                        bids.Book(h,j,moved);
                    }
                    trips.Adjust(d,j,-moved);
                    trips.Adjust(d,k,moved);
                    trips.Adjust(h,j,moved);
                    waiting[h] -= moved;
                    vacancies[k] -= moved;
                    recovered += moved;
                    if (vacancies[k]<=tiny && --vacanciesLeft==0) return recovered;
                }
                if (waiting[h] <= tiny) break;
            }
        }
        return recovered;
    }
}
