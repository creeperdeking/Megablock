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
    private static int[] _parent = [];

    public static RiverGraph Graph => _graph;

    public static void Use(RiverGraph graph)
    {
        _graph = graph;
        var count = graph.Nodes.Count;
        _parent = new int[count];
        for (var index = 0; index < count; index++)
            _parent[index] = index;
        foreach (var edge in graph.Edges)
        {
            if ((uint)edge.From >= (uint)count || (uint)edge.To >= (uint)count)
                continue;
            Union(edge.From, edge.To);
        }
    }

    /// <summary>
    /// Mean annual flow of the rivers a straight line crosses, in liters per second.
    /// One connected course is one river: if the line crosses it more than once, it counts
    /// once, at the largest reach crossed. Separate rivers are added together.
    /// Coordinates are fractions of the map.
    /// </summary>
    public static bool TryFlowAcross(float x0, float y0, float x1, float y1, out float litersPerSecond, out int rivers)
    {
        litersPerSecond = 0f;
        rivers = 0;
        if (_graph.Edges.Count == 0 || _parent.Length == 0)
            return false;

        Dictionary<int, float>? best = null;
        foreach (var edge in _graph.Edges)
        {
            if ((uint)edge.From >= (uint)_parent.Length || !LineHits(x0, y0, x1, y1, edge.Course))
                continue;
            best ??= new Dictionary<int, float>();
            var root = Find(edge.From);
            if (!best.TryGetValue(root, out var flow) || edge.LitersPerSecond > flow)
                best[root] = edge.LitersPerSecond;
        }

        if (best == null || best.Count == 0)
            return false;

        rivers = best.Count;
        foreach (var flow in best.Values)
            litersPerSecond += flow;
        return true;
    }

    /// <summary>
    /// Mean annual flow of the rivers that run through one map block, in liters per second.
    /// The block is counted from the north-west corner. A connected course counts once,
    /// at the largest reach in the block. Separate rivers are added together.
    /// </summary>
    public static bool TryFlowInBlock(int blockX, int blockY, int blocks, out float litersPerSecond, out int rivers)
    {
        litersPerSecond = 0f;
        rivers = 0;
        if (_graph.Edges.Count == 0 || _parent.Length == 0)
            return false;
        if (blockX < 0 || blockY < 0 || blockX >= blocks || blockY >= blocks)
            return false;

        Dictionary<int, float>? best = null;
        foreach (var edge in _graph.Edges)
        {
            if ((uint)edge.From >= (uint)_parent.Length || !CourseCrosses(edge.Course, blockX, blockY, blocks))
                continue;
            best ??= new Dictionary<int, float>();
            var root = Find(edge.From);
            if (!best.TryGetValue(root, out var flow) || edge.LitersPerSecond > flow)
                best[root] = edge.LitersPerSecond;
        }

        if (best == null || best.Count == 0)
            return false;

        rivers = best.Count;
        foreach (var flow in best.Values)
            litersPerSecond += flow;
        return true;
    }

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
            if (CourseCrosses(line, blockX, blockY, blocks))
                return true;
        }

        return false;
    }

    private static bool CourseCrosses((float X, float Y)[] line, int blockX, int blockY, int blocks)
    {
        for (var index = 1; index < line.Length; index++)
        {
            if (SegmentCrosses(line[index - 1], line[index], blockX, blockY, blocks))
                return true;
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

    private static bool LineHits(float x0, float y0, float x1, float y1, (float X, float Y)[] course)
    {
        for (var index = 1; index < course.Length; index++)
        {
            if (SegmentsCross(x0, y0, x1, y1, course[index - 1].X, course[index - 1].Y, course[index].X, course[index].Y))
                return true;
        }

        return false;
    }

    private static bool SegmentsCross(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
    {
        var abx = bx - ax;
        var aby = by - ay;
        var cdx = dx - cx;
        var cdy = dy - cy;
        var denom = abx * cdy - aby * cdx;
        if (MathF.Abs(denom) <= 1e-12f)
        {
            if (MathF.Abs((cx - ax) * aby - (cy - ay) * abx) > 1e-8f)
                return false;
            return RangesOverlap(ax, bx, cx, dx) && RangesOverlap(ay, by, cy, dy);
        }

        var along = ((cx - ax) * cdy - (cy - ay) * cdx) / denom;
        var across = ((cx - ax) * aby - (cy - ay) * abx) / denom;
        const float edge = 1e-5f;
        return along >= -edge && along <= 1f + edge && across >= -edge && across <= 1f + edge;
    }

    private static bool RangesOverlap(float a0, float a1, float b0, float b1)
    {
        var aMin = MathF.Min(a0, a1);
        var aMax = MathF.Max(a0, a1);
        var bMin = MathF.Min(b0, b1);
        var bMax = MathF.Max(b0, b1);
        return aMin <= bMax && bMin <= aMax;
    }

    private static int Find(int index)
    {
        var root = index;
        while (_parent[root] != root)
            root = _parent[root];
        while (_parent[index] != root)
        {
            var next = _parent[index];
            _parent[index] = root;
            index = next;
        }

        return root;
    }

    private static void Union(int left, int right)
    {
        var a = Find(left);
        var b = Find(right);
        if (a != b)
            _parent[a] = b;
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
