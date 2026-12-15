using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class DirectionalTransferTests
{
    private static double[] Prices(AccessRoutes routes)
    {
        var costs=new double[routes.Gates];
        for (int l=0;l<routes.Links;l++) costs[l]=routes.Graph.Links[l].TimeSeconds;
        return costs;
    }

    private static int[] Path(AccessRoutes routes,WorkTree tree,int origin)
    {
        var trace=new List<int>();
        Assert.True(tree.Path(origin,Enumerable.Repeat(1d,routes.Gates).ToArray(),trace));
        return trace.ToArray();
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    public void SharedExit(bool mapped,bool merge)
    {
        // A work request from the west and a shopping request from the
        // north share a 3600 veh/h exit. No signals at this two-arm merge.
        var graph=BoulevardGraph.FromDirected([(1,5),(515,1),(515,5),(1028,5)],
            [(0,2,1000,10,7200),(1,2,1000,10,7200),(2,3,1000,10,3600),(0,1,3000,10,7200)],
            [(0,0),(1,1),(2,3)],3,7,5);
        var routes=new AccessRoutes(graph,default);
        var costs=Prices(routes);
        var profile=new SimulationProfile();
        var areas=merge ? new TransferAreas(graph,1000,default) : null;
        var tree=profile.Measure(()=>new DirectionalTransfers(routes,costs,default,1024,areas)
            .Search(2,default,mapped ? new WorkTree.Storage() : null));
        var full=WorkTree.Detour(routes,2,costs,default);
        Assert.Equal(1,profile.Counts[merge ? "merged exit columns" : "transfer exit columns"]);
        Assert.Equal(new[]{0,2},Path(routes,tree,0));
        Assert.Equal(new[]{1,2},Path(routes,tree,1));
        var scratch=new double[routes.Links];
        tree.Fold(costs,scratch,false);
        Assert.Equal(200,scratch[tree.Entry(0)]);
        Assert.Equal(200,scratch[tree.Entry(1)]);
        double[] Load(WorkTree source,int origin,double amount)
        {
            Array.Clear(scratch);
            scratch[source.Entry(origin)]=amount;
            var load=new double[routes.Gates];
            source.Push(scratch,load,null);
            return load;
        }
        var work=Load(tree,0,500);
        var shop=Load(full,1,150);
        Assert.Equal(Load(full,0,500),work);
        Assert.Equal(Load(tree,1,150),shop);
        var demand=work.Select((w,l)=>new EdgeVolume { WorkOut=w,ShopOut=shop[l] }).ToArray();
        Assert.Equal(650,demand[2].Daily);
        var settings=new TrafficSettings { ShoppingReturnDelayHours=0 };
        foreach (var curve in new[]{settings.ToWork,settings.Shopping})
        {
            Array.Clear(curve);
            curve[^1]=1;
        }
        var offsets=Enumerable.Repeat(2,routes.Gates+1).ToArray();
        offsets[0]=0;
        offsets[1]=1;
        var requests=new AccessRoutes.Demand(demand,[new(0,2,demand[0]),new(1,2,demand[1])],offsets,0);
        var study=SpillbackStudy.Run(routes,requests,settings,true,default,
            Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray(),null);
        Assert.Equal(600,study.Roads[2].Capacity);
        Assert.Equal(1000*graph.Links[2].Lanes*RoadFlow.JamDensityPerLane,study.Roads[2].Storage);
        Assert.Equal(600,study.Journeys.Sum(j=>j.Finished),7);
        Assert.Equal(50,study.Journeys.Sum(j=>j.Queued+j.Held),7);
        Assert.InRange(study.MaxStorageExcess,0,1e-10);
        Assert.InRange(study.MaxServiceExcess,0,1e-10);
        Assert.All(study.Journeys,j=>Assert.InRange(Math.Abs(j.Balance),0,1e-7));
    }

    [Fact]
    public void RepriceAndReconnect()
    {
        // A real signal at node 2. Link 0 enters from the west. A queue
        // on its through phase makes the longer northern route attractive.
        var graph=BoulevardGraph.FromDirected([(-2,4),(1,4),(3,4),(5,4),(1,1),(6,4),(3,8)],
            [(1,2,10,1,1000),(0,1,10,1,1000),(2,3,10,1,1000),(1,4,20,1,1000),
             (4,2,20,1,1000),(6,2,10,1,1000),(3,5,10,1,1000),(1,3,5,1,0)],
            [(0,0),(1,5),(2,1),(3,2)],4,8,2);
        var routes=new AccessRoutes(graph,default);
        int through=routes.Through(0);
        Assert.Equal(through,routes.Movement(0,2));
        var costs=Prices(routes);
        var free=new DirectionalTransfers(routes,costs,default,6);
        costs[through]=100;
        var busy=new DirectionalTransfers(routes,costs,default,6);
        Assert.Equal(new[]{1,0,through,2,6},Path(routes,free.Search(1,default),0));
        var load=new double[routes.Gates];
        var scratch=new double[routes.Links];
        scratch[1]=37;
        free.Search(1,default).Push(scratch,load,null);
        Assert.Equal(37,load[through]);
        Assert.Equal(0,load[routes.Left(0)]);
        var alternate=busy.Search(1,default);
        Assert.Equal(new[]{1,3,4,routes.Movement(4,2),2,6},Path(routes,alternate,0));
        Assert.Equal(Path(routes,WorkTree.Detour(routes,1,costs,default),0),Path(routes,alternate,0));
        Assert.Equal(new[]{0},Path(routes,busy.Search(3,default),2));
        costs[through]=double.PositiveInfinity;
        Assert.Equal(Path(routes,alternate,0),Path(routes,new DirectionalTransfers(routes,costs,default,6).Search(1,default),0));
        graph.Links[7]=graph.Links[7] with { CapacityPerHour=1000 };
        var edited=new AccessRoutes(graph,default);
        var connected=new DirectionalTransfers(edited,Prices(edited),default,6);
        Assert.Equal(new[]{1,7,6},Path(edited,connected.Search(1,default),0));
        Assert.Throws<OperationCanceledException>(()=>connected.Search(0,new(true)));
        Assert.Throws<OperationCanceledException>(()=>new DirectionalTransfers(edited,costs,new(true)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(512)]
    public void DirectedAccess(int side)
    {
        // Two separate entrances on the same side, a local job, a closed
        // return and a disconnected site. All costs include both connectors.
        var graph=BoulevardGraph.FromDirected([(0,2),(0,3),(3,2),(4,2),(14,2),(8,1),(14,3)],
            [(0,2,600,1,1000),(1,2,900,1,1000),(2,3,80,1,1000),(3,4,1100,1,1000),
             (4,3,1000,1,1000),(3,2,80,1,1000),(2,0,2500,1,1000),(2,1,2501,1,0),
             (2,5,1430,1,1000),(5,4,101,1,1000),(1,6,40,1,0)],
            [(0,0),(1,1),(2,2),(3,4),(4,6),(5,1),(5,0),(6,2)],7,10,5);
        var routes=new AccessRoutes(graph,default);
        var costs=Prices(routes);
        var matrix=new DirectionalTransfers(routes,costs,default,side);
        var times=new double[7,7];
        foreach (int d in new[]{3,1,0,4,2,5,6,3})
        {
            var tree=matrix.Search(d,default);
            var full=WorkTree.Detour(routes,d,costs,default);
            var sum=new double[routes.Links];
            tree.Fold(costs,sum,false);
            for (int h=0;h<7;h++)
            {
                Assert.Equal(Path(routes,full,h),Path(routes,tree,h));
                int first=tree.Entry(h);
                bool common=graph.Gates[h].AccessNodes.Intersect(graph.Gates[d].AccessNodes).Any();
                times[h,d]=h==d ? 5 : common ? 20 : first<0 ? double.PositiveInfinity : 20+sum[first];
            }
        }
        Assert.Equal(1800,times[0,3]);
        Assert.Equal(3600,times[3,0]);
        Assert.Equal(WorkEligibility.Feasible,new Commute(times[0,3],times[3,0]).Eligibility);
        Assert.Equal(2100,times[1,3]);
        Assert.Equal(1800,times[5,3]);
        Assert.Equal(20,times[2,6]);
        Assert.Equal(double.PositiveInfinity,times[3,1]);
        Assert.Equal(double.PositiveInfinity,times[0,4]);
        costs[4]++;
        var later=new DirectionalTransfers(routes,costs,default,side).Search(0,default);
        var seconds=new double[routes.Links];
        later.Fold(costs,seconds,false);
        Assert.Equal(WorkEligibility.OverBudget,new Commute(times[0,3],20+seconds[later.Entry(3)]).Eligibility);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveBridgeEdit(bool merge)
    {
        var session=Start(10,4);
        for (int y=0;y<4;y++)
        for (int x=0;x<8;x++)
            Place(session,x<4 ? x : x+2,y,4000,x>=4 ? 3500 : 0,200,2000);
        Bridge(session,3,7,2,false);
        EmploymentFeedback? cache=null;
        foreach (bool connected in new[]{false,true})
        {
            if (connected) Assert.True(session.ToggleHighwayExit(new(7*Side,2*Side+Side/2,1,0)));
            session.City.Reconcile(session.Library);
            var snapshot=new TurnSnapshot(session.City,session.Library);
            var baseline=snapshot.CalculateTurn();
            var profile=new SimulationProfile();
            EmploymentFeedback result;
            EmploymentFeedback.UseTransferDetours=true;
            EmploymentFeedback.MergeAreas=merge;
            try { result=profile.Measure(()=>snapshot.CalculateTurn(cache:cache)); }
            finally { EmploymentFeedback.UseTransferDetours=EmploymentFeedback.MergeAreas=false; }
            Assert.False(result.ReusedRoutes);
            Assert.True(result.Fractional && result.NetworkMode==NetworkMode.Spillback && result.Plan.ShoppingFeedback);
            Assert.Equal(2,profile.Stages[merge ? "merged transfer compilation" : "transfer compilation"].Calls);
            Assert.True(profile.Counts[merge ? "merged expanded links" : "transfer expanded links"]>0);
            if (merge) Assert.Equal(1,profile.Stages["transport area selection"].Calls);
            Assert.Equal(baseline.Departures,result.Departures);
            var plan=result.Plan;
            double crossing=0;
            for (int h=0;h<plan.Parcels.Length;h++)
            for (int j=0;j<plan.Parcels.Length;j++)
            {
                Assert.Equal(baseline.Plan.Cost(h,j).Eligibility,plan.Cost(h,j).Eligibility);
                if (plan.Parcels[h].X<4*Side && plan.Parcels[j].X>=6*Side)
                    crossing+=plan.Limited.WorkersAt(h,j);
            }
            if (connected) Assert.True(crossing>0);
            else Assert.Equal(0,crossing);
            cache=result;
        }
    }
}
