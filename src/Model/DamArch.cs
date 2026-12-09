namespace Megablock;

/// <summary>
/// The drawn dam is a shallow arch. The bow points into the lake: the side where the land
/// drops away from the crest and then rises again, or the side of the closed shoreline.
/// </summary>
public static class DamArch
{
    /// <summary>How far the middle of the arch leaves the chord, as a fraction of the span.</summary>
    public const float Sag = 0.08f;

    public static (float X, float Y) TowardWater(HalfBlockAltitudes? grid, InfrastructureStroke dam, IReadOnlyList<(float X, float Y)[]> lakes)
    {
        if (TryFromLakes(dam, lakes, out var side))
            return side;
        return Guess(grid, dam.X0, dam.Y0, dam.X1, dam.Y1);
    }

    public static (float X, float Y) Guess(HalfBlockAltitudes? grid, float x0, float y0, float x1, float y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f)
            return (0f, 0f);
        var nx = -dy / length;
        var ny = dx / length;
        if (grid == null || !grid.TrySample(x0, y0, out var start) || !grid.TrySample(x1, y1, out var end))
            return (nx, ny);
        var crest = MathF.Min(start, end);
        var midX = (x0 + x1) * 0.5f;
        var midY = (y0 + y1) * 0.5f;
        var near = MathF.Max(length * 0.2f, 2f);
        var far = MathF.Max(length * 0.55f, near + 2f);
        var positive = Score(grid, midX, midY, nx, ny, near, far, crest);
        var negative = Score(grid, midX, midY, -nx, -ny, near, far, crest);
        return positive >= negative ? (nx, ny) : (-nx, -ny);
    }

    public static (float X, float Y) At(float x0, float y0, float x1, float y1, float sideX, float sideY, float t)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || sideX == 0f && sideY == 0f)
            return (x0 + dx * t, y0 + dy * t);
        var sag = length * Sag;
        var controlX = (x0 + x1) * 0.5f + sideX * sag * 2f;
        var controlY = (y0 + y1) * 0.5f + sideY * sag * 2f;
        var u = 1f - t;
        return (
            u * u * x0 + 2f * u * t * controlX + t * t * x1,
            u * u * y0 + 2f * u * t * controlY + t * t * y1);
    }

    public static List<(float X, float Y)> Curve(float x0, float y0, float x1, float y1, float sideX, float sideY)
    {
        var length = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        if (length < 1f)
            return [(x0, y0), (x1, y1)];
        var steps = Math.Clamp((int)MathF.Round(length / 8f), 8, 32);
        var points = new List<(float X, float Y)>(steps + 1);
        for (var index = 0; index <= steps; index++)
            points.Add(At(x0, y0, x1, y1, sideX, sideY, index / (float)steps));
        return points;
    }

    private static bool TryFromLakes(InfrastructureStroke dam, IReadOnlyList<(float X, float Y)[]> lakes, out (float X, float Y) side)
    {
        side = default;
        var dx = dam.X1 - dam.X0;
        var dy = dam.Y1 - dam.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f)
            return false;
        var best = 0f;
        var found = false;
        foreach (var lake in lakes)
        {
            if (lake.Length < 3)
                continue;
            var first = lake[0];
            var last = lake[^1];
            if (DistanceToChord(first.X, first.Y, dam) > 2f || DistanceToChord(last.X, last.Y, dam) > 2f)
                continue;
            var area = MathF.Abs(Shoelace(lake));
            if (area <= best)
                continue;
            var centroidX = 0f;
            var centroidY = 0f;
            foreach (var point in lake)
            {
                centroidX += point.X;
                centroidY += point.Y;
            }

            centroidX /= lake.Length;
            centroidY /= lake.Length;
            var cross = dx * (centroidY - dam.Y0) - dy * (centroidX - dam.X0);
            if (MathF.Abs(cross) < 1f)
                continue;
            best = area;
            side = cross > 0f ? (-dy / length, dx / length) : (dy / length, -dx / length);
            found = true;
        }

        return found;
    }

    private static float Score(HalfBlockAltitudes grid, float midX, float midY, float nx, float ny, float near, float far, float crest)
    {
        if (!grid.TrySample(midX + nx * near, midY + ny * near, out var hollow) || !grid.TrySample(midX + nx * far, midY + ny * far, out var shore))
            return float.NegativeInfinity;
        var drop = crest - hollow;
        var rise = shore - hollow;
        if (drop > 1f && rise > 1f)
            return drop + rise;
        return drop * 0.25f;
    }

    private static float DistanceToChord(float x, float y, InfrastructureStroke dam)
    {
        var dx = dam.X1 - dam.X0;
        var dy = dam.Y1 - dam.Y0;
        var length = dx * dx + dy * dy;
        var t = length <= 1e-6f ? 0f : Math.Clamp(((x - dam.X0) * dx + (y - dam.Y0) * dy) / length, 0f, 1f);
        var px = dam.X0 + dx * t - x;
        var py = dam.Y0 + dy * t - y;
        return MathF.Sqrt(px * px + py * py);
    }

    private static float Shoelace(IReadOnlyList<(float X, float Y)> outline)
    {
        var sum = 0f;
        for (var index = 0; index < outline.Count; index++)
        {
            var from = outline[index];
            var to = outline[(index + 1) % outline.Count];
            sum += from.X * to.Y - to.X * from.Y;
        }

        return sum * 0.5f;
    }
}
