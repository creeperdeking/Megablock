using Xunit;
using static Megablock.Tests.CommodityLtmTests;

namespace Megablock.Tests;

public class UrbanNodeTests
{
    [Theory]
    [InlineData(0.20, 0.40)]
    [InlineData(0, 0)]
    [InlineData(0.00001, 0.40)]
    public void Equal_requests_obey_signal_budgets_and_fallback(double left, double through)
    {
        var (graph, incoming, straight, turn) = TrafficFixtures.SignalArms();
        var input = Compile(graph, [new(0,1,true,false,0,5), new(0,2,true,false,0,5)],
            [new(incoming,0,left,through)]);
        var allocator = new UrbanNodeAllocator(input, new LinkBoundaries(graph.Links, 5).Links, []);
        allocator.Add(0, incoming, straight, 2, 2.5);
        allocator.Add(1, incoming, turn, 1, 2.5);
        allocator.Allocate(0, 0, 5, Enumerable.Repeat(5d, graph.Links.Length).ToArray());
        Assert.Equal(left == 0 ? 1 : 0, allocator.JunctionEvaluations);
        if (left > 0)
        {
            Near(5 * through, allocator.Requests[0].Amount);
            Near(2.5 * left, allocator.Requests[1].Amount);
        }
        else Assert.All(allocator.Requests.Take(2), r => Assert.InRange(r.Amount, 0.00001, 2.5));
    }

    [Fact]
    public void Missing_phase_is_shared_by_right_and_through_labels_at_only_the_affected_crossing()
    {
        var points = new List<(double, double)>();
        var roads = new List<(int, int, double, double, double)>();
        foreach (int x in new[] { 0, 10 })
        {
            int start = points.Count;
            points.AddRange([(x,0), (x+1,0), (x+2,0), (x+1,-1), (x+1,1)]);
            foreach (int arm in new[] { 0, 2, 3, 4 })
            {
                roads.Add((start+arm, start+1, 50, 10, 20000));
                roads.Add((start+1, start+arm, 50, 10, 20000));
            }
        }
        var graph = BoulevardGraph.FromDirected(points.ToArray(), roads.ToArray(),
            new[] { (0,0), (1,2), (2,3), (3,4) }, 4, 10, 30);
        var seeds = new List<ExogenousOffer>();
        for (int d = 1; d <= 3; d++)
            foreach (bool work in new[] { true, false })
                seeds.Add(new ExogenousOffer(0, d, work, false, 0, 2));
        var input = PhysicalRunInput.Compile(TrafficFixtures.Quiet(graph, 4), new TrafficSettings(),
            new PhysicalOptions { Offers = seeds.ToArray() });
        Assert.Null(input.Failure);
        Assert.Equal(2, input.Demand.Junctions.Length);
        var allocator = new UrbanNodeAllocator(input, new LinkBoundaries(graph.Links, 5).Links, []);
        var receiving = Enumerable.Repeat(5d, graph.Links.Length).ToArray();
        for (int k = 0; k < input.LinkCommodityCount[0]; k++)
        {
            var c = input.Commodities[input.LinkCommodityStart[0] + k];
            allocator.Add(k, 0, c.Next, c.SignalGroup, 2d);
        }
        Assert.Equal(6, allocator.Count);
        Assert.Equal(4, allocator.Requests.Take(allocator.Count).Count(r => r.Group == 2));
        allocator.Allocate(0, 0, 5, receiving);
        Assert.Equal(1, allocator.JunctionEvaluations);
        Assert.All(allocator.Requests.Take(6), r => Assert.True(r.Amount > 0));
        allocator.Count = 0;
        allocator.Allocate(1, 0, 5, receiving);
        Assert.Equal(1, allocator.JunctionEvaluations);
    }

