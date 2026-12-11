using Xunit;

namespace Megablock.Tests;

public partial class StrategicStudyTests
{
    [Fact]
    public void MetropolitanTwoLinkDelay()
    {
        var speed = 50d / 3.6;
        var input = CompileOffers(Chain(2, 384d, speed, 10000d), new[] { new ExogenousOffer(0, 1, true, false, 0, 10d) });
        var tau = input.Demand.Graph.Links[0].TimeSeconds + input.Demand.Graph.Links[1].TimeSeconds;
        var load = CityPointQueue.Load(input);
        Conserved(load);
        Near(load.EarliestArrival, tau, 1e-6);
        Near(load.Arrived, 10d, 1e-6);
        Near(load.OfferedRoad, 10d, 1e-6);
        Near(load.Exposure, 10d * tau, 1e-3);
        Assert.True(load.VirtualWait < 1e-3);
        Assert.Contains("Not a 600", load.MixPolicy);

        var free = StudyCase.FreeFlow(input, 1d, 86400d, 30d);
        Assert.Equal("COMPLETED", free.Status);
        Near(free.EarliestArrival, tau, 1e-6);
        Near(free.Arrived, 10d, 1e-4);
        Near(free.Exposure, 10d * tau, 1e-2);

        double? first = null;
        var run = new MulticommodityLtmRun(input, new LtmOptions
        {
            Bins = 4,
            StepCap = 10d,
            Observe = e =>
            {
                if (first == null && e.Kind == BoundaryKind.Arrival && e.Vehicles > 1e-8)
                    first = e.EndSeconds;
            },
        });
        while (run.Advance()) { }
        var report = run.Finish();
        Assert.False(report.Failed);
        Assert.NotNull(first);
        Assert.True(Math.Abs(first!.Value - tau) <= report.StepSeconds + 1e-6,
            $"D first arrival {first.Value:0.###} s, free-flow {tau:0.###} s, step {report.StepSeconds:0.###} s");
        Near(report.Arrivals, 10d, 1e-4);
        Assert.True(Math.Abs(report.Residual) <= 1e-6);
    }

