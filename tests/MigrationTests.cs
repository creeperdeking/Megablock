using Xunit;

namespace Megablock.Tests;

public class MigrationTests
{
    internal static PopulationProfile Age(int year,int age)
    {
        var shares=new double[2*PopulationProfile.Ages];
        shares[age]=1;
        return new(year,shares);
    }

    [Fact]
    public void Families()
    {
        var shares=new double[202];
        shares[8]=.2; shares[35]=.3; shares[101+42]=.3; shares[101+72]=.2;
        var ages=new PopulationProfile(2022,shares);
        var settings=new TrafficSettings { EmployedResidentPercent=30 };
        TrafficParcel[] sites=[new(0,0,1,1,100,0,0),new(1,0,1,1,0,50,0)];
        double[][] times=[[0,3000],[3000,0]];
        var (remaining,exits)=WorkerDeparture.Screen(sites,times,times,settings,default);
        WorkerDeparture.IncludeChildren(sites,remaining,exits,[ages,null]);
        Assert.Equal(30,exits[0].TooFar,7);
        Assert.Equal(10,exits[0].Children,7);
        Assert.Equal(60,remaining[0].Population,7);
        Assert.Equal(0,remaining[0].Workers(.3));
        var after=ages.AfterFamilyExits(100,exits[0]);
        Assert.Equal(10,60*after.Share(0,18),7);
        Assert.Equal(30,60*after.Share(18,65),7);
        Assert.Equal(20,60*after.Share(65,101),7);
        Assert.Equal(15,60*after.Shares.Span[101+42],7);

        var seed=PopulationStructure.Seed(2022)!;
        var homes=Homes(0);
        var growth=Run(homes,900,vacancies:10).Growth!;
        var arrived=growth.Apply(0,homes);
        Assert.True(arrived.Residents>0);
        Assert.Equal(arrived.Residents,growth.Total.Arrivals,7);
        for (int i=0;i<202;i++) Assert.Equal(seed.Shares.Span[i],arrived.Population!.Shares.Span[i],10);
    }

    private static BlockStock Homes(double occupancy) =>
        BlockStock.Full(new(0,100,0,0,Dwellings:100,DwellingsBySize:new(0,0,100)),2020)
            with { Residents=100*occupancy, Population=occupancy>0 ? Age(2020,70) : null, Skills=new(1,1) };