    [Fact]
    public void Tiny_residual_needs_a_phase_even_when_it_triggers_fallback()
    {
        var (graph, incoming, straight, _) = TrafficFixtures.SignalArms();
        var input = Compile(graph, new[] { new ExogenousOffer(0,1,true,false,0,1) });
        var allocator = new UrbanNodeAllocator(input, new LinkBoundaries(graph.Links, 5).Links, []);
        var receiving = Enumerable.Repeat(5d, input.LinkCount).ToArray();
        // The per-request test passes, but 1.45e-8 vehicles / 5 s is below
        // PhysicalService's critical ratio for opening a through phase.
        allocator.Add(0, incoming, straight, 2, 1.45e-8);
        allocator.Allocate(0, 0, 5, receiving);
        Assert.Equal(1, allocator.JunctionEvaluations);
        Assert.Equal(0, allocator.Requests[0].Amount);
        allocator.Count = 0;
        allocator.Add(0, incoming, straight, 2, 6e-8);
        allocator.Allocate(1, 0, 5, receiving);
        Near(6e-8, allocator.Requests[0].Amount);
    }

    [Fact]
    public void Signal_then_shared_cap_then_receiver_never_redistributes()
    {
        var (graph, incoming, straight, turn) = TrafficFixtures.SignalArms();
        var input = Compile(graph, new[] { new ExogenousOffer(0,1,true,false,0,300),
            new ExogenousOffer(0,2,true,false,0,300), new ExogenousOffer(0,1,false,false,0,300) },
            greens: new[] { new GreenPatch(incoming, 0, 0.2, 0.4) });
        var links = new LinkBoundaries(graph.Links, 5).Links;
        var allocator = new UrbanNodeAllocator(input, links, []);
        double[] receiving = Enumerable.Repeat(5d, links.Length).ToArray();
        foreach (double room in new[] { 5d, 0d })
        {
            allocator.Count = 0;
            allocator.Add(0, incoming, turn, 1, 2.5);
            allocator.Add(1, incoming, straight, 2, 2.5);
            receiving[turn] = room;
            allocator.Allocate(0,0,5,receiving);
            Near(room > 0 ? 0.5 : 0, allocator.Requests[0].Amount);
            Near(2, allocator.Requests[1].Amount);
        }
        var capped = new UrbanNodeAllocator(input, links,
            new[] { new BoundaryService(incoming, straight, new[] { Rate(0,4,0) }) });
        for (int k = 0; k < input.LinkSlots; k++)
            if (input.Commodities[k].Next == straight) capped.Add(k, incoming, straight, 2, 2.5);
        capped.Allocate(0,0,5,receiving);
        Assert.Equal(2, capped.Count);
        Near(links[incoming].Capacity, capped.Requests[0].Amount + capped.Requests[1].Amount);
        Near(capped.Requests[0].Amount, capped.Requests[1].Amount);
    }

    [Fact]
    public void Independent_opposing_budgets_and_shared_source_receiver()
    {
        var (graph, incoming, straight, _) = TrafficFixtures.SignalArms();
        int opposing = graph.Links[straight].Opposite;
        var input = Compile(graph, new[] { new ExogenousOffer(0,1,true,false,0,20),
            new ExogenousOffer(1,0,true,false,0,20) },
            greens: new[] { new GreenPatch(incoming,0,0,0.4), new GreenPatch(opposing,0,0,0.4) });
        var a = new UrbanNodeAllocator(input, new LinkBoundaries(graph.Links,5).Links, []);
        var receive = Enumerable.Repeat(4d, graph.Links.Length).ToArray();
        a.Add(0,incoming,straight,2,3);
        a.Add(1,opposing,-1,2,3);
        a.Allocate(0,0,5,receive);
        Near(2,a.Requests[0].Amount);
        Near(2,a.Requests[1].Amount);
        a.Count = 0;
        a.Add(0,incoming,straight,0,3);
        a.Add(0,-1,straight,0,3);
        a.Allocate(0,0,5,receive);
        Near(2,a.Requests[0].Amount);
        Near(2,a.Requests[1].Amount);
    }
}
