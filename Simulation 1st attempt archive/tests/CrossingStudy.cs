using System.Diagnostics;
using System.Text.Json;
using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial class CongestionEstimate
    {
        [ThreadStatic] internal static Action<CongestionEstimate,Employment,RetailPlan?>? OnAssignment;
        partial void TraceAssignment(Employment matches,RetailPlan? retail) => OnAssignment?.Invoke(this,matches,retail);
    }
}

namespace Megablock.Tests
{
    public sealed class CrossingStudy
    {
        // The middle highway link and the two ramps on each leg are mandatory
        // regardless of route shares elsewhere. Index by endpoints, not link IDs.
        internal static int[] Crossing(BoulevardGraph g,int west=24,int east=28)
        {
            int main=Enumerable.Range(0,g.Links.Length).Single(i=>{
                var l=g.Links[i];
                return l.Kind==RoadKind.Highway && g.Nodes[l.From].XCells==west*Side && g.Nodes[l.To].XCells==east*Side;
            });
            var link=g.Links[main];
            int on=g.Incoming[link.From].Single(i=>g.Links[i].Kind==RoadKind.Ramp);
            int off=g.Outgoing[link.To].Single(i=>g.Links[i].Kind==RoadKind.Ramp);
            foreach (int n in new[]{ g.Links[on].From,g.Links[off].To })
            {
                Assert.Contains(g.Incoming[n],i=>g.Links[i].Kind==RoadKind.Boulevard);
                Assert.Contains(g.Outgoing[n],i=>g.Links[i].Kind==RoadKind.Boulevard);
            }
            return [on,main,off,g.Links[off].Opposite,link.Opposite,g.Links[on].Opposite];
        }

        private sealed record Gate(string Kind,double Capacity,double WorkOut,double WorkBack,double ShopOut,
            double ShopBack,double DesiredPeak,double MeteredPeak,double PeakQueue,double EndQueue,double DelaySeconds);
        private static Gate[] Read(CongestionEstimate c,int[] links) => links.Select((id,i)=>{
            var v=c.Desired[id];
            var r=c.Resources[id];
            return new Gate(c.Kind(id),c.Graph.Links[id].CapacityPerHour,v.WorkOut,v.WorkBack,v.ShopOut,v.ShopBack,
                r.DesiredPerHour,r.MeteredPerHour,r.MaxBacklog,r.EndBacklog,i<3 ? r.Delay.Out : r.Delay.Back);
        }).ToArray();

        private sealed record Sample(double Hired,double WestHires,double EastHires,double WestVisits,double EastVisits,
            Gate[] Gates,double Pending,double Residual,double Deferred,double ServiceExcess);

        private static Sample Observe(CongestionEstimate c,Employment m,RetailPlan retail,int[] links)
        {
            var sites=c.Free.Parcels;
            double[] work=new double[2],shop=new double[2];
            int Bank(int i)=>sites[i].X<25*Side ? 0 : 1;
            for (int h=0;h<sites.Length;h++)
            {
                foreach (var (j,n) in m.Workplaces[h]) if (Bank(h)!=Bank(j)) work[Bank(h)]+=n;
                foreach (var (j,n) in retail.ByOrigin[h]) if (Bank(h)!=Bank(j)) shop[Bank(h)]+=n;
            }
            return new(m.Assigned.Sum(),work[0],work[1],shop[0],shop[1],Read(c,links),
                c.Outstanding,c.ResidualOffers,c.Deferred,c.MaxServiceExcess);
        }

        private static void Run(bool shoppingCars,bool feedback=false)
        {
            var s=Metro(Layout.Connected);
            if (!shoppingCars) s.City.Traffic.ShoppingCarModePercent=0;
            string hash=Hash(s);
            var samples=new List<Sample>();
            int[]? links=null;
            CongestionEstimate.OnAssignment=(c,m,r)=>{
                links??=Crossing(c.Graph);
                samples.Add(Observe(c,m,r!,links));
            };
            EmploymentFeedback t;
            long start=GC.GetAllocatedBytesForCurrentThread();
            var timer=Stopwatch.StartNew();
            try
            {
                var snapshot=new TurnSnapshot(s.City,s.Library,freezeNaturalChange:false,shoppingFeedback:feedback);
                t=snapshot.Calculate(networkMode:NetworkMode.Reroute,evolve:true);
                Assert.True(snapshot.Commit(s,t));
            }
            finally { CongestionEstimate.OnAssignment=null; }
            timer.Stop();
            long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
            var a=t.Plan;
            var expected=links!.Select((id,i)=>i<3 ? t.Expectations.Delays[id].Out : t.Expectations.Delays[id].Back).ToArray();
            double min=double.PositiveInfinity;
            int feasible=0;
            for (int h=0;h<a.Parcels.Length;h++)
            {
                if (a.Parcels[h].X>=25*Side || a.Workforce[h]<=0) continue;
                for (int j=0;j<a.Jobs.Length;j++)
                {
                    if (a.Parcels[j].X<25*Side || a.Jobs[j]<=0 || a.Compatibility(h,j)<=0) continue;
                    var cost=a.Cost(h,j);
                    min=Math.Min(min,cost.Total);
                    if (cost.Eligibility==WorkEligibility.Feasible) feasible++;
                }
            }
            var report=new {denied=a.Economy!.Sum(b=>b.RoadDenied),hash,t.Parameters,elapsed=timer.Elapsed.TotalSeconds,bytes,peak=Process.GetCurrentProcess().PeakWorkingSet64,
                t.Settled,t.Review,t.Plan.Congestion!.Periods,samples,expected,min,feasible,
                t.Behaviour!.ServedVisits,t.Behaviour.UnservedVisits,t.Growth!.Total};
            Directory.CreateDirectory(TrafficStudy.Folder);
            File.WriteAllText(Path.Combine(TrafficStudy.Folder,feedback ? "dynamic-crossing.json" : shoppingCars ? "crossing.json" : "crossing-no-shop-cars.json"),
                JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            Assert.Equal(t.Rounds.Length+1,samples.Count);
            Assert.Equal(t.Review!.Filled,samples[^1].Hired,4);
            Assert.All(samples,r=>Assert.InRange(r.ServiceExcess,0,1e-7));
            Assert.True(samples[0].WestHires>0);
            if (feedback)
            {
                var final=samples[^1];
                Assert.True(final.WestHires>0);
                Assert.True(report.denied>0 && report.denied<=report.UnservedVisits+1e-6);
                Assert.Equal(report.ServedVisits,a.Economy!.Sum(b=>b.Customers),4);
                Assert.Equal(report.ServedVisits+report.UnservedVisits,a.Economy!.Sum(b=>b.VisitsRequested),4);
                foreach (var g in final.Gates)
                    Assert.InRange(g.WorkOut+g.WorkBack+g.ShopOut+g.ShopBack,0,24*g.Capacity+1e-7);
                return;
            }
            for (int i=0;i<6;i++)
            {
                double smooth=0;
                foreach (var r in samples.Take(t.Rounds.Length))
                    smooth+=SimulationParameters.Solver.NetworkWeight*(r.Gates[i].DelaySeconds-smooth);
                Assert.Equal(smooth,expected[i],6);
            }
        }

        [TrafficBenchmark(historical:true)]
        public void DynamicBridge() => Run(true,true);

        [TrafficBenchmark(historical:true)]
        public void TraceBridge()
        {
            Run(true);
            Run(false);
        }
    }
}
