using System.Diagnostics;
using System.Text.Json;
using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial record EmploymentFeedback
    {
        static partial void Checkpoint(string stage) => TurnProfile.Current?.Mark(stage);
    }

    internal sealed partial class WorkNetwork
    {
        static partial void Checkpoint(string stage) => TurnProfile.Current?.Mark(stage);
    }

    internal sealed partial class SpillbackStudy
    {
        static partial void Checkpoint(string stage) => TurnProfile.Current?.Mark(stage);
        // Measure how much the late sweeps still change the sum of
        // movement grants. A grant is a local flow, never a unique vehicle.
        partial void SampleCuts(bool storage,int sweep,bool finished)
        {
            if (TurnProfile.Current is not { } p || sweep==0 && finished) return;
            if (!finished && sweep!=0 && sweep!=64 && sweep!=128) return;
            var work=storage ? p.Storage : p.Supply;
            double sum=0;
            foreach (ref var m in _moves.AsSpan()) sum+=_flows[m.Slot].Grant;
            if (!finished)
            {
                if (sweep==0) work.Start=sum;
                if (sweep==64) work.After64=sum;
                if (sweep==128) work.After128=sum;
                return;
            }
            work.Cuts+=work.Start-sum;
            if (sweep>64) work.LateCuts64+=work.After64-sum;
            if (sweep>128) work.LateCuts128+=work.After128-sum;
        }

        static partial void Frontier(bool storage,int count,int sweep)
        {
            if (TurnProfile.Current is not { } p) return;
            var work=storage ? p.Storage : p.Supply;
            work.RoadVisits+=count;
            if (sweep>=64) work.LateVisits64+=count;
            if (sweep>=128) work.LateVisits128+=count;
            work.SweepsTotal++;
            if (sweep==0) work.Bins++;
            if (sweep+1==MaxSweeps) work.AtLimit++;
        }
    }

    public static partial class TrafficDemand
    {
        static partial void Proposals(int iteration,int count)
        {
            if (TurnProfile.Current is not { } p) return;
            p.Proposals+=count;
            p.Passes++;
            if (iteration+1==IterationLimit) p.AtLimit++;
        }
    }

    internal sealed partial class FractionalHiring
    {
        static partial void Checkpoint(string stage)
        {
            if (TurnProfile.Current is not {} p) return;
            p.Mark(stage);
            if (stage!="corridor grants") return;
            p.Bids.AddRange(p.Tiers);
            p.Tiers.Clear();
        }
        static partial void Hold(int home,int site,double proposed,double held)
        {
            if (held>0) TurnProfile.Current?.Hold(home,site,proposed,held);
        }
        static partial void AllocationStep(double[] residual,double[]? retryHires)
        {
            if (TurnProfile.Current is not { } p) return;
            if (retryHires==null) p.Tier.Primary=residual.Sum();
            else
            {
                p.Tier.RetryHires=retryHires.Sum();
                p.Tier.RetryResidual=residual.Sum();
            }
        }
    }

    internal sealed partial class Market
    {
        static partial void Checkpoint(string stage) => TurnProfile.Current?.Mark(stage);
        static partial void Offers(int level,TrafficDemand.Allocation result,bool accepted)
        {
            if (TurnProfile.Current is not { } p) return;
            var t=p.Tier;
            t.Level=level;
            if (!accepted)
            {
                t.AfterRefill=result.Residual.Sum();
                t.Unmatched=result.Unmatched.Sum();
            }
            else
            {
                t.PayTrim=result.Residual.Sum()-t.AfterRefill;
                t.Hired=result.Assigned.Sum();
                t.Open=result.Vacant.Sum();
            }
        }
    }

    public sealed partial class WorkAccess
    {
        // No allocation or reprice. Upper bound each home's unresolved
        // pool by the most attractive compatible vacancy at frozen prices.
        // Multiple homes may be looking at the same opening.
        internal object VacancyScreen(WorkNetwork network,double[,] pending)
        {
            var reference=_market!.Reservations!;
            double forecast=0,review=0,stable=0,local=0;
            var stocks=Limited.BySkill!;
            int divide=Parcels.Length==200 ? 10*Side : 25*Side;
            for (int h=0;h<Parcels.Length;h++)
            for (int t=0;t<Levels.Count;t++)
            {
                if (pending[h,t]<=1e-8) continue;
                double stock=stocks[h].Workers[t]*(Parcels[h].Parking?.WorkerShare ?? 1);
                double Available(double net) => Math.Clamp(
                    stock*ReservationWages.Willing(net,reference.Typical[h,t])-stocks[h].Employed[t],0,pending[h,t]);
                double any=0,fresh=0,quiet=0,near=0;
                foreach (var (slot,count) in Choices!.Vacant)
                {
                    if (slot.Level>t || count<=1e-8) continue;
                    int j=slot.Site;
                    var c=Cost(h,j);
                    if (c.Eligibility!=WorkEligibility.Feasible) continue;
                    double wage=QualificationPlan.Pay[slot.Level]*(slot.Office ? Economy![j].OfficePay : 1);
                    double net=reference.Net(wage,c.Total);
                    any=Math.Max(any,net);
                    if (network.HiringStep(h,j)==1) quiet=Math.Max(quiet,net);
                    if ((Parcels[h].X<divide)==(Parcels[j].X<divide)) near=Math.Max(near,net);
                    double raw=network.Raw(h,j,previous:true);
                    if (raw>=0 && raw<=Commute.Budget) fresh=Math.Max(fresh,Math.Min(net,reference.Net(wage,raw)));
                }
                forecast+=Available(any);
                review+=Available(fresh);
                stable+=Available(quiet);
                local+=Available(near);
            }
            return new { forecast,review,stable,local,vacancies=Choices!.Vacant.Values.Sum() };
        }

        static partial void TierBalance(int level,double[,] pending,double[,] hired,ReservationWages.Pool pool)
        {
            if (TurnProfile.Current is not { } p) return;
            var t=p.Tier;
            for (int h=0;h<pending.GetLength(0);h++)
            for (int q=level;q<Levels.Count;q++)
                t.Pending+=pending[h,q];
            p.Pending=pending;
            p.Tiers.Add(t);
            p.Tier=new();
        }
    }

    // Timings are exclusive intervals between checkpoints. All counters and
    // callbacks live in the test assembly. Do not retain assignment matrices.
    internal sealed class TurnProfile(bool[] west)
    {
        [ThreadStatic] internal static TurnProfile? Current;
        internal sealed class Sweeps
        {
            internal double Start,After64,After128;
            public double Cuts { get; set; }
            public double LateCuts64 { get; set; }
            public double LateCuts128 { get; set; }
            public long LateVisits64 { get; set; }
            public long LateVisits128 { get; set; }
            public long RoadVisits { get; set; }
            public int Bins { get; set; }
            public int SweepsTotal { get; set; }
            public int AtLimit { get; set; }
        }
        internal sealed class Hiring
        {
            public int Level { get; set; }
            public double Primary { get; set; }
            public double Held { get; set; }
            public double WestToEast { get; set; }
            public double EastToWest { get; set; }
            public double AtFloor { get; set; }
            public double RetryHires { get; set; }
            public double RetryResidual { get; set; }
            public double AfterRefill { get; set; }
            public double PayTrim { get; set; }
            public double Unmatched { get; set; }
            public double Pending { get; set; }
            public double Hired { get; set; }
            public double Open { get; set; }
        }
        internal sealed class Cost
        {
            public double Seconds { get; set; }
            public long Bytes { get; set; }
        }

        internal double[,]? Pending;
        internal readonly Dictionary<string,Cost> Stages=new();
        internal readonly List<Hiring> Bids=new(),Tiers=new();
        internal readonly Sweeps Supply=new(),Storage=new();
        internal Hiring Tier=new();
        internal long Proposals;
        internal int Passes,AtLimit;
        private long _time=Stopwatch.GetTimestamp(),_bytes=GC.GetAllocatedBytesForCurrentThread();

        internal void Hold(int h,int j,double growth,double held)
        {
            Tier.Held+=held;
            if (west[h] && !west[j]) Tier.WestToEast+=held;
            if (!west[h] && west[j]) Tier.EastToWest+=held;
            if (held>=growth*(1-SimulationParameters.Labour.MinimumResponse-1e-10)) Tier.AtFloor+=held;
        }

        internal void Mark(string stage)
        {
            long now=Stopwatch.GetTimestamp(),bytes=GC.GetAllocatedBytesForCurrentThread();
            if (!Stages.TryGetValue(stage,out var cost)) Stages[stage]=cost=new();
            cost.Seconds+=Stopwatch.GetElapsedTime(_time,now).TotalSeconds;
            cost.Bytes+=bytes-_bytes;
            _time=now;
            _bytes=bytes;
        }

        internal object Result(int round,Employment m,CongestionEstimate c,EconomicRound? outcome)
        {
            double residual=m.Residual.Sum(),westResidual=0;
            for (int h=0;h<west.Length;h++) if (west[h]) westResidual+=m.Residual[h];
            double pay=Tiers.Sum(t=>t.PayTrim);
            double allocation=Tiers.Sum(t=>t.Primary+t.RetryResidual);
            // Each surviving worker can be attributed at most once. Giving
            // every other source full credit bounds the effect of deferrals.
            double held=Tiers.Sum(t=>t.Held);
            double lower=Math.Max(0,residual-pay-allocation);
            Assert.Equal(residual,Tiers[^1].Pending,5);
            Assert.InRange(lower,0,held+1e-5);
            foreach (var t in Tiers)
                Assert.InRange(t.AfterRefill,0,t.Primary+t.Held+t.RetryResidual+1e-5);
            Assert.Equal(c.Free.Workforce.Sum(),m.Assigned.Sum()+m.Unmatched.Sum()+residual,4);
            Assert.Equal(c.Free.Jobs.Sum(),m.Assigned.Sum()+m.Vacant.Sum(),4);
            Assert.InRange(c.MaxServiceExcess,0,1e-7);
            return new { round,outcome,m.Corridors,assigned=m.Assigned.Sum(),unmatched=m.Unmatched.Sum(),
                belowReservation=m.BelowReservation!.Sum(),residual,westResidual,held,lower,pay,allocation,
                seconds=Stages.Values.Sum(x=>x.Seconds),bytes=Stages.Values.Sum(x=>x.Bytes),
                Stages,Supply,Storage,Proposals,Passes,AtLimit,Bids,Tiers,
                c.DemandSeconds,c.ProfileSeconds,c.Periods,c.Spillback,c.MaxServiceExcess,c.Outstanding,c.ResidualOffers,c.Deferred };
        }
    }
}

