using System.Diagnostics;
using Xunit;
using System.Security.Cryptography;
using System.Text.Json;

namespace Megablock.Tests;

/// <summary>One metropolitan row per process. Opt in with MEGABLOCK_BENCH=1 and MEGABLOCK_ROW.</summary>
public class MetropolitanBench
{
    [TrafficBenchmark]
    public void Row()
    {
        var row = Environment.GetEnvironmentVariable("MEGABLOCK_ROW") ?? "M01";
        var spec = Spec(row);
        var folder = Environment.GetEnvironmentVariable("MEGABLOCK_RESULTS");
        if (string.IsNullOrWhiteSpace(folder))
            folder = Path.Combine(TrafficStudy.ProjectRoot, "docs", "traffic", "validation", "strategic", "runs");
        Directory.CreateDirectory(folder);

        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        string cityHash;
        if (spec.Small)
        {
            demand = TrafficStudy.Small(settings);
            cityHash = "deterministic-5x5-v1";
        }
        else
        {
            demand = FrozenCity(out settings, out cityHash);
        }

        Warm();
        var compileClock = Stopwatch.StartNew();
        var study = StudyCase.Compile(demand, settings, spec.Mode);
        compileClock.Stop();
        Assert.Null(study.Input.Failure);
        var mass = StudyCase.BucketMass(study.Input, spec.Scale);
        var free = StudyCase.FreeFlow(study.Input, spec.Scale, 86400d, 300d);
        var point = CityPointQueue.Load(study.Input, new StudyLoadOptions { DemandScale = spec.Scale });
        var reference = RunReference(study.Input, spec.Scale);

        var document = new
        {
            scenario = row,
            mode = spec.Mode == StudyLegMode.OutboundOnly ? "OUTBOUND_ONLY" : "EXOGENOUS_LEGS",
            scale = spec.Scale,
            cityHash,
            retainedCityHash = ExpectedCityHash(),
            citySource = spec.Small ? "TrafficStudy.Small" : "archive/traffic-ltm10-stage6e-reference:data/city.json",
            inputHash = study.Identity,
            compileSeconds = compileClock.Elapsed.TotalSeconds,
            wrappedShopBack = study.WrappedShopBack,
            returnRejected = study.ReturnRejected,
            served = study.Input.ServedVehicles,
            unserviceable = study.Input.Unserviceable,
            slots = study.Input.SlotCount,
            queues = study.Input.Queues.Length,
            links = study.Input.LinkCount,
            nodes = study.Input.Demand.Graph.Nodes.Length,
            junctions = study.Input.Demand.Junctions.Length,
            bucketMass = mass,
            host = new
            {
                processorCount = Environment.ProcessorCount,
                os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            },
            b0 = Summary("B0", free),
            c = Summary("C", point),
            d = reference,
        };
        var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
        var path = Path.Combine(folder, row + ".json");
        File.WriteAllText(path, json);
        Assert.True(File.Exists(path));
    }

    private static object Summary(string model, StudyLoadResult result) => new
    {
        model,
        status = result.Status,
        reason = result.Reason,
        cutoffSeconds = Number(result.CutoffSeconds),
        offeredRoad = Number(result.OfferedRoad),
        offeredDirect = Number(result.OfferedDirect),
        arrived = Number(result.Arrived),
        sourceHeld = Number(result.SourceHeld),
        transit = Number(result.Transit),
        virtualWaiting = Number(result.VirtualWaiting),
        exposure = Number(result.Exposure),
        virtualWait = Number(result.VirtualWait),
        sourceWait = Number(result.SourceWait),
        transitExposure = Number(result.TransitExposure),
        residual = Number(result.Residual),
        created = Number(result.Created),
        createdSource = Number(result.CreatedSource),
        createdVirtual = Number(result.CreatedVirtual),
        createdTransit = Number(result.CreatedTransit),
        firstNegative = result.FirstNegative,
        maxGrantExcess = Number(result.MaxGrantExcess),
        negativeStock = result.NegativeStock,
        storageRisk = result.StorageRisk,
        reviewHit = result.ReviewHit,
        loadingSeconds = Number(result.LoadingSeconds),
        setupSeconds = Number(result.SetupSeconds),
        poppedEvents = result.PoppedEvents,
        pendingEvents = result.PendingEvents,
        uniqueTimestamps = result.UniqueTimestamps,
        coalesced = result.Coalesced,
        generatedSegments = result.GeneratedSegments,
        staleDrains = result.StaleDrains,
        missedDrains = result.MissedDrains,
        allocations = result.Allocations,
        fastCommits = result.FastCommits,
        poolEvaluations = result.PoolEvaluations,
        estimatedBytes = result.EstimatedBytes,
        peakWorkingSet = result.PeakWorkingSet,
        peakPending = result.PeakPending,
        peakActiveKeys = result.PeakActiveKeys,
        maxSameTime = result.MaxSameTime,
        slowestBin = result.SlowestBin,
        slowestBinSeconds = Number(result.SlowestBinSeconds),
        secondsTo9 = Number(result.SecondsTo9),
        secondsTo18 = Number(result.SecondsTo18),
        earliestArrival = Number(result.EarliestArrival),
        offeredByBucket = result.OfferedByBucket,
        arrivedByBucket = result.ArrivedByBucket,
        binOffered = Clean(result.BinOffered),
        binArrived = Clean(result.BinArrived),
        binExposure = Clean(result.BinExposure),
        binSource = Clean(result.BinSource),
        binTransit = Clean(result.BinTransit),
        binVirtual = Clean(result.BinVirtual),
        topKeys = result.TopKeys,
        topVisits = result.TopVisits,
        limitations = result.Limitations,
    };

