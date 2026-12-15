using System.Text.Json.Serialization;

namespace Megablock;

public readonly record struct QualificationMix(double QualifiedShare, double RequiredShare,
    Levels? WorkerWeights = null, Levels? JobWeights = null)
{
    [JsonIgnore] public bool Binary => QualifiedShare > 0 || RequiredShare > 0;
    public bool Valid() => QualifiedShare is >= 0 and <= 1 && RequiredShare is >= 0 and <= 1 &&
        (WorkerWeights?.Valid() ?? true) && (JobWeights?.Valid() ?? true) &&
        (!Binary || (WorkerWeights == null && JobWeights == null));
}

public readonly record struct JobSites(double Office, double Commercial, double Industrial, double Services, double Other)
{
    [JsonIgnore] public double Total => Office + Commercial + Industrial + Services + Other;

    public static JobSites From(TemplateStats stats) => new(stats.OfficeJobs, stats.CommercialJobs,
        stats.IndustrialJobs, stats.ServicesJobs, Math.Max(0, stats.Jobs -
            (stats.OfficeJobs + stats.CommercialJobs + stats.IndustrialJobs + stats.ServicesJobs)));

    public JobSites Scale(double share) => new(Office * share, Commercial * share, Industrial * share,
        Services * share, Other * share);

    public static JobSites operator +(JobSites a,JobSites b) => new(a.Office+b.Office,a.Commercial+b.Commercial,
        a.Industrial+b.Industrial,a.Services+b.Services,a.Other+b.Other);

    public static JobSites operator -(JobSites a,JobSites b) => a+b.Scale(-1);

    public JobSites Within(JobSites cap) => new(Math.Clamp(Office,0,cap.Office),
        Math.Clamp(Commercial,0,cap.Commercial), Math.Clamp(Industrial,0,cap.Industrial),
        Math.Clamp(Services,0,cap.Services), Math.Clamp(Other,0,cap.Other));
}

public sealed record BlockEmployment(int Year, double Workers, double Employed, double Unmatched,
    double Unresolved, double Positions, double Filled, double? MeanSeconds,
    double QualifiedEmployed = 0, double RequiredFilled = 0, WorkerDeparture Departures = default,
    BlockEconomy? Economy = null, CensusReport? Census = null,BlockGrowth? Growth = null);

/// <summary>Local fractions of the shared design permitted at full build-out.</summary>
public sealed record PlacementDensity
{
    public double Housing { get; }
    public double Employment { get; }

    public PlacementDensity(double housing, double employment)
    {
        if (housing is not (>=0 and <=1)) throw new ArgumentOutOfRangeException(nameof(housing));
        if (employment is not (>=0 and <=1)) throw new ArgumentOutOfRangeException(nameof(employment));
        Housing=housing;
        Employment=employment;
    }

    internal TemplateStats ScaleHousing(TemplateStats design) => design with
    {
        PopulationCapacity=design.PopulationCapacity*Housing,
        Dwellings=design.Dwellings*Housing,
        DwellingsBySize=design.DwellingsBySize?.Scale(Housing),
        UsableFloorBySize=design.UsableFloorBySize?.Scale(Housing)
    };
}

