using System.Text;
using Xunit;

namespace Megablock.Tests;

public class ScalarLtmRunTests
{
    private const double Analytical = 1e-9;

    [Fact]
    public void Two_links_carry_a_pulse_at_the_sum_of_their_free_flow_times()
    {
        var report = Chain(2, new[] { Rate(0d, 20d, 0.5d) }, Array.Empty<RatePiece>(), 40d);
        CheckFreeFlow(report, 2, 0.5d, 20d, 10d);
        Near(5d, Inventory(report, 4, 0));
        Near(5d, Inventory(report, 4, 1));
        Near(0d, Point(report.TraceCompleted, 4));
        Near(10d, report.Completed);

        var longer = Chain(5, new[] { Rate(0d, 20d, 0.5d) }, Array.Empty<RatePiece>(), 70d);
        CheckFreeFlow(longer, 5, 0.5d, 20d, 10d);
        Near(0d, Point(longer.TraceCompleted, 10));
        Near(10d, longer.Completed);
        var reversed = Chain(2, new[] { Rate(0d, 20d, 0.5d) }, Array.Empty<RatePiece>(), 40d, reverse: true);
        SameTrace(report, reversed);
    }

    [Fact]
    public void A_downstream_cap_spills_back_before_either_link_is_full()
    {
        var report = Chain(2, new[] { Rate(0d, 100d, 1d) }, new[] { Rate(0d, 100d, 0.5d) }, 400d);
        for (var step = 0; step <= 20; step++)
        {
            var time = step * 5d;
            Near(Upstream(time), Point(report.TraceUpstream, step, 0, 2), Analytical, $"A1 {time}");
            Near(DownstreamStock(time), Point(report.TraceUpstream, step, 1, 2), Analytical, $"A2 {time}");
            Near(DownstreamStock(time), Point(report.TraceDownstream, step, 0, 2), Analytical, $"B1 {time}");
            Near(Exit(time), Point(report.TraceDownstream, step, 1, 2), Analytical, $"B2 {time}");
            Near(Math.Max(0d, time - Upstream(time)), Point(report.TraceQueue, step), Analytical, $"Q {time}");
        }

        Near(20d, Inventory(report, 8, 1));
        Assert.True(Inventory(report, 8, 1) < 30d);
        Near(5d, Flow(report.TraceReceiving, 7, 1, 2));
        Assert.True(Flow(report.TraceReceiving, 8, 1, 2) < 5d - 1e-6);
        Near(0d, Point(report.TraceQueue, 12));
        Near(2.5d, Point(report.TraceQueue, 13));
        Near(20d, Point(report.TraceQueue, 20));
        Assert.True(Point(report.TraceQueue, 21) > 15d);
        Near(100d, report.Completed);
        Near(0d, report.Road);
        Near(0d, report.Queued);
        var recovered = 0d;
        for (var step = 21; step <= report.Steps; step++)
        {
            if (Point(report.TraceCompleted, step) > 100d - 1e-6
                && Math.Abs(Inventory(report, step, 0)) < 1e-6
                && Math.Abs(Inventory(report, step, 1)) < 1e-6
                && Math.Abs(Point(report.TraceQueue, step)) < 1e-6)
            {
                recovered = step * 5d;
                break;
            }
        }

        Assert.True(recovered > 140d && recovered < 400d, $"recovery {recovered}");
    }

    [Fact]
    public void A_closed_downstream_end_fills_both_links_and_releases_them_in_wave_order()
    {
        var report = Chain(2, new[] { Rate(0d, 100d, 1d) }, new[] { Rate(0d, 100d, 0d) }, 400d);
        Near(60d, Point(report.TraceUpstream, 20, 0, 2));
        Near(30d, Point(report.TraceDownstream, 20, 0, 2));
        Near(30d, Point(report.TraceUpstream, 20, 1, 2));
        Near(0d, Point(report.TraceDownstream, 20, 1, 2));
        Near(30d, Inventory(report, 20, 0));
        Near(30d, Inventory(report, 20, 1));
        Near(40d, Point(report.TraceQueue, 20));
        Near(40d, Point(report.TraceQueue, 24));
        Near(40d, Point(report.TraceQueue, 27));
        Near(60d, Point(report.TraceUpstream, 24, 0, 2));
        Near(100d, report.Completed);
        Near(0d, report.Road);
        Near(0d, report.Queued);
    }

