namespace Megablock;

/// <summary>A corner of the road network. Outside nodes sit on the block boundary.</summary>
public readonly record struct RoadNode(int Id, int X, int Y, bool Outside);

/// <summary>A road between two nodes. Type is the saved road design, when it has one.</summary>
public readonly record struct RoadEdge(int From, int To, float ThicknessMeters, string? Type);

/// <summary>The block road network: nodes, and edges that carry a road type.</summary>
public sealed class RoadNetwork
{
    public static readonly RoadNetwork Empty = new(Array.Empty<RoadNode>(), Array.Empty<RoadEdge>());

    public RoadNetwork(IReadOnlyList<RoadNode> nodes, IReadOnlyList<RoadEdge> edges)
    {
        Nodes = nodes;
        Edges = edges;
    }

    public IReadOnlyList<RoadNode> Nodes { get; }
    public IReadOnlyList<RoadEdge> Edges { get; }

    public static RoadNetwork FromEdges(IReadOnlyList<RoadLine> edges, int width, int height)
    {
        var points = new SortedSet<(int Y, int X)>();
        foreach (var edge in edges)
        {
            var line = edge.Ordered();
            points.Add((line.Y0, line.X0));
            points.Add((line.Y1, line.X1));
        }

        var nodes = new List<RoadNode>(points.Count);
        var index = new Dictionary<(int X, int Y), int>(points.Count);
        var id = 0;
        foreach (var (y, x) in points)
        {
            nodes.Add(new RoadNode(id, x, y, x == 0 || y == 0 || x == width || y == height));
            index[(x, y)] = id;
            id++;
        }

        var seen = new HashSet<(int From, int To, int Thickness, string Type)>();
        var built = new List<RoadEdge>(edges.Count);
        foreach (var edge in edges)
        {
            var line = edge.Ordered();
            var from = index[(line.X0, line.Y0)];
            var to = index[(line.X1, line.Y1)];
            if (from == to)
                continue;
            var type = line.DesignId ?? "";
            if (!seen.Add((from, to, ThicknessKey(line.ThicknessMeters), type)))
                continue;
            built.Add(new RoadEdge(from, to, line.ThicknessMeters, line.DesignId));
        }

        built.Sort(static (left, right) =>
        {
            var from = left.From.CompareTo(right.From);
            if (from != 0)
                return from;
            var to = left.To.CompareTo(right.To);
            if (to != 0)
                return to;
            return string.Compare(left.Type, right.Type, StringComparison.Ordinal);
        });
        return new RoadNetwork(nodes, built);
    }

    public RoadLine[] ToLines()
    {
        var byId = new Dictionary<int, RoadNode>(Nodes.Count);
        foreach (var node in Nodes)
            byId[node.Id] = node;
        var lines = new RoadLine[Edges.Count];
        for (var i = 0; i < Edges.Count; i++)
        {
            var edge = Edges[i];
            var from = byId[edge.From];
            var to = byId[edge.To];
            lines[i] = new RoadLine(from.X, from.Y, to.X, to.Y, edge.ThicknessMeters, edge.Type).Ordered();
        }

        return lines;
    }

    private static int ThicknessKey(float meters) => (int)MathF.Round(meters * 100f);
}
