using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class SharingStudy
{
    [TrafficBenchmark]
    public void UniformYears()
    {
        Run("responsive",true);
        Run("age-only",false);
    }

    [TrafficBenchmark]
    public void HousingMarketBaseline() => Run("baseline",true);

    [TrafficBenchmark]
    public void HousingMarketSmooth() => Run("smooth",true,HousingPolicy.Smooth);

    [TrafficBenchmark]
    public void HousingMarketSplit() => Run("split",true,HousingPolicy.Subdivide);

    [TrafficBenchmark]
    public void VacancyYears() => Run("chains",true,HousingPolicy.VacancyChains);

    [TrafficBenchmark]
    public void BusinessYears() => Run("business",true,HousingPolicy.Equity,2);

    [TrafficBenchmark]
    public void ParameterParity() => Run("parity",true,HousingPolicy.Equity,2,verifyV1:true);

    // Check access to any open job before competition as well as the actual
    // eight-employer shortlist. The same opening may be visible to many homes.
    private static object Access(EmploymentFeedback turn,CityDocument city,HousingPolicy policy)
    {
        var g=turn.Growth!;
        var plan=turn.Plan;
        var seed=PopulationStructure.Seed(city.Year)!;
        double size=HouseholdMix.PeoplePerHome(seed);
        double earners=size*Math.Min(Math.Clamp(plan.Settings.EmployedResidentPercent/100,0,1),seed.Share(18,65));
        double vacant=0,work=0,shops=0,both=0,afford=0,shortlist=0,offeredWork=0,offeredFit=0,offeredShort=0;
        double exitsNearShops=0,solo=0,couple=0,eligible=0;
        var entry=g.EntryMarket;
        double openAccess=0,localAccess=0,freeAccess=0,over=0,missing=0,isolated=0,parking=0,noJobs=0;
        double pending=0,converted=0, small=0;
        for (int h=0;h<entry.Length;h++)
        {
            if (turn.Census![h] is not { Value: { } value } report) continue;
            var stock=city.Placements[h].Stock!;
            var supply=entry[h];
            pending+=stock.Division.Pending;
            converted+=stock.Division.Count;
            bool retail=DevelopmentPlan.RetailAccess(plan.ShoppingAccess(h))==true;
            if (retail) exitsNearShops+=g.Changes[h].Migration.RetireesLeft;
            var units=stock.BuiltBySize!.Value;
            var empty=units+stock.OccupiedBySize!.Value.Scale(-1);
            if (HomeDivision.Eligible(value.AreaM2.Family)) eligible+=empty.Family;
            small+=units.Compact+units.Standard;
            var ask=value.Asks(report.Rents,policy);
            if (report.Land?.FirstAsks is { } first)
                ask=new(first.Compact>0 ? first.Compact : ask.Compact,first.Standard>0 ? first.Standard : ask.Standard,
                    first.Family>0 ? first.Family : ask.Family);
            double Within(double limit)=>(ask.Compact<=limit+1e-12 ? empty.Compact : 0)
                +(ask.Standard<=limit+1e-12 ? empty.Standard : 0)+(ask.Family<=limit+1e-12 ? empty.Family : 0);
            vacant+=empty.Total;
            // Optimistic income ceilings, before competition. Couples
            // also require a standard or family home.
            if (retail)
            {
                shops+=empty.Total;
                solo+=Within(.174);
                couple+=(ask.Standard<=.348+1e-12 ? empty.Standard : 0)+(ask.Family<=.348+1e-12 ? empty.Family : 0);
            }
            var terms=BudgetTerms.For(plan.Economy![h],plan.Settings.WorkplaceAttendancePercent);
            bool feasible=false;
            double budget=0,near=0;
            foreach (bool existing in new[]{true,false})
            {
                int rank=0;
                foreach (var j in Enumerable.Range(0,entry.Length)
                    .Where(j=>(existing ? entry[j].Vacant : entry[j].Planned).Total>1e-8 &&
                        plan.Cost(h,j).Eligibility==WorkEligibility.Feasible && plan.Parcels[h].Parking?.WorkerShare!=0 &&
                        plan.Parcels[j].Parking?.JobShare!=0).OrderBy(j=>plan.Cost(h,j).Total))
                {
                    rank++;
                    feasible=true;
                    var sectors=existing ? entry[j].Active : entry[j].Release;
                    double premium=sectors.Total>0 ? (plan.Economy[j].OfficePay-1)*sectors.Office/sectors.Total : 0;
                    for (int q=0;q<Levels.Count;q++)
                    {
                        if ((existing ? entry[j].Vacant : entry[j].Planned)[q]<=1e-8) continue;
                        double limit=DevelopmentPlan.EntryLimit(terms,earners,QualificationPlan.Pay[q]*(1+premium),size);
                        budget=Math.Max(budget,limit);
                        if (rank<=8) near=Math.Max(near,limit);
                    }
                }
            }
            if (!feasible)
            {
                var costs=Enumerable.Range(0,entry.Length).Where(j=>entry[j].Vacant.Total>1e-8 || entry[j].Planned.Total>1e-8)
                    .Select(j=>plan.Cost(h,j).Eligibility).ToArray();
                if (costs.Length==0) noJobs+=supply.Offered;
                else if (costs.Contains(WorkEligibility.Feasible)) parking+=supply.Offered;
                else if (costs.Any(e=>e is WorkEligibility.Uncertain or WorkEligibility.NotMeasured)) missing+=supply.Offered;
                else if (costs.Contains(WorkEligibility.OverBudget)) over+=supply.Offered;
                else isolated+=supply.Offered;
                continue;
            }
            openAccess+=supply.BeforeLocal;
            localAccess+=supply.BeforeMoves;
            freeAccess+=supply.BuiltFree;
            work+=empty.Total;
            if (retail) both+=empty.Total;
            afford+=Within(budget);
            shortlist+=Within(near);
            offeredWork+=supply.Offered;
            double Fit(double limit)=>(ask.Compact<=limit+1e-12 ? supply.Free.Compact : 0)
                +(ask.Standard<=limit+1e-12 ? supply.Free.Standard : 0)+(ask.Family<=limit+1e-12 ? supply.Free.Family : 0);
            offeredFit+=Fit(budget);
            offeredShort+=Fit(near);
        }
        if (g.Total.Chain.Offered==0 && g.Total.EntryBarriers is { } barriers)
        {
            Assert.Equal(over,barriers.OverBudget,1e-5);
            Assert.Equal(isolated,barriers.Unreachable,1e-5);
            Assert.Equal(noJobs,barriers.NoJobs,1e-5);
            Assert.Equal(missing,barriers.Uncertain,1e-5);
            Assert.Equal(parking,barriers.Parking,1e-5);
            Assert.Equal(offeredWork,barriers.NoAffordableOffer,1e-5);
            Assert.Equal(barriers.Offered,over+isolated+noJobs+missing+parking+offeredWork,1e-5);
        }
        Assert.Equal(city.Placements.Sum(p=>p.Stock!.BuiltHomes ?? 0)-g.Total.Households!.Value.Occupied,vacant,1e-5);
        return new {openAccess,localAccess,freeAccess,over,missing,isolated,parking,noJobs,pending,converted,small,vacant,work,shops,both,afford,shortlist,exitsNearShops,solo,couple,eligible,
            start=turn.Census!.Sum(r=>r?.Housing?.Vacant ?? 0),builtFree=entry.Sum(s=>s.BuiltFree),
            offered=entry.Sum(s=>s.Offered),offeredWork,offeredFit,offeredShort,
            jobs=entry.Sum(s=>s.Vacant.Total),planned=entry.Sum(s=>s.Planned.Total)};
    }

    private static void Run(string name,bool responsive,HousingPolicy policy=HousingPolicy.Legacy,int turns=8,bool verifyV1=false)
    {
        string data=Path.Combine(TrafficStudy.ProjectRoot,"data");
        using var catalog=JsonDocument.Parse(File.ReadAllText(Path.Combine(data,"maps.json")));
        var map=catalog.RootElement.GetProperty("maps").EnumerateArray().Single(m=>m.GetProperty("name").GetString()=="Uniform zoning");
        var folder=Path.Combine(data,"maps",map.GetProperty("id").GetString()!);
        string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"city.json"))));
        string hash=Hash();
        Directory.CreateDirectory(TrafficStudy.Folder);
        {
            Assert.Equal(hash,Hash());
            var session=ProjectStore.Load(data).Session;
            var (city,_,warnings)=ProjectStore.ReadOpenCity(folder,session.Library);
            Assert.Empty(warnings);
            session.AdoptCity(city);
            var results=new List<object>();
            for (int i=0;i<turns;i++)
            {
                double jobs=city.Placements.Sum(p=>p.Stock!.ActiveJobs.Total);
                double before=city.Placements.Sum(p=>p.Stock!.Residents);
                double built=city.Placements.Sum(p=>p.Stock!.BuiltHomes ?? 0);
                long initial=GC.GetAllocatedBytesForCurrentThread();
                var clock=Stopwatch.StartNew();
                var snapshot=new TurnSnapshot(city,session.Library,freezeNaturalChange:false,rentResponsive:responsive,housing:policy,
                    businessDecisions:policy==HousingPolicy.Equity,shoppingFeedback:false);
                var turn=snapshot.Calculate(networkMode:NetworkMode.Spillback,fractional:true,evolve:true);
                Assert.True(snapshot.Commit(session,turn));
                clock.Stop();
                long bytes=GC.GetAllocatedBytesForCurrentThread()-initial;
                var growth=turn.Growth!;
                var g=growth.Total;
                var h=city.Placements.Aggregate(default(HouseholdCounts),(sum,p)=>sum+p.Stock!.Counts);
                var c=turn.Plan.Congestion!;
                var rents=RentSummary.Sum(turn.Census!);
                var living=LivingSummary.Sum(turn.Census!);
                double homes=city.Placements.Sum(p=>p.Stock!.BuiltHomes ?? 0);
                double exits=growth.Changes.Sum(b=>b.Exits);
                var rows=turn.Census!.Select((report,index)=>new { index,report?.Rents?.MeanAsk,
                    report?.Rents?.Units,report?.Rents?.Compact?.Ask,
                    standard=report?.Rents?.Standard?.Ask,family=report?.Rents?.Family?.Ask,
                    count=growth.Changes[index].Households,growth.Changes[index].HomesBuilt,
                    growth.Changes[index].HomesRemoved,growth.Changes[index].Chain,growth.Changes[index].Arrivals }).ToArray();
                var metrics=new { access=Access(turn,city,policy),city.Year,blocks=rows.Length,before,exits,h.Residents,h.Potential,h.Shared,
                    h.AdditionalSharing,h.Demand,h.Households,h.PeoplePerHousehold,h.UnknownInventory,
                    shortage=h.Sharing,homes,vacant=homes-h.Households,rents,living.SizeShortage,
                    g.HomesBuilt,g.HomesRemoved,g.HomesSplit,g.HomesAtRisk,g.Moved,g.Arrivals,g.NewWorkers,g.Chain,g.Migration,g.Vital,
                    g.Openings,g.Business,jobs=growth.Changes.Sum(b=>b.EndJobs),turn.Review,unmatched=turn.Plan.Limited.Unmatched.Sum(),
                    turn.Settled,turn.Warm,rounds=turn.Rounds.Length,turn.Stability,c.Unsettled,c.Periods,
                    c.Outstanding,c.ResidualOffers,c.Deferred,c.MaxServiceExcess,seconds=clock.Elapsed.TotalSeconds,
                    turn.GrowthSeconds,bytes,peak=Process.GetCurrentProcess().PeakWorkingSet64 };
                BehaviourTests.Verify(turn);
                if (policy>=HousingPolicy.VacancyChains)
                {
                    Assert.Equal("A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C",hash);
                    if (policy==HousingPolicy.Equity)
                    {
                        var business=g.Business!;
                        var d=business.Decisions!;
                        Assert.Equal(d.MovedIn.Commercial,d.MovedOut.Commercial,1e-6);
                        Assert.Equal(d.MovedIn.Office,d.MovedOut.Office,1e-6);
                        Assert.InRange(d.MovedIn.Total,0,g.Openings+1e-6);
                        Assert.InRange(d.LossCuts.Total,0,business.Closed+1e-6);
                    }
                    Assert.InRange(g.NewWorkers,0,Math.Max(100,DevelopmentPlan.EntryRate*
                        Math.Max(turn.Plan.Workforce.Sum(),turn.Plan.Jobs.Sum()))+1e-5);
                    Assert.InRange(g.Chain.NewPositions,0,g.Openings+1e-5);
                    Assert.InRange(g.Chain.Workers,0,g.NewWorkers+1e-5);
                    foreach (var b in growth.Changes)
                    {
                        Assert.InRange(b.Chain.Taken,0,b.Chain.Offered+1e-6);
                        Assert.InRange(b.Chain.Arrivals,0,b.Arrivals+1e-6);
                        if (b.Chain.Taken>0) Assert.InRange(b.Households!.Value.Sharing,0,1e-5);
                    }
                }
                Assert.Equal(jobs+g.Openings-(g.Business?.Closed ?? 0),city.Placements.Sum(p=>p.Stock!.ActiveJobs.Total),1e-5);
                Assert.Equal(g.Households,h);
                Assert.Equal(before+g.Vital.Net+g.Arrivals-exits,h.Residents,1e-5);
                Assert.Equal(h.Demand,h.Households+h.Sharing,1e-5);
                Assert.Equal(built+g.HomesBuilt+g.HomesSplit-g.HomesRemoved,homes,1e-5);
                Assert.Equal(turn.Census!.Sum(r=>r?.Land?.Before ?? 0),turn.Rounds[^1].Outcomes!.CoveredRent!.Value,1e-6);
                Assert.InRange(c.MaxServiceExcess,0,1e-7);
                if (!responsive) Assert.Equal(0,h.AdditionalSharing);
                Assert.Equal(hash,Hash());
                if (policy==HousingPolicy.Equity)
                {
                    var outcome=OutcomeFingerprint.Capture(city,turn);
                    File.WriteAllText(Path.Combine(TrafficStudy.Folder,$"{name}-{city.Year}-outcome.json"),
                        JsonSerializer.Serialize(outcome));
                    if (verifyV1)
                    {
                        var fixture=ParameterTests.Baseline();
                        Assert.Equal(fixture.GetProperty("openingHash").GetString(),hash);
                        var expected=fixture.GetProperty("years").GetProperty(city.Year.ToString());
                        Assert.Equal(expected.Deserialize<OutcomeFingerprint>(),outcome);
                    }
                }
                results.Add(metrics);
                File.WriteAllText(Path.Combine(TrafficStudy.Folder,$"{name}-{city.Year}.json"),JsonSerializer.Serialize(rows));
                File.WriteAllText(Path.Combine(TrafficStudy.Folder,name+".json"),
                    JsonSerializer.Serialize(new {hash,responsive,turn.Parameters,results},new JsonSerializerOptions{WriteIndented=true}));
            }
        }
    }
}
