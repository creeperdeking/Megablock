namespace Megablock;

public readonly record struct ContourSegment(float X0, float Y0, float X1, float Y1, bool Index, bool SeaLevel, int Level);

public readonly record struct ContourRun(int Meters, (float X, float Y)[] Points);

public readonly record struct ContourLabel(float X, float Y, float DirectionX, float DirectionY, int Meters);

/// <summary>
/// Elevation contours on the half-block grid. A line is drawn every 10 m.
/// Every 50 m is marked as an index line. Every 100 m can carry its altitude.
/// Sea level is marked on its own.
/// </summary>
public static class ContourLines
{
    public const int IntervalMeters = 10;
    public const int IndexMeters = 50;
    public const int LabeledMeters = 100;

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

    /// <summary>Connected pieces of each 100 m contour, including sea level.</summary>
    public static List<ContourRun> Runs(IReadOnlyList<ContourSegment> lines)
    {
        var byLevel = new Dictionary<int, List<int>>();
        for (var index = 0; index < lines.Count; index++)
        {
            var level = lines[index].Level;
            if (level % LabeledMeters != 0)
                continue;
            if (!byLevel.TryGetValue(level, out var group))
            {
                group = [];
                byLevel[level] = group;
            }

            group.Add(index);
        }

        var runs = new List<ContourRun>();
        foreach (var (level, group) in byLevel)
        {
            foreach (var points in Chains(lines, group))
            {
                if (points.Length >= 2)
                    runs.Add(new ContourRun(level, points));
            }
        }

        return runs;
    }

    /// <summary>Altitude labels along the 100 m contours. Spacing is in cells.</summary>
    public static List<ContourLabel> Labels(IReadOnlyList<ContourSegment> lines, float spacingCells, HalfBlockAltitudes? grid = null)
    {
        var labels = new List<ContourLabel>();
        foreach (var run in Runs(lines))
            Place(run, spacingCells, labels, grid);
        return labels;
    }

