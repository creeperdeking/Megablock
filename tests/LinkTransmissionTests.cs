using Xunit;

namespace Megablock.Tests;

public class LinkTransmissionTests
{
    private const double Analytical = 1e-9;

    [Fact]
    public void The_boulevard_triangle_keeps_capacity_and_derives_the_wave()
    {
        var speed = 50d / 3.6d;
        var jam = 0.28d;
        var capacity = 1d;
        var wave = capacity / (jam - capacity / speed);
        var diagram = LinkDiagram.Boulevard();

        Assert.Equal(5d, RoadFlow.WaveSpeed);
        Assert.Equal(1e-8, RoadFlow.RoundoffCutoff);
        Assert.Equal(384d, diagram.Length);
        Assert.Equal(speed, diagram.FreeSpeed);
        Assert.Equal(jam, diagram.JamDensity);
        Assert.Equal(capacity, diagram.Capacity);
        Assert.Equal(wave, diagram.WaveSpeed, 12);
        Assert.True(diagram.WaveSpeed < RoadFlow.WaveSpeed);
        Assert.InRange(Math.Abs(diagram.WaveSpeed - 4.807692308d), 0d, 1e-9);
        Assert.InRange(Math.Abs(diagram.ForwardDelay - 27.648d), 0d, 1e-9);
        Assert.InRange(Math.Abs(diagram.BackwardDelay - 79.872d), 0d, 1e-9);
        Assert.Equal(107.52d, diagram.Storage, 9);
        Assert.Equal(capacity / speed, diagram.Capacity / diagram.FreeSpeed, 12);

        var legacyPeak = speed * RoadFlow.WaveSpeed * jam / (speed + RoadFlow.WaveSpeed);
        Assert.InRange(legacyPeak, 1.02d, 1.04d);
        var already = LinkDiagram.Triangular(100d, 10d, 5d, 0.30d, 1d);
        Assert.Equal(5d, already.WaveSpeed);
        Assert.Equal(30d, already.Storage);
        Assert.Equal(10d, already.ForwardDelay);
        Assert.Equal(20d, already.BackwardDelay);
    }