namespace Megablock.Tests
{
    public sealed class TurnProfileTests
    {
        [Fact]
        public void ObservationPreservesTurn()
        {
            var s=Start(7,1);
            Place(s,0,0,residents:10000,homes:4000);
            Place(s,1,0,shops:1200);
            Place(s,5,0,offices:5000);
            Place(s,6,0,shops:1600);
            Bridge(s,1,5,0,true);
            s.City.Reconcile(s.Library);
            var expected=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            bool[] west=[true,true,false,false];
            int observations=0;
            EmploymentFeedback observed;
            try
            {
                TurnProfile.Current=new(west);
                CongestionEstimate.OnAssignment=(c,m,_)=>{
                    var p=TurnProfile.Current!;
                    p.Result(observations++,m,c,null);
                    Corridor(c,m,CrossingStudy.Crossing(c.Graph,1,5),west);
                    TurnProfile.Current=new(west);
                };
                observed=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            }
            finally
            {
                TurnProfile.Current=null;
                CongestionEstimate.OnAssignment=null;
            }
            Assert.Equal(1+expected.Rounds.Length,observations);
            Assert.Equal(expected.Rounds.Select(x=>x with { Seconds=0 }),observed.Rounds.Select(x=>x with { Seconds=0 }));
            Assert.Equal(expected.Review,observed.Review);
            Assert.Equal(expected.Expectations.Delays,observed.Expectations.Delays);
            Assert.Equal(expected.Expectations.Shopping,observed.Expectations.Shopping);
            Assert.Equal(JsonSerializer.Serialize(expected.Growth!.Total),JsonSerializer.Serialize(observed.Growth!.Total));
        }

