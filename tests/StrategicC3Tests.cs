using Xunit;

namespace Megablock.Tests;

public partial class StrategicStudyTests
{
    [Fact]
    public void C3FreeFlowKeepsContinuousTime()
    {
        var speed = 50d / 3.6;
        var input = CompileOffers(Chain(2, 384d, speed, 10000d), new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) });
        var tau = input.Demand.Graph.Links[0].TimeSeconds + input.Demand.Graph.Links[1].TimeSeconds;
        Near(tau, 55.296, 1e-6);
        var rates = BlankRates(input);
        rates[OutboundQueue(input)] = new[] { new RateInterval(100d, 160d, 1d) };
        var flow = StrategicC3.Estimate(input, new StrategicC3Options
        {
            SourceRates = rates,
            HorizonSeconds = 1000d,
            Passes = 2,
        });
        Assert.Equal("COMPLETED", flow.Status);
        Assert.Contains("ESTIMATOR", flow.Flags);
        Near(flow.Arrived, 60d, 1e-6);
        Near(flow.EarliestArrival, 100d + tau, 1e-3);
        Near(flow.LatestArrival, 160d + tau, 1e-3);
        Near(flow.Exposure, 60d * tau, 1e-2);
        Assert.True(flow.Incomplete < 1e-6);

        var late = CompileOffers(Chain(1, 1000d, 1d, 10000d), new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) });
        var lateRates = BlankRates(late);
        lateRates[OutboundQueue(late)] = new[] { new RateInterval(86000d, 86100d, 1d) };
        var held = StrategicC3.Estimate(late, new StrategicC3Options { SourceRates = lateRates, HorizonSeconds = 86400d, Passes = 1 });
        Assert.Equal("COMPLETED", held.Status);
        Near(held.Arrived, 0d, 1e-6);
        Near(held.Incomplete, 100d, 1e-4);
        Assert.True(double.IsPositiveInfinity(held.EarliestArrival));

        var split = CompileOffers(EqualDiamond(), new[] { new ExogenousOffer(0, 1, true, false, 0, 100d) });
        var both = StrategicC3.Estimate(split, new StrategicC3Options { HorizonSeconds = 2000d, Passes = 1 });
        Assert.Equal("COMPLETED", both.Status);
        var branch = new[] { both.LinkVolume[2], both.LinkVolume[3] };
        Assert.True(branch[0] > 20d && branch[1] > 20d,
            $"branch volumes {branch[0]:0.###} and {branch[1]:0.###}, queues {split.Queues.Length}");
        Near(branch[0] + branch[1], 100d, 1d);
    }

    [Fact]
    public void C3PointQueueMatchesTheContinuousOracle()
    {
        var baseline = QueueCase(1800d);
        var rates = BlankRates(baseline);
        rates[OutboundQueue(baseline)] = new[]
        {
            new RateInterval(0d, 1800d, 0.8d),
            new RateInterval(1800d, 3600d, 0.2d),
        };
        var options = new StrategicC3Options { SourceRates = rates, HorizonSeconds = 20000d, Passes = 3 };
        var result = StrategicC3.Estimate(baseline, options);
        Assert.Equal("COMPLETED", result.Status);
        var excess = result.Exposure - result.FreeFlowExposure;
        Near(excess, 972000d, 50d);
        Near(result.QueueArea, 972000d, 50d);
        Near(result.MaxBacklog, 540d, 1e-3);
        Near(result.Arrived, 1800d, 1e-4);
        Assert.True(result.Residual <= Math.Max(1e-7, 1e-10 * result.Offered));

        var faster = QueueCase(2520d);
        var improved = StrategicC3.Estimate(faster, options);
        Near(improved.Exposure - improved.FreeFlowExposure, 194400d, 50d);
        var restored = StrategicC3.Estimate(baseline, options);
        Near(restored.Exposure, result.Exposure, 1e-4);

        var seeded = StrategicC3.Estimate(baseline, new StrategicC3Options
        {
            SourceRates = Seed(baseline, new RateInterval(0d, 2000d, 0.2d)),
            SourceBacklog = SeedBacklog(baseline, 60d),
            HorizonSeconds = 4000d,
            Passes = 2,
        });
        Assert.Equal("COMPLETED", seeded.Status);
        Near(seeded.QueueArea, 6000d, 1d);
        Near(seeded.MaxBacklog, 60d, 1e-6);
    }

    [Fact]
    public void C3MeteringRanksTheUpstreamCap()
    {
        var pulse = new[] { new RateInterval(0d, 1800d, 1d) };
        var raw = SerialRun(1800d, 2160d, pulse, passes: 1, join: 0d);
        var metered = SerialRun(1800d, 2160d, pulse, passes: 3, join: 0d);
        Assert.True(raw.Status == "COMPLETED", Describe(raw));
        Assert.True(metered.Status == "COMPLETED", Describe(metered));
        Assert.True(raw.LinkPeak[2] > 50d, $"raw downstream peak {raw.LinkPeak[2]:0.###}");
        Assert.True(metered.LinkPeak[2] < 1d, $"metered downstream peak {metered.LinkPeak[2]:0.###}");
        Assert.True(metered.LinkPeak[0] + metered.LinkPeak[1] > 100d);

        var wasted = SerialRun(1800d, 2880d, pulse, passes: 3, join: 0d);
        var useful = SerialRun(2880d, 2160d, pulse, passes: 3, join: 0d);
        var baseWait = metered.Exposure - metered.FreeFlowExposure;
        var wastedWait = wasted.Exposure - wasted.FreeFlowExposure;
        var usefulWait = useful.Exposure - useful.FreeFlowExposure;
        Assert.True(Math.Abs(wastedWait - baseWait) < 0.05d * baseWait, $"downstream relief {wastedWait:0} vs base {baseWait:0}");
        Assert.True(usefulWait < baseWait * 0.9d, $"upstream relief {usefulWait:0} vs base {baseWait:0}");
        Assert.True(usefulWait < wastedWait);

        var joined = SerialRun(1800d, 2160d, pulse, passes: 3, join: 0.3d);
        Assert.True(joined.LinkPeak[3] > 20d, $"joined approach peak {joined.LinkPeak[3].ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        Assert.True(metered.LinkPeak[3] < 1d);
        var undone = SerialRun(1800d, 2160d, pulse, passes: 3, join: 0d);
        Near(undone.Exposure, metered.Exposure, 1e-3);
    }

    [Fact]
    public void C3SharesOneCapAndHonorsClosure()
    {
        var input = CompileOffers(Chain(1, 400d, 40d, 1800d), new[]
        {
            new ExogenousOffer(0, 1, true, false, 0, 1d),
            new ExogenousOffer(0, 1, true, true, 0, 1d),
        });
        var outbound = Array.FindIndex(input.Queues.ToArray(), queue => queue.Leg == 0);
        var returning = Array.FindIndex(input.Queues.ToArray(), queue => queue.Leg == 1);
        Assert.True(outbound >= 0 && returning >= 0);
        var rates = BlankRates(input);
        rates[outbound] = new[] { new RateInterval(0d, 600d, 0.4d) };
        rates[returning] = new[] { new RateInterval(0d, 600d, 0.4d) };
        var shared = StrategicC3.Estimate(input, new StrategicC3Options { SourceRates = rates, HorizonSeconds = 4000d, Passes = 3 });
        Assert.Equal("COMPLETED", shared.Status);
        Near(shared.Arrived, 480d, 1e-3);
        Assert.InRange(shared.QueueArea, 80000d, 100000d);

        var (graph, incoming, _, _) = TrafficFixtures.SignalArms();
        var greens = new GreenPatch[TrafficSettings.Steps];
        for (var bin = 0; bin < greens.Length; bin++)
            greens[bin] = new GreenPatch(incoming, bin, 0d, 0d);
        var closedInput = CompileOffers(graph, new[] { new ExogenousOffer(0, 1, true, false, 0, 10d) }, greens);
        var closedRates = BlankRates(closedInput);
        var closedQueue = OutboundQueue(closedInput);
        closedRates[closedQueue] = new[] { new RateInterval(0d, 600d, 1d) };
        var closed = StrategicC3.Estimate(closedInput, new StrategicC3Options
        {
            SourceRates = closedRates,
            HorizonSeconds = 3600d,
            Passes = 2,
        });
        Assert.True(closed.Arrived < 1e-3, $"{closed.Status} {closed.Reason} arrived {closed.Arrived:0.######}");
        Assert.True(closed.Unresolved > 100d);
        Assert.Contains("UNRESOLVED_AT_HORIZON", closed.Flags);
    }

    [Fact]
    public void C3FlagsSpillbackWithoutModelingIt()
    {
        var pulse = new[] { new RateInterval(0d, 600d, 1d) };
        var shortRoad = StorageRun(20d, pulse);
        var longRoad = StorageRun(5000d, pulse);
        Assert.True(shortRoad.SpillbackRisk, $"short peak {shortRoad.MaxBacklog:0.###}");
        Assert.False(longRoad.SpillbackRisk, $"long peak {longRoad.MaxBacklog:0.###}");
        var shortWait = shortRoad.Exposure - shortRoad.FreeFlowExposure;
        var longWait = longRoad.Exposure - longRoad.FreeFlowExposure;
        Near(shortWait, longWait, Math.Max(1d, 0.02d * longWait));
        Assert.Contains("NO_SPILLBACK", shortRoad.Flags);
        Assert.True(shortRoad.Arrived > 100d);

        var loaded = CompileOffers(Relief(), new[] { new ExogenousOffer(0, 1, true, false, 0, 600d) });
        var split = StrategicC3.Estimate(loaded, new StrategicC3Options { HorizonSeconds = 8000d, Passes = 2 });
        Assert.Equal("COMPLETED", split.Status);
        Assert.True(split.SpillbackRisk);
        Assert.True(split.LinkVolume[1] > 50d && split.LinkVolume[3] > 50d,
            $"relief volumes {split.LinkVolume[1]:0.###} and {split.LinkVolume[3]:0.###}");
    }

    [Fact]
    public void C3ManifestStaysAnEstimator()
    {
        var text = File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs/traffic/validation/strategic/c3-manifest.json"));
        Assert.Contains("\"estimator\": true", text);
        Assert.Contains("NO_SPILLBACK", text);
        Assert.DoesNotContain("PHYSICAL_LOADER", text);
        Assert.DoesNotContain("cityDelayError", text);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var recommendation = doc.RootElement.GetProperty("recommendation").GetString();
        Assert.Contains(recommendation, new[]
        {
            "NOT_MEASURED",
            "C3_PROMISING",
            "C3_FAST_ACCURACY_RISK",
            "C3_COMPUTATION_FEASIBLE_REFERENCE_PENDING",
            "C3_PERFORMANCE_LIMITED",
            "C3_HARD_GATE_FAILED",
        });
    }

    [Fact]
    public void C3CreditsFollowArrivals()
    {
        var shifted = StrategicC3.ShiftCredits(new[] { 0d, 2d, 0d, 3d }, 1);
        Assert.Equal(new[] { 0d, 0d, 2d, 0d }, shifted);
        var wrapped = StrategicC3.ShiftCredits(new[] { 4d, 0d, 0d, 0d }, 0);
        Assert.Equal(4d, wrapped[0]);
        var blocked = StrategicC3.ShiftCredits(new[] { 0d, 0d, 0d, 5d }, 2);
        Assert.Equal(0d, blocked.Sum());

        var input = CompileOffers(Chain(1, 400d, 40d, 1800d), new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) });
        var rates = Seed(input, new RateInterval(0d, 600d, 1d));
        var open = StrategicC3.Estimate(input, new StrategicC3Options { SourceRates = rates, HorizonSeconds = 4000d, Passes = 2 });
        Assert.True(open.Arrived > 100d);
        var funded = StrategicC3.ShiftCredits(new[] { open.Arrived, 0d, 0d }, 1);
        Assert.Equal(0d, funded[0]);
        Assert.Equal(open.Arrived, funded[1], 3);

        var none = StrategicC3.ShiftCredits(new[] { 0d, 0d, 0d }, 1);
        Assert.Equal(0d, none.Sum());
    }

    private static string Describe(StrategicC3Result result) =>
        $"{result.Status} {result.Reason} residual {result.Residual:0.######} neg {result.NegativeDelay} closed {result.ClosedPassage} offered {result.Offered:0.###} arrived {result.Arrived:0.###} incomplete {result.Incomplete:0.###} unresolved {result.Unresolved:0.###}";

    private static StrategicC3Result SerialRun(double upstreamPerHour, double downstreamPerHour, RateInterval[] pulse, int passes, double join)
    {
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (3d, 0d), (2d, 1d) },
            new[]
            {
                (0, 1, 40d, 40d, 100000d),
                (1, 2, 40d, 40d, upstreamPerHour),
                (2, 3, 40d, 40d, downstreamPerHour),
                (4, 2, 40d, 40d, 100000d),
            },
            new[] { (0, 0), (1, 3), (2, 4) },
            3, 0d, 0d);
        var offers = join > 0d
            ? new[] { new ExogenousOffer(0, 1, true, false, 0, 1d), new ExogenousOffer(2, 1, true, false, 0, 1d) }
            : new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) };
        var input = CompileOffers(graph, offers);
        var rates = BlankRates(input);
        var main = QueueFrom(input, 0, 1);
        Assert.True(main >= 0, "missing upstream queue");
        rates[main] = pulse;
        if (join > 0d)
        {
            var side = QueueFrom(input, 4, 2);
            Assert.True(side >= 0, "missing joining queue");
            rates[side] = new[] { new RateInterval(pulse[0].Start, pulse[0].End, join) };
        }

        return StrategicC3.Estimate(input, new StrategicC3Options
        {
            SourceRates = rates,
            HorizonSeconds = 20000d,
            Passes = passes,
        });
    }

    private static StrategicC3Result StorageRun(double length, RateInterval[] pulse)
    {
        var input = CompileOffers(Chain(1, length, 10d, 720d), new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) });
        return StrategicC3.Estimate(input, new StrategicC3Options
        {
            SourceRates = Seed(input, pulse[0]),
            HorizonSeconds = 8000d,
            Passes = 3,
        });
    }

    private static BoulevardGraph EqualDiamond()
    {
        var speed = 50d / 3.6;
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 1d), (1d, -1d), (2d, 0d) },
            new[]
            {
                (0, 1, 384d, speed, 10000d),
                (0, 2, 384d, speed, 10000d),
                (1, 3, 384d, speed, 10000d),
                (2, 3, 384d, speed, 10000d),
            },
            new[] { (0, 0), (1, 3) },
            2, 0d, 0d);
    }

    private static BoulevardGraph Relief()
    {
        var speed = 10d;
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 1d), (1d, -1d), (2d, 0d) },
            new[]
            {
                (0, 1, 100d, speed, 100000d),
                (1, 3, 20d, speed, 720d),
                (0, 2, 100d, speed, 100000d),
                (2, 3, 2000d, 1000d, 100000d),
            },
            new[] { (0, 0), (1, 3) },
            2, 0d, 0d);
    }

    private static PhysicalRunInput QueueCase(double capacityPerHour) =>
        CompileOffers(Chain(1, 400d, 40d, capacityPerHour), new[] { new ExogenousOffer(0, 1, true, false, 0, 1d) });

    private static RateInterval[][] BlankRates(PhysicalRunInput input)
    {
        var rates = new RateInterval[input.Queues.Length][];
        for (var index = 0; index < rates.Length; index++)
            rates[index] = Array.Empty<RateInterval>();
        return rates;
    }

    private static RateInterval[][] Seed(PhysicalRunInput input, RateInterval piece)
    {
        var rates = BlankRates(input);
        rates[OutboundQueue(input)] = new[] { piece };
        return rates;
    }

    private static double[] SeedBacklog(PhysicalRunInput input, double vehicles)
    {
        var backlog = new double[input.Queues.Length];
        backlog[OutboundQueue(input)] = vehicles;
        return backlog;
    }

    private static int OutboundQueue(PhysicalRunInput input)
    {
        var queue = Array.FindIndex(input.Queues.ToArray(), item => item.Leg == 0);
        Assert.True(queue >= 0);
        return queue;
    }

    private static int QueueFrom(PhysicalRunInput input, int from, int to)
    {
        for (var index = 0; index < input.Queues.Length; index++)
        {
            var link = input.Demand.Graph.Links[input.Queues[index].Link];
            if (link.From == from && link.To == to && input.Queues[index].Leg == 0)
                return index;
        }

        return -1;
    }
}
