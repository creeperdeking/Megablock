using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>One cold scenario per process. Persist arrays only after integration.</summary>
public class TrafficStudy
{
    [TrafficBenchmark]
    public void SavedCityStaticBuckets()
    {
        var session = ProjectStore.Load(Path.Combine(ProjectRoot, "data")).Session;
        var demand = TrafficDemand.Compile(session.City, session.Library);
        var input = PhysicalRunInput.Compile(demand, session.City.Traffic, new PhysicalOptions());
        Assert.Null(input.Failure);
        var volumes = new EdgeVolume[input.LinkCount];
        foreach (var t in input.Tours)
        {
            var outward = input.Routing.Replay(demand.Graph, t.Home, t.Destination, t.Daily);
            var back = input.Routing.Replay(demand.Graph, t.Destination, t.Home, t.Daily);
            Assert.Equal(t.Daily, outward.Arrived, 7);
            Assert.Equal(t.Daily, back.Arrived, 7);
            for (int i = 0; i < volumes.Length; i++)
            {
                if (t.Work)
                {
                    volumes[i].WorkOut += outward.Flow[i];
                    volumes[i].WorkBack += back.Flow[i];
                }
                else
                {
                    volumes[i].ShopOut += outward.Flow[i];
                    volumes[i].ShopBack += back.Flow[i];
                }
            }
        }
        for (int i = 0; i < volumes.Length; i++)
        {
            var expected = demand.Volumes[i];
            Assert.Equal(expected.WorkOut, volumes[i].WorkOut, 5);
            Assert.Equal(expected.WorkBack, volumes[i].WorkBack, 5);
            Assert.Equal(expected.ShopOut, volumes[i].ShopOut, 5);
            Assert.Equal(expected.ShopBack, volumes[i].ShopBack, 5);
        }
    }

    internal static TrafficDemandResult Small(TrafficSettings settings)
    {
        var parcels = Enumerable.Range(0, 25).Select(i => new TrafficParcel(i % 5 * 256, i / 5 * 256,
            256, 256, i % 2 == 0 ? 400 : 0, i % 2 == 1 ? 400 : 0, i == 12 ? 2000 : 0)).ToArray();
        return TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
    }

