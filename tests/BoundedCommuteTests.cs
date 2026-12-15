using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial record EmploymentFeedback
    {
        [ThreadStatic] internal static bool BoundDetours;
        [ThreadStatic] internal static bool UseTransferDetours;
        [ThreadStatic] internal static bool MergeAreas;
        [ThreadStatic] internal static bool SelectiveUpdates;
        [ThreadStatic] internal static bool JointResponse;
        static partial void StudyDetours(WorkNetwork network,TurnAccessibility access,CancellationToken token)
        {
            if (BoundDetours) network.DetourBounds=access;
            if (UseTransferDetours) network.TransferDetours=true;
            if (MergeAreas) network.MergeTransferAreas=true;
            if (SelectiveUpdates) network.TrackChanges();
            network.JointResponse=JointResponse;
        }
    }
}

namespace Megablock.Tests
{
    public sealed class BoundedCommuteTests
    {
        // One origin, with every other parcel offering work. The prices below
        // are controlled inputs to the two route searches, independent of bids.
        private sealed class Fixture
        {
            internal readonly AccessRoutes Routes;
            internal readonly TurnAccessibility Bounds;
            internal readonly WorkAccess Free;
            internal readonly WorkNetwork Full,Bounded;
            private readonly CongestionEstimate _pressure;

            internal Fixture(BoulevardGraph graph)
            {
                int n=graph.Gates.Length;
                var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i,0,1,1,
                    i==0 ? 100 : 0,i==0 ? 0 : 100,i==1 ? 100 : 0)).ToArray();
                var pm=TravelTable.Create(n);
                var am=pm.Transpose();
                Routes=new(graph,default,am,pm,sites);
                Bounds=new(sites,am,pm,default);
                Free=WorkAccess.Evaluate(sites,new(),am,pm,default,graph,feedback:true);
                Full=new(Free,Routes,NetworkMode.Spillback,default,false) { Coordinate=true };
                Bounded=new(Free,Routes,NetworkMode.Spillback,default,false) { Coordinate=true,DetourBounds=Bounds };
                _pressure=CongestionEstimate.Price(Free,Routes,Free.Limited,default,network:Full);
            }

