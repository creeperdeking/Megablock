namespace Megablock;

/// <summary>A hydro powerplant. The square is half a block, aligned to the half-block grid.</summary>
public readonly record struct HydroPlant(int X, int Y, float PowerWatts)
{
    public int Size => EditorConstants.InfrastructureCells;
    public int CenterX => X + Size / 2;
    public int CenterY => Y + Size / 2;

    public bool Contains(float x, float y) =>
        x >= X && y >= Y && x < X + Size && y < Y + Size;
}

/// <summary>One vertex of a conduit. Chain separates pieces of the same plant after a cut.</summary>
public readonly record struct HydroVertex(int PlantX, int PlantY, float X, float Y, int Chain = 0);

public readonly record struct HydroReport(float PowerMegawatts, float? DifferenceMeters, float? FlowCubicMetersPerSecond, string? Note = null);

/// <summary>
/// Power from a head of water. The intake is two thirds of the way up the dam,
/// and the head is that altitude minus the altitude of the plant.
/// The plant turns 90% of the falling water into electricity, so the flow
/// that delivers a set power is P / (η ρ g H).
/// </summary>
public static class HydroPower
{
    public const float Density = 1000f;
    public const float Gravity = 9.81f;
    public const float Efficiency = 0.9f;

    public static float IntakeAltitude(float crestMeters, float heightMeters) =>
        crestMeters - heightMeters / 3f;

    public static float Flow(float powerWatts, float headMeters)
    {
        if (powerWatts <= 0f || headMeters <= 0f)
            return 0f;
        return powerWatts / (Efficiency * Density * Gravity * headMeters);
    }

    public static bool TryDifference(
        HalfBlockAltitudes grid,
        float plantX,
        float plantY,
        InfrastructureStroke dam,
        float? storedHeight,
        out float difference)
    {
        difference = 0f;
        if (!grid.TrySample(plantX, plantY, out var plantAltitude))
            return false;
        if (!grid.TrySample(dam.X0, dam.Y0, out var start) || !grid.TrySample(dam.X1, dam.Y1, out var end))
            return false;
        var crest = MathF.Min(start, end);
        var height = storedHeight ?? MathF.Max(0f, crest - Lowest(grid, dam));
        difference = IntakeAltitude(crest, height) - plantAltitude;
        return true;
    }

    private static float Lowest(HalfBlockAltitudes grid, InfrastructureStroke dam)
    {
        var dx = dam.X1 - dam.X0;
        var dy = dam.Y1 - dam.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var lowest = float.MaxValue;
        var steps = Math.Max(1, (int)MathF.Ceiling(length));
        for (var step = 0; step <= steps; step++)
        {
            var t = step / (float)steps;
            if (!grid.TrySample(dam.X0 + dx * t, dam.Y0 + dy * t, out var meters))
                continue;
            lowest = MathF.Min(lowest, meters);
        }

        return lowest == float.MaxValue ? 0f : lowest;
    }
}

