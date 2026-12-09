namespace Megablock;

/// <summary>A confluence or an end of a reach. Coordinates are fractions of the map.</summary>
public readonly record struct RiverNode(float X, float Y);

/// <summary>
/// One reach, directed from upstream to downstream.
/// LitersPerSecond is the gage-adjusted mean annual flow at the downstream end.
/// The course includes both nodes and the bends between them, in map fractions.
/// </summary>
public readonly record struct RiverEdge(int From, int To, float LitersPerSecond, (float X, float Y)[] Course);

/// <summary>The river network. Nodes are shared by every edge that meets there.</summary>
public sealed class RiverGraph
{
    public static RiverGraph Empty { get; } = new([], []);

    public RiverGraph(IReadOnlyList<RiverNode> nodes, IReadOnlyList<RiverEdge> edges)
    {
        Nodes = nodes.ToArray();
        Edges = edges.ToArray();
    }

    public IReadOnlyList<RiverNode> Nodes { get; }

    public IReadOnlyList<RiverEdge> Edges { get; }
}

/// <summary>
/// Which map blocks a river runs through. Coordinates are fractions of the map,
/// the same frame the river file uses after the half-block center shift.
/// </summary>
public static class RiverCourse
{
    private static RiverGraph _graph = RiverGraph.Empty;

    public static RiverGraph Graph => _graph;

    public static void Use(RiverGraph graph) => _graph = graph;

    public static bool CrossesBlock(int blockX, int blockY, int blocks)
    {
        foreach (var edge in _graph.Edges)
        {
            if (CrossesBlock([edge.Course], blockX, blockY, blocks))
                return true;
        }

        return false;
    }

    public static bool CrossesBlock(IReadOnlyList<(float X, float Y)[]> rivers, int blockX, int blockY, int blocks)
    {
        if (blockX < 0 || blockY < 0 || blockX >= blocks || blockY >= blocks)
            return false;
        foreach (var line in rivers)
        {
            for (var index = 1; index < line.Length; index++)
            {
                if (SegmentCrosses(line[index - 1], line[index], blockX, blockY, blocks))
                    return true;
            }
        }

        return false;
    }

    private static bool SegmentCrosses((float X, float Y) start, (float X, float Y) end, int blockX, int blockY, int blocks)
    {
        var x0 = start.X * blocks;
        var y0 = start.Y * blocks;
        var x1 = end.X * blocks;
        var y1 = end.Y * blocks;
        var x = Cell(x0, blocks);
        var y = Cell(y0, blocks);
        var endX = Cell(x1, blocks);
        var endY = Cell(y1, blocks);
        if (x == blockX && y == blockY)
            return true;

        var dx = x1 - x0;
        var dy = y1 - y0;
        var stepX = dx > 0f ? 1 : -1;
        var stepY = dy > 0f ? 1 : -1;
        var tMaxX = Next(x0, dx, x, stepX);
        var tMaxY = Next(y0, dy, y, stepY);
        var tDeltaX = dx == 0f ? float.PositiveInfinity : MathF.Abs(1f / dx);
        var tDeltaY = dy == 0f ? float.PositiveInfinity : MathF.Abs(1f / dy);
        var guard = blocks * 2 + 4;
        while (guard-- > 0 && (x != endX || y != endY))
        {
            if (MathF.Abs(tMaxX - tMaxY) <= 1e-5f)
            {
                if (x + stepX == blockX && y == blockY)
                    return true;
                if (x == blockX && y + stepY == blockY)
                    return true;
                x += stepX;
                y += stepY;
                tMaxX += tDeltaX;
                tMaxY += tDeltaY;
            }
            else if (tMaxX < tMaxY)
            {
                x += stepX;
                tMaxX += tDeltaX;
            }
            else
            {
                y += stepY;
                tMaxY += tDeltaY;
            }

            if (x == blockX && y == blockY)
                return true;
        }

        return endX == blockX && endY == blockY;
    }

    private static int Cell(float position, int blocks)
    {
        if (position >= blocks)
            return blocks - 1;
        return (int)MathF.Floor(position);
    }

    private static float Next(float position, float delta, int cell, int step)
    {
        if (delta == 0f)
            return float.PositiveInfinity;
        var boundary = step > 0 ? cell + 1 : cell;
        return MathF.Abs((boundary - position) / delta);
    }
}
