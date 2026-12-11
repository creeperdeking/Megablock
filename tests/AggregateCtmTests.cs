using Xunit;

namespace Megablock.Tests;

public class AggregateCtmTests
{
    [Fact]
    public void Shortcut_matches_the_cell_transmission_helper()
    {
        var speed = 50d / 3.6d;
        var cell = FlowCell.Create(96d, speed, 1d);
        Assert.Equal(26.88d, cell.Storage, 9);
        var model = new CellModel
        {
            Geometry = cell,
            A = speed * 5d / 96d,
            B = 5d * 5d / 96d,
            QStep = 5d,
        };
        Assert.Equal(0.72337963d, model.A, 6);
        Assert.Equal(0.26041667d, model.B, 6);
        PhysicalRunInput.Sending(model, 0d, out var send0, out var receive0);
        Assert.Equal(0d, send0, 9);
        Assert.Equal(5d, receive0, 6);
        PhysicalRunInput.Sending(model, 10d, out var send, out var receive);
        Assert.Equal(5d, send, 6);
        Assert.Equal(4.39583333d, receive, 5);
        PhysicalRunInput.Sending(model, cell.Storage, out var jammedSend, out var jammedReceive);
        Assert.True(jammedSend > 0d);
        Assert.Equal(0d, jammedReceive, 9);
        RoadFlow.SendingReceiving(cell, 10d, 5d, out var expectedSend, out var expectedReceive);
        Assert.Equal(expectedSend, send, 9);
        Assert.Equal(expectedReceive, receive, 9);
        Assert.Equal(2d, DynamicDay.ThroughBudget(0.40d, 5d), 9);
        Assert.Equal(0.5d, DynamicDay.LeftBudget(0.20d, 5d), 9);
    }

    [Fact]
    public void Empty_network_keeps_zero_stock_and_restores_receiving()
    {
        var input = Compile(Line(), new[] { Parcel(0, 0, 0), Parcel(1, 0, 0) }, Open());
        Assert.Null(input.Failure);
        var run = AggregateRun.Start(input);
        Assert.True(run.Advance());
        Assert.Equal(0d, run.Scheduled, 12);
        Assert.Equal(0d, run.Road(), 12);
        Assert.Equal(0d, run.Arrivals, 12);
        var cell = input.Cells[0];
        RoadFlow.SendingReceiving(cell.Geometry, 0d, input.StepSeconds, out _, out var empty);
        Assert.Equal(empty, run.Receive(0), 9);
    }

    [Fact]
    public void A_pulse_cannot_cross_two_cells_in_one_step_and_mass_is_kept()
    {
        var settings = Pinned();
        var input = Compile(Line(), new[] { Parcel(0, 4, 0), Parcel(1, 0, 4) }, settings);
        Assert.Null(input.Failure);
        Assert.True(input.CellCount >= 2);
        var reference = DynamicDay.MatchedReference.Start(input, recordDetail: true);
        var candidate = AggregateRun.Start(input, recordDetail: true);
        Assert.True(reference.GeometryMatches(), $"dt {input.StepSeconds} cells {input.CellCount}");
        Step(reference, candidate, 1);
        Assert.Equal(0d, candidate.Cell(1), 8);
        Assert.True(candidate.Cell(0) > 0d);
        Step(reference, candidate, input.StepsPerBin - 1);
        var view = reference.View();
        Near(view.Scheduled, candidate.Scheduled, "scheduled");
        Near(view.Activity, candidate.Arrivals, "arrivals");
        Near(view.Scheduled, view.Road + view.Queued + view.Activity + view.Roundoff, "reference conservation");
        Near(0d, candidate.Finish().Residual, "candidate conservation");
    }

