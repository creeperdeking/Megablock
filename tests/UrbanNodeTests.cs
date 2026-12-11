using Xunit;
using static Megablock.Tests.CommodityLtmTests;

namespace Megablock.Tests;

public class UrbanNodeTests
{
    [Theory]
    [InlineData(0.20, 0.40)]
    [InlineData(0, 0)]
    [InlineData(0.00001, 0.40)]
    public void Identical_last_cell_requests_match_aggregate_signal_and_fallback(double left, double through)
    {
        var (graph, incoming, straight, turn) = AggregateCtmTests.SignalArms();
        var demand = AggregateCtmTests.Quiet(graph, 3);
        var input = PhysicalRunInput.Compile(demand, new TrafficSettings(), new PhysicalOptions {
            Seeds = new[] { new StockSeed(incoming,0,1,true,false,straight,5),
                new StockSeed(incoming,0,1,false,false,straight,2),
                new StockSeed(incoming,0,2,true,false,turn,7) },
            Greens = new[] { new GreenPatch(incoming,0,left,through) }
        });
        Assert.Null(input.Failure);
        var ctm = AggregateRun.Start(input, recordDetail: true);
        var cell = input.Cells[input.LinkFirst[incoming]];
        PhysicalRunInput.Sending(cell, 14, out var send, out _);
        var allocator = new UrbanNodeAllocator(input, new LinkBoundaries(graph.Links, 5).Links, []);
        for (int i = 0; i < cell.SlotCount; i++)
        {
            var c = input.Commodities[input.LinkCommodityStart[incoming]+i];
            allocator.Add(i, incoming, c.Next, c.SignalGroup, send * input.InitialStock![cell.SlotBase+i]/14);
        }
        var receive = input.LinkFirst.Select(first => input.Cells[first].EmptyReceive).ToArray();
        allocator.Allocate(0, 0, 5, receive);
        Assert.True(ctm.Advance());
        var grants = new List<GrantView>();
        ctm.CopyGrants(grants);
        foreach (var target in new[] { straight, turn })
            Near(grants.Where(g => g.Next == target).Sum(g => g.Amount),
                allocator.Requests.Take(allocator.Count).Where(r => r.To == target).Sum(r => r.Amount));
        Assert.Equal(ctm.FallbackSteps, allocator.FallbackSteps);
        Assert.Equal(left == 0 ? 1 : 0, allocator.JunctionEvaluations);
    }

    [Fact]
    public void Signal_then_shared_cap_then_receiver_never_redistributes()
    {
        var (graph, incoming, straight, turn) = AggregateCtmTests.SignalArms();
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
        var (graph, incoming, straight, _) = AggregateCtmTests.SignalArms();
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