/// <summary>The conduit leaves a corner of the plant and has to meet a dam.</summary>
public static class HydroRoute
{
    public static bool TryFirstSpan(int plantX, int plantY, int targetX, int targetY, out InfrastructureSpan span)
    {
        span = default;
        var step = EditorConstants.InfrastructureCells;
        (int X, int Y)[] corners =
        [
            (plantX, plantY),
            (plantX + step, plantY),
            (plantX, plantY + step),
            (plantX + step, plantY + step),
        ];
        var ordered = corners
            .Where(corner => corner.X != targetX || corner.Y != targetY)
            .OrderBy(corner => Math.Abs(corner.X - targetX) + Math.Abs(corner.Y - targetY))
            .ToArray();
        foreach (var start in ordered)
        {
            var projected = RoadStroke.Project(start.X / step, start.Y / step, targetX / step, targetY / step);
            var endX = projected.X * step;
            var endY = projected.Y * step;
            if (endX == start.X && endY == start.Y)
                continue;
            span = new InfrastructureSpan(InfrastructureKind.Conduit, start.X, start.Y, endX, endY);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Cuts the polyline at the first place it meets a dam. The last point is on that dam.
    /// </summary>
    public static bool TryClip(IReadOnlyList<InfrastructureSpan> spans, IReadOnlyList<InfrastructureStroke> dams, out List<(float X, float Y)> points)
    {
        points = [];
        if (spans.Count == 0 || dams.Count == 0)
            return false;
        points.Add((spans[0].X0, spans[0].Y0));
        foreach (var span in spans)
        {
            if (TryMeet(span.X0, span.Y0, span.X1, span.Y1, dams, out var x, out var y))
            {
                points.Add((x, y));
                return true;
            }

            points.Add((span.X1, span.Y1));
        }

        points.Clear();
        return false;
    }

    private static bool TryMeet(float x0, float y0, float x1, float y1, IReadOnlyList<InfrastructureStroke> dams, out float x, out float y)
    {
        x = 0f;
        y = 0f;
        var best = float.MaxValue;
        foreach (var dam in dams)
        {
            if (TryCross(x0, y0, x1, y1, dam.X0, dam.Y0, dam.X1, dam.Y1, out var crossX, out var crossY, out var t) && t < best)
            {
                best = t;
                x = crossX;
                y = crossY;
            }

            if (Closest(x1, y1, dam.X0, dam.Y0, dam.X1, dam.Y1, out var nearX, out var nearY) <= 1.5f && 1f < best)
            {
                best = 1f;
                x = nearX;
                y = nearY;
            }
        }

        return best <= 1f;
    }

    private static bool TryCross(
        float ax, float ay, float bx, float by,
        float cx, float cy, float dx, float dy,
        out float x, out float y, out float t)
    {
        x = 0f;
        y = 0f;
        t = 0f;
        var rx = bx - ax;
        var ry = by - ay;
        var sx = dx - cx;
        var sy = dy - cy;
        var denom = rx * sy - ry * sx;
        if (MathF.Abs(denom) < 1e-4f)
            return false;
        var qpx = cx - ax;
        var qpy = cy - ay;
        t = (qpx * sy - qpy * sx) / denom;
        var u = (qpx * ry - qpy * rx) / denom;
        if (t < 1e-4f || t > 1f + 1e-4f || u < -1e-4f || u > 1f + 1e-4f)
            return false;
        t = Math.Clamp(t, 0f, 1f);
        x = ax + rx * t;
        y = ay + ry * t;
        return true;
    }

    private static float Closest(float px, float py, float x0, float y0, float x1, float y1, out float x, out float y)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = dx * dx + dy * dy;
        var t = length <= 1e-6f ? 0f : Math.Clamp(((px - x0) * dx + (py - y0) * dy) / length, 0f, 1f);
        x = x0 + dx * t;
        y = y0 + dy * t;
        var ox = x - px;
        var oy = y - py;
        return MathF.Sqrt(ox * ox + oy * oy);
    }
}

/// <summary>Area delete for hydro plants and their conduits. A cut conduit may be left in pieces.</summary>
public static class HydroCut
{
    public static HydroVertex[][] Chains(IReadOnlyList<HydroVertex> vertices)
    {
        var order = new List<(int PlantX, int PlantY, int Chain)>();
        var map = new Dictionary<(int PlantX, int PlantY, int Chain), List<HydroVertex>>();
        foreach (var vertex in vertices)
        {
            var key = (vertex.PlantX, vertex.PlantY, vertex.Chain);
            if (!map.TryGetValue(key, out var chain))
            {
                chain = [];
                map[key] = chain;
                order.Add(key);
            }

            chain.Add(vertex);
        }

        return order.Select(key => map[key].ToArray()).ToArray();
    }

    public static bool HitsPlant(HydroPlant plant, int x0, int y0, int x1, int y1)
    {
        var left = Math.Min(x0, x1);
        var right = Math.Max(x0, x1);
        var top = Math.Min(y0, y1);
        var bottom = Math.Max(y0, y1);
        var size = plant.Size;
        return plant.X < right && plant.X + size > left && plant.Y < bottom && plant.Y + size > top;
    }

