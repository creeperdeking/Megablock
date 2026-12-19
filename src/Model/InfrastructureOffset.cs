namespace Megablock;

/// <summary>A point on a drawn infrastructure stroke, in cell coordinates.</summary>
public readonly record struct OffsetVertex(float X, float Y);

/// <summary>
/// When different kinds share a centerline, their strokes are drawn side by side
/// and come back to that centerline where the sharing ends.
/// </summary>
public static class InfrastructureOffset
{
    public static List<OffsetVertex> Stroke(
        InfrastructureLink link,
        IReadOnlyList<InfrastructureLink> all,
        float pitchCells,
        float returnCells) => Stroke(Prepare(link, all), pitchCells, returnCells);

    // Sharing and continuation depend on the network. Only the pitch and return
    // distance need to be reapplied when the camera changes scale.
    internal sealed record Layout(InfrastructureLink Link, double Length,
        IReadOnlyList<Piece> Pieces, float StartLane, float EndLane);

    // Sweep each common centerline in projection order. Each active link
    // overlaps the current interval. Disjoint stretches never compare.
    internal static List<Layout> PrepareAll(IReadOnlyList<InfrastructureLink> links)
    {
        var lines = new Dictionary<(int, int, long), List<int>>();
        var neighbors = new List<InfrastructureLink>?[links.Count];
        var ends = new Dictionary<(int, int, InfrastructureKind), List<int>>();
        void Endpoint(int i, int x, int y)
        {
            var key = (x, y, links[i].Kind);
            if (!ends.TryGetValue(key, out var list)) ends[key] = list = [];
            list.Add(i);
        }
        for (int i = 0; i < links.Count; i++)
        {
            var r = links[i];
            int dx = r.X1 - r.X0, dy = r.Y1 - r.Y0;
            int a = Math.Abs(dx), b = Math.Abs(dy);
            while (b != 0) (a, b) = (b, a % b);
            if (a == 0) continue;
            if (dx < 0 || (dx == 0 && dy < 0)) a = -a;
            dx /= a;
            dy /= a;
            var key = (dx, dy, Cross(dx, dy, r.X0, r.Y0));
            if (!lines.TryGetValue(key, out var list)) lines[key] = list = [];
            list.Add(i);
        }

        var active = new List<int>();
        foreach (var ((dx, _, _), indices) in lines)
        {
            if (indices.Count < 2 || indices.TrueForAll(i => links[i].Kind == links[indices[0]].Kind)) continue;
            int Start(InfrastructureLink r) => dx == 0 ? Math.Min(r.Y0, r.Y1) : Math.Min(r.X0, r.X1);
            int End(InfrastructureLink r) => dx == 0 ? Math.Max(r.Y0, r.Y1) : Math.Max(r.X0, r.X1);
            indices.Sort((i, j) => Start(links[i]).CompareTo(Start(links[j])));
            active.Clear();
            foreach (int i in indices)
            {
                var r = links[i];
                for (int k = active.Count - 1; k >= 0; k--)
                {
                    int j = active[k];
                    if (End(links[j]) <= Start(r)) active.RemoveAt(k);
                    else if (links[j].Kind != r.Kind)
                    {
                        (neighbors[i] ??= []).Add(links[j]);
                        (neighbors[j] ??= []).Add(r);
                    }
                }
                active.Add(i);
            }
        }

        var layouts = new List<Layout>(links.Count);
        for (int i = 0; i < links.Count; i++)
        {
            var r = links[i];
            double dx = r.X1 - r.X0, dy = r.Y1 - r.Y0;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (neighbors[i] is { } shared)
            {
                layouts.Add(new(r, length, Pieces(r, shared, length), 0, 0));
                Endpoint(i, r.X0, r.Y0);
                Endpoint(i, r.X1, r.Y1);
            }
            else layouts.Add(new(r, length, length == 0 ? [] : [new Piece(0, (float)length, 0)], 0, 0));
        }

        // Reuse the adjacent layout's already computed lane at a straight join.
        for (int i = 0; i < links.Count; i++)
        {
            if (neighbors[i] == null) continue;
            var r = links[i];
            var layout = layouts[i];
            float Lane(int x, int y, int ax, int ay, float lane)
            {
                foreach (int j in ends[(x, y, r.Kind)])
                {
                    if (i == j) continue;
                    var other = links[j];
                    bool start = other.X0 == x && other.Y0 == y;
                    int bx = (start ? other.X1 : other.X0) - x, by = (start ? other.Y1 : other.Y0) - y;
                    if (Cross(ax, ay, bx, by) != 0 || Dot(ax, ay, bx, by) >= 0) continue;
                    var pieces = layouts[j].Pieces;
                    return lane == (start ? pieces[0] : pieces[^1]).Lane ? lane : 0;
                }
                return 0;
            }
            layouts[i] = layout with
            {
                StartLane = Lane(r.X0, r.Y0, r.X1-r.X0, r.Y1-r.Y0, layout.Pieces[0].Lane),
                EndLane = Lane(r.X1, r.Y1, r.X0-r.X1, r.Y0-r.Y1, layout.Pieces[^1].Lane)
            };
        }
        return layouts;
    }