    [Fact]
    public void A_lower_downstream_capacity_limits_the_connector_and_then_the_source()
    {
        var downstream = LinkDiagram.Triangular(100d, 10d, 2d, 0.30d, 0.5d);
        var links = new[] { Aligned(), downstream };
        var report = Run(links, ChainNodes(2, new[] { Rate(0d, 100d, 1d) }, Array.Empty<RatePiece>()), 400d);
        for (var step = 0; step <= 20; step++)
        {
            var time = step * 5d;
            Near(CapacityUpstream(time), Point(report.TraceUpstream, step, 0, 2), Analytical, $"A1 {time}");
            Near(CapacityDownstream(time), Point(report.TraceUpstream, step, 1, 2), Analytical, $"A2 {time}");
            Near(CapacityExit(time), Point(report.TraceDownstream, step, 1, 2), Analytical, $"B2 {time}");
            Near(time - CapacityUpstream(time), Point(report.TraceQueue, step), Analytical, $"Q {time}");
        }

        for (var step = 0; step < 20; step++)
            Assert.True(Flow(report.TraceDischarged, step, 0, 2) <= 2.5d + Analytical);
        Near(65d, Point(report.TraceUpstream, 20, 0, 2));
        Near(45d, Point(report.TraceUpstream, 20, 1, 2));
        Near(40d, Point(report.TraceDownstream, 20, 1, 2));
        Near(20d, Inventory(report, 20, 0));
        Near(5d, Inventory(report, 20, 1));
        Near(35d, Point(report.TraceQueue, 20));
        Near(0d, Point(report.TraceQueue, 6));
        Near(2.5d, Point(report.TraceQueue, 7));
        Near(100d, report.Completed);
        Near(0d, report.Road);
    }

    [Fact]
    public void A_prescribed_connector_cap_never_releases_an_impulse()
    {
        var capped = Chain(2, new[] { Rate(0d, 160d, 1d) }, Array.Empty<RatePiece>(), 240d, connectorCap: new[] { Rate(20d, 80d, 0.25d) });
        var moved = 0d;
        for (var step = 0; step < capped.Steps; step++)
        {
            var time = step * 5d;
            var transfer = Flow(capped.TraceDischarged, step, 0, 2);
            Assert.True(transfer <= 5d + Analytical);
            if (time >= 20d && time < 80d)
            {
                Assert.True(transfer <= 1.25d + Analytical, $"transfer {transfer} at {time}");
                moved += transfer;
            }
        }

        Near(15d, moved, 1e-6);
        Near(capped.Offered, capped.Completed);

        var closed = Chain(2, new[] { Rate(0d, 100d, 1d) }, Array.Empty<RatePiece>(), 240d, connectorCap: new[] { Rate(30d, 70d, 0d) });
        for (var step = 6; step < 14; step++)
            Near(0d, Flow(closed.TraceDischarged, step, 0, 2));
        Assert.True(Flow(closed.TraceDischarged, 14, 0, 2) <= 5d + Analytical);
        Near(100d, closed.Completed);
        Near(0d, closed.Road);
    }

