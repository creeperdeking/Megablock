namespace Megablock;

/// <summary>
/// Water held by a dam. The shoreline is a contour at the water level, and the dam closes it.
/// The full pool sits 5 m under the crest, and the level drops by another 5 m when that contour
/// does not close around a bowl, down to the lowest point on the dam.
/// </summary>
public readonly record struct DamFacts(float HeightMeters, float VolumeCubicMeters);

/// <summary>
/// One step of the capacity integral. Levels drop by 5 m from 5 m under the crest.
/// The last step is the thalweg and holds no water.
/// </summary>
public readonly record struct FillSlice(float LevelMeters, float AreaSquareMeters, (float X, float Y)[][] Lakes);

/// <summary>The water drawn for one dam.</summary>
public readonly record struct DamWater(InfrastructureStroke Dam, (float X, float Y)[][] Lakes);

public static class Reservoir
{
    public const float DropMeters = 5f;

    /// <summary>The full pool and the stored capacity sit this far under the crest.</summary>
    public const float FreeboardMeters = 5f;

    public static (float X, float Y)[][] Fill(HalfBlockAltitudes grid, IReadOnlyList<InfrastructureStroke> dams)
    {
        if (grid.Columns < 2 || grid.Rows < 2 || grid.Step < 1)
            return [];
        var lakes = new List<(float X, float Y)[]>();
        foreach (var dam in dams)
            lakes.AddRange(Water(grid, dam));

        return lakes.ToArray();
    }

    public static (float X, float Y)[][] Water(HalfBlockAltitudes grid, InfrastructureStroke dam) =>
        Lakes(grid, dam).ToArray();

    /// <summary>
    /// A dam with no river of its own holds a full lake when an aqueduct joins it to a higher dam
    /// and another, or the same, aqueduct carries the water out to a river.
    /// A line may meet either dam or that dam's lake. The outlet meets the river itself.
    /// The dam's highest ground must sit at least <see cref="FreeboardMeters"/> below the other dam's lowest ground,
    /// and the river meeting must sit below this dam's lowest ground.
    /// River courses are cell positions.
    /// </summary>
    public static bool FedFromHigherDam(HalfBlockAltitudes grid, InfrastructureStroke dam, IReadOnlyList<InfrastructureStroke> dams, IReadOnlyList<InfrastructureStroke> aqueducts, IReadOnlyList<(float X, float Y)[]> rivers)
    {
        var waters = new (InfrastructureStroke Dam, (float X, float Y)[][] Lakes)[dams.Count];
        for (var index = 0; index < dams.Count; index++)
            waters[index] = (dams[index], Water(grid, dams[index]));
        return FedFromHigherDam(grid, dam, waters, aqueducts, rivers);
    }