/// <summary>For designs with dwellings the two legacy resident-capacity
/// fields encode the built fraction of the template for format 2 saves.
/// They never limit headcount. Unmeasured geometry retains its old scale.</summary>
public sealed record BlockStock(Guid Id, int SeedYear, double ZonedResidents, double? ZonedHomes, JobSites ZonedJobs,
    double BuiltResidents, double Residents, JobSites BuiltJobs, JobSites ActiveJobs, BlockEmployment? Last = null,
    QualificationMix Skills = default, LocalLabour? Labour = null, PopulationProfile? Population = null,
    HomeMix? ZonedBySize = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PlacementDensity? Density { get; init; }
    [JsonIgnore] internal double HousingDensity => Density?.Housing ?? 1;
    [JsonIgnore] internal double EmploymentDensity => Density?.Employment ?? 1;

    // As in Completion, average the uses equally. Include even a fully capped
    // use if it exists in the original template.
    public (double Built,double Allowed) DevelopmentBands(TemplateStats design)
    {
        bool homes=design.Dwellings>0 || design.PopulationCapacity>0;
        bool jobs=design.Jobs>0;
        int uses=(homes ? 1 : 0)+(jobs ? 1 : 0);
        if (uses==0) return (1,1);
        double h=homes ? HousingDensity : 0, j=jobs ? EmploymentDensity : 0;
        double builtHomes=ZonedResidents>0 ? BuiltResidents/ZonedResidents : 0;
        double builtJobs=ZonedJobs.Total>0 ? BuiltJobs.Total/ZonedJobs.Total : 0;
        double allowed=(h+j)/uses;
        return (Math.Clamp((h*builtHomes+j*builtJobs)/uses,0,allowed),allowed);
    }

    // Surplus at the last close, measured in resident capacity like BuiltResidents.
    // Older saves have no observation and get the full grace period.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double PendingRemovalCapacity { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public HomeDivision Division { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BusinessWait BusinessWait { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public RetirementWait RetirementWait { get; init; }
    // Advance only on commit. Older cities start at the age-only rates.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public SharingResponse Sharing { get; init; }
    // Legacy headcount overflow for geometry with no dwelling inventory.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Crowding { get; init; }

    [JsonIgnore] public double? BuiltHomes => BuiltResidents>0 ? ZonedHomes * (BuiltResidents / ZonedResidents)+Division.Count : 0;
    [JsonIgnore] public double? PotentialHomes => ZonedHomes+Division.Count;
    [JsonIgnore] internal HomeMix? EffectiveDesign => ZonedBySize+Division.Change;
    // The converted floor is already built. Only the original design scales
    // with additional construction.
    internal HomeMix? FloorAt(HomeMix? floor,double share) =>
        floor is { } area ? Division.Floor(area.Scale(share*HousingDensity)) : null;
    [JsonIgnore] internal HouseholdMix? Households => Residents>0 && (Population ?? PopulationStructure.Seed(SeedYear)) is { } p
        ? Mix(p,Residents) : null;
    private HouseholdMix Mix(PopulationProfile p,double residents) =>
        HouseholdMix.Estimate(p,residents).WithResponse(p,Sharing);
    [JsonIgnore] public HouseholdCounts Counts
    {
        get
        {
            if (Residents<=0) return default;
            var profile=Population ?? PopulationStructure.Seed(SeedYear);
            return HouseholdCounts.Count(Residents,profile==null ? null : Mix(profile,Residents),BuiltHomes,
                profile,Last?.Census?.Rents);
        }
    }
    [JsonIgnore] public double? OccupiedHomes => Residents<=0 ? 0 :
        BuiltHomes is double n && Households is { } h ? Math.Min(n,h.Homes) : null;
    [JsonIgnore] public HomeMix? BuiltBySize => BuiltResidents>0
        ? ZonedBySize?.Scale(BuiltResidents/ZonedResidents)+Division.Change : new HomeMix();
    [JsonIgnore] public HomeMix? OccupiedBySize
    {
        get
        {
            if (Residents<=0) return new HomeMix();
            if (BuiltBySize is not { } units || Households is not { } h) return null;
            return HousingReport.Allocate(units,LocalFit.Match(HomeMix.Demand(h),units),Math.Min(units.Total,h.Homes));
        }
    }

    public bool TryCohorts(out AgeCohort[] cohorts)
    {
        long count = (long)Math.Round(Residents, MidpointRounding.AwayFromZero);
        if (Population==null) return PopulationStructure.TryForYear(SeedYear,count,out cohorts);
        cohorts = PopulationStructure.Summarize(Population,count);
        return true;
    }

    public static BlockStock Full(TemplateStats design, int year, PlacementDensity? density=null)
    {
        var jobs = JobSites.From(design).Scale(density?.Employment ?? 1);
        if (density!=null) design=density.ScaleHousing(design);
        double full=design.PopulationCapacity;
        if (design.Dwellings is >0 && PopulationStructure.Seed(year) is { } seed)
            full=design.Dwellings.Value*HouseholdMix.PeoplePerHome(seed);
        return new(Guid.NewGuid(),year,full,design.Dwellings,jobs,full,full,jobs,jobs,ZonedBySize:design.DwellingsBySize) { Density=density };
    }

    // Capacity increases do not construct buildings or manufacture occupants.
    public BlockStock Rezone(TemplateStats design)
    {
        var jobs = JobSites.From(design).Scale(EmploymentDensity);
        if (Density!=null) design=Density.ScaleHousing(design);
        var built = BuiltJobs.Within(jobs);
        if (design.Dwellings is >0 && ZonedHomes is >0 && ZonedResidents>0)
        {
            // Conversion of older designs can introduce a few float ulps.
            // Retain original opening stocks, including any shared homes.
            double units=design.Dwellings.Value;
            bool same=Math.Abs(units-ZonedHomes.Value)<=1e-6*units;
            double capacity=same ? ZonedResidents : ZonedResidents*(units/ZonedHomes.Value);
            double retained=Math.Min(capacity,BuiltResidents);
            double kept=BuiltResidents>0 && retained<BuiltResidents ? Residents*(retained/BuiltResidents) : Residents;
            return this with { ZonedResidents=capacity, ZonedHomes=units, ZonedBySize=design.DwellingsBySize,
                BuiltResidents=retained, Residents=kept, Crowding=0,
                Division=Division.Reconcile(design,same && SameMix(ZonedBySize,design.DwellingsBySize)),
                PendingRemovalCapacity=same && SameMix(ZonedBySize,design.DwellingsBySize) ? PendingRemovalCapacity : 0,
                RetirementWait=RetirementWait.Retain(Residents,kept), Sharing=kept>0 ? Sharing : default,
                ZonedJobs=jobs, BuiltJobs=built, ActiveJobs=ActiveJobs.Within(built),
                BusinessWait=jobs==ZonedJobs ? BusinessWait : default };
        }
        var housing = Math.Clamp(BuiltResidents, 0, design.PopulationCapacity);
        double residents=Math.Clamp(Residents,0,housing+(housing==BuiltResidents && housing>0 ? Crowding : 0));
        return this with { ZonedResidents = design.PopulationCapacity, ZonedHomes = design.Dwellings,
            Division=default, ZonedBySize = design.DwellingsBySize, ZonedJobs = jobs, BuiltResidents = housing,
            PendingRemovalCapacity = ZonedResidents == design.PopulationCapacity && ZonedHomes == design.Dwellings &&
                ZonedBySize == design.DwellingsBySize ? PendingRemovalCapacity : 0,
            Residents = residents, Crowding=Math.Max(0,residents-housing),
            RetirementWait = RetirementWait.Retain(Residents,residents),
            BuiltJobs = built, ActiveJobs = ActiveJobs.Within(built),
            BusinessWait = jobs==ZonedJobs ? BusinessWait : default,
            Population = housing>0 ? Population : null };
    }

    private static bool SameMix(HomeMix? a,HomeMix? b)
    {
        if (a is not { } x || b is not { } y) return a==b;
        double tolerance=1e-6*x.Total;
        return Math.Abs(x.Compact-y.Compact)+Math.Abs(x.Standard-y.Standard)+Math.Abs(x.Family-y.Family)<=tolerance;
    }

    public BlockStock SetShares(double housing, double occupied, double workplaces, double active)
    {
        foreach (var value in new[] { housing, occupied, workplaces, active })
            if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
        var jobs=ZonedJobs.Scale(workplaces);
        var positions=jobs.Scale(active);
        var changed=this with { BuiltJobs=jobs, ActiveJobs=positions,
            BusinessWait=BuiltJobs==jobs && ActiveJobs==positions ? BusinessWait : default };
        double built=ZonedResidents>0 && housing==BuiltResidents/ZonedResidents ? BuiltResidents : ZonedResidents*housing;
        if (built!=BuiltResidents)
            changed=changed with { Division=Division.AtShare(BuiltResidents>0 ? Math.Min(1,built/BuiltResidents) : 0) };
        double residents;
        if (ZonedHomes is >0 && (Population ?? PopulationStructure.Seed(SeedYear)) is { } p)
        {
            double targets=(ZonedHomes.Value*housing+changed.Division.Count)*occupied;
            double current=Mix(p,Residents).Homes;
            double old=Math.Min(current,BuiltHomes ?? 0);
            if (Math.Abs(targets-old)<1e-8 && built==BuiltResidents) return changed;
            // Additional units first let households that already share live
            // separately. An explicit reduction scales the incumbent mix.
            if (targets<=0) residents=0;
            else if (targets<old-1e-8) residents=Residents*(targets/current);
            else if (targets<=current+1e-8) residents=Residents;
            else
            {
                residents=Residents+(targets-current)*HouseholdMix.PeoplePerHome(PopulationStructure.Seed(p.Year) ?? p);
                // Combining two age profiles changes who can share. In the
                // placement editor solve for the requested occupied count.
                if ((Population!=null && Residents>0) || Sharing!=default)
                {
                    double Demand(double n) => Mix(p.AddResidents(Residents,n),n).Homes;
                    double lo=Residents,hi=residents;
                    for (int i=0;i<16 && Demand(hi)<targets;i++) hi*=2;
                    for (int i=0;i<48;i++)
                    {
                        double mid=(lo+hi)/2;
                        if (Demand(mid)<targets) lo=mid;
                        else hi=mid;
                    }
                    residents=hi;
                }
            }
        }
        else residents=occupied==1 && built>=BuiltResidents && Crowding>0 ? Math.Max(Residents,built) : built*occupied;
        return changed with { BuiltResidents=built, Residents=residents, Crowding=ZonedHomes.HasValue ? 0 : Math.Max(0,residents-built),
            RetirementWait=RetirementWait.Retain(Residents,residents), Sharing=residents>0 ? Sharing : default,
            PendingRemovalCapacity=built!=BuiltResidents ? 0 :
                Math.Min(PendingRemovalCapacity,DevelopmentPlan.ExcessCapacity(built,ZonedHomes is >0 ? built*occupied : residents)),
            Population=residents>0 ? Population?.AddResidents(Residents,residents) : null };
    }
}

