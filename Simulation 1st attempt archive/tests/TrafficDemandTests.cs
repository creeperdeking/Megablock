using Xunit;

namespace Megablock.Tests;

public class TrafficDemandTests
{
    [Fact]
    public void A_path_between_blocks_does_not_cross_the_block_in_between()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 100, 100, 10, 0, 0),
            new TrafficParcel(100, 0, 100, 100, 0, 0, 0),
            new TrafficParcel(200, 0, 100, 100, 0, 10, 0),
        };
        var graph = BoulevardGraph.FromParcels(parcels, new TrafficSettings());
        Assert.True(double.IsFinite(graph.TimeTo(graph.Route(0, towardOrigin: false), 2)));
        foreach (var link in graph.Links)
        {
            var a = graph.Nodes[link.From];
            var b = graph.Nodes[link.To];
            double x = (a.XCells + b.XCells) / 2, y = (a.YCells + b.YCells) / 2;
            Assert.False(x > 100 && x < 200 && y > 0 && y < 100);
        }
    }

    [Fact]
    public void Adjacent_blocks_share_one_copy_of_the_boulevard_between_them()
    {
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 100, 100, 0, 0, 0),
            new TrafficParcel(100, 0, 100, 100, 0, 0, 0),
        };
        var graph = BoulevardGraph.FromParcels(parcels, new TrafficSettings());
        var seen = new HashSet<int>();
        var length = 0d;
        for (var index = 0; index < graph.Links.Length; index++)
        {
            var link = graph.Links[index];
            if (!seen.Add(link.RoadId))
                continue;
            var from = graph.Nodes[link.From];
            var to = graph.Nodes[link.To];
            if (Math.Abs(from.XCells - 100) < 1e-3 && Math.Abs(to.XCells - 100) < 1e-3)
                length += link.LengthMeters;
        }

        Assert.Equal(300, length, 1);
    }
}
