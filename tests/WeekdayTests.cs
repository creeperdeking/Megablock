using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static Megablock.Tests.CommodityLtmTests;

namespace Megablock.Tests;

public class WeekdayTests(Xunit.Abstractions.ITestOutputHelper log)
{
    internal static TrafficSettings Profiles(int work = 0, int back = 2, int shop = 0, int delay = 1)
    {
        var s = new TrafficSettings { ShoppingReturnDelayHours = delay };
        Array.Clear(s.ToWork); Array.Clear(s.FromWork); Array.Clear(s.Shopping);
        s.ToWork[work] = s.FromWork[back] = s.Shopping[shop] = 100;
        return s;
    }

    private static TourRoute Trip(int home = 0, int dest = 1, bool work = true, double mass = 100) =>
        new() { Home = home, Activity = dest, Work = work, Daily = mass };

    private static BoulevardGraph Pair(double outward = 3600, double back = 3600) =>
        BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,outward),(1,0,100,10,back)],[(0,0),(1,1)],2,10,30);

    private static PhysicalRunInput Input(BoulevardGraph graph, TrafficSettings s, params TourRoute[] tours)
    {
        var input = PhysicalRunInput.Compile(TrafficFixtures.Quiet(graph,graph.Gates.Length),s,
            new PhysicalOptions { ActivityDay = true, FixtureTours = tours });
        Assert.Null(input.Failure);
        return input;
    }

    private static MulticommodityLtmRun Start(PhysicalRunInput input, int bins = 5, BoundaryService[]? service = null,
        Action<BoundaryEvent>? observe = null, double h = 10, bool reverse = false) =>
        new(input,new LtmOptions { Bins = bins, CheckEveryStep = true, Service = service ?? [],
            Observe = observe, StepCap = h, ReverseRequests = reverse });

    private static ActivityReport Run(MulticommodityLtmRun run)
    {
        while (run.Advance()) { }
        var result = run.Finish();
        Assert.InRange(Math.Abs(result.Residual),0,LinkTolerance.Network(result.Scheduled+result.Initial));
        return result.Activity!;
    }

    [Theory, InlineData(10), InlineData(5)]
    public void Work(double h)
    {
        var events = new List<BoundaryEvent>();
        var report = Run(Start(Input(Pair(),Profiles(),Trip()),observe:events.Add,h:h));
        Assert.Equal(100,report.Total.Offered,7);
        Assert.Equal(100,report.Total.Arrived,7);
        Assert.Equal(100,report.Total.Released,7);
        Assert.Equal(100,report.Total.Home,7);
        Assert.Equal(0,report.End.Live+report.End.Unpaid,7);
        Assert.Equal(100,report.Inventory[1].Parked,7);
        Assert.Equal(200,events.Where(e => e.Kind == BoundaryKind.Arrival).Sum(e => e.Vehicles),7);
        Assert.True(events.First(e => e.Leg == 1).EndSeconds > 1200);
    }

    [Fact]
    public void EarlyCredit()
    {
        var run = Start(Input(Pair(),Profiles(1,0),Trip()),service:[new(0,-1,[Rate(0,1200,0)])]);
        while (run.CompletedBins < 2) Assert.True(run.Advance());
        var a = run.Activity!.Accounts.Single();
        Assert.Equal(100,a.Unpaid,7);
        Assert.Equal(0,a.Released);
        Assert.True(run.Advance());
        Assert.True(a.Parked > 0);
        Assert.Equal(0,a.Released);
        double parked = a.Parked;
        Assert.True(run.Advance());
        Assert.Equal(parked,a.Released,8);
        Assert.Equal(100,Run(run).Total.Home,7);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(3)]
    public void Shopping(int delay)
    {
        var s = Profiles(shop:1,delay:delay);
        var r = Run(Start(Input(Pair(),s,Trip(work:false)),24));
        for (int i = 0; i < 24; i++) Assert.Equal(100*s.ShoppingReturnFraction(i),r.Flows[1][i].Due,7);
        Assert.Equal(100,r.Total.Home,7);
        Assert.Equal(0,r.Total.Prior);
    }

    [Fact]
    public void Midnight()
    {
        var input = Input(Pair(),Profiles(143,0,141),Trip(),Trip(work:false));
        var cold = Run(Start(input,144));
        Assert.Equal(100,cold.Total.Prior,7);
        Assert.Equal(0,cold.Flows[1].Sum(x => x.Released));
        Assert.InRange(cold.End.Parked,100-1e-7,102); // Also includes work arrivals on the last tick.
        Assert.Equal(cold.Total.Offered,cold.End.Live+cold.Total.Home,7);
        Assert.Equal(100,cold.End.FutureDue,7);
        Assert.True(cold.End.OutRoad > 0 && cold.End.BackRoad > 0);
    }

    [Fact]
    public void SharedBatch()
    {
        // Two co-located homes share the same outward queue. The reverse fixture shares the return queue.
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,3600),(1,0,100,10,3600)],
            [(0,0),(1,0),(2,1)],3,10,30);
        foreach (bool back in new[]{false,true})
        {
            var input = back
                ? Input(graph,Profiles(),Trip(2,0,mass:60),Trip(2,1,mass:40))
                : Input(graph,Profiles(),Trip(0,2,mass:60),Trip(1,2,mass:40));
            var run = Start(input,4,[new(-1,0,[Rate(0,2400,25d/600)])]);
            Assert.Single(input.Queues.Where(q => q.Link == 0));
            while (run.CompletedBins < (back ? 3 : 1)) Assert.True(run.Advance());
            var keys = run.Activity!.Accounts;
            Assert.Equal(15,back ? keys[0].BackAdmitted : keys[0].Admitted,7);
            Assert.Equal(10,back ? keys[1].BackAdmitted : keys[1].Admitted,7);
            var r = Run(run);
            Assert.Equal(100,r.Total.Offered,7);
            if (back) Assert.Equal(100,r.Total.Released,7);
        }
    }

    private static BoulevardGraph TwoHomes(double length = 400) =>
        BoulevardGraph.FromDirected([(0,0),(0,1),(1,0),(2,0)],
            [(0,2,100,10,3600),(1,2,length,10,3600),(2,3,100,10,3600),
             (3,2,100,10,3600),(2,0,100,10,3600),(2,1,100,10,3600)],
             [(0,0),(1,1),(2,3)],3,10,30);

    [Theory, InlineData(false), InlineData(true)]
    public void BlockedOrigin(bool trapped)
    {
        var input = Input(TwoHomes(),Profiles(back:0),Trip(0,2),Trip(1,2));
        BoundaryService cap = trapped ? new(1,2,[Rate(0,1800,0)]) : new(-1,1,[Rate(0,1800,0)]);
        var run = Start(input,8,[cap]);
        var keys = run.Activity!.Accounts;
        while (run.CompletedBins < 3)
        {
            Assert.True(run.Advance());
            if (run.Activity.Report.Total.Arrived == 0) Assert.Equal(0,keys[1].Released);
        }
        var b = keys[1];
        Assert.Equal(100,run.Activity.Report.Total.Arrived,6);
        Assert.Equal(trapped ? 100 : 0,b.Admitted,6);
        Assert.Equal(0,b.Attributed+b.Released);
        log.WriteLine($"before reopen A true 100 assigned {keys[0].Attributed:R}, B true 0 assigned {b.Attributed:R} released {b.Released:R}");
        var result = Run(run);
        Assert.Equal(200,result.Total.Home,6);
        Assert.Equal(100,b.Attributed,6);
    }

    [Theory, InlineData(10), InlineData(5)]
    public void UnequalDelay(double h)
    {
        var input = Input(TwoHomes(1255),Profiles(back:0),Trip(0,2),Trip(1,2));
        var run = Start(input,6,h:h);
        int earliest = (int)(125.5/h) + (int)(10/h);
        for (int j = 0; j < earliest; j++) Assert.True(run.Advance());
        var b = run.Activity!.Accounts[1];
        Assert.Equal(0,b.Attributed);
        Assert.True(run.Advance());
        Assert.True(b.Attributed > 0);
        Assert.Equal(0,b.Released);
        while (run.CompletedBins < 1) Assert.True(run.Advance());
        double truth = (600-135.5)/6;
        log.WriteLine($"B at 600 s expected {truth}, assigned {b.Attributed}, released {b.Released}");
        Assert.InRange(Math.Abs(b.Attributed-truth),0,1);
        Assert.Equal(200,Run(run).Total.Home,6);
    }

    [Fact]
    public void PurposeAndCohorts()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,3600),(1,0,100,10,3600)],
            [(0,0),(1,1),(2,1)],3,10,30);
        var s = Profiles(0,6,1);
        s.Shopping[2] = 100;
        var run = Start(Input(graph,s,Trip(),Trip(0,1,false),Trip(0,2,false)),10);
        while (run.CompletedBins < 6) Assert.True(run.Advance());
        Assert.All(run.Activity!.Accounts,a => Assert.Equal(0,a.Released));
        while (run.CompletedBins < 8) Assert.True(run.Advance());
        foreach (var a in run.Activity.Accounts.Where(a => a.Purpose == 1))
            Assert.Equal(a.Cohort == 1 ? 50 : 0,a.Released,7);
        var r = Run(run);
        Assert.Equal(300,r.Total.Home,6);
        Assert.Equal(100,r.Flows[0][6].Released,7);
        Assert.Equal(0,r.Flows[1][6].Released);
    }

    [Fact]
    public void ReturnQueue()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(1,1),(2,0)],
            [(0,1,100,10,3600),(1,2,100,10,3600),(2,0,100,10,3600),(3,0,200,10,3600)],
            [(0,0),(1,1),(1,3)],2,10,30);
        var input = Input(graph,Profiles(),Trip());
        var run = Start(input,7,[new(-1,1,[Rate(0,2400,0)]),new(-1,3,[Rate(0,2400,0)])]);
        while (run.CompletedBins < 4) Assert.True(run.Advance());
        Assert.Equal(100,run.Activity!.Report.End.BackQueue,7);
        Assert.Equal(0,run.Activity.Report.Total.BackAdmitted);
        var r = Run(run);
        Assert.Equal(100,r.Total.Home,7);
        Assert.Equal(100,r.Total.Released,7);
        Assert.All(input.Queues.Select((q,i) => (q,i)).Where(x => x.q.Leg == 1),
            x => Assert.Equal(50,r.SourceGrants[x.i],7));
    }

    [Fact]
    public void DirectAndUnreachable()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,3600)],[(0,0),(1,0),(2,1)],3,10,30);
        var input = Input(graph,Profiles(back:0),Trip(),Trip(0,2));
        Assert.Equal(100,input.PolicyRejected);
        var run = Start(input);
        Assert.True(run.Advance());
        Assert.Equal(0,run.Activity!.Report.Total.Released);
        var r = Run(run);
        Assert.Equal(100,r.Total.DirectOut,7);
        Assert.Equal(100,r.Total.DirectBack,7);
        Assert.Equal(0,r.SourceGrants.Sum());
        Assert.Equal(100,r.Total.Home,7);
    }

    [Fact]
    public void TinyAndEmpty()
    {
        var tiny = Run(Start(Input(Pair(),Profiles(),Trip(mass:1e-6)),service:[new(0,-1,[Rate(0,3000,0)])]));
        Assert.Equal(1e-6,tiny.End.OutRoad,14);
        Assert.Equal(0,tiny.Total.Released);
        var empty = Run(Start(Input(Pair(),Profiles())));
        Assert.Equal(0,empty.Total.Offered+empty.End.Live);
    }

    [Fact]
    public void GrantAudit()
    {
        var input = Input(Pair(),Profiles(),Trip());
        var events = new List<BoundaryEvent>();
        var a = Run(Start(input,observe:events.Add));
        var b = Run(Start(input,reverse:true));
        Assert.Equal(a.Total,b.Total);
        Assert.Equal(events.Count,events.Distinct().Count());
        var run = Start(input);
        Assert.True(run.Advance());
        Assert.Throws<InvalidOperationException>(() => run.Activity!.Grant(events[0]));
        var dropped = Start(input);
        while (dropped.CompletedBins < 1) Assert.True(dropped.Advance());
        var missing = (double[])dropped.Arrivals.Clone();
        missing[4] -= 1;
        Assert.Throws<InvalidOperationException>(() =>
            dropped.Activity!.Audit(dropped.OfferedByKey,missing,dropped.Queues.ToArray(),true));
    }

    [Fact]
    public void Interventions()
    {
        TrafficReport Case(double outCap, double backCap)
        {
            var run = Start(Input(Pair(outCap,backCap),Profiles(back:0),Trip(mass:480)),6);
            var a = Run(run);
            var result = run.Finish();
            log.WriteLine($"capacities {outCap}/{backCap}: by 600s arrived {a.Flows[0][0].Arrived}, released {a.Flows[0][0].Released}, home {a.Flows[0][0].Home}, queues {a.Inventory[0].OutQueue}/{a.Inventory[0].BackQueue}, wait {result.QueueVehicleSeconds}");
            return result;
        }
        var slow = Case(1800,3600);
        var open = Case(3600,3600);
        var exit = Case(3600,1800);
        var baseline = slow.Activity!;
        var relief = open.Activity!;
        var constrained = exit.Activity!;
        Assert.True(relief.Flows[0][0].Arrived > baseline.Flows[0][0].Arrived * 1.05);
        Assert.True(relief.Flows[0][0].Released > baseline.Flows[0][0].Released);
        Assert.True(relief.Inventory[0].OutQueue < baseline.Inventory[0].OutQueue);
        Assert.Equal(relief.Flows[0][0].Arrived,constrained.Flows[0][0].Arrived,7);
        Assert.True(relief.Flows[0][0].Home > constrained.Flows[0][0].Home * 1.05);
        Assert.True(relief.Inventory[0].BackQueue < constrained.Inventory[0].BackQueue);
        Assert.True(open.QueueVehicleSeconds < Math.Min(slow.QueueVehicleSeconds,exit.QueueVehicleSeconds));
        Assert.Equal(slow.Discharge,Case(1800,3600).Discharge);
        Assert.Equal(exit.Discharge,Case(3600,1800).Discharge);
    }

    [Fact]
    public void ModeShare()
    {
        TrafficReport Case(double share)
        {
            var (d,s) = TrafficGameplayTests.Employment(share,480);
            Assert.Equal(480,d.Blocks[0].AssignedWorkers,5);
            var r = TrafficSimulation.Run(d,s,mode:TrafficMode.ActivityDay);
            Assert.Equal(144,r.CompletedBins);
            Assert.Equal(r.Activity!.Total.Offered,r.Activity.Total.Home,5);
            return r;
        }
        var a = Case(100);
        var b = Case(50);
        Assert.Equal(a.Activity!.Total.Released/2,b.Activity!.Total.Released,6);
        Assert.True(a.QueueVehicleSeconds > b.QueueVehicleSeconds);
        Assert.Equal(a.Discharge,Case(100).Discharge);
    }

    [Fact]
    public void SharedReceiver()
    {
        // Opposite tours. The first home's return competes with the second home's outbound shopping.
        var s = Profiles(0,2,2);
        var input = Input(Pair(),s,Trip(mass:480),Trip(1,0,false,480));
        var run = Start(input,12);
        while (run.CompletedBins < 2) Assert.True(run.Advance());
        Assert.True(run.Advance());
        var grants = run.Requests.ToArray().Where(x => x.From < 0 && x.To == 1).ToArray();
        Assert.Equal(2,grants.Length);
        // Each request exceeds half the actual triangular receiving budget.
        double supply = run.Boundaries.Receiving[1];
        Assert.InRange(supply,9,10);
        Assert.All(grants,x => Assert.Equal(supply / 2,x.Amount,7));
        Assert.Equal(960,Run(run).Total.Home,6);
    }

    [Fact]
    public void WeekdayLifecycle()
    {
        var (d,s) = TrafficGameplayTests.Employment(100,480);
        var progress = new DynamicProgress();
        var report = TrafficSimulation.Run(d,s,progress,mode:TrafficMode.ActivityDay);
        Assert.Equal(TrafficMode.ActivityDay,report.Mode);
        Assert.Equal(4320,progress.TotalSteps);
        Assert.Equal(progress.TotalSteps,progress.Completed);
        Assert.Equal(144,report.CompletedBins);
        Assert.Equal(report.Activity!.Total.Home+report.Activity.Total.Arrived,report.BinArrivals.Sum(),5);
        Assert.Equal(report.Activity.Total.Released+report.Activity.Total.Offered,report.Scheduled,5);
        Assert.Equal(report.RoadTime.Sum(),report.Time.Total.RoadVehicleSeconds,6);
        Assert.Equal(report.QueueVehicleSeconds,report.Time.BySource.Sum(t => t.QueueVehicleSeconds),6);
        var stamp = TrafficStamp.DemandOf(s);
        s.ShoppingReturnDelayHours++;
        Assert.NotEqual(stamp,TrafficStamp.DemandOf(s));
        var cancel = new DynamicProgress();
        var partial = TrafficSimulation.Run(d,s,cancel,_ => cancel.Cancel(),TrafficMode.ActivityDay);
        Assert.True(partial.Cancelled);
        Assert.Null(partial.Activity);
    }

    [Fact]
    public void DelayedShoppingAndPhysicalCarry()
    {
        var input = Input(Pair(),Profiles(shop:0,delay:1),Trip(work:false));
        var run = Start(input,12,[new(0,-1,[Rate(0,4203,0)])]);
        while (run.CompletedBins < 7) Assert.True(run.Advance());
        var key = run.Activity!.Accounts.Single();
        Assert.Equal(100,key.Unpaid,7);
        Assert.True(run.Advance());
        Assert.True(key.Parked > 0);
        Assert.Equal(0,key.Released);
        double first = key.Parked;
        Assert.True(run.Advance());
        Assert.Equal(first,key.Released,7);
        Assert.Equal(100,Run(run).Total.Home,6);

        var stuck = Start(Input(Pair(),Profiles(143,0),Trip()),144,[new(0,-1,[Rate(0,86400,0)])]);
        var end = Run(stuck);
        Assert.Equal(100,end.End.Unpaid,7);
        Assert.Equal(100,end.End.OutQueue+end.End.OutRoad,7);
        Assert.Equal(0,end.Total.Released);
        Assert.False(stuck.Advance());
        Assert.Equal(144,stuck.CompletedBins);
    }

    [Fact]
    public void ImpededButOpenOrigin()
    {
        // The slow branch has some service, so minimum-time feasibility alone cannot identify its arrivals.
        var input = Input(TwoHomes(),Profiles(back:0),Trip(0,2),Trip(1,2));
        var run = Start(input,8,[new(1,2,[Rate(0,1800,0.01)])]);
        double knownUpper = 0;
        while (run.CompletedBins < 3)
        {
            Assert.True(run.Advance());
            knownUpper += run.Boundaries.Leave[1];
        }
        var b = run.Activity!.Accounts[1];
        Assert.True(b.Attributed <= b.Admitted+1e-7);
        Assert.InRange(knownUpper,0,18);
        Assert.InRange(b.Released,0,knownUpper+1e-7);
        Assert.InRange(b.Attributed,0,knownUpper+1e-7);
        log.WriteLine($"Open constrained B by 1800 s: physical upper bound {knownUpper:R}, assigned {b.Attributed:R}, released {b.Released:R}");
        Assert.Equal(200,Run(run).Total.Home,6);
    }

    [Fact]
    public void ShortConnector()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,50,50/3.6,3600),(1,2,384,50/3.6,3600),(2,0,384,50/3.6,3600)],[(0,0),(1,2)],2,10,30);
        var events = new List<BoundaryEvent>();
        var run = Start(Input(graph,Profiles(back:0),Trip()),observe:events.Add);
        var r = Run(run);
        Assert.Equal(100,r.Total.Home,6);
        Assert.True(run.Grid.StepSeconds <= 3.6);
        int expected = (int)(3.6/run.Grid.StepSeconds) + (int)(27.648/run.Grid.StepSeconds);
        Assert.Equal(expected,events.First(e => e.Kind == BoundaryKind.Arrival).Step);
        Assert.Equal(expected+1,events.First(e => e.Leg == 1).Step);
    }

    [Fact]
    public void NoVehiclesAndIntrablock()
    {
        var (d,s) = TrafficGameplayTests.Employment(0,480);
        var r = TrafficSimulation.Run(d,s,mode:TrafficMode.ActivityDay);
        Assert.Equal(0,r.Activity!.End.Live+r.Activity.Total.Offered);
        s.WorkCarModePercent = 100;
        var local = TrafficDemand.Solve(Pair(),[new(0,0,1,1,100,100,0),new(1,0,1,1,0,0,0)],s);
        var omitted = TrafficSimulation.Run(local,s,mode:TrafficMode.ActivityDay);
        Assert.Equal(100,omitted.Intrablock,5);
        Assert.Equal(0,omitted.Scheduled);
    }

    [Fact]
    public void PartialCycleLedger()
    {
        // 100 offered in the first bin. Meter access to 80 and the sink to 60 over that bin.
        // 50 return requests become due before any activity arrival can be used.
        var s = Profiles(back:0);
        s.FromWork[2] = 100;
        var input = Input(Pair(),s,Trip());
        var run = Start(input,6,[new(-1,0,[Rate(0,600,80d/600)]),
            new(0,-1,[Rate(0,600,60d/590)]),new(-1,1,[Rate(0,600,30d/580)]),
            new(1,-1,[Rate(0,600,5d/570)])]);
        while (run.CompletedBins < 1) Assert.True(run.Advance());
        var r = run.Activity!.Report;
        var a = run.Activity.Accounts.Single();
        Assert.Equal(100,a.Offered,7);
        Assert.Equal(80,a.Admitted,7);
        Assert.Equal(60,a.Attributed,7);
        Assert.Equal(50,a.Due,7);
        Assert.Equal(50,a.Released,7);
        Assert.Equal(20,r.End.OutQueue,7);
        Assert.Equal(20,r.End.OutRoad,7);
        Assert.Equal(10,r.End.Parked,7);
        Assert.Equal(20,r.End.BackQueue,7);
        Assert.Equal(25,r.End.BackRoad,7);
        Assert.Equal(5,r.Total.Home,7);
        Assert.Equal(100,Run(run).Total.Home,6);
    }

    [TrafficBenchmark]
    public void SiteBudgets()
    {
        var session = ProjectStore.Load(Path.Combine(TrafficStudy.ProjectRoot,"data")).Session;
        var demand = TrafficDemand.Compile(session.City,session.Library);
        var input = PhysicalRunInput.Compile(demand,session.City.Traffic,new PhysicalOptions { ActivityDay = true });
        Assert.Null(input.Failure);
        var physics = new LinkBoundaries(demand.Graph.Links,10);
        var sites = new[] { 1790, 1400, 1766, 113, 1288, 673 };
        var rows = sites.Select(i =>
        {
            var link = demand.Graph.Links[i];
            int junction = input.NodeJunction[link.To];
            return new
            {
                i, link.From, link.To, link.LengthMeters, junction,
                capacity = physics.Links[i].Capacity*3600, physics.Links[i].Storage,
                turnGroups = input.Commodities.Where(c => c.Link == i).Select(c => (int)c.SignalGroup).Distinct(),
                exits = input.Commodities.Where(c => c.Link == i).Select(c => c.Next).Distinct(),
                budgets = Enumerable.Range(0,144).Select(b => new {
                    left = TrafficSimulation.LeftBudget(input.LeftGreen[b][i],600),
                    through = TrafficSimulation.ThroughBudget(input.ThroughGreen[b][i],600),
                    assigned = demand.Volumes[i].VehiclesPerHour(b,session.City.Traffic)/6 })
            };
        });
        Directory.CreateDirectory(TrafficStudy.Folder);
        using var stream = File.Open(Path.Combine(TrafficStudy.Folder,"site-budgets.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,rows);
    }

    [TrafficBenchmark]
    public void Measure()
    {
        string id = Environment.GetEnvironmentVariable("MEGABLOCK_ID")!;
        bool small = id.StartsWith("small");
        double h = id.EndsWith("fine") ? 5 : 10;
        Run(Start(Input(Pair(),Profiles(),Trip())));
        var clock = Stopwatch.StartNew();
        var data = Path.Combine(TrafficStudy.ProjectRoot,"data");
        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        string hash = "5x5";
        if (small) demand = TrafficStudy.Small(settings);
        else
        {
            hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data,"city.json"))));
            Assert.Equal("9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F",hash);
            var session = ProjectStore.Load(data).Session;
            settings = session.City.Traffic;
            demand = TrafficDemand.Compile(session.City,session.Library);
        }
        double compile = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var input = PhysicalRunInput.Compile(demand,settings,new PhysicalOptions { ActivityDay = true });
        Assert.Null(input.Failure);
        var run = new MulticommodityLtmRun(input,new LtmOptions { StepCap = h });
        var wall = new double[144];
        var physics = new double[wall.Length];
        double setup = clock.Elapsed.TotalSeconds;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int gc = GC.CollectionCount(0);
        clock.Restart();
        for (int b = 0; b < wall.Length; b++)
        {
            double prior = run.PhysicsSeconds;
            while (run.CompletedBins <= b && run.Advance()) { }
            wall[b] = clock.Elapsed.TotalSeconds;
            physics[b] = run.PhysicsSeconds - prior;
        }
        var r = run.Finish();
        double elapsed = clock.Elapsed.TotalSeconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread()-before;
        var activity = r.Activity!;
        var info = new { id, hash, compile, setup, elapsed, wall, physics, r.PhysicsSeconds, r.ScheduleSeconds,
            r.StepSeconds, r.LimitingLink, r.LinkCount, r.LinkSlots, input.TransitionCount,
            blocks = demand.Blocks.Length, nodes = demand.Graph.Nodes.Length, junctions = demand.Junctions.Length,
            tours = input.Tours.Length, run.Reconciliations,run.JunctionEvaluations,run.MaxEligibilityError,
            access = input.Queues.Select((q,i) => new { q.Link,q.Leg,q.Purpose,q.Destination,
                wait = r.Time.BySource[i].QueueVehicleSeconds, admitted = activity.SourceGrants[i] })
                .OrderByDescending(x => x.wait).Take(20),
            origins = run.Activity!.Accounts.GroupBy(a => a.Home).Select(g => new { home = g.Key,
                offers = g.Sum(a => a.Offered), attributed = g.Sum(a => a.Attributed), unpaid = g.Sum(a => a.Unpaid),
                released = g.Sum(a => a.Released), parked = g.Sum(a => a.Parked) }),
            slots = input.Commodities.GroupBy(c => c.Leg).Select(g => new { g.Key, slots = g.Count(), transitions = g.Sum(c => c.TransitionCount) }),
            input.ServedVehicles,r.Unserviceable,r.PolicyRejected,r.Intrablock, r.EstimatedBytes,run.HistoryBytes,run.CalendarBytes,
            r.MaxResidual,r.Residual,run.MaxKeyResidual,run.MaxExcess,r.FallbackSteps,run.PeakPending,run.PeakEligible,
            r.Time.Total,r.Time.Bins,r.Time.PeakQueue, r.Time.EndQueue, r.Time.EndRoad,run.Work,
            allocated, gc0 = GC.CollectionCount(0)-gc, peak = Process.GetCurrentProcess().PeakWorkingSet64,
            r.ArrivalsByKey,activity,
            hot = Enumerable.Range(0,input.LinkCount).Select(i => new { link=i,
                occupancy = Enumerable.Range(0,144).Max(b => r.MeanOccupancy(i,b)),
                half = Enumerable.Range(0,144).Count(b => r.MeanOccupancy(i,b) >= 0.5),
                exits = r.Discharge.Skip(i*144).Take(144).ToArray(), held = r.EndQueueByLink.Skip(i*144).Take(144).Max() }).OrderByDescending(x => x.half).Take(10) };
        Directory.CreateDirectory(TrafficStudy.Folder);
        using var stream = File.Open(Path.Combine(TrafficStudy.Folder,id+".json"),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,info,new JsonSerializerOptions { IncludeFields = true });
        Assert.Equal(144,r.CompletedBins);
        Assert.Equal(input.ServedVehicles,activity.Total.Offered,4);
        Assert.InRange(Math.Abs(r.Residual),0,LinkTolerance.Network(r.Scheduled+r.Initial));
        Assert.True(activity.Total.Arrived > 0 && activity.Total.Home > 0);
    }
}