    [Fact]
    public void Diamond_splits_follow_the_destination_policy()
    {
        var settings = Pinned();
        foreach (var (equal, heavy) in new[] { (true, 50d), (false, 75d) })
        {
            var demand = Solve(Diamond(equal), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
            var input = PhysicalRunInput.Compile(demand, settings);
            Assert.Null(input.Failure);
            Assert.True(input.EstimatedBytes < PhysicalRunInput.MemoryCeiling);
            Assert.True(input.SlotCount > 0);
            Assert.True(input.SlotCount < 500);
            AssertSplits(input);
            var candidate = RunBins(input, 1, out var reference);
            Near(100d, candidate.Arrivals + candidate.Road + candidate.Queued + candidate.Roundoff, equal ? "even mass" : "skewed mass");
            Near(reference.View().Activity, candidate.Arrivals, "arrival parity");
            var heavyAdmitted = 0d;
            var lightAdmitted = 0d;
            for (var link = 0; link < demand.Graph.Links.Length; link++)
            {
                var edge = demand.Graph.Links[link];
                if (edge.From != 0)
                    continue;
                var admitted = candidate.AdmittedOf(link, 0);
                if (edge.To == 1)
                    heavyAdmitted += admitted;
                if (edge.To == 2)
                    lightAdmitted += admitted;
            }

            Near(heavy, heavyAdmitted, "heavy branch");
            Near(equal ? 50d : 25d, lightAdmitted, "light branch");
        }
    }

    [Fact]
    public void Two_homes_merge_and_purposes_stay_apart()
    {
        var settings = Pinned();
        var merged = Compile(Merge(), new[] { Parcel(0, 10, 0), Parcel(1, 6, 0), Parcel(2, 0, 16) }, settings);
        Assert.Null(merged.Failure);
        var shared = 0;
        foreach (var commodity in merged.Commodities)
        {
            if (merged.Demand.Graph.Links[commodity.Link].From == 2)
                shared++;
        }

        Assert.Equal(1, shared);
        var both = RunBins(merged, 1, out var mergedReference);
        Near(16d, both.Arrivals + both.Road + both.Queued + both.Roundoff, "merged mass");
        Near(mergedReference.View().Activity, both.Arrivals, "merged arrival parity");

        settings.ShoppingVisitsPercent = 100;
        settings.ShoppingCarModePercent = 100;
        settings.ShoppingOccupantsPerVehicle = 1;
        Pin(settings.Shopping, 0);
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 1, 1, 30, 0, 0),
            new TrafficParcel(1, 0, 1, 1, 0, 20, 40),
        };
        var mixed = Compile(Line(), parcels, settings);
        Assert.Null(mixed.Failure);
        var purposes = mixed.Commodities.Select(item => item.Purpose).Distinct().OrderBy(item => item).ToArray();
        Assert.Equal(new byte[] { 0, 1 }, purposes);
        var report = RunBins(mixed, 1, out var reference);
        Near(reference.View().Activity, report.Arrivals, "mixed arrivals");
        Assert.True(report.Arrival(1, 0, 0) > 0d);
        Assert.True(report.Arrival(1, 1, 0) > 0d);
        Near(report.Arrival(1, 0, 0) + report.Arrival(1, 1, 0), report.Arrivals, "purpose sum");
    }

    [Fact]
    public void A_blocked_branch_keeps_its_commitment()
    {
        var input = Compile(Diamond(equal: true, blockFirst: true), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, Pinned());
        Assert.Null(input.Failure);
        var report = RunBins(input, 1, out var reference);
        var view = reference.View();
        Near(100d, report.Arrivals + report.Road + report.Queued + report.Roundoff, "blocked mass");
        Near(50d, report.Queued, "blocked branch waits");
        Near(view.Queued, report.Queued, "queue parity");
        Near(view.Activity, report.Arrivals, "arrival parity");
        var blocked = 0d;
        foreach (var commodity in input.Commodities)
        {
            var edge = input.Demand.Graph.Links[commodity.Link];
            if (edge.From == 0 && edge.To == 1)
                blocked += report.AdmittedOf(commodity.Link, 0);
        }

        Near(0d, blocked, "blocked admission");
    }

    [Fact]
    public void Shared_receiver_splits_two_requests_of_three_into_two()
    {
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (0d, 1d), (1d, 0d), (2d, 0d) },
            new[]
            {
                (0, 2, 50d, 10d, 20000d),
                (1, 2, 50d, 10d, 20000d),
                (2, 3, 50d, 10d, 2880d),
            },
            new[] { (0, 0), (1, 1), (2, 3) },
            3, 10, 30);
        var downstream = Link(graph, 2, 3);
        var options = new PhysicalOptions
        {
            Seeds = new[]
            {
                new StockSeed(Link(graph, 0, 2), 0, 2, true, false, downstream, 3d),
                new StockSeed(Link(graph, 1, 2), 0, 2, true, false, downstream, 3d),
            },
        };
        var input = PhysicalRunInput.Compile(Solve(graph, new[] { Parcel(0, 0, 0), Parcel(1, 0, 0), Parcel(2, 0, 0) }, Open()), Open(), options);
        Assert.Null(input.Failure);
        var reference = DynamicDay.MatchedReference.Start(input, recordDetail: true);
        var candidate = AggregateRun.Start(input, recordDetail: true);
        Step(reference, candidate, 1);
        var grants = new List<GrantView>();
        candidate.CopyGrants(grants);
        var moved = grants.Where(item => !item.Queue && item.Next == downstream).Sum(item => item.Amount);
        Near(4d, moved, "admitted to the shared cell");
        var byLink = grants.Where(item => !item.Queue).GroupBy(item => item.Link).Select(group => group.Sum(item => item.Amount)).OrderBy(item => item).ToArray();
        Assert.Equal(2, byLink.Length);
        Near(2d, byLink[0], "first request");
        Near(2d, byLink[1], "second request");
    }

    [Fact]
    public void Signal_budgets_match_the_green_and_a_missing_phase_uses_fallback()
    {
        var (graph, incoming, through, left) = SignalArms();
        var options = new PhysicalOptions
        {
            Greens = new[] { new GreenPatch(incoming, 0, 0.20d, 0.40d) },
            Seeds = new[]
            {
                new StockSeed(incoming, 0, 1, true, false, through, 7d),
                new StockSeed(incoming, 0, 2, true, false, left, 7d),
            },
        };
        var input = PhysicalRunInput.Compile(Quiet(graph, 3), Open(), options);
        Assert.Null(input.Failure);
        var reference = DynamicDay.MatchedReference.Start(input, recordDetail: true);
        var candidate = AggregateRun.Start(input, recordDetail: true);
        Step(reference, candidate, 1);
        var grants = BagGrants(candidate);
        Near(2d, grants[(incoming, through, false)], "through grant");
        Near(0.5d, grants[(incoming, left, false)], "left grant");
        var referenceGrants = BagGrants(reference);
        Near(referenceGrants[(incoming, through, false)], grants[(incoming, through, false)], "through parity");
        Near(referenceGrants[(incoming, left, false)], grants[(incoming, left, false)], "left parity");

        var blocked = new PhysicalOptions
        {
            Greens = new[] { new GreenPatch(incoming, 0, 0d, 0d) },
            Seeds = new[] { new StockSeed(incoming, 0, 1, true, false, through, 4d) },
        };
        var missing = PhysicalRunInput.Compile(Quiet(graph, 3), Open(), blocked);
        Assert.Null(missing.Failure);
        var refMissing = DynamicDay.MatchedReference.Start(missing, recordDetail: true);
        var aggMissing = AggregateRun.Start(missing, recordDetail: true);
        Step(refMissing, aggMissing, 1);
        Assert.True(refMissing.View().Fallback > 0);
        Assert.Equal(refMissing.View().Fallback, aggMissing.FallbackSteps);
        Near(refMissing.View().Road + refMissing.View().Activity, aggMissing.Road() + aggMissing.Arrivals, "fallback mass");
    }

    [Fact]
    public void Jam_stops_the_upstream_cell_and_a_second_run_matches()
    {
        var settings = Pinned();
        var input = Compile(Line(), new[] { Parcel(0, 0, 0), Parcel(1, 0, 0) }, settings);
        var storage = input.Cells[1].Geometry.Storage;
        var link = Link(input.Demand.Graph, 0, 1);
        var seeded = PhysicalRunInput.Compile(input.Demand, settings, new PhysicalOptions
        {
            Seeds = new[]
            {
                new StockSeed(link, 0, 1, true, false, -1, 1d),
                new StockSeed(link, 1, 1, true, false, -1, storage),
            },
        });
        Assert.Null(seeded.Failure);
        var reference = DynamicDay.MatchedReference.Start(seeded, recordDetail: true);
        var candidate = AggregateRun.Start(seeded, recordDetail: true);
        Step(reference, candidate, 1);
        Near(1d, candidate.Cell(0), "upstream stays");
        Assert.True(candidate.Cell(1) <= storage + 1e-6);

        var again = Compile(Line(), new[] { Parcel(0, 8, 0), Parcel(1, 0, 8) }, settings);
        var first = AggregateRun.Run(again, 1);
        var second = AggregateRun.Run(again, 1);
        Near(first.Arrivals, second.Arrivals, "repeat arrivals");
        Near(first.Road, second.Road, "repeat road");
        Near(first.DischargeOf(link, 0), second.DischargeOf(link, 0), "repeat discharge");
    }

    [Fact]
    public void A_short_link_shrinks_the_step_and_a_link_without_cells_is_rejected()
    {
        var settings = Pinned();
        var shortGraph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 10d, 50d, 3600d), (1, 0, 200d, 20d, 3600d) },
            new[] { (0, 0), (1, 1) },
            2, 10, 30);
        var timed = Compile(shortGraph, new[] { Parcel(0, 2, 0), Parcel(1, 0, 2) }, settings);
        Assert.Null(timed.Failure);
        Assert.True(timed.StepSeconds < 5d);
        Assert.True(timed.StepsPerBin > 120);
        var report = AggregateRun.Run(timed, 1);
        Near(0d, report.Residual, "short-link conservation");

        var broken = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 0.5d, 10d, 3600d), (1, 0, 200d, 20d, 3600d) },
            new[] { (0, 0), (1, 1) },
            2, 10, 30);
        var rejected = Compile(broken, new[] { Parcel(0, 2, 0), Parcel(1, 0, 2) }, settings);
        Assert.False(string.IsNullOrEmpty(rejected.Failure));
    }

    [Fact]
    public void Zero_road_mass_arrives_without_a_link_and_same_block_does_not_load_the_road()
    {
        var settings = Pinned();
        var shared = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 80d, 10d, 3600d), (1, 0, 80d, 10d, 3600d) },
            new[] { (0, 0), (1, 0) },
            2, 10, 30);
        var offer = PhysicalRunInput.Compile(
            Solve(shared, new[] { Parcel(0, 0, 0), Parcel(1, 0, 0) }, settings),
            settings,
            new PhysicalOptions { Offers = new[] { new ExogenousOffer(0, 1, true, false, 0, 5d) } });
        Assert.Null(offer.Failure);
        var report = AggregateRun.Run(offer, 1);
        Near(5d, report.Arrivals, "direct arrival");
        Near(0d, report.Road, "no road");
        Near(0d, report.AdmittedOf(0, 0) + report.AdmittedOf(1, 0), "no admission");

        var alone = Compile(
            BoulevardGraph.FromDirected(new[] { (0d, 0d) }, Array.Empty<(int, int, double, double, double)>(), new[] { (0, 0) }, 1, 10, 30),
            new[] { new TrafficParcel(0, 0, 1, 1, 40, 40, 0) },
            settings);
        Assert.Null(alone.Failure);
        Assert.Equal(0d, alone.ServedVehicles, 9);
        Assert.Equal(0d, AggregateRun.Run(alone, 1).Scheduled, 9);
    }

    [Fact]
    public void Return_offer_reaches_the_home_sink()
    {
        var settings = Pinned();
        var input = PhysicalRunInput.Compile(
            Solve(Line(), new[] { Parcel(0, 0, 0), Parcel(1, 0, 0) }, settings),
            settings,
            new PhysicalOptions { Offers = new[] { new ExogenousOffer(1, 0, true, true, 0, 3d) } });
        Assert.Null(input.Failure);
        Assert.Contains(input.Commodities, item => item.Leg == 1 && item.Destination == 0);
        var report = RunBins(input, 1, out var reference);
        Near(3d, report.Arrivals + report.Road + report.Queued + report.Roundoff, "return mass");
        Near(reference.View().Home, report.Arrival(0, 0, 1), "return parity");
        Assert.True(report.Arrival(0, 0, 1) > 2.5d);
        Assert.Equal(0d, report.Arrival(1, 0, 0), 9);
    }

    [Fact]
    public void Coarser_cells_keep_conservation_and_the_uniform_step_table()
    {
        var speed = 50d / 3.6d;
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 384d, speed, 3600d), (1, 0, 384d, speed, 3600d) },
            new[] { (0, 0), (1, 1) },
            2, 10, 30);
        var demand = Solve(graph, new[] { Parcel(0, 12, 0), Parcel(1, 0, 12) }, Pinned());
        var expected = new[]
        {
            (100d, 5d, 4, 120, 5d),
            (100d, 7d, 4, 87, 600d / 87d),
            (200d, 5d, 2, 120, 5d),
            (200d, 14d, 2, 44, 600d / 44d),
            (400d, 5d, 1, 120, 5d),
            (400d, 28d, 1, 22, 600d / 22d),
        };
        AggregateReport? fine = null;
        foreach (var (target, cap, cells, steps, dt) in expected)
        {
            var input = PhysicalRunInput.Compile(demand, demand.Parcels.Length == 0 ? Pinned() : Pinned(), new PhysicalOptions
            {
                Resolution = new CtmResolution { CellTargetMeters = target, MaxStepSeconds = cap },
            });
            Assert.Null(input.Failure);
            Assert.Equal(cells * 2, input.CellCount);
            Assert.Equal(steps, input.StepsPerBin);
            Assert.Equal(dt, input.StepSeconds, 6);
            Assert.True(input.StepSeconds <= cap + 1e-9);
            var report = AggregateRun.Run(input, 1);
            Near(0d, report.Residual, $"conservation {target}/{cap}");
            Near(12d, report.Arrivals + report.Road + report.Queued + report.Roundoff, $"mass {target}/{cap}");
            fine ??= report;
        }

        var coarse = PhysicalRunInput.Compile(demand, Pinned(), new PhysicalOptions
        {
            Resolution = new CtmResolution { CellTargetMeters = 200d, MaxStepSeconds = 14d },
        });
        var coarseReport = AggregateRun.Run(coarse, 1);
        Near(fine!.Arrivals, coarseReport.Arrivals, "uncongested coarse arrivals");
    }

    [Fact]
    public void Shopping_and_return_replays_match_the_compiled_routes()
    {
        var settings = Open();
        settings.ShoppingVisitsPercent = 100;
        settings.ShoppingCarModePercent = 100;
        settings.ShoppingOccupantsPerVehicle = 1;
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 1, 1, 80, 0, 0),
            new TrafficParcel(1, 0, 1, 1, 0, 40, 50),
        };
        var demand = Solve(Line(), parcels, settings);
        var plan = TrafficDemand.CompileRoutes(demand, settings);
        var routing = DestinationRouting.Compile(demand.Graph, new[] { 0, 1 });
        var shop = new double[demand.Graph.Links.Length];
        var back = new double[demand.Graph.Links.Length];
        foreach (var tour in plan.Tours)
        {
            var outbound = routing.Replay(demand.Graph, tour.Home, tour.Activity, tour.Daily);
            var returning = routing.Replay(demand.Graph, tour.Activity, tour.Home, tour.Daily);
            Assert.Equal(tour.Daily, outbound.Arrived, 6);
            Assert.Equal(tour.Daily, returning.Arrived, 6);
            for (var link = 0; link < shop.Length; link++)
            {
                if (!tour.Work)
                    shop[link] += outbound.Flow[link];
                back[link] += returning.Flow[link];
            }
        }

        for (var link = 0; link < shop.Length; link++)
        {
            Assert.Equal(plan.ShopOut[link], shop[link], 4);
            Assert.Equal(plan.WorkBack[link] + plan.ShopBack[link], back[link], 4);
        }
    }

    private static void Step(DynamicDay.MatchedReference reference, AggregateRun candidate, int count)
    {
        var roadA = new List<CommodityView>();
        var roadB = new List<CommodityView>();
        var queueA = new List<CommodityView>();
        var queueB = new List<CommodityView>();
        for (var index = 0; index < count; index++)
        {
            Assert.True(reference.Advance());
            Assert.True(candidate.Advance(), candidate.Failure);
            var view = reference.View();
            Near(view.Scheduled, candidate.Scheduled, $"scheduled step {candidate.Step}");
            Near(view.Road, candidate.Road(), $"road step {candidate.Step}");
            Near(view.Queued, candidate.Queued(), $"queue step {candidate.Step}");
            Near(view.Activity + view.Home, candidate.Arrivals, $"arrivals step {candidate.Step}");
            Near(view.Roundoff, candidate.Roundoff, $"roundoff step {candidate.Step}");
            reference.CopyRoad(roadA);
            candidate.CopyRoad(roadB);
            CompareBags(Bag(roadA), Bag(roadB), $"road commodity step {candidate.Step}");
            reference.CopyQueues(queueA);
            candidate.CopyQueues(queueB);
            CompareBags(Bag(queueA), Bag(queueB), $"queue commodity step {candidate.Step}");
            var offered = candidate.Scheduled + candidate.Initial;
            var residual = Math.Abs(offered - (candidate.Road() + candidate.Queued() + candidate.Arrivals + candidate.Roundoff));
            var limit = 1e-7 + 1e-10 * Math.Abs(offered);
            Assert.True(residual <= limit, $"residual {residual} at step {candidate.Step}");
        }
    }

    private static AggregateReport RunBins(PhysicalRunInput input, int bins, out DynamicDay.MatchedReference reference)
    {
        reference = DynamicDay.MatchedReference.Start(input, bins);
        var candidate = AggregateRun.Start(input, bins);
        Assert.True(reference.GeometryMatches());
        var steps = bins * input.StepsPerBin;
        Step(reference, candidate, steps);
        return candidate.Finish();
    }

    private static void CompareBags(
        Dictionary<(int Cell, int Link, int Destination, byte Purpose, byte Leg, int Next), double> expected,
        Dictionary<(int Cell, int Link, int Destination, byte Purpose, byte Leg, int Next), double> actual,
        string message)
    {
        var keys = new HashSet<(int, int, int, byte, byte, int)>(expected.Keys);
        keys.UnionWith(actual.Keys);
        foreach (var key in keys)
        {
            expected.TryGetValue(key, out var left);
            actual.TryGetValue(key, out var right);
            Near(left, right, $"{message} {key}");
        }
    }

    private static Dictionary<(int Cell, int Link, int Destination, byte Purpose, byte Leg, int Next), double> Bag(List<CommodityView> rows)
    {
        var bag = new Dictionary<(int, int, int, byte, byte, int), double>();
        foreach (var row in rows)
        {
            var key = (row.Cell, row.Link, row.Destination, row.Purpose, row.Leg, row.Next);
            bag[key] = bag.GetValueOrDefault(key) + row.Amount;
        }

        return bag;
    }

    private static Dictionary<(int Link, int Next, bool Queue), double> BagGrants(AggregateRun run)
    {
        var rows = new List<GrantView>();
        run.CopyGrants(rows);
        return BagGrantRows(rows);
    }

    private static Dictionary<(int Link, int Next, bool Queue), double> BagGrants(DynamicDay.MatchedReference run)
    {
        var rows = new List<GrantView>();
        run.CopyGrants(rows);
        return BagGrantRows(rows);
    }

    private static Dictionary<(int Link, int Next, bool Queue), double> BagGrantRows(List<GrantView> rows)
    {
        var bag = new Dictionary<(int, int, bool), double>();
        foreach (var row in rows)
        {
            var key = (row.Link, row.Next, row.Queue);
            bag[key] = bag.GetValueOrDefault(key) + row.Amount;
        }

        return bag;
    }

    private static void AssertSplits(PhysicalRunInput input)
    {
        var groups = new Dictionary<(int Link, int Destination, byte Purpose, byte Leg), double>();
        foreach (var commodity in input.Commodities)
        {
            if (commodity.TransitionCount == 0)
                continue;
            var sum = 0d;
            for (var index = 0; index < commodity.TransitionCount; index++)
            {
                var transition = input.Transitions[commodity.TransitionStart + index];
                Assert.True(transition.Probability >= -1e-12);
                Assert.True((uint)transition.TargetSlot < (uint)input.SlotCount);
                sum += transition.Probability;
            }

            var key = (commodity.Link, commodity.Destination, commodity.Purpose, commodity.Leg);
            groups[key] = sum;
        }

        foreach (var pair in groups)
            Assert.Equal(1d, pair.Value, 6);
    }

    private static void Near(double expected, double actual, string message)
    {
        var limit = 1e-8 + 1e-9 * Math.Max(Math.Abs(expected), Math.Abs(actual));
        Assert.True(Math.Abs(expected - actual) <= limit, $"{message}: expected {expected:0.########} actual {actual:0.########}");
    }

    private static PhysicalRunInput Compile(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings) =>
        PhysicalRunInput.Compile(Solve(graph, parcels, settings), settings);

    internal static TrafficDemandResult Quiet(BoulevardGraph graph, int blocks)
    {
        var parcels = new TrafficParcel[blocks];
        for (var index = 0; index < blocks; index++)
            parcels[index] = new TrafficParcel(index, 0, 1, 1, 0, 0, 0);
        return Solve(graph, parcels, Open());
    }

    private static TrafficDemandResult Solve(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings) =>
        TrafficDemand.Solve(graph, parcels, settings);

    private static TrafficSettings Open() => new()
    {
        EmployedResidentPercent = 100,
        WorkplaceAttendancePercent = 100,
        ShoppingVisitsPercent = 0,
        WorkCarModePercent = 100,
        ShoppingCarModePercent = 100,
        WorkOccupantsPerVehicle = 1,
        ShoppingOccupantsPerVehicle = 1,
        TauWorkSeconds = 100000,
        TauShopSeconds = 100000,
    };

    private static TrafficSettings Pinned()
    {
        var settings = Open();
        Pin(settings.ToWork, 0);
        Array.Clear(settings.FromWork);
        Array.Clear(settings.Shopping);
        return settings;
    }

    private static void Pin(double[] steps, int bin)
    {
        Array.Clear(steps);
        steps[bin] = 100d;
    }

    private static TrafficParcel Parcel(int x, double population, double jobs) =>
        new(x, 0, 1, 1, population, jobs, 0);

    private static BoulevardGraph Line() => BoulevardGraph.FromDirected(
        new[] { (0d, 0d), (1d, 0d) },
        new[] { (0, 1, 200d, 20d, 3600d), (1, 0, 200d, 20d, 3600d) },
        new[] { (0, 0), (1, 1) },
        2, 10, 30);

    private static BoulevardGraph Merge() => BoulevardGraph.FromDirected(
        new[] { (0d, 0d), (0d, 1d), (1d, 0d), (2d, 0d) },
        new[]
        {
            (0, 2, 200d, 20d, 3600d), (2, 0, 200d, 20d, 3600d),
            (1, 2, 200d, 20d, 3600d), (2, 1, 200d, 20d, 3600d),
            (2, 3, 200d, 20d, 3600d), (3, 2, 200d, 20d, 3600d),
        },
        new[] { (0, 0), (1, 1), (2, 3) },
        3, 10, 30);

    internal static BoulevardGraph Diamond(bool equal, bool blockFirst = false)
    {
        var edges = new List<(int, int, double, double, double)>();
        void Add(int from, int to, double capacity)
        {
            edges.Add((from, to, 200d, 20d, capacity));
            edges.Add((to, from, 200d, 20d, 3600d));
        }

        if (equal)
        {
            Add(0, 1, blockFirst ? 0d : 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }
        else
        {
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }

        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, -1d), (1d, 1d), (2d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2, 10, 30);
    }

    internal static (BoulevardGraph Graph, int Incoming, int Through, int Left) SignalArms()
    {
        var edges = new List<(int, int, double, double, double)>();
        void Both(int from, int to)
        {
            edges.Add((from, to, 50d, 10d, 20000d));
            edges.Add((to, from, 50d, 10d, 20000d));
        }

        Both(0, 1);
        Both(1, 2);
        Both(1, 3);
        Both(1, 4);
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (1d, -1d), (1d, 1d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 2), (2, 3) },
            3, 10, 30);
        return (graph, Link(graph, 0, 1), Link(graph, 1, 2), Link(graph, 1, 3));
    }

    private static int Link(BoulevardGraph graph, int from, int to)
    {
        for (var index = 0; index < graph.Links.Length; index++)
        {
            if (graph.Links[index].From == from && graph.Links[index].To == to)
                return index;
        }

        throw new InvalidOperationException($"No link {from}->{to}");
    }
}
