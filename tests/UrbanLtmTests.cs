using Xunit;
using static Megablock.Tests.CommodityLtmTests;

namespace Megablock.Tests;

public class UrbanLtmTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(true, false, 300)]
    [InlineData(false, false, 450)]
    [InlineData(true, true, 0)]
    public void Physical_cycles_are_legal_and_diamonds_keep_their_committed_split(bool equal, bool blocked, double first)
    {
        var graph = AggregateCtmTests.Diamond(equal, blocked);
        var input = Compile(graph, new[] { new ExogenousOffer(0, 1, true, false, 0, 600) });
        var report = Run(input, 3);
        double viaFirst = 0;
        for (int i = 0; i < graph.Links.Length; i++)
            if (graph.Links[i].From == 0 && graph.Links[i].To == 1) viaFirst += report.AdmittedOf(i, 0);
        Near(first, viaFirst);
        Near(blocked ? 300 : 600, report.Arrivals);
        Near(blocked ? 300 : 0, report.Queued);
    }

    [Fact]
    public void Held_turn_reduces_through_service_and_reopening_drains_the_exact_labels()
    {
        var graph = Fork(3600);
        var input = Compile(graph, Load());
        var run = new MulticommodityLtmRun(input, new LtmOptions {
            Bins = 3, CheckEveryStep = true,
            Service = new[] { new BoundaryService(0, 2, new[] { Rate(0, 210, 0) }) }
        });
        double early = 0, late = 0, dischargeAt195 = 0;
        for (var n = 0; n < 42; n++)
        {
            Assert.True(run.Advance());
            Near(0, run.Boundaries.Enter[2]);
            if (n is >= 2 and < 6) early += run.Boundaries.Enter[1];
            if (n >= 38) late += run.Boundaries.Enter[1];
            if (n == 38) dischargeAt195 = run.Boundaries.B[0];
            Assert.InRange(run.Boundaries.A[0] - run.Boundaries.B[0], 0, 28 + 1e-9);
        }
        Assert.True(early > 0 && late < early * 0.1, $"early {early} late {late}");
        output.WriteLine($"Through {early} then {late}, held at source {run.Queues[0] + run.Queues[1]}");
        Assert.True(run.Queues[0] + run.Queues[1] > 100);
        Near(0, run.Arrivals[8]);
        // [210,215] may use space freed by through traffic before 195 s.
        // The reopened turn cannot contribute to that delayed supply.
        var space = dischargeAt195 + 28 - run.Boundaries.A[0];
        Assert.True(run.Advance());
        Assert.True(run.Boundaries.Enter[2] > 0);
        Near(space, run.Boundaries.Enter[0]);
        output.WriteLine($"Reopen admitted {space}, turn discharge {run.Boundaries.Enter[2]}");
        while (run.Advance()) { }
        Near(300, run.Arrivals[4]);
        Near(300, run.Arrivals[8]);
        Near(0, run.Finish().Queued);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Removing_a_permanent_bottleneck_improves_both_engines(bool link)
    {
        AggregateReport Test(double capacity)
        {
            var input = Compile(Fork(capacity), Load(), link);
            return link ? Run(input, 3) : AggregateRun.Run(input, 3);
        }
        var blocked = Test(0);
        var open = Test(3600);
        foreach (var r in new[] { blocked, open })
            output.WriteLine($"LTM {link}, arrivals {r.Arrivals}, held {r.Queued}, road {r.Road}, time {r.Time.Total.TotalSeconds}");
        Near(0, blocked.Arrival(2, 0, 0));
        Assert.True(blocked.Arrival(1, 0, 0) > 0);
        Assert.True(blocked.Queued > 0);
        Assert.True(open.Arrivals > blocked.Arrivals && open.Time.Total.TotalSeconds < blocked.Time.Total.TotalSeconds);
        Assert.InRange(open.Arrivals, 599.999, 600.001);
        Assert.InRange(Math.Abs(blocked.Residual), 0, 1e-7);
    }

    [Fact]
    public void Consistent_past_admissions_can_gridlock_a_cycle_without_losing_mass()
    {
        var graph = BoulevardGraph.FromDirected(new[] { (0d,0d), (1d,0d), (1d,1d), (0d,1d) },
            Enumerable.Range(0,4).Select(i => (i,(i+1)%4,100d,10d,3600d)).ToArray(),
            Enumerable.Range(0,4).Select(i => (i,i)).ToArray(),4,10,30);
        var input = Compile(graph, Enumerable.Range(0,4)
            .Select(i => new ExogenousOffer(i,(i+2)%4,true,false,0,600)).ToArray());
        var run = new MulticommodityLtmRun(input, new LtmOptions {
            Bins = 2, CheckEveryStep = true,
            Service = Enumerable.Range(0,4).Select(i => new BoundaryService(i,(i+1)%4,new[] { Rate(0,100,0) })).ToArray()
        });
        while (run.Advance())
        {
            for (int i = 0; i < 4; i++) Near(0, run.Boundaries.Leave[i]);
        }
        var r = run.Finish();
        Near(112,r.Road);
        Near(2288,r.Queued);
        Near(0,r.Arrivals);
        Near(0,r.Residual);
    }

    [Fact]
    public void Mid_edge_access_competes_with_continuing_traffic_and_local_arrivals()
    {
        var graph = BoulevardGraph.FromDirected(new[] { (0d,0d),(1d,0d),(2d,0d) },
            new[] { (0,1,200d,20d,3600d),(1,2,200d,20d,2880d) },
            new[] { (0,0),(1,1),(2,2) },3,10,30);
        var input = Compile(graph, new[] { new ExogenousOffer(0,2,true,false,0,360),
            new ExogenousOffer(1,2,false,false,0,360), new ExogenousOffer(0,1,true,false,0,120) });
        Assert.Empty(input.Demand.Junctions);
        var run = new MulticommodityLtmRun(input, new LtmOptions { Bins = 3, CheckEveryStep = true });
        for (int n = 0; n < 3; n++) Assert.True(run.Advance());
        var grants = run.Requests.ToArray().Where(r => r.To == 1).ToArray();
        Assert.Equal(2, grants.Length);
        Assert.All(grants, g => Near(2, g.Amount));
        Near(1, run.Arrivals[4]);
        while (run.Advance()) { }
        Near(120,run.Arrivals[4]);
        Near(360,run.Arrivals[8]);
        Near(360,run.Arrivals[10]);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(2000)]
    public void Signal_recovery_keeps_long_and_short_links_whole(double length)
    {
        var graph = BoulevardGraph.FromDirected(new[] { (0d,0d),(1d,0d),(2d,0d),(1d,-1d) },
            new[] { (0,1,length,20d,3600d),(1,0,length,20d,3600d),
                (1,2,200d,20d,3600d),(2,1,200d,20d,3600d),
                (1,3,200d,20d,3600d),(3,1,200d,20d,3600d) },
            new[] { (0,0),(1,2),(2,3) },3,10,30);
        var input = Compile(graph, new[] { new ExogenousOffer(0,1,true,false,0,60),
            new ExogenousOffer(0,2,false,false,0,60) });
        Assert.Single(input.Demand.Junctions);
        Assert.Empty(input.Cells);
        var report = Run(input,3);
        Assert.True(report.FallbackSteps > 0);
        Assert.Equal(Math.Min(length/20, 5), report.StepSeconds, 8);
        Near(60,report.Arrival(1,0,0));
        Near(60,report.Arrival(2,1,0));
    }

    private static ExogenousOffer[] Load() =>
        [new(0,1,true,false,0,300), new(0,2,true,false,0,300)];

    private static BoulevardGraph Fork(double turn) =>
        BoulevardGraph.FromDirected(new[] { (0d,0d),(1d,0d),(2d,0d),(1d,-1d) },
            new[] { (0,1,100d,10d,3600d),(1,2,100d,10d,3600d),(1,3,100d,10d,turn) },
            new[] { (0,0),(1,2),(2,3) },3,10,30);

    private static AggregateReport Run(PhysicalRunInput input, int bins)
    {
        var run = new MulticommodityLtmRun(input, new LtmOptions { Bins = bins, CheckEveryStep = true });
        while (run.Advance()) { }
        return run.Finish();
    }
}
