using Xunit;
using static Megablock.Tests.CommodityLtmTests;

namespace Megablock.Tests;

public class TrafficGameplayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private TrafficReport Run(PhysicalRunInput input, int bins = 4, double h = 10,
        BoundaryService[]? service = null, Action<MulticommodityLtmRun, double>? check = null,
        Action<BoundaryEvent>? observe = null)
    {
        var run = new MulticommodityLtmRun(input, new LtmOptions {
            Bins = bins, StepCap = h, CheckEveryStep = true, Service = service ?? [], Observe = observe
        });
        int n = 0;
        while (run.Advance()) check?.Invoke(run, ++n * run.Grid.StepSeconds);
        var r = run.Finish();
        Assert.InRange(Math.Abs(r.Residual), 0, LinkTolerance.Network(r.Scheduled));
        Assert.Equal(r.Scheduled, r.Arrivals, 6);
        Assert.Equal(r.Time.Total.RoadVehicleSeconds, r.RoadTime.Sum(), 6);
        Assert.Equal(r.Time.Total.QueueVehicleSeconds, r.Time.BySource.Sum(q => q.QueueVehicleSeconds), 6);
        output.WriteLine($"offered {r.Scheduled:F4} first bin exits {r.DischargeOf(0,0):F4} " +
            $"road {r.Time.EndRoad[0]:F4} held {r.Time.EndQueue[0]:F4} peak {r.Time.PeakQueue.Max():F4} " +
            $"queue seconds {r.QueueVehicleSeconds:F4} road seconds {r.Time.Total.RoadVehicleSeconds:F4}");
        return r;
    }

    private static PhysicalRunInput Pulse(double vehicles) =>
        Compile(Chain(1,1).Demand.Graph, [new(0,1,true,false,0,vehicles)]);

    [Theory, InlineData(10), InlineData(5)]
    public void FreePulse(double h)
    {
        var r = Run(Pulse(300), h: h, check: (run,t) =>
            Assert.Equal(0.5 * Math.Clamp(t - 27.648, 0, 600), run.Boundaries.B[0], 8));
        Assert.Equal(300, r.Arrivals, 8);
        Assert.Equal(0, r.QueueVehicleSeconds, 8);
        Assert.Equal(27.648, r.Time.Total.RoadVehicleSeconds / 300, 8);
    }

    [Fact]
    public void ClosedSink()
    {
        double drained = 0;
        var r = Run(Pulse(480), service: [new(0,-1,[Rate(0,600,0)])], check: (run,t) =>
        {
            var b = run.Boundaries;
            Assert.InRange(b.A[0] - b.B[0], -1e-9, 107.52 + 1e-9);
            if (t <= 600) Assert.Equal(0, b.B[0]);
            if (t >= 600 && t <= 680)
                Assert.Equal(107.52 + Math.Max(0,t - 679.872), b.A[0], 8);
            if (drained == 0 && b.B[0] >= 480 - 1e-8) drained = t;
        });
        Assert.Equal(372.48, r.Time.EndQueue[0], 7);
        Assert.Equal(480, r.Arrivals, 7);
        Assert.InRange(drained,1080,1100);
        output.WriteLine($"drained at {drained} seconds");
    }

    [Fact]
    public void Widening()
    {
        TrafficReport Case(double capacity)
        {
            var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
                [(0,1,384,50/3.6,3600),(1,2,384,50/3.6,capacity)], [(0,0),(1,2)],2,10,30);
            return Run(Compile(graph,[new(0,1,true,false,0,480),new(0,1,true,false,1,480)]),
                check: (run,t) => Assert.InRange(run.Boundaries.Enter[1],0,capacity / 360 + 1e-9));
        }
        var a = Case(1800);
        var b = Case(2700);
        Assert.True(a.Time.EndQueue[1] > 0 && b.QueueVehicleSeconds < a.QueueVehicleSeconds);
        Assert.True(b.DischargeOf(0,1) >= a.DischargeOf(0,1) * 1.05);
        Assert.Equal(a.Discharge, Case(1800).Discharge);
    }

    [Fact]
    public void MovementRelief()
    {
        var (graph, incoming, straight, _) = TrafficFixtures.SignalArms();
        var input = Compile(graph,[new(0,1,true,false,0,420)],
            Enumerable.Range(0,4).Select(i => new GreenPatch(incoming,i,0,0.8)).ToArray());
        TrafficReport Case(double cap) => Run(input, service: [new(incoming,straight,[Rate(0,2400,cap)])],
            check: (run,t) => Assert.InRange(run.Boundaries.Leave[incoming],0,cap * run.Grid.StepSeconds + 1e-9));
        var a = Case(0.4);
        var b = Case(0.6);
        Assert.True(a.Time.EndQueue[0] > 0 && b.DischargeOf(incoming,0) > 1.05 * a.DischargeOf(incoming,0));
        Assert.True(b.QueueVehicleSeconds < a.QueueVehicleSeconds);
        Assert.Equal(a.Discharge, Case(0.4).Discharge);
    }

    [Fact]
    public void ForkRecovery()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(1,-1)],
            [(0,1,384,50/3.6,3600),(1,2,384,50/3.6,3600),(1,3,384,50/3.6,3600)],
            [(0,0),(1,2),(2,3),(3,1)],4,10,30);
        var input = Compile(graph,[new(0,1,true,false,0,300),new(0,2,true,false,0,300),new(3,1,true,false,0,480)]);
        var r = Run(input, service: [new(0,2,[Rate(0,600,0)])], check: (run,t) =>
        {
            if (t <= 600) Assert.Equal(0, run.Arrivals[8]);
            Assert.InRange(run.Boundaries.Enter[1],0,10 + 1e-9);
            Assert.InRange(run.Boundaries.A[0] - run.Boundaries.B[0],-1e-8,107.52 + 1e-8);
        });
        Assert.True(r.Time.EndQueue[0] > 0 && r.DischargeOf(0,0) > 0);
        Assert.Equal(1080, r.Arrivals, 6);
    }

    [Fact]
    public void RingWithEgress()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(1,1),(0,1)],
            Enumerable.Range(0,4).Select(i => (i,(i+1)%4,100d,10d,3600d)).ToArray(),
            Enumerable.Range(0,4).Select(i => (i,i)).ToArray(),4,10,30);
        // Same ring, each trip can now terminate on its first road.
        var input = Compile(graph, Enumerable.Range(0,4).Select(i =>
            new ExogenousOffer(i,(i+1)%4,true,false,0,600)).ToArray());
        var r = Run(input, service: Enumerable.Range(0,4).Select(i =>
            new BoundaryService(i,-1,[Rate(0,100,0)])).ToArray());
        Assert.True(r.Time.PeakQueue.Max() > 0);
        Assert.Equal(2400,r.Arrivals,6);
    }

    [Theory, InlineData(50), InlineData(2000), InlineData(5000)]
    public void SafeGrid(double length)
    {
        var input = Chain(1,1,length);
        var run = new MulticommodityLtmRun(input);
        var link = Assert.Single(run.Boundaries.Links);
        Assert.Equal(length * 0.28,link.Storage,8);
        Assert.Equal(600 / Math.Ceiling(600 / Math.Min(20,Math.Min(link.ForwardDelay,link.BackwardDelay))),
            run.Grid.StepSeconds,9);
        Assert.InRange(run.HistoryBytes,1,100000);
        Assert.Equal(length / (50 / 3.6),link.ForwardDelay,9);
    }

    [Fact]
    public void Concentration()
    {
        TrafficReport Case(double mass) => Run(Pulse(mass),service: [new(0,-1,[Rate(0,2400,0.5)])]);
        var low = Case(180);
        var high = Case(480);
        Assert.Equal(0,low.QueueVehicleSeconds,7);
        Assert.True(high.Time.EndQueue[0] > 0 && high.Time.Total.TotalSeconds / 480 > low.Time.Total.TotalSeconds / 180);
        Assert.Equal(low.Discharge,Case(180).Discharge);
    }

    [Fact]
    public void ParallelRoutes()
    {
        TrafficReport Case(bool first, bool second)
        {
            var edges = new List<(int,int,double,double,double)>();
            foreach (int i in new[]{1,2})
                if (i == 1 ? first : second)
                {
                    edges.Add((0,i,384,50/3.6,1800));
                    edges.Add((i,3,384,50/3.6,3600));
                }
            var graph = BoulevardGraph.FromDirected([(0,0),(1,1),(1,-1),(2,0)],edges.ToArray(),[(0,0),(1,3)],2,10,30);
            var input = Compile(graph,[new(0,1,true,false,0,480)]);
            Assert.All(input.Queues, q => Assert.True(graph.Links[q.Link].To == 1 ? first : second));
            return Run(input);
        }
        var single = Case(true,false);
        var both = Case(true,true);
        Assert.Equal(240,both.AdmittedOf(0,0),7);
        Assert.Equal(240,both.AdmittedOf(2,0),7);
        Assert.True(single.QueueVehicleSeconds > 0 && both.QueueVehicleSeconds < single.QueueVehicleSeconds * 0.95);
        Assert.Equal(single.Discharge,Case(false,true).Discharge);
        Assert.Equal(single.Discharge,Case(true,false).Discharge);
        var isolated = BoulevardGraph.FromDirected([(0,0),(1,0)],[],[(0,0),(1,1)],2,10,30);
        var rejected = PhysicalRunInput.Compile(TrafficFixtures.Quiet(isolated,2),new TrafficSettings(),
            new PhysicalOptions { Offers = [new(0,1,true,false,0,480)] });
        Assert.Contains("no path", rejected.Failure);
        Assert.Empty(rejected.Queues);
    }

    internal static (TrafficDemandResult Demand, TrafficSettings Settings) Employment(double share, double nearJobs)
    {
        var s = new TrafficSettings { WorkCarModePercent = share, WorkplaceAttendancePercent = 100,
            EmployedResidentPercent = 100, WorkOccupantsPerVehicle = 1, ShoppingVisitsPercent = 0 };
        Array.Clear(s.ToWork);
        s.ToWork[0] = 100;
        var graph = BoulevardGraph.FromDirected([(0,0),(1,1),(1,-1)],
            [(0,1,384,50/3.6,1800),(1,0,384,50/3.6,1800),(0,2,384,50/3.6,3600),(2,0,384,50/3.6,3600)],
            [(0,0),(1,1),(2,2)],3,10,30);
        TrafficParcel[] parcels = [new(0,0,1,1,480,0,0),new(1,1,1,1,0,nearJobs,0),new(1,-1,1,1,0,480-nearJobs,0)];
        return (TrafficDemand.Solve(graph,parcels,s),s);
    }

    [Fact]
    public void JobsAndMode()
    {
        TrafficReport Case(double share,double jobs)
        {
            var (d,s) = Employment(share,jobs);
            Assert.Equal(480,d.Blocks[0].AssignedWorkers,5);
            return Run(PhysicalRunInput.Compile(d,s));
        }
        var full = Case(100,480);
        var split = Case(100,240);
        var half = Case(50,480);
        Assert.Equal(480,full.Arrival(1,0,0),5);
        Assert.Equal(240,split.Arrival(2,0,0),5);
        Assert.Equal(full.Scheduled,split.Scheduled,5);
        Assert.Equal(full.Scheduled / 2,half.Scheduled,5);
        Assert.True(full.QueueVehicleSeconds > 0 && split.QueueVehicleSeconds < full.QueueVehicleSeconds
            && half.QueueVehicleSeconds < full.QueueVehicleSeconds);
        Assert.Equal(full.Discharge,Case(100,480).Discharge);
    }

    [Fact]
    public void FractionalGrants()
    {
        var input = TrafficTimeTests.Fixture(5,3600,1e-5);
        var events = new List<BoundaryEvent>();
        var report = Run(input,observe: events.Add);
        Assert.Equal(1e-5,report.Time.Direct,13);
        Assert.Equal(1e-5,events.Where(e => e.Kind == BoundaryKind.DirectArrival && e.AccessLink == -1
            && e.Destination == 2).Sum(e => e.Vehicles),13);
        Assert.Equal(4e-6,report.Arrival(1,0,0),13);
        Assert.Equal(6e-6,report.Arrival(1,1,0),13);
        Assert.All(events.Where(e => e.Kind == BoundaryKind.Arrival),e => Assert.True(e.EndSeconds > 20));
        var again = new List<BoundaryEvent>();
        Run(input,observe: again.Add);
        Assert.Equal(events,again);
        var closed = new MulticommodityLtmRun(input,new LtmOptions {
            Bins = 2, CheckEveryStep = true, Service = [new(0,-1,[Rate(0,1200,0)])]
        });
        while (closed.Advance()) { }
        var blocked = closed.Finish();
        Assert.Equal(0,blocked.Arrival(1,0,0));
        Assert.Equal(1e-5,blocked.Road,13);
    }

    [Fact]
    public void PreviewLifecycle()
    {
        var (d,s) = Employment(100,480);
        var original = TrafficStamp.DemandOf(s);
        foreach (var curve in new[] { s.ToWork,s.FromWork,s.Shopping })
        {
            var copy = s.Snapshot();
            curve[1]++;
            Assert.NotEqual(original,TrafficStamp.DemandOf(s));
            Assert.Equal(original,TrafficStamp.DemandOf(copy));
            curve[1]--;
            Assert.Equal(original,TrafficStamp.DemandOf(s));
        }
        var progress = new DynamicProgress();
        var events = new List<BoundaryEvent>();
        var report = TrafficSimulation.Run(d,s,progress,events.Add);
        Assert.Equal(TrafficMode.OutboundOnly,report.Mode);
        Assert.Equal(20,report.StepSeconds);
        Assert.Equal(4320,progress.Completed);
        Assert.Equal(progress.TotalSteps,progress.Completed);
        Assert.Equal(report.Time.SourceAdmitted,events.Where(e => e.Kind == BoundaryKind.Admission).Sum(e => e.Vehicles),7);
        Assert.Equal(report.Arrivals,events.Where(e => e.Kind == BoundaryKind.Arrival).Sum(e => e.Vehicles),7);
        Assert.All(events,e => Assert.True(e.Leg == 0 && e.Destination == 1 && e.AccessLink == 0 && e.EndSeconds >= 10));
        Assert.Equal(report.DischargeOf(0,0)*6,report.DischargePerHour(0,0));
        Assert.InRange(report.MeanOccupancy(0,0),0,1);
        progress.Cancel();
        Assert.True(TrafficSimulation.Run(d,s,progress).Cancelled);
    }
}
