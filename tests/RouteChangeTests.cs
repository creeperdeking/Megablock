using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class RouteChangeTests
{
    // Two equal approaches from node 1 to 2, then one common exit.
    // The longer sequence goes via node 4. Link 7 is the return.
    private static BoulevardGraph Diamond() => BoulevardGraph.FromDirected(
        [(-2,4),(1,4),(3,4),(5,4),(1,1),(6,4),(3,8)],
        [(1,2,20,1,1000),(0,1,10,1,1000),(2,3,10,1,1000),(1,4,10,1,1000),
         (4,2,10,1,1000),(6,2,10,1,1000),(3,5,10,1,1000),(5,0,20,1,1000)],
        [(0,0),(1,5),(2,1),(3,2)],4,8,2);

    [Theory]
    [InlineData(false,65536)]
    [InlineData(true,65536)]
    [InlineData(true,0)]
    public void TiedPaths(bool mapped,long bytes)
    {
        TravelTable.ForceMapped=mapped;
        try
        {
            var g=Diamond();
            var sites=Enumerable.Range(0,4).Select(i=>new TrafficParcel(i,0,1,1,100,100,50)).ToArray();
            var pm=TravelTable.Create(4);
            var am=pm.Transpose();
            var routes=new AccessRoutes(g,default,am,pm,sites);
            var free=WorkAccess.Evaluate(sites,new(),am,pm,default,g,feedback:true);
            var changes=new RouteChanges(routes,bytes);
            var delays=new GateDelay[routes.Gates];
            var grants=Enumerable.Repeat(1d,routes.Gates).ToArray();
            int phase=routes.Movement(0,2);
            Assert.Equal(routes.Through(0),phase);
            void Match(double forward,double back,double ratio,bool active=true)
            {
                var full=routes.Costs(free,delays,default,shopping:true);
                var next=routes.Costs(free,delays,default,shopping:true,changes:changes.Shops);
                for (int h=0;h<4;h++)
                {
                    Assert.Equal(full.Out[h].Copy(),next.Out[h].Copy());
                    Assert.Equal(full.Back[h].Copy(),next.Back[h].Copy());
                }
                Assert.Equal(am[0][1]+forward,next.Out[0][1]);
                Assert.Equal(pm[0][1]+back,next.Back[0][1]);
                (int Destination,double Visits)[][] trips=[active ? [(1,10)] : [],[],[(3,20)],[]];
                var original=trips.Select(r=>new double[r.Length]).ToArray();
                var cached=trips.Select(r=>new double[r.Length]).ToArray();
                routes.ShoppingGrants(grants,trips,original,default);
                routes.ShoppingGrants(grants,trips,cached,default,changes.Grants);
                for (int h=0;h<4;h++) Assert.Equal(original[h],cached[h]);
                if (active) Assert.Equal(ratio,cached[0][0]);
            }
            Match(0,0,1);
            Match(0,0,1);
            delays[phase]=new(30,0);
            grants[phase]=.6;
            Match(15,0,.6);
            delays[7]=new(0,40);
            grants[7]=.4;
            Match(15,40,.4);
            delays[2]=new(11,0);
            grants[2]=.2;
            Match(26,40,.2,false);
            Match(26,40,.2);
            Array.Clear(delays);
            Array.Fill(grants,1);
            Match(0,0,1);
            var edited=new AccessRoutes(Diamond(),default);
            Assert.Throws<InvalidOperationException>(()=>changes.Shops.Begin(edited,delays));
        }
        finally { TravelTable.ForceMapped=false; }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void WorkBranches(bool mapped,bool minimum)
    {
        var routes=new AccessRoutes(Diamond(),default);
        var values=Enumerable.Repeat(1d,routes.Gates).ToArray();
        var tree=WorkTree.Detour(routes,1,values,default,mapped ? new WorkTree.Storage() : null);
        var changes=new RouteChanges(routes);
        var track=minimum ? changes.Response[1] : changes.Expected[0];
        void Match()
        {
            track.Begin(routes,values);
            var a=new double[routes.Links];
            var b=new double[routes.Links];
            tree.Fold(values,a,minimum);
            tree.FoldChanges(values,b,minimum,track);
            Assert.Equal(a,b);
            var times=new double[routes.Links];
            var steps=new double[routes.Links];
            tree.FoldWithResponse(values,times,values,steps);
            Assert.Equal(a,minimum ? steps : times);
            track.Report();
        }
        Match();
        var profile=new SimulationProfile();
        values[1]=.5;
        profile.Measure(()=>{ Match(); return true; });
        string prefix=minimum ? "work response back" : "expected work out";
        long count=profile.Counts[prefix+" checked suffixes"];
        Assert.InRange(profile.Counts[prefix+" reused suffixes"],1,count-1);
        values[6]=.25;
        Match();
        values[6]=1;
        Match();
        Match();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveUpdates(bool joint) => CheckBridge(joint,false);

    [Fact]
    public void CombinedUpdates() => CheckBridge(true,true);

    private static void CheckBridge(bool joint,bool transfers)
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
            var snap=new TurnSnapshot(session.City,session.Library);
            EmploymentFeedback.UseTransferDetours=transfers;
            EmploymentFeedback full;
            try { full=snap.CalculateTurn(); }
            finally { EmploymentFeedback.UseTransferDetours=false; }
            var profile=new SimulationProfile();
            EmploymentFeedback pilot;
            EmploymentFeedback.SelectiveUpdates=!joint;
            EmploymentFeedback.JointResponse=joint;
            EmploymentFeedback.UseTransferDetours=transfers;
            try { pilot=profile.Measure(()=>snap.CalculateTurn(cache:cache)); }
            finally { EmploymentFeedback.SelectiveUpdates=EmploymentFeedback.JointResponse=EmploymentFeedback.UseTransferDetours=false; }
            Assert.False(pilot.ReusedRoutes);
            Assert.True(pilot.Fractional && pilot.Plan.ShoppingFeedback && pilot.NetworkMode==NetworkMode.Spillback);
            if (transfers)
            {
                Assert.Equal(2,profile.Stages["transfer compilation"].Calls);
                Assert.False(profile.Stages.ContainsKey("transport area selection"));
            }
            if (joint)
            {
                Assert.False(profile.Counts.ContainsKey("route suffix bytes"));
                Assert.Equal(2L*pilot.Rounds.Length,profile.Counts.GetValueOrDefault("joint response directions")+
                    profile.Counts.GetValueOrDefault("unit response directions"));
            }
            else Assert.True(profile.Counts["route suffix bytes"]>0);
            Assert.Equal(full.Review,pilot.Review);
            Assert.Equal(full.Expectations.Delays,pilot.Expectations.Delays);
            Assert.Equal(full.Expectations.Shopping,pilot.Expectations.Shopping);
            Assert.Equal(full.Rounds.Select(x=>x with { Seconds=0 }),pilot.Rounds.Select(x=>x with { Seconds=0 }));
            double crossing=0;
            var sites=full.Plan.Parcels;
            for (int h=0;h<sites.Length;h++)
            for (int j=0;j<sites.Length;j++)
            {
                Assert.Equal(full.Plan.Cost(h,j),pilot.Plan.Cost(h,j));
                Assert.Equal(full.Plan.ShopTime(h,j),pilot.Plan.ShopTime(h,j));
                Assert.Equal(full.Plan.Limited.WorkersAt(h,j),pilot.Plan.Limited.WorkersAt(h,j));
                if (sites[h].X<4*Side && sites[j].X>=6*Side) crossing+=pilot.Plan.Limited.WorkersAt(h,j);
            }
            Assert.Equal(connected,crossing>0);
            cache=pilot;
        }
    }
}
