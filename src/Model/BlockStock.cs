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
    double BuiltResidents, double Residents, JobSites BuiltJobs, JobSites ActiveJobs, System.Text.Json.JsonElement? Last = null,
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
                Math.Min(PendingRemovalCapacity,Math.Max(0, built - (ZonedHomes is >0 ? built*occupied : residents) / 0.9)),
            Population=residents>0 ? Population?.AddResidents(Residents,residents) : null };
    }
}

public readonly record struct Displacement(double People, double Positions)
{
    public Displacement Removed(BlockStock before, BlockStock? after = null) =>
        new(People + Math.Max(0, before.Residents - (after?.Residents ?? 0)),
            Positions + Math.Max(0, before.ActiveJobs.Total - (after?.ActiveJobs.Total ?? 0)));
}
public sealed record TurnLink(int Year, string Digest);

public sealed record LocalLabour(double Share, double CityPercent, Levels? Remaining = null);

public readonly record struct BusinessWait(JobSites Unsupported, JobSites Idle)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public JobSites Loss { get; init; }
}

// Count retirees only, including both partners of each retired couple.
public readonly record struct RetirementWait(double Singles, double Partners)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Relatives { get; init; }
    [JsonIgnore] public double Total => Singles+Partners+Relatives;
    internal RetirementWait Retain(double before,double after) =>
        before<=0 || after<=0 ? default : after>=before ? this : new(Singles*after/before,Partners*after/before) { Relatives=Relatives*after/before };
}

public readonly record struct SharingResponse(double Children,double Roommates,double Relatives)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Trios { get; init; }
}