            internal Commute[] Check(GateDelay[] delays)
            {
                var full=Full.Begin(_pressure,delays,delays,default);
                var bounded=Bounded.Begin(_pressure,delays,delays,default);
                int n=Free.Parcels.Length;
                var result=new Commute[n];
                for (int h=0;h<n;h++)
                for (int j=0;j<n;j++)
                {
                    var expected=new Commute(full.Out[h][j],full.Back[h][j]);
                    var actual=new Commute(bounded.Out[h][j],bounded.Back[h][j]);
                    Assert.Equal(expected.Eligibility,actual.Eligibility);
                    if (Bounds.WorkRoute(h,j)) Assert.Equal(expected,actual);
                    if (h==0) result[j]=actual;
                }
                return result;
            }
        }

        [Theory]
        [InlineData(2700,2700,WorkEligibility.Feasible)]
        [InlineData(1800,3300,WorkEligibility.Feasible)]
        [InlineData(3600,1500,WorkEligibility.Feasible)]
        [InlineData(1800,3600,WorkEligibility.Feasible)]
        [InlineData(1800,3601,WorkEligibility.OverBudget)]
        [InlineData(3000,3000,WorkEligibility.OverBudget)]
        [InlineData(1200,0,WorkEligibility.Unreachable)]
        public void DailyBudget(int am,int pm,WorkEligibility expected)
        {
            var graph=BoulevardGraph.FromDirected([(0,0),(1,0)],
                [(0,1,am-20,1,1000),(1,0,pm-20,1,pm==0 ? 0 : 1000)],[(0,0),(1,1)],2,10,5);
            var f=new Fixture(graph);
            var cost=f.Check(new GateDelay[f.Routes.Gates])[1];
            Assert.Equal(am,cost.Out);
            Assert.Equal(pm==0 ? double.PositiveInfinity : pm,cost.Back);
            Assert.Equal(expected,cost.Eligibility);
            Assert.Equal(expected==WorkEligibility.Feasible,f.Bounds.WorkRoute(0,1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TransitAndRecovery(bool mapped)
        {
            // Site 1 has a long driveway. Driving past that workplace on
            // the bypass to site 2 does not incur its access cost.
            var g=BoulevardGraph.FromDirected([(0,0),(1,1),(2,0),(3,0),(4,0)],
                [(0,2,100,1,1000),(0,1,100,1,1000),(1,2,100,1,1000),(2,3,100,1,1000),
                 (3,0,100,1,1000),(4,3,9000,1,1000),(3,4,9000,1,1000)],
                [(0,0),(1,1),(2,3),(3,4)],4,0,5);
            g.Gates[1]=new([1],3000,5);
            TravelTable.ForceMapped=mapped;
            try
            {
                var f=new Fixture(g);
                var delays=new GateDelay[f.Routes.Gates];
                delays[0]=new(1000,0);
                delays[1]=new(25,0);
                delays[3]=new(6000,0);
                var before=f.Routes.Costs(f.Free,delays,default,shopping:true);
                var profile=new SimulationProfile();
                var peak=profile.Measure(()=>f.Check(delays));
                Assert.True(profile.Counts["bounded detour settled links"]<profile.Counts["full detour settled links"]);
                Assert.Equal(2,profile.Counts["detour candidate legs"]);
                Assert.False(f.Bounds.WorkRoute(0,1));
                Assert.True(f.Bounds.WorkRoute(0,2));
                Assert.Equal(3125,peak[1].Out);
                Assert.Equal(6325,peak[2].Out);
                Assert.Equal(WorkEligibility.OverBudget,peak[2].Eligibility);
                var after=f.Routes.Costs(f.Free,delays,default,shopping:true);
                Assert.Equal(3125,after.Out[0][1]);
                Assert.True(f.Bounds.ShoppingCandidate(0,1));
                for (int h=0;h<4;h++)
                {
                    Assert.Equal(before.Out[h].Copy(),after.Out[h].Copy());
                    Assert.Equal(before.Back[h].Copy(),after.Back[h].Copy());
                }
                // Reprice the same detour with a cooler shared trunk.
                delays[3]=default;
                var recovered=f.Check(delays);
                Assert.Equal(new Commute(325,100),recovered[2]);
                Assert.Equal(WorkEligibility.Feasible,recovered[2].Eligibility);
            }
            finally { TravelTable.ForceMapped=false; }
        }

        [Fact]
        public void AccessTies()
        {
            // Node 0 settles first. Gate order prefers node 1 at the same
            // cost. Site 2 shares the destination's access and needs no road.
            var graph=BoulevardGraph.FromDirected([(0,0),(1,1),(2,0),(3,0)],
                [(0,2,1,1,100),(1,2,1,1,100),(2,0,1,1,100),(3,2,6000,1,100)],
                [(0,1),(0,0),(1,2),(2,2),(3,3)],4,0,0);
            var f=new Fixture(graph);
            var costs=new double[f.Routes.Gates];
            for (int l=0;l<f.Routes.Links;l++) costs[l]=graph.Links[l].TimeSeconds;
            var targets=new DetourTargets(graph,f.Bounds.WorkRoute,[0,2,3],false);
            var full=WorkTree.Detour(f.Routes,1,costs,default);
            var bounded=WorkTree.Detour(f.Routes,1,costs,default,targets:targets);
            Assert.Equal(1,full.Entry(0));
            Assert.Equal(full.Entry(0),bounded.Entry(0));
            Assert.Equal(-1,bounded.Entry(2));
            Assert.Equal(-1,bounded.Entry(3));
            Assert.True(targets.Complete);
        }

        private static EmploymentFeedback CompareTurn(EditorSession s,EmploymentFeedback? cache=null)
        {
            var snapshot=new TurnSnapshot(s.City,s.Library);
            var full=snapshot.CalculateTurn();
            EmploymentFeedback sparse;
            EmploymentFeedback.SparseWork=true;
            try { sparse=snapshot.CalculateTurn(cache:cache); }
            finally { EmploymentFeedback.SparseWork=false; }
            Assert.False(sparse.ReusedRoutes);
            Assert.Equal(full.Review,sparse.Review);
            Assert.Equal(full.Rounds.Select(r=>r with { Seconds=0 }),sparse.Rounds.Select(r=>r with { Seconds=0 }));
            Assert.Equal(full.Expectations.Delays,sparse.Expectations.Delays);
            Assert.Equal(full.Expectations.Shopping,sparse.Expectations.Shopping);
            Assert.Equal(full.Departures,sparse.Departures);
            static object Counts(Catchment c) => (c.InRange,c.LastFiveMinutes,c.OverBudget,c.Unreachable,c.Unknown);
            Assert.Equal(full.Plan.JobsFrom.Select(Counts),sparse.Plan.JobsFrom.Select(Counts));
            Assert.Equal(full.Plan.WorkersFor.Select(Counts),sparse.Plan.WorkersFor.Select(Counts));
            EmploymentFeedback bounded;
            EmploymentFeedback.BoundDetours=true;
            try { bounded=snapshot.CalculateTurn(cache:cache); }
            finally { EmploymentFeedback.BoundDetours=false; }
            Assert.True(bounded.Fractional && bounded.Plan.ShoppingFeedback && bounded.NetworkMode==NetworkMode.Spillback);
            Assert.False(bounded.ReusedRoutes);
            Assert.Equal(full.Review,bounded.Review);
            Assert.Equal(full.Rounds.Select(r=>r with { Seconds=0 }),bounded.Rounds.Select(r=>r with { Seconds=0 }));
            Assert.Equal(full.Expectations.Delays,bounded.Expectations.Delays);
            Assert.Equal(full.Expectations.Shopping,bounded.Expectations.Shopping);
            Assert.Equal(full.Departures,bounded.Departures);
            var plan=bounded.Plan;
            for (int h=0;h<plan.Parcels.Length;h++)
            for (int j=0;j<plan.Parcels.Length;j++)
            {
                var before=full.Plan.Cost(h,j);
                Assert.Equal(before,sparse.Plan.Cost(h,j));
                Assert.Equal(full.Plan.ShopTime(h,j),sparse.Plan.ShopTime(h,j));
                Assert.Equal(full.Plan.Limited.WorkersAt(h,j),sparse.Plan.Limited.WorkersAt(h,j));
                var after=plan.Cost(h,j);
                Assert.Equal(before.Eligibility,after.Eligibility);
                if (full.Plan.Congestion!.Free.Cost(h,j).Eligibility==WorkEligibility.Feasible)
                    Assert.Equal(before,after);
                Assert.Equal(full.Plan.ShopTime(h,j),plan.ShopTime(h,j));
                Assert.Equal(full.Plan.Limited.WorkersAt(h,j),plan.Limited.WorkersAt(h,j));
            }
            return bounded;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LongCorridor(bool skillBarrier)
        {
            var s=Start(64,1);
            for (int x=0;x<64;x++)
                Place(s,x,0,x%16==0 ? 4000 : 0,x%16==3 ? 3400 : 0,100,x%16==0 ? 1800 : 0);
            // Fractional bidding can give every reachable site positive
            // flow. Force one travel-feasible pair to have no legal bid.
            if (skillBarrier)
            {
                var p=s.City.Placements;
                p[0]=p[0] with { Stock=p[0].Stock! with { Skills=new(0,0,WorkerWeights:new(1,0,0,0,0)) } };
                p[3]=p[3] with { Stock=p[3].Stock! with { Skills=new(0,0,JobWeights:new(0,0,0,0,1)) } };
            }
            s.City.Reconcile(s.Library);
            var plan=CompareTurn(s).Plan;
            var free=plan.Congestion!.Free;
            Assert.Contains(free.JobsFrom,c=>c.InRange>0 && c.OverBudget>0);
            if (skillBarrier)
            {
                int h=Array.FindIndex(plan.Parcels,p=>p.X==0);
                int j=Array.FindIndex(plan.Parcels,p=>p.X==3*Side);
                Assert.True(plan.Workforce[h]>0 && plan.Jobs[j]>0);
                Assert.Equal(0,plan.Compatibility(h,j));
                Assert.Equal(WorkEligibility.Feasible,plan.Cost(h,j).Eligibility);
                Assert.Equal(0,plan.Limited.WorkersAt(h,j));
            }
        }

        [Fact]
        public void Bridge()
        {
            // Reuse the same snapshot inputs for the full and bounded solve.
            // Editing a missing highway exit must invalidate the old bounds.
            var s=Start(10,4);
            for (int y=0;y<4;y++)
            for (int x=0;x<8;x++)
                Place(s,x<4 ? x : x+2,y,4000,x>=4 ? 3500 : 0,200,2000);
            ReferenceCities.Bridge(s,3,7,2,false);
            EmploymentFeedback? cache=null;
            foreach (bool connected in new[]{false,true})
            {
                if (connected) Assert.True(s.ToggleHighwayExit(new(7*Side,2*Side+Side/2,1,0)));
                s.City.Reconcile(s.Library);
                var bounded=CompareTurn(s,cache);
                double crossing=0;
                var plan=bounded.Plan;
                for (int h=0;h<plan.Parcels.Length;h++)
                for (int j=0;j<plan.Parcels.Length;j++)
                {
                    double hired=plan.Limited.WorkersAt(h,j);
                    if (plan.Parcels[h].X<4*Side && plan.Parcels[j].X>=6*Side) crossing+=hired;
                }
                if (connected) Assert.True(crossing>0);
                else Assert.Equal(0,crossing);
                cache=bounded;
            }
        }
    }
}
