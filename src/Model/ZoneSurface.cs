namespace Megablock;

/// <summary>
/// The outline of a filled zone, measured from the roads and intersections that close it.
/// Node area is that outline. Real area is what remains after each bordering road takes its half-width.
/// </summary>
public readonly record struct ZoneSurface(double NodeAreaM2, double RealAreaM2, int[] Roads, int[] Intersections)
{
    public static ZoneSurface Measure(ZoneFace face, RoadNetwork network)
    {
        var cell = EditorConstants.CellSizeMeters;
        var lines = network.ToLines();
        var roads = new HashSet<int>();
        var intersections = new HashSet<int>();
        var cells = Ring(face.Outer, lines, network, roads, intersections, positive: true);
        foreach (var hole in face.Holes)
            cells += Ring(hole, lines, network, roads, intersections, positive: false);
        if (cells < 0)
            cells = 0;
        return new ZoneSurface(
            face.Area * cell * cell,
            cells * cell * cell,
            roads.OrderBy(index => index).ToArray(),
            intersections.OrderBy(id => id).ToArray());
    }

    private static double Ring(
        (float X, float Y)[] ring,
        RoadLine[] lines,
        RoadNetwork network,
        HashSet<int> roads,
        HashSet<int> intersections,
        bool positive)
    {
        if (ring.Length < 3)
            return 0;
        NoteBorders(ring, lines, network, roads, intersections);
        var (points, inset) = Subdivide(ring, lines);
        return OffsetArea(points, inset, positive);
    }

    private static void NoteBorders(
        (float X, float Y)[] ring,
        RoadLine[] lines,
        RoadNetwork network,
        HashSet<int> roads,
        HashSet<int> intersections)
    {
        var count = ring.Length;
        for (var i = 0; i < count; i++)
        {
            var next = ring[(i + 1) % count];
            for (var road = 0; road < lines.Length; road++)
            {
                if (Overlap(lines[road], ring[i].X, ring[i].Y, next.X, next.Y) > 0.02)
                    roads.Add(road);
            }
        }

        foreach (var node in network.Nodes)
        {
            for (var i = 0; i < count; i++)
            {
                var next = ring[(i + 1) % count];
                if (!OnSegment(node.X, node.Y, ring[i].X, ring[i].Y, next.X, next.Y, out _))
                    continue;
                intersections.Add(node.Id);
                break;
            }
        }
    }

    private static (List<(float X, float Y)> Points, List<float> Inset) Subdivide((float X, float Y)[] ring, RoadLine[] lines)
    {
        var points = new List<(float X, float Y)>();
        var inset = new List<float>();
        var count = ring.Length;
        for (var i = 0; i < count; i++)
        {
            var end = ring[(i + 1) % count];
            var cuts = new List<float> { 0f, 1f };
            foreach (var line in lines)
            {
                TryCut(line.X0, line.Y0, ring[i].X, ring[i].Y, end.X, end.Y, cuts);
                TryCut(line.X1, line.Y1, ring[i].X, ring[i].Y, end.X, end.Y, cuts);
            }

            cuts.Sort();
            for (var cut = 0; cut < cuts.Count - 1; cut++)
            {
                var startT = cuts[cut];
                var endT = cuts[cut + 1];
                if (endT - startT < 1e-4f)
                    continue;
                var x0 = Lerp(ring[i].X, end.X, startT);
                var y0 = Lerp(ring[i].Y, end.Y, startT);
                var x1 = Lerp(ring[i].X, end.X, endT);
                var y1 = Lerp(ring[i].Y, end.Y, endT);
                if (points.Count == 0 || MathF.Abs(points[^1].X - x0) > 1e-4f || MathF.Abs(points[^1].Y - y0) > 1e-4f)
                    points.Add((x0, y0));
                inset.Add(Width(lines, x0, y0, x1, y1));
            }
        }

        if (points.Count > 1 && MathF.Abs(points[0].X - points[^1].X) < 1e-4f && MathF.Abs(points[0].Y - points[^1].Y) < 1e-4f)
            points.RemoveAt(points.Count - 1);
        if (inset.Count > points.Count)
            inset.RemoveRange(points.Count, inset.Count - points.Count);
        return (points, inset);
    }

    private static void TryCut(float x, float y, float x0, float y0, float x1, float y1, List<float> cuts)
    {
        if (!OnSegment(x, y, x0, y0, x1, y1, out var t) || t <= 0.001f || t >= 0.999f)
            return;
        foreach (var cut in cuts)
        {
            if (MathF.Abs(cut - t) < 1e-4f)
                return;
        }

        cuts.Add(t);
    }

    private static float Width(RoadLine[] lines, float x0, float y0, float x1, float y1)
    {
        var best = 0f;
        var bestOverlap = 0.0;
        for (var i = 0; i < lines.Length; i++)
        {
            var overlap = Overlap(lines[i], x0, y0, x1, y1);
            if (overlap <= bestOverlap)
                continue;
            bestOverlap = overlap;
            best = lines[i].HalfWidthCells;
        }

        return bestOverlap < 0.02 ? 0f : best;
    }

    private static double Overlap(RoadLine road, float x0, float y0, float x1, float y1)
    {
        var rdx = road.X1 - road.X0;
        var rdy = road.Y1 - road.Y0;
        var length = Math.Sqrt(rdx * rdx + rdy * rdy);
        if (length < 1e-6)
            return 0;
        if (Distance(x0, y0, road, rdx, rdy, length) > 0.05 || Distance(x1, y1, road, rdx, rdy, length) > 0.05)
            return 0;
        var t0 = ((x0 - road.X0) * rdx + (y0 - road.Y0) * rdy) / (length * length);
        var t1 = ((x1 - road.X0) * rdx + (y1 - road.Y0) * rdy) / (length * length);
        var lo = Math.Max(0, Math.Min(t0, t1));
        var hi = Math.Min(1, Math.Max(t0, t1));
        return Math.Max(0, hi - lo) * length;
    }

    private static double Distance(float x, float y, RoadLine road, float rdx, float rdy, double length)
    {
        var cross = (x - road.X0) * rdy - (y - road.Y0) * rdx;
        return Math.Abs(cross) / length;
    }

    private static bool OnSegment(float x, float y, float x0, float y0, float x1, float y1, out float t)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-8f)
        {
            t = 0f;
            return false;
        }

        t = ((x - x0) * dx + (y - y0) * dy) / length;
        if (t < -0.002f || t > 1.002f)
            return false;
        var px = x0 + Math.Clamp(t, 0f, 1f) * dx;
        var py = y0 + Math.Clamp(t, 0f, 1f) * dy;
        var ex = x - px;
        var ey = y - py;
        return ex * ex + ey * ey <= 0.05f * 0.05f;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static double OffsetArea(List<(float X, float Y)> ring, List<float> inset, bool positive)
    {
        var count = ring.Count;
        if (count < 3 || inset.Count != count)
            return 0;
        var polygon = new List<(float X, float Y)>(count + 4);
        for (var i = 0; i < count; i++)
        {
            var previous = (i + count - 1) % count;
            var next = (i + 1) % count;
            Join(polygon, ring[previous], ring[i], ring[next], inset[previous], inset[i]);
        }

        if (polygon.Count < 3)
            return 0;
        var area = Shoelace(polygon);
        if (positive)
            return area > 0 ? area : 0;
        return area < 0 ? area : 0;
    }

    private static void Join(
        List<(float X, float Y)> polygon,
        (float X, float Y) a,
        (float X, float Y) b,
        (float X, float Y) c,
        float insetIn,
        float insetOut)
    {
        if (!Direction(a, b, out var u0x, out var u0y, out var n0x, out var n0y)
            || !Direction(b, c, out var u1x, out var u1y, out var n1x, out var n1y))
            return;

        var cross = u0x * u1y - u0y * u1x;
        if (MathF.Abs(cross) < 1e-4f)
        {
            polygon.Add((b.X + n0x * insetIn, b.Y + n0y * insetIn));
            if (MathF.Abs(insetIn - insetOut) > 1e-3f || u0x * u1x + u0y * u1y < 0.5f)
                polygon.Add((b.X + n1x * insetOut, b.Y + n1y * insetOut));
            return;
        }

        var p0x = b.X + n0x * insetIn;
        var p0y = b.Y + n0y * insetIn;
        var p1x = b.X + n1x * insetOut;
        var p1y = b.Y + n1y * insetOut;
        var s = ((p1x - p0x) * u1y - (p1y - p0y) * u1x) / cross;
        polygon.Add((p0x + s * u0x, p0y + s * u0y));
    }

    private static bool Direction(
        (float X, float Y) a,
        (float X, float Y) b,
        out float ux,
        out float uy,
        out float nx,
        out float ny)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1e-5f)
        {
            ux = uy = nx = ny = 0f;
            return false;
        }

        ux = dx / length;
        uy = dy / length;
        nx = -uy;
        ny = ux;
        return true;
    }

    private static double Shoelace(List<(float X, float Y)> ring)
    {
        double area = 0;
        for (var i = 0; i < ring.Count; i++)
        {
            var next = ring[(i + 1) % ring.Count];
            area += ring[i].X * next.Y - next.X * ring[i].Y;
        }

        return area * 0.5;
    }
}
