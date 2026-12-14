using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class SpillbackTests
{
    private static TrafficSettings Pulse(int bin)
    {
        var settings = new TrafficSettings {
            EmployedResidentPercent = 100, WorkplaceAttendancePercent = 100,
            WorkCarModePercent = 100, WorkOccupantsPerVehicle = 1, ShoppingVisitsPercent = 0
        };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        settings.ToWork[bin] = 1;
        settings.FromWork[72] = 1;
        return settings;
    }

    private static TrafficParcel Site(double workers, double jobs) => new(0,0,1,1,workers,jobs,0);

    private static void Check(SpillbackStudy study)
    {
        Assert.InRange(study.MaxStorageExcess, 0, 1e-7);
        Assert.InRange(study.MaxServiceExcess, 0, 1e-7);
        Assert.InRange(study.Rounding, 0, 1e-5);
        Assert.All(study.Journeys, j => Assert.InRange(Math.Abs(j.Balance), 0, 1e-5));
    }

    [Fact]
    public void Corridor()
    {
        static CongestionEstimate Chain(int bin = 0, int service = 1800)
        {
            var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(3,0)],
                [(0,1,100,10,3600),(1,2,100,10,3600),(2,3,100,10,service),(3,0,300,10,3600)],
                [(0,0),(1,3)], 2,0,10);
            return WorkAccess.Calculate(graph, [Site(600,0), Site(0,600)], Pulse(bin)).EstimateCongestion().Plan.Congestion!;
        }
        var original = Chain();
        var control = original.StudyStorage(false);
        var finite = original.StudyStorage(true);
        var late = Chain(143).StudyStorage(true);
        var relief = Chain(service:3600).StudyStorage(true);
        foreach (var run in new[] { control, finite, late, relief }) Check(run);
        Assert.Equal(300, control.Roads[2].PeakQueue, 6);
        Assert.Equal(0, control.Roads[0].PeakHeld, 6);
        Assert.All(finite.Roads.Take(3), r => Assert.Equal(28, r.PeakQueue, 6));
        Assert.Equal(216, finite.Roads[0].PeakHeld, 6);
        Assert.Equal(300, finite.Roads[2].PeakDischarge, 6);
        Assert.Equal(600, finite.Journeys[0].Finished, 6);
        Assert.Equal(0, finite.Journeys[0].Queued + finite.Journeys[0].Held, 6);
        Assert.Equal(300, finite.Journeys[0].QueueHours * 3600 / 600, 6);
        Assert.Equal(300, finite.Delays.Sum(d => d.Out), 6);
        Assert.Equal(300, late.Journeys[0].Finished, 6);
        Assert.Equal(84, late.Journeys[0].Queued, 6);
        Assert.Equal(216, late.Journeys[0].Held, 6);
        Assert.Equal(0, relief.Journeys[0].QueueHours, 6);
        Assert.All(relief.Roads, r => Assert.Equal(0, r.BlockedAttempts));
    }

    [Fact]
    public void SignalKeepsIndependentExitOpen()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(1,-1)],
            [(0,1,100,10,3600),(1,2,100,10,120),(1,3,100,10,3600),
             (2,1,100,10,3600),(3,1,100,10,3600),(1,0,100,10,3600)],
            [(0,0),(1,2),(2,3)], 3,0,10);
        var free = WorkAccess.Calculate(graph, [Site(200,0), Site(0,100), Site(0,100)], Pulse(143));
        var study = free.EstimateCongestion().Plan.Congestion!.StudyStorage(true);
        Check(study);
        Assert.Equal(120, study.Journeys[0].Finished, 6);
        Assert.Equal(100, study.Roads[2].PeakDischarge, 6);
        Assert.Equal(52, study.Roads[1].BlockedAttempts, 6);
        Assert.Equal(0, study.Roads[2].BlockedAttempts, 6);
    }

    [Fact]
    public void FullRoadReusesDeparturesAndSharesSpace()
    {
        var settings = Pulse(142);
        settings.ToWork[143] = 1;
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(0,1)],
            [(0,1,100,10,3600),(3,1,100,10,3600),(1,2,100,10,1800),
             (2,0,100,10,3600),(2,3,100,10,3600)],
            [(0,0),(1,3),(2,2)], 3,0,10);
        var free = WorkAccess.Calculate(graph, [Site(600,0), Site(600,0), Site(0,1200)], settings);
        var estimate = free.EstimateCongestion().Plan.Congestion!;
        var study = estimate.StudyStorage(true);
        Check(study);
        Assert.Equal(2, study.Roads[2].FullBins);
        Assert.Equal(600, study.Journeys[0].Finished, 6);
        Assert.Equal(84, study.Journeys[0].Queued, 6);
        Assert.Equal(516, study.Journeys[0].Held, 6);
        Assert.Equal(258, study.Roads[0].PeakHeld, 6);
        Assert.Equal(258, study.Roads[1].PeakHeld, 6);
        Assert.Equal(study.Delays, estimate.StudyStorage(true).Delays);
        Assert.Throws<OperationCanceledException>(() => estimate.StudyStorage(true, new CancellationToken(true)));
    }

    private record Sample(double Ms, long Bytes);
    private static (T Result, Sample Cost) Measure<T>(Func<T> run)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        var result = run();
        clock.Stop();
        return (result, new(clock.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - start));
    }

    [TrafficBenchmark]
    public void AdaptiveLayouts() => CompareLayouts(false);

    [TrafficBenchmark]
    public void FractionalLayouts() => CompareLayouts(true);

    private static void CompareLayouts(bool compareHiring)
    {
        string data = Path.Combine(TrafficStudy.ProjectRoot, "data");
        using var maps = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "maps.json")));
        var library = ProjectStore.Load(data).Session.Library;
        Directory.CreateDirectory(TrafficStudy.Folder);
        foreach (var map in maps.RootElement.GetProperty("maps").EnumerateArray())
        {
            string id = map.GetProperty("id").GetString()!;
            var folder = Path.Combine(data, "maps", id);
            var (city, _, warnings) = ProjectStore.ReadOpenCity(folder, library);
            var cityHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "city.json"))));
            var variants = compareHiring
                ? new[] { (NetworkMode.Spillback, false), (NetworkMode.Spillback, true) }
                : new[] { (NetworkMode.Reroute, false), (NetworkMode.Spillback, false) };
            foreach (var (mode, fractional) in variants)
            {
                var (turn, cost) = Measure(() => new TurnSnapshot(city, library).Calculate(networkMode: mode, fractional: fractional, evolve: true));
                var review = Assert.IsType<CommuteReview>(turn.Review);
                if (compareHiring && review.Filled>0) BehaviourTests.Verify(turn);
                Assert.InRange(turn.Rounds.Length, 1, EmploymentFeedback.RoundLimit(fractional, mode));
                Assert.Equal(fractional, turn.Fractional);
                Assert.False(turn.ShadowPricing);
                Assert.Equal(mode == NetworkMode.Spillback, review.Spillback != null);
                var result = new { name = map.GetProperty("name").GetString(), city.Year, cityHash, turn.Parameters, warnings,
                    mode = mode.ToString(), fractional, cost, turn.Settled, turn.Warm, rounds = turn.Rounds.Length,
                    updates = turn.Rounds.Select(r => new { r.ChangedShare, r.Placed, r.DetourLegs, r.RouteChangeShare,
                        r.Retained, r.QuantityCut, r.Pending, r.RawOverBudget }),
                    turn.Rounds[^1].DetourLegs, unmatched = turn.Plan.Limited.Unmatched.Sum(),
                    vacancies = turn.Plan.Limited.Vacant.Sum(), review, turn.Behaviour, turn.GrowthSeconds,
                    housing=HomeChoiceTests.Outcomes(turn) };
                File.WriteAllText(Path.Combine(TrafficStudy.Folder, $"adaptive-{id}-{mode}{(fractional ? "-fractional" : "")}.json"),
                    JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
    }

    [TrafficBenchmark(historical:true)]
    public void SavedLayouts()
    {
        string data = Path.Combine(TrafficStudy.ProjectRoot, "data");
        using var maps = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "maps.json")));
        var library = ProjectStore.Load(data).Session.Library;
        Directory.CreateDirectory(TrafficStudy.Folder);
        static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        var json = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true };
        foreach (var map in maps.RootElement.GetProperty("maps").EnumerateArray())
        {
            var name = map.GetProperty("name").GetString();
            string id = map.GetProperty("id").GetString()!;
            var folder = Path.Combine(data, "maps", id);
            var cityHash = Hash(File.ReadAllBytes(Path.Combine(folder, "city.json")));
            var (city, _, warnings) = ProjectStore.ReadOpenCity(folder, library);
            var (turn, turnCost) = Measure(() => new TurnSnapshot(city, library).Calculate(networkMode:NetworkMode.None,evolve:true));
            var plan = turn.Plan;
            var free = plan.Congestion!.Free;
            var routes = plan.Congestion.Routes;
            var jobs = plan.Limited;
            var (demand, compilation) = Measure(() => routes.Aggregate(free, free.Settings, default, jobs, plan.Shops));
            string demandHash = Hash(JsonSerializer.SerializeToUtf8Bytes(new { demand, free.Settings }, json));
            var current = CongestionEstimate.PriceFrozen(free, routes, demand, default);
            var unlimited = current.StudyStorage(false);
            var finite = current.StudyStorage(true);
            var storageMs = new List<double>();
            var samples = new List<Sample>[] { new(), new(), new() };
            for (int repeat = 0; repeat < 3; repeat++)
            for (int offset = 0; offset < 3; offset++)
            {
                int i = (repeat + offset) % 3;
                Sample cost;
                if (i == 0) (current, cost) = Measure(() => CongestionEstimate.PriceFrozen(free, routes, demand, default));
                else if (i == 1) (unlimited, cost) = Measure(() => current.StudyStorage(false));
                else (finite, cost) = Measure(() => current.StudyStorage(true));
                samples[i].Add(cost);
                if (i == 2) storageMs.Add(finite.StorageMs);
            }
            var reference = routes.Costs(free, current.Resources.Select(r => r.Delay).ToArray(), default);
            var control = routes.Costs(free, unlimited.Delays, default);
            var treatment = routes.Costs(free, finite.Delays, default);

            object Compare((TravelTable Out, TravelTable Back) a, (TravelTable Out, TravelTable Back) b)
            {
                double workers = 0, outward = 0, back = 0, absOut = 0, absBack = 0, near = 0,
                    lost = 0, gained = 0, over = 0, lostJobs = 0, gainedJobs = 0;
                int changedHomes = 0;
                var employers = new HashSet<int>();
                for (int h = 0; h < jobs.Assigned.Length; h++)
                {
                    bool changed = false;
                    for (int j = 0; j < free.Jobs.Length; j++)
                    {
                        if (free.Workforce[h] <= 0 || free.Jobs[j] <= 0) continue;
                        bool before = a.Out[h][j] + a.Back[h][j] <= Commute.Budget;
                        bool after = b.Out[h][j] + b.Back[h][j] <= Commute.Budget;
                        if (before == after) continue;
                        changed = true;
                        employers.Add(j);
                        if (before) lostJobs += free.Jobs[j];
                        else gainedJobs += free.Jobs[j];
                    }
                    if (changed) changedHomes++;
                    foreach (var (j, w) in jobs.Workplaces[h])
                    {
                        double before = a.Out[h][j] + a.Back[h][j];
                        double after = b.Out[h][j] + b.Back[h][j];
                        Assert.True(double.IsFinite(after) && after >= free.Cost(h,j).Total - 1e-6);
                        workers += w;
                        outward += w * b.Out[h][j];
                        back += w * b.Back[h][j];
                        absOut += w * Math.Abs(b.Out[h][j] - a.Out[h][j]);
                        absBack += w * Math.Abs(b.Back[h][j] - a.Back[h][j]);
                        if (Math.Abs(after - Commute.Budget) <= 300) near += w;
                        if (after > Commute.Budget) over += w;
                        if (before <= Commute.Budget && after > Commute.Budget) lost += w;
                        if (before > Commute.Budget && after <= Commute.Budget) gained += w;
                    }
                }
                return new { workers, outSec = outward / workers, backSec = back / workers,
                    absOutSec = absOut / workers, absBackSec = absBack / workers, near, over,
                    lost, gained, changedHomes, changedEmployers = employers.Count, lostJobs, gainedJobs };
            }
            object Stats(SpillbackStudy run) => new {
                run.SupplySweeps, run.StorageSweeps, run.Rounding, run.MaxServiceExcess, run.MaxStorageExcess, run.Journeys,
                full = run.Roads.Count(r => r.FullBins > 0),
                blocked = run.Roads.Count(r => r.BlockedAttempts > 1e-6),
                peak = run.Roads.Max(r => r.PeakQueue), held = run.Roads.Max(r => r.PeakHeld)
            };
            var report = new { name, city.Year, cityHash, turn.Parameters, demandHash, warnings, routes.Links,
                turn.Settled, rounds = turn.Rounds.Length, turnCost, compilation, samples, storageMs,
                unmatched = jobs.Unmatched.Sum(), vacancies = jobs.Vacant.Sum(),
                current = new { current.Outstanding, current.Deferred, current.ResidualOffers, current.SpillbackRisks },
                unbounded = Stats(unlimited), bounded = Stats(finite),
                baseline = Compare(reference, reference), controlVsCurrent = Compare(reference, control),
                boundedVsCurrent = Compare(reference, treatment), boundedVsControl = Compare(control, treatment) };
            File.WriteAllText(Path.Combine(TrafficStudy.Folder, $"spillback-{id}.json"),
                JsonSerializer.Serialize(report, json));
            Check(unlimited);
            Check(finite);
            Assert.All(finite.Roads, r => Assert.True(r.BlockedAttempts < 1e-6 || r.FullBins > 0));
        }
    }
}
