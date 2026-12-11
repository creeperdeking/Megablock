using Xunit;

namespace Megablock.Tests;

public partial class StrategicStudyTests
{
    private const double Day = 86400d;

    [Fact]
    public void PointQueueRecovery()
    {
        var load = Until(1800d, 0.8d, 0.2d);
        var slow = PointQueueLaw.Integrate(load, Flat(0.5d), 3600d);
        Assert.Equal("OVERLOADED", slow.Band);
        Near(slow.Peak, 540d, 1e-6);
        Near(slow.Area, 972000d, 1e-4);
        Near(slow.EndQueue, 0d, 1e-6);

        var faster = PointQueueLaw.Integrate(load, Flat(0.7d), 3600d);
        Near(faster.Peak, 180d, 1e-6);
        Near(faster.Area, 194400d, 1e-4);
        Near(1d - faster.Area / slow.Area, 0.8d, 1e-9);

        var inside = PointQueueLaw.Advance(60d, 0.2d, 0.5d, 600d);
        Near(inside.Area, 6000d, 1e-6);
        Near(inside.ClearSeconds, 200d, 1e-9);
        Near(inside.EndQueue, 0d, 1e-9);
        var trapezoid = (60d + 0d) * 600d / 2d;
        Assert.True(inside.Area < trapezoid / 2d);

        var held = PointQueueLaw.Advance(5d, 0.4d, 0.4d, 100d);
        Near(held.EndQueue, 5d, 1e-12);
        Near(held.Area, 500d, 1e-9);
        var empty = PointQueueLaw.Advance(0d, 0.4d, 0.4d, 100d);
        Near(empty.Area, 0d, 1e-12);
        var closed = PointQueueLaw.Advance(1d, 0.5d, 0d, 10d);
        Near(closed.Served, 0d, 1e-12);
        Near(closed.EndQueue, 6d, 1e-12);

        var fraction = PointQueueLaw.Advance(0.3d, 0.1d, 0.25d, 1d);
        Assert.True(fraction.EndQueue >= 0d);
        Assert.True(fraction.Served <= 0.25d + 1e-12);
        Near(fraction.EndQueue + fraction.Served, 0.4d, 1e-12);
    }

    [Fact]
    public void BprAndUniformDelay()
    {
        Assert.Equal(0.15d, VolumeDelay.Alpha);
        Assert.Equal(4d, VolumeDelay.Beta);
        var score = AnalyticalDelay.Bpr(100d, 1d, 1d, 600d);
        Assert.True(score.Defined);
        Assert.False(score.Closed);
        Near(score.ExtraSeconds, 15d, 1e-9);
        Near(score.VehicleSeconds, 9000d, 1e-6);
        var shut = AnalyticalDelay.Bpr(100d, 0d, 1d, 600d);
        Assert.True(shut.Closed);
        Assert.False(shut.Defined);
        Assert.False(double.IsFinite(shut.VehicleSeconds));

        var uniform = AnalyticalDelay.UniformSignalDelay(100d, 0.5d, 0.8d);
        Assert.NotNull(uniform);
        Near(uniform!.Value, 100d * 0.25d / (2d * 0.6d), 1e-12);
        Near(AnalyticalDelay.UniformSignalDelay(80d, 1d, 1d)!.Value, 0d, 1e-12);
        Assert.Null(AnalyticalDelay.UniformSignalDelay(80d, 0.5d, 1.2d));
        Assert.Null(AnalyticalDelay.UniformSignalDelay(80d, 0d, 0.2d));
    }