    // Isolate shopping time from commuting and employment. Site 1 staffs
    // its own shop. Optional site 2 is vacant housing within 2 min of it.
    private static EmploymentFeedback Run(BlockStock home,double shopping,bool alternative=false,
        double vacancies=0,bool staffed=true,(int Units,double Travel,double Shopping)[]? options=null,
        bool nearbyApplicant=false,double? familyCommute=null,BlockEmployment? alternativeHistory=null,double familyM2=0,
        HousingPolicy policy=HousingPolicy.Subdivide,double entrySeconds=300,double zonedOffices=0)
    {
        var year=(home.Population?.Year ?? 2020)+2;
        var store=BlockStock.Full(new(0,100,50+vacancies,0,0,50+vacancies),year-2) with
            { Id=new Guid("00000000-0000-0000-0000-000000000001"),Population=Age(year-2,30),Skills=new(1,1) };
        if (zonedOffices>0) store=store with { ZonedJobs=store.ZonedJobs with { Office=zonedOffices } };
        options??=[(alternative ? 100 : 0,120,120)];
        BlockStock[] stocks=[home,store,..options.Select(o=> o.Units==0 ? BlockStock.Full(new(0,0,0,0),year-2) :
            Homes(0) with { ZonedResidents=o.Units,BuiltResidents=o.Units,ZonedHomes=o.Units,ZonedBySize=new(0,0,o.Units),
                Last=alternativeHistory })];
        if (nearbyApplicant) stocks=[..stocks,Homes(1)];
        var settings=new TrafficSettings { EmployedResidentPercent=50,ShoppingVisitsPercent=30 };
        var parcels=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,
            s.ActiveJobs.Commercial*40)
        {
            Qualifications=QualificationPlan.For(s,year-2,s.Population,50),Skills=s.Skills,
            ResidentWorkerShare=i==1 && staffed ? .5 : i==0 && familyCommute!=null ? .95 : 0
        }).ToArray();
        double[][] Matrix() => stocks.Select(_=>Enumerable.Repeat(60d,stocks.Length).ToArray()).ToArray();
        var times=Matrix();
        var shops=Matrix();
        var back=Matrix();
        times[0][1]=times[1][0]=entrySeconds/2;
        shops[0][1]=back[1][0]=shopping-100;
        shops[1][0]=back[0][1]=100;
        for (int i=2;i<2+options.Length;i++)
        {
            var o=options[i-2];
            times[0][i]=times[i][0]=shops[0][i]=shops[i][0]=back[0][i]=back[i][0]=o.Travel;
            shops[i][1]=back[i][1]=o.Shopping/2;
            if (familyCommute is double roundTrip) times[i][1]=times[1][i]=roundTrip/2;
        }
        if (nearbyApplicant) shops[^1][1]=back[^1][1]=1000;
        var start=new WorkAccess(parcels,settings,times,times,feedback:true);
        var market=new Market(start,stocks,shops,back,default);
        var plan=new WorkAccess(parcels,settings,times,times,feedback:true,market:market);
        var result=new EmploymentFeedback(plan,new("",[]),[],false,false,0)
            { Departures=new WorkerDeparture[stocks.Length] };
        return CensusReport.Project(result,stocks.Select((s,i)=>new Placement("p",i,0){Stock=s}).ToArray(),
            year,default,evolve:true,policy:policy,usableFloor:familyM2>0 ?
                stocks.Select(s=>(HomeMix?)new HomeMix(0,0,(s.ZonedBySize?.Family ?? 0)*familyM2)).ToArray() : null);
    }

    [Fact]
    public void Equity()
    {
        var block=Homes(1);
        var baseline=Run(block,1800,policy:HousingPolicy.VacancyChains);
        var plain=baseline.Census![0]!.Income.Budget!.Total;
        var turn=Run(block,1800,policy:HousingPolicy.Equity);
        var budget=turn.Census![0]!.Income.Budget!.Total;
        Assert.Equal(plain.Cash,budget.Cash,6);
        Assert.Equal(plain.Flexible,budget.Flexible,6);
        Assert.Equal(72.5*.58*.18,budget.HousingCredit,6);
        Assert.Equal(plain.HousingLimit+budget.HousingCredit,budget.HousingLimit,6);
        Assert.Equal(0,plain.HousingCredit);
        var previous=baseline.Census[0]! with { Rents=new(null,null,new(100,.33,null,.33,0),0,0,default,0) };
        var prior=new BlockEmployment(2020,0,0,0,0,0,0,null,Census:previous);
        var priced=block with { Last=prior };
        var renters=Run(priced,1800,policy:HousingPolicy.VacancyChains);
        var mixed=Run(priced,1800,policy:HousingPolicy.Equity);
        Assert.InRange(mixed.Census![0]!.Rents!.MeanAsk,.175,.347);
        Assert.Equal(45,renters.Growth!.Total.Migration.RetireesWaiting,6);
        Assert.Equal(45*.42,mixed.Growth!.Total.Migration.RetireesWaiting,6);
        var far=Run(priced,1801,policy:HousingPolicy.Equity).Growth!;
        Assert.Equal(100,far.Total.Migration.RetireesWaiting,6);
        Assert.Equal(0,far.Total.Migration.RetireesLeft);
        var waited=mixed.Growth.Apply(0,priced);
        var missed=Run(waited,1801,policy:HousingPolicy.Equity).Growth!.Total.Migration;
        Assert.Equal(45*.42,missed.RetireesLeft,6);
        Assert.Equal(100-45*.42,missed.RetireesWaiting,6);
        // The vacant alternative quotes above a renting couple's ceiling.
        var expensive=prior with { Census=previous with { Rents=new(null,null,new(100,.6,null,.6,0),0,0,default,0) } };
        var without=Run(priced,1801,true,alternativeHistory:expensive,policy:HousingPolicy.VacancyChains);
        Assert.Equal(0,without.Growth!.Total.Migration.RetireesMoved);
        var moved=Run(priced,1801,true,alternativeHistory:expensive,policy:HousingPolicy.Equity).Growth!;
        Assert.Equal(10,moved.Total.Migration.RetireesMoved,6);
        Assert.Equal(10,moved.Changes[2].Migration.RetireesIn,6);
    }

    [Fact]
    public void EntryTiming()
    {
        // With identical work access, compare the turn a full block
        // empties with the following turn when those homes are offered.
        var block=Homes(1) with { ZonedHomes=72.5,ZonedBySize=new(0,0,72.5) };
        var first=Run(block,1801,vacancies:10);
        var waiting=first.Growth!.Apply(0,block);
        var second=Run(waiting,1801,vacancies:10);
        var growth=second.Growth!;
        Assert.Equal(WorkEligibility.Feasible,second.Plan.Cost(0,1).Eligibility);
        Assert.Equal(10,growth.EntryMarket[1].Vacant.Total,6);
        Assert.Equal(0,growth.Total.EntryBarriers!.Offered,6);
        Assert.Equal(0,growth.Total.Arrivals);
        var empty=growth.Apply(0,waiting);
        Assert.Equal(0,empty.Residents,6);
        Assert.Equal(72.5,empty.BuiltHomes!.Value,6);

        var third=Run(empty,1801,vacancies:10);
        Assert.Equal(second.Plan.Cost(0,1),third.Plan.Cost(0,1));
        Assert.Equal(10,third.Growth!.Total.NewWorkers,6);
        Assert.Equal(20,third.Growth.Total.Arrivals,6);
        Assert.Equal(0,Run(empty,1801,vacancies:0).Growth!.Total.Arrivals);
        Assert.Equal(20,Run(empty,1800,vacancies:10).Growth!.Total.Arrivals,6);
    }

    [Fact]
    public void VacancyChains()
    {
        var block=Homes(1) with { ZonedHomes=72.5,ZonedBySize=new(0,0,72.5) };
        var first=Run(block,1801,vacancies:10,policy:HousingPolicy.VacancyChains);
        Assert.Equal(default,first.Growth!.Total.Chain);
        var waiting=first.Growth.Apply(0,block);
        DevelopmentPlan Admit(BlockStock home,double jobs=10,double commute=300) =>
            Run(home,1801,vacancies:jobs,policy:HousingPolicy.VacancyChains,entrySeconds:commute).Growth!;
        var g=Admit(waiting);
        var c=g.Total.Chain;
        Assert.Equal(72.5,c.Offered,6);
        Assert.Equal(10,c.Workers,6);
        Assert.Equal(20,c.Arrivals,6);
        Assert.Equal(0,c.NewPositions);
        Assert.Equal(c.Arrivals,g.Total.Arrivals,6);
        Assert.Equal(c.Arrivals/HouseholdMix.PeoplePerHome(PopulationStructure.Seed(2024)!),c.Taken,6);
        Assert.Equal(100,g.Total.Migration.RetireesLeft,6);
        Assert.Equal(20,g.Changes[0].EndResidents,6);
        Assert.Equal(0,g.Total.HomesBuilt);
        Assert.Equal(c,g.Changes[0].Chain);
        Assert.Equal(g.Changes,Admit(waiting).Changes);
        Assert.Equal(0,Admit(waiting,0).Total.Arrivals);
        Assert.Equal(20,Admit(waiting,commute:5400).Total.Arrivals,6);
        var far=Admit(waiting,commute:5401);
        Assert.Equal(0,far.Total.Arrivals);
        Assert.Equal(72.5,far.Total.EntryBarriers!.OverBudget,6);

        var prior=first.Census![0]! with { Rents=new(null,null,new(72.5,5,5,5,0),0,0,default,0) };
        var costly=waiting with { Last=new(2022,0,0,0,0,0,0,null,Census:prior) };
        Assert.Equal(0,Admit(costly).Total.Arrivals);
        Assert.Equal(72.5,Admit(costly).Total.EntryBarriers!.NoAffordableOffer,6);

        // Only a fraction can leave. Remaining residents still outnumber
        // the built units, so those exits free no usable dwelling.
        var crowded=waiting with { ZonedHomes=10,ZonedBySize=new(0,0,10),RetirementWait=new(5,5) };
        var partial=Admit(crowded);
        Assert.True(partial.Total.Migration.RetireesLeft>0);
        Assert.True(partial.Changes[0].Households!.Value.Sharing>0);
        Assert.Equal(0,partial.Total.Chain.Offered);

        // Existing vacancies take priority. Neither the ten jobs nor the
        // hundred-worker intake allowance can be used a second time.
        var loose=waiting with { ZonedHomes=75,ZonedBySize=new(0,0,75) };
        var shared=Admit(loose);
        Assert.InRange(shared.Total.Chain.Workers,1,9.99);
        Assert.Equal(10,shared.Total.NewWorkers,6);
        var capped=Admit(loose with { Residents=200,ZonedHomes=150,ZonedBySize=new(0,0,150),
            RetirementWait=new(90,110) },500);
        Assert.Equal(100,capped.Total.NewWorkers,6);
        Assert.InRange(capped.Total.Chain.Workers,1,99.99);
        Assert.Equal(0,capped.Total.Households!.Value.Sharing,6);

        // A local relocation also releases homes. The occupants who moved
        // are counted once at the destination and never as outside arrivals.
        var moved=Run(block,1801,vacancies:10,options:[(5,120,120)],policy:HousingPolicy.VacancyChains).Growth!;
        Assert.InRange(moved.Total.Moved,5,10);
        Assert.Equal(0,moved.Total.Migration.RetireesLeft);
        Assert.Equal(moved.Total.Moved,moved.Changes[2].In,6);
        Assert.True(moved.Changes[0].Chain.Taken>0);
        // Both the source and the staffed retail block start with 100 people.
        Assert.Equal(200+moved.Total.Arrivals,moved.Changes.Sum(b=>b.EndResidents),6);
        Assert.Equal(moved.Total.Arrivals,moved.Changes.Sum(b=>b.Net),6);
        Assert.Equal(0,moved.Changes[2].Chain.Offered);

        // A planned opening must debit the same release tranche, even
        // when there are no existing positions to claim.
        var planned=Run(waiting,1801,zonedOffices:25,policy:HousingPolicy.VacancyChains).Growth!;
        Assert.Equal(5,planned.Total.Chain.NewPositions,6);
        Assert.Equal(5,planned.Total.Openings,6);
        Assert.Equal(10,planned.Total.Arrivals,6);
        Assert.Equal(0,planned.Total.HomesBuilt);
    }

    [Fact]
    public void Subdivision()
    {
        // Only independent singles are priced out at 0.20. Both partners
        // of a couple already afford the existing house together.
        var home=Homes(.5);
        var first=Run(home,1800,familyM2:90);
        var one=first.Growth!.Apply(0,home);
        Assert.Equal(0,first.Growth.Total.HomesSplit);
        Assert.True(one.Division.Pending>0);
        var prior=first.Census![0]!;
        var quote=prior.Rents!.Family! with { Ask=.22 };
        one=one with { Last=new(2022,0,0,0,0,0,0,null,Census:prior with { Rents=prior.Rents with { Family=quote } }) };
        var second=Run(one,1800,familyM2:90);
        var g=second.Growth!;
        var two=g.Apply(0,one);
        var change=g.Changes[0];
        double split=change.HomesSplit;
        Assert.True(split>0);
        Assert.Equal(second.Census![0]!.Homes.SoloRetirees/2,split,6);
        Assert.Equal(one.Residents,two.Residents,6);
        Assert.True(change.HomesRemoved>0);
        Assert.Equal(100-change.HomesRemoved+split,two.BuiltHomes!.Value,6);
        Assert.Equal(2*split,two.BuiltBySize!.Value.Compact,6);
        Assert.Equal(100-change.HomesRemoved-split,two.BuiltBySize.Value.Family,6);
        Assert.Equal(0,g.Total.HomesBuilt);
        var design=new TemplateStats(0,100,0,0,Dwellings:100,DwellingsBySize:new(0,0,100),UsableFloorBySize:new(0,0,9000));
        Assert.Equal(two.Division,two.Rezone(design).Division);
        Assert.Equal(default,two.Rezone(design with { UsableFloorBySize=new(0,0,16000) }).Division);
        Assert.Equal((100-change.HomesRemoved)*90,two.FloorAt(design.UsableFloorBySize,two.BuiltResidents/two.ZonedResidents)!.Value.Total,6);
        Assert.Equal(design.Parking.Built(two with { Division=default }),design.Parking.Built(two));
        Assert.Equal(0,Run(one,1801,familyM2:90).Growth!.Total.HomesSplit);
        Assert.Equal(0,Run(one with { Division=default },1800,familyM2:90).Growth!.Total.HomesSplit);
        Assert.Equal(0,Run(one,1800,familyM2:160).Growth!.Total.HomesSplit);
        var initial=second.Census[0]!.Land!.FirstAsks!.Value.Compact;
        two=two with { Last=new(2024,0,0,0,0,0,0,null,Census:second.Census[0]) };
        var third=Run(two,1800,familyM2:90);
        Assert.Equal(45,third.Census![0]!.Value!.AreaM2.Compact,6);
        Assert.Equal(initial,third.Census[0]!.Rents!.Compact!.Previous);
        Assert.True(third.Growth!.Total.Migration.RetireesWaiting<g.Total.Migration.RetireesWaiting);
    }

    [Fact]
    public void Neighbourhoods()
    {
        var home=Homes(1);
        var waiting=Run(home,1801).Growth!.Apply(0,home);
        DevelopmentPlan Move(params (int Units,double Travel,double Shopping)[] options)
        {
            var g=Run(waiting,1801,options:options).Growth!;
            Assert.Equal(g.Total.Migration.RetireesMoved,g.Total.Migration.RetireesIn,7);
            Assert.Equal(-g.Total.Migration.RetireesLeft,g.Changes.Sum(c=>c.Net),7);
            return g;
        }
        var local=Move((100,1500,120),(20,300,1800),(60,220,900));
        Assert.Equal(0,local.Changes[2].In);
        Assert.Equal(2.5,local.Changes[3].In,7);
        Assert.Equal(7.5,local.Changes[4].In,7);
        Assert.Equal(10,local.Total.Migration.RetireesWithinTenMinutes,7);
        Assert.Equal(0,local.Total.Migration.RetireesLeft);
        var reverse=Move((60,220,900),(20,300,1800),(100,1500,120));
        Assert.Equal(7.5,reverse.Changes[2].In,7);
        Assert.Equal(2.5,reverse.Changes[3].In,7);
        // A one-time move can exceed 5400 seconds. A closer but poorly
        // served home and a disconnected home cannot absorb any demand.
        var remote=Move((100,3000,120),(3,150,1800),(100,120,1801),(100,double.PositiveInfinity,120));
        Assert.Equal(7,remote.Changes[2].In,7);
        Assert.Equal(3,remote.Changes[3].In,7);
        Assert.Equal(0,remote.Changes[4].In+remote.Changes[5].In);
        Assert.Equal(3,remote.Total.Migration.RetireesWithinTenMinutes,7);
        var unknown=Move((100,double.NaN,120));
        Assert.Equal(100,unknown.Total.Migration.RetireesUnassessed,7);
        Assert.Equal(0,unknown.Total.Migration.RetireesLeft);

        // A distant origin appearing first in the map cannot take all ten
        // spaces before the neighbourhood's own residents have applied.
        var contested=Run(home,1801,options:[(10,1500,120)],nearbyApplicant:true).Growth!;
        Assert.Equal(0,contested.Changes[0].Migration.RetireesMoved);
        Assert.Equal(10,contested.Changes[^1].Migration.RetireesMoved,7);
        Assert.Equal(10,contested.Changes[2].Migration.RetireesIn,7);
    }

    [Fact]
    public void ExtendedFamily()
    {
        var ages=new double[2*PopulationProfile.Ages];
        ages[40]=.95;
        ages[70]=.05;
        var home=Homes(1) with { Population=new(2020,ages) };
        var ok=Run(home,1800);
        double guests=ok.Census![0]!.Homes.Shared.OlderRelatives;
        Assert.True(guests>0);
        Assert.Equal(0,ok.Growth!.Apply(0,home).RetirementWait.Relatives,7);
        var missing=Run(home,1801).Growth!;
        Assert.Equal(0,missing.Total.Migration.RetireesLeft);
        var waiting=missing.Apply(0,home);
        Assert.Equal(guests,waiting.RetirementWait.Relatives,7);
        Assert.Equal(0,Run(waiting,1800).Growth!.Apply(0,waiting).RetirementWait.Relatives,7);
        Assert.True(Run(waiting,1801).Growth!.Total.Migration.RetireesLeft>4.5);
        var moved=Run(home,1801,alternative:true).Growth!;
        Assert.Equal(0,moved.Total.Migration.RetireesWaiting,7);
        Assert.Equal(moved.Total.Migration.RetireesMoved+2*guests,moved.Changes[2].In,7);
        Assert.Equal(moved.Total.Migration.RetireesMoved,moved.Total.Migration.RetireesIn,7);
        Assert.Equal(0,moved.Changes.Sum(c=>c.Net),7);

        // Shop access alone cannot justify dropping the family's jobs.
        var feasible=Run(home,1801,true,95,familyCommute:5400);
        var tooFar=Run(home,1801,true,95,familyCommute:5401);
        Assert.Equal(95,feasible.Plan.Limited.Assigned[0],6);
        Assert.Equal(0,feasible.Growth!.Apply(0,home).RetirementWait.Relatives,7);
        // Survival changes the working-age fraction slightly. Couples with
        // neither adult employed are still free to move to the shops.
        double inactive=1-95/tooFar.Census![0]!.Homes.Adults;
        Assert.Equal(guests*(1-inactive*inactive),tooFar.Growth!.Apply(0,home).RetirementWait.Relatives,7);
    }

    [Fact]
    public void FamilyMovesBeforeRetirementExits()
    {
        // Hosts become old enough for relatives this turn. Independent
        // retirees have already waited, and a younger cohort just retired.
        var ages=new double[2*PopulationProfile.Ages];
        ages[24]=.95;
        ages[64]=.006;
        ages[70]=.044;
        var home=Homes(1) with { Population=new(2020,ages),RetirementWait=new(4.4*.45,4.4*.55) };
        var baseline=Run(home,1801,vacancies:95,familyCommute:1200);
        // The alternative near shops is affordable only with family wages.
        var quote=new RentQuote(100,.8,null,.8,0);
        var census=baseline.Census![0]! with { Rents=new(null,null,quote,0,0,default,0) };
        var prior=new BlockEmployment(2020,0,0,0,0,0,0,null,Census:census);
        var moved=Run(home,1801,true,95,familyCommute:1200,alternativeHistory:prior);
        var profile=moved.Population![0]!;
        var growth=moved.Growth!;
        var m=growth.Changes[0].Migration;
        double seniors=100*profile.Share(65,PopulationProfile.Ages);
        double old=100*profile.Share(67,PopulationProfile.Ages);
        Assert.True(m.RetireesMoved>0);
        Assert.True(baseline.Growth!.Changes[0].Migration.RetireesLeft>m.RetireesLeft);
        Assert.Equal(old*(1-m.RetireesMoved/seniors),m.RetireesLeft,7);
        Assert.Equal(seniors,m.RetireesMoved+m.RetireesWaiting+m.RetireesLeft,7);
        var after=growth.Apply(0,home);
        Assert.Equal(m.RetireesWaiting,after.RetirementWait.Total,7);
        Assert.Equal(m.RetireesWaiting,after.Residents*after.Population!.Share(65,67),7);
        Assert.Equal(0,after.Population.Share(67,PopulationProfile.Ages),7);
        Assert.Equal(-m.RetireesLeft,growth.Changes.Sum(c=>c.Net),7);
    }

    [Fact]
    public void WholeRetiredCohortMoves()
    {
        var shares=new double[2*PopulationProfile.Ages];
        shares[64]=.031;
        shares[72]=.046;
        shares[30]=1-shares[64]-shares[72];
        var home=Homes(1) with { Population=new(2020,shares) };
        var options=Enumerable.Range(1,17).Select(i=>(i,120d,120d)).ToArray();
        var turn=Run(home,1801,options:options);
        var g=turn.Growth!;
        var remaining=g.Apply(0,home);
        var old=100*turn.Population![0]!.Share(65,PopulationProfile.Ages);
        Assert.InRange(old,1,10);
        Assert.Equal(old,g.Changes[0].Migration.RetireesMoved,7);
        Assert.Equal(old,g.Total.Migration.RetireesIn,7);
        Assert.Equal(0,remaining.Population!.Share(65,PopulationProfile.Ages),7);
        Assert.Equal(1,remaining.Population!.Share(0,PopulationProfile.Ages),7);
        Assert.Equal(0,g.Changes.Sum(c=>c.Net),7);
    }

    [Fact]
    public void NewRetireesGetTheirOwnGracePeriod()
    {
        var shares=new double[2*PopulationProfile.Ages];
        shares[62]=shares[72]=.5;
        var home=Homes(1) with { Population=new PopulationProfile(2020,shares) };
        var one=Run(home,1801).Growth!.Apply(0,home);
        var two=Run(one,1801);
        double older=100*two.Population![0]!.Share(67,PopulationProfile.Ages);
        Assert.InRange(older,40,60);
        Assert.Equal(older,two.Growth!.Total.Migration.RetireesLeft,7);
        Assert.Equal(100-older,two.Growth.Total.Migration.RetireesWaiting,7);
        Assert.Equal(1,two.Growth.Apply(0,one).Population!.Share(65,67),7);
    }

    [Fact]
    public void Retirement()
    {
        var home=Homes(1);
        var thin=home with { ZonedHomes=50,ZonedBySize=new(0,0,50),BuiltResidents=50,Residents=50 };
        var withoutShop=Run(thin,1801).Growth!;
        Assert.Equal(0,withoutShop.Changes[0].HomesBuilt);
        Assert.Equal(50,withoutShop.Changes[0].Migration.RetireesWaiting,7);
        var first=Run(home,1801);
        Assert.Equal(1801,first.Plan.ShoppingAccess(0)!.Value.NearestSeconds);
        var waiting=first.Growth!.Apply(0,home);
        Assert.Equal(100,waiting.RetirementWait.Total,7);
        Assert.Equal(100,waiting.Residents,7);
        var fail=Run(waiting,1801).Growth!;
        Assert.Equal(100,fail.Total.Migration.RetireesLeft,7);
        Assert.Equal(-100,fail.Changes[0].Net,7);
        Assert.Equal(0,fail.Apply(0,waiting).Residents,7);
        Assert.Equal(0,fail.Total.NewWorkers);
        // Preserve the original GP-074 price control. Under 9D.5, the
        // access premium at this block can also price out single retirees.
        var restored=Run(waiting,1800,policy:HousingPolicy.Legacy).Growth!;
        Assert.Equal(0,restored.Total.Migration.RetireesLeft);
        Assert.Equal(0,restored.Apply(0,waiting).RetirementWait.Total);
        var live=Run(waiting,1800);
        Assert.True(live.Census![0]!.Rents!.Family!.Ask>.174);
        Assert.Equal(live.Census[0]!.Homes.SoloRetirees,live.Growth!.Total.Migration.RetireesLeft,7);
        var cheap=first.Census![0]! with { Rents=new(null,null,new(100,.16,.16,.16,0),0,0,default,0) };
        var affordable=waiting with { Last=new(2022,0,0,0,0,0,0,null,Census:cheap) };
        Assert.Equal(0,Run(affordable,1800).Growth!.Total.Migration.RetireesLeft);
        Assert.Equal(100,Run(affordable,1801).Growth!.Total.Migration.RetireesLeft,7);
        Assert.Equal(100,Run(waiting,1800,staffed:false).Growth!.Total.Migration.RetireesLeft,7);
        Assert.Null(DevelopmentPlan.RetailAccess(new RetailReach(null,0,0,12)));
        var expensive=new RentQuote(100,1,1,1,0);
        var census=first.Census![0]! with { Rents=new(null,null,expensive,0,0,default,0) };
        var costly=waiting with { Last=new(2022,0,0,0,0,0,0,null,Census:census) };
        Assert.Equal(100,Run(costly,300).Growth!.Total.Migration.RetireesLeft,7);
        var move=Run(waiting,1801,alternative:true).Growth!;
        Assert.Equal(10,move.Total.Migration.RetireesMoved,7);
        Assert.Equal(0,move.Total.Migration.RetireesLeft);
        Assert.Equal(90,move.Total.Migration.RetireesWaiting,7);
        var moved=move.Apply(2,Homes(0));
        Assert.Equal(10,moved.Residents,7);
        Assert.Equal(1,moved.Population!.Share(65,101),7);
        Assert.Equal(0,moved.Labour!.Share);
        Assert.Equal(0,moved.RetirementWait.Total);
        Assert.Equal(0,move.Changes.Sum(c=>c.Net),7);
    }
}