    public static void Place(ContourRun run, float spacingCells, List<ContourLabel> labels, HalfBlockAltitudes? grid = null)
    {
        var points = run.Points;
        if (points.Length < 2)
            return;
        var along = new float[points.Length];
        for (var index = 1; index < points.Length; index++)
        {
            var dx = points[index].X - points[index - 1].X;
            var dy = points[index].Y - points[index - 1].Y;
            along[index] = along[index - 1] + MathF.Sqrt(dx * dx + dy * dy);
        }

        var total = along[^1];
        if (total < 24f)
            return;
        var gap = MathF.Max(spacingCells, 1f);
        if (total < gap)
        {
            AddLabel(labels, points, along, run.Meters, total * 0.5f, grid);
            return;
        }

        for (var distance = gap * 0.5f; distance < total; distance += gap)
            AddLabel(labels, points, along, run.Meters, distance, grid);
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
                Link(lines, left, top, index, seaLevel, level);
                break;
            case 2:
            case 13:
                Link(lines, top, right, index, seaLevel, level);
                break;
            case 3:
            case 12:
                Link(lines, left, right, index, seaLevel, level);
                break;
            case 4:
            case 11:
                Link(lines, right, bottom, index, seaLevel, level);
                break;
            case 6:
            case 9:
                Link(lines, top, bottom, index, seaLevel, level);
                break;
            case 7:
            case 8:
                Link(lines, left, bottom, index, seaLevel, level);
                break;
            case 5:
                if (center >= level)
                {
                    Link(lines, left, bottom, index, seaLevel, level);
                    Link(lines, top, right, index, seaLevel, level);
                }
                else
                {
                    Link(lines, left, top, index, seaLevel, level);
                    Link(lines, right, bottom, index, seaLevel, level);
                }

                break;
            case 10:
                if (center >= level)
                {
                    Link(lines, left, top, index, seaLevel, level);
                    Link(lines, right, bottom, index, seaLevel, level);
                }
                else
                {
                    Link(lines, left, bottom, index, seaLevel, level);
                    Link(lines, top, right, index, seaLevel, level);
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

    private static void Link(List<ContourSegment> lines, (float X, float Y) start, (float X, float Y) end, bool index, bool seaLevel, int level)
    {
        if (MathF.Abs(start.X - end.X) < 0.01f && MathF.Abs(start.Y - end.Y) < 0.01f)
            return;
        lines.Add(new ContourSegment(start.X, start.Y, end.X, end.Y, index, seaLevel, level));
    }

    private readonly record struct EndKey(int X, int Y);

    private static EndKey Key(float x, float y) => new((int)MathF.Round(x * 100f), (int)MathF.Round(y * 100f));

    private static List<(float X, float Y)[]> Chains(IReadOnlyList<ContourSegment> lines, List<int> group)
    {
        var degree = new Dictionary<EndKey, int>();
        var at = new Dictionary<EndKey, List<int>>();
        foreach (var index in group)
        {
            var line = lines[index];
            Touch(degree, at, Key(line.X0, line.Y0), index);
            Touch(degree, at, Key(line.X1, line.Y1), index);
        }

        var used = new HashSet<int>();
        var chains = new List<(float X, float Y)[]>();
        foreach (var index in group)
        {
            if (used.Contains(index))
                continue;
            var line = lines[index];
            var startA = degree[Key(line.X0, line.Y0)] == 1;
            var startB = degree[Key(line.X1, line.Y1)] == 1;
            if (!startA && !startB)
                continue;
            chains.Add(Walk(lines, at, used, index, startA));
        }

        foreach (var index in group)
        {
            if (!used.Contains(index))
                chains.Add(Walk(lines, at, used, index, fromStart: true));
        }

        return chains;
    }

    private static void Touch(Dictionary<EndKey, int> degree, Dictionary<EndKey, List<int>> at, EndKey key, int index)
    {
        degree[key] = degree.TryGetValue(key, out var count) ? count + 1 : 1;
        if (!at.TryGetValue(key, out var list))
        {
            list = [];
            at[key] = list;
        }

        list.Add(index);
    }

    private static (float X, float Y)[] Walk(
        IReadOnlyList<ContourSegment> lines,
        Dictionary<EndKey, List<int>> at,
        HashSet<int> used,
        int start,
        bool fromStart)
    {
        var points = new List<(float X, float Y)>();
        var line = lines[start];
        used.Add(start);
        points.Add(fromStart ? (line.X0, line.Y0) : (line.X1, line.Y1));
        var next = fromStart ? Key(line.X1, line.Y1) : Key(line.X0, line.Y0);
        points.Add(fromStart ? (line.X1, line.Y1) : (line.X0, line.Y0));
        var guard = 0;
        while (guard++ <= lines.Count && at.TryGetValue(next, out var choices))
        {
            var found = -1;
            foreach (var index in choices)
            {
                if (used.Contains(index))
                    continue;
                found = index;
                break;
            }

            if (found < 0)
                break;
            used.Add(found);
            var step = lines[found];
            var forward = Key(step.X0, step.Y0).Equals(next);
            next = forward ? Key(step.X1, step.Y1) : Key(step.X0, step.Y0);
            points.Add(forward ? (step.X1, step.Y1) : (step.X0, step.Y0));
        }

        return points.ToArray();
    }

    private static void AddLabel(List<ContourLabel> labels, (float X, float Y)[] points, float[] along, int meters, float distance, HalfBlockAltitudes? grid)
    {
        var index = 1;
        while (index < along.Length - 1 && along[index] < distance)
            index++;
        var span = along[index] - along[index - 1];
        var t = span < 0.001f ? 0f : (distance - along[index - 1]) / span;
        t = Math.Clamp(t, 0f, 1f);
        var from = points[index - 1];
        var to = points[index];
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.001f)
            return;
        dx /= length;
        dy /= length;
        var x = from.X + (to.X - from.X) * t;
        var y = from.Y + (to.Y - from.Y) * t;
        if (FacesDownhill(grid, x, y, dx, dy, meters))
        {
            dx = -dx;
            dy = -dy;
        }

        labels.Add(new ContourLabel(x, y, dx, dy, meters));
    }

    /// <summary>
    /// The top of a label is the left of its writing direction, (dy, -dx), in cell space.
    /// Flip when that side is the lower ground.
    /// </summary>
    private static bool FacesDownhill(HalfBlockAltitudes? grid, float x, float y, float dx, float dy, int meters)
    {
        if (grid == null)
            return false;
        var probe = MathF.Max(grid.Step * 0.2f, 4f);
        var topX = dy;
        var topY = -dx;
        var towardTop = grid.TrySample(x + topX * probe, y + topY * probe, out var up);
        var towardBase = grid.TrySample(x - topX * probe, y - topY * probe, out var down);
        if (towardTop && towardBase)
            return down > up + 0.05f;
        if (towardTop)
            return up < meters - 0.05f;
        if (towardBase)
            return down > meters + 0.05f;
        return false;
    }
}