    [Fact]
    public void SerialPotentialPressure()
    {
        var desired = Until(600d, 1d, 0d);
        var starved = SerialScreen.Evaluate(new[]
        {
            Stage("A", desired, Flat(0.5d)),
            Stage("B", desired, Flat(0.6d)),
        }, 2000d);
        Assert.Contains("potential pressure", starved.Label[1]);
        Assert.True(starved.IndependentArea[1] > 1000d);
        Near(starved.MeteredArea[1], 0d, 1e-4);
        Assert.True(starved.MeteredArea[0] > 1000d);
        Assert.True(starved.RawSum > starved.MeteredSum + 1000d);
        Assert.Contains("must not be summed", starved.Note);

        var relieved = SerialScreen.Evaluate(new[]
        {
            Stage("A", desired, Flat(0.9d)),
            Stage("B", desired, Flat(0.6d)),
        }, 2000d);
        Assert.Equal("active under capacity-constrained propagation", relieved.Label[1]);
        Assert.True(relieved.MeteredArea[1] > 1000d);

        var side = SerialScreen.Evaluate(new[]
        {
            Stage("A", desired, Flat(0.5d)),
            Stage("B", desired, Flat(0.6d), Until(600d, 0.3d, 0d)),
        }, 2000d);
        Assert.Equal("active under capacity-constrained propagation", side.Label[1]);
        Assert.True(side.MeteredArea[1] > 1000d);

        Assert.Equal("STORAGE_UNREPRESENTED", PointQueueLaw.Spill(30d, 0d, 10d));
        Assert.Equal("SPILLBACK_RISK", PointQueueLaw.Spill(5d, 4d, 10d));
        Assert.Equal("WITHIN_STORAGE_SCREEN", PointQueueLaw.Spill(1d, 1d, 10d));
        Assert.Equal("NO_SERVICE_WITH_DEMAND", PointQueueLaw.Band(5d, 0d));
        Assert.Equal("VULNERABLE", PointQueueLaw.Band(1d, 1d));
        Assert.Equal("OVERLOADED", PointQueueLaw.Band(1.1d, 1d));
    }

    [Fact]
    public void FreeFlowPropagation()
    {
        var pulse = new[] { new RateInterval(550d, 650d, 1d) };
        var shifted = RateSegments.Shift(pulse, 700d);
        Near(RateSegments.Integral(pulse, 0d, 600d), 50d, 1e-9);
        Near(RateSegments.Integral(shifted, 0d, 600d), 0d, 1e-9);
        Near(RateSegments.Integral(shifted, 1200d, 1800d), 100d, 1e-9);

        var chain = Chain(27.648d, 27.648d);
        var departure = new[] { new RateInterval(0d, 10d, 1d) };
        var flow = FreeFlowProfile.Propagate(chain, 0, 1, departure, Day);
        Assert.False(flow.Early);
        Near(flow.EarliestSeconds, 55.296d, 1e-9);
        Near(RateSegments.Cumulative(flow.Sink, 55.296d), 0d, 1e-8);
        Near(flow.SinkMass, 10d, 1e-8);
        Near(flow.SinkMass + flow.DirectMass + flow.EndTransitMass + flow.Lost, flow.Offered, 1e-8);
        Assert.True(flow.EarliestSeconds < 600d);

        var diamond = Diamond();
        var split = FreeFlowProfile.Propagate(diamond, 0, 1, new[] { new RateInterval(0d, 100d, 1d) }, Day);
        Assert.False(split.Early);
        Near(split.SinkMass + split.EndTransitMass + split.Lost, split.Offered, 1e-6);
        Assert.True(split.Entry.Count(profile => RateSegments.Integral(profile, 0d, Day) > 1d) >= 2);
    }

    [Fact]
    public void FreeFlowMidnight()
    {
        var graph = Chain(1000d);
        var late = FreeFlowProfile.Propagate(graph, 0, 1, new[] { new RateInterval(86000d, 86100d, 1d) }, Day);
        Near(late.Offered, 100d, 1e-8);
        Near(late.SinkMass, 0d, 1e-8);
        Near(late.EndTransitMass, 100d, 1e-6);
        Assert.False(late.Early);
        Assert.Equal(StudyClaim.ConditionalFreeFlow, late.Claim);
    }

