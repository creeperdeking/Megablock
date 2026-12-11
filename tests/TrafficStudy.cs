using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>One cold scenario per process. Persist arrays only after integration.</summary>
public class TrafficStudy
{
    internal const int Bins = TrafficSettings.Steps;

    public sealed record Series(double[] In, double[] Out, double[] End, double[] Queue,
        double[] Time, double[] Arrivals, double[] Storage, double[] Demand);

    internal static string Folder => Environment.GetEnvironmentVariable("MEGABLOCK_RESULTS")
        ?? Path.Combine(Path.GetTempPath(), "traffic-" + Environment.ProcessId);

    [Fact]
    public void ColdRun()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1") return;
        var name = Environment.GetEnvironmentVariable("MEGABLOCK_CASE") ?? "Small";
        var bins = int.Parse(Environment.GetEnvironmentVariable("MEGABLOCK_BINS") ?? "144");
        var id = Environment.GetEnvironmentVariable("MEGABLOCK_ID") ?? Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + "-" + id);
        var small = name.StartsWith("Small", StringComparison.Ordinal);
        var model = small ? name[5..] : name;
        var warm = TrafficTimeTests.Fixture(5, 3600, 900);
        var warmRun = Start(warm, model, 2);
        while (warmRun.Advance()) { }
        Assert.False(warmRun.Finish().Failed);

        var clock = Stopwatch.StartNew();
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../data"));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data, "city.json"))));
        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        if (small)
        {
            var parcels = Enumerable.Range(0, 25).Select(i => new TrafficParcel(i % 5 * 256, i / 5 * 256,
                256, 256, i % 2 == 0 ? 400 : 0, i % 2 == 1 ? 400 : 0, i == 12 ? 2000 : 0)).ToArray();
            demand = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
        }
        else
        {
            var session = ProjectStore.Load(data).Session;
            settings = session.City.Traffic;
            demand = TrafficDemand.Compile(session.City, session.Library);
        }
        var demandSeconds = clock.Elapsed.TotalSeconds;
        var (length, cap) = model switch
        {
            "R1" => (100, 7), "R2" => (200, 5), "R3" => (200, 14),
            "R4" => (400, 5), "R5" => (400, 28), _ => (100, 5)
        };
        var options = new PhysicalOptions { Resolution = new CtmResolution {
            CellTargetMeters = length, MaxStepSeconds = cap, MatchLinkTriangle = model == "Matched" } };
        clock.Restart();
        var input = PhysicalRunInput.Compile(demand, settings, options);
        Assert.Null(input.Failure);
        var run = Start(input, model, bins);
        var setup = clock.Elapsed.TotalSeconds;
        var wall = new double[bins];
        var physics = new double[bins];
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
            if (run.CompletedBins <= b) break;
        }
        clock.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var collections = GC.CollectionCount(0) - gc;
        var r = run.Finish();
        Assert.False(r.Failed, r.Failure);
        Assert.Equal(bins, r.CompletedBins);
        Assert.InRange(Math.Abs(r.Residual), 0, LinkTolerance.Network(r.Scheduled));
        var weights = demand.Volumes.Select(v => v.WorkOut + v.ShopOut).ToArray();
        var series = new Series(r.Admitted, r.Discharge, r.EndStock, r.EndQueueByLink, r.RoadTime, r.BinArrivals, r.Storage, weights);
        var info = new {
            name, bins, hash, blocks = demand.Blocks.Length, junctions = demand.Junctions.Length,
            tours = input.Tours.Length, input.ServedVehicles, input.Unserviceable, input.PolicyRejected,
            input.LinkCount, input.LinkSlots, input.TransitionCount, r.CellCount, r.StepSeconds,
            demandSeconds, input.SetupSeconds, setup, elapsed = clock.Elapsed.TotalSeconds, r.PhysicsSeconds,
            r.ScheduleSeconds, allocated, collections, workingSet = Process.GetCurrentProcess().PeakWorkingSet64,
            r.EstimatedBytes, r.PeakLiveSlots, r.CommodityVisits, r.TransitionApplies, r.NodeRequests,
            r.Scheduled, r.Arrivals, r.Road, r.Queued, r.Roundoff, r.Residual, r.MaxResidual, r.FallbackSteps,
            r.Time.Direct, r.Time.QueueCleanup, r.Time.SourceAdmitted, r.Time.Total,
            admitted = r.Admitted.Sum(), discharged = r.Discharge.Sum(), peakQueue = r.Time.PeakQueue.Max(),
            wall, physics, r.LiveAtBin, r.Time.Bins, r.Time.EndQueue, r.Time.EndRoad, r.Time.PeakQueue
        };
        using (var stream = File.Open(path + ".json", FileMode.CreateNew))
            JsonSerializer.Serialize(stream, info);
        if (id.EndsWith("1", StringComparison.Ordinal))
        {
            using var stream = File.Open(path + ".gz", FileMode.CreateNew);
            using var zip = new GZipStream(stream, CompressionLevel.Fastest);
            JsonSerializer.Serialize(zip, series);
        }
    }

    private static IOutboundRun Start(PhysicalRunInput input, string model, int bins)
    {
        return AggregateRun.Start(input, bins);
    }
}