    public static bool CutRectangle(List<HydroPlant> plants, List<HydroVertex> conduits, int x0, int y0, int x1, int y1)
    {
        var left = Math.Min(x0, x1);
        var right = Math.Max(x0, x1);
        var top = Math.Min(y0, y1);
        var bottom = Math.Max(y0, y1);
        if (left == right || top == bottom)
            return false;

        var changed = false;
        for (var index = plants.Count - 1; index >= 0; index--)
        {
            if (!HitsPlant(plants[index], left, top, right, bottom))
                continue;
            plants.RemoveAt(index);
            changed = true;
        }

        var rebuilt = new List<HydroVertex>();
        var seen = new HashSet<(int X, int Y)>();
        foreach (var chain in Chains(conduits))
        {
            if (chain.Length == 0)
                continue;
            var plant = (X: chain[0].PlantX, Y: chain[0].PlantY);
            if (!seen.Add(plant))
                continue;
            var original = new List<HydroVertex[]>();
            foreach (var candidate in Chains(conduits))
            {
                if (candidate.Length > 0 && candidate[0].PlantX == plant.X && candidate[0].PlantY == plant.Y)
                    original.Add(candidate);
            }

            var pieces = new List<List<(float X, float Y)>>();
            var same = true;
            foreach (var candidate in original)
            {
                var points = new List<(float X, float Y)>(candidate.Length);
                foreach (var vertex in candidate)
                    points.Add((vertex.X, vertex.Y));
                var clipped = Clip(points, left, top, right, bottom);
                if (clipped.Count != 1 || !SamePolyline(clipped[0], points))
                    same = false;
                pieces.AddRange(clipped);
            }

            if (same)
            {
                foreach (var candidate in original)
                    rebuilt.AddRange(candidate);
                continue;
            }

            changed = true;
            for (var piece = 0; piece < pieces.Count; piece++)
            {
                if (pieces[piece].Count < 2)
                    continue;
                foreach (var point in pieces[piece])
                    rebuilt.Add(new HydroVertex(plant.X, plant.Y, point.X, point.Y, piece));
            }
        }

        if (!changed)
            return false;
        conduits.Clear();
        conduits.AddRange(rebuilt);
        return true;
    }

    public static bool CutRun(List<HydroVertex> conduits, int x, int y)
    {
        var chains = Chains(conduits);
        var runs = new List<HashSet<(int Chain, int Segment)>>();
        for (var chain = 0; chain < chains.Length; chain++)
        {
            for (var segment = 0; segment < chains[chain].Length - 1; segment++)
            {
                if (!OnSegment(x, y, chains[chain][segment], chains[chain][segment + 1]))
                    continue;
                var run = StraightRun(chains, chain, segment);
                if (runs.Exists(existing => existing.SetEquals(run)))
                    continue;
                runs.Add(run);
            }
        }

        if (runs.Count != 1)
            return false;

        var drop = runs[0];
        var rebuilt = new List<HydroVertex>();
        for (var chain = 0; chain < chains.Length; chain++)
        {
            var removed = new bool[Math.Max(0, chains[chain].Length - 1)];
            var any = false;
            for (var segment = 0; segment < removed.Length; segment++)
            {
                removed[segment] = drop.Contains((chain, segment));
                any |= removed[segment];
            }

            if (!any)
            {
                rebuilt.AddRange(chains[chain]);
                continue;
            }

            var piece = new List<HydroVertex>();
            var nextChain = chain;
            void Flush()
            {
                if (piece.Count >= 2)
                {
                    foreach (var vertex in piece)
                        rebuilt.Add(vertex with { Chain = nextChain });
                    nextChain += chains.Length;
                }

                piece = [];
            }

            for (var segment = 0; segment < removed.Length; segment++)
            {
                if (removed[segment])
                {
                    Flush();
                    continue;
                }

                if (piece.Count == 0)
                    piece.Add(chains[chain][segment]);
                piece.Add(chains[chain][segment + 1]);
            }

            Flush();
        }

        conduits.Clear();
        conduits.AddRange(rebuilt);
        return true;
    }

    private static HashSet<(int Chain, int Segment)> StraightRun(HydroVertex[][] chains, int chain, int segment)
    {
        var run = new HashSet<(int Chain, int Segment)> { (chain, segment) };
        var cursor = segment;
        while (cursor + 1 < chains[chain].Length - 1
            && Colinear(chains[chain][cursor], chains[chain][cursor + 1], chains[chain][cursor + 2]))
        {
            cursor++;
            run.Add((chain, cursor));
        }

        cursor = segment;
        while (cursor > 0 && Colinear(chains[chain][cursor - 1], chains[chain][cursor], chains[chain][cursor + 1]))
        {
            cursor--;
            run.Add((chain, cursor));
        }

        return run;
    }