        [TrafficBenchmark]
        public void Metropolitan() => Run(Layout.Connected,true,2);

        [TrafficBenchmark]
        public void District()
        {
            Run(Layout.Connected,false,0);
            Run(Layout.Divided,false,0);
        }

        // Demand comparison only. The ramp can queue. These volumes do
        // not claim that every hypothetical request could be served.
        private static object Corridor(CongestionEstimate c,Employment matches,int[] links,bool[] west)
        {
            var s=c.Free.Settings;
            double vehicles=TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
            double hour=Enumerable.Range(0,TrafficSettings.Steps).Max(b=>TrafficSettings.Fraction(s.ToWork,b))
                * TrafficSettings.StepsPerHour;
            double hired=0;
            for (int h=0;h<west.Length;h++)
                if (west[h])
                    foreach (var (j,w) in matches.Workplaces[h])
                        if (!west[j]) hired+=w;
            var legs=links.Select((l,i)=>{
                var pressure=c.Resources[l];
                double work=i<3 ? c.Desired[l].WorkOut : c.Desired[l].WorkBack;
                Assert.Equal(hired*vehicles,work,4);
                return new {l,c.Graph.Links[l].CapacityPerHour,work,pressure.MaxBacklog,
                    delay=i<3 ? pressure.Delay.Out : pressure.Delay.Back};
            }).ToArray();
            return new { hired,vehicles,hour,peakWork=hired*vehicles*hour,legs };
        }