    [Fact]
    public void A_long_highway_link_stays_one_link_and_holds_its_storage()
    {
        var highway = Highway(2000d);
        var links = new[] { LinkDiagram.Boulevard(), highway, LinkDiagram.Boulevard() };
        var travel = links[0].ForwardDelay + links[1].ForwardDelay + links[2].ForwardDelay;
        var pulse = Run(links, ChainNodes(3, new[] { Rate(0d, 30d, 0.2d) }, Array.Empty<RatePiece>()), 180d);
        Near(6d, pulse.Offered);
        Near(6d, pulse.Completed);
        Near(0d, pulse.Road);
        var early = (int)Math.Floor((travel - 2d * pulse.StepSeconds) / pulse.StepSeconds);
        Near(0d, Point(pulse.TraceCompleted, Math.Max(0, early)));
        Assert.True(pulse.Links[1].HistoryEntries > 2);
        Assert.True(pulse.Links[1].HistoryEntries < 120);

        var held = Run(links, ChainNodes(3, new[] { Rate(0d, 400d, 1d) }, new[] { Rate(0d, 400d, 0.25d) }), 400d);
        for (var link = 0; link < held.Links.Length; link++)
            Assert.True(held.Links[link].MaxInventory <= held.Links[link].Storage + 1e-6);
        Near(0d, Point(held.TraceQueue, 30));
        Assert.True(held.Road > 20d);
        Assert.True(held.Completed < 0.25d * 400d + 1d);

        var connector = LinkDiagram.Boulevard(50d);
        Assert.Equal(3.6d, connector.ForwardDelay, 9);
        var mixed = new[] { LinkDiagram.Boulevard(), connector, LinkDiagram.Boulevard() };
        var through = Run(mixed, ChainNodes(3, new[] { Rate(0d, 30d, 0.2d) }, Array.Empty<RatePiece>()), 600d, 20d);
        Assert.True(through.StepSeconds <= 3.6d);
        Near(6d, through.Completed);
        Assert.Equal(3, through.Links.Length);

        var longHighway = Run(new[] { Highway(5000d) }, ChainNodes(1, new[] { Rate(0d, 20d, 0.2d) }, Array.Empty<RatePiece>()), 600d);
        Assert.Single(longHighway.Links);
        Near(4d, longHighway.Completed);
        Assert.True(longHighway.Links[0].HistoryEntries < 250);
    }

    [Fact]
    public void Disjoint_corridors_do_not_interfere_and_the_order_does_not_matter()
    {
        var offer = new[] { Rate(0d, 5d, 0.123456d / 5d) };
        var open = Chain(2, offer, Array.Empty<RatePiece>(), 40d);
        var shut = Chain(2, new[] { Rate(0d, 50d, 1d) }, new[] { Rate(0d, 50d, 0d) }, 50d);
        var pair = Pair(offer, new[] { Rate(0d, 50d, 1d) }, new[] { Rate(0d, 50d, 0d) }, 50d);
        var reversed = Pair(offer, new[] { Rate(0d, 50d, 1d) }, new[] { Rate(0d, 50d, 0d) }, 50d, reverse: true, ring: false);
        Near(0.123456d, open.Completed);
        Near(0d, shut.Links[1].Discharged);
        Near(open.Links[1].Discharged, pair.Links[1].Discharged);
        Near(shut.Links[0].Admitted, pair.Links[2].Admitted);
        Near(shut.Links[0].Inventory, pair.Links[2].Inventory);
        Near(pair.Links[0].Admitted, reversed.Links[0].Admitted);
        Near(pair.Links[2].Inventory, reversed.Links[2].Inventory);
        Near(pair.Completed, reversed.Completed);
        Near(0.123456d, pair.Links[1].Discharged);
    }

    [Fact]
    public void A_drained_corridor_can_sit_idle_and_then_carry_a_new_pulse()
    {
        var offer = new[] { Rate(0d, 20d, 0.5d), Rate(10_800d, 10_820d, 0.5d) };
        var full = Chain(2, offer, Array.Empty<RatePiece>(), 11_000d, ring: false);
        var ring = Chain(2, offer, Array.Empty<RatePiece>(), 11_000d, ring: true);
        Near(20d, full.Completed);
        Near(20d, ring.Completed);
        Near(0d, Inventory(ring, 1000, 0));
        Near(0d, Inventory(ring, 1000, 1));
        Near(Point(full.TraceUpstream, 1000, 0, 2), Point(ring.TraceUpstream, 1000, 0, 2));
        Near(Point(full.TraceDownstream, 2000, 1, 2), Point(ring.TraceDownstream, 2000, 1, 2));
        Assert.True(ring.Links[0].HistoryEntries < 20);
    }

