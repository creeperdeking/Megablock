using Xunit;

namespace Megablock.Tests;

public class CommodityLtmTests
{
    internal static RatePiece Rate(double from, double until, double rate) =>
        new() { StartSeconds = from, EndSeconds = until, VehiclesPerSecond = rate };

    internal static PhysicalRunInput Compile(BoulevardGraph graph, ExogenousOffer[] offers,
        bool linkOnly = true, GreenPatch[]? greens = null, double h = 5)
    {
        var settings = new TrafficSettings();
        var parcels = Enumerable.Range(0, graph.Gates.Length)
            .Select(i => new TrafficParcel(i, 0, 1, 1, 0, 0, 0)).ToArray();
        var demand = TrafficDemand.Solve(graph, parcels, settings);
        var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions {
            LinkOnly = linkOnly, Offers = offers, Greens = greens ?? Array.Empty<GreenPatch>(),
            Resolution = new CtmResolution { MaxStepSeconds = h, MatchLinkTriangle = true }
        });
        Assert.Null(input.Failure);
        return input;
    }

    internal static PhysicalRunInput Chain(int links, int labels, double length = 384, double capacity = 3600,
        double speed = 50 / 3.6, bool linkOnly = true)
    {
        var graph = BoulevardGraph.FromDirected(Enumerable.Range(0, links+1).Select(i => ((double)i, 0d)).ToArray(),
            Enumerable.Range(0, links).Select(i => (i, i+1, length, speed, capacity)).ToArray(),
            Enumerable.Range(0, labels+1).Select(i => (i, i == 0 ? 0 : links)).ToArray(), labels+1, 10, 30);
        return Compile(graph, Enumerable.Range(1, labels)
            .Select(i => new ExogenousOffer(0, i, true, false, 0, 600d/labels)).ToArray(), linkOnly);
    }

    [Theory]
    [InlineData(1, 1, 384, 5)]
    [InlineData(1, 2, 384, 5)]
    [InlineData(2, 2, 384, 20)]
    [InlineData(10, 2, 384, 10)]
    [InlineData(100, 1, 384, 5)]
    [InlineData(2, 2, 50, 20)]
    [InlineData(1, 2, 5000, 5)]
    public void Scalar_reference_matches_every_step(int count, int labels, double length, double cap)
    {
        var input = Chain(count, labels, length);
        Assert.Empty(input.Cells);
        int bins = count == 100 ? 12 : 4;
        var offer = new[] { Rate(0, 160, 1.2), Rate(1200, 1237, 0.35) };
        var sink = new[] { Rate(0, 190, 0), Rate(190, 321, 0.4) };
        var connector = new[] { Rate(35, 38, 0), Rate(38, 43, 2), Rate(84, 121, 0.25) };
        var nodes = Enumerable.Range(0, count + 1).Select(i => i == 0 ? ScalarNode.Source(0) :
            i == count ? ScalarNode.Sink(i-1) : ScalarNode.Connector(i-1, i)).ToArray();
        var offers = nodes.Select(_ => Array.Empty<RatePiece>()).ToArray();
        var caps = nodes.Select(_ => Array.Empty<RatePiece>()).ToArray();
        offers[0] = offer;
        caps[count] = sink;
        var service = new List<BoundaryService> { new(count-1, -1, sink) };
        if (count > 1)
        {
            service.Add(new BoundaryService(0, 1, connector));
            caps[1] = connector;
        }
        var scenario = new ScalarLtmScenario {
            Links = Enumerable.Repeat(LinkDiagram.Boulevard(length), count).ToArray(),
            Nodes = nodes, Offers = offers, Service = caps, RequestedStepSeconds = cap,
            HorizonSeconds = bins * 600, Trace = true, Ring = false
        };
        Assert.True(ScalarLtmEngine.TryPrepare(scenario, out var scalar, out var failure), failure);
        var oracle = scalar!.Execute();
        Assert.Null(oracle.Failure);
        var fractions = labels == 1 ? new[] { 1d } : new[] { 0.4, 0.6 };
        var run = new MulticommodityLtmRun(input, new LtmOptions {
            StepCap = cap, Bins = bins, CheckEveryStep = true, Service = service.ToArray(),
            SourceRates = fractions.Select(f => offer.Select(p => Rate(p.StartSeconds, p.EndSeconds,
                p.VehiclesPerSecond*f)).ToArray()).ToArray()
        });
        Assert.Equal(oracle.StepSeconds, run.Grid.StepSeconds, 10);
        for (int step = 0; step < oracle.Steps; step++)
        {
            Assert.True(run.Advance());
            for (int i = 0; i < count; i++)
            {
                int j = step*count+i;
                Near(oracle.TraceAdmitted[j], run.Boundaries.Enter[i]);
                Near(oracle.TraceDischarged[j], run.Boundaries.Leave[i]);
                Near(oracle.TraceUpstream[j+count], run.Boundaries.A[i]);
                Near(oracle.TraceDownstream[j+count], run.Boundaries.B[i]);
            }
            for (int q = 0; q < labels; q++)
            {
                Near(oracle.TraceQueue[step+1]*fractions[q], run.Queues[q]);
                Near(oracle.TraceCompleted[step+1]*fractions[q], run.Arrivals[(q+1)*4]);
            }
        }
        var report = run.Finish();
        Assert.Equal(oracle.Time.Total.TotalSeconds, report.Time.Total.TotalSeconds, 5);
        Assert.Equal(0, run.Pending);
        Assert.Equal(0, report.LiveAtBin[bins-1]);
        Assert.Equal(0, report.Roundoff);
    }

    [Fact]
    public void Alternate_labels_overtake_a_strict_fifo_batch_after_closure()
    {
        var input = Chain(1, 2);
        var rates = new[] { new[] { Rate(0, 5, 1) }, new[] { Rate(5, 10, 1) } };
        var run = new MulticommodityLtmRun(input, new LtmOptions {
            Bins = 1, CheckEveryStep = true, SourceRates = rates,
            Service = new[] { new BoundaryService(0, -1, new[] { Rate(0, 50, 0) }) }
        });
        var fifo = new Queue<(int Key, double Stock)>(new[] { (4, 5d), (8, 5d) });
        for (int n = 0; n < 10; n++) Assert.True(run.Advance());
        Near(10, run.Eligible.ToArray().Sum());
        Assert.True(run.Advance());
        var first = fifo.Dequeue();
        Near(first.Stock, run.Boundaries.Leave[0]);
        Near(2.5, first.Stock - run.Arrivals[first.Key]);
        Near(2.5, run.Arrivals[fifo.Peek().Key]);
        while (run.Advance()) { }
        Near(5, run.Arrivals[4]);
        Near(5, run.Arrivals[8]);
        Assert.Equal(0, run.Pending);
    }

    [Fact]
    public void Purpose_leg_direct_and_return_keys_are_distinct_and_order_invariant()
    {
        var graph = BoulevardGraph.FromDirected(new[] { (0d,0d), (1d,0d) },
            new[] { (0,1,384d,14d,3600d), (1,0,384d,14d,3600d) },
            new[] { (0,0), (1,1), (2,0) }, 3, 10, 30);
        var input = Compile(graph, new[] {
            new ExogenousOffer(0,1,true,false,0,200), new ExogenousOffer(0,1,false,false,0,400),
            new ExogenousOffer(0,1,true,true,0,300), new ExogenousOffer(0,2,true,false,0,150)
        });
        var left = new MulticommodityLtmRun(input, new LtmOptions { Bins = 3, CheckEveryStep = true });
        var right = new MulticommodityLtmRun(input, new LtmOptions { Bins = 3, ReverseRequests = true, CheckEveryStep = true });
        while (left.Advance())
        {
            Assert.True(right.Advance());
            for (int i = 0; i < left.Arrivals.Length; i++)
                Near(left.Arrivals[i], right.Arrivals[i]);
        }
        var report = left.Finish();
        Near(200, report.Arrival(1,0,0));
        Near(400, report.Arrival(1,1,0));
        Near(300, report.Arrival(1,0,1));
        Near(150, report.Time.Direct);
        Near(900, report.Time.SourceAdmitted);
        Near(1050, report.BinArrivals.Sum());
        Near(0, left.HeldByKey.Sum());
        Assert.Equal(report.Time.Total.RoadVehicleSeconds, report.RoadTime.Sum(), 6);
        Assert.Equal(report.Time.Total.QueueVehicleSeconds, report.Time.BySource.Sum(s => s.QueueVehicleSeconds), 6);
        input.Transitions[0] = new SlotTransition { TargetSlot = 2, Probability = 1 };
        Assert.Throws<ArgumentException>(() => new MulticommodityLtmRun(input));
    }

    [Fact]
    public void Closed_links_preserve_queues_and_service_validation_is_shared()
    {
        var input = Chain(1, 2, capacity: 0);
        Assert.Throws<ArgumentException>(() => AggregateRun.Start(input));
        Assert.Throws<InvalidOperationException>(() => DynamicDay.MatchedReference.Start(input));
        var run = new MulticommodityLtmRun(input, new LtmOptions { Bins = 1, CheckEveryStep = true });
        while (run.Advance()) { }
        var report = run.Finish();
        Near(600, report.Queued);
        Near(0, report.Road);
        Assert.True(double.IsNaN(report.MeanOccupancy(0, 0)));
        Assert.Throws<ArgumentException>(() => new MulticommodityLtmRun(input, new LtmOptions {
            Service = new[] { new BoundaryService(0, -1, new[] { Rate(0, 4, 0), Rate(3, 5, 1) }) }
        }));
    }

    internal static void Near(double a, double b) => Assert.InRange(Math.Abs(a-b), 0, 1e-9);
}
