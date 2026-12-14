using Xunit;

namespace Megablock
{
    internal sealed partial class SpillbackStudy
    {
        [ThreadStatic] internal static Action<int,bool>? OnSupplyCheck;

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
        public void MixedCycle()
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
            }
            finally { SpillbackStudy.OnSupplyCheck=null; }
        }
    }
}
