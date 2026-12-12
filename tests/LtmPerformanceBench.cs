using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>
/// One cold day. Opt in with MEGABLOCK_BENCH=1 and MEGABLOCK_ROW set to
/// PS-10, PS-20 (25-block activity), PO-10, PO-20 (city outbound), or PD-10, PD-20 (city activity).
/// </summary>
public class LtmPerformanceBench
{
    [TrafficBenchmark]
    public void Day()
    {
        var row = Environment.GetEnvironmentVariable("MEGABLOCK_ROW");
        if (row is not ("PS-10" or "PS-20" or "PO-10" or "PO-20" or "PD-10" or "PD-20")) return;
        double cap = row.EndsWith("20") ? 20 : 10;
        bool activity = row.StartsWith("PS") || row.StartsWith("PD");
        var warm = new MulticommodityLtmRun(CommodityLtmTests.Chain(1, 1), new LtmOptions { Bins = 1, StepCap = cap });
        while (warm.Advance()) { }
        warm.Finish();

        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        string hash = "5x5";
        if (row.StartsWith("PS")) demand = TrafficStudy.Small(settings);
        else demand = FrozenCity(out settings, out hash);

        var compiled = System.Diagnostics.Stopwatch.StartNew();
        var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions { ActivityDay = activity });
        double compile = compiled.Elapsed.TotalSeconds;
        Assert.Null(input.Failure);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var run = new MulticommodityLtmRun(input, new LtmOptions { StepCap = cap });
        double setup = clock.Elapsed.TotalSeconds;
        clock.Restart();
        while (run.Advance()) { }
        var report = run.Finish();
        var last = run.Work[143];
        var info = new {
            row, cap, hash, compile, setup, elapsed = clock.Elapsed.TotalSeconds, report.PhysicsSeconds,
            report.ScheduleSeconds, report.StepSeconds, stepsPerBin = run.Grid.StepsPerBin,
            shortest = run.Grid.ShortestSeconds, limiting = run.Grid.ShortestLink,
            report.LinkCount, report.LinkSlots, input.TransitionCount, blocks = demand.Blocks.Length,
            report.Scheduled, report.Arrivals, report.Road, report.Queued, report.Residual,
            report.MaxResidual, report.TransitionApplies,
            budgets = last.Budgets, maturity = last.Maturity, grants = last.Grants, commit = last.Commit,
            diagnostics = last.Diagnostics,
            activity = report.Activity?.ScheduleSeconds,
            attribution = report.Activity?.AttributionSeconds,
            home = report.Activity?.Total.Home,
            arrived = report.Activity?.Total.Arrived,
            roadVehicleSeconds = report.Time.Total.RoadVehicleSeconds,
            queueVehicleSeconds = report.Time.Total.QueueVehicleSeconds
        };
        Directory.CreateDirectory(TrafficStudy.Folder);
        using var stream = File.Open(Path.Combine(TrafficStudy.Folder, row + ".json"), FileMode.Create);
        JsonSerializer.Serialize(stream, info);
        Assert.Equal(144, report.CompletedBins);
        Assert.InRange(Math.Abs(report.Residual), 0, LinkTolerance.Network(report.Scheduled));
    }

    private static TrafficDemandResult FrozenCity(out TrafficSettings settings, out string hash)
    {
        var root = TrafficStudy.ProjectRoot;
        var temp = Path.Combine(Path.GetTempPath(), "megablock-ltm-step-city");
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        CopyDirectory(Path.Combine(root, "data"), temp);
        var city = Path.Combine(temp, "city.json");
        var show = Process.Start(new ProcessStartInfo("git", "cat-file blob archive/traffic-ltm10-stage6e-reference:data/city.json") {
            WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false
        }) ?? throw new InvalidOperationException("git cat-file did not start.");
        using (var output = show.StandardOutput.BaseStream)
        using (var written = File.Create(city))
            output.CopyTo(written);
        show.WaitForExit();
        Assert.Equal(0, show.ExitCode);
        hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(city)));
        Assert.Equal("E99A1335EB04252AF10090A5D2A38924E766807551007690C3470963A17F6B94", hash);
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
}
