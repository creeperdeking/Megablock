using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class TurnPipelineTests
{
    private static EditorSession District()
    {
        var s=Start(6,4);
        for (int y=0;y<4;y++)
        for (int x=0;x<6;x++)
            Place(s,x,y,x<4 ? 4500 : 500,x>=3 ? 2500 : 0,200,2000);
        return s;
    }

    private static void CheckStages(SimulationProfile profile,EmploymentFeedback turn)
    {
        Assert.Equal(1,profile.Stages["accessibility bounds"].Calls);
        Assert.Equal(turn.Rounds.Length+1,profile.Stages["priced work access"].Calls);
        Assert.True(profile.Counts["indexed proposal candidates"]>0);
        Assert.True(profile.Counts["indexed proposal candidates"]<=profile.Counts["open worker slot pairs"]);
        Assert.Equal(turn.Rounds.Length+1,profile.Stages["labour market"].Calls);
        Assert.Equal(turn.Rounds.Length+1,profile.Counts["joint road checks"]);
        long secondPasses=profile.Counts.GetValueOrDefault("constrained markets");
        Assert.Equal(secondPasses,profile.Stages.GetValueOrDefault("cleared employment matching")?.Calls??0);
        Assert.InRange(secondPasses,0,turn.Rounds.Length+1);
        Assert.Equal(turn.Rounds.Length,profile.Stages["economic indicators"].Calls);
        Assert.Equal(1,profile.Stages["final census"].Calls);
        Assert.Equal(1,profile.Stages["rent estimates"].Calls);
    }

    [Fact]
    public void ProfilingKeepsTheDevelopingTurnAndCommitIdentical()
    {
        var session=District();
        var profile=new SimulationProfile();
        var snapshot=new TurnSnapshot(session.City,session.Library);
        var turn=profile.Measure(()=>snapshot.Calculate(evolve:true));
        Assert.True(turn.Fractional && turn.NetworkMode==NetworkMode.Spillback && turn.Plan.ShoppingFeedback);
        Assert.True(profile.Completed);
        Assert.Equal(turn.Rounds.Length,profile.Counts["feedback updates"]);
        Assert.Equal(1,profile.Counts["qualification tables built"]);
        CheckStages(profile,turn);
        Assert.Equal(Levels.Count,profile.Counts["slot plans built"]);
        Assert.True(profile.Counts["slot plans reused"]>=Levels.Count);
        Assert.True(profile.Counts["proposal buffers reused"]>0);
        Assert.True(profile.Counts["matching buffers reused"]>0);
        Assert.True(profile.Counts["work offers"]>0);
        Assert.True(profile.Counts["shopping offers"]>0);
        Assert.Equal(turn.Plan.Parcels.Length,profile.Stages["route search"].Calls);
        foreach (var name in new[]{"employment matching","road capacity","trade and shopping",
            "retail visit allocation","shopping road checks","retail accounts",
            "congestion pricing","round audit","household budgets","development","turn report"})
            Assert.True(profile.Stages[name].Calls>0,name);
        var root=profile.Stages["turn"];
        Assert.Equal(root.Bytes,profile.Stages.Values.Sum(m=>m.SelfBytes));
        Assert.Equal(root.Ticks,profile.Stages.Values.Sum(m=>m.SelfTicks));
        Assert.True(root.Bytes>0);
        Assert.True(snapshot.Commit(session,turn));

        var control=District();
        var plain=new TurnSnapshot(control.City,control.Library);
        var expected=plain.Calculate(evolve:true);
        Assert.True(plain.Commit(control,expected));
        Assert.Equal(OutcomeFingerprint.Capture(control.City,expected),OutcomeFingerprint.Capture(session.City,turn));
    }

    [Fact]
    public void CancellationClosesStagesAndTheNextRunStartsClean()
    {
        var s=District();
        var snap=new TurnSnapshot(s.City,s.Library);
        using var stop=new CancellationTokenSource();
        var interrupted=new SimulationProfile();
        Assert.Throws<OperationCanceledException>(()=>interrupted.Measure(
            ()=>snap.CalculateAdaptive(token:stop.Token,onGrid:_=>stop.Cancel())));
        Assert.False(interrupted.Completed);
        Assert.True(interrupted.Stages.ContainsKey("adaptive grid"));
        Assert.Equal(interrupted.Stages["turn"].Ticks,interrupted.Stages.Values.Sum(s=>s.SelfTicks));
        Assert.Throws<InvalidOperationException>(()=>interrupted.Measure(()=>0));
        var fresh=new SimulationProfile();
        var preview=fresh.Measure(()=>snap.CalculateAdaptive());
        Assert.True(fresh.Completed);
        Assert.Equal(preview.Areas!.Length,fresh.Counts["simulation sites"]);
        Assert.False(snap.Commit(s,preview));
    }

    [Fact]
    public void ReusingRoutesAfterAnEditDoesNotReuseEconomicStocks()
    {
        var s=District();
        var previous=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
        var first=s.City.Placements[0];
        s.City.Placements[0]=first with { Stock=first.Stock! with { Residents=1200 } };
        var snapshot=new TurnSnapshot(s.City,s.Library);
        var profile=new SimulationProfile();
        var warm=profile.Measure(()=>snapshot.Calculate(cache:previous,evolve:true));
        var cold=snapshot.Calculate(evolve:true);
        Assert.True(warm.ReusedRoutes);
        Assert.Equal(1,profile.Counts["route cache hits"]);
        Assert.False(profile.Stages.ContainsKey("route search"));
        Assert.Equal(1,profile.Counts["qualification tables built"]);
        CheckStages(profile,warm);
        Assert.NotEqual(previous.Plan.Workforce[0],warm.Plan.Workforce[0]);
        Assert.Equal(cold.Plan.Workforce,warm.Plan.Workforce);
        Assert.Equal(cold.Plan.Limited.Assigned,warm.Plan.Limited.Assigned);
        Assert.Equal(cold.Plan.Limited.Vacant,warm.Plan.Limited.Vacant);
        Assert.Equal(cold.Plan.Shops!.Customers,warm.Plan.Shops!.Customers);
    }
}
