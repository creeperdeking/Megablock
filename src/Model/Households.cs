using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Guest counts are people. Roommate and two-guest counts are households.</summary>
public readonly record struct SharedLiving(double AdultChildren,double RoommatePairs,double OlderRelatives)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double OtherRelatives { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double TwoGuestHomes { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double RoommateTrios { get; init; }
    [JsonIgnore] internal double WorkingGuests => AdultChildren+OtherRelatives;
    [JsonIgnore] internal double HostHomes => WorkingGuests-TwoGuestHomes+OlderRelatives;
    [JsonIgnore] public double Combined => WorkingGuests+OlderRelatives+RoommatePairs+2*RoommateTrios;
    public static SharedLiving operator +(SharedLiving a,SharedLiving b) =>
        new(a.AdultChildren+b.AdultChildren,a.RoommatePairs+b.RoommatePairs,a.OlderRelatives+b.OlderRelatives)
        {
            OtherRelatives=a.OtherRelatives+b.OtherRelatives, TwoGuestHomes=a.TwoGuestHomes+b.TwoGuestHomes,
            RoommateTrios=a.RoommateTrios+b.RoommateTrios
        };

    internal static SharedLiving Estimate(PopulationProfile p,HouseholdMix potential,SharingResponse response=default)
    {
        double n=potential.Residents;
        double youngest=n*p.Share(18,25), young=n*p.Share(25,30), early=n*p.Share(30,35);
        double mature=n*p.Share(35,65);
        double seniors=Math.Min(Math.Min(P.Population.OlderRelativeShare*(1+response.Relatives)*potential.Retirees,potential.RetiredSingles),
            Math.Min(potential.Hosts,n*p.Share(25,55)));
        double hosts=potential.Hosts-seniors;
        // Reserve older hosts for older children. These are aggregate age
        // proxies, since we have no parent-child links within a placement.
        double Rate(double rate) => Math.Clamp(rate*(1+response.Children),0,1);
        double late=Math.Min(mature*Rate(P.Population.Family35),Math.Min(n*p.Share(35,47),n*p.Share(53,65)));
        double w18=youngest*Rate(P.Population.Family18), w25=young*Rate(P.Population.Family25);
        double w30=early*Rate(P.Population.Family30);
        double wanted=w18+w25+w30+late;
        double home=Math.Min(Math.Min(wanted,potential.Singles),Math.Min(mature,2*hosts));
        double left=potential.Singles-home;
        double kin=Math.Min(2*hosts-home,left*Rate(P.Population.OtherKin));
        double guests=home+kin;
        // Pack extra guests together if distinct host couples run out.
        double doubles=Math.Max(guests-hosts,guests*P.Population.PairedGuests/2);

        double fraction=wanted>0 ? home/wanted : 0;
        // Young adults are overrepresented among remaining singles. Weight
        // their age mix only after removing those already at home.
        double a=youngest-w18*fraction, b=(young-w25*fraction)*P.Population.SingleWeight25;
        double c=(early-w30*fraction)*P.Population.SingleWeight30, d=(mature-late*fraction)*P.Population.SingleWeight35;
        double candidates=P.Population.Roommates18*a+P.Population.Roommates25*b
            +P.Population.Roommates30*c+P.Population.Roommates35*d;
        double rate=a+b+c+d>0 ? candidates/(a+b+c+d) : 0;
        double pool=left-kin;
        double pairs=pool*(1-P.Population.TripleShare)*Math.Clamp(rate*(1+response.Roommates),0,1)/2;
        double triples=pool*P.Population.TripleShare*Math.Clamp(rate*(1+response.Trios),0,1)/3;
        return new(home,pairs,seniors)
            { OtherRelatives=kin,TwoGuestHomes=doubles,RoommateTrios=triples };
    }
}

/// <summary>Potential separate households. Youth are people within families,
/// separated parents generate two households but only one set of children.</summary>
public sealed record HouseholdMix(double Youth, double Together, double Apart, double Couples,
    double Singles, double RetiredSingles, double RetiredCouples, double UnsupportedYouth)
{
    [JsonIgnore] public double Retirees => RetiredSingles + 2*RetiredCouples;
    [JsonIgnore] public double Adults => 2*(Together+Apart+Couples) + Singles;
    [JsonIgnore] public double Residents => Youth + Adults + Retirees;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public SharedLiving Shared { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public SharingResponse Response { get; init; }
    // Positive when prices combine more groups than the age-only schedule.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double AdditionalSharing { get; init; }
    [JsonIgnore] public double Potential => Together + 2*Apart + Couples + Singles + RetiredSingles + RetiredCouples;
    [JsonIgnore] public double Homes => Potential-Shared.Combined;
    [JsonIgnore] internal double Solo => Math.Max(0,Singles-Shared.WorkingGuests-2*Shared.RoommatePairs-3*Shared.RoommateTrios);
    [JsonIgnore] internal double SoloRetirees => Math.Max(0,RetiredSingles-Shared.OlderRelatives);
    [JsonIgnore] internal double Hosts => Couples+Together;
    [JsonIgnore] internal double ExtendedShare => Hosts>0 ? Math.Min(1,Shared.HostHomes/Hosts) : 0;

    internal HouseholdMix WithResponse(PopulationProfile p,SharingResponse response)
    {
        if (response==Response) return this;
        var adjusted=SharedLiving.Estimate(p,this,response);
        return this with { Response=response, Shared=adjusted,
            AdditionalSharing=adjusted.Combined-(Shared.Combined-AdditionalSharing) };
    }

    // The same age and household schedules seed fully occupied placements
    // and convert incoming workers into reference-year household demand.
    internal static double PeoplePerHome(PopulationProfile p) => 1 / Estimate(p,1).Homes;

    internal static HouseholdMix Estimate(PopulationProfile p,double residents,double? separatedShare=null,bool sharedLiving=true)
    {
        double youth = residents*p.Share(0,18);
        double retired = residents*p.Share(65,PopulationProfile.Ages);
        double adults = Math.Max(0,residents-youth-retired);
        // Initial scenario assumptions. A younger birth cohort can have a
        // different family pattern in the same year as an older cohort.
        double period = QualificationPlan.Era(p.Year);
        double cohort = QualificationPlan.Era(p.MeanWorkingBirthYear()+28);
        double separated = separatedShare ?? (P.Population.SeparationBase+P.Population.SeparationIncrease*period);
        double families = Math.Min(adults/2,youth/(P.Population.ChildrenBase-P.Population.ChildrenDecrease*cohort));
        double others = Math.Max(0,adults-2*families);
        double couples = others*(P.Population.CoupleBase-P.Population.CoupleDecrease*cohort)/2;
        double olderCouples = retired*P.Population.RetiredPartnerShare/2;
        var potential=new HouseholdMix(youth,families*(1-separated),families*separated,couples,others-2*couples,
            retired-2*olderCouples,olderCouples,families>0 ? 0 : youth);
        return sharedLiving ? potential with { Shared=SharedLiving.Estimate(p,potential) } : potential;
    }
}

public readonly record struct IncomeClasses(double Miserable,double Poor,double Middle,double Upper,double Wealthy)
{
    [JsonIgnore] public double Total => Miserable+Poor+Middle+Upper+Wealthy;
    public static IncomeClasses operator +(IncomeClasses a,IncomeClasses b) =>
        new(a.Miserable+b.Miserable,a.Poor+b.Poor,a.Middle+b.Middle,a.Upper+b.Upper,a.Wealthy+b.Wealthy);
}

/// <summary>Smoothed income per contributing adult in each statistical
/// group. Both partners contribute to the household's permanent income.</summary>
public sealed record IncomeMemory(Levels Workers, Levels Rates, double? Retiree, double? Inactive);

public sealed record HouseholdIncome(double Labour,double Capital,double Transfers,double Permanent,
    IncomeClasses Classes,IncomeMemory Memory,HouseholdBudget? Budget = null)
{
    [JsonIgnore] public double Current => Labour + Capital + Transfers;

    // One unit is the base wage of one medium requirement position. These
    // external income streams are provisional, not receipts from local firms.
    private static readonly Levels CapitalPerWorker = P.Households.CapitalPerWorker;
    private static double Smooth(double current,double? previous) =>
        previous.HasValue ? (1-P.Households.CurrentWeight)*previous.Value + P.Households.CurrentWeight*current : current;

    internal static HouseholdIncome Estimate(HouseholdMix homes,SkillEmployment skills,
        int year,IncomeMemory? previous, BudgetTerms? terms = null, RentMarket? market = null,
        double[,]? jobsByBand = null) =>
        Estimate(ref homes,skills,year,previous,terms,market,jobsByBand,null,null);

    // Price the option of living independently before pooling incomes.
    // The same members then bid for homes without a second census pass.
    internal static HouseholdIncome Estimate(ref HouseholdMix homes,SkillEmployment skills,
        int year,IncomeMemory? previous,BudgetTerms? terms,RentMarket? market,double[,]? jobsByBand,
        PopulationProfile? profile,BlockStock? origin,bool equity=false)
    {
        double period = QualificationPlan.Era(year);
        double workers = skills.Workers.Total;
        double capital = homes.Retirees*P.Households.RetiredCapital;
        double pension = P.Households.PensionBase+P.Households.PensionIncrease*period;
        double support = P.Households.SupportBase+P.Households.SupportIncrease*period;
        double transfers = pension*homes.Retirees + Math.Max(0,homes.Adults-workers)*support;
        double retiredRate = Smooth(P.Households.RetiredCapital+pension,previous?.Retiree);
        double inactiveRate = Smooth(support,previous?.Inactive);
        // A city participation override may exceed the age estimate. Pool
        // the wages across the available adult slots, never add new people.
        double slots = Math.Min(homes.Adults,workers);
        double scale = slots>0 ? workers/slots : 1;
        Span<double> rates = stackalloc double[Levels.Count];
        Span<HouseholdAccounts.Member> members = stackalloc HouseholdAccounts.Member[2*Levels.Count+1];
        rates.Clear();
        int used = 0;
        double permanent = homes.Retirees*retiredRate;
        for (int q=0;q<Levels.Count;q++)
        {
            double count = skills.Workers[q];
            double jobless = Math.Max(0,count-skills.Employed[q]);
            capital += CapitalPerWorker[q]*count;
            transfers += jobless*support;
            if (count<=0) continue;
            double current = (skills.Earnings[q]+jobless*support)/count + CapitalPerWorker[q];
            rates[q] = Smooth(current,previous?.Workers[q]>0 ? previous.Rates[q] : null);
            permanent += rates[q]*count;
            if (homes.Adults<=0) continue;
            // Share the permanent group rate, but only employed members
            // receive wages and incur the cost of commuting to work.
            double employed = Math.Min(count,skills.Employed[q]);
            double weight = slots/workers/homes.Adults;
            if (employed>0)
                members[used++] = new(weight*employed,
                    scale*(skills.Earnings[q]/employed+CapitalPerWorker[q]),scale*rates[q],scale,q,scale*skills.Earnings[q]/employed);
            if (jobless>0)
                members[used++] = new(weight*jobless,scale*(support+CapitalPerWorker[q]),scale*rates[q],0,q,Seeking:scale,Support:scale*support);
        }
        var memory = new IncomeMemory(skills.Workers,Levels.From(rates),
            homes.Retirees>0 ? retiredRate : null,homes.Adults>workers ? inactiveRate : null);
        if (homes.Adults>slots)
            members[used++] = new(1-slots/homes.Adults,support,inactiveRate,0);
        permanent += Math.Max(0,homes.Adults-workers)*inactiveRate;

        var accounts = new HouseholdAccounts(terms.GetValueOrDefault(),market,jobsByBand,equity);
        var senior=new HouseholdAccounts.Member(1,P.Households.RetiredCapital+pension,retiredRate,0);
        if (origin!=null && profile!=null && terms is { } costs && homes.Residents>0 && homes.UnsupportedYouth==0)
            homes=homes.WithResponse(profile,SharingResponse.Update(origin,homes,members[..used],senior,costs,equity));
        var budget = accounts.Estimate(homes,members[..used],senior);
        var classes = new IncomeClasses(budget.Miserable.Count,budget.Poor.Count,budget.Middle.Count,
            budget.Upper.Count,budget.Wealthy.Count);
        if (Math.Abs(classes.Total-homes.Homes)>1e-7 || !double.IsFinite(permanent+capital+transfers))
            throw new InvalidOperationException("Household income does not balance.");
        bool measured = terms.HasValue && homes.UnsupportedYouth==0 && (workers==0 || homes.Adults>0);
        if (measured) HouseholdAccounts.Verify(budget,homes,skills,
            skills.Earnings.Total+capital+transfers,terms.GetValueOrDefault());
        return new(skills.Earnings.Total,capital,transfers,permanent,classes,memory,measured ? budget : null);
    }
}

/// <summary>Calculated once, after the final employment check. A preview
/// owns its projection until the captured city is committed.</summary>
public sealed record CensusReport(HouseholdMix Homes,HouseholdIncome Income,SkillEmployment Skills,
    HousingReport? Housing = null,RentReport? Rents = null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ResidentialValue? Value { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public LandRent? Land { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public IndependentDemand? Independence { get; init; }

    // A round can quote the same rents without making bids, advancing
    // price history, recording demographics or running development.
    internal static CensusReport?[] Estimate(WorkAccess plan, Placement[] placements,int year,
        PopulationProfile?[]? ages,WorkerDeparture[] exits,VitalChange[]? events,HomeMix?[]? usableFloor,
        CancellationToken token,bool price,PopulationProfile?[]? profiles=null,
        BehaviourSample? sample=null,List<MoveBid>?[]? offers=null,RentMarket?[]? scratch=null,bool sharedLiving=true,
        bool responsive=true,HousingPolicy policy=HousingPolicy.Equity)
    {
        var reports = new CensusReport?[placements.Length];
        var jobsByBand = sample==null ? null : new double[Levels.Count,5];
        var markets = scratch ?? new RentMarket?[placements.Length];
        for (int i=0; i<placements.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var stock = placements[i].Stock!;
            var people = plan.Parcels[i].Population;
            var start = stock.Population ?? PopulationStructure.Seed(year-2);
            if (start==null) continue;
            var next = people<=0 ? PopulationStructure.Seed(year)! :
                ages?[i] is { } aged ? aged.AfterFamilyExits(people+exits[i].People,exits[i]) :
                PopulationStructure.Advance(start.AfterExits(stock.Residents,exits[i].Total),year);
            if (people>0 && profiles!=null) profiles[i] = next;
            var homes = HouseholdMix.Estimate(next,people,sharedLiving:sharedLiving);
            if (!price && sharedLiving && responsive) homes=homes.WithResponse(next,stock.Sharing);
            var skills = plan.Limited.BySkill![i];
            // An empty and subsequently repopulated site has no incumbents.
            var history = stock.Population==null ? null : stock.Last?.Census?.Income.Memory;
            var terms = BudgetTerms.For(plan.Economy![i],plan.Settings.WorkplaceAttendancePercent);
            var market = stock.BuiltBySize is { Total: >0 } ? markets[i] ?? new RentMarket() : null;
            market?.ClearBids();
            if (jobsByBand!=null) Array.Clear(jobsByBand);
            var income = HouseholdIncome.Estimate(ref homes,skills,year,history,terms,market,jobsByBand,
                next,price && sharedLiving && responsive ? stock : null,policy==HousingPolicy.Equity);
            var housing = HousingReport.Estimate(stock,people,homes,events?[i].Net ?? 0);
            sample?.Observe(i,skills,jobsByBand!,income.Budget!=null);
            markets[i]=income.Budget!=null ? market : null;
            if (Math.Abs(homes.Residents-people)>1e-7 ||
                Math.Abs(income.Labour-plan.Economy![i].ResidentPayTotal)>1e-7)
                throw new InvalidOperationException("Census does not balance with the employment plan.");
            reports[i] = new(homes,income,skills,housing);
        }
        if (price) ResidentialValue.Price(plan,placements,reports,usableFloor,token);
        for (int i=0;i<reports.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            if (reports[i] is not { } report) continue;
            if (profiles==null && markets[i]==null) continue;
            RentReport? rents=null;
            if (markets[i] is { } market)
            {
                var previous=placements[i].Stock!.Last?.Census;
                rents=market.Estimate(report.Housing!,previous?.Rents,
                    offers==null ? null : offers[i]=new List<MoveBid>(),report.Value,previous?.Land?.FirstAsks,policy,
                    profiles==null ? null : BudgetTerms.For(plan.Economy![i],plan.Settings.WorkplaceAttendancePercent));
            }
            // Only the final census has profiles. Intermediate convergence
            // observations must not change prices or repeat the projection.
            var independence=profiles?[i] is { } profile && report.Homes.UnsupportedYouth==0 &&
                report.Housing?.UnitShortage is double gap
                ? IndependentDemand.Estimate(report.Homes,profile,gap,rents) : (IndependentDemand?)null;
            reports[i]=report with { Rents=rents,Independence=independence };
            if (scratch==null) markets[i]=null;
        }
        return reports;
    }

    internal static EmploymentFeedback Project(EmploymentFeedback result,Placement[] placements,int year,
        CancellationToken token,bool evolve=false,HomeMix?[]? usableFloor=null,ParkingSupply[]? design=null,bool sharedLiving=true,
        bool responsive=true,HousingPolicy policy=HousingPolicy.Equity,bool businessDecisions=true)
    {
        var plan=result.Plan;
        var profiles=new PopulationProfile?[placements.Length];
        var sample=plan.Sample;
        var offers=evolve ? new List<MoveBid>?[placements.Length] : null;
        var reports=Estimate(plan,placements,year,result.Population,result.Departures,result.VitalChanges,
            usableFloor,token,evolve,profiles,sample,offers,sharedLiving:sharedLiving,responsive:responsive,policy:policy);
        var projection = result with { Census=reports, Population=profiles };
        if (sample!=null)
        {
            plan.ReleaseSample();
            projection = projection with { Behaviour=sample.Summarize(projection,year,token) };
        }
        if (offers==null) return projection;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var growth=DevelopmentPlan.Project(projection,placements,offers,year,token,design,policy,usableFloor,businessDecisions);
        for (int i=0;i<reports.Length;i++)
        {
            if (reports[i] is not { Value: { } value, Income.Budget: not null } report) continue;
            var stock=placements[i].Stock!;
            var change=growth.Changes[i];
            var end=growth.Apply(i,stock);
            var asks=value.Asks(report.Rents,policy);
            bool newSize=false;
            if (change.HomesSplit>0)
            {
                double initial=HomeDivision.InitialRent(end.Division.FamilyM2,asks.Family);
                if (end.Division.Size==HomeSize.Compact && report.Rents?.Compact==null)
                {
                    newSize=true;
                    asks=asks with { Compact=initial };
                }
                if (end.Division.Size==HomeSize.Standard && report.Rents?.Standard==null)
                {
                    newSize=true;
                    asks=asks with { Standard=initial };
                }
            }
            var land=LandRent.Measure(plan.Parcels[i],report.Housing!.OccupiedBySize,end.OccupiedBySize,asks);
            if (land!=null && (newSize || (report.Rents==null && change.HomesBuilt>0)) && end.BuiltBySize is { } units)
                land=land with { FirstAsks=new HomeMix(units.Compact>0 ? asks.Compact : 0,
                    units.Standard>0 ? asks.Standard : 0,units.Family>0 ? asks.Family : 0) };
            reports[i]=report with { Land=land };
        }
        return projection with { Growth=growth,GrowthSeconds=timer.Elapsed.TotalSeconds };
    }
}