    [Fact]
    public void MetropolitanSharedLegsAndDrain()
    {
        var input = CompileOffers(Chain(1, 10d, 10d, 1800d), new[]
        {
            new ExogenousOffer(0, 1, true, false, 0, 1d),
            new ExogenousOffer(0, 1, true, true, 0, 1d),
        });
        var outbound = Array.FindIndex(input.Queues.ToArray(), queue => queue.Leg == 0);
        var returning = Array.FindIndex(input.Queues.ToArray(), queue => queue.Leg == 1);
        Assert.True(outbound >= 0 && returning >= 0);
        var rates = new RateInterval[input.Queues.Length][];
        for (var index = 0; index < rates.Length; index++)
            rates[index] = Array.Empty<RateInterval>();
        rates[outbound] = new[] { new RateInterval(0d, 100d, 0.4d) };
        rates[returning] = new[] { new RateInterval(0d, 100d, 0.4d) };
        var shared = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 400d, SourceRates = rates });
        Conserved(shared);
        Near(shared.OfferedByBucket[0], 40d, 1e-6);
        Near(shared.OfferedByBucket[1], 40d, 1e-6);
        Near(shared.ArrivedByBucket[0], 40d, 1e-3);
        Near(shared.ArrivedByBucket[1], 40d, 1e-3);
        Near(shared.SourceArea[outbound], 1200d, 20d);
        Near(shared.SourceArea[returning], 1200d, 20d);
        Assert.True(shared.VirtualWait < 5d);

        var drainRates = new RateInterval[input.Queues.Length][];
        for (var index = 0; index < drainRates.Length; index++)
            drainRates[index] = Array.Empty<RateInterval>();
        drainRates[outbound] = new[] { new RateInterval(0d, 100d, 1d) };
        var drain = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 600d, SourceRates = drainRates });
        Conserved(drain);
        Near(drain.OfferedRoad, 100d, 1e-6);
        Near(drain.Arrived, 100d, 1e-3);
        Near(drain.SourceWait, 5000d, 30d);
        Assert.True(drain.BinSource[0] < 0.1d);
    }

    [Fact]
    public void MetropolitanClosureLateAndCycle()
    {
        var arms = TrafficFixtures.SignalArms();
        var greens = Enumerable.Range(0, TrafficSettings.Steps)
            .Select(bin => new GreenPatch(arms.Incoming, bin, 0d, 0d)).ToArray();
        var closed = CompileOffers(arms.Graph, new[] { new ExogenousOffer(0, 1, true, false, 0, 30d) }, greens);
        var held = CityPointQueue.Load(closed, new StudyLoadOptions { HorizonSeconds = 1200d });
        Conserved(held);
        Near(held.OfferedRoad, 30d, 1e-4);
        Assert.True(held.Arrived < 1e-4);
        Assert.True(held.VirtualWaiting > 20d);

        var late = CompileOffers(Chain(1, 10000d, 10d, 10000d), new[] { new ExogenousOffer(0, 1, true, false, 143, 5d) });
        var pending = CityPointQueue.Load(late);
        Conserved(pending);
        Near(pending.OfferedRoad, 5d, 1e-6);
        Assert.True(pending.Arrived < 1e-6);
        Assert.True(pending.Transit > 1d);

        var both = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 100d, 10d, 10000d), (1, 0, 100d, 10d, 10000d) },
            new[] { (0, 0), (1, 1) },
            2, 0, 0);
        var cycle = CompileOffers(both, new[]
        {
            new ExogenousOffer(0, 1, true, false, 0, 4d),
            new ExogenousOffer(1, 0, true, false, 0, 6d),
        });
        var round = CityPointQueue.Load(cycle, new StudyLoadOptions { HorizonSeconds = 2000d });
        Conserved(round);
        Near(round.Arrived, 10d, 1e-4);
        Assert.True(round.MaxSameTime < 10000);
        Assert.Equal(0, round.Unrouted);
    }

    [Fact]
    public void MetropolitanScaleDeterminismAndGuard()
    {
        var input = CompileOffers(Chain(2, 384d, 50d / 3.6, 10000d), new[] { new ExogenousOffer(0, 1, true, false, 0, 10d) });
        var full = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 2000d });
        var again = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 2000d });
        var quarter = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 2000d, DemandScale = 0.25d });
        Conserved(full);
        Near(again.Arrived, full.Arrived, 1e-9);
        Near(again.Exposure, full.Exposure, 1e-6);
        Assert.Equal(full.PoppedEvents, again.PoppedEvents);
        Near(quarter.Arrived, full.Arrived * 0.25d, 1e-6);
        var mass = StudyCase.BucketMass(input, 1d);
        var scaled = StudyCase.BucketMass(input, 0.25d);
        Near(scaled[0], mass[0] * 0.25d, 1e-9);

        var stopped = CityPointQueue.Load(input, new StudyLoadOptions { HorizonSeconds = 2000d, EventLimit = 5 });
        Assert.Equal("ABORTED_EVENT_LIMIT", stopped.Status);
        Assert.True(stopped.CutoffSeconds < 2000d);

        var manifest = File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs/traffic/validation/strategic/metropolitan-manifest.json"));
        Assert.Contains("\"reviewSeconds\": 120", manifest);
        Assert.Contains("\"abortSeconds\": 300", manifest);
        Assert.Contains("\"indexedBytes\": 536870912", manifest);
        Assert.Contains("\"workingSetBytes\": 1610612736", manifest);
        Assert.Contains("\"eventLimit\": 100000000", manifest);
        Assert.Contains("\"noProgressRounds\": 10000", manifest);
        Assert.Contains("\"dAbortSeconds\": 1200", manifest);
        Assert.Contains("Not a 600 s frozen mix", manifest);
        Assert.Contains("\"metropolitanCausality\": \"NOT_MEASURED\"", manifest);
        Assert.Contains("NO_SPILLBACK", manifest);
        Assert.DoesNotContain("cityDelayError", manifest);
    }

    private static PhysicalRunInput CompileOffers(BoulevardGraph graph, ExogenousOffer[] offers, GreenPatch[]? greens = null)
    {
        var settings = new TrafficSettings();
        var parcels = Enumerable.Range(0, graph.Gates.Length)
            .Select(index => new TrafficParcel(index, 0, 1, 1, 0, 0, 0)).ToArray();
        var demand = TrafficDemand.Solve(graph, parcels, settings);
        var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions
        {
            Offers = offers,
            Greens = greens ?? Array.Empty<GreenPatch>(),
        });
        Assert.Null(input.Failure);
        return input;
    }

    private static BoulevardGraph Chain(int links, double length, double speed, double capacity) =>
        BoulevardGraph.FromDirected(
            Enumerable.Range(0, links + 1).Select(index => ((double)index, 0d)).ToArray(),
            Enumerable.Range(0, links).Select(index => (index, index + 1, length, speed, capacity)).ToArray(),
            new[] { (0, 0), (1, links) },
            2, 0d, 0d);

    private static void Conserved(StudyLoadResult result)
    {
        Assert.False(result.NegativeStock, result.Reason);
        Assert.Equal("COMPLETED", result.Status);
        var tolerance = Math.Max(1e-7, 1e-10 * Math.Abs(result.OfferedRoad));
        Assert.InRange(result.Residual, 0d, tolerance);
        Assert.InRange(result.MaxGrantExcess, 0d, 1e-6);
    }
}
