namespace Megablock;

public readonly record struct ContourSegment(float X0, float Y0, float X1, float Y1, bool Index, bool SeaLevel);

/// <summary>
/// Elevation contours on the half-block grid. A line is drawn every 10 m.
/// Every 50 m is marked as an index line. Sea level is marked on its own.
/// </summary>
public static class ContourLines
{
    public const int IntervalMeters = 10;
    public const int IndexMeters = 50;

    public static List<ContourSegment> Build(HalfBlockAltitudes grid)
    {
        var lines = new List<ContourSegment>();
        var step = grid.Step;
        for (var row = 0; row < grid.Rows - 1; row++)
        {
            for (var column = 0; column < grid.Columns - 1; column++)
            {
                var za = grid.Meters[row * grid.Columns + column];
                var zb = grid.Meters[row * grid.Columns + column + 1];
                var zc = grid.Meters[(row + 1) * grid.Columns + column + 1];
                var zd = grid.Meters[(row + 1) * grid.Columns + column];
                var min = MathF.Min(MathF.Min(za, zb), MathF.Min(zc, zd));
                var max = MathF.Max(MathF.Max(za, zb), MathF.Max(zc, zd));
                if (max - min < 0.001f)
                    continue;

                var x0 = column * step;
                var y0 = row * step;
                var x1 = x0 + step;
                var y1 = y0 + step;
                var first = (int)MathF.Ceiling(min / IntervalMeters) * IntervalMeters;
                var last = (int)MathF.Floor(max / IntervalMeters) * IntervalMeters;
                var center = (za + zb + zc + zd) * 0.25f;
                for (var level = first; level <= last; level += IntervalMeters)
                    AddCell(lines, level, center, x0, y0, x1, y1, za, zb, zc, zd);
            }
        }

        return lines;
    }

    private static void AddCell(
        List<ContourSegment> lines,
        int level,
        float center,
        float x0,
        float y0,
        float x1,
        float y1,
        float za,
        float zb,
        float zc,
        float zd)
    {
        var mask = 0;
        if (za >= level)
            mask |= 1;
        if (zb >= level)
            mask |= 2;
        if (zc >= level)
            mask |= 4;
        if (zd >= level)
            mask |= 8;
        if (mask is 0 or 15)
            return;

        var seaLevel = level == 0;
        var index = !seaLevel && level % IndexMeters == 0;
        var top = Edge(x0, y0, za, x1, y0, zb, level);
        var right = Edge(x1, y0, zb, x1, y1, zc, level);
        var bottom = Edge(x0, y1, zd, x1, y1, zc, level);
        var left = Edge(x0, y0, za, x0, y1, zd, level);
        switch (mask)
        {
            case 1:
            case 14:
                Link(lines, left, top, index, seaLevel);
                break;
            case 2:
            case 13:
                Link(lines, top, right, index, seaLevel);
                break;
            case 3:
            case 12:
                Link(lines, left, right, index, seaLevel);
                break;
            case 4:
            case 11:
                Link(lines, right, bottom, index, seaLevel);
                break;
            case 6:
            case 9:
                Link(lines, top, bottom, index, seaLevel);
                break;
            case 7:
            case 8:
                Link(lines, left, bottom, index, seaLevel);
                break;
            case 5:
                if (center >= level)
                {
                    Link(lines, left, bottom, index, seaLevel);
                    Link(lines, top, right, index, seaLevel);
                }
                else
                {
                    Link(lines, left, top, index, seaLevel);
                    Link(lines, right, bottom, index, seaLevel);
                }

                break;
            case 10:
                if (center >= level)
                {
                    Link(lines, left, top, index, seaLevel);
                    Link(lines, right, bottom, index, seaLevel);
                }
                else
                {
                    Link(lines, left, bottom, index, seaLevel);
                    Link(lines, top, right, index, seaLevel);
                }

                break;
        }
    }

    private static (float X, float Y) Edge(float x0, float y0, float z0, float x1, float y1, float z1, float level)
    {
        var span = z1 - z0;
        var t = Math.Abs(span) < 0.0001f ? 0f : (level - z0) / span;
        t = Math.Clamp(t, 0f, 1f);
        return (x0 + (x1 - x0) * t, y0 + (y1 - y0) * t);
    }

    private static void Link(List<ContourSegment> lines, (float X, float Y) start, (float X, float Y) end, bool index, bool seaLevel)
    {
        if (MathF.Abs(start.X - end.X) < 0.01f && MathF.Abs(start.Y - end.Y) < 0.01f)
            return;
        lines.Add(new ContourSegment(start.X, start.Y, end.X, end.Y, index, seaLevel));
    }
}
