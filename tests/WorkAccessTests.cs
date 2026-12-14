using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class WorkAccessTests
{
    private static TrafficSettings Settings() => new() { EmployedResidentPercent = 100 };
    private static TrafficParcel Site(double people, double jobs) => new(0, 0, 256, 256, people, jobs, 0);
    private static void Near(double expected, double actual) =>
        Assert.InRange(Math.Abs(actual - expected), 0, Math.Max(1e-7, 1e-10 * expected));

    private static void Check(WorkAccess a)
    {
        foreach (var m in new[] { a.Limited, a.Unrestricted })
        {
            var filled = new double[a.Jobs.Length];
            for (int h = 0; h < filled.Length; h++)
            {
                double matched = 0;
                foreach (var (j, workers) in m.Workplaces[h])
                {
                    if (m == a.Limited) Assert.Equal(WorkEligibility.Feasible, a.Cost(h, j).Eligibility);
                    Assert.True(workers > 0);
                    filled[j] += workers;
                    matched += workers;
                }
                Near(matched, m.Assigned[h]);
                Near(a.Workforce[h], matched + m.Unmatched[h] + m.Residual[h]);
                Assert.True(m.Unmatched[h] >= 0 && m.Residual[h] >= 0 && m.Vacant[h] >= 0);
            }
            for (int j = 0; j < filled.Length; j++) Near(a.Jobs[j], filled[j] + m.Vacant[j]);
        }
    }

    [Fact]
    public void DelayArrowsRankAssignedRoundTripsInEitherDirection()
    {
        // Fill every position. Block 1 has the longest delay, but fewer
        // workers than the other three. Blocks 3 and 4 tie on total time.
        foreach (bool origins in new[] { false, true })
        {
            double[] workers = [0, 1, 10, 4, 2];
            double[] extra = [0, 300, 60, 120, 240];
            var sites = workers.Select(w => origins ? Site(w, 0) : Site(0, w)).ToArray();
            sites[0] = origins ? Site(0, workers.Sum()) : Site(workers.Sum(), 0);
            double[][] Times() => sites.Select(_ => sites.Select(_ => 100d).ToArray()).ToArray();
            var free = new WorkAccess(sites, Settings(), Times(), Times());
            var outward = Times();
            var back = Times();
            for (int i = 1; i < sites.Length; i++)
            {
                int h = origins ? i : 0, j = origins ? 0 : i;
                outward[h][j] += extra[i] / 4;
                back[h][j] += 3 * extra[i] / 4;
            }
            var plan = new WorkAccess(sites, Settings(), outward, back);
            var top = plan.TopDelays(free, 0, origins);
            Assert.Equal(new[] { 2, 3, 4 }, top.Select(d => origins ? d.Home : d.Job));
            Assert.All(top, d => Assert.Equal(0, origins ? d.Job : d.Home));
            Near(600, top[0].WorkerSeconds);
            Assert.Empty(plan.TopDelays(free, 0, !origins));
            Assert.Empty(free.TopDelays(free, 0, origins));
        }
    }

    [Fact]
    public void DelayArrowsExcludeLocalJobsAndUnassignedOrUnknownTrips()
    {
        var sites = new[] { Site(10, 1), Site(0, 9), Site(0, 0), Site(0, 0) };
        double[][] times = sites.Select(_ => new[] { 100d, 100, 100, 100 }).ToArray();
        var free = new WorkAccess(sites, Settings(), times, times);
        double[][] back = [ [200, 150, 500, 300], times[1], times[2], times[3] ];
        var plan = new WorkAccess(sites, Settings(), times, back);
        var delay = Assert.Single(plan.TopDelays(free, 0, false));
        Assert.Equal(1, delay.Job);
        Near(450, delay.WorkerSeconds);
        double[][] missing = [ [100, double.NaN, 100, 100], times[1], times[2], times[3] ];
        Assert.Empty(plan.TopDelays(new WorkAccess(sites, Settings(), times, missing), 0, false));
    }

    [Fact]
    public void AsymmetricBudget()
    {
        foreach (var back in new[] { 3300d, 3600d, 3600.01, 4200d, double.PositiveInfinity, double.NaN })
        {
            var a = new WorkAccess([Site(10, 0), Site(0, 10000)], Settings(),
                [[120, 1800], [back, 120]], [[120, back], [1800, 120]]);
            Check(a);
            Near(back <= 3600 ? 10 : 0, a.Limited.Assigned[0]);
            Near(back <= 3600 ? 10000 : 0, a.JobsFrom[0].LastFiveMinutes);
            Near(double.IsFinite(back) ? 10 : 0, a.Unrestricted.Assigned[0]);
            Near(double.IsFinite(back) && back > 3600 ? 10 : 0, a.Unrestricted.AboveBudget[0]);
            Near(double.IsNaN(back) ? 10000 : 0, a.JobsFrom[0].Unknown);
        }
        Assert.Equal(WorkEligibility.Uncertain, new Commute(10, 20, true).Eligibility);
        Assert.Equal(WorkEligibility.NotMeasured, new Commute(double.NaN, 20).Eligibility);
    }

    [Fact]
    public void LegalAccess()
    {
        WorkAccess Scenario(double capacity, bool detour)
        {
            var g = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
                [(0,1,100,1,50),(1,0,50,1,capacity),(1,2,200,1,50),(2,0,300,1,detour ? 50 : 0)],
                [(0,0),(1,1),(2,0)], 3, 10, 90);
            return WorkAccess.Calculate(g, [Site(5,0), Site(0,30), Site(0,0)], Settings());
        }
        var closed = Scenario(0, false);
        Near(30, closed.JobsFrom[0].Unreachable);
        Near(5, closed.Limited.Unmatched[0]);
        Near(0, closed.WorkersFor[1].InRange);
        var open = Scenario(10, false);
        Near(30, open.JobsFrom[2].InRange);
        Near(0, open.Limited.Assigned[2]);
        Near(5, open.WorkersFor[1].InRange);
        Near(120, open.Cost(0, 1).Out);
        Near(70, open.Cost(0, 1).Back);
        Near(180, open.Cost(0, 0).Total);
        Near(520, Scenario(0, true).Cost(0, 1).Back);
        Check(open);
        Check(closed);
    }

    [Fact]
    public void Competition()
    {
        // Both homes have two workers. Only the first can reach the second workplace.
        double[][] times = [[120, 120, 100, 100], [120, 120, 100, 3000],
                            [100, 100, 120, 120], [100, 3000, 120, 120]];
        WorkAccess Plan(int extra) => new([Site(2,0), Site(2,0), Site(0,2), Site(0,extra)],
            Settings(), times, times);
        var scarce = Plan(0);
        Near(2, scarce.Limited.Unmatched.Sum());
        Near(1, scarce.Limited.Assigned[0]);
        Check(scarce);
        var a = Plan(2);
        Check(a);
        // Exhaust all integral matches for this tiny bipartite problem.
        int optimum = (from ax in Enumerable.Range(0, 3)
                       from ay in Enumerable.Range(0, 3)
                       from bx in Enumerable.Range(0, 3)
                       where ax + ay <= 2 && ax + bx <= 2
                       select ax + ay + bx).Max();
        Assert.Equal(4, optimum);
        Near(2d / 3, a.Limited.Recovered);
        Near(optimum, a.Limited.Assigned.Sum());
        Near(0, a.Limited.Unmatched[1]);
        Near(0, a.Limited.Vacant[3]);
        Near(0, a.Limited.Residual.Sum());
    }

    [Fact]
    public void LongerChainRemainsExplicit()
    {
        // A can use X, B can use X/Y and C can use Y/Z. Freeing X for
        // A requires moving C to Z first and then B to Y.
        var costs = Enumerable.Range(0, 6).Select(_ => Enumerable.Repeat(3000d, 6).ToArray()).ToArray();
        foreach (var (h,j) in new[] { (0,3), (1,3), (1,4), (2,4), (2,5) })
            costs[h][j] = 100;
        var a = new WorkAccess([Site(1,0), Site(1,0), Site(1,0), Site(0,1), Site(0,1), Site(0,1)],
            Settings(), costs, costs);
        Near(1d / 3, a.Limited.Unmatched.Sum());
        Near(1d / 3, a.Limited.Vacant.Sum());
        Near(1d / 6, a.Limited.Recovered);
        Check(a);
    }

    [Fact]
    public void BudgetExcludesLongReturn()
    {
        var settings = Settings();
        var parcels = new[] { Site(20,0), Site(0,30) with { CommercialFloorM2 = 100 } };
        var g = BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,1800,1,10),(1,0,4200,1,10)], [(0,0),(1,1)], 2, 0, 90);
        var plan = WorkAccess.Calculate(g, parcels, settings);
        Near(20, plan.Unrestricted.Assigned[0]);
        Near(0, plan.Limited.Assigned[0]);
        Near(30, plan.Jobs[1]);
        Check(plan);
    }

    [Fact]
    public void MoveJobs()
    {
        var g = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,300,1,10),(1,0,400,1,10)], [(0,0),(1,1),(2,2)], 3, 10, 90);
        var before = WorkAccess.Calculate(g, [Site(10,0), Site(0,10), Site(10,0)], Settings());
        var after = WorkAccess.Calculate(g, [Site(10,0), Site(0,0), Site(10,10)], Settings());
        Near(10, before.JobsFrom[0].InRange);
        Near(0, after.JobsFrom[0].InRange);
        Near(10, after.JobsFrom[2].InRange);
        Near(10, after.Limited.Assigned[2]);
        Near(10, before.Limited.Assigned[0]);
        Near(10, before.Jobs[1]);
        Near(before.Jobs.Sum(), after.Jobs.Sum());
        Near(10, after.Limited.Unmatched[0]);
        var local = WorkAccess.Calculate(g, [Site(10,10), Site(0,0), Site(10,0)], Settings());
        Assert.True(local.Limited.OutSeconds[0] < before.Limited.OutSeconds[0]);
        Check(before);
        Check(after);
        Check(local);
    }

    [TrafficBenchmark]
    public void Metropolis()
    {
        var settings = new TrafficSettings();
        WorkAccess.Calculate([Site(10, 5)], settings);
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
            var a = WorkAccess.Calculate(parcels, settings);
            timer.Stop();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Check(a);
            double Mean(bool west) => Enumerable.Range(0, parcels.Length)
                .Where(h => a.Workforce[h] > 0 && (parcels[h].X < 25*256) == west)
                .Average(h => a.JobsFrom[h].InRange);
            Near(east ? 3775440 : 4353400, Mean(true));
            Near(east ? 4931360 : 4353400, Mean(false));
            results.Add(new { east, hash, Parameters=TrafficStudy.Inputs(settings), timer.Elapsed.TotalSeconds, bytes,
                peakBytes = Process.GetCurrentProcess().PeakWorkingSet64,
                beforeAbove = a.Unrestricted.AboveBudget.Sum(), assigned = a.Limited.Assigned.Sum(),
                unmatched = a.Limited.Unmatched.Sum(), residual = a.Limited.Residual.Sum(), a.Limited.Recovered,
                vacant = a.Limited.Vacant.Sum(), westJobs = Mean(true), eastJobs = Mean(false) });
        }
        Directory.CreateDirectory(TrafficStudy.Folder);
        File.WriteAllText(Path.Combine(TrafficStudy.Folder, $"work-access-{Guid.NewGuid():N}.json"),
            JsonSerializer.Serialize(results));
    }
}