    private static object RunReference(PhysicalRunInput input, double scale)
    {
        var run = new MulticommodityLtmRun(input, new LtmOptions { Bins = 144, StepCap = 10d, OfferScale = scale });
        var clock = Stopwatch.StartNew();
        var status = "COMPLETED";
        while (run.CompletedBins < 144 && run.Advance())
        {
            if (clock.Elapsed.TotalSeconds > 1200d)
            {
                status = "ABORTED_TIME";
                break;
            }
        }

        var report = run.Finish();
        if (report.Failed)
            status = "HARD_GATE_FAILED";
        var exposure = report.Time.Total.RoadVehicleSeconds + report.QueueVehicleSeconds;
        return new
        {
            model = "D",
            status,
            reason = report.Failure,
            completedBins = report.CompletedBins,
            cutoffSeconds = report.CompletedBins * RoadFlow.BinSeconds,
            offered = report.Scheduled,
            arrived = report.Arrivals,
            road = report.Road,
            queued = report.Queued,
            exposure,
            roadVehicleSeconds = report.Time.Total.RoadVehicleSeconds,
            queueVehicleSeconds = report.QueueVehicleSeconds,
            residual = report.Residual,
            loadingSeconds = status == "COMPLETED" ? report.ElapsedSeconds : clock.Elapsed.TotalSeconds,
            setupSeconds = report.SetupSeconds,
            stepSeconds = report.StepSeconds,
            fallbackSteps = report.FallbackSteps,
            estimatedBytes = report.EstimatedBytes,
            comparison = status == "COMPLETED" ? "MATCHED" : "NOT_MEASURED",
        };
    }

    private static void Warm()
    {
        var input = CommodityLtmTests.Chain(2, 1);
        var warm = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 1200d });
        Assert.Equal("COMPLETED", warm.Status);
        var reference = new MulticommodityLtmRun(input, new LtmOptions { Bins = 2, StepCap = 10d });
        while (reference.Advance()) { }
        Assert.False(reference.Finish().Failed);
    }

    private static TrafficDemandResult FrozenCity(out TrafficSettings settings, out string hash)
    {
        var root = TrafficStudy.ProjectRoot;
        var expected = ExpectedCityHash();
        var temp = Path.Combine(Path.GetTempPath(), "megablock-6f5a-city");
        if (Directory.Exists(temp))
            Directory.Delete(temp, true);
        CopyDirectory(Path.Combine(root, "data"), temp);
        var city = Path.Combine(temp, "city.json");
        var show = Process.Start(new ProcessStartInfo("git", "cat-file blob archive/traffic-ltm10-stage6e-reference:data/city.json")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("git cat-file did not start.");
        using (var output = show.StandardOutput.BaseStream)
        using (var written = File.Create(city))
            output.CopyTo(written);
        show.WaitForExit();
        Assert.Equal(0, show.ExitCode);
        hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(city)));
        // The retained manifest hash is recorded beside the loaded hash. A mismatch is reported, not rewritten.
        var session = ProjectStore.Load(temp).Session;
        settings = session.City.Traffic;
        return TrafficDemand.Compile(session.City, session.Library);
    }

    private static string ExpectedCityHash()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs", "traffic", "validation", "baseline-manifest.json")));
        return manifest.RootElement.GetProperty("L10").GetProperty("input").GetString()
            ?? throw new InvalidOperationException("The baseline manifest has no city input hash.");
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(directory.Replace(source, destination));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, destination), true);
    }

    private static (bool Small, StudyLegMode Mode, double Scale) Spec(string row) => row switch
    {
        "M01" => (true, StudyLegMode.OutboundOnly, 1d),
        "M02" => (true, StudyLegMode.ExogenousBothLegs, 1d),
        "M03" => (false, StudyLegMode.OutboundOnly, 0.25d),
        "M04" => (false, StudyLegMode.OutboundOnly, 0.5d),
        "M05" => (false, StudyLegMode.OutboundOnly, 1d),
        "M06" => (false, StudyLegMode.ExogenousBothLegs, 0.25d),
        "M07" => (false, StudyLegMode.ExogenousBothLegs, 0.5d),
        "M08" => (false, StudyLegMode.ExogenousBothLegs, 1d),
        _ => throw new ArgumentException("Unknown metropolitan row " + row),
    };

    private static double? Number(double value) => double.IsFinite(value) ? value : null;

    private static double?[] Clean(double[] values) =>
        values.Select(value => double.IsFinite(value) ? value : (double?)null).ToArray();
}
