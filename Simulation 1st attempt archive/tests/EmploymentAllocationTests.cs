using Xunit;

namespace Megablock.Tests;

public sealed class EmploymentAllocationTests
{
    // Parking pushes one job over the daily limit. The market seed must
    // reproduce the full priced calculation, not the free-flow staffing.
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    public void OpeningUsesExactlyTheStaffingRequiredByTheMarket(bool priorEconomy,bool mapped)
    {
        BlockStock[] stocks=[
            BlockStock.Full(new(0,200,0,0),2019),
            BlockStock.Full(new(0,0,100,0,80,20),2019),
            BlockStock.Full(new(0,0,120,0,70,50),2019)
        ];
        if (priorEconomy)
        {
            // A newly placed block has no prior economy in a continuing city.
            var prior=new BlockEconomy(0,1,1,45,0,12,0,1,1,120,72,72,72,0,0,72,0);
            stocks[1]=stocks[1] with { Last=new BlockEmployment(2019,0,0,0,0,100,57,null,Economy:prior) };
        }
        var sites=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,
            s.ActiveJobs.Commercial*40) { Qualifications=QualificationPlan.For(s,2019,null,100) }).ToArray();
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=30 };
        TravelTable am=[[0,1800,300],[3600,0,100],[300,100,0]];
        TravelTable pm=am.Transpose();
        var pricedAm=TravelTable.Create(3,mapped);
        var pricedPm=TravelTable.Create(3,mapped);
        for (int h=0;h<3;h++)
        for (int j=0;j<3;j++)
        {
            pricedAm[h][j]=am[h][j]+1;
            pricedPm[h][j]=pm[h][j]+2;
        }
        var free=new WorkAccess(sites,settings,am,pm,feedback:true);
        var full=new WorkAccess(sites,settings,pricedAm,pricedPm,feedback:true);
        Assert.True(free.Limited.WorkersAt(0,1)>0);
        Assert.Equal(0,full.Limited.WorkersAt(0,1));
        var seed=free.OpenMarket(pricedAm,pricedPm,stocks,default);
        Assert.NotNull(seed);
        if (priorEconomy) Assert.Null(seed.Skills);
        else Assert.Equal(full.Limited.BySkill,seed.Skills);
        var expected=new Market(full,stocks,am,pm,default,businessDynamics:true,reservations:true);
        var actual=new Market(free,stocks,am,pm,default,businessDynamics:true,reservations:true,opening:seed);
        Assert.Equal(expected.Wage,actual.Wage);
        Assert.Equal(expected.Price,actual.Price);
        Assert.Equal(expected.Variety,actual.Variety);
        for (int h=0;h<sites.Length;h++)
        for (int t=0;t<Levels.Count;t++)
            Assert.Equal(expected.Reservations!.Typical[h,t],actual.Reservations!.Typical[h,t]);
    }

    [Fact]
    public void GrossPayBoundSkipsOnlySlotsThatCannotImproveTheMaximum()
    {
        var mix=new Levels(1,0,0,0,0);
        var profile=new QualificationPlan(mix,mix,mix,mix);
        TrafficParcel[] sites=[new(0,0,1,1,100,0,0) { Qualifications=profile }];
        var start=new WorkAccess(sites,new TrafficSettings(),[[0]],[[0]],feedback:true);
        var wages=new ReservationWages(start,[default],[1],default);
        var pool=new ReservationWages.Pool(wages,sites,[100],new double[1,Levels.Count]);
        // Best gross is closed. Second best is unreachable. The reachable
        // gross leader loses to a closer job. A lower gross cannot win.
        double[] gross=[.5,1.1,1.2,1.3,1.4];
        double[] net=[.5,1.08,1.01,1.3,1.4];
        var checkedSlots=new List<int>();
        var workers=pool.Applicants(0,[100],[1,1,1,1,0],(_,k)=>{
            checkedSlots.Add(k);
            return k!=3;
        },(_,k)=>net[k],k=>gross[k],default);
        Assert.Equal(new[]{3,2,1},checkedSlots);
        Assert.Equal(100*ReservationWages.Willing(1.08,wages.Typical[0,0]),workers[0]);
    }

    [Fact]
    public void ExchangeKeepsLegalAlternativesEvenWhenGravityUnderflows()
    {
        const int n=66;
        var am=TravelTable.Create(n);
        var pm=TravelTable.Create(n);
        var jobs=new double[n];
        jobs[0]=2;
        jobs[65]=1;
        for (int h=0;h<n;h++) am[h][65]=double.PositiveInfinity;
        am[1][65]=4000;
        using var offers=new NeutralOffers(am,pm,jobs,true,1);
        for (int h=0;h<3;h++) Assert.Single(offers.For(h).ToArray());
        var trips=new AssignmentRows(n,n);
        trips.Add(0,0,1);
        trips.Add(1,0,1);
        var waiting=new double[n];
        waiting[2]=1;
        var open=new double[n];
        open[65]=1;
        var possible=offers.CanReachVacancies(open,1e-8);
        Assert.False(possible[0]);
        Assert.True(possible[1]);
        Assert.False(possible[2]);
        double recovered=WorkAccess.Exchange(trips,waiting,open,
            (h,j)=>new Commute(am[h][j],pm[h][j]).CanHire(true),(h,j)=>am[h][j],default,offers:offers);
        Assert.Equal(1,recovered);
        Assert.Equal(1,trips.Get(0,0));
        Assert.Equal(1,trips.Get(1,65));
        Assert.Equal(1,trips.Get(2,0));
        Assert.Equal(0,waiting.Sum());
        Assert.Equal(0,open.Sum());
    }

    [Fact]
    public void NeutralFirstPassMatchesBufferedAllocationWithScarceAndDisconnectedJobs()
    {
        const int n=67;
        var random=new Random(2019);
        var am=TravelTable.Create(n,true);
        for (int h=0;h<n;h++)
        for (int j=0;j<n;j++)
            am[h][j]=h==j ? 0 : (h==n-1 || j==n-1 ? double.PositiveInfinity : random.Next(9)*540);
        var pm=am.Transpose();
        var settings=new TrafficSettings();
        bool Allowed(int h,int j)=>new Commute(am[h][j],pm[h][j]).CanHire(true);
        using var offers=new NeutralOffers(am,pm,Enumerable.Repeat(1d,n).ToArray(),true,TrafficDemand.WorkTau(settings));
        for (int pass=0;pass<6;pass++)
        {
            var workers=Enumerable.Range(0,n).Select(_=>random.Next(8)*13.25).ToArray();
            var jobs=Enumerable.Range(0,n).Select(_=>random.Next(6)*(pass+1)*5.75).ToArray();
            var expected=TrafficDemand.AllocateWorkers(workers,jobs,am,settings,Allowed,repair:true);
            var actual=TrafficDemand.AllocateWorkers(workers,jobs,am,settings,Allowed,repair:true,offers:offers);
            Assert.Equal(expected.Assigned,actual.Assigned);
            Assert.Equal(expected.Vacant,actual.Vacant);
            Assert.Equal(expected.Unmatched,actual.Unmatched);
            Assert.Equal(expected.Residual,actual.Residual);
            Assert.Equal(expected.Recovered,actual.Recovered);
            for (int h=0;h<n;h++) Assert.Equal(expected.ByOrigin[h],actual.ByOrigin[h]);
        }
    }
}
