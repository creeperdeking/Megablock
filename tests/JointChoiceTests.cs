using Xunit;

namespace Megablock.Tests;

public class JointChoiceTests
{
    private static BlockStock Homes(double residents,bool qualified=true) =>
        BlockStock.Full(new(0,100,0,0,Dwellings:100,DwellingsBySize:new(100,0,0)),2020)
            with { Residents=residents, Population=residents>0 ? MigrationTests.Age(2020,32) : null,
                Skills=qualified ? new(1,1) : new(0,0,new(1,0,0,0,0)) };

    private static BlockStock Work(double jobs,bool office=true,bool skilled=true) =>
        BlockStock.Full(new(0,0,jobs,0,office ? jobs : 0),2020) with { Skills=new(1,skilled ? 1 : 0) };

    // Sites 0 and 2 are homes. Only site 2 can reach workplace 3.
    private static EmploymentFeedback Trial(BlockStock[] stocks,double seconds=1200,bool blocked=false,bool fractional=false,
        double firstToNew=6000)
    {
        var settings=new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,ShoppingVisitsPercent=0 };
        var parcels=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,0)
            { Qualifications=QualificationPlan.For(s,2020,s.Population,100),Skills=s.Skills }).ToArray();
        if (blocked) parcels[3]=parcels[3] with { Parking=new BlockParking(default,Day:new(3,0,0,0,0,0,0),WorkCarShare:1) };
        double[][] times=[[60,600,300,firstToNew/2],[600,60,3000,300],[300,3000,60,seconds/2],[3000,300,600,60]];
        var start=new WorkAccess(parcels,settings,times,times,feedback:true);
        var market=new Market(start,stocks,times,times,default);
        var plan=new WorkAccess(parcels,settings,times,times,feedback:true,market:market,
            hiring:fractional ? new FractionalHiring() : null);
        var result=new EmploymentFeedback(plan,new("",[]),[],false,false,0) { Departures=new WorkerDeparture[4] };
        return CensusReport.Project(result,stocks.Select((s,i)=>new Placement("p",i,0){Stock=s}).ToArray(),
            2022,default,evolve:true,usableFloor:[new HomeMix(3200,0,0),null,new HomeMix(4800,0,0),null]);
    }

    [Fact]
    public void Switch()
    {
        BlockStock[] stocks=[Homes(100),Work(100,skilled:false),Homes(0),Work(3)];
        var without=Trial(stocks,5400.01);
        Assert.Equal(0,without.Growth!.Total.Moved);
        var turn=Trial(stocks);
        var g=turn.Growth!;
        Assert.Equal(100,turn.Plan.Limited.Assigned.Sum(),7);
        Assert.Equal(3,turn.Plan.Limited.Vacant[3],7);
        Assert.Equal(3,g.Changes[0].Decisions.WithMove,7);
        Assert.Equal(3,g.Changes[2].In,7);
        Assert.Equal(0,g.Total.Arrivals,7);
        Assert.Equal(0,g.Changes[0].Decisions.FromUnmatched,7);
        var chosen=Assert.Single(g.Changes[2].Choices!.Offers);
        Assert.Equal(stocks[3].Id,chosen.Workplace);
        Assert.Equal(4,chosen.Level);
        Assert.True(chosen.Office);
        Assert.Equal(3,chosen.Workers,7);
        Assert.Equal(1,g.Apply(2,stocks[2]).Labour!.Remaining!.Value.VeryHigh,7);
        Assert.Equal(0,Trial(stocks,blocked:true).Growth!.Total.Moved);
        Assert.Equal(0,Trial(stocks,double.PositiveInfinity).Growth!.Total.Moved);
        Assert.Equal(0,Trial([Homes(100,false),stocks[1],stocks[2],stocks[3]]).Growth!.Total.Moved);
    }

    [Fact]
    public void Search()
    {
        BlockStock[] stocks=[Homes(100),Work(0),Homes(0),Work(3)];
        var turn=Trial(stocks);
        Assert.Equal(0,turn.Plan.Limited.Assigned.Sum());
        Assert.Equal(100,turn.Plan.Limited.Unmatched[0],7);
        Assert.Equal(3,turn.Growth!.Changes[0].Decisions.FromUnmatched,7);
        Assert.Equal(3,turn.Growth.Changes[2].In,7);
        Assert.Equal(0,turn.Growth.Total.NewWorkers,7);
    }

    [Fact]
    public void Priority()
    {
        var job=Work(3);
        BlockStock[] stocks=[Homes(100),Work(100,skilled:false),Homes(0),job];
        var first=Trial(stocks);
        var preference=first.Growth!.Changes[2];
        var home=Homes(3);
        var next=home with { Last=new(2020,0,0,0,0,0,0,null,Growth:preference) };
        var competitor=Homes(100);
        EmploymentFeedback Hire(BlockStock h,BlockStock j,double seconds=5400,bool fractional=false) =>
            Trial([competitor,Work(0),h,j],seconds,fractional:fractional,firstToNew:120);
        var baseline=Hire(home,job);
        Assert.True(baseline.Plan.Limited.WorkersAt(2,3)<1);
        foreach (bool fractional in new[]{ false,true })
        {
            var preferred=Hire(next,job,fractional:fractional);
            Assert.Equal(3,preferred.Plan.Limited.WorkersAt(2,3),7);
            Assert.Equal(3,preferred.Plan.Limited.Assigned.Sum(),7);
            Assert.Equal(3,preferred.Growth!.Changes[2].Decisions.Matched,7);
        }
        Assert.Equal(0,Hire(next,job,5400.01).Growth!.Changes[2].Decisions.Matched);
        Assert.Equal(0,Hire(next,Work(3)).Growth!.Changes[2].Decisions.Matched);
        Assert.Equal(0,Hire(next,Work(3,false) with { Id=job.Id }).Growth!.Changes[2].Decisions.Matched);
        Assert.Equal(0,Hire(next with { Skills=Homes(3,false).Skills },job).Growth!.Changes[2].Decisions.Matched);
        Assert.Equal(1,Hire(next,Work(1) with { Id=job.Id }).Growth!.Changes[2].Decisions.Matched,7);
    }

    [Fact]
    public void Stay()
    {
        // The large, more distant employer gets most of the opening hires.
        // Closer vacancies allow a switch without using housing or creating a second hire.
        var turn=Trial([Homes(100),Work(1000),Work(0),Work(20)],firstToNew:120);
        var g=turn.Growth!;
        Assert.Equal(0,g.Total.Moved);
        Assert.Equal(100,turn.Plan.Limited.Assigned.Sum(),7);
        var j=g.Changes[0].Decisions;
        Assert.InRange(j.Changes,1,turn.Plan.Limited.Vacant[3]+1e-7);
        Assert.Equal(0,j.WithMove);
        // Couples leave some separate homes free. Incoming households
        // get their own jobs independently of the switches above.
        Assert.True(g.Total.NewWorkers>0);
        Assert.Equal(j.Changes+g.Total.NewWorkers,g.Total.Joint!.NextPriority,7);
    }

    [Fact]
    public void Composition()
    {
        Assert.Equal(.01,DevelopmentPlan.MovingCost(.24),10);
        Assert.Equal(.35*.5/8,ResidentialValue.TimeCost(1800,1,1),10);
        double single=DevelopmentPlan.SpaceValue(.3,1,(int)HomeSize.Compact);
        double family=DevelopmentPlan.SpaceValue(.3,3,(int)HomeSize.Family);
        Assert.True(family>single);
        Assert.True(single>DevelopmentPlan.SpaceValue(.1,1,(int)HomeSize.Compact));
    }
}