    /// <summary>
    /// A dam with no river of its own holds a full lake when an aqueduct joins it to a higher dam
    /// and another, or the same, aqueduct carries the water out to a river.
    /// A line may meet either dam or that dam's lake. The outlet meets the river itself.
    /// The dam's highest ground must sit at least <see cref="FreeboardMeters"/> below the other dam's lowest ground,
    /// and the river meeting must sit below this dam's lowest ground.
    /// River courses are cell positions.
    /// </summary>
    public static bool FedFromHigherDam(HalfBlockAltitudes grid, InfrastructureStroke dam, IReadOnlyList<(InfrastructureStroke Dam, (float X, float Y)[][] Lakes)> waters, IReadOnlyList<InfrastructureStroke> aqueducts, IReadOnlyList<(float X, float Y)[]> rivers)
    {
        if (!TryGround(grid, dam, out var lowestHere, out var highest) || aqueducts.Count == 0 || rivers.Count == 0)
            return false;
        var points = new List<(float X, float Y)>();
        var parent = new List<int>();
        int Index(float x, float y)
        {
            for (var index = 0; index < points.Count; index++)
            {
                if (MathF.Abs(points[index].X - x) <= 0.001f && MathF.Abs(points[index].Y - y) <= 0.001f)
                    return index;
            }

            points.Add((x, y));
            parent.Add(parent.Count);
            return points.Count - 1;
        }

        int Find(int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        void Union(int left, int right)
        {
            left = Find(left);
            right = Find(right);
            if (left != right)
                parent[right] = left;
        }

        foreach (var span in aqueducts)
            Union(Index(span.X0, span.Y0), Index(span.X1, span.Y1));

        var hits = new List<int>[waters.Count];
        for (var index = 0; index < waters.Count; index++)
        {
            hits[index] = new List<int>();
            var shore = waters[index].Dam;
            foreach (var span in aqueducts)
            {
                var onDam = DamFace.Holds(shore.X0, shore.Y0, shore.X1, shore.Y1, span.X0, span.Y0, 1f)
                    || DamFace.Holds(shore.X0, shore.Y0, shore.X1, shore.Y1, span.X1, span.Y1, 1f);
                if (!onDam && !MeetsLake(waters[index].Lakes, span.X0, span.Y0, span.X1, span.Y1))
                    continue;
                hits[index].Add(Index(span.X0, span.Y0));
            }

            for (var extra = 1; extra < hits[index].Count; extra++)
                Union(hits[index][0], hits[index][extra]);
        }

        var self = -1;
        for (var index = 0; index < waters.Count; index++)
        {
            if (!SameDam(waters[index].Dam, dam))
                continue;
            self = index;
            break;
        }

        if (self < 0 || hits[self].Count == 0)
            return false;
        var component = Find(hits[self][0]);
        var supplied = false;
        for (var index = 0; index < waters.Count; index++)
        {
            if (index == self || hits[index].Count == 0 || Find(hits[index][0]) != component)
                continue;
            if (TryGround(grid, waters[index].Dam, out var lowest, out _) && highest + FreeboardMeters <= lowest + 0.05f)
            {
                supplied = true;
                break;
            }
        }

        if (!supplied)
            return false;

        var spots = new List<(float X, float Y)>(4);
        foreach (var span in aqueducts)
        {
            if (Find(Index(span.X0, span.Y0)) != component)
                continue;
            foreach (var course in rivers)
            {
                for (var index = 1; index < course.Length; index++)
                {
                    var from = course[index - 1];
                    var to = course[index];
                    spots.Clear();
                    CollectRiverMeetings(span.X0, span.Y0, span.X1, span.Y1, from.X, from.Y, to.X, to.Y, spots);
                    foreach (var spot in spots)
                    {
                        if (grid.TrySample(spot.X, spot.Y, out var altitude) && altitude + 0.05f < lowestHere)
                            return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Where an aqueduct meets a river reach: a crossing, an overlap, or an end within one cell.</summary>
    private static void CollectRiverMeetings(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy, List<(float X, float Y)> spots)
    {
        var rx = bx - ax;
        var ry = by - ay;
        var sx = dx - cx;
        var sy = dy - cy;
        var den = rx * sy - ry * sx;
        var qx = cx - ax;
        var qy = cy - ay;
        if (MathF.Abs(den) <= 1e-4f)
        {
            if (MathF.Abs(qx * ry - qy * rx) <= 1e-3f)
            {
                var span = rx * rx + ry * ry;
                if (span > 1e-8f)
                {
                    var t0 = (qx * rx + qy * ry) / span;
                    var t1 = ((dx - ax) * rx + (dy - ay) * ry) / span;
                    if (t0 > t1)
                        (t0, t1) = (t1, t0);
                    var lo = MathF.Max(0f, t0);
                    var hi = MathF.Min(1f, t1);
                    if (hi >= lo - 1e-4f)
                    {
                        spots.Add((ax + rx * lo, ay + ry * lo));
                        spots.Add((ax + rx * hi, ay + ry * hi));
                    }
                }
            }
        }
        else
        {
            var t = (qx * sy - qy * sx) / den;
            var u = (qx * ry - qy * rx) / den;
            if (t is >= -1e-4f and <= 1f + 1e-4f && u is >= -1e-4f and <= 1f + 1e-4f)
                spots.Add((ax + rx * Math.Clamp(t, 0f, 1f), ay + ry * Math.Clamp(t, 0f, 1f)));
        }

        if (NearestOnSegment(ax, ay, cx, cy, dx, dy, 1f, out var nearX, out var nearY))
            spots.Add((nearX, nearY));
        if (NearestOnSegment(bx, by, cx, cy, dx, dy, 1f, out nearX, out nearY))
            spots.Add((nearX, nearY));
    }

    private static bool NearestOnSegment(float px, float py, float x0, float y0, float x1, float y1, float reach, out float x, out float y)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var span = dx * dx + dy * dy;
        var t = span <= 1e-8f ? 0f : Math.Clamp(((px - x0) * dx + (py - y0) * dy) / span, 0f, 1f);
        x = x0 + dx * t;
        y = y0 + dy * t;
        var ex = px - x;
        var ey = py - y;
        return ex * ex + ey * ey <= reach * reach;
    }

    /// <summary>Lowest and highest ground on the dam chord.</summary>
    public static bool TryGround(HalfBlockAltitudes grid, InfrastructureStroke dam, out float lowest, out float highest)
    {
        lowest = 0f;
        highest = 0f;
        var dx = dam.X1 - dam.X0;
        var dy = dam.Y1 - dam.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || !grid.TrySample(dam.X0, dam.Y0, out var start) || !grid.TrySample(dam.X1, dam.Y1, out var end))
            return false;
        lowest = MathF.Min(start, end);
        highest = MathF.Max(start, end);
        var count = Math.Max(2, (int)MathF.Ceiling(length));
        for (var index = 1; index < count; index++)
        {
            var t = index / (float)count;
            if (!grid.TrySample(dam.X0 + dx * t, dam.Y0 + dy * t, out var altitude))
                continue;
            lowest = MathF.Min(lowest, altitude);
            highest = MathF.Max(highest, altitude);
        }

        return true;
    }

    private static bool MeetsLake((float X, float Y)[][] lakes, float x0, float y0, float x1, float y1)
    {
        foreach (var lake in lakes)
        {
            if (lake.Length < 3)
                continue;
            if (Contains(lake, x0, y0) || Contains(lake, x1, y1))
                return true;
            for (var index = 0; index < lake.Length; index++)
            {
                var from = lake[index];
                var to = lake[(index + 1) % lake.Length];
                if (SegmentsTouch(x0, y0, x1, y1, from.X, from.Y, to.X, to.Y))
                    return true;
            }
        }

        return false;
    }

    private static bool SegmentsTouch(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
    {
        var rx = bx - ax;
        var ry = by - ay;
        var sx = dx - cx;
        var sy = dy - cy;
        var den = rx * sy - ry * sx;
        var qx = cx - ax;
        var qy = cy - ay;
        if (MathF.Abs(den) <= 1e-4f)
        {
            if (MathF.Abs(qx * ry - qy * rx) > 1e-3f)
                return false;
            var span = rx * rx + ry * ry;
            if (span <= 1e-8f)
                return false;
            var t0 = (qx * rx + qy * ry) / span;
            var t1 = ((dx - ax) * rx + (dy - ay) * ry) / span;
            if (t0 > t1)
                (t0, t1) = (t1, t0);
            return t1 >= -1e-4f && t0 <= 1f + 1e-4f;
        }

        var t = (qx * sy - qy * sx) / den;
        var u = (qx * ry - qy * rx) / den;
        return t is >= -1e-4f and <= 1f + 1e-4f && u is >= -1e-4f and <= 1f + 1e-4f;
    }

    private static bool SameDam(InfrastructureStroke dam, InfrastructureStroke other) =>
        MathF.Abs(dam.X0 - other.X0) <= 0.001f && MathF.Abs(dam.Y0 - other.Y0) <= 0.001f && MathF.Abs(dam.X1 - other.X1) <= 0.001f && MathF.Abs(dam.Y1 - other.Y1) <= 0.001f
        || MathF.Abs(dam.X0 - other.X1) <= 0.001f && MathF.Abs(dam.Y0 - other.Y1) <= 0.001f && MathF.Abs(dam.X1 - other.X0) <= 0.001f && MathF.Abs(dam.Y1 - other.Y0) <= 0.001f;

    /// <summary>The crest is the lower abutment. The thalweg is the lowest point on the straight chord.</summary>
    public static bool TryElevations(HalfBlockAltitudes grid, float x0, float y0, float x1, float y1, out float crest, out float thalweg)
    {
        crest = 0f;
        thalweg = 0f;
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || !grid.TrySample(x0, y0, out var start) || !grid.TrySample(x1, y1, out var end))
            return false;
        crest = MathF.Min(start, end);
        thalweg = LowestOnDam(grid, x0, y0, dx, dy, length);
        return true;
    }

    /// <summary>Crest above the lowest point on the dam. This does not trace the reservoir.</summary>
    public static float MaximumHeight(HalfBlockAltitudes grid, float x0, float y0, float x1, float y1) =>
        TryElevations(grid, x0, y0, x1, y1, out var crest, out var thalweg) ? MathF.Max(0f, crest - thalweg) : 0f;

    /// <summary>
    /// Dam height is the crest above the lowest point on the dam.
    /// Volume integrates the closed contour area every 5 m from 5 m under that crest down to the bottom.
    /// </summary>
    public static DamFacts Facts(HalfBlockAltitudes grid, InfrastructureStroke dam)
    {
        if (!TryElevations(grid, dam.X0, dam.Y0, dam.X1, dam.Y1, out var crest, out var thalweg))
            return new DamFacts(0f, 0f);
        var height = MathF.Max(0f, crest - thalweg);
        if (height <= 0f || crest <= 0f)
            return new DamFacts(height, 0f);
        return new DamFacts(height, VolumeBelow(Slices(grid, dam), 0));
    }

    /// <summary>The contour slices the capacity integral walks, from 5 m under the crest down to the thalweg.</summary>
    public static FillSlice[] Slices(HalfBlockAltitudes grid, InfrastructureStroke dam)
    {
        if (grid.Columns < 2 || grid.Rows < 2 || grid.Step < 1)
            return [];
        if (!TryElevations(grid, dam.X0, dam.Y0, dam.X1, dam.Y1, out var crest, out var thalweg))
            return [];
        if (crest - FreeboardMeters <= thalweg || crest <= 0f)
            return [];

        var dx = dam.X1 - dam.X0;
        var dy = dam.Y1 - dam.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var slices = new List<FillSlice>();
        // The drawn pool is the first closed shore. Lower contours that leave it are the long way
        // around the hillside; counting them makes a small lake outrank a larger dam.
        (float X, float Y)[][]? basin = null;
        var basinArea = 0f;
        var previous = 0f;
        for (var drop = FreeboardMeters; ; drop += DropMeters)
        {
            var level = crest - drop;
            if (level <= thalweg || level <= 0f)
                break;
            var found = AtLevel(grid, dam.X0, dam.Y0, dx, dy, length, level);
            (float X, float Y)[][] lakes;
            float area;
            if (basin == null)
            {
                lakes = found.ToArray();
                area = SquareMeters(lakes);
                if (lakes.Length > 0 && area > 0f)
                {
                    basin = lakes;
                    basinArea = area;
                    previous = area;
                }
            }
            else if (TryKeepInside(grid, basin, found, out lakes))
            {
                area = MathF.Min(SquareMeters(lakes), previous);
            }
            else
            {
                (area, lakes) = WettedShore(grid, basin, level);
                area = MathF.Min(area, MathF.Min(basinArea, previous));
            }

            if (area > 0f)
                previous = area;
            slices.Add(new FillSlice(level, area, lakes));
        }

        slices.Add(new FillSlice(thalweg, 0f, []));
        return slices.ToArray();
    }

    /// <summary>Water stored when the surface is the slice at <paramref name="index"/>, down to the thalweg.</summary>
    public static float VolumeBelow(IReadOnlyList<FillSlice> slices, int index)
    {
        if (index < 0 || index >= slices.Count)
            return 0f;
        var volume = 0f;
        for (var step = index; step < slices.Count - 1; step++)
        {
            var dh = slices[step].LevelMeters - slices[step + 1].LevelMeters;
            volume += (slices[step].AreaSquareMeters + slices[step + 1].AreaSquareMeters) * 0.5f * dh;
        }

        return MathF.Max(0f, volume);
    }

    public static bool Covers(IReadOnlyList<(float X, float Y)[]> lakes, float x, float y)
    {
        foreach (var lake in lakes)
        {
            if (Contains(lake, x, y))
                return true;
        }

        return false;
    }

    /// <summary>The dam whose drawn water contains the point. Overlapping pools keep the smaller one.</summary>
    public static bool TryOwner(IReadOnlyList<DamWater> waters, float x, float y, out InfrastructureStroke dam)
    {
        dam = default;
        var best = float.MaxValue;
        var found = false;
        foreach (var water in waters)
        {
            foreach (var lake in water.Lakes)
            {
                if (lake.Length < 3 || !Contains(lake, x, y))
                    continue;
                var area = MathF.Abs(Area(lake));
                if (area >= best)
                    continue;
                best = area;
                dam = water.Dam;
                found = true;
            }
        }

        return found;
    }

    private static List<(float X, float Y)[]> Lakes(HalfBlockAltitudes grid, InfrastructureStroke dam)
    {
        var x0 = dam.X0;
        var y0 = dam.Y0;
        var x1 = dam.X1;
        var y1 = dam.Y1;
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || !grid.TrySample(x0, y0, out var start) || !grid.TrySample(x1, y1, out var end))
            return [];
        var crest = MathF.Min(start, end);
        if (crest <= 0f)
            return [];

        var thalweg = LowestOnDam(grid, x0, y0, dx, dy, length);
        if (thalweg >= crest - FreeboardMeters)
            return [];

        for (var drop = FreeboardMeters; ; drop += DropMeters)
        {
            var level = crest - drop;
            if (level <= thalweg || level <= 0f)
                return [];
            var found = AtLevel(grid, x0, y0, dx, dy, length, level);
            if (found.Count > 0)
                return found;
        }
    }

    /// <summary>Polygon area in square meters. Coordinates are cell positions.</summary>
    private static float SquareMeters(IReadOnlyList<(float X, float Y)[]> lakes)
    {
        var area = 0f;
        var cell = EditorConstants.CellSizeMeters;
        foreach (var lake in lakes)
            area += MathF.Abs(Area(lake)) * cell * cell;
        return area;
    }

    /// <summary>Keeps only shores that stay inside the full pool. The long contour fails this.</summary>
    private static bool TryKeepInside(
        HalfBlockAltitudes grid,
        (float X, float Y)[][] basin,
        List<(float X, float Y)[]> found,
        out (float X, float Y)[][] lakes)
    {
        var kept = new List<(float X, float Y)[]>();
        foreach (var lake in found)
        {
            if (StaysInBasin(grid, basin, lake))
                kept.Add(lake);
        }

        lakes = kept.ToArray();
        return kept.Count > 0;
    }

    private static bool StaysInBasin(HalfBlockAltitudes grid, (float X, float Y)[][] basin, (float X, float Y)[] lake)
    {
        if (lake.Length < 3)
            return false;
        var basinArea = 0f;
        foreach (var part in basin)
            basinArea += MathF.Abs(Area(part));
        if (MathF.Abs(Area(lake)) > basinArea * 1.05f + 1f)
            return false;
        foreach (var point in lake)
        {
            if (!NearBasin(grid, basin, point))
                return false;
        }

        return true;
    }

    /// <summary>A shore vertex may sit one sample outside the upper waterline and still belong to the pool.</summary>
    private static bool NearBasin(HalfBlockAltitudes grid, (float X, float Y)[][] basin, (float X, float Y) point)
    {
        var margin = (float)grid.Step;
        (float X, float Y)[] offsets =
        [
            (0f, 0f),
            (margin, 0f),
            (-margin, 0f),
            (0f, margin),
            (0f, -margin),
        ];
        foreach (var offset in offsets)
        {
            var x = point.X + offset.X;
            var y = point.Y + offset.Y;
            foreach (var part in basin)
            {
                if (Contains(part, x, y))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Surface still inside the full pool: samples below this level.
    /// The outline is the blocky shore of those samples, for the fill preview.
    /// </summary>
    private static (float AreaSquareMeters, (float X, float Y)[][] Lakes) WettedShore(
        HalfBlockAltitudes grid,
        (float X, float Y)[][] basin,
        float level)
    {
        var wet = new HashSet<(int Column, int Row)>();
        foreach (var outline in basin)
        {
            if (outline.Length < 3)
                continue;
            CollectWet(grid, outline, level, wet);
        }

        if (wet.Count == 0)
            return (0f, []);

        var cell = grid.Step * EditorConstants.CellSizeMeters;
        return (wet.Count * cell * cell, TraceWet(wet, grid.Step));
    }

    private static void CollectWet(HalfBlockAltitudes grid, (float X, float Y)[] outline, float level, HashSet<(int Column, int Row)> wet)
    {
        var minX = outline[0].X;
        var maxX = outline[0].X;
        var minY = outline[0].Y;
        var maxY = outline[0].Y;
        foreach (var point in outline)
        {
            minX = MathF.Min(minX, point.X);
            maxX = MathF.Max(maxX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxY = MathF.Max(maxY, point.Y);
        }

        var step = grid.Step;
        var row0 = Math.Clamp((int)MathF.Floor(minY / step), 0, grid.Rows - 1);
        var row1 = Math.Clamp((int)MathF.Ceiling(maxY / step), 0, grid.Rows - 1);
        var col0 = Math.Clamp((int)MathF.Floor(minX / step), 0, grid.Columns - 1);
        var col1 = Math.Clamp((int)MathF.Ceiling(maxX / step), 0, grid.Columns - 1);
        var hits = new List<float>();
        for (var row = row0; row <= row1; row++)
        {
            var y = row * (float)step;
            hits.Clear();
            for (var index = 0; index < outline.Length; index++)
            {
                var from = outline[index];
                var to = outline[(index + 1) % outline.Length];
                if ((from.Y > y) == (to.Y > y))
                    continue;
                var t = (y - from.Y) / (to.Y - from.Y);
                hits.Add(from.X + (to.X - from.X) * t);
            }

            hits.Sort();
            for (var index = 0; index + 1 < hits.Count; index += 2)
            {
                var left = Math.Max(col0, (int)MathF.Ceiling(hits[index] / step));
                var right = Math.Min(col1, (int)MathF.Floor(hits[index + 1] / step));
                for (var column = left; column <= right; column++)
                {
                    var meters = grid.Meters[row * grid.Columns + column];
                    if (meters > 0f && meters < level)
                        wet.Add((column, row));
                }
            }
        }
    }

    /// <summary>Outer shore of the wetted samples, as squares one altitude step across.</summary>
    private static (float X, float Y)[][] TraceWet(HashSet<(int Column, int Row)> wet, int step)
    {
        var edges = new HashSet<(int X, int Y, int X2, int Y2)>();
        foreach (var (column, row) in wet)
        {
            var left = column * 2 - 1;
            var right = column * 2 + 1;
            var top = row * 2 - 1;
            var bottom = row * 2 + 1;
            ToggleEdge(edges, left, top, right, top);
            ToggleEdge(edges, right, top, right, bottom);
            ToggleEdge(edges, right, bottom, left, bottom);
            ToggleEdge(edges, left, bottom, left, top);
        }

        var next = new Dictionary<(int X, int Y), List<(int X, int Y)>>();
        foreach (var edge in edges)
        {
            var from = (edge.X, edge.Y);
            if (!next.TryGetValue(from, out var list))
            {
                list = [];
                next[from] = list;
            }

            list.Add((edge.X2, edge.Y2));
        }

        var scale = step * 0.5f;
        (float X, float Y)[]? largest = null;
        var largestArea = 0f;
        foreach (var start in edges.ToArray())
        {
            if (!edges.Contains(start))
                continue;
            var origin = (start.X, start.Y);
            var from = origin;
            var loop = new List<(float X, float Y)>();
            var guard = 0;
            do
            {
                if (!next.TryGetValue(from, out var options))
                    break;
                var picked = -1;
                for (var index = 0; index < options.Count; index++)
                {
                    var candidate = options[index];
                    if (edges.Contains((from.X, from.Y, candidate.X, candidate.Y)))
                    {
                        picked = index;
                        break;
                    }
                }

                if (picked < 0)
                    break;
                var to = options[picked];
                edges.Remove((from.X, from.Y, to.X, to.Y));
                options.RemoveAt(picked);
                loop.Add((from.X * scale, from.Y * scale));
                from = to;
            }
            while (from != origin && ++guard < wet.Count * 8);

            if (loop.Count < 3)
                continue;
            var area = MathF.Abs(Area(loop));
            if (area <= largestArea)
                continue;
            largestArea = area;
            largest = loop.ToArray();
        }

        return largest == null ? [] : [largest];
    }

    private static void ToggleEdge(HashSet<(int X, int Y, int X2, int Y2)> edges, int x, int y, int x2, int y2)
    {
        if (!edges.Remove((x2, y2, x, y)))
            edges.Add((x, y, x2, y2));
    }

    private static List<(float X, float Y)[]> AtLevel(
        HalfBlockAltitudes grid,
        float x0,
        float y0,
        float dx,
        float dy,
        float length,
        float level)
    {
        var graph = ContourGraph.Build(grid, level);
        var lakes = new List<(float X, float Y)[]>();
        if (graph.Count == 0)
            return lakes;

        foreach (var (pier0, pier1) in Spans(grid, x0, y0, dx, dy, length, level))
        {
            if (!graph.TryNearest(pier0.X, pier0.Y, grid.Step * 1.5f, out var start)
                || !graph.TryNearest(pier1.X, pier1.Y, grid.Step * 1.5f, out var goal)
                || start == goal)
                continue;

            (float X, float Y)[]? chosen = null;
            var chosenArea = float.PositiveInfinity;
            foreach (var path in graph.Walks(start, goal))
            {
                var outline = Outline(pier0, path, pier1);
                ClearDamCrossings(outline);
                outline = HoldAgainstDam(grid, outline);
                Uncross(outline);
                var area = MathF.Abs(Area(outline));
                if (outline.Count < 3 || area < grid.Step * grid.Step * 0.25f || area >= chosenArea)
                    continue;
                // The other direction follows the same contour the long way, around land below the crest.
                // Clipped against the dam, that shore becomes a band running off alongside it.
                if (ReachesEdge(grid, outline) || !Bowl(grid, outline, level))
                    continue;
                chosenArea = area;
                chosen = outline.ToArray();
            }

            if (chosen != null)
                lakes.Add(chosen);
        }

        return lakes;
    }

    /// <summary>The shore leaves the map, so this side of the contour is not a closed pool.</summary>
    private static bool ReachesEdge(HalfBlockAltitudes grid, List<(float X, float Y)> outline)
    {
        var maxX = (grid.Columns - 1) * (float)grid.Step;
        var maxY = (grid.Rows - 1) * (float)grid.Step;
        const float edge = 0.5f;
        foreach (var point in outline)
        {
            if (point.X <= edge || point.Y <= edge || point.X >= maxX - edge || point.Y >= maxY - edge)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The outline holds water when ground inside it is below the shore and above the sea.
    /// One point between the dam and the vertex average can sit on a spur, so the whole interior is scanned.
    /// </summary>
    private static bool Bowl(HalfBlockAltitudes grid, List<(float X, float Y)> outline, float level)
    {
        var sawInside = false;
        var submerged = false;
        if (!ScanInterior(grid, outline, level, ref sawInside, ref submerged))
            return false;
        if (sawInside)
            return submerged;
        return Probe(grid, outline, level);
    }

    private static bool Probe(HalfBlockAltitudes grid, List<(float X, float Y)> outline, float level)
    {
        var centroidX = 0f;
        var centroidY = 0f;
        foreach (var point in outline)
        {
            centroidX += point.X;
            centroidY += point.Y;
        }

        centroidX /= outline.Count;
        centroidY /= outline.Count;
        var chordX = (outline[0].X + outline[^1].X) * 0.5f;
        var chordY = (outline[0].Y + outline[^1].Y) * 0.5f;
        var probeX = chordX + (centroidX - chordX) * 0.35f;
        var probeY = chordY + (centroidY - chordY) * 0.35f;
        return grid.TrySample(probeX, probeY, out var meters) && meters < level && meters > 0f;
    }

    /// <summary>
    /// A contour step can sit downstream of the chord, so the shore crosses the dam.
    /// Only that downstream point is removed. Dropping the upstream end makes the next edge cross too,
    /// and the pass then eats the bay, so a higher pool can come out smaller than the one below it.
    /// </summary>
    private static void ClearDamCrossings(List<(float X, float Y)> outline)
    {
        if (outline.Count < 4)
            return;
        var pier0 = outline[0];
        var pier1 = outline[^1];
        var water = 0f;
        foreach (var point in outline)
            water += ChordSide(pier0, pier1, point);
        var waterSide = MathF.Sign(water);
        for (var pass = 0; pass < outline.Count; pass++)
        {
            var remove = -1;
            for (var index = 0; index < outline.Count - 1; index++)
            {
                if (!ProperCross(outline[index], outline[index + 1], pier0, pier1))
                    continue;
                remove = DownstreamEnd(outline, index, pier0, pier1, waterSide);
                break;
            }

            if (remove <= 0 || remove >= outline.Count - 1)
                return;
            outline.RemoveAt(remove);
            if (outline.Count < 4)
                return;
        }
    }

    private static int DownstreamEnd(List<(float X, float Y)> outline, int index, (float X, float Y) pier0, (float X, float Y) pier1, float waterSide)
    {
        var second = index + 1;
        if (waterSide == 0f)
            return index == 0 ? second : index;
        var wrongFirst = ChordSide(pier0, pier1, outline[index]) * waterSide < 0f;
        var wrongSecond = ChordSide(pier0, pier1, outline[second]) * waterSide < 0f;
        if (wrongFirst && index > 0)
            return index;
        if (wrongSecond && second < outline.Count - 1)
            return second;
        return index == 0 ? second : index;
    }

    private static float ChordSide((float X, float Y) pier0, (float X, float Y) pier1, (float X, float Y) point) =>
        (pier1.X - pier0.X) * (point.Y - pier0.Y) - (pier1.Y - pier0.Y) * (point.X - pier0.X);

    /// <summary>
    /// A shore edge can cross another and pinch the outline into a bowtie.
    /// The mesh cannot fill that, so the chain between the two edges is reversed until the outline is simple.
    /// The two piers stay where they are.
    /// </summary>
    private static void Uncross(List<(float X, float Y)> outline)
    {
        if (outline.Count < 4)
            return;
        for (var pass = 0; pass < outline.Count; pass++)
        {
            var found = false;
            for (var i = 0; i < outline.Count && !found; i++)
            {
                var nextI = (i + 1) % outline.Count;
                var a = outline[i];
                var b = outline[nextI];
                for (var j = i + 2; j < outline.Count; j++)
                {
                    var next = (j + 1) % outline.Count;
                    if (next == i || next == 0 || i + 1 >= j)
                        continue;
                    if (!ProperCross(a, b, outline[j], outline[next]))
                        continue;
                    outline.Reverse(i + 1, j - i);
                    found = true;
                    break;
                }
            }

            if (!found)
                return;
        }
    }

    /// <summary>
    /// The shore closes on the crest, bowed into the pool. Anything downstream of the dam line is cut off.
    /// </summary>
    private static List<(float X, float Y)> HoldAgainstDam(HalfBlockAltitudes grid, List<(float X, float Y)> outline)
    {
        if (outline.Count < 3)
            return outline;
        var pier0 = outline[0];
        var pier1 = outline[^1];
        var side = DamArch.Guess(grid, pier0.X, pier0.Y, pier1.X, pier1.Y);
        if (side.X == 0f && side.Y == 0f)
            return outline;
        var clipped = ClipUpstream(outline, pier0, side);
        return clipped.Count < 3 ? clipped : FaceWithArch(clipped, pier0, pier1, side);
    }

    private static List<(float X, float Y)> ClipUpstream(List<(float X, float Y)> outline, (float X, float Y) origin, (float X, float Y) side)
    {
        var clipped = new List<(float X, float Y)>(outline.Count + 2);
        for (var index = 0; index < outline.Count; index++)
        {
            var from = outline[index];
            var to = outline[(index + 1) % outline.Count];
            var inFrom = Upstream(from, origin, side);
            var inTo = Upstream(to, origin, side);
            if (inFrom && inTo)
                Add(clipped, to);
            else if (inFrom)
                Add(clipped, CrossDam(from, to, origin, side));
            else if (inTo)
            {
                Add(clipped, CrossDam(from, to, origin, side));
                Add(clipped, to);
            }
        }

        return clipped;
    }

    private static List<(float X, float Y)> FaceWithArch(List<(float X, float Y)> outline, (float X, float Y) pier0, (float X, float Y) pier1, (float X, float Y) side)
    {
        var at0 = Find(outline, pier0);
        var at1 = Find(outline, pier1);
        if (at0 < 0 || at1 < 0 || at0 == at1)
            return outline;
        if (!TryDamSpan(outline, at1, at0, pier0, side, out var between))
            return outline;

        var arch = DamArch.Curve(pier0.X, pier0.Y, pier1.X, pier1.Y, side.X, side.Y);
        var faced = new List<(float X, float Y)>(outline.Count + arch.Count);
        var skip = new HashSet<int>(between);
        for (var index = 0; index < outline.Count; index++)
        {
            if (skip.Contains(index))
                continue;
            Add(faced, outline[index]);
            if (index != at1)
                continue;
            for (var step = arch.Count - 2; step >= 1; step--)
                Add(faced, arch[step]);
        }

        return faced;
    }

    private static bool TryDamSpan(List<(float X, float Y)> outline, int from, int to, (float X, float Y) origin, (float X, float Y) side, out List<int> between)
    {
        between = new List<int>();
        for (var index = (from + 1) % outline.Count; index != to; index = (index + 1) % outline.Count)
        {
            if (!OnDam(outline[index], origin, side))
            {
                between.Clear();
                return false;
            }

            between.Add(index);
            if (between.Count > outline.Count)
                return false;
        }

        return true;
    }

    private static int Find(List<(float X, float Y)> outline, (float X, float Y) point)
    {
        for (var index = 0; index < outline.Count; index++)
        {
            if (Near(outline[index], point))
                return index;
        }

        return -1;
    }

    private static bool Upstream((float X, float Y) point, (float X, float Y) origin, (float X, float Y) side) =>
        (point.X - origin.X) * side.X + (point.Y - origin.Y) * side.Y >= -0.5f;

    private static bool OnDam((float X, float Y) point, (float X, float Y) origin, (float X, float Y) side) =>
        MathF.Abs((point.X - origin.X) * side.X + (point.Y - origin.Y) * side.Y) <= 0.75f;

    private static (float X, float Y) CrossDam((float X, float Y) from, (float X, float Y) to, (float X, float Y) origin, (float X, float Y) side)
    {
        var d0 = (from.X - origin.X) * side.X + (from.Y - origin.Y) * side.Y;
        var d1 = (to.X - origin.X) * side.X + (to.Y - origin.Y) * side.Y;
        var span = d0 - d1;
        var u = MathF.Abs(span) < 1e-4f ? 0f : Math.Clamp(d0 / span, 0f, 1f);
        return (from.X + (to.X - from.X) * u, from.Y + (to.Y - from.Y) * u);
    }

    private static bool ProperCross((float X, float Y) a, (float X, float Y) b, (float X, float Y) c, (float X, float Y) d)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var d1 = abx * (c.Y - a.Y) - aby * (c.X - a.X);
        var d2 = abx * (d.Y - a.Y) - aby * (d.X - a.X);
        var cdx = d.X - c.X;
        var cdy = d.Y - c.Y;
        var d3 = cdx * (a.Y - c.Y) - cdy * (a.X - c.X);
        var d4 = cdx * (b.Y - c.Y) - cdy * (b.X - c.X);
        return d1 * d2 < 0f && d3 * d4 < 0f;
    }

    private static List<(float X, float Y)> Outline((float X, float Y) pier0, List<(float X, float Y)> path, (float X, float Y) pier1)
    {
        var outline = new List<(float X, float Y)>(path.Count + 2) { pier0 };
        foreach (var point in path)
            Add(outline, point);
        Add(outline, pier1);
        if (outline.Count > 1 && Near(outline[0], outline[^1]))
            outline.RemoveAt(outline.Count - 1);
        return outline;
    }

    private static void Add(List<(float X, float Y)> outline, (float X, float Y) point)
    {
        if (outline.Count == 0 || !Near(outline[^1], point))
            outline.Add(point);
    }

    private static bool Near((float X, float Y) a, (float X, float Y) b) =>
        MathF.Abs(a.X - b.X) < 0.05f && MathF.Abs(a.Y - b.Y) < 0.05f;

    private static IEnumerable<((float X, float Y) Pier0, (float X, float Y) Pier1)> Spans(
        HalfBlockAltitudes grid,
        float x0,
        float y0,
        float dx,
        float dy,
        float length,
        float level)
    {
        var count = Math.Max(2, (int)MathF.Ceiling(length));
        var height = new float[count + 1];
        var ok = true;
        for (var index = 0; index <= count; index++)
        {
            var t = index / (float)count;
            if (!grid.TrySample(x0 + dx * t, y0 + dy * t, out height[index]))
            {
                ok = false;
                break;
            }
        }

        if (!ok)
            yield break;

        var below = height[0] <= level;
        var opened = below ? 0 : -1;
        for (var index = 0; index < count; index++)
        {
            var nextBelow = height[index + 1] <= level;
            if (!below && nextBelow)
                opened = index;
            if (below && !nextBelow && opened >= 0)
            {
                yield return (Point(x0, y0, dx, dy, count, opened, height, level), Point(x0, y0, dx, dy, count, index, height, level));
                opened = -1;
            }

            below = nextBelow;
        }

        if (below && opened >= 0)
        {
            var start = opened == 0 && height[0] <= level
                ? (x0, y0)
                : Point(x0, y0, dx, dy, count, opened, height, level);
            yield return (start, (x0 + dx, y0 + dy));
        }
    }

    private static (float X, float Y) Point(float x0, float y0, float dx, float dy, int count, int index, float[] height, float level)
    {
        var t0 = index / (float)count;
        var z0 = height[index];
        var z1 = height[index + 1];
        var span = z1 - z0;
        var u = Math.Abs(span) < 0.0001f ? 0f : Math.Clamp((level - z0) / span, 0f, 1f);
        var t = t0 + u / count;
        return (x0 + dx * t, y0 + dy * t);
    }

    private static float LowestOnDam(HalfBlockAltitudes grid, float x0, float y0, float dx, float dy, float length)
    {
        var lowest = float.PositiveInfinity;
        var count = Math.Max(2, (int)MathF.Ceiling(length));
        for (var index = 0; index <= count; index++)
        {
            var t = index / (float)count;
            if (grid.TrySample(x0 + dx * t, y0 + dy * t, out var altitude))
                lowest = MathF.Min(lowest, altitude);
        }

        return lowest;
    }

    /// <summary>False when the outline reaches the sea. Otherwise reports whether any interior sample lies underwater.</summary>
    private static bool ScanInterior(HalfBlockAltitudes grid, List<(float X, float Y)> outline, float level, ref bool sawInside, ref bool submerged)
    {
        var minX = outline[0].X;
        var maxX = outline[0].X;
        var minY = outline[0].Y;
        var maxY = outline[0].Y;
        foreach (var point in outline)
        {
            minX = MathF.Min(minX, point.X);
            maxX = MathF.Max(maxX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxY = MathF.Max(maxY, point.Y);
        }

        var step = grid.Step;
        var row0 = Math.Clamp((int)MathF.Floor(minY / step), 0, grid.Rows - 1);
        var row1 = Math.Clamp((int)MathF.Ceiling(maxY / step), 0, grid.Rows - 1);
        var col0 = Math.Clamp((int)MathF.Floor(minX / step), 0, grid.Columns - 1);
        var col1 = Math.Clamp((int)MathF.Ceiling(maxX / step), 0, grid.Columns - 1);
        var hits = new List<float>();
        for (var row = row0; row <= row1; row++)
        {
            var y = row * (float)step;
            hits.Clear();
            for (var index = 0; index < outline.Count; index++)
            {
                var from = outline[index];
                var to = outline[(index + 1) % outline.Count];
                if ((from.Y > y) == (to.Y > y))
                    continue;
                var t = (y - from.Y) / (to.Y - from.Y);
                hits.Add(from.X + (to.X - from.X) * t);
            }

            hits.Sort();
            for (var index = 0; index + 1 < hits.Count; index += 2)
            {
                var left = Math.Max(col0, (int)MathF.Ceiling(hits[index] / step));
                var right = Math.Min(col1, (int)MathF.Floor(hits[index + 1] / step));
                for (var column = left; column <= right; column++)
                {
                    sawInside = true;
                    var meters = grid.Meters[row * grid.Columns + column];
                    if (meters <= 0f)
                        return false;
                    if (meters < level)
                        submerged = true;
                }
            }
        }

        return true;
    }

    private static float Area(IReadOnlyList<(float X, float Y)> outline)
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

    public static bool Contains((float X, float Y)[] outline, float x, float y)
    {
        var inside = false;
        for (var index = 0; index < outline.Length; index++)
        {
            var from = outline[index];
            var to = outline[(index + 1) % outline.Length];
            if ((from.Y > y) == (to.Y > y))
                continue;
            var cross = from.X + (to.X - from.X) * (y - from.Y) / (to.Y - from.Y);
            if (cross > x)
                inside = !inside;
        }

        return inside;
    }

    private readonly record struct NodeId(bool Horizontal, int Column, int Row);

    private sealed class ContourGraph
    {
        private readonly Dictionary<NodeId, (float X, float Y)> _at = new();
        private readonly Dictionary<NodeId, List<NodeId>> _links = new();

        public int Count => _at.Count;

        public static ContourGraph Build(HalfBlockAltitudes grid, float level)
        {
            var graph = new ContourGraph();
            var step = grid.Step;
            for (var row = 0; row < grid.Rows - 1; row++)
            {
                for (var column = 0; column < grid.Columns - 1; column++)
                {
                    var za = grid.Meters[row * grid.Columns + column];
                    var zb = grid.Meters[row * grid.Columns + column + 1];
                    var zc = grid.Meters[(row + 1) * grid.Columns + column + 1];
                    var zd = grid.Meters[(row + 1) * grid.Columns + column];
                    var highA = za > level;
                    var highB = zb > level;
                    var highC = zc > level;
                    var highD = zd > level;
                    var mask = (highA ? 1 : 0) | (highB ? 2 : 0) | (highC ? 4 : 0) | (highD ? 8 : 0);
                    if (mask is 0 or 15)
                        continue;

                    var x = column * step;
                    var y = row * step;
                    NodeId? top = highA != highB ? graph.Horizontal(column, row, x, y, za, x + step, y, zb, level) : null;
                    NodeId? right = highB != highC ? graph.Vertical(column + 1, row, x + step, y, zb, x + step, y + step, zc, level) : null;
                    NodeId? bottom = highD != highC ? graph.Horizontal(column, row + 1, x, y + step, zd, x + step, y + step, zc, level) : null;
                    NodeId? left = highA != highD ? graph.Vertical(column, row, x, y, za, x, y + step, zd, level) : null;
                    var centerHigh = (za + zb + zc + zd) * 0.25f > level;
                    switch (mask)
                    {
                        case 5:
                            if (centerHigh)
                            {
                                graph.Join(left, bottom);
                                graph.Join(top, right);
                            }
                            else
                            {
                                graph.Join(left, top);
                                graph.Join(right, bottom);
                            }

                            break;
                        case 10:
                            if (centerHigh)
                            {
                                graph.Join(left, top);
                                graph.Join(right, bottom);
                            }
                            else
                            {
                                graph.Join(left, bottom);
                                graph.Join(top, right);
                            }

                            break;
                        default:
                            graph.Join(top, right);
                            graph.Join(top, bottom);
                            graph.Join(top, left);
                            graph.Join(right, bottom);
                            graph.Join(right, left);
                            graph.Join(bottom, left);
                            break;
                    }
                }
            }

            return graph;
        }

        public bool TryNearest(float x, float y, float reach, out NodeId node)
        {
            node = default;
            var best = reach * reach;
            var found = false;
            foreach (var (id, at) in _at)
            {
                var dx = at.X - x;
                var dy = at.Y - y;
                var distance = dx * dx + dy * dy;
                if (distance > best)
                    continue;
                best = distance;
                node = id;
                found = true;
            }

            return found;
        }

        public IEnumerable<List<(float X, float Y)>> Walks(NodeId start, NodeId goal)
        {
            if (!_links.TryGetValue(start, out var firsts))
                yield break;
            foreach (var first in firsts)
            {
                var path = new List<(float X, float Y)>();
                var previous = start;
                var current = first;
                path.Add(_at[start]);
                for (var step = 0; step < 8000; step++)
                {
                    path.Add(_at[current]);
                    if (current == goal)
                    {
                        yield return path;
                        break;
                    }

                    if (!_links.TryGetValue(current, out var nexts))
                        break;
                    var advanced = false;
                    foreach (var next in nexts)
                    {
                        if (next == previous)
                            continue;
                        previous = current;
                        current = next;
                        advanced = true;
                        break;
                    }

                    if (!advanced || current == start)
                        break;
                }
            }
        }

        private NodeId Horizontal(int column, int row, float x0, float y0, float z0, float x1, float y1, float z1, float level)
        {
            var id = new NodeId(true, column, row);
            _at[id] = Place(x0, y0, z0, x1, y1, z1, level);
            return id;
        }

        private NodeId Vertical(int column, int row, float x0, float y0, float z0, float x1, float y1, float z1, float level)
        {
            var id = new NodeId(false, column, row);
            _at[id] = Place(x0, y0, z0, x1, y1, z1, level);
            return id;
        }

        private static (float X, float Y) Place(float x0, float y0, float z0, float x1, float y1, float z1, float level)
        {
            var span = z1 - z0;
            var t = Math.Abs(span) < 0.0001f ? 0f : Math.Clamp((level - z0) / span, 0f, 1f);
            return (x0 + (x1 - x0) * t, y0 + (y1 - y0) * t);
        }

        private void Join(NodeId? from, NodeId? to)
        {
            if (from is not NodeId start || to is not NodeId end || start == end)
                return;
            Link(start, end);
            Link(end, start);
        }

        private void Link(NodeId from, NodeId to)
        {
            if (!_links.TryGetValue(from, out var list))
            {
                list = new List<NodeId>(2);
                _links[from] = list;
            }

            if (!list.Contains(to))
                list.Add(to);
        }
    }
}
