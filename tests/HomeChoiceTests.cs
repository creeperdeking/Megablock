using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class HomeChoiceTests
{
    private static EmploymentFeedback Trial(double area=32,double seconds=2400,double current=1200,
        CensusReport? prior=null,int alternatives=1,bool retail=false,bool build=false,double shopLeg=3000,bool responsive=true)
    {
        var home=BlockStock.Full(new(0,100,0,0,Dwellings:100,DwellingsBySize:new(100,0,0)),2020) with
            { Residents=100,Population=MigrationTests.Age(2020,32),Skills=new(1,1) };
        if (prior!=null) home=home with { Last=new(2020,0,0,0,0,0,0,null,Census:prior) };
        var job=BlockStock.Full(new(0,0,100,0,retail ? 0 : 100,retail ? 100 : 0),2020) with { Skills=new(1,1) };
        var empty=home.SetShares(build ? 0 : 1,0,0,0) with { Last=null, Population=null };
        BlockStock[] stocks=[home,job,..Enumerable.Repeat(empty,alternatives)];
        var settings=new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,ShoppingVisitsPercent=retail ? 30 : 0 };
        var parcels=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,s.ActiveJobs.Commercial*40)
            { Qualifications=QualificationPlan.For(s,2020,s.Population,100),Skills=s.Skills }).ToArray();
        int n=stocks.Length;
        var times=Enumerable.Range(0,n).Select(i=>Enumerable.Repeat(50d,n).ToArray()).ToArray();
        times[0][1]=current/2;
        for (int i=2;i<n;i++) times[i][1]=i==n-1 ? seconds/2 : (current+60)/2;
        var start=new WorkAccess(parcels,settings,times,times,feedback:true);
        var shops=times.Select(row=>row.ToArray()).ToArray();
        shops[0][1]=3000;
        shops[^1][1]=shopLeg;
        var market=new Market(start,stocks,shops,shops,default);
        var plan=new WorkAccess(parcels,settings,times,times,feedback:true,market:market);
        var result=new EmploymentFeedback(plan,new("",[]),[],false,false,0) { Departures=new WorkerDeparture[n] };
        var floor=Enumerable.Repeat<HomeMix?>(new HomeMix(3200,0,0),n).ToArray();
        floor[^1]=new HomeMix(100*area,0,0);
        return CensusReport.Project(result,stocks.Select((s,i)=>new Placement("p",i,0){Stock=s}).ToArray(),
            2022,default,evolve:true,usableFloor:floor,responsive:responsive,
            policy:responsive ? HousingPolicy.Subdivide : HousingPolicy.Legacy);
    }

    [Fact]
    public void Trade()
    {
        var baseline=Trial();
        Assert.Equal(0,baseline.Growth!.Total.Moved,7);
        var big=Trial(area:48,alternatives:12);
        var move=big.Growth!.Changes[0].Trades;
        Assert.InRange(move.Moved,1,10);
        Assert.Equal(move.Moved,move.Longer,7);
        Assert.Equal(move.Moved,big.Growth.Changes[^1].In,7);
        Assert.Equal(16,move.AreaChange/move.Moved,7);
        Assert.Equal(1200,move.TimeChange/move.Moved,7);
        Assert.Equal(100,big.Growth.Changes.Sum(c=>c.EndResidents),7);
        Assert.True(big.Census![^1]!.Land!.After>0);
        Assert.Equal(0,big.Census[^1]!.Land!.Before);
        Assert.Equal(0,Trial(area:48,seconds:5400.01).Growth!.Total.Moved);
        Assert.Equal(0,Trial(area:48,seconds:double.PositiveInfinity).Growth!.Total.Moved);
        // At 35% of hourly pay the extra space justifies 70 additional
        // minutes, including the cost of moving. The hard limit still binds.
        var edge=Trial(area:48,seconds:5400);
        Assert.Equal(WorkEligibility.Feasible,edge.Plan.Cost(2,1).Eligibility);
        Assert.True(edge.Growth!.Changes[0].Trades.Longer>0);
        var prior=baseline.Census![0]!;
        var costly=prior with { Rents=prior.Rents! with { Compact=prior.Rents!.Compact! with { Ask=.48 } } };
        // Add a rent saving to make the offer attractive on both sides of
        // the work limit. Only the inclusive 90-minute case may receive it.
        Assert.True(Trial(area:48,seconds:5400,prior:costly).Growth!.Changes[0].Trades.Longer>0);
        Assert.Equal(0,Trial(area:48,seconds:5400.01,prior:costly).Growth!.Total.Moved);
        var cheaper=Trial(prior:costly).Growth!.Changes[0].Trades;
        Assert.InRange(cheaper.Longer,1,10);
        Assert.True(cheaper.RentChange<0);
        Assert.Equal(0,cheaper.AreaChange,7);
        // Small savings are valuable on both sides of the old one-hour gate.
        var lower=Trial(current:3599,seconds:3400).Growth!.Changes[0].Trades.Moved;
        var upper=Trial(current:3601,seconds:3402).Growth!.Changes[0].Trades.Moved;
        Assert.True(lower>0);
        Assert.Equal(lower,upper,3);
    }

    [Fact]
    public void Retail()
    {
        // A vacant home is already cheaper, so isolate shopping with the
        // same staffed employer, wages, shopping demand and work times.
        var baseline=Trial(seconds:1500,retail:true);
        var r=Trial(seconds:1500,retail:true,shopLeg:60);
        Assert.Equal(baseline.Plan.Cost(2,1),r.Plan.Cost(2,1));
        Assert.Equal(baseline.Census![0]!.Income.Labour,r.Census![0]!.Income.Labour,7);
        Assert.True(r.Plan.Economy![1].VisitCapacity>0);
        Assert.True(r.Census![2]!.Value!.ShopValue>r.Census[0]!.Value!.ShopValue);
        Assert.True(r.Growth!.Changes[0].Trades.Longer>baseline.Growth!.Changes[0].Trades.Longer);
    }

    [Fact]
    public void NewConstruction()
    {
        var turn=Trial(area:48,build:true);
        var report=turn.Census![2]!;
        Assert.Null(report.Rents);
        var land=report.Land!;
        Assert.True(land.Occupied>0);
        Assert.Equal(land.After/land.Occupied,land.FirstAsks!.Value.Compact,7);
        Assert.Equal(0,land.FirstAsks.Value.Family);
        Assert.Equal(land.FirstAsks.Value.Compact,Trial(prior:report).Census![0]!.Rents!.Compact!.Previous);
    }

    [Fact]
    public void Rents()
    {
        var near=Trial(current:300).Census![0]!;
        var far=Trial(current:4800).Census![0]!;
        Assert.True(near.Value!.ReferenceRent>far.Value!.ReferenceRent);
        Assert.True(near.Rents!.Compact!.Ask>far.Rents!.Compact!.Ask);
        // The fixed-formation control isolates the original price adjustment.
        var oldNear=Trial(current:300,responsive:false).Census![0]!;
        var oldFar=Trial(current:4800,responsive:false).Census![0]!;
        var next=Trial(current:4800,prior:oldNear,responsive:false).Census![0]!.Rents!.Compact!;
        Assert.Equal(oldNear.Rents!.Compact!.Ask,next.Previous);
        Assert.Equal((oldNear.Rents.Compact.Ask+oldFar.Rents!.Compact!.Ask)/2,next.Ask,7);
        var live=Trial(current:4800,prior:near).Census![0]!;
        Assert.True(live.Homes.Homes>far.Homes.Homes);
        var quote=live.Rents!.Compact!;
        Assert.True(quote.Target>far.Rents.Compact.Target);
        Assert.Equal(.65*near.Rents.Compact.Ask+.35*quote.Target,quote.Ask,7);
        Assert.True(near.Value.Target(0,.15,1)>near.Value.Target(0,.15,.4));
    }

    [Fact]
    public void RentStability()
    {
        var value=new ResidentialValue(new(40,65,100),0,.42);
        double full=value.Target(1,.17,1);
        double slight=value.Target(1,.17,.99);
        Assert.Equal(full,value.Target(1,.17,1.2));
        Assert.True(full>slight);
        Assert.True(full-slight<(full-value.Target(1,.17,.99,HousingPolicy.Legacy))/10);
        Assert.True(value.Target(1,.17,.50)<.18);
        Assert.Equal(RentMarket.Reserve[1],(value with {ReferenceRent=0}).Target(1,.12,1));
    }

    [Fact]
    public void Density()
    {
        var lot=new TrafficParcel(0,0,10,20,0,0,0);
        var occupied=new HomeMix(8,3,1);
        var asks=new HomeMix(.12,.20,.25);
        var land=LandRent.Measure(lot,occupied,occupied.Scale(2),asks)!;
        Assert.Equal(1800,land.LandM2);
        Assert.Equal((.12*8+.20*3+.25)/1800,land.BeforePerM2,10);
        Assert.Equal(2*land.BeforePerM2,land.PerM2,10);
        Assert.Equal(land.BeforePerM2,LandRent.Measure(lot with { Width=20 },occupied,occupied.Scale(2),asks)!.PerM2,10);
        Assert.Equal(0,LandRent.Measure(lot,occupied,new HomeMix(),asks)!.PerM2);
        Assert.Null(LandRent.Measure(lot,occupied,null,asks));
    }

    [Fact]
    public void TimePrice()
    {
        Assert.Equal(.35/8,ResidentialValue.TimeCost(3600,1,1),10);
        Assert.Equal(.35*(1+1.9)/8*.8,ResidentialValue.TimeCost(3600,2.9,.8),10);
        Assert.Equal(0,ResidentialValue.TimeCost(3600,1,0));
        Assert.Equal(0,ResidentialValue.TimeCost(5400,0,1));
        foreach (double seconds in new[]{2399.99,2400,3599,3600,3601,4500,4500.01})
        {
            var review=new CommuteReview(1,1,1,0,100,seconds-100,0,0,0,0,0);
            Assert.Equal(seconds>=2400 && seconds<=4500,review.NearHour);
            Assert.Equal(.35*seconds/28800,ResidentialValue.TimeCost(seconds,1,1),10);
        }
    }

    // Opt-in check on a saved city. Commit only to the in-memory session.
    [TrafficBenchmark]
    public void UniformTurns() => RunUniform(3,"uniform-turns.json");

    [TrafficBenchmark]
    public void UniformConvergence() => RunUniform(8,"uniform-convergence.json");

    private static void RunUniform(int turns,string filename)
    {
        string data=Path.Combine(TrafficStudy.ProjectRoot,"data");
        using var maps=JsonDocument.Parse(File.ReadAllText(Path.Combine(data,"maps.json")));
        var map=maps.RootElement.GetProperty("maps").EnumerateArray().Single(m=>m.GetProperty("name").GetString()=="Uniform zoning");
        var folder=Path.Combine(data,"maps",map.GetProperty("id").GetString()!);
        string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"city.json"))));
        string hash=Hash();
        var session=ProjectStore.Load(data).Session;
        var (city,_,warnings)=ProjectStore.ReadOpenCity(folder,session.Library);
        session.AdoptCity(city);
        var results=new List<object>();
        Directory.CreateDirectory(TrafficStudy.Folder);
        int limit=EmploymentFeedback.RoundLimit(true,NetworkMode.Spillback);
        for (int i=0;i<turns;i++)
        {
            double startResidents=city.Placements.Sum(p=>p.Stock!.Residents);
            long start=GC.GetAllocatedBytesForCurrentThread();
            var timer=Stopwatch.StartNew();
            var snapshot=new TurnSnapshot(city,session.Library);
            var turn=snapshot.Calculate(networkMode:NetworkMode.Spillback,fractional:true,evolve:true);
            Assert.True(snapshot.Commit(session,turn));
            timer.Stop();
            long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
            BehaviourTests.Verify(turn);
            Assert.InRange(turn.Rounds.Length,EconomicStability.Length,limit);
            Assert.NotNull(turn.Stability);
            var outcome=turn.Rounds[^1].Outcomes!;
            Assert.Equal(turn.Review!.Filled,outcome.Employed,1e-6);
            Assert.Equal(turn.Review.MeanSeconds!.Value,outcome.MeanSeconds!.Value,1e-6);
            Assert.Equal(turn.Review.ShareBelow90!.Value,outcome.Below90!.Value,1e-8);
            Assert.Equal(turn.Behaviour!.Commute.P90,outcome.P90Seconds);
            Assert.Equal(turn.Census!.Sum(r=>r?.Land?.Before ?? 0),outcome.CoveredRent!.Value,1e-6);
            if (turn.Rounds.Length<limit) Assert.True(turn.Settled);
            var growth=turn.Growth!;
            double endResidents=city.Placements.Sum(p=>p.Stock!.Residents);
            double exits=growth.Changes.Sum(c=>c.Exits);
            Assert.Equal(startResidents+growth.Total.Vital.Net+growth.Total.Arrivals-exits,endResidents,1e-6);
            results.Add(new { city.Year, seconds=timer.Elapsed.TotalSeconds,bytes,turn.Settled,
                turn.GrowthSeconds,turn.Review,housing=Outcomes(turn),unmatched=turn.Plan.Limited.Unmatched.Sum(),
                vacancies=turn.Plan.Limited.Vacant.Sum(),growth.Total,
                blocks=city.Placements.Count,startResidents,endResidents,exits,turn.Rounds,turn.Warm,turn.PreparationSeconds,
                congestion=turn.Plan.Congestion!.Unsettled,turn.Plan.Congestion.Periods,turn.Plan.Congestion.MaxServiceExcess,
                turn.Behaviour,peak=Process.GetCurrentProcess().PeakWorkingSet64 });
            // Keep each completed turn's diagnostics even if the long run is interrupted.
            File.WriteAllText(Path.Combine(TrafficStudy.Folder,filename),
                JsonSerializer.Serialize(new { hash,turn.Parameters,warnings,limit,results },new JsonSerializerOptions { WriteIndented=true }));
        }
        Assert.Equal(hash,Hash());
    }

    internal static object Outcomes(EmploymentFeedback turn)
    {
        var land=turn.Census!.Select(b=>b?.Land).OfType<LandRent>().ToArray();
        var trades=turn.Growth!.Changes.Aggregate(default(HomeTrades),(sum,c)=>sum+c.Trades);
        Assert.InRange(trades.Longer,0,trades.Moved);
        Assert.True(trades.Moved<=turn.Growth.Total.Moved+1e-6);
        Assert.All(land,l=>Assert.True(double.IsFinite(l.PerM2) && l.PerM2>=0));
        if (turn.Growth.Total.Joint is { } joint)
        {
            Assert.InRange(joint.Decisions.Matched,0,joint.Decisions.Requested+1e-6);
            Assert.InRange(joint.Decisions.WithMove,0,joint.Decisions.Changes+1e-6);
            Assert.InRange(joint.Decisions.FromUnmatched,0,joint.Decisions.Changes+1e-6);
        }
        return new { trades,turn.Growth.Total.Joint,blocks=land.Length,areaM2=land.Sum(l=>l.LandM2),before=land.Sum(l=>l.Before),
            after=land.Sum(l=>l.After),occupied=land.Sum(l=>l.Occupied),turn.Growth.Total.Moved,turn.Growth.Total.Arrivals };
    }
}
