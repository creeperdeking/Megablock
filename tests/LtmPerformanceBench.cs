using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>One cold 25-block day. Opt in with MEGABLOCK_BENCH=1 and MEGABLOCK_ROW=PS.</summary>
public class LtmPerformanceBench
{
    [TrafficBenchmark]
    public void SmallDay()
    {
        var row = Environment.GetEnvironmentVariable("MEGABLOCK_ROW");
        if (row != "PS") return;
        var warm = new MulticommodityLtmRun(CommodityLtmTests.Chain(1, 1), new LtmOptions { Bins = 1 });
        while (warm.Advance()) { }
        warm.Finish();
        var settings = new TrafficSettings();
        var demand = TrafficStudy.Small(settings);
        var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions { ActivityDay = true });
        Assert.Null(input.Failure);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var run = new MulticommodityLtmRun(input, new LtmOptions());
        double setup = clock.Elapsed.TotalSeconds;
        clock.Restart();
        while (run.Advance()) { }
        var report = run.Finish();
        var last = run.Work[143];
        var info = new {
            row, setup, elapsed = clock.Elapsed.TotalSeconds, report.PhysicsSeconds,
            report.ScheduleSeconds, report.StepSeconds, report.LinkCount, report.LinkSlots,
            input.TransitionCount, blocks = demand.Blocks.Length, report.Scheduled, report.Arrivals,
            report.Road, report.Queued, report.Residual, report.MaxResidual, report.TransitionApplies,
            budgets = last.Budgets, maturity = last.Maturity, grants = last.Grants, commit = last.Commit,
            diagnostics = last.Diagnostics, activity = report.Activity!.ScheduleSeconds,
            attribution = report.Activity.AttributionSeconds, home = report.Activity.Total.Home,
            arrived = report.Activity.Total.Arrived
        };
        Directory.CreateDirectory(TrafficStudy.Folder);
        using var stream = File.Open(Path.Combine(TrafficStudy.Folder, row + ".json"), FileMode.Create);
        JsonSerializer.Serialize(stream, info);
        Assert.Equal(144, report.CompletedBins);
        Assert.InRange(Math.Abs(report.Residual), 0, LinkTolerance.Network(report.Scheduled));
    }
}