    [Fact]
    public void Invalid_link_parameters_are_rejected_and_a_closed_link_stays_empty()
    {
        Assert.False(LinkDiagram.TryTriangular(0d, 10d, 5d, 0.3d, 1d, out _, out var zero));
        Assert.False(LinkDiagram.TryTriangular(-5d, 10d, 5d, 0.3d, 1d, out _, out var negative));
        Assert.False(LinkDiagram.TryTriangular(0.5d, 10d, 5d, 0.3d, 1d, out _, out var shortLink));
        Assert.False(LinkDiagram.TryTriangular(double.NaN, 10d, 5d, 0.3d, 1d, out _, out var missing));
        Assert.False(LinkDiagram.TryTriangular(100d, 10d, 5d, 0.3d, 0.5d, out _, out var inconsistent));
        Assert.False(LinkDiagram.TryCapped(100d, 0d, 5d, 0.3d, 1d, out _, out var noSpeed));
        Assert.False(LinkDiagram.TryClosed(1d, out _, out var closedShort));
        Assert.True(LinkDiagram.TryClosed(80d, out var closed, out var closedOk));

        Assert.Contains("length", zero, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("length", negative, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("length", shortLink, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("finite", missing, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("triangle", inconsistent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("speed", noSpeed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("length", closedShort, StringComparison.OrdinalIgnoreCase);
        Assert.Null(closedOk);
        Assert.True(closed.Closed);
        Assert.Equal(0d, closed.Capacity);
        Assert.Equal(0d, closed.Storage);

        Assert.False(LinkBudget.TryCompute(0d, 1d, 0d, 0d, 5d, 30d, 1e-9, out _, out _, out var raw));
        Assert.Contains("negative", raw, StringComparison.OrdinalIgnoreCase);
        Assert.True(LinkBudget.TryCompute(0d, 1e-12, 0d, 0d, 5d, 30d, 1e-9, out var clamped, out var guard, out _));
        Assert.True(guard);
        Assert.Equal(0d, clamped.Sending);
        Assert.False(TimeGrid.TryCompile(new[] { LinkDiagram.Boulevard() }, 0d, out _, out var badStep));
        Assert.Contains("step", badStep, StringComparison.OrdinalIgnoreCase);
        var tooFast = LinkDiagram.Triangular(2d, 1_000_000d, 1_000_000d, 0.1d, 50_000d);
        Assert.False(TimeGrid.TryCompile(new[] { tooFast }, 5d, out _, out var tiny));
        Assert.Contains("not dropped", tiny, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_time_step_respects_the_shortest_link_and_the_requested_cap()
    {
        Assert.True(TimeGrid.TryCompile(new[] { LinkDiagram.Boulevard() }, 5d, out var standard, out _));
        Assert.Equal(5d, standard.StepSeconds, 12);
        Assert.Equal(120, standard.StepsPerBin);
        Assert.True(standard.StepSeconds <= standard.ShortestSeconds);

        Assert.True(TimeGrid.TryCompile(new[] { LinkDiagram.Boulevard() }, 30d, out var relaxed, out _));
        Assert.True(relaxed.StepSeconds <= relaxed.ShortestSeconds + 1e-9);
        Assert.True(relaxed.StepSeconds <= 30d);
        Assert.True(relaxed.StepsPerBin >= 22);

        var fast = LinkDiagram.Triangular(50d, 20d, 10d, 0.15d, 1d);
        Assert.Equal(2.5d, fast.ForwardDelay);
        Assert.True(TimeGrid.TryCompile(new[] { LinkDiagram.Boulevard(), fast }, 20d, out var mixed, out _));
        Assert.Equal(2.5d, mixed.StepSeconds, 12);
        Assert.Equal(240, mixed.StepsPerBin);
        Assert.Equal(1, mixed.ShortestLink);
        Assert.False(TimeGrid.TryCompile(Array.Empty<LinkDiagram>(), 5d, out _, out _));
    }

    [Fact]
    public void Delayed_samples_interpolate_committed_ticks_and_stop_at_zero()
    {
        var length = 8;
        var values = new double[length];
        var tags = new long[length];
        Array.Fill(tags, -1L);
        for (var step = 0; step <= 6; step++)
            CumulativeHistory.Write(values, tags, 0, length, step, step * 10d);

        Assert.Equal(0d, CumulativeHistory.Delayed(values, tags, 0, length, 1, 2d));
        Assert.Equal(20d, CumulativeHistory.Delayed(values, tags, 0, length, 4, 2d));
        Assert.Equal(27.5d, CumulativeHistory.Delayed(values, tags, 0, length, 4, 1.25d), 12);
        Assert.Equal(40d, CumulativeHistory.Read(values, tags, 0, length, 4));
        Assert.Equal(30d, CumulativeHistory.Delayed(values, tags, 0, length, 4, 1d + 1e-12));

        var ringLength = 6;
        var ring = new double[ringLength];
        var ringTags = new long[ringLength];
        Array.Fill(ringTags, -1L);
        var full = new double[720];
        var fullTags = new long[720];
        Array.Fill(fullTags, -1L);
        double[] delays = { 0d, 0.5d, 1d, 2.5d, 3d };
        for (var step = 0; step < full.Length; step++)
        {
            var amount = Math.Min(step, 80) + Math.Max(0, step - 400) * 0.5d;
            full[step] = amount;
            CumulativeHistory.Write(full, fullTags, 0, full.Length, step, amount);
            CumulativeHistory.Write(ring, ringTags, 0, ringLength, step, amount);
            foreach (var delay in delays)
            {
                var expected = CumulativeHistory.Delayed(full, fullTags, 0, full.Length, step, delay);
                var actual = CumulativeHistory.Delayed(ring, ringTags, 0, ringLength, step, delay);
                Assert.True(Math.Abs(expected - actual) <= 1e-9, $"step {step} delay {delay}: {actual} vs {expected}");
                var compiled = CumulativeHistory.SplitDelay(delay);
                Assert.Equal(expected, CumulativeHistory.Sample(ring, ringTags, 0, ringLength, step % ringLength, step, compiled));
            }
        }
    }

    [Fact]
    public void An_empty_link_offers_no_sending_and_a_full_receiving_step()
    {
        var report = Single(Array.Empty<RatePiece>(), Array.Empty<RatePiece>(), 30d);
        Assert.Equal(0d, report.Offered);
        Assert.Equal(0d, report.Completed);
        Assert.Equal(0d, report.Road);
        Assert.Equal(0d, report.Queued);
        Assert.Equal(0, report.GuardHits);
        Assert.True(Math.Abs(report.Residual) <= LinkTolerance.Network(0d));
        for (var step = 0; step < report.Steps; step++)
        {
            Assert.Equal(0d, Flow(report.TraceSending, step));
            Assert.Equal(5d, Flow(report.TraceReceiving, step));
            Assert.Equal(0d, Point(report.TraceUpstream, step));
            Assert.Equal(0d, Point(report.TraceDownstream, step));
        }
    }

    [Fact]
    public void A_free_flow_pulse_arrives_one_forward_delay_later()
    {
        var report = Single(new[] { Rate(0d, 20d, 0.5d) }, Array.Empty<RatePiece>(), 30d);
        AssertCurve(report, time => 0.5d * Math.Clamp(time, 0d, 20d), time => 0.5d * Math.Clamp(time - 10d, 0d, 20d));
        Near(5d, Point(report.TraceUpstream, 2));
        Near(0d, Point(report.TraceDownstream, 2));
        Near(10d, Point(report.TraceUpstream, 4));
        Near(5d, Point(report.TraceDownstream, 4));
        Near(10d, Point(report.TraceUpstream, 6));
        Near(10d, Point(report.TraceDownstream, 6));
        Near(100d, report.RoadVehicleSeconds);
        Near(50d, report.QueueVehicleSeconds);
        Near(50d, report.Time.Total.LegacyRawQueueSeconds);
        Near(0d, report.Time.Total.QueueVehicleSeconds);
        Near(0d, report.Time.Total.HeldEndQueueSeconds);
        Near(100d, report.Time.Total.RoadVehicleSeconds);
        Near(10d, report.BinDischarged[0]);
        Near(report.Links[0].MeanOccupancy(30d), 100d / (30d * 30d));
    }

    [Fact]
    public void Capacity_holds_the_surplus_in_the_source_queue_until_the_link_can_take_it()
    {
        var report = Single(new[] { Rate(0d, 20d, 2d) }, Array.Empty<RatePiece>(), 50d);
        Near(20d, Point(report.TraceUpstream, 4));
        Near(20d, Point(report.TraceQueue, 4));
        Near(10d, Point(report.TraceDownstream, 4));
        Near(0d, Point(report.TraceQueue, 8));
        Near(40d, Point(report.TraceCompleted, 10));
        for (var step = 0; step < report.Steps; step++)
        {
            Assert.True(Flow(report.TraceAdmitted, step) <= 5d + Analytical);
            Assert.True(Flow(report.TraceDischarged, step) <= 5d + Analytical);
        }
    }

    [Fact]
    public void A_closed_sink_fills_storage_and_then_rejects_the_upstream_end()
    {
        var report = Single(new[] { Rate(0d, 40d, 1d) }, new[] { Rate(0d, 40d, 0d) }, 40d);
        for (var step = 0; step <= report.Steps; step++)
        {
            var time = step * report.StepSeconds;
            Near(Math.Min(time, 30d), Point(report.TraceUpstream, step));
            Near(0d, Point(report.TraceDownstream, step));
        }

        Near(30d, report.Links[0].Inventory);
        Near(10d, report.Queued);
        Assert.Equal(0d, Flow(report.TraceReceiving, 6));
        Assert.Equal(0d, Flow(report.TraceReceiving, 7));
    }

    [Fact]
    public void Reopening_the_sink_reaches_the_upstream_end_only_after_the_backward_delay()
    {
        var report = Single(new[] { Rate(0d, 70d, 1d) }, new[] { Rate(0d, 40d, 0d) }, 70d);
        Near(30d, Point(report.TraceUpstream, 9));
        Near(5d, Point(report.TraceDownstream, 9));
        Near(30d, Point(report.TraceUpstream, 12));
        Near(35d, Point(report.TraceUpstream, 13));
        Near(25d, Point(report.TraceDownstream, 13));
        for (var step = 8; step < 12; step++)
            Near(0d, Flow(report.TraceAdmitted, step));
        Near(5d, Flow(report.TraceAdmitted, 12));
    }

    [Fact]
    public void A_finite_load_against_a_closure_drains_after_the_exit_reopens()
    {
        var report = Single(new[] { Rate(0d, 30d, 1d) }, new[] { Rate(0d, 40d, 0d) }, 80d);
        Near(30d, Point(report.TraceUpstream, 14));
        Near(30d, Point(report.TraceDownstream, 14));
        Near(0d, Point(report.TraceUpstream, 14) - Point(report.TraceDownstream, 14));
        Near(30d, Point(report.TraceUpstream, 16));
        Near(30d, Point(report.TraceDownstream, 16));
        Near(0d, report.Queued);
        Near(30d, report.Completed);
    }

    [Fact]
    public void A_standard_boulevard_delays_the_pulse_by_the_free_flow_time()
    {
        var diagram = LinkDiagram.Boulevard();
        double[] aligned = { 5d, 10d, 15d, 20d };
        foreach (var requested in aligned)
        {
            var horizon = requested == 20d ? 100d : 90d;
            var report = Run(new[] { diagram }, Corridor(1, new[] { Rate(0d, 60d, 0.5d) }, Array.Empty<RatePiece>()), horizon, requested);
            Assert.Equal(requested, report.StepSeconds, 12);
            for (var step = 0; step <= report.Steps; step++)
            {
                var time = step * report.StepSeconds;
                var admitted = 0.5d * Math.Clamp(time, 0d, 60d);
                var discharged = 0.5d * Math.Clamp(time - diagram.ForwardDelay, 0d, 60d);
                Near(admitted, Point(report.TraceUpstream, step), 1e-8);
                Near(discharged, Point(report.TraceDownstream, step), 1e-8);
            }

            if (requested == 5d)
            {
                Near(1.176d, Point(report.TraceDownstream, 6), 1e-6);
                Near(30d, report.Completed);
            }
        }

        var coarse = Run(new[] { diagram }, Corridor(1, new[] { Rate(0d, 60d, 0.5d) }, Array.Empty<RatePiece>()), 150d, 25d);
        Assert.Equal(25d, coarse.StepSeconds, 12);
        Near(30d, coarse.Completed);
        Near(0d, coarse.Road);
        for (var step = 0; step <= coarse.Steps; step++)
        {
            var time = step * coarse.StepSeconds;
            var discharged = 0.5d * Math.Clamp(time - diagram.ForwardDelay, 0d, 60d);
            Assert.True(Math.Abs(discharged - Point(coarse.TraceDownstream, step)) <= 0.5d * coarse.StepSeconds);
        }
    }

    [Fact]
    public void A_permanently_closed_link_stores_nothing()
    {
        var nodes = new[] { ScalarNode.Source(0), ScalarNode.Sink(0) };
        var offers = new[] { new[] { Rate(0d, 20d, 1d) }, Array.Empty<RatePiece>() };
        var service = new[] { Array.Empty<RatePiece>(), Array.Empty<RatePiece>() };
        var report = Run(new[] { LinkDiagram.ClosedLink(100d) }, (nodes, offers, service), 20d, 5d);
        Assert.Equal(0d, report.Links[0].Admitted);
        Assert.Equal(0d, report.Links[0].Discharged);
        Assert.Equal(0d, report.Road);
        Near(20d, report.Queued);
        Near(20d, report.Offered);
    }

    [Fact]
    public void Ring_and_full_histories_match_across_a_hundred_wraps()
    {
        var offer = new[] { Rate(0d, 30d, 1d), Rate(2900d, 2930d, 1d) };
        var closure = new[] { Rate(0d, 40d, 0d) };
        var full = Single(offer, closure, 3000d, ring: false);
        var ring = Single(offer, closure, 3000d, ring: true);
        Assert.True(ring.Links[0].HistoryEntries < full.Links[0].HistoryEntries);
        Assert.True(ring.Links[0].HistoryEntries <= 6);
        AssertSame(full, ring);
        Near(30d, Point(ring.TraceUpstream, 300));
        Near(30d, Point(ring.TraceDownstream, 300));
        Near(60d, ring.Completed);
        Near(0d, ring.Road);
        Near(0d, ring.Queued);
    }

    [Fact]
    public void Reused_rings_match_full_history_with_mixed_delays_and_a_second_pulse()
    {
        var links = new[] { LinkDiagram.Boulevard(), LinkDiagram.Boulevard(150d), LinkDiagram.Boulevard(50d) };
        var built = Corridor(3, new[] { Rate(0d, 120d, 1.2d), Rate(900d, 940d, 0.3d) },
            new[] { Rate(35d, 160d, 0d) });
        var full = Run(links, built, 1200d, 5d, ring: false);
        var scenario = new ScalarLtmScenario
        {
            Links = links, Nodes = built.Nodes, Offers = built.Offers, Service = built.Service,
            HorizonSeconds = 1200d, Trace = true,
        };
        Assert.True(ScalarLtmEngine.TryPrepare(scenario, out var engine, out var failure), failure);
        for (var run = 0; run < 2; run++)
        {
            var ring = engine!.Execute();
            Assert.Null(ring.Failure);
            AssertSame(full, ring);
            Near(156d, ring.Completed);
        }
    }

    [Fact]
    public void A_long_capacity_stream_stays_inside_storage_after_the_ring_wraps()
    {
        var report = Single(new[] { Rate(0d, 10_000d, 1d) }, Array.Empty<RatePiece>(), 10_000d);
        Assert.True(report.Links[0].HistoryEntries < report.Steps);
        Near(10_000d, report.Links[0].Admitted);
        Near(9_990d, report.Links[0].Discharged);
        Near(10d, report.Links[0].Inventory);
        Assert.True(report.Links[0].MaxInventory <= 30d + 1e-8);
        Assert.True(Math.Abs(report.Residual) <= LinkTolerance.Network(report.Offered));
        var previousIn = 0d;
        var previousOut = 0d;
        for (var step = 0; step <= report.Steps; step++)
        {
            var admitted = Point(report.TraceUpstream, step);
            var discharged = Point(report.TraceDownstream, step);
            Assert.True(admitted + Analytical >= previousIn);
            Assert.True(discharged + Analytical >= previousOut);
            Assert.InRange(admitted - discharged, -Analytical, 30d + Analytical);
            previousIn = admitted;
            previousOut = discharged;
        }
    }

    [Fact]
    public void Negative_offers_and_unordered_pieces_are_rejected()
    {
        var nodes = new[] { ScalarNode.Source(0), ScalarNode.Sink(0) };
        var negative = new ScalarLtmScenario
        {
            Links = new[] { LinkDiagram.Triangular(100d, 10d, 5d, 0.3d, 1d) },
            Nodes = nodes,
            Offers = new[] { new[] { Rate(0d, 10d, -1d) }, Array.Empty<RatePiece>() },
            Service = new[] { Array.Empty<RatePiece>(), Array.Empty<RatePiece>() },
            HorizonSeconds = 10d,
        };
        Assert.False(ScalarLtmEngine.TryPrepare(negative, out _, out var negativeMessage));
        Assert.Contains("negative", negativeMessage, StringComparison.OrdinalIgnoreCase);

        var overlap = new ScalarLtmScenario
        {
            Links = negative.Links,
            Nodes = nodes,
            Offers = new[] { new[] { Rate(0d, 10d, 1d), Rate(5d, 12d, 1d) }, Array.Empty<RatePiece>() },
            Service = negative.Service,
            HorizonSeconds = 20d,
        };
        Assert.False(ScalarLtmEngine.TryPrepare(overlap, out _, out var overlapMessage));
        Assert.Contains("overlap", overlapMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertCurve(ScalarLtmReport report, Func<double, double> admitted, Func<double, double> discharged)
    {
        for (var step = 0; step <= report.Steps; step++)
        {
            var time = step * report.StepSeconds;
            Near(admitted(time), Point(report.TraceUpstream, step));
            Near(Math.Max(0d, discharged(time)), Point(report.TraceDownstream, step));
        }
    }

    private static void AssertSame(ScalarLtmReport left, ScalarLtmReport right)
    {
        Assert.Equal(left.Steps, right.Steps);
        Near(left.Offered, right.Offered);
        Near(left.Completed, right.Completed);
        Near(left.Residual, right.Residual);
        for (var index = 0; index < left.TraceUpstream.Length; index++)
        {
            Near(left.TraceUpstream[index], right.TraceUpstream[index]);
            Near(left.TraceDownstream[index], right.TraceDownstream[index]);
        }

        for (var index = 0; index < left.TraceSending.Length; index++)
        {
            Near(left.TraceSending[index], right.TraceSending[index]);
            Near(left.TraceReceiving[index], right.TraceReceiving[index]);
        }
    }

    private static ScalarLtmReport Single(RatePiece[] offer, RatePiece[] sink, double horizon, bool ring = true) =>
        Run(new[] { LinkDiagram.Triangular(100d, 10d, 5d, 0.3d, 1d) }, Corridor(1, offer, sink), horizon, 5d, ring);

    private static (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) Corridor(int links, RatePiece[] offer, RatePiece[] sink)
    {
        var nodes = new ScalarNode[links + 1];
        nodes[0] = ScalarNode.Source(0);
        for (var link = 0; link < links - 1; link++)
            nodes[link + 1] = ScalarNode.Connector(link, link + 1);
        nodes[^1] = ScalarNode.Sink(links - 1);
        var offers = new RatePiece[nodes.Length][];
        var service = new RatePiece[nodes.Length][];
        for (var index = 0; index < nodes.Length; index++)
        {
            offers[index] = Array.Empty<RatePiece>();
            service[index] = Array.Empty<RatePiece>();
        }

        offers[0] = offer;
        service[^1] = sink;
        return (nodes, offers, service);
    }

    private static ScalarLtmReport Run(
        LinkDiagram[] links,
        (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) corridor,
        double horizon,
        double requested,
        bool ring = true)
    {
        var scenario = new ScalarLtmScenario
        {
            Links = links,
            Nodes = corridor.Nodes,
            Offers = corridor.Offers,
            Service = corridor.Service,
            RequestedStepSeconds = requested,
            HorizonSeconds = horizon,
            Ring = ring,
            Trace = true,
        };
        Assert.True(ScalarLtmEngine.TryPrepare(scenario, out var engine, out var failure), failure);
        var report = engine!.Execute();
        Assert.True(report.Failure == null, report.Failure);
        return report;
    }

    private static RatePiece Rate(double start, double end, double perSecond) =>
        new() { StartSeconds = start, EndSeconds = end, VehiclesPerSecond = perSecond };

    private static double Point(double[] trace, int step) => trace[step];

    private static double Flow(double[] trace, int step) => trace[step];

    private static void Near(double expected, double actual, double tolerance = Analytical) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"expected {expected:G17} actual {actual:G17}");
}
