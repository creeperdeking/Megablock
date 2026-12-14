using Xunit;

namespace Megablock.Tests;

public sealed class ComplexityTests
{
    [Fact]
    public void BucketSearchPreservesAllDirectedLabelsAndGateTimes()
    {
        // Same-bin improvements, near ties, closed shortcuts, long tails,
        // two entries per destination and a completely isolated component.
        var random=new Random(710);
        const int n=80;
        var nodes=Enumerable.Range(0,n).Select(i=>((double)(i%10),(double)(i/10))).ToArray();
        var edges=new List<(int,int,double,double,double)>
        {
            (1,0,9,1,1),(2,0,1,1,1),(1,2,1,1,1),(3,1,.1,1,1),
            (3,0,2.10000000001,1,1),(3,0,.01,1,0),(4,3,83000,1,1),
            (5,4,50,1,1),(5,3,84000,1,1)
        };
        for (int i=0;i<210;i++)
        {
            int a=random.Next(6,n-1),b=random.Next(6,n-1);
            if (a!=b) edges.Add((a,b,random.NextDouble()*200+0.001,1,i%10==0?0:1));
        }
        var entries=Enumerable.Range(0,n).Select(i=>(i,i)).Append((6,7)).ToArray();
        var graph=BoulevardGraph.FromDirected(nodes,edges.ToArray(),entries,n,3.75,11);
        var search=new DestinationSearch(graph);
        var back=TravelTable.Create(n,mapped:true);
        var outward=back.Transpose();
        _=new AccessRoutes(graph,default,outward,back);
        var read=outward.RowReader();
        for (int d=0;d<n;d++)
        {
            var reference=graph.Route(d,true);
            Assert.Equal(reference.Distance,search.To(graph.Gates[d]));
            for (int h=0;h<n;h++)
                Assert.Equal(graph.TimeTo(reference,h),back[d][h]);
        }
        foreach (int h in new[]{0,63,64,79,1,66})
        {
            var row=read(h);
            for (int d=0;d<n;d++) Assert.Equal(back[d][h],row[d]);
        }
    }

    [Fact]
    public void BothLegsUseTighterGrantAndKeepSharedRoadContributions()
    {
        // The outward branches share road 1. A binding return road limits
        // both outward branches without changing their split or order.
        var am=new WorkDirection.RoadBid([0,1,1,2],2,.25,.8);
        var pm=new WorkDirection.RoadBid([3],0,1,.5);
        var load=new double[4];
        double accepted=32*Math.Min(am.Ratio,pm.Ratio);
        am.Add(load,accepted);
        pm.Add(load,accepted);
        Assert.Equal(new double[]{12,16,4,16},load);
    }

    [Fact]
    public void AlternatingDonorsPreserveBalancesAfterAnOutOfOrderInsert()
    {
        var trips=new AssignmentRows(3,10);
        for (int h=0;h<2;h++)
        for (int j=0;j<10;j+=2) trips.Add(h,j,j+2);
        // Existing ordered entries, a newly opened slot and then a revisit.
        trips.Adjust(0,4,-3);
        trips.Adjust(1,8,-2);
        trips.Adjust(0,1,3);
        trips.Adjust(1,0,2);
        trips.Adjust(0,4,1);
        trips.Adjust(0,1,-1);
        trips.Adjust(2,7,5);
        Assert.Equal(4,trips.Get(0,4));
        Assert.Equal(2,trips.Get(0,1));
        Assert.Equal(8,trips.Get(1,8));
        Assert.Equal(4,trips.Get(1,0));
        Assert.Equal(5,trips.Get(2,7));
        Assert.Equal(0,trips.Get(2,1));
        for (int h=0;h<3;h++)
        {
            var row=trips.Finish(h,out double total);
            Assert.Equal(h==2 ? 5 : 30,total);
            Assert.Equal(row.Length,row.Select(p=>p.Destination).Distinct().Count());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrozenOffersMatchDirectEnumerationAcrossChangingTiers(bool mapped)
    {
        // Demand, available sites and open vacancies differ at each tier.
        // Include asymmetric, missing, unreachable and over-budget pairs.
        double[][] am=[[1800,1800,10,20],[60,20,10,5],[1,40,1,30],[2,50,40,1]];
        double[][] pm=[[3600,3600.01,double.NaN,double.PositiveInfinity],[30,40,-1,50],[30,2,1,4],[2,3,4,1]];
        var settings=new TrafficSettings { TauWorkSeconds=1300 };
        bool Allowed(int h,int j)=>new Commute(am[h][j],pm[h][j]).HiringEligibility==WorkEligibility.Feasible;
        TravelTable.ForceMapped=mapped;
        try
        {
            using var index=new NeutralOffers(am,pm,[1,1,1,1],true,1300);
            Assert.Equal(0,Assert.Single(index.For(0).ToArray()).Job);
            foreach (var (workers,jobs) in new (double[],double[])[]
                { ([20,0,1,0],[4,2,0,0]),([0,5,20,1],[0,3,2,100]),([7,3,0,7],[1,3,8,2]) })
            {
                var a=TrafficDemand.AllocateWorkers(workers,jobs,am,settings,Allowed,repair:true);
                var b=TrafficDemand.AllocateWorkers(workers,jobs,am,settings,Allowed,repair:true,offers:index);
                Assert.Equal(a.Assigned,b.Assigned);
                Assert.Equal(a.Unmatched,b.Unmatched);
                Assert.Equal(a.Residual,b.Residual);
                Assert.Equal(a.Vacant,b.Vacant);
                Assert.Equal(a.Recovered,b.Recovered);
                for (int h=0;h<workers.Length;h++) Assert.Equal(a.ByOrigin[h],b.ByOrigin[h]);
            }
        }
        finally { TravelTable.ForceMapped=false; }
    }
}