    [Fact]
    public void Service_is_integrated_once_at_physical_capacity_across_bin_edges()
    {
        var offers = new[] { Rate(0, 620, 1) };
        var report = Chain(1, offers, new[] {
            Rate(10, 12, 0), Rate(12, 15, 2), Rate(16, 18, 0.25),
            Rate(21, 22, 0), Rate(23, 24, 0.5), Rate(598, 600, 0.25),
        }, 700);
        Near(3, report.TraceDischarged[2]);
        Near(3.5, report.TraceDischarged[3]);
        Near(3.5, report.TraceDischarged[4]);
        Near(3.5, report.TraceDischarged[119]);
        Near(5, report.TraceDischarged[120]);
        Near(620, report.Completed);
        Near(report.Time.Total.TotalSeconds, report.Time.Bins.Sum(t => t.TotalSeconds));

        var slower = LinkDiagram.Triangular(100, 10, 2, 0.30, 0.5);
        var built = ChainNodes(2, offers, Array.Empty<RatePiece>(), new[] { Rate(10, 12, 2) });
        Near(2.5, Run(new[] { Aligned(), slower }, built, 30).TraceDischarged[4]);
        built.Service[1] = new[] { Rate(1, 3, 0), Rate(2, 5, 1) };
        Assert.False(Prepare(new[] { Aligned(), slower }, built.Nodes, built.Offers, built.Service,
            30, out var error, out _));
        Assert.Contains("overlap", error);
    }

    [Fact]
    public void Partial_service_windows_limit_only_the_time_they_cover()
    {
        var demand = new[] { Rate(0d, 30d, 1d) };
        var built = ChainNodes(2, demand, new[] { Rate(31d, 34d, 0d) },
            new[] { Rate(16d, 18d, 0.25d), Rate(18d, 20d, 2d) });
        built.Service[0] = new[] { Rate(1d, 3d, 0d) };
        var report = Run(new[] { Aligned(), Aligned() }, built, 100d);

        Near(3d, Flow(report.TraceAdmitted, 0, 0, 2));
        Near(2d, Point(report.TraceQueue, 1));
        // One unrestricted second, two at 0.25 veh/s, two at link capacity.
        Near(3.5d, Flow(report.TraceDischarged, 3, 0, 2));
        Near(2d, Flow(report.TraceDischarged, 6, 1, 2));
        Near(30d, report.Completed);
        Near(0d, report.Residual);
    }

    [Fact]
    public void A_connector_uses_the_slower_links_capacity_during_open_intervals()
    {
        var slower = LinkDiagram.Triangular(100d, 10d, 2d, 0.30d, 0.5d);
        var built = ChainNodes(2, new[] { Rate(0d, 20d, 1d) }, Array.Empty<RatePiece>(),
            new[] { Rate(10d, 13d, 0d) });
        var report = Run(new[] { Aligned(), slower }, built, 100d);
        Near(1d, Flow(report.TraceDischarged, 2, 0, 2));
        Near(20d, report.Completed);
    }