    internal static Layout Prepare(InfrastructureLink link, IReadOnlyList<InfrastructureLink> all)
    {
        var dx = link.X1 - link.X0;
        var dy = link.Y1 - link.Y0;
        var length = Math.Sqrt(dx * (double)dx + dy * (double)dy);
        if (length < 1e-6)
            return new(link, length, [], 0, 0);

        var pieces = Pieces(link, all, length);
        var startLane = NodeLane(link, all, pieces[0].Lane, atStart: true);
        var endLane = NodeLane(link, all, pieces[^1].Lane, atStart: false);
        return new(link, length, pieces, startLane, endLane);
    }

    internal static List<OffsetVertex> Stroke(Layout layout, float pitchCells, float returnCells,
        List<OffsetVertex>? screenOffsets = null)
    {
        var (link, length, pieces, startLane, endLane) = layout;
        if (pieces.Count == 0)
            return [];
        var dx = link.X1 - link.X0;
        var dy = link.Y1 - link.Y0;
        var keys = new List<(float D, float Lane)> { (0f, startLane) };
        var lane = startLane;
        foreach (var piece in pieces)
        {
            if (Math.Abs(piece.Lane - lane) < 1e-3f)
                continue;
            var ramp = (float)Math.Min(Math.Max(returnCells, 0), (piece.To - piece.From) * 0.5);
            keys.Add((piece.From, lane));
            keys.Add((piece.From + ramp, piece.Lane));
            lane = piece.Lane;
        }

        if (Math.Abs(endLane - lane) >= 1e-3f)
        {
            var ramp = (float)Math.Min(Math.Max(returnCells, 0), length * 0.5);
            keys.Add(((float)length - ramp, lane));
            keys.Add(((float)length, endLane));
        }
        else
        {
            keys.Add(((float)length, lane));
        }

        keys.Sort((left, right) => left.D.CompareTo(right.D));
        var ux = dx / length;
        var uy = dy / length;
        var px = -uy;
        var py = ux;
        if (dy < 0 || (dy == 0 && dx < 0))
        {
            px = -px;
            py = -py;
        }

        var drawn = new List<OffsetVertex>();
        void Add(double distance, float atLane)
        {
            var x = link.X0 + ux * distance;
            var y = link.Y0 + uy * distance;
            var shift = new OffsetVertex((float)(px * atLane * pitchCells), (float)(py * atLane * pitchCells));
            if (screenOffsets == null)
            {
                x += shift.X;
                y += shift.Y;
            }
            if (drawn.Count > 0)
            {
                var last = drawn[^1];
                if (Math.Abs(last.X - x) < 1e-3 && Math.Abs(last.Y - y) < 1e-3)
                    return;
            }

            screenOffsets?.Add(shift);
            drawn.Add(new OffsetVertex((float)x, (float)y));
        }

        Add(keys[0].D, keys[0].Lane);
        for (var index = 1; index < keys.Count; index++)
        {
            var from = keys[index - 1];
            var to = keys[index];
            var span = to.D - from.D;
            if (span < 1e-3f)
            {
                Add(to.D, to.Lane);
                continue;
            }

            if (Math.Abs(from.Lane - to.Lane) < 1e-3f)
            {
                Add(to.D, to.Lane);
                continue;
            }

            const int steps = 4;
            for (var step = 1; step <= steps; step++)
            {
                var u = step / (float)steps;
                var eased = u * u * (3f - 2f * u);
                Add(from.D + span * u, from.Lane + (to.Lane - from.Lane) * eased);
            }
        }

        return drawn;
    }

    internal readonly record struct Piece(float From, float To, float Lane);