        private static void Run(Layout layout,bool metro,int stopAfter)
        {
            var s=metro ? Metro(layout) : DecisionStudy.District(layout);
            var city=s.City;
            var folder=Path.Combine(TrafficStudy.Folder,metro ? "metro" : "district",layout.ToString());
            Directory.CreateDirectory(folder);
            var hash=Hash(s);
            var west=city.Placements.Select(p=>p.X<(metro?25:10)*Side).ToArray();
            void Save(string key,object value) => File.WriteAllText(Path.Combine(folder,key+".json"),
                JsonSerializer.Serialize(value,new JsonSerializerOptions { WriteIndented=true }));
            Save("input",new {hash,stopAfter,inputs=TrafficStudy.Inputs(city.Traffic)});
            using var stop=new CancellationTokenSource();
            int k=0;
            bool seed=true;
            int[]? crossing=null;
            void Observe(Employment m,CongestionEstimate c,EconomicRound? outcome,double? unserved,WorkAccess? plan=null,WorkNetwork? routes=null)
            {
                var p=TurnProfile.Current!;
                p.Mark(outcome==null ? "seed prices" : "economic monitor");
                var report=p.Result(k,m,c,outcome);
                var screen=metro ? null : plan?.VacancyScreen(routes!,p.Pending!);
                var corridor=layout==Layout.Connected
                    ? Corridor(c,m,crossing??=metro ? CrossingStudy.Crossing(c.Graph) : CrossingStudy.Crossing(c.Graph,9,13),west)
                    : null;
                Save($"round-{k}",new {report,unserved,screen,corridor,peak=Process.GetCurrentProcess().PeakWorkingSet64});
                TurnProfile.Current=new(west);
            }
            CongestionEstimate.OnAssignment=(c,m,shops)=>{
                if (!seed) return;
                seed=false;
                Observe(m,c,null,shops?.Unserved);
            };
            EconomicMonitor.OnRound=(a,network,c,ages,exits,blocks,outcome,events)=>{
                k++;
                Observe(a.Limited,c,outcome,a.Shops!.Unserved,a,network);
                Assert.True(network.Spillback && network.Coordinate);
                Assert.Equal(a.Shops.Demand.Sum(),a.Shops.Unserved+a.Economy!.Sum(b=>b.Customers),4);
                if (k==stopAfter) stop.Cancel();
            };
            try
            {
                TurnProfile.Current=new(west);
                var snapshot=new TurnSnapshot(city,s.Library);
                if (stopAfter>0)
                {
                    Assert.ThrowsAny<OperationCanceledException>(()=>snapshot.Calculate(token:stop.Token,evolve:true));
                    Assert.Equal(stopAfter,k);
                    Assert.True(stop.IsCancellationRequested);
                }
                else
                {
                    var turn=snapshot.Calculate(evolve:true);
                    Assert.Equal(k,turn.Rounds.Length);
                    Save("close",new {turn.Review,turn.Settled,turn.Rounds,turn.Growth!.Total});
                }
                Assert.Equal(hash,Hash(s));
            }
            finally
            {
                TurnProfile.Current=null;
                CongestionEstimate.OnAssignment=null;
                EconomicMonitor.OnRound=null;
            }
        }
    }
}
