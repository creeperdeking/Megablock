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
        for (var drop = FreeboardMeters; ; drop += DropMeters)
        {
            var level = crest - drop;
            if (level <= thalweg || level <= 0f)
                break;
            var lakes = AtLevel(grid, dam.X0, dam.Y0, dx, dy, length, level).ToArray();
            var area = 0f;
            foreach (var lake in lakes)
                area += MathF.Abs(Area(lake)) * SimConstants.CellSizeMeters * SimConstants.CellSizeMeters;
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

            foreach (var path in graph.Walks(start, goal))
            {
                var outline = Outline(pier0, path, pier1);
                ClearDamCrossings(outline);
                outline = HoldAgainstDam(grid, outline);
                Uncross(outline);
                if (outline.Count < 3 || MathF.Abs(Area(outline)) < grid.Step * grid.Step * 0.25f)
                    continue;
                if (!Bowl(grid, outline, level))
                    continue;
                lakes.Add(outline.ToArray());
            }
        }

        return lakes;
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
