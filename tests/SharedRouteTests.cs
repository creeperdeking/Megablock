using Xunit;

namespace Megablock.Tests;

public sealed class SharedRouteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalCutsReloadBothLegs(bool mapped)
    {
        int[] all=[0,1,2,3];
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(3,0)],
            [(0,1,1,1,100),(1,2,1,1,100),(2,3,1,1,100),
             (3,2,1,1,100),(2,1,1,1,100),(1,0,1,1,100)],
            [(0,0),(1,1),(2,2),(3,3)],4,0,0);
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var trees=new WorkTree?[4];
            var sites=new TrafficParcel[4];
            var am=new WorkDirection(routes,all,all,false,default,sites,trees,false);
            var pm=new WorkDirection(routes,all,all,true,default,sites,trees,false);
            (int Destination,double Workers)[][] rows=[[(1,.1),(2,.3),(5,.2)],[(2,.4)],[(3,.5)],[]];
            int Site(int k)=>k%4;
            var full=new RefillBatch(4,0);
            var small=new RefillBatch(4,2);
            var cached=new RefillBatch(4);
            (double[] Out,double[] Back,long Grants,long Replay) Run(RefillBatch batch,int road,double vehicles=.7)
            {
                batch.Index(rows,Site,5,default);
                var profile=new SimulationProfile();
                profile.Measure(()=>
                {
                    foreach (var direction in new[]{am,pm})
                    {
                        Array.Fill(direction.Grant,1);
                        direction.Grant[road]=.37;
                        direction.SweepRefill(batch,rows,Site,vehicles,WorkDirection.RefillPass.Request,default);
                    }
                    Array.Fill(batch.Ratios,1);
                    am.RefillGrants(batch,rows,Site,default,pm);
                    foreach (var direction in new[]{am,pm})
                        direction.SweepRefill(batch,rows,Site,vehicles,WorkDirection.RefillPass.Reload,default);
                    return 0;
                });
                return (am.Load.ToArray(),pm.Load.ToArray(),profile.Counts["directional refill pairs"],
                    profile.Counts["unchanged refill legs replayed"]);
            }
            // First the shared outward trunk, then the return to home 2.
            // Neither the cut set nor the replayed totals may leak across batches.
            foreach (int road in new[]{0,3,0})
            {
                var expected=Run(full,road);
                Assert.Equal(road==0 ? new[]{.37,.37,.37,1,1} : new[]{1d,1,1,1,.37},full.Ratios);
                Assert.Equal(0,expected.Replay);
                foreach (var batch in new[]{cached,small})
                {
                    var actual=Run(batch,road);
                    Assert.Equal(full.Ratios,batch.Ratios);
                    Assert.Equal(expected.Out,actual.Out);
                    Assert.Equal(expected.Back,actual.Back);
                    if (batch==cached)
                    {
                        Assert.True(actual.Grants<expected.Grants);
                        Assert.True(actual.Replay>0);
                    }
                }
            }
            // A subnormal request can have a zero vehicle contribution.
            // Its active branch must still respect a grant on the same road.
            rows[2][0]=(3,double.Epsilon);
            var tiny=Run(full,3,.25);
            var replay=Run(cached,3,.25);
            Assert.Equal(.37,cached.Ratios[4]);
            Assert.Equal(tiny.Out,replay.Out);
            Assert.Equal(tiny.Back,replay.Back);
        }
        finally { TravelTable.ForceMapped=false; }
    }

    // One directed diamond per leg with shared trunks, two different jobs
    // per site and different AM and PM bottlenecks. Compare whole tree
    // sweeps with independent per-slot path walks at fixed shares.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedTailsMatchIndividualPaths(bool mapped)
    {
        const int n=12;
        int[] homes=[0,2,4,6,8,10], jobs=[1,3,5,7,9,11];
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,1),(3,0),(2,-1),(4,0)],
            [(0,1,1,1,100),(1,2,1,1,100),(2,3,1,1,100),(1,4,2,1,100),(4,3,2,1,100),(3,5,1,1,100),
             (5,3,1,1,100),(3,2,1,1,100),(2,1,1,1,100),(3,4,2,1,100),(4,1,2,1,100),(1,0,1,1,100)],
            Enumerable.Range(0,n).Select(i=>(i,i%2==0?0:5)).ToArray(),n,0,0);
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var trees=new WorkTree?[n];
            var sites=new TrafficParcel[n];
            var am=new WorkDirection(routes,homes,jobs,false,default,sites,trees,false);
            var pm=new WorkDirection(routes,homes,jobs,true,default,sites,trees,false);
            var rows=Enumerable.Range(0,n).Select(_=>Array.Empty<(int Destination,double Workers)>()).ToArray();
            int Site(int slot) => jobs[slot/2];
            var batch=new RefillBatch(n);
            int count=0;
            foreach (int h in homes)
            {
                rows[h]=Enumerable.Range(0,12-h).Reverse().Select(k=>(k,(k+1)*.375)).ToArray();
                count+=rows[h].Length;
            }
            batch.Index(rows,Site,count,default);
            for (int pass=0;pass<2;pass++)
            {
                var delays=new GateDelay[routes.Gates];
                if (pass==0)
                {
                    delays[1]=new(30,0);
                    delays[7]=new(0,30);
                }
                foreach (var direction in new[]{am,pm})
                {
                    direction.FindDetours(delays,default);
                    Array.Fill(direction.Grant,1);
                    Array.Clear(direction.Load);
                }
                am.Grant[1]=.75;
                am.Grant[3]=.25;
                pm.Grant[7]=.5;
                pm.Grant[9]=.125;
                foreach (int h in homes)
                foreach (int j in jobs)
                {
                    var a=am.Get(h,j);
                    var b=pm.Get(h,j);
                    a.Share=new[]{0,.25,1}[(h+j)%3];
                    b.Share=new[]{1,0,.5}[(2*h+j)%3];
                }

                var outbound=new double[routes.Gates];
                var inbound=new double[routes.Gates];
                var expected=new List<double>();
                foreach (int h in homes)
                foreach (var (slot,w) in rows[h])
                {
                    int j=Site(slot);
                    am.Request(h,j,w*.5);
                    pm.Request(h,j,w*.5);
                    var a=am.Bid(h,j);
                    var b=pm.Bid(h,j);
                    double ratio=Math.Min(a.Ratio,b.Ratio);
                    expected.Add(ratio);
                    a.Add(outbound,w*ratio*.5);
                    b.Add(inbound,w*ratio*.5);
                }
                void Sweep(WorkDirection.RefillPass kind)
                {
                    am.SweepRefill(batch,rows,Site,.5,kind,default);
                    pm.SweepRefill(batch,rows,Site,.5,kind,default);
                }
                var offeredOut=am.Load.ToArray();
                var offeredBack=pm.Load.ToArray();
                Sweep(WorkDirection.RefillPass.Request);
                Assert.Equal(offeredOut,am.Load);
                Assert.Equal(offeredBack,pm.Load);
                Array.Fill(batch.Ratios,1);
                Sweep(WorkDirection.RefillPass.Grant);
                Assert.Equal(expected,batch.Ratios);
                Sweep(WorkDirection.RefillPass.Reload);
                Assert.Equal(outbound,am.Load);
                Assert.Equal(inbound,pm.Load);
                if (pass==0) Assert.Contains(.125,expected);
                else Assert.All(expected,x=>Assert.Equal(.5,x));
            }
        }
        finally { TravelTable.ForceMapped=false; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefillReleasesEachSlotInOrderAndKeepsInitialShares(bool mapped)
    {
        // Home 0 takes its whole 20-worker allowance. Home 1 has ten
        // places remaining on the return bottleneck. A local trip has no roads.
        var settings=new TrafficSettings();
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        settings.ToWork[42]=settings.FromWork[102]=100;
        var graph=BoulevardGraph.FromDirected([(0,0),(2,0),(1,0)],
            [(0,2,100,10,60),(2,0,100,10,600),(1,2,100,10,600),(2,1,100,10,60)],
            [(0,0),(1,1),(2,2)],3,0,0);
        TravelTable.ForceMapped=mapped;
        try
        {
            var routes=new AccessRoutes(graph,default);
            var trees=new WorkTree?[3];
            var sites=new TrafficParcel[3];
            var am=new WorkDirection(routes,[0,1],[1,2],false,default,sites,trees,false);
            var pm=new WorkDirection(routes,[0,1],[1,2],true,default,sites,trees,false);
            var roads=new CorridorBudget(routes,settings,1,am,pm);
            int Site(int k) => k==100 ? 1 : 2;
            var profile=new SimulationProfile();
            profile.Measure(()=>
            {
                foreach (int size in new[]{160,100,4})
                {
                    Assert.True(roads.Prepare([[(2,100)],[(2,10)],[]],110,default));
                    var slots=Enumerable.Range(0,size).Select(i=>(i==size-1?100:i+200,40d/(size-1))).ToArray();
                    (int Destination,double Workers)[][] rows=[[],slots,[]];
                    int released=0;
                    Assert.True(roads.Refill(rows,Site,(h,k,cut)=>
                    {
                        Assert.Equal(1,h);
                        Assert.Equal(slots[released++].Item1,k);
                        Assert.Equal(k==100?0:30d/(size-1),cut,9);
                    },default));
                    Assert.Equal(size,released);
                    Assert.Equal(10,rows[1][..^1].Sum(x=>x.Workers),9);
                    Assert.Equal(40d/(size-1),rows[1][^1].Workers);
                    Assert.Equal(.2,roads.Share(0,2),9);
                    Assert.Equal(1,roads.Share(1,2));
                    Assert.False(roads.Open(1,2));
                    Assert.Equal(30,roads.Report(40).RetryDenied,9);
                }
                return 0;
            });
            Assert.Equal(260,profile.Counts["batched refill requests"]);
            Assert.Equal(264,profile.Counts["refill requests"]);
            Assert.True(roads.Prepare([[(2,100)],[(2,10)],[]],110,default));
            (int Destination,double Workers)[][] small=[[],Enumerable.Repeat((0,.0625),128).ToArray(),[]];
            Assert.False(roads.Refill(small,Site,(_,_,_)=>throw new Exception("Unexpected release"),default));
            Assert.True(roads.Open(1,2));
            Assert.Throws<OperationCanceledException>(()=>roads.Refill(small,Site,(_,_,_)=>{},new CancellationToken(true)));
        }
        finally { TravelTable.ForceMapped=false; }
    }
}
