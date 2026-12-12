using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class CongestionTests
{
    private static TrafficSettings Pulse()
    {
        var s = new TrafficSettings { EmployedResidentPercent = 100, WorkplaceAttendancePercent = 100,
            WorkCarModePercent = 100, WorkOccupantsPerVehicle = 1, ShoppingVisitsPercent = 0,
            ShoppingCarModePercent = 100, ShoppingOccupantsPerVehicle = 1 };
        Array.Clear(s.ToWork);
        Array.Clear(s.FromWork);
        Array.Clear(s.Shopping);
        Array.Fill(s.ToWork, 1, 0, 6);
        Array.Fill(s.Shopping, 1, 0, 6);
        Array.Fill(s.FromWork, 1, 72, 6);
        return s;
    }

    private static TrafficParcel Site(double workers, double jobs, double floor = 0) =>
        new(0,0,1,1,workers,jobs,floor);

    private static WorkAccess Pair(double cap, TrafficSettings? s = null)
    {
        var g = BoulevardGraph.FromDirected([(0,0),(1,0)], [(0,1,384,50/3.6,cap),(1,0,3900,1,20000)],
            [(0,0),(1,1),(2,0)], 3, 10, 90);
        return WorkAccess.Calculate(g, [Site(3600,0),Site(0,3600,100),Site(0,0)], s ?? Pulse());
    }

    [Fact]
    public void BudgetAndRelief()
    {
        var free = Pair(1800);
        var plan = free.EstimateCongestion();
        var c = plan.Congestion!;
        Assert.Equal(1800, c.OutDelay, 6);
        Assert.True(c.Periods < TrafficSettings.Steps);
        Assert.True(c.BackDelay < 1);
        Assert.Equal(3600, c.OverBudgetWorkers, 6);
        Assert.Equal(0, plan.JobsFrom[0].InRange);
        Assert.Equal(0, plan.WorkersFor[1].InRange);
        Assert.Equal(3600, plan.Limited.Unmatched[0], 6);
        Assert.Equal(plan.Cost(0,1), plan.Cost(2,1)); // unassigned opportunity
        Assert.Equal(free.Cost(0,0), plan.Cost(0,0));
        Assert.Equal(0, c.Outstanding, 7);
        Assert.Equal(1800, c.Resources[0].MaxBacklog, 7);
        Assert.Equal(1, c.SpillbackRisks);
        var relief = c.UpgradeLink(0);
        Assert.Equal(600, relief.Congestion!.OutDelay, 6);
        Assert.Equal(3600, relief.Congestion.FasterWorkers, 6);
        Assert.Equal(0, relief.Congestion.SlowerWorkers);
        Assert.Equal(3600, relief.Limited.Assigned[0], 6);
        Assert.Equal(3600, relief.WorkersFor[1].InRange);
        Assert.Equal(0, plan.Limited.Assigned[0]);
        Assert.Equal(3600, free.Limited.Assigned[0], 6);
        Assert.Equal(0, plan.MoveJobs(1,0,3600).Congestion!.OutDelay);
        Assert.Equal(0, Pair(0).EstimateCongestion().JobsFrom[0].InRange);

        // Independent, matched single-origin outward LTM10 pulse plus drain.
        // Compare queue seconds only. There are no connectors in the physical integral.
        foreach (int cap in new[] { 1800, 2700 })
        {
            var graph = BoulevardGraph.FromDirected([(0,0),(1,0)], [(0,1,384,50/3.6,cap)], [(0,0),(1,1)], 2,10,90);
            var input = CommodityLtmTests.Compile(graph, Enumerable.Range(0,6)
                .Select(b => new ExogenousOffer(0,1,true,false,b,600)).ToArray());
            var run = new MulticommodityLtmRun(input, new LtmOptions { StepCap = 10, Bins = 14, CheckEveryStep = true });
            while (run.Advance()) {}
            var r = run.Finish();
            Assert.Equal(3600, r.Arrivals, 6);
            Assert.Equal(10, r.StepSeconds);
            Assert.Equal(cap == 1800 ? c.OutDelay : relief.Congestion!.OutDelay, r.QueueVehicleSeconds / 3600, 6);
        }
    }

    [Fact]
    public void Metering()
    {
        var g = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,300,10,1200),(1,2,300,10,1800),(2,0,600,10,5000)], [(0,0),(1,2)], 2,0,10);
        var c = WorkAccess.Calculate(g, [Site(3600,0),Site(0,3600)], Pulse()).EstimateCongestion().Congestion!;
        Assert.Equal(3600, c.Resources[1].DesiredPerHour, 6);
        Assert.Equal(1200, c.Resources[1].MeteredPerHour, 6);
        Assert.Equal(0, c.Resources[1].MaxBacklog, 6);
        Assert.Equal(0, c.ResidualOffers, 6);
        Assert.Equal(0, c.Hotspot);
        Assert.True(c.UpgradeLink(0).Congestion!.OutDelay < c.UpgradeLink(1).Congestion!.OutDelay * .6);
        Assert.Equal(0, c.MaxServiceExcess);
    }

    [Fact]
    public void SharedSignal()
    {
        var (g, incoming, _, _) = TrafficFixtures.SignalArms();
        var plan = WorkAccess.Calculate(g, [Site(3000,0),Site(0,1500),Site(0,1500)], Pulse()).EstimateCongestion();
        var c = plan.Congestion!;
        int left = g.Links.Length + 2 * incoming;
        var a = c.Resources[left];
        var b = c.Resources[left+1];
        Assert.Equal(1500, a.DesiredPerHour, 6);
        Assert.Equal(1500, b.DesiredPerHour, 6);
        Assert.True(a.ServicePerHour/1800 + b.ServicePerHour/3600 <= 1);
        Assert.True(a.MaxBacklog > 0 && b.MaxBacklog > 0);
        Assert.True(c.Resources[incoming].PeakRatio < 1);
        Assert.True(c.OutDelay > 100);
        Assert.True(c.UpgradeLink(incoming).Congestion!.OutDelay < c.OutDelay);
        Assert.Equal(0, c.MaxServiceExcess);
    }

    [Fact]
    public void SplitAndClosure()
    {
        foreach (bool closed in new[] { false, true })
        {
            var g = TrafficFixtures.Diamond(true, closed);
            var plan = WorkAccess.Calculate(g, [Site(4800,0),Site(0,4800)], Pulse()).EstimateCongestion();
            var c = plan.Congestion!;
            Assert.Equal(closed ? 0 : 2400, c.Resources[0].DesiredPerHour, 6);
            Assert.Equal(closed ? 4800 : 2400, c.Resources[4].DesiredPerHour, 6);
            Assert.Equal(2400, c.Resources[1].DesiredPerHour, 6);
            Assert.True(closed ? c.OutDelay > 500 : c.OutDelay < 2);
            Assert.True(c.BackDelay < 2);
        }
    }

    [Fact]
    public void WeekdayProfiles()
    {
        // One bin at double capacity, followed by twice the green.
        // First half of arrivals wait 0..300 s, second half wait 300 s.
        Assert.Equal(225, CongestionEstimate.SignalWait([new(0, 200, 100), new(100, 0, 200)], 0), 7);
        var s = Pulse();
        double Delay() => Pair(3600, s).EstimateCongestion().Congestion!.OutDelay;
        double baseCost = Delay();
        s.ShoppingVisitsPercent = 50;
        Assert.True(Delay() > baseCost + 500);
        s.ShoppingVisitsPercent = 0;
        Array.Clear(s.ToWork);
        s.ToWork[0] = 100;
        Assert.True(Delay() > baseCost + 500);
        s.WorkCarModePercent = 0;
        Assert.Equal(0, Delay());
        s.WorkCarModePercent = 100;
        Array.Clear(s.ToWork);
        s.ToWork[^1] = 100;
        var late = Pair(3600, s).EstimateCongestion().Congestion!;
        Assert.Equal(3000, late.Outstanding, 6);
        Assert.True(late.Deferred > 0);
    }

    [TrafficBenchmark]
    public void SavedCity()
    {
        var session = ProjectStore.Load(Path.Combine(TrafficStudy.ProjectRoot, "data")).Session;
        var parcels = TrafficDemand.CaptureParcels(session.City,session.Library);
        var settings = session.City.Traffic.Snapshot();
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Parcels = parcels, Traffic = settings })));
        Pair(1800).EstimateCongestion();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        var free = WorkAccess.Calculate(parcels, settings);
        var plan = free.EstimateCongestion();
        double cold = timer.Elapsed.TotalSeconds;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        var c = plan.Congestion!;
        timer.Restart();
        var relief = c.Hotspot < 0 ? plan : c.UpgradeLink(c.Hotspot);
        double cached = timer.Elapsed.TotalSeconds;
        var summary = new { hash, blocks = parcels.Length, cold, cached, bytes, c.Periods, c.CompileSeconds,
            c.DemandSeconds, c.ProfileSeconds, c.CostSeconds, c.AllocationSeconds, c.Overloaded,
            c.OverBudgetWorkers, c.Deferred, c.Outstanding, c.SpillbackRisks, c.ResidualOffers, c.Hotspot,
            baselineWorkers = free.Limited.Assigned.Sum(), assigned = plan.Limited.Assigned.Sum(),
            c.OutDelay, c.BackDelay, c.UnmetShopping,
            upgradeDelay = relief.Congestion!.OutDelay + relief.Congestion.BackDelay,
            upgradeOver = relief.Congestion.OverBudgetWorkers, relief.Congestion.FasterWorkers, relief.Congestion.SlowerWorkers };
        Directory.CreateDirectory(TrafficStudy.Folder);
        File.WriteAllText(Path.Combine(TrafficStudy.Folder, $"saved-{Guid.NewGuid():N}.json"),
            JsonSerializer.Serialize(summary));
    }

    [TrafficBenchmark]
    public void Metropolis()
    {
        Pair(1800).EstimateCongestion();
        var settings = new TrafficSettings();
        var results = new List<object>();
        foreach (bool east in new[] { false, true })
        {
            var parcels = Enumerable.Range(0, 2000).Select(i =>
            {
                int x = i % 50, y = i / 50;
                bool home = (x+y)%2 == 0;
                return new TrafficParcel(x*256, y*256, 256, 256, home ? 10000 : 0,
                    home ? 0 : !east ? 5000 : x >= 25 ? 10000 : 0,
                    x%10 == 1 && y%10 == 0 ? 20000 : 0);
            }).ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { Parcels = parcels, Traffic = settings })));
            long start = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            var free = WorkAccess.Calculate(parcels, settings);
            double freeSeconds = timer.Elapsed.TotalSeconds;
            var forecast = free.EstimateCongestion();
            double cold = timer.Elapsed.TotalSeconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            var c = forecast.Congestion!;
            timer.Restart();
            var changed = c.UpgradeLink(c.Hotspot);
            double cached = timer.Elapsed.TotalSeconds;
            foreach (var a in new[] { forecast, changed })
            {
                Assert.True(a.Congestion!.MaxServiceExcess <= 1e-7);
                for (int h = 0; h < parcels.Length; h++)
                {
                    for (int j = 0; j < parcels.Length; j++)
                    {
                        var cost = a.Cost(h,j);
                        var min = free.Cost(h,j);
                        if (!(double.IsFinite(cost.Total) && cost.Out >= min.Out && cost.Back >= min.Back))
                            Assert.Fail("Invalid expected cost");
                    }
                    foreach (var (j,w) in a.Limited.Workplaces[h])
                        if (w > 0 && a.Cost(h,j).Total > Commute.Budget) Assert.Fail("Over-budget match");
                }
            }
            results.Add(new { east, hash, cold, freeSeconds, c.Periods, c.CompileSeconds, c.DemandSeconds, c.ProfileSeconds,
                c.CostSeconds, c.AllocationSeconds, cached, bytes, peak = Process.GetCurrentProcess().PeakWorkingSet64,
                c.OutDelay, c.BackDelay, c.OverBudgetWorkers, c.ResidualOffers, c.SpillbackRisks, c.Overloaded,
                c.Outstanding, c.Deferred, c.Hotspot, c.UnmetShopping,
                assigned = forecast.Limited.Assigned.Sum(), unmatched = forecast.Limited.Unmatched.Sum(),
                residual = forecast.Limited.Residual.Sum(), jobs = forecast.JobsFrom.Where((_,i) => free.Workforce[i]>0).Average(x=>x.InRange),
                upgradeDelay = changed.Congestion!.OutDelay + changed.Congestion.BackDelay,
                upgradeOver = changed.Congestion.OverBudgetWorkers, changed.Congestion.FasterWorkers, changed.Congestion.SlowerWorkers });
        }
        Directory.CreateDirectory(TrafficStudy.Folder);
        File.WriteAllText(Path.Combine(TrafficStudy.Folder, $"congestion-{Guid.NewGuid():N}.json"),
            JsonSerializer.Serialize(results));
    }
}
