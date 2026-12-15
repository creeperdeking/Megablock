namespace Megablock;

/// <summary>
/// The dam wall between the straight chord and the arch.
/// The arch is the crest and the chord is the lowest point. A short cap of constant
/// height and width runs along the crest, so the wall does not thin to a line at the
/// abutments. Ground that rises above the surface covers the wall, and only the part
/// that stands out of the hillside is kept. Each returned face is one triangle.
/// </summary>
public static class DamFace
{
    public readonly record struct Vertex(float X, float Y, float Altitude);

    /// <summary>Plan width of the flat cap along the crest.</summary>
    public const float CrestWidthMeters = 12f;

    /// <summary>How far the cap stands above the crest. It stays this tall at both abutments.</summary>
    public const float CrestHeightMeters = 6f;

    public static List<Vertex[]> Polygons(HalfBlockAltitudes grid, float x0, float y0, float x1, float y1, float sideX, float sideY)
    {
        var faces = new List<Vertex[]>();
        if (!Reservoir.TryElevations(grid, x0, y0, x1, y1, out var crest, out var thalweg) || crest <= thalweg + 0.05f)
            return faces;
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || sideX == 0f && sideY == 0f)
            return faces;

        var width = CrestWidthMeters / EditorConstants.CellSizeMeters;
        var top = crest + CrestHeightMeters;
        var columns = Math.Clamp((int)MathF.Ceiling(length / 4f), 8, 96);
        const int bands = 8;
        var slope = new Corner[columns + 1, bands + 1];
        var cap = new Corner[columns + 1, 2];
        var hasSlope = new bool[columns + 1];
        for (var column = 0; column <= columns; column++)
        {
            var t = column / (float)columns;
            var arc = DamArch.At(x0, y0, x1, y1, sideX, sideY, t);
            var chordX = x0 + dx * t;
            var chordY = y0 + dy * t;
            var innerX = arc.X - sideX * width;
            var innerY = arc.Y - sideY * width;
            var lakeward = (innerX - chordX) * sideX + (innerY - chordY) * sideY;
            hasSlope[column] = lakeward > 0.05f;
            if (hasSlope[column])
            {
                for (var band = 0; band <= bands; band++)
                {
                    var s = band / (float)bands;
                    var x = chordX + (innerX - chordX) * s;
                    var y = chordY + (innerY - chordY) * s;
                    var altitude = thalweg + (top - thalweg) * s;
                    slope[column, band] = Place(grid, x, y, altitude);
                }
            }

            cap[column, 0] = Place(grid, innerX, innerY, top);
            cap[column, 1] = Place(grid, arc.X, arc.Y, top);
        }

        for (var column = 0; column < columns; column++)
        {
            if (hasSlope[column] && hasSlope[column + 1])
            {
                for (var band = 0; band < bands; band++)
                {
                    Add(faces, slope[column, band], slope[column + 1, band], slope[column + 1, band + 1]);
                    Add(faces, slope[column, band], slope[column + 1, band + 1], slope[column, band + 1]);
                }
            }

            Add(faces, cap[column, 0], cap[column + 1, 0], cap[column + 1, 1]);
            Add(faces, cap[column, 0], cap[column + 1, 1], cap[column, 1]);
        }

