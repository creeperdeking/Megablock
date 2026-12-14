using Xunit;

namespace Megablock.Tests;

public sealed class BidOptimizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothPeaksReadTheSameOffersAfterReload(bool mapped)
    {
        const int n=74;
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,1,1,100),(1,0,1,1,100)],
            Enumerable.Range(0,n).Select(i=>(i,i%2)).ToArray(),n,0,0);
        int[] homes=[1,3];
        int[] jobs=Enumerable.Range(5,69).ToArray();
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var cache=new WorkTree?[n];
            var sites=new TrafficParcel[n];
            var am=new WorkDirection(routes,homes,jobs,false,default,sites,cache,false);
            var pm=new WorkDirection(routes,homes,jobs,true,default,sites,cache,false);
            var rows=Enumerable.Range(0,n).Select(_=>Array.Empty<(int,double)>()).ToArray();
            var matches=new Employment([],[],[],[],rows,[],[],[],0);
            rows[1]=[(72,6),(6,2)];
            rows[3]=[(70,3)];
            void Check(double expected)
            {
                var offers=pm.Offers(matches,default);
                am.Push(1,null,default,offers);
                pm.Push(1,null,default,offers);
                Assert.Equal(expected,am.Load[1]);
                Assert.Equal(expected,pm.Load[0]);
            }
            Check(11);
            rows[1]=[];
            Check(3);
            Assert.Throws<OperationCanceledException>(()=>pm.Offers(matches,new CancellationToken(true)));
        }
        finally { TravelTable.ForceMapped=false; }
    }

    [Fact]
    public void RepeatedOffersUseFrozenCostAndRetryBuildsFreshChoices()
    {
        // Initially both homes strongly prefer slot 0. The losing fraction
        // must bid again without rereading costs. A new allocation changes
        // access and may use a slot that had no gravity weight before.
        var bids=new PayBids(2,3,(h,k)=>100);
        int[,] reads=new int[2,3];
        double Cost(int h,int k)
        {
            reads[h,k]++;
            return k==0 ? 0 : k==1 ? 3000 : 1e9;
        }
        var a=TrafficDemand.AllocateCapacity([10,10],[2,50,100],(_,_)=>true,Cost,480,default,false,bids:bids);
        for (int h=0;h<2;h++)
        {
            for (int j=0;j<3;j++) Assert.Equal(1,reads[h,j]);
            Assert.Equal(10,a.Assigned[h],10);
            Assert.Equal(1,a.ByOrigin[h].Single(p=>p.Destination==0).Workers,10);
            Assert.Equal(9,a.ByOrigin[h].Single(p=>p.Destination==1).Workers,10);
        }
        var b=TrafficDemand.AllocateCapacity([5,5],[30,40,1],(h,k)=>k==2 || k==h,
            (_,k)=>k==2 ? 0 : 2000,480,default,false,bids:bids);
        for (int h=0;h<2;h++)
        {
            Assert.Equal(5,b.Assigned[h],10);
            Assert.All(b.ByOrigin[h],p=>Assert.True(p.Destination==2 || p.Destination==h));
        }
        Assert.Equal(0,b.Vacant[2],10);
    }

    [Fact]
    public void WageRoomMatchesDirectPrefixChecksAfterReordering()
    {
        double[] limits=[30,10,35,10,50,30,18];
        var used=new double[limits.Length];
        var bids=new PayBids(1,limits.Length,(_,k)=>limits[k]);
        var known=new HashSet<int>();
        foreach (var (slot,change) in new[]{(5,2d),(4,5),(1,3),(3,5),(2,6),(0,4),(1,-1),(6,2)})
        {
            known.Add(slot);
            used[slot]+=change;
            bids.Book(0,slot,change);
            for (int k=0;k<limits.Length;k++)
            for (int from=-1;from<limits.Length;from++)
            {
                double until=from<0 ? double.PositiveInfinity : limits[from];
                double expected=limits[k]>=until ? double.PositiveInfinity : limits[k];
                if (double.IsFinite(expected))
                {
                    double prefix=0;
                    foreach (int i in known.OrderBy(i=>limits[i]).ThenBy(i=>i))
                    {
                        if (limits[i]>=until) break;
                        prefix+=used[i];
                        expected=Math.Min(expected,Math.Max(limits[i],limits[k])-prefix);
                    }
                }
                Assert.Equal(Math.Max(0,expected),bids.Room(0,k,from));
            }
        }
    }

    [Fact]
    public void WageLimitedExchangeRespectsDonorOrderAndNewSlots()
    {
        // Two donors hold the same full job. Only two of the first
        // donor's workers accept the alternative, so the second donor
        // must supply the other three. Slot 1 is an unrelated booking.
        var bids=new PayBids(3,3,(h,k)=>h==1 && k==2 ? 2 : 20);
        var trips=new AssignmentRows(3,3);
        foreach (var (h,k,w) in new[]{(1,1,1d),(1,0,4),(2,0,6)})
        {
            trips.Add(h,k,w);
            bids.Book(h,k,w);
        }
        double[] waiting=[5,0,0],vacancies=[0,0,10];
        double moved=WorkAccess.Exchange(trips,waiting,vacancies,(h,k)=>h==0 ? k==0 : k==2,
            (_,_)=>1,default,bids);
        Assert.Equal(5,moved);
        Assert.Equal(0,waiting[0]);
        Assert.Equal(5,vacancies[2]);
        Assert.Equal(5,trips.Get(0,0));
        Assert.Equal(2,trips.Get(1,0));
        Assert.Equal(1,trips.Get(1,1));
        Assert.Equal(2,trips.Get(1,2));
        Assert.Equal(3,trips.Get(2,2));
        Assert.Equal(0,bids.Room(1,2));
        Assert.Equal(3,trips.Get(2,0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothRoadBranchesUseTheSameTightestGrantAcrossRepeatedBids(bool mapped)
    {
        // Forty origins share a return destination. Both paths use the
        // first road, while a tight detour grants just 25% of every bid.
        const int n=41;
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,1),(3,0),(2,-1)],
            [(0,1,1,1,100),(1,2,1,1,100),(2,3,1,1,100),(1,4,2,1,100),(4,3,2,1,100)],
            Enumerable.Range(0,n).Select(i=>(i,i==0?3:0)).ToArray(),n,0,0);
        var sites=new TrafficParcel[n];
        var jobs=Enumerable.Range(1,n-1).ToArray();
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var direction=new WorkDirection(routes,[0],jobs,true,default,sites,new WorkTree?[n],false);
            var delays=new GateDelay[routes.Gates];
            delays[1]=new(0,30);
            direction.FindDetours(delays,default);
            Array.Fill(direction.Grant,1);
            direction.Grant[2]=.75;
            direction.Grant[4]=.25;
            for (int pass=0;pass<2;pass++)
            {
                Array.Clear(direction.Load);
                var accepted=new double[routes.Gates];
                foreach (int j in jobs)
                {
                    var leg=direction.Get(0,j);
                    leg.Share=.25;
                    direction.Request(0,j,8);
                    var bid=direction.Bid(0,j);
                    Assert.Equal(.25,bid.Ratio);
                    bid.Add(accepted,8*bid.Ratio);
                }
                Assert.Equal(new double[]{320,240,240,80,80},direction.Load[..5]);
                Assert.Equal(new double[]{80,60,60,20,20},accepted[..5]);
            }
            // Rebuilding detours must invalidate any flattened old path.
            direction.FindDetours(new GateDelay[routes.Gates],default);
            Array.Clear(direction.Load);
            direction.Request(0,1,8);
            Assert.Equal(new double[]{8,8,8,0,0},direction.Load[..5]);
            Assert.Equal(.75,direction.Bid(0,1).Ratio);
        }
        finally { TravelTable.ForceMapped=false; }
    }
}
