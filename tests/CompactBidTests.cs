using Xunit;

namespace Megablock.Tests;

public sealed class CompactBidTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RangesMatchIndividualOffersAndFrozenAcceptance(bool fragmented)
    {
        const int n=48;
        // Increasing marginal willingness and equal weights keep all
        // groups separate. Equal limits pool every positive offer.
        double Limit(int h,int k)
        {
            // Inactive slots do not introduce a jump at the next opening.
            int rank=k-k/7;
            return fragmented ? .5+rank*(rank+1)/2d : 1200;
        }
        var bids=new PayBids(2,n,Limit);
        var control=new PayBids(2,n,Limit);
        double[] workers=[1200,1200];
        var jobs=Enumerable.Range(0,n).Select(k=>k%7==0 ? 0d : 3.125).ToArray();
        var decay=Enumerable.Range(0,n).Select(k=>fragmented ? .25 : .3+k*.012).ToArray();
        var demand=new double[n];
        var expected=new double[n];
        var proposals=new List<(int Origin,int Destination,double Amount)>();
        bids.BeginRepeat(jobs);
        int count=0;
        for (int h=0;h<2;h++)
        {
            // Frozen rows also contain an earlier priority booking.
            bids.Book(h,n-1,.25);
            control.Book(h,n-1,.25);
            bids.Propose(h,Enumerable.Range(0,n).Select(k=>(k,5*decay[k])).ToList(),
                workers[h],new(),decay);
            var active=Enumerable.Range(0,n).Where(k=>jobs[k]>0).Select(k=>(k,jobs[k]*decay[k])).ToList();
            control.Propose(h,active,workers[h],proposals,decay);
            count+=bids.Repeat(h,workers[h],demand);
        }
        foreach (var (_,k,w) in proposals) expected[k]+=w;
        Assert.Equal(expected,demand);
        Assert.Equal(proposals.Count,count);
        var factors=expected.Select((x,k)=>x>0 ? Math.Min(1,jobs[k]/x) : 0).ToArray();
        var available=workers.ToArray();
        var vacant=jobs.ToArray();
        var trips=new AssignmentRows(2,n);
        var actual=new AssignmentRows(2,n);
        double total=0;
        foreach (var (h,k,w) in proposals)
        {
            double take=w*factors[k];
            control.Book(h,k,take);
            trips.Add(h,k,take);
            total+=take;
            available[h]=Math.Max(0,available[h]-take);
            vacant[k]=Math.Max(0,vacant[k]-take);
        }
        var profile=new SimulationProfile();
        Assert.Equal(total,profile.Measure(()=>bids.AcceptRepeat(factors,workers,jobs,actual,default)));
        Assert.Equal(fragmented ? 2L : 0L,profile.Counts.GetValueOrDefault("reconstructed repeat rows"));
        Assert.Equal(fragmented ? 0L : 2L,profile.Counts["stored repeat ranges"]);
        Assert.Equal(available,workers);
        Assert.Equal(vacant,jobs);
        for (int h=0;h<2;h++)
        {
            Assert.Equal(trips.Finish(h,out _,true),actual.Finish(h,out _,true));
            for (int k=0;k<n;k++) Assert.Equal(control.Room(h,k),bids.Room(h,k));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JointFoldsKeepDirectionalClosuresAndSlotOrder(bool mapped)
    {
        // Both directions use all three roots. Only one direction is
        // full on each link. A second grant at the same site is nonadjacent.
        int[] all=[0,1,2];
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,1,1,100),(1,2,1,1,100),(2,1,1,1,100),(1,0,1,1,100)],
            [(0,0),(1,1),(2,2)],3,0,0);
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var trees=new WorkTree?[3];
            var sites=new TrafficParcel[3];
            var am=new WorkDirection(routes,all,all,false,default,sites,trees,false);
            var pm=new WorkDirection(routes,all,all,true,default,sites,trees,false);
            for (int l=0;l<4;l++) am.Grant[l]=pm.Grant[l]=(l+1)*.25;
            int Site(int k)=>k%3;
            var rows=all.Select(_=>new (int Destination,double Workers)[]{(2,1),(0,2),(1,3),(5,4)}).ToArray();
            var batch=new RefillBatch(3);
            batch.Index(rows,Site,12,default);
            Array.Fill(batch.Ratios,1);
            var profile=new SimulationProfile();
            profile.Measure(()=>{am.RefillGrants(batch,rows,Site,default,pm);return 0;});
            Assert.Equal(3,profile.Counts["shared refill tree folds"]);
            Assert.Equal(18,profile.Counts["directional refill pairs"]);
            foreach (int h in all)
            for (int i=0;i<rows[h].Length;i++)
            {
                int j=Site(rows[h][i].Destination);
                Assert.Equal(Math.Min(am.Bid(h,j).Ratio,pm.Bid(h,j).Ratio),batch.Ratios[batch.Homes[h]+i]);
            }
            byte[] room=[1,3,2,3];
            am.CorridorGrants(pm,room,3,default);
            Assert.True(am.Get(0,2).HasRoom);
            Assert.True(pm.Get(0,2).HasRoom);
            Assert.False(am.Get(2,0).HasRoom);
            Assert.False(pm.Get(2,0).HasRoom);
            room[1]=2;
            am.CorridorGrants(pm,room,1,default);
            Assert.False(am.Get(0,2).HasRoom);
            Assert.True(pm.Get(0,2).HasRoom);
            Assert.True(am.Get(1,1).HasRoom);
            Assert.True(pm.Get(1,1).HasRoom);
        }
        finally { TravelTable.ForceMapped=false; }
    }
}
