namespace Megablock;

/// <summary>
/// One saved-road picture. It repeats along the road, so the pixels wrap top to bottom.
/// </summary>
public readonly record struct RoadTile(int Width, int Height, Rgba[] Pixels, float PeriodMeters)
{
    public Rgba Sample(float u, float v)
    {
        if (Width < 1 || Height < 1 || Pixels.Length < Width * Height)
            return CellPalette.Road;
        u = Math.Clamp(u, 0f, 1f);
        v -= MathF.Floor(v);
        var x = u * Width - 0.5f;
        var y = v * Height - 0.5f;
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var tx = x - x0;
        var ty = y - y0;
        var c00 = At(x0, y0);
        var c10 = At(x0 + 1, y0);
        var c01 = At(x0, y0 + 1);
        var c11 = At(x0 + 1, y0 + 1);
        return Mix(Mix(c00, c10, tx), Mix(c01, c11, tx), ty);
    }

    private Rgba At(int x, int y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y %= Height;
        if (y < 0)
            y += Height;
        return Pixels[y * Width + x];
    }

    private static Rgba Mix(Rgba a, Rgba b, float t)
    {
        var s = Math.Clamp(t, 0f, 1f);
        return new Rgba(
            (byte)(a.R + (b.R - a.R) * s),
            (byte)(a.G + (b.G - a.G) * s),
            (byte)(a.B + (b.B - a.B) * s),
            (byte)(a.A + (b.A - a.A) * s));
    }
}

/// <summary>
/// The saved-road picture is one repeat of the road. Its length is a whole number of
/// every marking that runs along the road, so tiling it leaves no seam.
/// </summary>
public static class RoadPattern
{
    public const float PixelsPerMeter = 24f;

    public static float TileMeters(RoadCrossSection road)
    {
        var dm = 60;
        foreach (var lane in road.Lanes)
        {
            if (lane.Kind == LaneKind.Parking)
                dm = Lcm(dm, 50);
            if (lane.Kind == LaneKind.Rail)
                dm = Lcm(dm, 6);
            if (lane.Kind == LaneKind.Grass && lane.Forested)
                dm = Lcm(dm, 80);
        }

        if (road.IsOneWay)
            dm = Lcm(dm, 200);
        return dm / 10f;
    }

    public static int TilePixels(float meters) =>
        Math.Max(1, (int)Math.Round(meters * PixelsPerMeter));

    public static bool TryAxes(RoadLine line, out float length, out float ax, out float ay, out float px, out float py)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1e-4f)
        {
            ax = ay = px = py = 0f;
            return false;
        }

        ax = dx / length;
        ay = dy / length;
        px = -ay;
        py = ax;
        return true;
    }

    public static bool OnCenterline(RoadLine line, int x, int y)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var vx = x - line.X0;
        var vy = y - line.Y0;
        if (dx * vy != dy * vx)
            return false;
        var dot = vx * dx + vy * dy;
        if (dot < 0)
            return false;
        return dot <= dx * dx + dy * dy;
    }

    /// <summary>
    /// u runs across the road, 0 on the positive perpendicular side.
    /// v runs along the centerline and repeats once per period, 0 at the start.
    /// </summary>
    public static void Map(
        RoadLine line,
        float x,
        float y,
        float periodMeters,
        float length,
        float ax,
        float ay,
        float px,
        float py,
        out float u,
        out float v)
    {
        var along = (x - line.X0) * ax + (y - line.Y0) * ay;
        var across = (x - line.X0) * px + (y - line.Y0) * py;
        var half = Math.Max(line.HalfWidthCells, 1e-4f);
        u = 0.5f - across / (2f * half);
        v = periodMeters <= 1e-4f ? 0f : along * EditorConstants.CellSizeMeters / periodMeters;
        _ = length;
    }

    private static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }

        return a;
    }

    private static int Lcm(int a, int b) => a / Gcd(a, b) * b;
}