    [Fact]
    public void ProfileFreeFlow()
    {
        var pulse = Run(Corridor(10d, 100d, new[] { new RateInterval(0d, 20d, 0.5d) }, 80d));
        Near(pulse.Arrived, 10d, 1e-8);
        Near(pulse.QueueArea, 0d, 1e-6);
        Near(pulse.TransitExposure, 100d, 1e-6);
        Near(pulse.CumulativeAt(pulse.ArrivalKnots, 9.9d), 0d, 1e-8);
        Near(pulse.CumulativeAt(pulse.ArrivalKnots, 30d), 10d, 1e-7);
        Assert.False(pulse.NegativeStock);
        Near(pulse.Residual, 0d, 1e-8);

        var boulevard = Run(Corridor(27.648d, 100d, new[] { new RateInterval(0d, 60d, 0.5d) }, 200d));
        Near(boulevard.Arrived, 30d, 1e-7);
        Near(boulevard.TransitExposure, 30d * 27.648d, 1e-4);
        Near(boulevard.CumulativeAt(boulevard.ArrivalKnots, 27.6d), 0d, 1e-6);
        Near(boulevard.QueueArea, 0d, 1e-5);
    }

    [Fact]
    public void ProfileChain()
    {
        var tauShort = 50d * 9d / 125d;
        var tauLong = 5000d * 9d / 125d;
        var net = new PointQueueNetwork { Horizon = 400d };
        net.Links.Add(Open(tauShort));
        net.Links.Add(Open(tauLong));
        net.Moves.Add(new PqMove { FromLink = 0, ToLink = 1 });
        net.Moves.Add(new PqMove { FromLink = 1, ToLink = -1 });
        net.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 1d, 1d) } });
        var run = Run(net);
        var earliest = tauShort + tauLong;
        Near(run.CumulativeAt(run.ArrivalKnots, earliest - 1e-4), 0d, 1e-8);
        Near(run.Arrived, 1d, 1e-7);
        Near(run.Residual, 0d, 1e-8);
        Assert.True(earliest < 600d);
        Assert.True(tauShort < 4d);
    }

    [Fact]
    public void ProfileBottleneck()
    {
        var offer = Until(1800d, 0.8d, 0.2d);
        var shifted = RateSegments.Sum(
            RateSegments.Shift(new[] { new RateInterval(0d, 1800d, 0.8d) }, 10d),
            RateSegments.Shift(new[] { new RateInterval(1800d, 3600d, 0.2d) }, 10d));
        var oracle = PointQueueLaw.Integrate(shifted, Flat(0.5d), 4000d);
        Near(PointQueueLaw.Integrate(offer, Flat(0.5d), 4000d).Area, 972000d, 1e-3);

        var net = Corridor(10d, 0.5d, offer, 4000d);
        var run = Run(net);
        Near(run.QueueArea, oracle.Area, 1e-3);
        Near(run.PeakQueue.Max(), oracle.Peak, 1e-4);
        Near(run.Residual, 0d, 1e-6);
        Assert.False(run.NegativeStock);
        Assert.Equal(StudyClaim.ExogenousLegs, run.Claim);

        var shut = Corridor(10d, 0.5d, new[] { new RateInterval(0d, 600d, 1d) }, 2000d);
        shut.Moves[0] = new PqMove
        {
            FromLink = 0,
            ToLink = -1,
            Cap = new[] { new RateInterval(0d, 600d, 0d) },
            OpenCap = 0.5d,
        };
        var closed = Run(shut);
        Near(closed.ClosureServed, 0d, 1e-8);
        Assert.True(closed.Arrived > 1d);
        Near(closed.Residual, 0d, 1e-6);
    }

    [Fact]
    public void ProfileSerialAndMerge()
    {
        var metered = Serial(0.5d, 0.6d, 1d, 0d);
        Assert.True(Queue(metered, 1) > 50d);
        Near(Queue(metered, 2), 0d, 1e-3);

        var exposed = Serial(0.8d, 0.6d, 1d, 0d);
        Assert.True(Queue(exposed, 2) > 20d);

        var side = Serial(0.5d, 0.6d, 1d, 0.3d);
        Assert.True(side.EndQueue[^1] > 10d);

        var shared = new PointQueueNetwork { Horizon = 110d };
        shared.Links.Add(Open(10d));
        shared.Links.Add(Open(10d));
        shared.Links.Add(new PqLink { Tau = 10d, Send = 10d, Receive = 0.5d, Storage = 1e9 });
        shared.Moves.Add(new PqMove { FromLink = 0, ToLink = 2 });
        shared.Moves.Add(new PqMove { FromLink = 1, ToLink = 2 });
        shared.Moves.Add(new PqMove { FromLink = 2, ToLink = -1 });
        shared.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 100d, 0.4d) } });
        shared.Sources.Add(new PqSource { ToLink = 1, Offer = new[] { new RateInterval(0d, 100d, 0.4d) } });
        var compete = Run(shared);
        Near(compete.Served[2], 25d, 1e-4);
        Near(compete.Served[3], 25d, 1e-4);
        Near(compete.Served[2] + compete.Served[3], 50d, 1e-4);
        Near(compete.Residual, 0d, 1e-6);
    }

    [Fact]
    public void ProfileSharedAndSignals()
    {
        var shared = GroupRun(0.4d, 0.4d, 110d);
        Near(shared.Served[2] + shared.Served[3], 40d, 1e-3);
        Near(shared.Served[2], shared.Served[3], 1e-4);

        var separate = GroupRun(0.3d, 0.3d, 110d, splitGroups: true);
        Near(separate.Served[2], 30d, 1e-3);
        Near(separate.Served[3], 30d, 1e-3);

        var closed = GroupRun(0d, 0.4d, 50d, closure: true);
        Near(closed.Served[2] + closed.Served[3], 0d, 1e-6);
    }

    [Fact]
    public void ProfileSplitBlockedAndRing()
    {
        var fork = new PointQueueNetwork { Horizon = 130d };
        fork.Links.Add(new PqLink { Tau = 10d, Send = 10d, Receive = 10d, Storage = 10d });
        fork.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Probability = 0.5d, OpenCap = 0d });
        fork.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Probability = 0.5d, OpenCap = 10d });
        fork.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 100d, 1d) } });
        var blocked = Run(fork);
        Near(blocked.Served[1], 0d, 1e-8);
        Near(blocked.Served[2], 50d, 1e-4);
        Assert.True(blocked.EndQueue[1] > 40d);
        Assert.Contains("STORAGE_UNREPRESENTED", blocked.Flags);
        Assert.Contains("SPILLBACK_OMITTED", blocked.Flags);
        Near(blocked.Residual, 0d, 1e-6);

        var three = new PointQueueNetwork { Horizon = 50d };
        three.Links.Add(Open(10d));
        three.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Probability = 1d / 3d });
        three.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Probability = 1d / 3d });
        three.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Probability = 1d / 3d });
        three.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 30d, 1d) } });
        var split = Run(three);
        Near(split.Served[1] + split.Served[2] + split.Served[3], 30d, 1e-6);
        Near(split.Residual, 0d, 1e-8);

        var ring = new PointQueueNetwork { Horizon = 200d };
        for (var index = 0; index < 3; index++)
            ring.Links.Add(new PqLink { Tau = 10d, Send = 10d, Receive = 10d, Storage = 10d });
        ring.Moves.Add(new PqMove { FromLink = 0, ToLink = 1 });
        ring.Moves.Add(new PqMove { FromLink = 1, ToLink = 2 });
        ring.Moves.Add(new PqMove { FromLink = 2, ToLink = 0 });
        ring.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 20d, 2d) } });
        var loop = Run(ring);
        Assert.False(loop.Partial);
        Near(loop.InTransit + loop.ExitQueue + loop.SourceQueue, 40d, 1e-4);
        Near(loop.Arrived, 0d, 1e-8);
        Assert.True(loop.StorageExceeded);
        Assert.True(loop.Served.Sum() > 40d);
        Near(loop.Residual, 0d, 1e-4);
        Assert.Contains("SPILLBACK_OMITTED", loop.Flags);
        Assert.Contains("VIRTUAL_QUEUE_NOT_OCCUPANCY", loop.Flags);
    }

    [Fact]
    public void ProfileFractionalDrain()
    {
        var tiny = Run(Corridor(5d, 10d, new[] { new RateInterval(0d, 10d, 1e-4) }, 40d));
        Near(tiny.Arrived, 1e-3, 1e-9);
        Assert.True(Math.Abs(tiny.Residual) <= 1e-8);
        Assert.False(tiny.NegativeStock);

        var net = Corridor(10d, 0.5d, new[] { new RateInterval(0d, 100d, 1d) }, 250d);
        net.Moves[0] = new PqMove
        {
            FromLink = 0,
            ToLink = -1,
            Cap = new[] { new RateInterval(0d, 150d, 0.5d), new RateInterval(150d, 400d, 0d) },
            OpenCap = 0d,
        };
        var canceled = Run(net);
        Assert.False(canceled.NegativeStock);
        Assert.InRange(canceled.ExitQueue, 20d, 40d);
        Assert.InRange(canceled.Arrived, 60d, 80d);
        Near(canceled.Residual, 0d, 1e-5);
        Assert.DoesNotContain("DRAIN_MISSED", canceled.Flags);
    }

    [Fact]
    public void ProfileRoundTrip()
    {
        var run = Run(RoundTrip(outboundCap: 10d, returnCap: 10d));
        Assert.Equal(StudyClaim.CompleteDayVirtual, run.Claim);
        Near(run.CumulativeAt(run.HomeKnots, 29.9d), 0d, 1e-8);
        Near(run.Home, 1d, 1e-6);
        Near(run.Parked, 0d, 1e-6);
        Near(run.ExitQueue + run.SourceQueue + run.InTransit, 0d, 1e-5);
        Near(run.Residual, 0d, 1e-6);
        Assert.False(run.NegativeStock);

        var trapped = Run(RoundTrip(outboundCap: 0d, returnCap: 10d));
        Near(trapped.Home, 0d, 1e-8);
        Near(trapped.Parked, 0d, 1e-6);
        Assert.True(trapped.ExitQueue > 0.9d);

        var stuckReturn = Run(RoundTrip(outboundCap: 10d, returnCap: 0d));
        Near(stuckReturn.Home, 0d, 1e-8);
        Assert.True(stuckReturn.ExitQueue + stuckReturn.SourceQueue > 0.9d);
        Near(stuckReturn.Residual, 0d, 1e-5);
    }

    [Fact]
    public void HoldoutAndRanking()
    {
        var desired = Until(600d, 1d, 0d);
        var upstream = PointQueueLaw.Integrate(desired, Flat(0.2d), 4000d);
        var merge = PointQueueLaw.Integrate(new[] { new RateInterval(0d, 600d, 2d) }, Flat(0.5d), 4000d);
        Assert.True(merge.Area > upstream.Area);
        var meteredIn = RateSegments.Sum(upstream.Discharge, upstream.Discharge);
        var meteredMerge = PointQueueLaw.Integrate(meteredIn, Flat(0.5d), 4000d);
        var relievedMerge = PointQueueLaw.Integrate(meteredIn, Flat(0.6d), 4000d);
        Near(meteredMerge.Area, 0d, 1e-3);
        Near(relievedMerge.Area, 0d, 1e-3);
        var widerUpstream = PointQueueLaw.Integrate(desired, Flat(0.35d), 4000d);
        Assert.True(upstream.Area - widerUpstream.Area > 1000d);

        var north = Run(Corridor(10d, 0.4d, desired, 800d));
        var northWider = Run(Corridor(10d, 0.6d, desired, 800d));
        var south = Run(Corridor(10d, 2d, desired, 800d));
        var southWider = Run(Corridor(10d, 2.4d, desired, 800d));
        Assert.True(north.QueueArea > 1000d);
        Near(south.QueueArea, 0d, 1e-4);
        Assert.True(north.QueueArea - northWider.QueueArea > 1000d);
        Near(south.QueueArea - southWider.QueueArea, 0d, 1e-4);
    }

    [Fact]
    public void ResourceCatalogAndBinding()
    {
        var (graph, incoming, _, _) = TrafficFixtures.SignalArms();
        var junctions = IntersectionModel.Build(graph);
        var green = Enumerable.Repeat(0.4d, graph.Links.Length).ToArray();
        var resources = ResourceCatalog.Compile(graph, junctions, green, green);
        Assert.Equal(resources.Length, resources.Select(item => item.Id).Distinct().Count());
        var send = resources.Single(item => item.Id == "link-send:" + incoming);
        Near(send.Rate, graph.Links[incoming].CapacityPerHour / 3600d, 1e-9);
        var leftRate = resources.Single(item => item.Id == "left:" + incoming);
        var throughRate = resources.Single(item => item.Id == "through:" + incoming);
        Near(leftRate.Rate, 0.2d, 1e-12);
        Near(throughRate.Rate, 0.4d, 1e-12);
        Assert.True(resources.Count(item => item.Kind == "approach-left") >= 2);
        Assert.Contains(resources, item => item.Kind == "link-entrance");

        Assert.Equal("LOCAL_SERVICE", BindingClassifier.Classify(
            new BindingSample(2d, 2d, 0.4d, 0.4d, 1d, false, true, 2d)));
        Assert.Equal("DOWNSTREAM_RECEIVING", BindingClassifier.Classify(
            new BindingSample(2d, 2d, 2d, 0.3d, 0d, false, true, 2d)));
        Assert.Equal("UPSTREAM_STARVED", BindingClassifier.Classify(
            new BindingSample(0.1d, 0.1d, 0.1d, 0.1d, 1d, false, true, 2d)));
        Assert.Equal("CLOSED", BindingClassifier.Classify(
            new BindingSample(1d, 1d, 0d, 0d, 0d, true, true, 1d)));
        Assert.Equal("MIXED", BindingClassifier.Classify(
            new BindingSample(2d, 2d, 0.5d, 0.1d, 0d, false, true, 2d)));
        Assert.Equal("UNRESOLVED", BindingClassifier.Classify(
            new BindingSample(0d, 0d, 0d, 0d, 0d, false, false, 0d)));
    }

    [Fact]
    public void StudyHashAndMetropolitanGap()
    {
        var first = new Dictionary<string, double?> { ["b"] = 1d, ["a"] = null };
        var second = new Dictionary<string, double?> { ["a"] = null, ["b"] = 1d };
        Assert.Equal(StudyHash.Numeric(first), StudyHash.Numeric(second));
        Assert.NotEqual(StudyHash.Numeric(first), StudyHash.Numeric(new Dictionary<string, double?> { ["a"] = 0d, ["b"] = 1d }));
        Assert.Equal("NOT_MEASURED", StudyHash.Format(null));

        var manifest = File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs/traffic/validation/strategic/manifest.json"));
        Assert.Contains("\"metropolitanCausality\": \"NOT_MEASURED\"", manifest);
        Assert.Contains("archive/traffic-ltm10-stage6e-reference", manifest);
        Assert.Contains("ea14c74a99e3e7c7352d0d5207b1a1490a1e7610", manifest);
        Assert.DoesNotContain("\"cityDelayError\"", manifest);
    }

    private static ProfileRun Run(PointQueueNetwork network)
    {
        var result = network.Run();
        Assert.False(result.Partial);
        Assert.False(result.NegativeStock);
        return result;
    }

    private static PointQueueNetwork Corridor(double tau, double cap, RateInterval[] offer, double horizon)
    {
        var network = new PointQueueNetwork { Horizon = horizon };
        network.Links.Add(Open(tau));
        network.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, OpenCap = cap });
        network.Sources.Add(new PqSource { ToLink = 0, Offer = offer });
        return network;
    }

    private static PqLink Open(double tau) => new() { Tau = tau, Send = 100d, Receive = 100d, Storage = 1e9 };

    private static ProfileRun Serial(double capA, double capB, double demand, double side)
    {
        var network = new PointQueueNetwork { Horizon = 700d };
        network.Links.Add(Open(10d));
        network.Links.Add(Open(10d));
        network.Moves.Add(new PqMove { FromLink = 0, ToLink = 1, OpenCap = capA });
        network.Moves.Add(new PqMove { FromLink = 1, ToLink = -1, OpenCap = capB });
        network.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 600d, demand) } });
        if (side > 0d)
            network.Sources.Add(new PqSource { ToLink = 1, Offer = new[] { new RateInterval(0d, 600d, side) } });
        return Run(network);
    }

    private static double Queue(ProfileRun run, int lane) => run.EndQueue[lane];

    private static ProfileRun GroupRun(double first, double second, double horizon, bool splitGroups = false, bool closure = false)
    {
        var network = new PointQueueNetwork { Horizon = horizon };
        network.Links.Add(Open(10d));
        network.Links.Add(Open(10d));
        network.Groups.Add(new PqGroup
        {
            OpenCap = closure ? 0.4d : first,
            Cap = closure ? new[] { new RateInterval(0d, 50d, 0d) } : Array.Empty<RateInterval>(),
        });
        if (splitGroups)
            network.Groups.Add(new PqGroup { OpenCap = second });
        network.Moves.Add(new PqMove { FromLink = 0, ToLink = -1, Group = 0 });
        network.Moves.Add(new PqMove { FromLink = 1, ToLink = -1, Group = splitGroups ? 1 : 0 });
        network.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 100d, 0.5d) } });
        network.Sources.Add(new PqSource { ToLink = 1, Offer = new[] { new RateInterval(0d, 100d, 0.5d) } });
        return Run(network);
    }

    private static PointQueueNetwork RoundTrip(double outboundCap, double returnCap)
    {
        var network = new PointQueueNetwork { Horizon = 80d };
        network.Links.Add(Open(10d));
        network.Links.Add(Open(10d));
        network.Sources.Add(new PqSource { ToLink = 0, Offer = new[] { new RateInterval(0d, 1d, 1d) } });
        network.Sources.Add(new PqSource { ToLink = 1, Endogenous = true });
        network.Moves.Add(new PqMove
        {
            FromLink = 0,
            ToLink = -1,
            OpenCap = outboundCap,
            Sink = SinkKind.Activity,
            ReturnSource = 1,
            CreditDelay = 10d,
        });
        network.Moves.Add(new PqMove { FromLink = 1, ToLink = -1, OpenCap = returnCap, Sink = SinkKind.Home });
        return network;
    }

    private static SerialStage Stage(string id, RateInterval[] demand, RateInterval[] service, RateInterval[]? side = null) =>
        new() { Id = id, Demand = demand, Service = service, Side = side ?? Array.Empty<RateInterval>() };

    private static RateInterval[] Flat(double rate) => new[] { new RateInterval(0d, 100000d, rate) };

    private static RateInterval[] Until(double seconds, double first, double later) => new[]
    {
        new RateInterval(0d, seconds, first),
        new RateInterval(seconds, seconds + 100000d, later),
    };

    private static BoulevardGraph Chain(params double[] seconds)
    {
        var nodes = Enumerable.Range(0, seconds.Length + 1).Select(index => ((double)index, 0d)).ToArray();
        var edges = new (int From, int To, double LengthMeters, double SpeedMps, double CapacityPerHour)[seconds.Length];
        for (var index = 0; index < seconds.Length; index++)
            edges[index] = (index, index + 1, seconds[index] * 10d, 10d, 3600d);
        return BoulevardGraph.FromDirected(nodes, edges, new[] { (0, 0), (1, seconds.Length) }, 2, 0d, 0d);
    }

    private static BoulevardGraph Diamond()
    {
        var edges = new (int, int, double, double, double)[]
        {
            (0, 1, 200d, 20d, 3600d),
            (1, 3, 200d, 20d, 3600d),
            (0, 2, 200d, 20d, 3600d),
            (2, 3, 200d, 20d, 3600d),
        };
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 1d), (1d, -1d), (2d, 0d) },
            edges,
            new[] { (0, 0), (1, 3) },
            2, 0d, 0d);
    }

    private static void Near(double actual, double expected, double tolerance) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance,
            $"expected {expected} ± {tolerance}, got {actual}");
}