    private static List<Piece> Pieces(InfrastructureLink link, IReadOnlyList<InfrastructureLink> all, double length)
    {
        // Count kinds, not segments. A single long road can share its
        // centerline with hundreds of short links of another kind.
        var events = new List<(float At, InfrastructureKind Kind, int Delta)>();
        foreach (var other in all)
        {
            if (!TryOverlap(link, other, length, out var from, out var to)) continue;
            events.Add(((float)from, other.Kind, 1));
            events.Add(((float)to, other.Kind, -1));
        }
        events.Sort((a, b) => a.At.CompareTo(b.At));
        var pieces = new List<Piece>();
        var active = new Dictionary<InfrastructureKind, int>();
        float start = 0, lane = 0;
        foreach (var (at, kind, delta) in events)
        {
            if (at - start >= .01f) pieces.Add(new(start, at, lane));
            int count = active.GetValueOrDefault(kind);
            active[kind] = count + delta;
            if (count == 0 || count + delta == 0)
                lane += delta * (kind < link.Kind ? .5f : -.5f);
            start = at;
        }
        if (length - start >= .01) pieces.Add(new(start, (float)length, lane));
        return pieces;
    }

    private static float NodeLane(InfrastructureLink link, IReadOnlyList<InfrastructureLink> all, float interior, bool atStart)
    {
        if (ContinuationLane(link, all, atStart) is float other && Math.Abs(other - interior) < 1e-3f)
            return interior;
        return 0f;
    }

    private static float? ContinuationLane(InfrastructureLink link, IReadOnlyList<InfrastructureLink> all, bool atStart)
    {
        var dx = (long)link.X1 - link.X0;
        var dy = (long)link.Y1 - link.Y0;
        var nodeX = atStart ? link.X0 : link.X1;
        var nodeY = atStart ? link.Y0 : link.Y1;
        foreach (var other in all)
        {
            if (other.Kind != link.Kind || other.Equals(link))
                continue;
            long awayX;
            long awayY;
            var touchesStart = other.X0 == nodeX && other.Y0 == nodeY;
            var touchesEnd = other.X1 == nodeX && other.Y1 == nodeY;
            if (touchesStart)
            {
                awayX = other.X1 - nodeX;
                awayY = other.Y1 - nodeY;
            }
            else if (touchesEnd)
            {
                awayX = other.X0 - nodeX;
                awayY = other.Y0 - nodeY;
            }
            else
            {
                continue;
            }

            if (Cross(dx, dy, awayX, awayY) != 0)
                continue;
            var dot = Dot(dx, dy, awayX, awayY);
            if (atStart ? dot >= 0 : dot <= 0)
                continue;

            var length = Math.Sqrt((other.X1 - other.X0) * (double)(other.X1 - other.X0) + (other.Y1 - other.Y0) * (double)(other.Y1 - other.Y0));
            var pieces = Pieces(other, all, length);
            return touchesStart ? pieces[0].Lane : pieces[^1].Lane;
        }

        return null;
    }

    private static bool TryOverlap(InfrastructureLink link, InfrastructureLink other, double length, out double from, out double to)
    {
        from = 0;
        to = 0;
        if (other.Kind == link.Kind || other.Equals(link) || length < 1e-6 || !SameLine(link, other))
            return false;

        var dx = link.X1 - link.X0;
        var dy = link.Y1 - link.Y0;
        double Project(int x, int y) => ((x - link.X0) * (double)dx + (y - link.Y0) * (double)dy) / length;
        var start = Project(other.X0, other.Y0);
        var end = Project(other.X1, other.Y1);
        from = Math.Max(0, Math.Min(start, end));
        to = Math.Min(length, Math.Max(start, end));
        return to - from > 0.01;
    }

    private static bool SameLine(InfrastructureLink link, InfrastructureLink other)
    {
        long dx = link.X1 - link.X0;
        long dy = link.Y1 - link.Y0;
        long ox = other.X1 - other.X0;
        long oy = other.Y1 - other.Y0;
        if (Cross(dx, dy, ox, oy) != 0)
            return false;
        return Cross(dx, dy, other.X0 - link.X0, other.Y0 - link.Y0) == 0;
    }

    private static long Cross(long ax, long ay, long bx, long by) => ax * by - ay * bx;

    private static long Dot(long ax, long ay, long bx, long by) => ax * bx + ay * by;
}
