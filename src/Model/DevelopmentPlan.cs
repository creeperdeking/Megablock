using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

internal readonly record struct MoveBid(int Minimum,double People,double Limit,double Unmet,double Fitted,
    bool Retired=false,int Occupied=-1,HouseholdOffer Household=default);

/// <summary>End-of-turn changes. HomesBuilt and HomesRemoved count dwellings.
/// Capacity fields preserve the format 2 stock scale for old reports.</summary>
public sealed record BlockGrowth(double Out,double In,double Arrivals,double AddedCapacity,double HomesBuilt,
    double JobsBuilt,double Openings,double EndResidents,double EndJobs,double BuiltShare,double Exits)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public HouseholdCounts? Households { get; init; }
    [JsonIgnore] public double Net => In+Arrivals-Out-Exits+Vital.Net;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BusinessChange? Business { get; init; }
    [JsonIgnore] public double NetJobs => Openings-(Business?.Closed.Total ?? 0);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public HomeTrades Trades { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JobChoices? Choices { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public JointDecisions Decisions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public VitalChange Vital { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Crowding { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Migration Migration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double RemovedCapacity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesRemoved { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesSplit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public VacancyChain Chain { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesAtRisk { get; init; }
}

// Inventory in the outside-applicant passes, including permitted
// construction. Only reported when both passes finish with no arrivals.
public sealed record EntryBarriers(double Vacant,double Offered,double NoJobs,double Unreachable,
    double OverBudget,double Uncertain,double Parking,double NoAffordableOffer);

public sealed record CityGrowth(double Moved,double Arrivals,double NewWorkers,double HomesBuilt,
    double JobsBuilt,double Openings,int Changed,int UnknownHousing,double UnbuiltCapacity,double UnbuiltJobs)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public HouseholdCounts? Households { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public EntryBarriers? EntryBarriers { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public double? UnbuiltHomes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JointSummary? Joint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BusinessTotal? Business { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public VitalChange Vital { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Crowding { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Migration Migration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesRemoved { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesSplit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public VacancyChain Chain { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HomesAtRisk { get; init; }
}

/// <summary>Prepared after the frozen employment solve. Each grant debits one
/// offer and one capacity. No household makes a second move this turn.</summary>
public sealed partial class DevelopmentPlan
{
    internal const double BuildRate=P.Development.BuildRate, MoveRate=P.Development.MoveRate, EntryRate=P.Development.EntryRate;
    internal const double NormalVacancy = P.Development.NormalVacancy;
    internal static double ExcessCapacity(double built, double needed) =>
        Math.Max(0, built - needed / (1 - NormalVacancy));
    private const int Candidates=P.Solver.Candidates;
    private const double Epsilon=1e-8;

    public BlockGrowth[] Changes { get; }
    public CityGrowth Total { get; }

    // Frozen just before the two outside-applicant passes. Used by the
    // controlled study to distinguish inventory timing from job access.
    internal readonly record struct EntrySupply(double BeforeLocal,double BeforeMoves,double BuiltFree,HomeMix Free,Levels Vacant,Levels Planned,JobSites Release,JobSites Active)
    {
        internal double Offered => Free.Total;
    }
    internal EntrySupply[] EntryMarket { get; private init; } = [];
    private readonly EndStock[] _end;
    private sealed record EndStock(double Housing,double PendingRemoval,JobSites Built,JobSites Active,
        PopulationProfile? Profile,LocalLabour? Labour, RetirementWait Waiting,SharingResponse Sharing,HomeDivision Division);

    internal DevelopmentPlan(BlockGrowth[] changes, CityGrowth total)
    {
        Changes = changes;
        Total = total;
        _end = []; // Archived reports have no commit authority.
    }

    internal BlockStock Apply(int i,BlockStock afterExits)
    {
        var end=_end[i];
        return afterExits with { BuiltResidents=end.Housing, Residents=Changes[i].EndResidents,
            Crowding=Changes[i].Crowding,
            Division=end.Division, PendingRemovalCapacity=end.PendingRemoval, RetirementWait=end.Waiting, Sharing=end.Sharing,
            BusinessWait=Changes[i].Business?.Next ?? default,
            BuiltJobs=end.Built, ActiveJobs=end.Active, Population=end.Profile, Labour=end.Labour ?? afterExits.Labour };
    }

    // The main market uses the opening stock and construction tranche.
    // The last admission pass can replace departing incumbents only.
    private sealed partial class Homes
    {
        private readonly double[] _zoned, _used, _ask, _left;
        private readonly HomeMix _adjust;
        private readonly HomeMix _incumbents;
        private double[]? _released;
        private readonly HomeDivision _division;
        private readonly double _familyM2;
        private double _smallerDemand;

        private double Adjustment(int k) => k switch { 0=>_adjust.Compact,1=>_adjust.Standard,_=>_adjust.Family };
        private double Inventory(int k) => Math.Max(0,_zoned[k]*Built/_capacity+Adjustment(k));
        private HomeMix Supply => new(Inventory(0),Inventory(1),Inventory(2));

        // Count only local, unresolved bids. A household that has moved,
        // left, or can already rent a suitable vacant unit adds no demand.
        public void RequestSmaller(MoveBid bid,double count,bool? retail)
        {
            if (_familyM2==0 || count<=Epsilon || ((bid.Retired || bid.Household.HasRetiree) && retail!=true)) return;
            int k=(int)HomeMix.Size(_familyM2/2);
            if (bid.Minimum>k || AvailableHomes(bid.Minimum,bid.Limit)>Epsilon) return;
            double ask=Inventory(k)>Epsilon ? _ask[k] : HomeDivision.InitialRent(_familyM2,_ask[2]);
            if (bid.Limit+1e-12>=ask) _smallerDemand+=count;
        }

        public (double Vacant,double Split) Conversion(HomeMix demand)
        {
            if (_familyM2==0) return default;
            var spare=LocalFit.Match(demand,Supply).Spare;
            double vacant=Math.Max(0,Math.Min(spare.Family,Inventory(2)-_used[2]));
            double split=Math.Min(Math.Min(_division.Pending,vacant),_smallerDemand/2);
            return (vacant,split);
        }

        public HomeDivision Close(double vacant,double split,double removed)
        {
            double share=Built>0 ? Math.Max(0,1-removed/Built) : 0;
            double count=_division.Count*share+split;
            double lost=Inventory(2)*(1-share);
            double pending=Math.Max(0,vacant-lost-split);
            return count+pending>Epsilon ? new(count,pending,_familyM2>0 ? _familyM2 : _division.FamilyM2) : default;
        }
        private readonly ResidentialValue _value;
        internal double ShopValue => _value.ShopValue;
        internal double LogArea(int k) => Math.Log(_value.Area(k)/ResidentialValue.StandardM2);
        internal double Area(int k) => _value.Area(k);
        internal double Ask(int k) => _ask[k];
        internal bool Available(int k) => _left[k]>Epsilon;
        private readonly double _capacity;
        private readonly double _scale; // format 2 storage per dwelling

        public double Built { get; private set; }
        public HomeMix Offered => new(_left[0],_left[1],_left[2]);
        public double BuiltFree => Math.Max(0,Supply.Total-_used.Sum());
        public double Free => _left[0]+_left[1]+_left[2];
        public double Units(double capacity) => capacity/_scale;

        // A smaller building still has the design's proportions. Keep enough
        // of every size for local need (even when unaffordable) and grants.
        public double Surplus(HomeMix demand)
        {
            var supply=Supply;
            double excess=ExcessCapacity(supply.Total,demand.Total);
            if (excess<=Epsilon) return 0;
            var spare=LocalFit.Match(demand,supply).Spare;
            ReadOnlySpan<double> unneeded=[spare.Compact,spare.Standard,spare.Family];
            for (int k=0;k<3;k++)
            {
                double inventory=Inventory(k);
                if (inventory<=0) continue;
                double unused=inventory-_used[k];
                excess=Math.Min(excess,Math.Min(unneeded[k],unused)*supply.Total/inventory);
            }
            return Math.Clamp(excess*(Built/supply.Total),0,Built);
        }

        public Homes(BlockStock stock,CensusReport report,HomeMix units,HousingPolicy policy,HomeMix? floor)
        {
            _capacity=stock.ZonedResidents;
            _scale=_capacity/units.Total;
            Built=stock.BuiltResidents;
            double available=Math.Min(1,Built/_capacity+BuildRate);
            var held=report.Housing!.OccupiedBySize!.Value;
            var r=report.Rents;
            _zoned=[units.Compact,units.Standard,units.Family];
            _division=stock.Division;
            _adjust=_division.Change;
            // Reserve affordable matches, then the remaining incumbents,
            // including households that currently live in unsuitable homes.
            _used=[r?.Compact?.Fit ?? 0,r?.Standard?.Fit ?? 0,r?.Family?.Fit ?? 0];
            double left=Math.Max(0,held.Total-_used.Sum());
            ReadOnlySpan<double> occupied=[held.Compact,held.Standard,held.Family];
            for (int k=0;k<3 && left>0;k++)
            {
                double extra=Math.Clamp(occupied[k]-_used[k],0,left);
                _used[k]+=extra;
                left-=extra;
            }
            _incumbents=new(_used[0],_used[1],_used[2]);
            _value=report.Value!;
            if (policy>=HousingPolicy.Subdivide && units.Family>0 && floor?.Scale(stock.HousingDensity) is { Family: >0 } measured &&
                HomeDivision.Eligible(measured.Family/units.Family)) _familyM2=measured.Family/units.Family;
            var asks=_value.Asks(r,policy);
            _ask=[asks.Compact,asks.Standard,asks.Family];
            _left=new double[3];
            for (int k=0;k<3;k++) _left[k]=Math.Max(0,_zoned[k]*available+Adjustment(k)-_used[k]);
        }

        // Household capacity on the same inventory and terms consumed by Take.
        public double AvailableHomes(int size,double bid)
        {
            double units=0;
            for (int k=size;k<3;k++)
                if (_left[k]>Epsilon && bid+1e-12>=_ask[k]) units+=_left[k];
            return units;
        }

        public bool Affordable(int size,double bid)
        {
            for (int k=size;k<3;k++) if (Inventory(k)>Epsilon && bid+1e-12>=_ask[k]) return true;
            return false;
        }

        // One dwelling per household, regardless of its headcount.
        public double Take(int size,double bid,double wanted,bool exact=false)
        {
            double taken=0;
            for (int pass=0;pass<2 && wanted>Epsilon;pass++)
            for (int k=size;k<(exact ? size+1 : 3) && wanted>Epsilon;k++)
            {
                if (_left[k]<=Epsilon || bid+1e-12<_ask[k]) continue;
                double available=pass==0 ? Math.Min(_left[k],Inventory(k)-_used[k]) : _left[k];
                if (available<=Epsilon) continue;
                double count=Math.Min(wanted,available);
                _used[k]+=count;
                _left[k]-=count;
                if (_zoned[k]>0)
                    Built=Math.Min(_capacity,Math.Max(Built,_capacity*(_used[k]-Adjustment(k))/_zoned[k]));
                taken+=count;
                wanted-=count;
            }
            return taken;
        }

    }

    private sealed class Site
    {
        internal readonly BlockStock Stock;
        internal readonly double Residents;
        internal readonly Levels Workers;
        internal readonly double[] Unmatched=new double[Levels.Count], Vacant=new double[Levels.Count],
            Planned=new double[Levels.Count], Entries=new double[Levels.Count];
        internal readonly Homes? Supply;
        internal RetailReach? Shopping;
        internal JobSites Release,Openings,MovedIn,MovedOut,WithStaff;
        internal BusinessChange? Report;
        internal Levels LabourPool;
        internal double EffectiveLabour, Customers, Businesses, Offices, UnknownLabour, UnknownVisits;
        internal double ExtraVisits, Contested, OfficeClaims, OrdinaryClaims;
        internal double Out, In, Opened, BeforeLocal, BeforeMoves;
        internal VacancyChain Chain;
        internal EntryStatus Entry;
        internal HomeTrades Trades;
        internal JointDecisions Decisions;
        internal readonly Dictionary<JobSlot,double> Preferred=new();
        internal Levels OutgoingWorkers;
        internal Levels RemainingWorkers()
        {
            Span<double> kept=stackalloc double[Levels.Count];
            for (int q=0;q<kept.Length;q++)
            {
                double left=Workers[q]-OutgoingWorkers[q];
                if (left < -1e-7) throw new InvalidOperationException("Moving workers exceed local qualifications.");
                kept[q]=Math.Max(0,left);
            }
            return Levels.From(kept);
        }
        internal void Prefer(JobSlot job,double workers)
        {
            if (workers>Epsilon) Preferred[job]=Preferred.GetValueOrDefault(job)+workers;
        }
        // All seniors already belonged to the opening retiree cohort when
        // ages were held fixed. Ordinarily ages 65–66 just retired.
        internal readonly int PriorRetireeAge;
        internal readonly double Retired;
        internal double RetiredOut, RetiredIn, RetiredNearby, RetiredExits, Unassessed;
        internal readonly RetirementWait PriorWait;
        internal RetirementWait Waiting;
        internal double SingleExits;
        internal double Mobile => Math.Max(0,Residents-Retired);
        internal double WorkerMoveShare => Mobile>0 ? Math.Clamp((Out-RetiredOut)/Mobile,0,1) : 0;
        internal Levels IncomingWorkers;
        internal double[]? IncomingAges;

        internal Site(BlockStock stock,double people,CensusReport? report,HousingPolicy policy,HomeMix? floor,bool paused)
        {
            Stock=stock;
            PriorRetireeAge=paused ? 65 : 67;
            Residents=people;
            if (report==null) return;
            Retired=Math.Min(Residents,report.Homes.Retirees);
            PriorWait=stock.RetirementWait;
            if (PriorWait.Total>0 && stock.Sharing!=report.Homes.Response && stock.Households is { } before)
                PriorWait=PriorWait.Regroup(before,report.Homes);
            Workers=report.Skills.Workers;
            for (int q=0;q<Levels.Count;q++)
            {
                Unmatched[q]=Math.Max(0,Workers[q]-report.Skills.Employed[q]);
                Vacant[q]=Math.Max(0,report.Skills.Jobs[q]-report.Skills.Filled[q]);
            }
            if (stock.ZonedResidents>0 && stock.ZonedBySize is { Total: >0 } mix &&
                report.Income.Budget!=null && report.Housing!=null && report.Value!=null)
                Supply=new Homes(stock,report,mix,policy,floor);

            double Room(double zoned,double active) => Math.Max(0,Math.Min(zoned-active,zoned*BuildRate));
            var z=stock.ZonedJobs;
            var a=stock.ActiveJobs;
            Release=new(Room(z.Office,a.Office),Room(z.Commercial,a.Commercial),
                Room(z.Industrial,a.Industrial),Room(z.Services,a.Services),Room(z.Other,a.Other));
        }

        internal void Receive(PopulationProfile p,double people,Levels workers,bool retired=false)
        {
            In+=people;
            IncomingWorkers+=workers;
            IncomingAges ??= new double[2*PopulationProfile.Ages];
            var shares=p.Shares.Span;
            double fraction=retired ? p.Share(65,PopulationProfile.Ages) : p.Share(0,65);
            for (int i=0;i<shares.Length;i++)
                if ((i%PopulationProfile.Ages>=65)==retired) IncomingAges[i]+=people*shares[i]/fraction;
        }

        internal PopulationProfile? Blend(PopulationProfile? before,PopulationProfile seed,double arrivals)
        {
            if (Out+In+arrivals+RetiredExits==0) return before;
            double total=Residents-Out-RetiredExits+In+arrivals;
            if (total<=0) return null;
            // Both the provisional and the final census read the same inflow.
            var counts=new double[2*PopulationProfile.Ages];
            var from=(before ?? seed).Shares.Span;
            var added=seed.Shares.Span;
            double under65=Residents*(1-WorkerMoveShare);
            // A whole cohort can be split among several destinations. As for
            // mobile adults, prevent a last-bit overshoot producing negative
            // age shares. The stock checks still reject excess transfers.
            double retired=Residents*(Retired>0 ? Math.Max(0,1-RetiredOut/Retired) : 1);
            double olderShare=before?.Share(PriorRetireeAge,PopulationProfile.Ages) ?? 0;
            double older=Math.Max(0,retired-(olderShare>0 ? RetiredExits/olderShare : 0));
            for (int a=0;a<counts.Length;a++)
            {
                int age=a%PopulationProfile.Ages;
                double stay=age<65 ? under65 : age<PriorRetireeAge ? retired : older;
                counts[a]=((IncomingAges?[a] ?? 0)+from[a]*stay+added[a]*arrivals)/total;
            }
            return new(seed.Year,counts);
        }
    }

    internal static DevelopmentPlan Project(EmploymentFeedback feedback,Placement[] placements,List<MoveBid>?[] offers,
        int year,CancellationToken token,ParkingSupply[]? design,HousingPolicy policy,HomeMix?[]? floor,bool businessDecisions)
    {
        var plan=feedback.Plan;
        var sites=new Site[placements.Length];
        for (int i=0;i<sites.Length;i++)
            sites[i]=new(placements[i].Stock!,plan.Parcels[i].Population,feedback.Census![i],policy,floor?[i],feedback.DemographyPaused);
        var seed=PopulationStructure.Seed(year) ?? throw new InvalidOperationException("Growth needs age schedules.");
        // This rate belongs only to outside applicants. Zero skips ordinary
        // entry, paired construction, vacancy-chain refills and entry barriers.
        double participation=feedback.DemographyPaused ? 0 :
            Math.Min(Math.Clamp(plan.Settings.EmployedResidentPercent/100,0,1),seed.Share(18,65));
        if (plan.BusinessDynamics)
        {
            MeasureAccess(sites,plan,token);
            QuoteBusinesses(sites,plan,year,businessDecisions);
        }
        var market=new ChoiceMarket(plan,sites,token);
        Move(sites,feedback,offers,market,token);
        for (int h=0;h<sites.Length;h++)
            if (sites[h].RetiredExits>0)
                FinalizeRetirement(sites[h],feedback.Population![h]!);
        if (plan.BusinessDynamics) RetailDemand(sites,plan,token,design);
        else LegacyDemand(sites,plan,token);
        bool relocating=sites.Any(s=>s.Report?.Decisions?.LossCuts.Total>Epsilon);
        PrepareJobs(sites,plan,year);
        if (relocating) MoveBusinesses(sites,plan,year,true,token);
        // Existing workers signal demand for new positions. Then outside
        // applicants look for existing vacancies before supporting expansion.
        double householdSize=HouseholdMix.PeoplePerHome(seed);
        double entrants=participation>0 ? Math.Max(P.Development.MinimumEntrants,EntryRate*Math.Max(plan.Workforce.Sum(),plan.Jobs.Sum())) : 0;
        Allocate(sites,plan,Pass.Local,participation,householdSize,ref entrants,market,token);
        var entry=sites.Select(s=>new EntrySupply(s.BeforeLocal,s.BeforeMoves,s.Supply?.BuiltFree ?? 0,s.Supply?.Offered ?? default,
            Levels.From(s.Vacant),Levels.From(s.Planned),s.Release,s.Stock.ActiveJobs)).ToArray();
        if (participation>0)
        {
            Allocate(sites,plan,Pass.Vacancies,participation,householdSize,ref entrants,market,token);
            Allocate(sites,plan,Pass.Paired,participation,householdSize,ref entrants,market,token);
            if (policy>=HousingPolicy.VacancyChains && entrants>Epsilon &&
                ReleaseHomes(sites,feedback,seed,participation,householdSize,token))
            {
                Allocate(sites,plan,Pass.Vacancies,participation,householdSize,ref entrants,market,token,chain:true);
                Allocate(sites,plan,Pass.Paired,participation,householdSize,ref entrants,market,token,chain:true);
            }
        }
        token.ThrowIfCancellationRequested();
        market.CountClaims(sites);
        foreach (var s in sites)
            s.Openings=(s.MovedIn+s.Release.Scale(s.Release.Total>0 ? Math.Min(1,s.Opened/s.Release.Total) : 0))
                .Within(s.Stock.ZonedJobs-s.Stock.ActiveJobs);
        if (relocating) MoveBusinesses(sites,plan,year,false,token);
        return new(sites,feedback,seed,participation) { EntryMarket=entry };
    }

    private readonly record struct Option(int Home,int Job,double Seconds);

    // Keep only nearby alternatives. A row is indexed once, independently
    // of the number of demographic groups, workers or households.
    private static void Insert(List<Option> best,Option item)
    {
        if (best.Count==Candidates && item.Seconds>=best[^1].Seconds) return;
        int k=best.Count;
        while (k>0 && best[k-1].Seconds>item.Seconds) k--;
        best.Insert(k,item);
        if (best.Count>Candidates) best.RemoveAt(Candidates);
    }

    private static void Move(Site[] sites,EmploymentFeedback feedback,List<MoveBid>?[] offers,ChoiceMarket market,
        CancellationToken token)
    {
        var plan=feedback.Plan;
        bool checkRetail=sites.Any(s=>s.Retired>Epsilon);
        // First offer construction to local unmet households. These already
        // live on the site, so building a unit cannot add residents.
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (sites[h].Supply is not { } local) continue;
            sites[h].BeforeLocal=local.BuiltFree;
            if (checkRetail) sites[h].Shopping=plan.ShoppingAccess(h);
            if (offers[h] is not { } bids) continue;
            for (int b=0;b<bids.Count;b++)
            {
                var bid=bids[b];
                if ((bid.Retired || bid.Household.HasRetiree) && RetailAccess(sites[h].Shopping)!=true) continue;
                double housed=local.Take(bid.Minimum,bid.Limit,bid.Unmet);
                bids[b]=bid with { Unmet=Math.Max(0,bid.Unmet-housed), Fitted=bid.Retired ? bid.Fitted+housed : bid.Fitted };
            }
        }
        foreach (var site in sites) site.BeforeMoves=site.Supply?.BuiltFree ?? 0;
        if (checkRetail) MoveRetirees(sites,feedback,offers,token);
        var destinations=Enumerable.Range(0,sites.Length).Where(i=>sites[i].Supply?.Free>Epsilon).ToArray();
        var options=new List<HomeOption>(destinations.Length);
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var source=sites[h];
            if (source.Mobile<=Epsilon || source.Supply==null || offers[h] is not { } bids ||
                feedback.Population![h] is not { } profile) continue;
            double remaining=Math.Max(0,Math.Min(source.Mobile,MoveRate*source.Residents-source.Out));
            bool unknown=false;
            options.Clear();
            foreach (int d in destinations)
            {
                if (d==h || sites[d].Supply is not { Free: >Epsilon } supply) continue;
                // Relocating itself requires connectivity, not a work budget.
                var connection=plan.Cost(h,d).Eligibility;
                if (connection==WorkEligibility.Unreachable) continue;
                // Only a family-sized home could be an unassessed alternative
                // for a household with a retiree and two working-age adults.
                if (checkRetail && supply.Available((int)HomeSize.Family) && RetailAccess(sites[d].Shopping)!=false &&
                    (connection is WorkEligibility.Uncertain or WorkEligibility.NotMeasured ||
                     RetailAccess(sites[d].Shopping)==null)) unknown=true;
                if (connection is not (WorkEligibility.Feasible or WorkEligibility.OverBudget)) continue;
                for (int k=0;k<3;k++)
                    if (supply.Available(k)) options.Add(new(d,k,supply));
            }
            // Unmet needs first. A job change at the current home uses no
            // moving allowance and remains possible in a fully built city.
            double waiting=0,deferred=0;
            for (int pass=0;pass<2;pass++)
            foreach (var bid in bids)
            {
                if (bid.Retired || (pass==0 ? bid.Unmet : bid.Fitted)<=Epsilon) continue;
                bool urgent=false;
                if (bid.Household.HasRetiree)
                {
                    bool? shops=RetailAccess(source.Shopping);
                    bool affordable=source.Supply.Affordable(bid.Minimum,bid.Limit);
                    if (shops==null && affordable)
                    {
                        source.Unassessed+=bid.Unmet+bid.Fitted;
                        continue;
                    }
                    urgent=shops!=true || !affordable;
                }
                double left=Choose(h,profile,sites,options,bid,plan,market,ref remaining,urgent);
                if (pass==0) source.Supply.RequestSmaller(bid,left,RetailAccess(source.Shopping));
                if (!urgent || left<=Epsilon) continue;
                if (remaining<=Epsilon) deferred+=left;
                else if (unknown) source.Unassessed+=left;
                else waiting+=left;
            }
            if (waiting+deferred>0) WaitWithFamily(source,profile,waiting,deferred);
        }
    }

    private static void LegacyDemand(Site[] sites,WorkAccess plan,CancellationToken token)
    {
        var shops=Enumerable.Range(0,sites.Length).Where(i=>sites[i].Release.Commercial>0).ToArray();
        var supported=new double[sites.Length];
        var best=new List<Option>(Candidates+1);
        for (int h=0;h<sites.Length && shops.Length>0;h++)
        {
            token.ThrowIfCancellationRequested();
            double need=plan.Economy![h].Unmet/plan.RetailRate;
            if (need<=Epsilon) continue;
            best.Clear();
            foreach (int j in shops)
            {
                if (supported[j]>=sites[j].Release.Commercial) continue;
                double time=plan.ShopTime(h,j);
                if (double.IsFinite(time) && time>=0) Insert(best,new(h,j,time));
            }
            foreach (var o in best)
            {
                double take=Math.Min(need,sites[o.Job].Release.Commercial-supported[o.Job]);
                supported[o.Job]+=take;
                need-=take;
            }
        }
        for (int j=0;j<sites.Length;j++)
            sites[j].Release=sites[j].Release with { Commercial=supported[j] };
    }

    private static void PrepareJobs(Site[] sites,WorkAccess plan,int year)
    {
        for (int j=0;j<sites.Length;j++)
        {
            var s=sites[j];
            if (s.Release.Total<=0) continue;
            var profile=QualificationPlan.For(s.Stock with { ActiveJobs=s.Release },year,
                s.Stock.Population,plan.Settings.EmployedResidentPercent);
            for (int q=0;q<Levels.Count;q++) s.Planned[q]=profile.Required[q]*s.Release.Total;
        }
    }

    private enum Pass { Local, Vacancies, Paired }

    // Retain the strongest evidence of access across both entry passes.
    // Unknown costs prevent a definitive over-budget or disconnected label.
    private enum EntryStatus { NoJobs, Unreachable, OverBudget, Uncertain, Parking, Feasible }

    private static EntryBarriers ExplainEntry(Site[] sites)
    {
        double vacant=0,offered=0;
        Span<double> causes=stackalloc double[6];
        causes.Clear();
        foreach (var site in sites)
        {
            if (site.Supply is not { } homes || homes.Free+site.Chain.Offered<=Epsilon) continue;
            offered+=homes.Free+site.Chain.Offered;
            vacant+=homes.BuiltFree+site.Chain.Offered;
            causes[(int)site.Entry]+=homes.Free+site.Chain.Offered;
        }
        return new(vacant,offered,causes[(int)EntryStatus.NoJobs],causes[(int)EntryStatus.Unreachable],
            causes[(int)EntryStatus.OverBudget],causes[(int)EntryStatus.Uncertain],causes[(int)EntryStatus.Parking],
            causes[(int)EntryStatus.Feasible]);
    }

    private static void Allocate(Site[] sites,WorkAccess plan,Pass pass,double participation,double householdSize,
        ref double entrants,ChoiceMarket market,CancellationToken token,bool chain=false)
    {
        bool local=pass==Pass.Local;
        bool existing=pass==Pass.Vacancies;
        var jobs=Enumerable.Range(0,sites.Length)
            .Where(i=>existing ? sites[i].Vacant.Sum()>Epsilon : sites[i].Planned.Sum()>Epsilon).ToArray();
        if (jobs.Length==0 || (!local && entrants<=Epsilon)) return;
        var proposals=new List<Option>();
        var entries=new List<Entry>();
        var best=new List<Option>(Candidates+1);
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var source=sites[h];
            if (local ? source.Unmatched.Sum()<=Epsilon : chain ? source.Chain.Offered<=Epsilon : !(source.Supply?.Free>Epsilon)) continue;
            best.Clear();
            foreach (int j in jobs)
            {
                var cost=plan.Cost(h,j);
                bool parking=plan.Parcels[h].Parking?.WorkerShare!=0 && plan.Parcels[j].Parking?.JobShare!=0;
                if (!local)
                {
                    var status=cost.Eligibility switch
                    {
                        WorkEligibility.Feasible => parking ? EntryStatus.Feasible : EntryStatus.Parking,
                        WorkEligibility.OverBudget => EntryStatus.OverBudget,
                        WorkEligibility.Unreachable => EntryStatus.Unreachable,
                        _ => EntryStatus.Uncertain
                    };
                    if (status>source.Entry) source.Entry=status;
                }
                if (cost.Eligibility!=WorkEligibility.Feasible || !parking) continue;
                if (local)
                {
                    int q=Levels.Count-1;
                    while (q>=0 && source.Unmatched[q]<=Epsilon) q--;
                    while (q>=0 && sites[j].Planned[q]<=Epsilon) q--;
                    if (q<0) continue;
                }
                Insert(best,new(h,j,cost.Total));
            }
            if (local) proposals.AddRange(best);
            else OfferEntries(sites,plan,best,participation,householdSize,existing,entries,chain);
        }
        if (!local)
        {
            AdmitEntries(sites,entries,participation*householdSize,existing,ref entrants,market,chain,participation);
            return;
        }

        proposals.Sort(static (a,b)=>a.Seconds!=b.Seconds ? a.Seconds.CompareTo(b.Seconds) :
            a.Home!=b.Home ? a.Home.CompareTo(b.Home) : a.Job.CompareTo(b.Job));
        foreach (var option in proposals)
        {
            var source=sites[option.Home];
            var dest=sites[option.Job];
            // The labour pool is a demand signal, not another hire.
            for (int q=Levels.Count-1;q>=0;q--)
            for (int t=q;t<Levels.Count && dest.Planned[q]>Epsilon;t++)
            {
                double take=Math.Min(source.Unmatched[t],dest.Planned[q]);
                source.Unmatched[t]-=take;
                dest.Planned[q]-=take;
                dest.Opened+=take;
            }
        }
    }

    private DevelopmentPlan(Site[] sites,EmploymentFeedback feedback,PopulationProfile seed,double participation)
    {
        _end=new EndStock[sites.Length];
        Changes=new BlockGrowth[sites.Length];
        double moved=0,received=0,entries=0,workers=0,homes=0,builtJobs=0,opened=0,room=0,jobRoom=0;
        double removedHomes=0, splitHomes=0, atRisk=0;
        Migration migration=default;
        VitalChange vital=default;
        double crowding=0,unbuiltHomes=0;
        HouseholdCounts totals=default;
        int changed=0,unknown=0;
        Levels before=default,after=default;
        var plan=feedback.Plan;
        bool business=plan.BusinessDynamics;
        for (int i=0;i<sites.Length;i++)
        {
            var s=sites[i];
            var stock=s.Stock;
            var events=feedback.VitalChanges?[i] ?? default;
            var newWorkers=Levels.From(s.Entries);
            double arrivals=participation>0 ? newWorkers.Total/participation : 0;
            double residents=s.Residents-s.Out-s.RetiredExits+s.In+arrivals;
            double housing=s.Supply?.Built ?? stock.BuiltResidents;
            var profile=s.Blend(feedback.Population![i],seed,arrivals);
            // Reapply this turn's rates to the blended population. Moves and
            // arrivals change the age mix, never the number of price updates.
            var sharing=residents>0 ? feedback.Census![i]?.Homes.Response ?? default : default;
            var mix=profile==null ? null : HouseholdMix.Estimate(profile,residents).WithResponse(profile,sharing);
            // Count only surplus present at both closes. Any newly vacant
            // portion starts its own two-turn period. Give all arrivals and
            // construction priority before retiring any existing units.
            double added = housing - stock.BuiltResidents;
            bool known=residents==0 || mix is { UnsupportedYouth: 0 };
            var need=mix==null ? default : HomeMix.Demand(mix);
            var (vacant,split)=known && s.Supply!=null ? s.Supply.Conversion(need) : default;
            double surplus=added==0 && known ? s.Supply?.Surplus(need) ?? 0 : 0;
            // Retire a proportional slice of the old building only. The
            // converted family units must survive that same operation.
            double protectedCapacity=split>0 && surplus>0 ? split*housing/stock.BuiltBySize!.Value.Family : 0;
            double removed=Math.Max(0,Math.Min(stock.PendingRemovalCapacity,surplus)-protectedCapacity);
            double pending=Math.Max(0,surplus-protectedCapacity-removed);
            var division=s.Supply?.Close(vacant,split,removed) ?? stock.Division.AtShare(1);
            double lostSplits=stock.Division.Count+split-division.Count;
            housing -= removed;
            var openings=s.Openings;
            var review=business ? ReviewBusiness(s,plan.Economy![i],plan.Jobs[i]-plan.Limited.Vacant[i],openings) : null;
            var closed=review?.Closed ?? default;
            var demolished=review?.Removed ?? default;
            var active=(stock.ActiveJobs-closed+openings).Within(stock.ZonedJobs);
            var prior=stock.BuiltJobs-demolished;
            var built=new JobSites(Math.Max(prior.Office,active.Office),Math.Max(prior.Commercial,active.Commercial),
                Math.Max(prior.Industrial,active.Industrial),Math.Max(prior.Services,active.Services),
                Math.Max(prior.Other,active.Other));
            var labour=s.RemainingWorkers()+s.IncomingWorkers+newWorkers;
            LocalLabour? local=null;
            bool transfers=s.Out+s.In+arrivals+s.RetiredExits>0;
            if (transfers || events!=default)
            {
                // Natural change alone must not freeze an automatic qualification
                // profile. Preserve a specific mix after selective migration.
                bool keepMix=transfers || feedback.Departures[i].Total>0 ||
                    stock.Labour is { Remaining: not null } previous &&
                    previous.CityPercent==feedback.Plan.Settings.EmployedResidentPercent;
                local=new(residents>0 ? Math.Clamp(labour.Total/residents,0,1) : 0,feedback.Plan.Settings.EmployedResidentPercent,
                    keepMix && labour.Total>0 ? labour.Shares() : null);
            }
            double? builtHomes=stock.ZonedResidents>0 ? stock.ZonedHomes*(housing/stock.ZonedResidents)+division.Count : 0;
            var counts=HouseholdCounts.Count(residents,mix,builtHomes,profile,feedback.Census![i]?.Rents);
            totals+=counts;
            unbuiltHomes+=(stock.ZonedHomes+division.Count-builtHomes) ?? 0;
            double excess=stock.ZonedHomes.HasValue ? 0 : Math.Max(0,residents-housing);
            double occupiedCapacity=stock.ZonedHomes is >0 ? counts.Occupied*housing/Math.Max(1e-12,builtHomes!.Value)
                : Math.Min(residents,housing);
            if (!double.IsFinite(residents+housing+active.Total+labour.Total+pending+events.Births+events.Deaths) || residents<0 ||
                removed<0 || pending<0 || housing<0 || pending+occupiedCapacity>housing+1e-7 ||
                division.Count+division.Pending>(stock.ZonedBySize?.Family ?? 0)*(stock.ZonedResidents>0 ? housing/stock.ZonedResidents : 0)+1e-7 ||
                excess>Math.Max(0,s.Residents-stock.BuiltResidents)+1e-7 ||
                excess>stock.Crowding+Math.Max(0,events.Net)+1e-7 ||
                (excess>1e-7 && s.In+arrivals+removed>1e-7) || housing>stock.ZonedResidents+1e-7 ||
                housing>stock.BuiltResidents+stock.ZonedResidents*BuildRate+1e-7 ||
                active.Total>built.Total+1e-7 || built.Total>stock.ZonedJobs.Total+1e-7 ||
                built.Total>prior.Total+stock.ZonedJobs.Total*BuildRate+1e-7 ||
                s.Waiting.Total+s.RetiredOut+s.RetiredExits+s.Unassessed>s.Retired+1e-7 ||
                s.Out>s.Residents*MoveRate+1e-7 || labour.Total>residents+1e-7)
                throw new InvalidOperationException("Growth exceeds local capacity.");
            if (Math.Abs(stock.ActiveJobs.Total+openings.Total-closed.Total-active.Total)>1e-7 ||
                (review!=null && Math.Abs(built.Total-active.Total-review.Vacant.Total)>1e-7))
                throw new InvalidOperationException("Workplace stocks do not balance.");
            _end[i]=new(housing,pending,built,active,profile,local,s.Waiting,sharing,division);
            var delta=Changes[i]=new(s.Out,s.In,arrivals,added,
                s.Supply?.Units(added) ?? 0,built.Total-prior.Total,openings.Total,
                residents,active.Total,Completion(stock,housing,built),feedback.Departures[i].People+s.RetiredExits)
            {
                Chain=s.Chain, Households=counts, Business=review, Vital=events, Crowding=excess, Trades=s.Trades, Decisions=s.Decisions,
                Choices=s.Preferred.Count==0 ? null : new JobChoices(s.Preferred.Select(p=>
                    new JobChoice(sites[p.Key.Site].Stock.Id,p.Key.Level,p.Key.Office,p.Value)).ToArray()),
                Migration = new(feedback.Departures[i].Children,s.RetiredOut,s.Waiting.Total,s.RetiredExits,s.Unassessed)
                    { RetireesIn=s.RetiredIn,RetireesWithinTenMinutes=s.RetiredNearby },
                RemovedCapacity = removed,
                HomesSplit=split, HomesRemoved = (s.Supply?.Units(removed) ?? 0)+Math.Max(0,lostSplits),
                HomesAtRisk = (s.Supply?.Units(pending) ?? 0)+(housing>0 ? division.Count*pending/housing : 0)
            };
            if (Math.Abs(stock.Residents+delta.Net-residents)>1e-7)
                throw new InvalidOperationException("Natural change and migration do not balance.");
            vital+=events;
            crowding+=excess;
            before+=s.Workers+newWorkers;
            migration+=delta.Migration;
            after+=labour;
            moved+=s.Out;
            received+=s.In;
            entries+=arrivals;
            workers+=newWorkers.Total;
            homes+=delta.HomesBuilt;
            splitHomes+=split;
            removedHomes+=delta.HomesRemoved;
            atRisk+=delta.HomesAtRisk;
            builtJobs+=delta.JobsBuilt;
            opened+=delta.Openings;
            room+=stock.ZonedResidents-housing;
            jobRoom+=stock.ZonedJobs.Total-built.Total;
            if (s.Supply==null && stock.ZonedResidents>0) unknown++;
            if (s.Out+s.In+arrivals+delta.Exits+split+delta.HomesBuilt+delta.Openings+removed+closed.Total+
                demolished.Total+Math.Abs(events.Net)>Epsilon) changed++;
        }
        if (Math.Abs(moved-received)>1e-5) throw new InvalidOperationException("Unbalanced household transfers.");
        if (Math.Abs(migration.RetireesMoved-migration.RetireesIn)>1e-5)
            throw new InvalidOperationException("Unbalanced retiree transfers.");
        for (int q=0;q<Levels.Count;q++)
            if (Math.Abs(before[q]-after[q])>1e-5) throw new InvalidOperationException("Unbalanced labour transfers.");
        Total=new(moved,entries,workers,homes,builtJobs,opened,changed,unknown,room,jobRoom)
        {
            Chain=Changes.Aggregate(default(VacancyChain),(sum,c)=>sum+c.Chain),
            Households=totals, UnbuiltHomes=unbuiltHomes,
            EntryBarriers=entries==0 && participation>0 ? ExplainEntry(sites) : null,
            Business=business ? new BusinessTotal(Changes.Sum(c=>c.Business!.Next.Unsupported.Total),
                Changes.Sum(c=>c.Business!.Closed.Total),Changes.Sum(c=>c.Business!.Vacant.Total),
                Changes.Sum(c=>c.Business!.Removed.Total),Changes.Sum(c=>c.Business!.ContestedVisits),
                Changes.Sum(c=>c.Business!.RetailPositions),plan.Economy!.Sum(e=>e.RetailFilled),
                plan.Economy!.Sum(e=>e.Customers),plan.Economy!.Sum(e=>e.VisitCapacity))
            {
                Decisions=SummarizeDecisions(Changes),
                OfficeRent=SpaceSummary.For(Changes.Select(c=>c.Business!.OfficeRent)),
                RetailRent=SpaceSummary.For(Changes.Select(c=>c.Business!.RetailRent))
            } : null,
            HomesSplit=splitHomes, HomesRemoved=removedHomes, HomesAtRisk=atRisk, Migration=migration, Vital=vital, Crowding=crowding,
            Joint=new(ResidentialValue.TimeShare,Changes.Aggregate(default(JointDecisions),(sum,c)=>sum+c.Decisions),
                Changes.Sum(c=>c.Choices?.Workers ?? 0))
        };
    }

    public static double Completion(BlockStock s,double housing,JobSites jobs)
    {
        int uses=(s.ZonedResidents>0 ? 1 : 0)+(s.ZonedJobs.Total>0 ? 1 : 0);
        if (uses==0) return 1;
        return ((s.ZonedResidents>0 ? housing/s.ZonedResidents : 0)+
            (s.ZonedJobs.Total>0 ? jobs.Total/s.ZonedJobs.Total : 0))/uses;
    }
}