public readonly record struct Displacement(double People, double Positions)
{
    public Displacement Removed(BlockStock before, BlockStock? after = null) =>
        new(People + Math.Max(0, before.Residents - (after?.Residents ?? 0)),
            Positions + Math.Max(0, before.ActiveJobs.Total - (after?.ActiveJobs.Total ?? 0)));
}

public sealed record TurnSummary(int Year, bool Settled, bool Warm, FeedbackRound[] Rounds,
    double Pending, double MeterResidual, double Deferred, double UnmetShopping, int SpillbackRisks,
    WorkerDeparture Departures = default, CommuteReview? Review = null, bool Fractional = false,
    bool ShadowPricing = false, NetworkMode NetworkMode = NetworkMode.None,CityGrowth? Growth = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public BehaviourReport? Behaviour { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SimulationRecord? Parameters { get; init; }
    // Complete market reports for non-identity areas. Original placements keep
    // their own physical stocks and a bounded share of the employment totals.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<Guid,BlockEmployment>? AreaHistory { get; init; }
}

/// <summary>Identifies one immutable transition in this map's history.</summary>
public sealed record TurnLink(int Year, string Digest);

internal sealed record TurnOutcome(Placement[] Placements, TravelExpectations Expectations, TurnSummary LastTurn)
{
    internal void Apply(EditorSession session, TurnLink? previous)
    {
        var city = session.City;
        city.LastTurn = LastTurn;
        city.Expectations = Expectations;
        city.Placements.Clear();
        city.Placements.AddRange(Placements);
        city.Year = LastTurn.Year;
        city.PreviousTurn = previous;
        session.FinishTurn();
    }
}

/// <summary>Capture mutable editor state on the main thread. The worker only
/// reads these values. Validate before publishing any employment or advancing time.</summary>
public sealed partial class TurnSnapshot
{
    // Temporary observation mode. See docs/simulation/demography-pause.md.
    internal const bool PauseDemography = true;
    private readonly bool _pauseDemography;
    private readonly CityDocument _owner;
    private readonly int _year;
    private readonly Placement[] _placements;
    private readonly BlockStock[] _stocks;
    private readonly TrafficParcel[] _parcels;
    private readonly TrafficParcel[] _planning;
    private readonly ParkingSupply[]? _parking;
    private readonly bool _sharedLiving;
    private readonly bool _rentResponsive;
    private readonly HousingPolicy _housing;
    private readonly bool _businessDecisions;
    private readonly bool _shoppingFeedback;
    private readonly HomeMix?[]? _usableFloor;
    private readonly Lazy<(TrafficParcel[] Sites,PopulationProfile?[] Ages,VitalChange[] Events)> _evolving;
    private readonly TrafficSettings _settings;
    private readonly TravelExpectations? _previous;
    private readonly BehaviourReport? _priorReport;
    private readonly Dictionary<Guid,BlockEmployment>? _areaHistory;
    private readonly TrafficStamp _stamp;
    private readonly HighwayPlan? _highways;
    private readonly PerimeterRoad[] _perimeterRoads;

    public TurnSnapshot(CityDocument city, TemplateLibrary library) : this(city,library,freezeNaturalChange:false) {}

    // GP-071 holds the opening population constant to compare hiring with GP-068.
    internal TurnSnapshot(CityDocument city, TemplateLibrary library,bool freezeNaturalChange,bool rentResponsive=true,
        HousingPolicy housing=HousingPolicy.Equity,bool businessDecisions=true,bool shoppingFeedback=true,
        bool pauseDemography=PauseDemography)
    {
        using var stage=SimulationProfile.Stage("snapshot");
        city.Reconcile(library);
        _owner = city;
        _year = city.Year;
        _placements = city.Placements.ToArray();
        _stocks = _placements.Select(p=>p.Stock!).ToArray();
        _parcels = TrafficDemand.CaptureParcels(city, library);
        if (_parcels.Length != _placements.Length) throw new InvalidOperationException("Missing block design.");
        _planning = PlanningSites(city,_parcels);
        _perimeterRoads = city.PerimeterRoads.ToArray();
        if (city.Infrastructure.Edges.Any(e => e.Kind is InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad))
            _highways = HighwayPlan.Capture(city,_parcels);
        // Preserve the original separate-household census in the frozen controls.
        _pauseDemography=pauseDemography && !freezeNaturalChange;
        _sharedLiving=!freezeNaturalChange;
        // GP-105 holds sharing rates fixed without disabling other economics.
        _rentResponsive=_sharedLiving && rentResponsive;
        _businessDecisions=businessDecisions && !freezeNaturalChange;
        _shoppingFeedback=shoppingFeedback && !freezeNaturalChange;
        _housing=freezeNaturalChange ? HousingPolicy.Legacy : housing;
        if (!freezeNaturalChange)
        {
            _parking=_placements.Select(p=>library.Find(p.TemplateId)!.Stats.Parking).ToArray();
            _usableFloor=_placements.Select(p=>library.Find(p.TemplateId)!.Stats.UsableFloorBySize).ToArray();
        }
        _settings = city.Traffic.Snapshot();
        _evolving = new(()=>ProjectAges(freezeNaturalChange));
        _previous = city.Expectations;
        _priorReport = city.LastTurn?.Behaviour;
        _areaHistory = city.LastTurn?.AreaHistory;
        _stamp = TrafficStamp.Capture(city, library, _settings);
    }

    public bool Current(CityDocument city, TemplateLibrary library) =>
        city == _owner && _year == city.Year && _placements.SequenceEqual(city.Placements) &&
        _stamp == TrafficStamp.Capture(city, library, city.Traffic);

    internal static TrafficParcel[] PlanningSites(CityDocument city, TrafficParcel[] sites)
    {
        if (sites.Length!=city.Placements.Count) throw new InvalidOperationException("Missing block design.");
        var result = new TrafficParcel[sites.Length];
        for (int i=0;i<sites.Length;i++)
        {
            var stock = city.Placements[i].Stock!;
            var q = QualificationPlan.For(stock,city.Year,stock.Population ?? PopulationStructure.Seed(city.Year),
                city.Traffic.EmployedResidentPercent);
            result[i] = sites[i] with { Qualifications=q };
        }
        return result;
    }

    // Project the calendar before matching. Keep the GP-071 control separate.
    private (TrafficParcel[],PopulationProfile?[],VitalChange[]) ProjectAges(bool freezeNaturalChange)
    {
        using var stage=SimulationProfile.Stage("opening population and parking");
        var sites=(TrafficParcel[])_planning.Clone();
        var ages=new PopulationProfile?[sites.Length];
        var events=new VitalChange[sites.Length];
        double cityShare=Math.Clamp(_settings.EmployedResidentPercent/100,0,1);
        for (int i=0;i<sites.Length;i++)
        {
            if (_parking!=null) sites[i]=sites[i] with { Parking=new BlockParking(_parking[i].Built(_placements[i].Stock!)) };
            if (sites[i].Population<=0) continue;
            var start=_placements[i].Stock!.Population ?? PopulationStructure.Seed(_year)
                ?? throw new InvalidOperationException("Missing population schedules.");
            double opening=sites[i].Population;
            int year=checked(_year+2);
            VitalChange change=default;
            // Keep each age bin, including when a previously paused city resumes.
            // Advancing the profile date prevents catch-up births or ageing.
            var aged=ages[i]=_pauseDemography ? start.AtYear(year)
                : PopulationStructure.Advance(start.AtYear(_year),year,opening,out change);
            if (!freezeNaturalChange) events[i]=change;
            double people=opening+events[i].Net;
            double share=sites[i].ResidentWorkerShare ?? cityShare;
            double adults=aged.Share(18,65);
            // Hold participation per working-age adult across the projection.
            // Births cannot immediately add workers to the labour market.
            double priorAdults=start.Share(18,65);
            if (!_pauseDemography && !freezeNaturalChange)
                share=priorAdults>0 ? share*adults/priorAdults : cityShare;
            sites[i]=sites[i] with { Population=people,ResidentWorkerShare=Math.Min(share,Math.Min(1,adults)) };
        }
        return (sites,ages,events);
    }

    // One policy for the player's next turn and new developing experiments.
    // Explicit controls and non-developing diagnostics retain their own method.
    public static (NetworkMode Mode, bool Fractional) DefaultHiring => (NetworkMode.Spillback, true);

    public EmploymentFeedback Calculate(EmploymentFeedback? cache = null, CancellationToken token = default,
        bool? fractional = null, bool shadowPricing = false, NetworkMode? networkMode = null,
        bool evolve = false)
    {
        if (evolve && networkMode == null && fractional == null && !shadowPricing)
            (networkMode, fractional) = DefaultHiring;
        return CalculateCore(cache, token, fractional ?? false, shadowPricing, networkMode ?? NetworkMode.None, evolve);
    }

    private EmploymentFeedback CalculateCore(EmploymentFeedback? cache, CancellationToken token,
        bool fractional, bool shadowPricing, NetworkMode networkMode, bool evolve)
    {
        token.ThrowIfCancellationRequested();
        var clock=EmploymentFeedback.BeginGrid();
        var input=SimulationGrid.Regular(_stocks,evolve ? _evolving.Value.Sites : _planning,
            evolve ? _evolving.Value.Ages : null,evolve ? _evolving.Value.Events : null,_usableFloor,_parking,
            _settings,_highways,_perimeterRoads);
        return Execute(input,cache,token,fractional,shadowPricing,networkMode,clock);
    }

    // GP-039 supplies shopping floor without a retail labour market.
    internal EmploymentFeedback FixedShoppingControl(EmploymentFeedback? cache) =>
        EmploymentFeedback.Run(_parcels, _settings, _previous, cache, cityTurn:true);

    public bool Commit(EditorSession session, EmploymentFeedback result)
    {
        var outcome = Prepare(session, result);
        if (outcome == null) return false;
        outcome.Apply(session, null);
        return true;
    }

    // Validate the entire transition before writing a checkpoint or mutating the editor.
    internal TurnOutcome? Prepare(EditorSession session, EmploymentFeedback result)
    {
        if (result.ArchivedBlocks!=null || !Current(session.City,session.Library)) return null;
        var grid=result.Projection;
        if (result.Areas!=null)
        {
            if (grid==null || grid.Owner!=this || grid.Areas!=result.Areas ||
                grid.Sites!=result.OriginalSites || result.Growth==null) return null;
        }
        else if (grid!=null || (result.OriginalSites != _parcels && result.OriginalSites != _planning &&
                (!_evolving.IsValueCreated || result.OriginalSites!=_evolving.Value.Sites))) return null;
        int year=checked(_year+2);
        var a=result.Plan;
        var closed=CloseStocks(result,grid?.Stocks ?? _stocks,year);
        Dictionary<Guid,BlockEmployment>? history=null;
        if (grid!=null) closed=RestorePlacements(grid,closed,out history);
        var next=_placements.Select((p,i)=>p with { Stock=closed[i] }).ToArray();
        var c = a.Congestion!;
        var summary = new TurnSummary(year, result.Settled, result.Warm, result.Rounds, c.Outstanding,
            c.ResidualOffers, c.Deferred, result.Review?.UnmetShopping ?? c.UnmetShopping, c.SpillbackRisks,
            new WorkerDeparture(result.Departures.Sum(d => d.TooFar),result.Departures.Sum(d => d.NoReturnPath))
                { Children=result.Departures.Sum(d=>d.Children) },result.Review,
            result.Fractional,result.ShadowPricing,result.NetworkMode,result.Growth?.Total)
            { Behaviour=result.Behaviour, Parameters=result.Parameters, AreaHistory=history };
        return new TurnOutcome(next, result.Expectations, summary);
    }

    private BlockStock[] CloseStocks(EmploymentFeedback result,BlockStock[] opening,int year)
    {
        var a = result.Plan;
        var m = a.Limited;
        var next = new BlockStock[opening.Length];
        for (int i = 0; i < next.Length; i++)
        {
            var exit = result.Departures[i];
            var site = a.Parcels[i];
            var stock = opening[i];
            double natural=result.Growth?.Changes[i].Vital.Net ?? 0;
            if (Math.Abs(site.Population+exit.People-stock.Residents-natural)>1e-7)
                throw new InvalidOperationException("Population does not balance.");
            double startingWorkers = result.OriginalSites![i].Workers(Math.Clamp(_settings.EmployedResidentPercent,0,100)/100);
            if (Math.Abs(a.Workforce[i]+exit.Total-startingWorkers) > Math.Max(1e-7,1e-10*startingWorkers))
                throw new InvalidOperationException("Departures do not balance the workforce.");
            if (exit.Total > 0)
                stock = stock with { Residents = site.Population, Skills = site.Skills,
                    Labour = new LocalLabour(site.ResidentWorkerShare!.Value,_settings.EmployedResidentPercent,
                        a.Workforce[i]>0 ? site.Qualifications?.Workers : null) };
            var last = new BlockEmployment(year, a.Workforce[i], m.Assigned[i], m.Unmatched[i], m.Residual[i],
                a.Jobs[i], Math.Clamp(a.Jobs[i] - m.Vacant[i], 0, a.Jobs[i]),
                m.Assigned[i] > 0 ? m.MeanSeconds(i) : null,
                m.Bands?.QualifiedEmployed[i] ?? 0, m.Bands?.RequiredFilled[i] ?? 0, exit, a.Economy?[i],
                result.Census?[i],result.Growth?.Changes[i]);
            stock = stock with { Population=result.Population?[i], PendingRemovalCapacity=0, RetirementWait=default, BusinessWait=default };
            if (result.Growth is { } development) stock = development.Apply(i,stock);
            else stock=stock with { Division=stock.Division.AtShare(1) };
            next[i] = stock with { Last = last };
        }
        return next;
    }
}