    [Fact]
    public void Corridors_require_both_boundaries_and_offers_only_at_sources()
    {
        var links = new[] { Aligned() };
        foreach (var node in new[] { ScalarNode.Source(0), ScalarNode.Sink(0) })
        {
            Assert.False(Prepare(links, new[] { node }, Blank(1), Blank(1), 20d, out var failure, out _));
            Assert.Contains("Link 0", failure);
        }

        var built = ChainNodes(1, Array.Empty<RatePiece>(), Array.Empty<RatePiece>());
        built.Offers[1] = new[] { Rate(0d, 10d, 1d) };
        Assert.False(Prepare(links, built.Nodes, built.Offers, built.Service, 20d, out var misplaced, out _));
        Assert.Contains("source", misplaced, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unsupported_topologies_are_rejected()
    {
        var links = new[] { Aligned(), Aligned(), Aligned() };
        var merge = new[]
        {
            ScalarNode.Source(0), ScalarNode.Source(1),
            ScalarNode.Connector(0, 2), ScalarNode.Connector(1, 2), ScalarNode.Sink(2),
        };
        Assert.False(Prepare(links, merge, Blank(merge.Length), Blank(merge.Length), 20d, out var mergeFailure, out _));
        Assert.Contains("not part of this stage", mergeFailure, StringComparison.OrdinalIgnoreCase);

        var cycle = new[] { ScalarNode.Connector(0, 1), ScalarNode.Connector(1, 0) };
        Assert.False(Prepare(new[] { Aligned(), Aligned() }, cycle, Blank(2), Blank(2), 20d, out var cycleFailure, out _));
        Assert.Contains("cycle", cycleFailure, StringComparison.OrdinalIgnoreCase);

        var loop = new[] { ScalarNode.Connector(0, 0), ScalarNode.Sink(0) };
        Assert.False(Prepare(new[] { Aligned() }, loop, Blank(2), Blank(2), 20d, out var loopFailure, out _));
        Assert.Contains("distinct", loopFailure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_link_model_matches_analysis_and_the_cell_model_is_reported_separately()
    {
        var note = new StringBuilder();
        var aligned = Aligned();
        var pulseOffer = Steps(30d, 5d, step => step < 4 ? 2.5d : 0d);
        var open = Repeat(30d / 5d, double.PositiveInfinity);
        var ltmPulse = Chain(1, new[] { Rate(0d, 20d, 0.5d) }, Array.Empty<RatePiece>(), 30d);
        var ctmPulse = ScalarCtmAdapter.Run(ScalarCtmAdapter.Cells(aligned, 2), 5d, 6, pulseOffer, open);
        note.AppendLine($"aligned free-flow LTM completed {ltmPulse.Completed:G17} CTM {ctmPulse.Exited:G17}");
        var pulseGap = MaxGap(ltmPulse, ctmPulse, 1);
        note.AppendLine($"aligned free-flow max |exit or queue gap| {pulseGap:G17}");
        Near(10d, ltmPulse.Completed);
        Near(ctmPulse.Offered, ctmPulse.Exited + ctmPulse.QueueEnd + ctmPulse.Stock.Sum());

        var closureOffer = Steps(80d, 5d, step => step < 6 ? 5d : 0d);
        var closureCap = Steps(80d, 5d, step => step < 8 ? 0d : double.PositiveInfinity);
        var ltmClosure = Chain(1, new[] { Rate(0d, 30d, 1d) }, new[] { Rate(0d, 40d, 0d) }, 80d);
        var ctmClosure = ScalarCtmAdapter.Run(ScalarCtmAdapter.Cells(aligned, 2), 5d, 16, closureOffer, closureCap);
        note.AppendLine($"aligned closure LTM t40 N {Inventory(ltmClosure, 8, 0):G17} CTM road {ctmClosure.Road[8]:G17}");
        note.AppendLine($"aligned closure LTM t70 B {Point(ltmClosure.TraceDownstream, 14):G17} CTM {ctmClosure.Exit[14]:G17}");
        Near(30d, Point(ltmClosure.TraceDownstream, 14));
        Near(ctmClosure.Offered, ctmClosure.Exited + ctmClosure.QueueEnd + ctmClosure.Stock.Sum());
        var ltmError = Math.Abs(Point(ltmClosure.TraceDownstream, 14) - 30d);
        var ctmError = Math.Abs(ctmClosure.Exit[14] - 30d);
        note.AppendLine($"closure exit error at 70 s LTM {ltmError:G17} CTM {ctmError:G17}");
        Assert.True(ltmError <= ctmError + 1e-8);

        var boulevard = LinkDiagram.Boulevard();
        var fine = Run(new[] { boulevard }, ChainNodes(1, new[] { Rate(0d, 60d, 0.5d) }, Array.Empty<RatePiece>()), 120d, 5d);
        var matched = ScalarCtmAdapter.Run(ScalarCtmAdapter.Cells(boulevard, 4), 5d, fine.Steps, Steps(120d, 5d, step => step < 12 ? 2.5d : 0d), Repeat(120d / 5d, double.PositiveInfinity));
        var legacyCells = new FlowCell[4];
        for (var index = 0; index < 4; index++)
            legacyCells[index] = FlowCell.Create(96d, 50d / 3.6d, 1d);
        var legacy = ScalarCtmAdapter.Run(legacyCells, 5d, fine.Steps, Steps(120d, 5d, step => step < 12 ? 2.5d : 0d), Repeat(120d / 5d, double.PositiveInfinity));
        note.AppendLine($"boulevard pulse LTM B90 {Point(fine.TraceDownstream, 18):G17} matched CTM {matched.Exit[18]:G17} legacy R0 {legacy.Exit[18]:G17}");
        note.AppendLine($"boulevard vehicle-seconds LTM {fine.RoadVehicleSeconds + fine.QueueVehicleSeconds:G17} matched {matched.RoadSeconds + matched.QueueSeconds:G17} legacy {legacy.RoadSeconds + legacy.QueueSeconds:G17}");
        Near(30d, fine.Completed);
        Assert.Equal(5d, legacyCells[0].Wave, 6);

        var rejected = new StringBuilder();
        Screen(note, rejected, boulevard, 10d, 60d, 120d, 300d);
        Screen(note, rejected, boulevard, 15d, 60d, 120d, 300d);
        Screen(note, rejected, boulevard, 20d, 60d, 120d, 300d);
        Screen(note, rejected, boulevard, 25d, 100d, 150d, 300d);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-7ab-compare.txt"), note.ToString());
        Assert.True(rejected.Length == 0, note + rejected.ToString());
    }

    private static void Screen(StringBuilder note, StringBuilder rejected, LinkDiagram link, double requested, double closure, double offerEnd, double horizon)
    {
        var reference = Bottleneck(link, 5d, closure, offerEnd, horizon);
        var candidate = Bottleneck(link, requested, closure, offerEnd, horizon);
        var flowGap = GapAt(reference, candidate, offerEnd) / reference.Offered;
        var rawReference = TotalTime(reference);
        var rawCandidate = TotalTime(candidate);
        var rawGap = Math.Abs(rawCandidate - rawReference) / rawReference;
        var correctedReference = reference.Time.Total.TotalSeconds;
        var correctedCandidate = candidate.Time.Total.TotalSeconds;
        var timeGap = Math.Abs(correctedCandidate - correctedReference) / correctedReference;
        var queueGap = Math.Abs(PeakEndQueue(candidate) - PeakEndQueue(reference));
        var onset = Math.Abs(FirstPositive(candidate) - FirstPositive(reference));
        var recovery = Math.Abs(FirstClear(candidate, closure) - FirstClear(reference, closure));
        var allowance = candidate.StepSeconds + reference.StepSeconds;
        note.AppendLine($"dt {candidate.StepSeconds:0.###} closure {closure:0} flowGap {flowGap:P2} rawTimeGap {rawGap:P2} trapezoidGap {timeGap:P2} queueGap {queueGap:G6} onset {onset:0.###}s recovery {recovery:0.###}s allowance {allowance:0.###}s rawQ {candidate.Time.Total.LegacyRawQueueSeconds} heldQ {candidate.Time.Total.HeldEndQueueSeconds} trapQ {candidate.Time.Total.QueueVehicleSeconds} road {candidate.Time.Total.RoadVehicleSeconds}");
        if (flowGap > 0.01d)
            rejected.AppendLine($"dt {candidate.StepSeconds} cumulative flow gap {flowGap:P2}");
        if (timeGap > 0.05d)
            rejected.AppendLine($"dt {candidate.StepSeconds} held vehicle-time gap {timeGap:P2}");
        if (queueGap > Math.Max(1d, 0.10d * PeakEndQueue(reference)))
            rejected.AppendLine($"dt {candidate.StepSeconds} peak queue gap {queueGap}");
        if (onset > allowance + 1e-6)
            rejected.AppendLine($"dt {candidate.StepSeconds} onset {onset}s beyond {allowance}s");
        if (recovery > allowance + 1e-6)
            rejected.AppendLine($"dt {candidate.StepSeconds} recovery {recovery}s beyond {allowance}s");
    }

    private static ScalarLtmReport Bottleneck(LinkDiagram link, double requested, double closure, double offerEnd, double horizon) =>
        Run(new[] { link }, ChainNodes(1, new[] { Rate(0d, offerEnd, 1d) }, new[] { Rate(0d, closure, 0d) }), horizon, requested);

    private static void CheckFreeFlow(ScalarLtmReport report, int links, double rate, double duration, double delay)
    {
        for (var step = 0; step <= report.Steps; step++)
        {
            var time = step * report.StepSeconds;
            for (var link = 0; link < links; link++)
            {
                var admitted = rate * Math.Clamp(time - delay * link, 0d, duration);
                var discharged = rate * Math.Clamp(time - delay * (link + 1), 0d, duration);
                Near(admitted, Point(report.TraceUpstream, step, link, links));
                Near(discharged, Point(report.TraceDownstream, step, link, links));
            }
        }
    }

    private static void SameTrace(ScalarLtmReport left, ScalarLtmReport right)
    {
        Assert.Equal(left.TraceUpstream.Length, right.TraceUpstream.Length);
        for (var index = 0; index < left.TraceUpstream.Length; index++)
        {
            Near(left.TraceUpstream[index], right.TraceUpstream[index]);
            Near(left.TraceDownstream[index], right.TraceDownstream[index]);
        }
    }

    private static double MaxGap(ScalarLtmReport ltm, CtmRun ctm, int links)
    {
        var gap = 0d;
        var steps = Math.Min(ltm.Steps, ctm.Exit.Length - 1);
        for (var step = 0; step <= steps; step++)
        {
            gap = Math.Max(gap, Math.Abs(Point(ltm.TraceDownstream, step, links - 1, links) - ctm.Exit[step]));
            gap = Math.Max(gap, Math.Abs(Point(ltm.TraceQueue, step) - ctm.Queue[step]));
        }

        return gap;
    }

    private static double GapAt(ScalarLtmReport reference, ScalarLtmReport candidate, double time)
    {
        var referenceStep = (int)Math.Round(time / reference.StepSeconds);
        var candidateStep = (int)Math.Round(time / candidate.StepSeconds);
        return Math.Abs(Point(reference.TraceCompleted, referenceStep) - Point(candidate.TraceCompleted, candidateStep));
    }

    private static double TotalTime(ScalarLtmReport report) => report.RoadVehicleSeconds + report.QueueVehicleSeconds;

    private static double PeakEndQueue(ScalarLtmReport report)
    {
        var peak = 0d;
        for (var index = 0; index < report.TraceQueue.Length; index++)
            peak = Math.Max(peak, report.TraceQueue[index]);
        return peak;
    }

    private static double FirstPositive(ScalarLtmReport report)
    {
        for (var step = 0; step < report.TraceCompleted.Length; step++)
        {
            if (report.TraceCompleted[step] > 1e-4)
                return step * report.StepSeconds;
        }

        return double.PositiveInfinity;
    }

    private static double FirstClear(ScalarLtmReport report, double after)
    {
        for (var step = 0; step <= report.Steps; step++)
        {
            var time = step * report.StepSeconds;
            if (time < after)
                continue;
            if (report.TraceCompleted[step] + 1e-4 >= report.Offered && Math.Abs(report.TraceQueue[step]) < 1e-4)
                return time;
        }

        return double.PositiveInfinity;
    }

    private static double Upstream(double time) => time <= 60d ? time : 60d + 0.5d * (time - 60d);

    private static double DownstreamStock(double time)
    {
        if (time <= 10d)
            return 0d;
        if (time <= 40d)
            return time - 10d;
        return 30d + 0.5d * (time - 40d);
    }

    private static double Exit(double time) => 0.5d * Math.Max(0d, time - 20d);

    private static double CapacityUpstream(double time) => time <= 30d ? time : 30d + 0.5d * (time - 30d);

    private static double CapacityDownstream(double time) => time <= 10d ? 0d : 0.5d * (time - 10d);

    private static double CapacityExit(double time) => time <= 20d ? 0d : 0.5d * (time - 20d);

    private static LinkDiagram Aligned() => LinkDiagram.Triangular(100d, 10d, 5d, 0.30d, 1d);

    private static LinkDiagram Highway(double length)
    {
        var speed = 100d / 3.6d;
        var capacity = 6000d / 3600d;
        var jam = 0.42d;
        var wave = capacity / (jam - capacity / speed);
        return LinkDiagram.Capped(length, speed, wave, jam, capacity);
    }

    private static ScalarLtmReport Chain(int links, RatePiece[] offer, RatePiece[] sink, double horizon, bool ring = true, bool reverse = false, RatePiece[]? connectorCap = null) =>
        Run(Repeat(links, Aligned()), ChainNodes(links, offer, sink, connectorCap), horizon, 5d, ring, reverse);

    private static (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) ChainNodes(int links, RatePiece[] offer, RatePiece[] sink, RatePiece[]? connectorCap = null)
    {
        var nodes = new ScalarNode[links + 1];
        nodes[0] = ScalarNode.Source(0);
        for (var link = 0; link < links - 1; link++)
            nodes[link + 1] = ScalarNode.Connector(link, link + 1);
        nodes[^1] = ScalarNode.Sink(links - 1);
        var offers = Blank(nodes.Length);
        var service = Blank(nodes.Length);
        offers[0] = offer;
        service[^1] = sink;
        if (connectorCap != null && links > 1)
            service[1] = connectorCap;
        return (nodes, offers, service);
    }

    private static ScalarLtmReport Pair(RatePiece[] openOffer, RatePiece[] shutOffer, RatePiece[] shutCap, double horizon, bool reverse = false, bool ring = true)
    {
        var links = new[] { Aligned(), Aligned(), Aligned(), Aligned() };
        var nodes = new[]
        {
            ScalarNode.Source(0), ScalarNode.Connector(0, 1), ScalarNode.Sink(1),
            ScalarNode.Source(2), ScalarNode.Connector(2, 3), ScalarNode.Sink(3),
        };
        var offers = Blank(nodes.Length);
        var service = Blank(nodes.Length);
        offers[0] = openOffer;
        offers[3] = shutOffer;
        service[5] = shutCap;
        return Run(links, (nodes, offers, service), horizon, 5d, ring, reverse);
    }

    private static ScalarLtmReport Run(LinkDiagram[] links, (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) built, double horizon, double requested = 5d, bool ring = true, bool reverse = false)
    {
        Assert.True(Prepare(links, built.Nodes, built.Offers, built.Service, horizon, out var failure, out var engine, requested, ring, reverse), failure);
        var report = engine!.Execute();
        Assert.True(report.Failure == null, report.Failure);
        return report;
    }

    private static bool Prepare(
        LinkDiagram[] links, ScalarNode[] nodes, RatePiece[][] offers, RatePiece[][] service, double horizon,
        out string? failure, out ScalarLtmEngine? engine, double requested = 5d, bool ring = true, bool reverse = false)
    {
        var scenario = new ScalarLtmScenario
        {
            Links = links,
            Nodes = nodes,
            Offers = offers,
            Service = service,
            RequestedStepSeconds = requested,
            HorizonSeconds = horizon,
            Ring = ring,
            ReverseOrder = reverse,
            Trace = true,
        };
        return ScalarLtmEngine.TryPrepare(scenario, out engine, out failure);
    }

    private static LinkDiagram[] Repeat(int count, LinkDiagram diagram)
    {
        var links = new LinkDiagram[count];
        for (var index = 0; index < count; index++)
            links[index] = diagram;
        return links;
    }

    private static RatePiece[][] Blank(int count)
    {
        var rows = new RatePiece[count][];
        for (var index = 0; index < count; index++)
            rows[index] = Array.Empty<RatePiece>();
        return rows;
    }

    private static double[] Steps(double horizon, double dt, Func<int, double> value)
    {
        var count = (int)Math.Round(horizon / dt);
        var values = new double[count];
        for (var step = 0; step < count; step++)
            values[step] = value(step);
        return values;
    }

    private static double[] Repeat(double count, double value)
    {
        var values = new double[(int)count];
        for (var index = 0; index < values.Length; index++)
            values[index] = value;
        return values;
    }

    private static RatePiece Rate(double start, double end, double perSecond) =>
        new() { StartSeconds = start, EndSeconds = end, VehiclesPerSecond = perSecond };

    private static double Point(double[] trace, int step, int link, int links) => trace[step * links + link];

    private static double Point(double[] trace, int step) => trace[step];

    private static double Flow(double[] trace, int step, int link, int links) => trace[step * links + link];

    private static double Inventory(ScalarLtmReport report, int step, int link)
    {
        var links = report.Links.Length;
        return Point(report.TraceUpstream, step, link, links) - Point(report.TraceDownstream, step, link, links);
    }

    private static void Near(double expected, double actual, double tolerance = Analytical, string? label = null) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"{label} expected {expected:G17} actual {actual:G17}");
}
