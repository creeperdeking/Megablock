using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>One C3 city row per process. Opt in with MEGABLOCK_BENCH=1 and MEGABLOCK_ROW=C3M02, C3M05, or C3M07.</summary>
public class StrategicC3Bench
{
    [TrafficBenchmark]
    public void Row()
    {
        var row = Environment.GetEnvironmentVariable("MEGABLOCK_ROW") ?? "C3M02";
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
            demand = FrozenCity(out settings, out cityHash);

        Warm();
        var compileClock = Stopwatch.StartNew();
        var study = StudyCase.Compile(demand, settings, spec.Mode);
        compileClock.Stop();
        Assert.Null(study.Input.Failure);
        var free = StudyCase.FreeFlow(study.Input, spec.Scale, 86400d, 300d);
        var metered = StrategicC3.Estimate(study.Input, Options(spec.Scale, spec.BinSeconds, spec.Paths, passes: 3));
        var raw = StrategicC3.Estimate(study.Input, Options(spec.Scale, spec.BinSeconds, spec.Paths, passes: 1));
        var reference = RunReference(study.Input, spec.Scale);
        var document = new
        {
            scenario = row,
            estimator = true,
            role = StrategicC3.Role,
            mode = spec.Mode == StudyLegMode.OutboundOnly ? "OUTBOUND_ONLY" : "EXOGENOUS_LEGS",
            scale = spec.Scale,
            binSeconds = spec.BinSeconds,
            maxPaths = spec.Paths,
            cityHash,
            citySource = spec.Small ? "TrafficStudy.Small" : "archive/traffic-ltm10-stage6e-reference:data/city.json",
            inputHash = study.Identity,
            compileSeconds = compileClock.Elapsed.TotalSeconds,
            served = study.Input.ServedVehicles,
            slots = study.Input.SlotCount,
            queues = study.Input.Queues.Length,
            links = study.Input.LinkCount,
            b0 = new
            {
                model = "B0",
                status = free.Status,
                exposure = Number(free.Exposure),
                arrived = Number(free.Arrived),
                loadingSeconds = Number(free.LoadingSeconds),
            },
            raw = Brief(raw),
            metered = Brief(metered),
            d = reference,
        };
        var path = Path.Combine(folder, row + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        Assert.True(File.Exists(path));
    }

    private static StrategicC3Options Options(double scale, double binSeconds, int paths, int passes) => new()
    {
        DemandScale = scale,
        MaxPaths = paths,
        Passes = passes,
        BinSeconds = binSeconds,
        HorizonSeconds = 86400d,
        AbortSeconds = 120d,
        VisitLimit = 300_000_000L,
    };

    private static object Brief(StrategicC3Result result) => new
    {
        status = result.Status,
        reason = result.Reason,
        passes = result.PassesRun,
        earlyStop = result.EarlyStop,
        sampledPaths = result.SampledPaths,
        exactQueues = result.ExactQueues,
        sampledQueues = result.SampledQueues,
        paths = result.PathCount,
        offerSegments = result.OfferSegments,
        gateVisits = result.GateVisits,
        offered = Number(result.Offered),
        arrived = Number(result.Arrived),
        incomplete = Number(result.Incomplete),
        unresolved = Number(result.Unresolved),
        rejected = Number(result.Rejected),
        direct = Number(result.Direct),
        reconciliation = Number(result.Reconciliation),
        exposure = Number(result.Exposure),
        freeFlowExposure = Number(result.FreeFlowExposure),
        residual = Number(result.Residual),
        histogramL1 = Number(result.HistogramL1),
        exposureChange = Number(result.ExposureChange),
        overflowSend = Number(result.OverflowSend),
        overflowSignal = Number(result.OverflowSignal),
        overflowReceive = Number(result.OverflowReceive),
        maxBinOverflow = Number(result.MaxBinOverflow),
        spillbackRisk = result.SpillbackRisk,
        closedPassage = result.ClosedPassage,
        closedKind = result.ClosedKind,
        closedId = result.ClosedId,
        closedBin = result.ClosedBin,
        closedServed = Number(result.ClosedServed),
        negativeDelay = result.NegativeDelay,
        serviceInconsistent = result.ServiceInconsistent,
        compileSeconds = Number(result.CompileSeconds),
        fitSeconds = Number(result.FitSeconds),
        replaySeconds = Number(result.ReplaySeconds),
        totalSeconds = Number(result.TotalSeconds),
        activeGates = result.ActiveGates,
        curveMovements = result.CurveMovements,
        queueArea = Number(result.QueueArea),
        maxBacklog = Number(result.MaxBacklog),
        flags = result.Flags,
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
        return new
        {
            model = "D",
            status,
            reason = report.Failure,
            completedBins = report.CompletedBins,
            offered = report.Scheduled,
            arrived = report.Arrivals,
            exposure = report.Time.Total.RoadVehicleSeconds + report.QueueVehicleSeconds,
            roadVehicleSeconds = report.Time.Total.RoadVehicleSeconds,
            queueVehicleSeconds = report.QueueVehicleSeconds,
            residual = report.Residual,
            loadingSeconds = status == "COMPLETED" ? report.ElapsedSeconds : clock.Elapsed.TotalSeconds,
        };
    }

    private static void Warm()
    {
        var input = CommodityLtmTests.Chain(2, 1);
        var warm = StrategicC3.Estimate(input, new StrategicC3Options { HorizonSeconds = 1200d, Passes = 1, AbortSeconds = 30d });
        Assert.Equal("COMPLETED", warm.Status);
    }

    private static TrafficDemandResult FrozenCity(out TrafficSettings settings, out string hash)
    {
        var root = TrafficStudy.ProjectRoot;
        var temp = Path.Combine(Path.GetTempPath(), "megablock-c3-city");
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
        var session = ProjectStore.Load(temp).Session;
        settings = session.City.Traffic;
        return TrafficDemand.Compile(session.City, session.Library);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(directory.Replace(source, destination));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, destination), true);
    }

    private static (bool Small, StudyLegMode Mode, double Scale, double BinSeconds, int Paths) Spec(string row) => row switch
    {
        "C3M02" => (true, StudyLegMode.ExogenousBothLegs, 1d, 600d, 4),
        "C3M02B" => (true, StudyLegMode.ExogenousBothLegs, 1d, 300d, 4),
        "C3M02K" => (true, StudyLegMode.ExogenousBothLegs, 1d, 600d, 1),
        "C3M05" => (false, StudyLegMode.OutboundOnly, 1d, 600d, 4),
        "C3M07" => (false, StudyLegMode.ExogenousBothLegs, 0.5d, 600d, 4),
        _ => throw new ArgumentException("Unknown C3 row " + row),
    };

    private static double? Number(double value) => double.IsFinite(value) ? value : null;
}
