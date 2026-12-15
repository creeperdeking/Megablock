using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class MarketStageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkBoundsKeepShoppingAndUnknownAccessSeparate(bool mapped)
    {
        const int n=67;
        var mix=new Levels(0,0,1,0,0);
        var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i,0,1,1,100,20,1)
            { Qualifications=new(mix,mix,mix,mix) }).ToArray();
        var am=TravelTable.Create(n,mapped);
        var pm=am.Transpose();
        for (int j=1;j<n;j++) am[0][j]=1800;
        pm[0][1]=3300;
        pm[0][2]=3600;
        pm[0][3]=3600.01;
        pm[0][63]=double.PositiveInfinity;
        pm[0][64]=double.NaN;
        pm[0][65]=-1;
        pm[0][66]=4200;
        var access=new TurnAccessibility(sites,am,pm,default);
        Assert.True(access.WorkCandidate(0,1,2));
        Assert.False(access.WorkCandidate(0,1,3));
        Assert.True(access.WorkCandidate(0,2,2));
        Assert.False(access.WorkCandidate(0,3,2));
        Assert.False(access.WorkCandidate(0,63,0));
        Assert.False(access.ShoppingCandidate(0,63));
        Assert.True(access.WorkCandidate(0,64,0));
        Assert.True(access.WorkCandidate(0,65,0));
        Assert.False(access.WorkCandidate(0,66,2));
        Assert.True(access.ShoppingCandidate(0,66));
        var visits=new double[n];
        visits[0]=10;
        var slots=new double[n];
        slots[63]=slots[64]=slots[65]=slots[66]=20;
        var allocation=TrafficDemand.AllocateVisits(visits,slots,am,pm,new double[n],1200,false,default,access);
        Assert.Equal(66,Assert.Single(allocation.Rows![0]).Destination);
        Assert.Equal(10,allocation.Customers[66],7);
        pm[0][63]=100;
        var edited=new TurnAccessibility(sites,am,pm,default);
        Assert.True(edited.ShoppingCandidate(0,63));
        Assert.False(access.ShoppingCandidate(0,63));
        Assert.Throws<OperationCanceledException>(()=>new TurnAccessibility(sites,am,pm,new CancellationToken(true)));
    }

    [Fact]
    public void IndicatorsMatchTheCensusAcrossCommits()
    {
        var s=Start(3,1);
        Place(s,0,0,1000,100,25,450);
        Place(s,1,0,500,450,100,250);
        Place(s,2,0,offices:200);
        for (int i=0;i<2;i++)
        {
            var snapshot=new TurnSnapshot(s.City,s.Library);
            var profile=new SimulationProfile();
            var turn=profile.Measure(()=>snapshot.Calculate(evolve:true));
            Assert.True(turn.Fractional && turn.Plan.ShoppingFeedback && turn.NetworkMode==NetworkMode.Spillback);
            Assert.Equal(2,profile.Stages["household composition"].Calls);
            Assert.Equal(turn.Rounds.Length,profile.Stages["economic indicators"].Calls);
            Assert.Equal(1,profile.Stages["final census"].Calls);
            var census=turn.Census!;
            Assert.Contains(census,c=>c?.Rents?.SoloRates!=null && c.Independence!=null);
            double closing=census.Sum(c=>c?.Land?.Before??0);
            Assert.True(closing>0);
            Assert.Equal(closing,turn.Rounds[^1].Outcomes!.CoveredRent!.Value,7);
            Assert.True(snapshot.Commit(s,turn));
        }
    }
}