    [Fact]
    public void FrozenOutboundSeries()
    {
        var settings = new TrafficSettings();
        var demand = Small(settings);
        var r = TrafficSimulation.Run(demand, settings, stepSeconds: 10);
        Assert.Equal(144, r.CompletedBins);
        Assert.Equal(10, r.StepSeconds);
        var series = new Series(r.Admitted, r.Discharge, r.EndStock, r.EndQueueByLink, r.RoadTime,
            r.BinArrivals, r.Storage, demand.Volumes.Select(v => v.WorkOut + v.ShopOut).ToArray());
        var manifest = File.ReadAllText(Path.Combine(ProjectRoot, "docs/traffic/validation/baseline-manifest.json"));
        using var json = JsonDocument.Parse(manifest);
        var golden = json.RootElement.GetProperty("SmallL10");
        Assert.Equal(golden.GetProperty("seriesSha256").GetString(),
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(series))));
        Assert.Equal(golden.GetProperty("FallbackSteps").GetInt32(), r.FallbackSteps);
        Assert.Equal(golden.GetProperty("Residual").GetDouble(), r.Residual);
        Assert.Equal(golden.GetProperty("Total").GetProperty("QueueVehicleSeconds").GetDouble(), r.QueueVehicleSeconds);
        Assert.Equal(golden.GetProperty("Total").GetProperty("RoadVehicleSeconds").GetDouble(), r.Time.Total.RoadVehicleSeconds);
    }

    internal const int Bins = TrafficSettings.Steps;

    public sealed record Series(double[] In, double[] Out, double[] End, double[] Queue,
        double[] Time, double[] Arrivals, double[] Storage, double[] Demand);

    internal static string ProjectRoot { get; } = FindProjectRoot();
    internal static string Folder
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("MEGABLOCK_RESULTS");
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Path.GetTempPath(), "traffic-" + Environment.ProcessId)
                : Path.GetFullPath(configured, ProjectRoot);
        }
    }

    [TrafficBenchmark]
    public void ColdRun()
    {
        var name = Environment.GetEnvironmentVariable("MEGABLOCK_CASE") ?? "SmallL10";
        var bins = int.Parse(Environment.GetEnvironmentVariable("MEGABLOCK_BINS") ?? "144");
        var id = Environment.GetEnvironmentVariable("MEGABLOCK_ID") ?? Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + "-" + id);
        var small = name.StartsWith("Small", StringComparison.Ordinal);
        var model = small ? name[5..] : name;
        if (model is not ("L5" or "L10") || bins is < 1 or > Bins)
            throw new ArgumentException("Unknown traffic benchmark case or horizon.");
        var warm = CommodityLtmTests.Chain(2, 2);
        var warmRun = Start(warm, model, 2);
        while (warmRun.Advance()) { }
        Assert.False(warmRun.Finish().Failed);

        var clock = Stopwatch.StartNew();
        var data = Path.Combine(ProjectRoot, "data");
        var hash = small ? "deterministic-5x5-v1" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data, "city.json"))));
        if (!small)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectRoot,
                "docs/traffic/validation/baseline-manifest.json")));
            Assert.Equal(manifest.RootElement.GetProperty("L10").GetProperty("input").GetString(), hash);
        }
        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        if (small)
        {
            demand = Small(settings);
        }
        else
        {
            var session = ProjectStore.Load(data).Session;
            settings = session.City.Traffic;
            demand = TrafficDemand.Compile(session.City, session.Library);
        }
        var demandSeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var input = PhysicalRunInput.Compile(demand, settings);
        Assert.Null(input.Failure);
        double grants = 0, arrivals = 0;
        bool audit = id.StartsWith("audit", StringComparison.Ordinal);
        void Count(BoundaryEvent e)
        {
            if (e.Kind == BoundaryKind.Admission) grants += e.Vehicles;
            else arrivals += e.Vehicles;
        }
        var run = audit ? new MulticommodityLtmRun(input, new LtmOptions {
            Bins = bins, StepCap = int.Parse(model[1..]), Observe = Count }) : Start(input, model, bins);
        var setup = clock.Elapsed.TotalSeconds;
        var wall = new double[bins];
        var physics = new double[bins];
        var allocations = new long[bins];
        var gcBins = new int[bins];
        var histograms = new List<object>();
        bool profile = id.StartsWith("profile", StringComparison.Ordinal);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var gc = GC.CollectionCount(0);
        clock.Restart();
        var prior = 0d;
        for (var b = 0; b < bins; b++)
        {
            while (run.CompletedBins <= b && run.Advance()) { }
            wall[b] = clock.Elapsed.TotalSeconds;
            physics[b] = run.PhysicsSeconds - prior;
            prior = run.PhysicsSeconds;
            allocations[b] = GC.GetAllocatedBytesForCurrentThread() - before;
            gcBins[b] = GC.CollectionCount(0) - gc;
            if (profile && b is 31 or 47 or 53 or 101 or 143)
                histograms.Add(Histogram(run, b+1));
            if (run.CompletedBins <= b) break;
        }
        clock.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var collections = GC.CollectionCount(0) - gc;
        var r = run.Finish();
        Assert.False(r.Failed, r.Failure);
        Assert.Equal(bins, r.CompletedBins);
        if (audit)
        {
            Assert.Equal(r.Time.SourceAdmitted,grants,7);
            Assert.Equal(r.Arrivals,arrivals,7);
        }
        Assert.InRange(Math.Abs(r.Residual), 0, LinkTolerance.Network(r.Scheduled));
        Assert.InRange(Math.Abs(r.Time.Total.RoadVehicleSeconds - r.RoadTime.Sum()), 0, 1e-4);
        Assert.InRange(Math.Abs(r.Time.Total.QueueVehicleSeconds - r.Time.BySource.Sum(s => s.QueueVehicleSeconds)), 0, 1e-4);
        Assert.InRange(Math.Abs(r.Arrivals - r.BinArrivals.Sum()), 0, LinkTolerance.Network(r.Scheduled));
        var weights = demand.Volumes.Select(v => v.WorkOut + v.ShopOut).ToArray();
        var series = new Series(r.Admitted, r.Discharge, r.EndStock, r.EndQueueByLink, r.RoadTime, r.BinArrivals, r.Storage, weights);
        var info = new {
            name, bins, hash, blocks = demand.Blocks.Length, junctions = demand.Junctions.Length,
            tours = input.Tours.Length, input.ServedVehicles, input.Unserviceable, input.PolicyRejected,
            input.LinkCount, input.LinkSlots, input.TransitionCount, r.StepSeconds,
            demandSeconds, input.SetupSeconds, setup, elapsed = clock.Elapsed.TotalSeconds, r.PhysicsSeconds,
            r.ScheduleSeconds, allocated, collections, workingSet = Process.GetCurrentProcess().PeakWorkingSet64,
            r.EstimatedBytes, r.PeakLiveSlots, r.CommodityVisits, r.TransitionApplies, r.NodeRequests,
            r.Scheduled, r.Arrivals, r.Road, r.Queued, r.Roundoff, r.Residual, r.MaxResidual, r.FallbackSteps,
            r.Time.Direct, r.Time.QueueCleanup, r.Time.SourceAdmitted, r.Time.Total,
            admitted = r.Admitted.Sum(), discharged = r.Discharge.Sum(), peakQueue = r.Time.PeakQueue.Max(),
            wall, physics, allocations, gcBins, r.LiveAtBin, r.Time.Bins, r.Time.EndQueue, r.Time.EndRoad, r.Time.PeakQueue,
            run.Grid.ShortestLink, run.Guards, run.MaxExcess, run.MaxEligibilityError, run.Reconciliations,
            run.MaxKeyResidual, run.PeakPending, run.PeakEligible, run.JunctionEvaluations,
            run.HistoryBytes, run.CalendarBytes, run.Work, histograms,
            run.OfferedByKey, run.HeldByKey, r.ArrivalsByKey
        };
        using (var stream = File.Open(path + ".json", FileMode.CreateNew))
            JsonSerializer.Serialize(stream, info);
        if (id.EndsWith("1", StringComparison.Ordinal))
        {
            if (model == "L10" && bins == Bins)
            {
                using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectRoot,
                    "docs/traffic/validation/baseline-manifest.json")));
                Assert.Equal(manifest.RootElement.GetProperty(name).GetProperty("seriesSha256").GetString(),
                    Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(series))));
            }
            using var stream = File.Open(path + ".gz", FileMode.CreateNew);
            using var zip = new GZipStream(stream, CompressionLevel.Fastest);
            JsonSerializer.Serialize(zip, series);
        }
    }

    private static MulticommodityLtmRun Start(PhysicalRunInput input, string model, int bins)
    {
        return new MulticommodityLtmRun(input, new LtmOptions { Bins = bins, StepCap = int.Parse(model[1..]) });
    }

    private static object Histogram(MulticommodityLtmRun run, int bin)
    {
        double[] limits = [1e-12, 1e-9, 1e-6, 1e-4, 0.001, 0.01, 0.1, 1, 10, double.MaxValue];
        var pending = new int[limits.Length];
        var mass = new double[limits.Length];
        var eligible = new int[limits.Length];
        var ready = new double[limits.Length];
        int Band(double a)
        {
            int i = 0;
            while (a > limits[i]) i++;
            return i;
        }
        run.VisitPending((_, a) => { int i = Band(a); pending[i]++; mass[i] += a; });
        foreach (var a in run.Eligible)
        {
            if (a == 0) continue;
            int i = Band(a);
            eligible[i]++;
            ready[i] += a;
        }
        return new { bin, limits, pending, mass, eligible, ready };
    }

    private static string FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Megablock.csproj"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not find Megablock.csproj above the test assembly.");
    }
}
