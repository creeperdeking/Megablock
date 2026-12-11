using Xunit;

namespace Megablock.Tests;

public class TrafficTimeTests
{
    [Theory]
    [InlineData(5, 0, 5, 0, 25, 0, 0)]
    [InlineData(20, 0, 20, 0, 400, 0, 0)]
    [InlineData(5, 4, 6, 3, 30, 15, 17.5)]
    [InlineData(5, 0, 5, 5, 25, 25, 12.5)]
    [InlineData(5, 5, 5, 0, 25, 0, 12.5)]
    public void Endpoints(double h, double q0, double available, double q1, double raw, double held, double wait)
    {
        TrafficTime time = default;
        time.AddQueue(h, q0, available, q1);
        time.AddRoad(5, 10, 14);
        Assert.Equal(raw, time.LegacyRawQueueSeconds);
        Assert.Equal(held, time.HeldEndQueueSeconds);
        Assert.Equal(wait, time.QueueVehicleSeconds);
        Assert.Equal(60, time.RoadVehicleSeconds);
        Assert.Equal(50, time.LegacyRoadSeconds);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    public void Immediate_admission_is_free_and_direct_trips_never_wait(double h)
    {
        var input = Fixture(h, 3600, 600);
        var report = AggregateRun.Run(input, 2);
        Assert.Equal(h, report.StepSeconds);
        Assert.Equal(600 * h, report.Time.Total.LegacyRawQueueSeconds, 7);
        Assert.Equal(0, report.Time.Total.QueueVehicleSeconds, 7);
        Assert.Equal(0, report.Time.Total.HeldEndQueueSeconds, 7);
        Assert.Equal(600, report.Time.Direct, 7);
        Assert.Equal(600, report.Time.SourceAdmitted, 7);
        Assert.Equal(1200, report.Arrivals, 6);
        Assert.Equal(report.Time.Total.RoadVehicleSeconds, report.RoadTime.Sum(), 6);
        Assert.Equal(report.Time.Total.TotalSeconds, report.Time.Bins.Sum(t => t.TotalSeconds), 6);
    }

    [Fact]
    public void Blocked_sources_retain_identity_across_bins_and_cleanup_is_classified()
    {
        var blocked = AggregateRun.Run(Fixture(5, 0, 600), 2);
        Assert.Equal(600, blocked.Queued, 7);
        Assert.Equal(540000, blocked.Time.Total.QueueVehicleSeconds, 6);
        Assert.Equal(2, blocked.Time.BySource.Length);
        Assert.Equal(blocked.Time.Total.QueueVehicleSeconds, blocked.Time.BySource.Sum(t => t.QueueVehicleSeconds), 6);
        var tiny = AggregateRun.Run(Fixture(5, 0, 1e-7), 1);
        Assert.Equal(1e-7, tiny.Time.QueueCleanup, 14);
        Assert.Equal(0, tiny.Queued);
        Assert.Equal(0, tiny.Time.Total.QueueVehicleSeconds);
        Assert.Equal(tiny.Time.Total.LegacyRawQueueSeconds, 5 * tiny.Time.QueueCleanup, 14);
    }

    [Fact]
    public void Empty_slots_do_not_reappear_when_the_other_buffer_is_reused()
    {
        var input = Fixture(5, 3600, 300, oneTick: true);
        var report = AggregateRun.Run(input, 3);
        Assert.False(report.Failed, report.Failure);
        Assert.InRange(report.MaxResidual, 0, 1e-8);
        Assert.Equal(120, report.Arrival(1, 0, 0), 8);
        Assert.Equal(480, report.Arrival(1, 1, 0), 8);
    }

    internal static PhysicalRunInput Fixture(double h, double capacity, double vehicles, bool oneTick = false)
    {
        var length = oneTick ? 100d : 400d;
        var graph = BoulevardGraph.FromDirected(new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, length, 20d, capacity), (1, 0, length, 20d, 3600d) },
            new[] { (0, 0), (1, 1), (2, 0) }, 3, 10, 30);
        var settings = new TrafficSettings();
        var demand = TrafficDemand.Solve(graph, Enumerable.Range(0, 3)
            .Select(i => new TrafficParcel(i, 0, 1, 1, 0, 0, 0)).ToArray(), settings);
        return PhysicalRunInput.Compile(demand, settings, new PhysicalOptions {
            Resolution = new CtmResolution { CellTargetMeters = 400, MaxStepSeconds = h },
            Offers = new[] { new ExogenousOffer(0, 1, true, false, 0, vehicles * 0.4),
                new ExogenousOffer(0, 1, false, false, 1, oneTick ? vehicles : 0),
                new ExogenousOffer(0, 1, false, false, 0, vehicles * 0.6),
                new ExogenousOffer(0, 2, true, false, 0, vehicles) }
        });
    }
}
