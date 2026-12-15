using Xunit;

namespace Megablock
{
    internal sealed partial class SpillbackStudy
    {
        [ThreadStatic] internal static Action<int,bool>? OnSupplyCheck;
        [ThreadStatic] internal static int? EarlySwitch;
        [ThreadStatic] internal static bool LocalReset;
        internal int SupplySearches { get; private set; }
        internal double[] Grants() => _flows.Select(f=>f.Grant).ToArray();

        static partial void SupplySwitch(ref int sweeps) => sweeps=EarlySwitch??sweeps;
        static partial void SupplyScratch(ref List<int>? touched)
        {
            if (LocalReset) touched=new();
        }
        partial void TraceSupplySearch() => SupplySearches++;

        // A later supply path cuts both sides of road zero. Its opening
        // queue puts the two totals on opposite sides of a rounding step.
        internal static void RecheckEarlierRoad()
        {
            var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
                [(1,2,1000,10,7200),(0,1,1000,10,7200)],[(0,0),(1,2)],2,0,10);
            var routes=new AccessRoutes(graph,default);
            static EdgeVolume Work(double n)=>new() { WorkOut=n };
            var demand=new AccessRoutes.Demand([Work(128.3),Work(118.8)],
                [new(1,0,Work(118.8))],[0,0,1],0);
            var study=new SpillbackStudy(routes,demand,true,null);
            int exit=study._moves[Assert.Single(study.Roads[0].Outgoing)].Slot;
            int through=study._moves[Assert.Single(study.Roads[1].Outgoing)].Slot;
            ref var earlier=ref study._state[0];
            ref var later=ref study._state[Classes];
            earlier.Queue=9.5;
            earlier.In=study._flows[through].Grant=later.Out=118.8;
            earlier.Out=study._flows[exit].Grant=128.300000000001;
            later.Queue=118.7;
            Assert.True(earlier.Out<=earlier.Queue+earlier.In+SupplyEpsilon);
            study.FinishSupply(default);
            Assert.True(earlier.Out>earlier.Queue+earlier.In+SupplyEpsilon);
            double before=study._flows[exit].Grant;
            study.RecheckPaths(true,default);
            Assert.True(study._flows[exit].Grant<before);
            Assert.Equal(earlier.Out,study._flows[exit].Grant);
            Assert.Equal(earlier.In,study._flows[through].Grant);
            Assert.Equal(later.Out,earlier.In);
            Assert.All(study._state,s=>Assert.True(s.Out<=s.Queue+s.In+SupplyEpsilon));
            Assert.All(study._active,l=>Assert.True(study.Excess(l)<=Epsilon));
        }

        // Test the skipped inequalities against live intermediate grants.
        // This call is omitted entirely from game builds.
        partial void CheckSkipped(int road,int mask)
        {
            if (OnSupplyCheck is not {} observe) return;
            for (int k=0;k<Classes;k++)
            {
                bool skipped=(mask & (1<<k))==0;
                observe(k,skipped);
                if (!skipped) continue;
                ref var s=ref _state[road*Classes+k];
                Assert.True(s.Out<=s.Queue+s.In+SupplyEpsilon);
            }
        }
    }
}

namespace Megablock.Tests
{
    public sealed class SupplyChecks
    {
        [Fact]
        public void PathRounding()
        {
            var profile=new SimulationProfile();
            profile.Measure(()=>{ SpillbackStudy.RecheckEarlierRoad(); return true; });
            Assert.Equal(1,profile.Counts["supply path rechecks"]);
        }

        [Fact]
        public void MixedCycle() => RunMixedCycle();

        [Fact]
        public void EarlyReconciliation()
        {
            // Both heavy classes have residual shortages at the handoff.
            // Every class must still discharge its share of the bottleneck.
            var control=RunMixedCycle();
            Assert.Equal(384,control.SupplySweeps);
            foreach (int limit in new[] {64,128,384})
            {
                SpillbackStudy.EarlySwitch=limit;
                try
                {
                    var study=RunMixedCycle();
                    Assert.Equal(limit,study.SupplySweeps);
                    Assert.True(study.SupplySearches>0);
                    Assert.Equal(control.StorageSweeps,study.StorageSweeps);
                    SpillbackStudy.LocalReset=true;
                    var local=RunMixedCycle();
                    Assert.Equal(study.SupplySearches,local.SupplySearches);
                    Assert.Equal(study.Grants(),local.Grants());
                    Assert.Equal(study.Delays,local.Delays);
                    DecisionStudy.CheckStorageCycle();
                }
                finally
                {
                    SpillbackStudy.LocalReset=false;
                    SpillbackStudy.EarlySwitch=null;
                }
            }
        }

        private static SpillbackStudy RunMixedCycle()
        {
            // Frozen loop. Equal work and shopping requests compete at
            // the entry, and two classes have very little circulation.
            var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(0,1),(2,0),(-1,0)],
                [(0,1,1000,10,7200),(1,2,1000,10,7200),(2,0,1000,10,7200),
                 (1,3,1000,10,7200),(4,0,1000,10,30)],[(0,4),(1,3)],2,0,10);
            var routes=new AccessRoutes(graph,default);
            var s=new TrafficSettings { ShoppingReturnDelayHours=0 };
            foreach (var curve in new[] {s.ToWork,s.FromWork,s.Shopping})
            {
                Array.Clear(curve);
                curve[^1]=100;
            }
            static EdgeVolume Mix(double n,double extra=0) => new() {
                WorkOut=n+extra,WorkBack=n,ShopOut=n,ShopBack=n+extra };
            var demand=new AccessRoutes.Demand([Mix(3.5,490),Mix(1,490),Mix(1,490),Mix(2.5),Mix(2.5)],
                [new(0,1,Mix(1,490)),new(0,3,Mix(2.5)),new(1,2,Mix(1,490)),
                 new(2,0,Mix(1,490)),new(4,0,Mix(2.5))],[0,2,3,4,4,5],0);
            int skipped=0,visited=0;
            SpillbackStudy.OnSupplyCheck=(_,skip)=>{ visited++; if (skip) skipped++; };
            try
            {
                var study=SpillbackStudy.Run(routes,demand,s,true,default,
                    Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray(),null);
                Assert.InRange(skipped,1,visited-1);
                Assert.InRange(study.MaxStorageExcess,0,1e-7);
                Assert.InRange(study.MaxServiceExcess,0,1e-7);
                Assert.InRange(study.Rounding,0,1e-5);
                Assert.All(study.Journeys,j=>{
                    Assert.Equal(2.5,j.Requested,7);
                    Assert.Equal(1.25,j.Finished,7);
                    Assert.Equal(1.25,j.Queued,7);
                    Assert.InRange(Math.Abs(j.Balance),0,1e-5);
                });
                return study;
            }
            finally { SpillbackStudy.OnSupplyCheck=null; }
        }
    }
}
