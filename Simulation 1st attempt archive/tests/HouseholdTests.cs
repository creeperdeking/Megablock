using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class HouseholdTests
{
    private static readonly Levels Equal = new(.2,.2,.2,.2,.2);
    private static readonly Levels Bottom = new(1,0,0,0,0);
    private static readonly Levels Top = new(0,0,0,0,1);

    private static TrafficParcel Site(double people,double jobs,Levels workers,Levels required) =>
        new(0,0,1,1,people,jobs,0) { Qualifications=new(workers,required,required,required) };

    [Fact]
    public void Composition()
    {
        var seed = PopulationStructure.Seed(2020)!;
        var a = HouseholdMix.Estimate(seed,10000,0);
        var b = HouseholdMix.Estimate(seed,10000,.25);
        Assert.Equal(10000,a.Residents,7);
        Assert.Equal(a.Residents,b.Residents,7);
        Assert.Equal(a.Youth,b.Youth);
        Assert.Equal(a.Together*.25,b.Apart,7);
        Assert.Equal(b.Apart,b.Homes-a.Homes,7);
        Assert.True(a.Retirees>0 && a.Couples>0 && a.Singles>0);
        var early = PopulationStructure.Seed(1866)!;
        Assert.True(HouseholdMix.Estimate(early,10000).Youth>a.Youth);
        var one = new double[202];
        one[17]=1;
        var cohort = new PopulationProfile(2020,one);
        var aged = PopulationStructure.Advance(cohort,2022);
        Assert.Equal(1,aged.Share(19,20),9);
        Assert.Equal(1,cohort.Share(17,18));
        Assert.Equal(.5,aged.AddResidents(50,100).Share(19,20)-.5*PopulationStructure.Seed(2022)!.Share(19,20),8);
        var after = seed.AfterExits(1000,100);
        Assert.Equal(1000*seed.Share(0,18),900*after.Share(0,18),7);
        Assert.Equal(1000*seed.Share(18,65)-100,900*after.Share(18,65),7);
    }

    [Fact]
    public void Income()
    {
        var homes = new HouseholdMix(0,0,0,0,100,0,0,0);
        var active = new SkillEmployment(Equal*100,Equal*100,Equal*100,Equal*100,QualificationPlan.Pay*20);
        var now = HouseholdIncome.Estimate(homes,active,2020,null);
        Assert.Equal(100,now.Classes.Total,7);
        Assert.Equal(now.Current,now.Permanent,7);
        Assert.True(now.Labour>0 && now.Capital>0);
        var loss = HouseholdIncome.Estimate(homes,active with { Employed=default,Earnings=default },2020,now.Memory);
        Assert.Equal(0,loss.Labour);
        Assert.True(loss.Transfers>0);
        Assert.Equal(now.Permanent*.6 + loss.Current*.4,loss.Permanent,7);
        Assert.True(loss.Permanent>loss.Current);
        var retired = HouseholdIncome.Estimate(new(0,0,0,0,0,100,0,0),
            new(default,default,default,default,default),2020,null);
        Assert.Equal(0,retired.Labour);
        Assert.True(retired.Transfers>0);
        Assert.Equal(100,retired.Classes.Total,7);
    }

    [Fact]
    public void Persistence()
    {
        var session = new EditorSession(new CityDocument(512,512) { Year=1980 });
        var city = session.City;
        var block = session.CreateTemplate("Centre",256);
        block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
        block.AddZoneMark(64,120,BuildingUse.Residential,4,"homes",.02f);
        block.AddZoneMark(64,136,BuildingUse.Office,4,"jobs",0,.01f);
        TemplateMath.RecomputeAll(session.Library);
        Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,block.Id,0,0,out _));
        var old = city.Placements.Single().Stock!;
        session.SetStock(old.Id,1,1,1,1,new(0,0,Equal,Equal));
        var input = new TurnSnapshot(city,session.Library);
        var preview = input.Calculate();
        Assert.Null(city.Placements.Single().Stock!.Population);
        Assert.Equal(preview.Census![0],input.Calculate().Census![0]);
        Assert.True(input.Commit(session,preview));
        Assert.False(input.Commit(session,preview));
        var saved = city.Placements.Single().Stock!;
        Assert.Equal(1982,saved.Population!.Year);
        Assert.Equal(saved.Last!.Economy!.ResidentPayTotal,saved.Last.Census!.Income.Labour,7);
        Assert.Equal(saved.Residents,saved.Last.Census.Homes.Residents,7);
        Assert.True(saved.Last.Census.Income.Labour>0);
        var path = Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            ProjectStore.Save(session,path);
            session = ProjectStore.Load(path).Session;
            city = session.City;
            Assert.Equal(saved,city.Placements.Single().Stock);
            session.SetStock(saved.Id,1,1,1,0);
            var next = new TurnSnapshot(city,session.Library);
            var loss = next.Calculate();
            Assert.Equal(0,loss.Census![0]!.Income.Labour);
            Assert.True(loss.Census[0]!.Income.Permanent>loss.Census[0]!.Income.Current);
            Assert.True(next.Commit(session,loss));
            Assert.Equal(1984,city.Placements[0].Stock!.Population!.Year);
            Assert.True(PopulationProfile.TryCity(city,(long)Math.Round(saved.Residents),out var bands));
            Assert.Equal((long)Math.Round(saved.Residents),bands.Sum(b=>b.Total));
            session.SetStock(saved.Id,1,1,1,1,new(0,0,Bottom,Top));
            var mismatch = new TurnSnapshot(city,session.Library).Calculate();
            Assert.Equal(0,mismatch.Plan.Limited.Assigned.Sum());
            Assert.Equal(0,mismatch.Departures[0].Total);
            Assert.Equal(0,mismatch.Census![0]!.Income.Labour);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }

    [Fact]
    public void Hiring()
    {
        var s = new TrafficSettings { EmployedResidentPercent=100 };
        var job = Site(100,100,Equal,Equal);
        WorkAccess Match(TrafficParcel site) => new([site],s,[[1800]],[[3600]]);
        var a = Match(job);
        var levels = a.Limited.BySkill![0];
        Assert.Equal(60,a.JobsFrom[0].InRange,7);
        Assert.Single(a.Limited.Workplaces[0]);
        for (int q=0;q<5;q++)
        {
            Assert.Equal(20,levels.Filled[q],7);
            Assert.Equal(20,levels.Employed[q],7);
        }
        var high = Match(Site(100,100,Equal,Top));
        Assert.Equal(20,high.Limited.Assigned[0],7);
        Assert.Equal(80,high.Limited.Vacant[0],7);
        Assert.Equal(0,high.Limited.BySkill![0].Employed.Unskilled);
        Assert.Equal(80,QualificationGap.City(high.Limited.BySkill).Vacancies,7);
        var low = Match(Site(100,100,Top,Equal));
        Assert.Equal(100,low.Limited.Assigned[0],7);
    }

    [Fact]
    public void Screen()
    {
        var s = new TrafficSettings { EmployedResidentPercent=100 };
        TrafficParcel[] sites = [Site(100,0,Equal,Bottom),Site(0,1,Bottom,Top),
            Site(0,10,Bottom,new(0,0,1,0,0)),Site(0,10,Bottom,new(0,1,0,0,0))];
        double[][] am = [[0,1800,1800,double.PositiveInfinity],[],[],[]];
        double[][] pm = [[0,3600,3601,0],[],[],[]];
        var r = WorkerDeparture.Screen(sites,am,pm,s,default);
        Assert.Equal(20,r.Exits[0].NoReturnPath,7);
        Assert.Equal(40,r.Exits[0].TooFar,7);
        Assert.Equal(40,r.Remaining[0].Population,7);
        Assert.Equal(.5,r.Remaining[0].Qualifications!.Workers.Unskilled,7);
        Assert.Equal(.5,r.Remaining[0].Qualifications!.Workers.VeryHigh,7);
        Assert.Equal(0,WorkerDeparture.Screen(r.Remaining,am,pm,s,default).Exits[0].Total);
        pm[0][2] = double.NaN;
        Assert.Equal(20,WorkerDeparture.Screen(sites,am,pm,s,default).Exits[0].Total,7);
    }

    [Fact]
    public void SharedQueue()
    {
        var settings = new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,
            WorkCarModePercent=100,WorkOccupantsPerVehicle=1,ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.ToWork,1,0,6);
        Array.Fill(settings.FromWork,1,72,6);
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,1800),(1,0,100,10,10000)],
            [(0,0),(1,1)],2,10,90);
        TrafficParcel[] sites = [Site(3600,0,Equal,Equal),Site(0,3600,Equal,Equal)];
        BlockStock[] stocks = [BlockStock.Full(new(0,3600,0,0),2020),BlockStock.Full(new(0,0,3600,0,3600),2020)];
        var plan = EmploymentFeedback.Solve(graph,sites,settings,cityTurn:true,stocks:stocks,networkMode:NetworkMode.Queued);
        Assert.Equal(2100,plan.Review!.Filled,6);
        Assert.Equal(0,plan.Review.Queue!.EndBacklog,7);
        Assert.Single(plan.Plan.Limited.Workplaces[0]);
        Assert.Equal(2100,plan.Plan.Limited.BySkill![0].Employed.Total,6);
        Assert.Equal(0,plan.Plan.Limited.BySkill[1].Filled.Unskilled);
        Assert.All(plan.Rounds,r=>Assert.InRange(r.ReservationExcess,0,1e-7));
    }

    [Fact]
    public void Sectors()
    {
        var stock = BlockStock.Full(new(0,100,100,0,60,40),2020);
        var q = QualificationPlan.For(stock,2020,PopulationStructure.Seed(2020),100);
        Assert.True(q.Office.VeryHigh>q.Retail.VeryHigh);
        Assert.True(q.Office.Unskilled<q.Retail.Unskilled);
        var site = Site(100,100,Bottom,q.Required) with { Qualifications=q with { Workers=Bottom } };
        var s = new TrafficSettings { EmployedResidentPercent=100 };
        var start = new WorkAccess([site],s,[[60]],[[60]],feedback:true);
        var market = new Market(start,[stock],[[60]],[[60]],default);
        var a = new WorkAccess([site],s,[[60]],[[60]],feedback:true,market:market);
        var e = a.Economy![0];
        Assert.Equal(60*q.Office.Unskilled,e.OfficeFilled,7);
        Assert.Equal(40*q.Retail.Unskilled,e.RetailFilled,7);
        Assert.Equal((e.OfficeFilled*e.OfficePay+e.RetailFilled)*QualificationPlan.Pay.Unskilled,e.ResidentPayTotal,7);
        Assert.Equal(e.ResidentPayTotal,a.Limited.BySkill![0].Earnings.Total,7);
    }

    [Fact]
    public void RefilledHomes()
    {
        var city = new CityDocument(512,512) { Year=2020 };
        var session = new EditorSession(city);
        var block = session.CreateTemplate("Homes",256);
        block.ApplyStats(new(0,200,0,0));
        var stock = BlockStock.Full(block.Stats,city.Year) with
        {
            Residents=100, Labour=new(.25,50,Top), Skills=new(0,0,Bottom,null)
        };
        city.Placements.Add(new(block.Id,0,0) { Stock=stock });
        session.SetStock(stock.Id,1,1,1,1);
        var sites = TurnSnapshot.PlanningSites(city,TrafficDemand.CaptureParcels(city,session.Library));
        var p = Assert.Single(sites);
        Assert.Equal(75,p.Workers(.5),7);
        Assert.Equal(25,p.Workers(.5)*p.Qualifications!.Workers.VeryHigh,7);
        Assert.Equal(50,p.Workers(.5)*p.Qualifications.Workers.Unskilled,7);
        session.SetStock(stock.Id,1,1,1,1,new(0,0,Equal,null));
        Assert.Null(city.Placements[0].Stock!.Labour!.Remaining);
        Assert.Throws<ArgumentOutOfRangeException>(()=>
            session.SetStock(stock.Id,1,1,1,1,new(0,0,new(-1,0,0,0,2),null)));
    }

    [Fact]
    public void AutomaticAndLegacy()
    {
        var stock = BlockStock.Full(new(0,100,100,0,100),2020);
        var old = QualificationPlan.For(stock,1866,PopulationStructure.Seed(1866),50);
        var modern = QualificationPlan.For(stock,2020,PopulationStructure.Seed(2020),50);
        Assert.True(modern.Workers.High>old.Workers.High);
        Assert.True(modern.Required.VeryHigh>old.Required.VeryHigh);
        var legacy = QualificationPlan.For(stock with { Skills=new(.2,.6) },2020,null,50);
        var s = new TrafficSettings { EmployedResidentPercent=100 };
        var site = Site(100,100,Equal,Equal) with { Qualifications=legacy };
        var a = new WorkAccess([site],s,[[100]],[[100]]);
        Assert.Equal(52,a.JobsFrom[0].InRange,7);
        Assert.Equal(60,a.Limited.Assigned[0],7);
        Assert.Equal(20,a.Limited.BySkill![0].Employed.VeryHigh,7);
        Assert.Equal(20,a.Limited.BySkill[0].Filled.VeryHigh,7);
    }

    [Fact]
    public void MetropolitanSkillGap()
    {
        // GP-062 sector totals, with the road network removed from the comparison.
        var stock = BlockStock.Full(new(0,10000000,5000000,0,4640000,360000),2020);
        var p = QualificationPlan.For(stock,2020,PopulationStructure.Seed(2020),50);
        var gap = QualificationGap.City([new(p.Workers*5e6,default,p.Required*5e6,default,default)]);
        Assert.Equal(3,gap.Minimum);
        Assert.Equal(2816400,gap.Required,6);
        Assert.InRange(gap.Available,1619800,1619900);
        Assert.InRange(gap.Vacancies,1196500,1196600);
        // A shortage at two adjacent thresholds counts only once.
        var scarce = QualificationGap.City([new(Bottom*100,default,new(0,0,20,50,30),default,default)]);
        Assert.Equal(100,scarce.Vacancies);
        Assert.Equal(2,scarce.Minimum);
    }

    [TrafficBenchmark]
    public void Metropolis() => Measure(false);

    [TrafficBenchmark]
    public void BudgetMetropolis() => Measure(true);

    [TrafficBenchmark]
    public void RentMetropolis() => Measure(true,checkRents:true);

    [TrafficBenchmark]
    public void GrowthMetropolis() => Measure(true,checkRents:true,evolve:true);

    [TrafficBenchmark]
    public void VitalMetropolis() => Measure(true,checkRents:true,evolve:true,vitals:true);

    private static void Measure(bool sized,bool checkRents=false,bool evolve=false,bool vitals=false)
    {
        var city = new CityDocument(12800,10240) { Year=2020 };
        var session = new EditorSession(city);
        for (int i=0;i<2000;i++)
        {
            int x=i%50, y=i/50;
            bool home = (x+y)%2==0;
            int retail = !home && x%5==2 && y%4<2 ? 3600 : 0;
            int office = home ? 0 : 4640;
            string id = home ? "home" : retail>0 ? "mixed" : "office";
            if (session.Library.Find(id)==null)
            {
                var design = new BlockTemplate(id,id,256,256);
                double f=evolve ? 1.25 : 1;
                design.ApplyStats(new(0,home?10000*f:0,(office+retail)*f,0,office*f,retail*f,
                    CommercialFloorM2:retail*20*f,Dwellings:home?4000*f:0,
                    DwellingsBySize:sized && home ? new HomeMix(1600,1400,1000).Scale(f) : null));
                session.Library.Add(design);
            }
            city.Placements.Add(new(id,256*x,256*y));
        }
        city.Reconcile(session.Library);
        // This frozen control specifies ten million residents independently
        // of how many households a fully occupied new placement would seed.
        for (int i=0;i<city.Placements.Count;i++)
        {
            var p=city.Placements[i];
            var stock=evolve ? p.Stock!.SetShares(.8,1,.8,1) : p.Stock!;
            city.Placements[i]=p with { Stock=stock with { Residents=stock.ZonedHomes>0 ? 10000 : 0 } };
        }
        var sites = TurnSnapshot.PlanningSites(city,TrafficDemand.CaptureParcels(city,session.Library));
        Assert.Equal(10000000,sites.Sum(p=>p.Population));
        Assert.Equal(5000000,sites.Sum(p=>p.Jobs));
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { city.Year, sites, city.Traffic, sectors=city.Placements.Select(p=>p.Stock!.ActiveJobs) })));
        long start = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        var snapshot = new TurnSnapshot(city,session.Library,freezeNaturalChange:!vitals);
        var result = snapshot.Calculate(networkMode:NetworkMode.Queued,evolve:evolve);
        double solve = timer.Elapsed.TotalSeconds;
        Assert.True(snapshot.Commit(session,result));
        timer.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread()-start;
        if (vitals) BehaviourTests.Verify(result);
        var living = LivingSummary.Sum(result.Census!);
        var rents = RentSummary.Sum(result.Census!);
        var geometry = city.Placements.Select(p=>p.Stock!.ZonedBySize);
        string sizesHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(geometry)));
        var a = result.Plan;
        var c = a.Congestion!;
        var report = new { hash,result.Parameters,solve,total=timer.Elapsed.TotalSeconds,bytes,peak=Process.GetCurrentProcess().PeakWorkingSet64,
            result.Settled,result.PreparationSeconds,c.Periods,c.MaxServiceExcess,result.Rounds,result.Review,
            exits=result.Departures.Sum(d=>d.People)+(result.Growth?.Total.Migration.RetireesLeft ?? 0),
            households=result.Census!.Sum(r=>r!.Homes.Homes),
            labour=result.Census!.Sum(r=>r!.Income.Labour), sizesHash, living, rents,
            growth=result.Growth?.Total, result.GrowthSeconds, result.Behaviour,
            housing=evolve ? HomeChoiceTests.Outcomes(result) : null };
        Directory.CreateDirectory(TrafficStudy.Folder);
        File.WriteAllText(Path.Combine(TrafficStudy.Folder,vitals ? "vitals.json" : evolve ? "growth.json" : checkRents ? "rents.json" : sized ? "budgets.json" : "households.json"),
            JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        var change=report.growth?.Vital ?? default;
        Assert.Equal(1e7+change.Net+(report.growth?.Arrivals ?? 0),city.Placements.Sum(p=>p.Stock!.Residents)+report.exits,4);
        Assert.Equal(a.Limited.Assigned.Sum(),5e6-a.Limited.Vacant.Sum(),4);
        Assert.Equal(a.Economy!.Sum(b=>b.ResidentPayTotal),report.labour,4);
        Assert.All(result.Rounds,r=>Assert.InRange(r.ReservationExcess,0,1e-7));
        Assert.True(c.MaxServiceExcess<=1e-7);
        Assert.InRange(result.Review!.Queue!.EndBacklog,0,1e-7);
        if (!sized) return;
        Assert.Equal(4e6,living.Built,4);
        Assert.Equal(0,living.Vacant,4); // Household demand still exceeds all four million homes.
        Assert.Equal(0,living.UnknownInventory+living.UnknownSize+living.Missing);
        Assert.Equal(report.households,living.Budget.Count,4);
        Assert.Equal(report.households,living.Assessed,4);
        Assert.Equal(living.Unmet.Total,living.UnitShortage+living.SizeShortage,4);
        var b = living.Budget;
        Assert.Equal(b.Cash+b.Shortfall,b.Goods+b.Travel+b.HousingLimit+b.Flexible,4);
        using var baseline = JsonDocument.Parse(File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs","traffic","validation","household-results.json")));
        var before = baseline.RootElement.GetProperty("afterReuse");
        Assert.Equal(before.GetProperty("hash").GetString(),hash);
        if (vitals)
        {
            // GP-076 changes demand before hiring. GP-071 below retains all
            // its original fixed-population employment and budget checks.
            Assert.Equal(206488.2423333495,change.Births,4);
            Assert.Equal(236001.6502318194,change.Deaths,4);
            Assert.Equal(0,report.exits,4);
            Assert.Equal(0,report.growth!.Crowding,4);
            Assert.Equal(5e6+report.growth.Openings,city.Placements.Sum(p=>p.Stock!.ActiveJobs.Total),4);
            Assert.Equal(report.growth.Moved,result.Growth!.Changes.Sum(c=>c.In),4);
            Assert.All(city.Placements,p=>Assert.InRange(p.Stock!.OccupiedHomes!.Value,0,p.Stock.BuiltHomes!.Value+1e-7));
            Assert.Equal(living.Built,rents.Units,4);
            Assert.Equal(report.households,rents.Demand,4);
            Assert.Equal(rents.Demand,living.Unmet.Total+rents.ExtraGap+rents.Fit,4);
            return;
        }
        Assert.Equal(before.GetProperty("labour").GetDouble(),report.labour,4);
        var review = before.GetProperty("Review");
        Assert.Equal(review.GetProperty("Filled").GetDouble(),result.Review.Filled,4);
        Assert.Equal(review.GetProperty("UnmetShopping").GetDouble(),result.Review.UnmetShopping,4);
        Assert.Equal(review.GetProperty("MeanSeconds").GetDouble(),result.Review.MeanSeconds!.Value,4);
        if (!checkRents) return;
        using var budgets = JsonDocument.Parse(File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs","traffic","validation","budget-results.json")));
        var fixedCity = budgets.RootElement;
        Assert.Equal(fixedCity.GetProperty("hash").GetString(),hash);
        if (evolve)
        {
            Assert.True(report.growth!.Changed>0);
            Assert.Equal(5e6+report.growth.Openings,city.Placements.Sum(p=>p.Stock!.ActiveJobs.Total),4);
            Assert.Equal(report.growth.Moved,result.Growth!.Changes.Sum(c=>c.In),4);
            Assert.All(city.Placements,p=>Assert.InRange(p.Stock!.OccupiedHomes!.Value,0,p.Stock.BuiltHomes!.Value+1e-7));
        }
        else Assert.Equal(fixedCity.GetProperty("sizesHash").GetString(),sizesHash);
        Assert.Equal(fixedCity.GetProperty("living").GetProperty("Budget").Deserialize<Spending>(),b);
        foreach (var key in new[] { "Filled","UnmetShopping","MeanSeconds","Above90" })
            Assert.Equal(fixedCity.GetProperty("Review").GetProperty(key).GetDouble(),
                JsonSerializer.SerializeToElement(result.Review).GetProperty(key).GetDouble(),4);
        Assert.Equal(living.Built,rents.Units,4);
        Assert.Equal(report.households,rents.Demand,4);
        Assert.Equal(0,rents.Unassessed);
        Assert.True(rents.MeanAsk>0);
        Assert.True(rents.Fit<=rents.Units+1e-4);
        Assert.True(rents.PricedOut.Total+rents.NoType+rents.Fit<=rents.Demand+1e-4);
        Assert.Equal(rents.Demand,living.Unmet.Total+rents.ExtraGap+rents.Fit,4);
    }
}