        return faces;
    }

    /// <summary>
    /// The point lies on the drawn dam: inside the wall, or within <paramref name="reach"/> of the crest or the chord.
    /// The distance is zero on the wall.
    /// </summary>
    public static bool TryHit(HalfBlockAltitudes? grid, float x0, float y0, float x1, float y1, float sideX, float sideY, float x, float y, float reach, out float distance)
    {
        distance = DistanceToSegment(x, y, x0, y0, x1, y1);
        var curve = DamArch.Curve(x0, y0, x1, y1, sideX, sideY);
        for (var index = 1; index < curve.Count; index++)
        {
            var span = DistanceToSegment(x, y, curve[index - 1].X, curve[index - 1].Y, curve[index].X, curve[index].Y);
            distance = MathF.Min(distance, span);
        }

        if (grid != null && (sideX != 0f || sideY != 0f))
        {
            foreach (var triangle in Polygons(grid, x0, y0, x1, y1, sideX, sideY))
            {
                if (triangle.Length == 3 && Contains(triangle[0], triangle[1], triangle[2], x, y))
                {
                    distance = 0f;
                    return true;
                }
            }
        }

        return distance <= reach;
    }

    /// <summary>The point lies on the chord or on either arch of the dam, within <paramref name="reach"/> cells.</summary>
    public static bool Holds(float x0, float y0, float x1, float y1, float x, float y, float reach)
    {
        if (DistanceToSegment(x, y, x0, y0, x1, y1) <= reach)
            return true;
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f)
            return false;
        var nx = -dy / length;
        var ny = dx / length;
        return Along(nx, ny) || Along(-nx, -ny);

        bool Along(float sideX, float sideY)
        {
            var curve = DamArch.Curve(x0, y0, x1, y1, sideX, sideY);
            for (var index = 1; index < curve.Count; index++)
            {
                if (DistanceToSegment(x, y, curve[index - 1].X, curve[index - 1].Y, curve[index].X, curve[index].Y) <= reach)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// The nearest point on the crest or the chord, when the click is on the dam or within <paramref name="reach"/> of it.
    /// </summary>
    public static bool TryAttach(HalfBlockAltitudes? grid, float x0, float y0, float x1, float y1, float sideX, float sideY, float x, float y, float reach, out float nearX, out float nearY, out float distance)
    {
        var bestX = x0;
        var bestY = y0;
        var best = float.PositiveInfinity;
        Consider(x0, y0, x1, y1);
        var curve = DamArch.Curve(x0, y0, x1, y1, sideX, sideY);
        for (var index = 1; index < curve.Count; index++)
            Consider(curve[index - 1].X, curve[index - 1].Y, curve[index].X, curve[index].Y);
        nearX = bestX;
        nearY = bestY;
        distance = best;
        if (best <= reach)
            return true;
        return TryHit(grid, x0, y0, x1, y1, sideX, sideY, x, y, reach, out _) && float.IsFinite(best);

        void Consider(float ax, float ay, float bx, float by)
        {
            var dx = bx - ax;
            var dy = by - ay;
            var length = dx * dx + dy * dy;
            var t = length <= 1e-6f ? 0f : Math.Clamp(((x - ax) * dx + (y - ay) * dy) / length, 0f, 1f);
            var px = ax + dx * t;
            var py = ay + dy * t;
            var span = MathF.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
            if (span >= best)
                return;
            best = span;
            bestX = px;
            bestY = py;
        }
    }

    private static bool Contains(Vertex a, Vertex b, Vertex c, float x, float y)
    {
        var ab = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
        var bc = (c.X - b.X) * (y - b.Y) - (c.Y - b.Y) * (x - b.X);
        var ca = (a.X - c.X) * (y - c.Y) - (a.Y - c.Y) * (x - c.X);
        return ab >= 0f && bc >= 0f && ca >= 0f || ab <= 0f && bc <= 0f && ca <= 0f;
    }

    private static float DistanceToSegment(float x, float y, float x0, float y0, float x1, float y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = dx * dx + dy * dy;
        var t = length <= 1e-6f ? 0f : Math.Clamp(((x - x0) * dx + (y - y0) * dy) / length, 0f, 1f);
        var px = x0 + dx * t - x;
        var py = y0 + dy * t - y;
        return MathF.Sqrt(px * px + py * py);
    }

    private static Corner Place(HalfBlockAltitudes grid, float x, float y, float altitude)
    {
        var ground = grid.TrySample(x, y, out var meters) ? meters : float.NegativeInfinity;
        return new Corner(x, y, altitude, ground, altitude > ground);
    }

    private readonly record struct Corner(float X, float Y, float Altitude, float Ground, bool Exposed);

    private static void Add(List<Vertex[]> faces, Corner a, Corner b, Corner c)
    {
        var polygon = Clip(a, b, c);
        for (var index = 1; index < polygon.Count - 1; index++)
            Emit(faces, polygon[0], polygon[index], polygon[index + 1]);
    }

    private static void Emit(List<Vertex[]> faces, Corner a, Corner b, Corner c)
    {
        if (!Placed(a) || !Placed(b) || !Placed(c))
            return;
        var cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(cross) < 1e-4f)
            return;
        faces.Add(
        [
            new Vertex(a.X, a.Y, a.Altitude),
            new Vertex(b.X, b.Y, b.Altitude),
            new Vertex(c.X, c.Y, c.Altitude),
        ]);
    }

    private static List<Corner> Clip(Corner a, Corner b, Corner c)
    {
        Corner[] corners = [a, b, c];
        var polygon = new List<Corner>(4);
        for (var index = 0; index < corners.Length; index++)
        {
            var from = corners[index];
            var to = corners[(index + 1) % corners.Length];
            if (from.Exposed)
                Push(polygon, from);
            if (from.Exposed != to.Exposed && TryCross(from, to, out var cut))
                Push(polygon, cut);
        }

        return polygon;
    }

    private static void Push(List<Corner> polygon, Corner corner)
    {
        if (!Placed(corner))
            return;
        if (polygon.Count > 0 && (SamePoint(polygon[^1], corner) || SamePoint(polygon[0], corner)))
            return;
        polygon.Add(corner);
    }

    private static bool TryCross(Corner from, Corner to, out Corner cut)
    {
        cut = default;
        var start = from.Altitude - from.Ground;
        var end = to.Altitude - to.Ground;
        var span = start - end;
        if (!float.IsFinite(start) || !float.IsFinite(end) || MathF.Abs(span) < 1e-4f)
            return false;

        var u = Math.Clamp(start / span, 0f, 1f);
        cut = new Corner(
            from.X + (to.X - from.X) * u,
            from.Y + (to.Y - from.Y) * u,
            from.Altitude + (to.Altitude - from.Altitude) * u,
            from.Ground + (to.Ground - from.Ground) * u,
            true);
        return Placed(cut);
    }

    private static bool Placed(Corner corner) =>
        float.IsFinite(corner.X) && float.IsFinite(corner.Y) && float.IsFinite(corner.Altitude);

    private static bool SamePoint(Corner a, Corner b) =>
        MathF.Abs(a.X - b.X) < 1e-3f && MathF.Abs(a.Y - b.Y) < 1e-3f;
}
