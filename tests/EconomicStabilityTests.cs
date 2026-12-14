using Xunit;

namespace Megablock.Tests;

public class EconomicStabilityTests
{
    private static readonly EconomicRound Baseline=new(1000,2400,4200,.9,200);
    private static readonly BlockOutcome Home=new(100,.8,100,1);

    [Fact]
    public void RollingRanges()
    {
        var window=new EconomicWindow();
        for (int i=0;i<4;i++) Assert.Null(window.Add(Baseline,[Home]).Window);
        Assert.True(window.Add(Baseline,[Home]).Window!.Stable);
        // Returning to the original value cannot hide a mid-window shock.
        var shock=new EconomicRound(1010,2520,4380,.93,210);
        var peak=window.Add(shock,[Home]).Window!;
        Assert.Equal(.01,peak.EmploymentChange);
        Assert.Equal(120,peak.MeanSeconds);
        Assert.Equal(180,peak.P90Seconds);
        Assert.Equal(.05,peak.DelayChange);
        Assert.False(peak.Stable);
        for (int i=0;i<4;i++) Assert.False(window.Add(Baseline,[Home]).Window!.Stable);
        Assert.True(window.Add(Baseline,[Home]).Window!.Stable);
        foreach (var single in new[] {
            Baseline with { Employed=1010 }, Baseline with { MeanSeconds=2520 },
            Baseline with { P90Seconds=4380 }, Baseline with { Below90=.93 },
            Baseline with { DelayHours=210 }, Baseline with { P90Seconds=null } })
        {
            var test=new EconomicWindow();
            for (int i=0;i<4;i++) test.Add(Baseline,[Home]);
            Assert.False(test.Add(single,[Home]).Window!.Stable);
        }
        var zero=new EconomicWindow();
        for(int i=0;i<5;i++) zero.Add(Baseline with { DelayHours=0 },[Home]);
        Assert.True(zero.Add(Baseline with { DelayHours=0 },[Home]).Window!.Stable);
        Assert.False(zero.Add(Baseline,[Home]).Window!.Stable);
    }

    [Fact]
    public void LocalChanges()
    {
        // Unchanged citywide totals may conceal an unstable neighbourhood.
        EconomicStability Local(double workers,double homes,double? land=1.1)
        {
            var a=new BlockOutcome(100-workers,.5,100-homes,1);
            var b=new BlockOutcome(workers,.5,homes,1);
            var window=new EconomicWindow();
            for (int i=0;i<4;i++) window.Add(Baseline,[a,b]);
            return window.Add(Baseline,[a,b with { EmploymentRate=.55,LandValue=land }]).Window!;
        }
        Assert.True(Local(5,5).Stable);
        Assert.False(Local(6,5).Stable);
        Assert.False(Local(5,6).Stable);
        Assert.Equal(.94,Local(6,1).StableWorkerShare);
        Assert.Equal(.9,Local(1,10).StableHomeShare);
        Assert.False(Local(1,6,null).Stable);
        Assert.Null(Local(1,-1).StableHomeShare);
    }

    [Fact]
    public void EconomicTravelReview()
    {
        // Ten of 1,000 hires exceed budget. Vacant positions cannot dilute the share.
        var review=new CommuteReview(1000,5000,985,10,1800,1800,0,0,0,0,0) { MeanAbsoluteError=119.999 };
        Assert.True(review.PassesEconomicReview);
        Assert.False((review with { Above90=10.001 }).PassesEconomicReview);
        Assert.False((review with { MeanAbsoluteError=120 }).PassesEconomicReview);
        Assert.False((review with { MeanAbsoluteError=null }).PassesEconomicReview);
        Assert.False((review with { Pending=.011 }).PassesEconomicReview);
        Assert.False((review with { MeterResidual=.011 }).PassesEconomicReview);
        Assert.False((review with { ShoppingOverlap=1e-6 }).PassesEconomicReview);
        var small=review with { Filled=25, Below90=24.75, Above90=.25 };
        Assert.True(small.PassesEconomicReview);
        Assert.False((small with { Above90=.251 }).PassesEconomicReview);
        Assert.True((small with { Filled=0, Above90=0, Below90=0, MeanAbsoluteError=null }).PassesEconomicReview);
    }

    [Fact]
    public void SteadyCity()
    {
        var city=new CityDocument(256,256) { Year=2020 };
        var session=new EditorSession(city);
        var block=new BlockTemplate("mixed","Mixed",256,256);
        block.ApplyStats(new(0,100,200,0,200,0,Dwellings:50,DwellingsBySize:new HomeMix(10,20,20)));
        session.Library.Add(block);
        city.Placements.Add(new("mixed",0,0));
        city.Traffic.ShoppingVisitsPercent=0;
        var snapshot=new TurnSnapshot(city,session.Library);
        var turn=snapshot.Calculate(fractional:true,networkMode:NetworkMode.Spillback,evolve:true);
        Assert.True(turn.Settled);
        Assert.Equal(5,turn.Rounds.Length);
        Assert.All(turn.Rounds.Take(4),r=>Assert.Null(r.Outcomes!.Window));
        var last=turn.Rounds[^1];
        Assert.True(last.Outcomes!.Window!.Stable);
        var check=turn.Review!;
        Assert.Equal(check.MeanSeconds!.Value,last.Outcomes.MeanSeconds!.Value,6);
        Assert.Equal(turn.Behaviour!.Commute.P90,last.Outcomes.P90Seconds);
        Assert.Equal(check.ShareBelow90,last.Outcomes.Below90);
        Assert.Equal(1,last.Outcomes.Window.StableHomeShare);
        Assert.Equal(turn.Census![0]!.Land!.Before,last.Outcomes.CoveredRent);
        Assert.Equal(2020,city.Year);
        var movement=last with { ChangedShare=.12,RouteChangeShare=.2 };
        Assert.False(movement.FractionalStable);
        var pressure=turn.Plan.Congestion!;
        Assert.True(EmploymentFeedback.CanStop(movement,pressure,check));
        Assert.True(EmploymentFeedback.CanStop(movement,pressure,check with { Above90=check.Filled*.01, MeanAbsoluteError=119 }));
        Assert.False(EmploymentFeedback.CanStop(movement,pressure,check with { Above90=check.Filled*.011 }));
        Assert.False(EmploymentFeedback.CanStop(movement,pressure,check with { MeanAbsoluteError=120 }));
        Assert.False(EmploymentFeedback.CanStop(movement,pressure,check with { Pending=1 }));
        Assert.False(EmploymentFeedback.CanStop(movement with { Unresolved=1 },pressure,check));
        Assert.False(EmploymentFeedback.CanStop(movement,pressure,null));
        var control=snapshot.Calculate(fractional:false,networkMode:NetworkMode.Spillback,evolve:true);
        Assert.All(control.Rounds,r=>Assert.Null(r.Outcomes));
        Assert.True(snapshot.Commit(session,turn));
        Assert.Equal(2022,city.Year);
    }
}
