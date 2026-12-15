using Xunit;
using Xunit.Abstractions;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial record EmploymentFeedback
    {
        [ThreadStatic] internal static bool SparseWork;
        static partial void StudySparse(ref bool sparse) => sparse=SparseWork;
    }
}

namespace Megablock.Tests
{
    public sealed class SparseWorkTests(ITestOutputHelper output)
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RoundTripIndex(bool mapped)
        {
            const int n=135;
            var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i,0,1,1,100,20,1)).ToArray();
            var am=TravelTable.Create(n,mapped);
            var pm=TravelTable.Create(n,mapped);
            int[] homes=Enumerable.Range(0,n).Where(h=>h%3!=2).ToArray();
            int[] jobs=Enumerable.Range(1,n-1).Where(j=>j%4!=3).ToArray();
            foreach (int h in homes)
            foreach (int j in jobs)
            {
                am[h][j]=1800;
                pm[h][j]=h==1 || h!=3 && (j+h)%3==0 ? 3601 : 3600;
            }
            pm[0][jobs[63]]=double.NaN;
            pm[0][jobs[64]]=-1;
            am[0][jobs[65]]=pm[0][jobs[65]]=double.PositiveInfinity;
            var access=new TurnAccessibility(sites,am,pm,default);
            var pairs=new WorkPairs(homes,jobs,access,am,pm,default);
            var packed=TravelTable.WorkRows(homes.Length,jobs.Length,3,mapped,pairs.ByHome);
            var offers=new WorkOffers(homes.Length,jobs.Length,mapped,pairs);
            long total=0;
            for (int h=0;h<homes.Length;h++)
            {
                int slot=0;
                offers.Clear(h);
                for (int j=0;j<jobs.Length;j++)
                {
                    var trip=new Commute(am[homes[h]][jobs[j]],pm[homes[h]][jobs[j]]);
                    bool retain=trip.Eligibility is WorkEligibility.Feasible or WorkEligibility.Uncertain or WorkEligibility.NotMeasured;
                    Assert.Equal(retain,pairs.ByJob[j].Find(h)>=0);
                    Assert.Equal(retain ? slot : -1,pairs.ByHome[h].Find(j));
                    if (!retain) continue;
                    packed[h][3*slot+2]=h*n+j;
                    offers.Set(h,j,h*n+j);
                    slot++;
                }
                offers.Flush(h);
                Assert.Equal(slot*3,packed[h].Length);
                total+=slot;
            }
            Assert.Equal(total,pairs.Count);
            Assert.Equal(0,pairs.ByHome[1].Count);
            Assert.Throws<IndexOutOfRangeException>(()=>packed[1][0]=42);
            Assert.Throws<InvalidOperationException>(()=>pairs.ByHome[1].Slot(0));
            var morning=offers.Reader(false);
            for (int j=0;j<jobs.Length;j++)
            {
                var row=morning(j);
                int slot=0;
                foreach (int h in pairs.ByJob[j])
                {
                    Assert.Equal(slot++,pairs.ByJob[j].Slot(h));
                    Assert.Equal(h*n+j,row[h]);
                }
                Assert.Equal(slot,pairs.ByJob[j].Count);
            }
            var evening=offers.Reader(true);
            for (int h=0;h<homes.Length;h++)
            {
                var row=evening(h);
                int slot=0;
                foreach (int j in pairs.ByHome[h])
                {
                    Assert.Equal(h*n+j,packed[h][3*slot+2]);
                    slot++;
                    Assert.Equal(h*n+j,row[j]);
                }
            }
            Assert.Throws<OperationCanceledException>(()=>new WorkPairs(homes,jobs,access,am,pm,new(true)));
            // A temporarily high price must not evict an unassigned candidate.
            access.Pairs=pairs;
            foreach (int seconds in new[]{3601,3600})
            {
                pm[0][1]=seconds;
                var priced=new EmploymentCandidates(am,pm,access,default,live:true);
                Assert.Equal(seconds==3600,priced.Reach(0,1,0));
                Assert.False(priced.Reach(0,jobs[63],0));
                Assert.False(priced.Reach(0,jobs[64],0));
                Assert.False(priced.Reach(0,jobs[65],0));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExcludedDetour(bool mapped)
        {
            // Both expensive jobs use a 200 s bypass after a delay on the
            // 100 s direct road. Only the first has a legal return.
            var graph=BoulevardGraph.FromDirected([(0,0),(1,1),(2,0),(3,0)],
                [(0,2,100,1,1000),(0,1,100,1,1000),(1,2,100,1,1000),(2,0,5400,1,1000),
                 (2,3,100,1,1000)],[(0,0),(1,2),(2,3),(3,1)],4,0,5);
            var sites=Enumerable.Range(0,4).Select(i=>new TrafficParcel(i,0,1,1,
                i==0 ? 100 : 0,i==0 ? 0 : 100,0)).ToArray();
            TravelTable.ForceMapped=mapped;
            try
            {
                var pm=TravelTable.Create(4);
                var am=pm.Transpose();
                var routes=new AccessRoutes(graph,default,am,pm,sites);
                var access=new TurnAccessibility(sites,am,pm,default);
                var free=WorkAccess.Evaluate(sites,new(),am,pm,default,graph,feedback:true);
                var full=new WorkNetwork(free,routes,NetworkMode.Spillback,default,false) { Coordinate=true };
                var sparse=new WorkNetwork(free,routes,NetworkMode.Spillback,default,false,access) { Coordinate=true };
                var pressure=CongestionEstimate.Price(free,routes,free.Limited,default,network:full);
                var delay=new GateDelay[routes.Gates];
                Assert.False(access.WorkRoute(0,1));
                Assert.False(access.WorkRoute(0,2));
                foreach (int seconds in new[]{500,0,300})
                {
                    delay[0]=new(seconds,0);
                    var a=full.Begin(pressure,delay,delay,default);
                    var b=sparse.Begin(pressure,delay,delay,default);
                    Assert.Equal(seconds==0 ? 100 : 200,b.Out[0][1]);
                    Assert.Equal(double.PositiveInfinity,b.Back[0][2]);
                    Assert.Equal(a.Out[0].Copy(),b.Out[0].Copy());
                    Assert.Equal(a.Back[0].Copy(),b.Back[0].Copy());
                }
            }
            finally { TravelTable.ForceMapped=false; }
        }

        [Fact]
        public void ColdAndWarmCommit()
        {
            EditorSession City()
            {
                var s=Start(64,1);
                for (int x=0;x<64;x++)
                    Place(s,x,0,x%16==0 ? 4000 : 0,x%16==3 ? 3400 : 0,100,x%16==0 ? 1800 : 0);
                s.City.Reconcile(s.Library);
                return s;
            }
            var control=City();
            var variant=City();
            foreach (bool warm in new[]{false,true})
            {
                var a=new TurnSnapshot(control.City,control.Library);
                var b=new TurnSnapshot(variant.City,variant.Library);
                var baseline=new SimulationProfile();
                var expected=baseline.Measure(()=>a.CalculateTurn());
                var profile=new SimulationProfile();
                EmploymentFeedback actual;
                EmploymentFeedback.SparseWork=true;
                try { actual=profile.Measure(()=>b.CalculateTurn()); }
                finally { EmploymentFeedback.SparseWork=false; }
                Assert.Equal(warm,actual.Warm);
                Assert.True(profile.Counts["stored work pairs"]<profile.Counts["active work rectangle"]);
                Assert.Equal(expected.Review,actual.Review);
                var pressure=actual.Plan.Congestion!;
                output.WriteLine($"Warm {warm}, pairs {profile.Counts["stored work pairs"]}/{profile.Counts["active work rectangle"]}, "+
                    $"rounds {actual.Rounds.Length}, settled {actual.Settled}, assigned {actual.Plan.Limited.Assigned.Sum():R}, "+
                    $"unmatched {actual.Plan.Limited.Unmatched.Sum():R}, residual {actual.Plan.Limited.Residual.Sum():R}, "+
                    $"queued {pressure.Spillback?.Queued}, held {pressure.Spillback?.Held}, outstanding {pressure.Outstanding}, "+
                    $"candidate observations {profile.Stages["route observations"].Seconds:F5}s, control {baseline.Stages["route observations"].Seconds:F5}s");
                output.WriteLine(System.Text.Json.JsonSerializer.Serialize(actual.Review));
                Assert.True(a.Commit(control,expected));
                Assert.True(b.Commit(variant,actual));
                Assert.Equal(OutcomeFingerprint.Capture(control.City,expected),OutcomeFingerprint.Capture(variant.City,actual));
            }
        }
    }
}