    private static bool Colinear(HydroVertex a, HydroVertex b, HydroVertex c)
    {
        var ax = b.X - a.X;
        var ay = b.Y - a.Y;
        var bx = c.X - b.X;
        var by = c.Y - b.Y;
        if (MathF.Abs(ax * by - ay * bx) > 0.05f)
            return false;
        return ax * bx + ay * by > 0f;
    }

    private static bool OnSegment(float x, float y, HydroVertex a, HydroVertex b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var px = x - a.X;
        var py = y - a.Y;
        var span = MathF.Sqrt(dx * dx + dy * dy);
        if (span < 1e-4f)
            return false;
        if (MathF.Abs(dx * py - dy * px) > 0.05f * span)
            return false;
        var dot = px * dx + py * dy;
        if (dot < -0.05f)
            return false;
        return dot <= dx * dx + dy * dy + 0.05f;
    }

    private static List<List<(float X, float Y)>> Clip(List<(float X, float Y)> points, int left, int top, int right, int bottom)
    {
        var runs = new List<List<(float X, float Y)>>();
        List<(float X, float Y)>? current = null;
        for (var index = 0; index < points.Count - 1; index++)
        {
            var from = points[index];
            var to = points[index + 1];
            var pieces = Outside(from.X, from.Y, to.X, to.Y, left, top, right, bottom);
            if (pieces.Count == 0)
            {
                current = null;
                continue;
            }

            foreach (var piece in pieces)
            {
                if (MathF.Abs(piece.X1 - piece.X0) < 0.05f && MathF.Abs(piece.Y1 - piece.Y0) < 0.05f)
                    continue;
                var start = (piece.X0, piece.Y0);
                var end = (piece.X1, piece.Y1);
                if (current != null && Near(current[^1], start))
                    current.Add(end);
                else
                {
                    current = [start, end];
                    runs.Add(current);
                }

                if (!Near(end, to))
                    current = null;
            }
        }

        return runs;
    }

    private static List<(float X0, float Y0, float X1, float Y1)> Outside(float x0, float y0, float x1, float y1, int left, int top, int right, int bottom)
    {
        var kept = new List<(float X0, float Y0, float X1, float Y1)>(2);
        var dx = (double)x1 - x0;
        var dy = (double)y1 - y0;
        var enter = 0d;
        var exit = 1d;
        if (!ClipAxis(x0, dx, left, right, ref enter, ref exit) || !ClipAxis(y0, dy, top, bottom, ref enter, ref exit))
        {
            kept.Add((x0, y0, x1, y1));
            return kept;
        }

        enter = Math.Clamp(enter, 0d, 1d);
        exit = Math.Clamp(exit, 0d, 1d);
        if (exit - enter <= 1e-9)
        {
            kept.Add((x0, y0, x1, y1));
            return kept;
        }

        if (enter > 1e-9)
            kept.Add(Piece(x0, y0, x1, y1, 0d, enter));
        if (exit < 1d - 1e-9)
            kept.Add(Piece(x0, y0, x1, y1, exit, 1d));
        return kept;
    }

    private static (float X0, float Y0, float X1, float Y1) Piece(float x0, float y0, float x1, float y1, double from, double to) =>
        ((float)(x0 + (x1 - x0) * from), (float)(y0 + (y1 - y0) * from), (float)(x0 + (x1 - x0) * to), (float)(y0 + (y1 - y0) * to));

    private static bool ClipAxis(double start, double delta, int min, int max, ref double enter, ref double exit)
    {
        if (Math.Abs(delta) <= 1e-12)
            return start > min && start < max;
        var low = (min - start) / delta;
        var high = (max - start) / delta;
        if (low > high)
            (low, high) = (high, low);
        enter = Math.Max(enter, low);
        exit = Math.Min(exit, high);
        return enter <= exit;
    }

    private static bool SamePolyline(List<(float X, float Y)> piece, List<(float X, float Y)> points)
    {
        if (piece.Count != points.Count)
            return false;
        for (var index = 0; index < piece.Count; index++)
        {
            if (!Near(piece[index], points[index]))
                return false;
        }

        return true;
    }

    private static bool Near((float X, float Y) a, (float X, float Y) b) =>
        MathF.Abs(a.X - b.X) < 0.001f && MathF.Abs(a.Y - b.Y) < 0.001f;
}
