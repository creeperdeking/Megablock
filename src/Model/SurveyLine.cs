namespace Megablock;

/// <summary>
/// A straight or diagonal line from one road centerline to another.
/// It splits the zoneable area so each side can take its own zone.
/// </summary>
public readonly record struct SurveyLine(float X0, float Y0, float X1, float Y1)
{
    public SurveyLine Ordered()
    {
        if (X0 < X1 - 1e-4f || (MathF.Abs(X0 - X1) <= 1e-4f && Y0 <= Y1))
            return this;
        return this with { X0 = X1, Y0 = Y1, X1 = X0, Y1 = Y0 };
    }

    public (int X0, int Y0, int X1, int Y1) Key
    {
        get
        {
            var ordered = Ordered();
            return (Half(ordered.X0), Half(ordered.Y0), Half(ordered.X1), Half(ordered.Y1));
        }
    }

    private static int Half(float value) => (int)MathF.Round(value * 2f);
}

public static class SurveyGeometry
{
    public static bool OnRoad(IReadOnlyList<RoadLine> roads, float x, float y)
    {
        foreach (var road in roads)
        {
            if (RoadGeometry.OnCenterline(road, x, y))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Breaks a surveyor line where a road centerline crosses it, and joins pieces that meet away from a road.
    /// </summary>
    public static List<SurveyLine> SplitByRoads(IReadOnlyList<SurveyLine> lines, IReadOnlyList<RoadLine> roads, int width, int height, MirrorMode mode)
    {
        var pieces = new List<SurveyLine>();
        foreach (var line in lines)
        {
            foreach (var piece in Cut(line, roads))
                pieces.Add(piece);
        }

        var merged = true;
        while (merged)
        {
            merged = false;
            for (var i = 0; i < pieces.Count && !merged; i++)
            {
                for (var j = i + 1; j < pieces.Count; j++)
                {
                    if (!TryJoin(pieces[i], pieces[j], roads, pieces, out var joined))
                        continue;
                    pieces[i] = joined;
                    pieces.RemoveAt(j);
                    merged = true;
                    break;
                }
            }
        }

        var zones = ZoneGeometry.Build(width, height, roads);
        var kept = new List<SurveyLine>();
        var seen = new HashSet<(int, int, int, int)>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (!Anchored(pieces, roads, zones, i, piece.X0, piece.Y0, width, height, mode)
                || !Anchored(pieces, roads, zones, i, piece.X1, piece.Y1, width, height, mode))
                continue;
            if (seen.Add(piece.Key))
                kept.Add(piece);
        }

        return kept;
    }

    public static bool OnSurvey(IReadOnlyList<SurveyLine> lines, float x, float y)
    {
        foreach (var line in lines)
        {
            if (OnLine(line, x, y))
                return true;
        }

        return false;
    }

    public static bool OnAnchor(IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, float x, float y) =>
        OnRoad(roads, x, y) || OnSurvey(lines, x, y);

    /// <summary>
    /// A cell corner on the cross that separates the four quadrants, or, in eight-way mode, on a diagonal wedge border.
    /// </summary>
    public static bool OnSectorBorder(float x, float y, int width, int height, MirrorMode mode)
    {
        if (width != height || width < 2)
            return false;
        var mid = width / 2f;
        if (MathF.Abs(x - mid) <= 0.02f || MathF.Abs(y - mid) <= 0.02f)
            return true;
        return mode == MirrorMode.Eight && MathF.Abs(MathF.Abs(x - mid) - MathF.Abs(y - mid)) <= 0.02f;
    }

    public static bool OnLanding(IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, float x, float y, int width, int height, MirrorMode mode) =>
        OnAnchor(roads, lines, x, y) || OnSectorBorder(x, y, width, height, mode);

    /// <summary>
    /// The stretch of this line between the intersections on either side of the point.
    /// A road centerline or another surveyor line splits it. The line's own ends count.
    /// </summary>
    public static SurveyLine SectionAt(SurveyLine line, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> surveys, float x, float y)
    {
        var ordered = line.Ordered();
        var length = Length(ordered);
        if (length < 1e-4f)
            return ordered;
        var click = Math.Clamp(Parameter(ordered, x, y), 0f, 1f);
        var cuts = new List<float> { 0f, 1f };
        foreach (var road in roads)
            Consider(ordered, road.X0, road.Y0, road.X1, road.Y1, length, cuts);
        foreach (var other in surveys)
        {
            if (other.Key == ordered.Key)
                continue;
            Consider(ordered, other.X0, other.Y0, other.X1, other.Y1, length, cuts);
            NoteEndpoint(ordered, other.X0, other.Y0, length, cuts);
            NoteEndpoint(ordered, other.X1, other.Y1, length, cuts);
        }

        cuts.Sort();
        var unique = new List<float> { 0f };
        foreach (var cut in cuts)
        {
            if (cut <= 0f || cut >= 1f || cut - unique[^1] < 0.002f)
                continue;
            unique.Add(cut);
        }

        unique.Add(1f);
        var left = 0f;
        var right = 1f;
        for (var i = 0; i < unique.Count - 1; i++)
        {
            if (click < unique[i] - 0.002f || click > unique[i + 1] + 0.002f)
                continue;
            if (MathF.Abs(click - unique[i + 1]) <= 0.002f && i + 2 < unique.Count)
                continue;
            left = unique[i];
            right = unique[i + 1];
            break;
        }

        return new SurveyLine(AtT(ordered, left).X, AtT(ordered, left).Y, AtT(ordered, right).X, AtT(ordered, right).Y).Ordered();
    }

    /// <summary>True when the stretch lies on this surveyor line.</summary>
    public static bool LiesOn(SurveyLine host, SurveyLine section)
    {
        host = host.Ordered();
        section = section.Ordered();
        if (!SameLine(host, section))
            return false;
        var hostStart = Along(host, atStart: true);
        var hostEnd = Along(host, atStart: false);
        var sectionStart = Along(section, atStart: true);
        var sectionEnd = Along(section, atStart: false);
        return sectionStart >= hostStart - 0.02f && sectionEnd <= hostEnd + 0.02f && sectionEnd > sectionStart + 0.02f;
    }

    /// <summary>This line with one stretch taken out.</summary>
    public static SurveyLine[] Without(SurveyLine host, SurveyLine section)
    {
        host = host.Ordered();
        if (!LiesOn(host, section))
            return new[] { host };
        var hostStart = Along(host, atStart: true);
        var hostEnd = Along(host, atStart: false);
        var sectionStart = MathF.Max(Along(section, atStart: true), hostStart);
        var sectionEnd = MathF.Min(Along(section, atStart: false), hostEnd);
        var parts = new List<SurveyLine>();
        if (sectionStart > hostStart + 0.02f)
            parts.Add(FromSpan(host, hostStart, sectionStart));
        if (hostEnd > sectionEnd + 0.02f)
            parts.Add(FromSpan(host, sectionEnd, hostEnd));
        return parts.ToArray();
    }

    public static bool OnZoneBoundary(ZoneLayout layout, float x, float y)
    {
        const float tolerance = 0.1f;
        foreach (var face in layout.Faces)
        {
            if (OnRing(face.Outer, x, y, tolerance))
                return true;
            foreach (var hole in face.Holes)
            {
                if (OnRing(hole, x, y, tolerance))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Stops a stroke at the first cell corner on a road or surveyor line that does not contain the origin.
    /// </summary>
    public static bool TryClipToNextAnchor(int originX, int originY, int endX, int endY, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, out int clipX, out int clipY)
    {
        clipX = originX;
        clipY = originY;
        var steps = Math.Max(Math.Abs(endX - originX), Math.Abs(endY - originY));
        if (steps == 0)
            return false;

        var stepX = Math.Sign(endX - originX);
        var stepY = Math.Sign(endY - originY);
        for (var k = 1; k <= steps; k++)
        {
            var x = originX + stepX * k;
            var y = originY + stepY * k;
            if (!OnForeignAnchor(roads, lines, originX, originY, x, y))
                continue;
            clipX = x;
            clipY = y;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Stops a stroke at the first cell corner that lies on a road other than the roads under the origin.
    /// </summary>
    public static bool TryClipToNextRoad(int originX, int originY, int endX, int endY, IReadOnlyList<RoadLine> roads, out int clipX, out int clipY)
    {
        clipX = originX;
        clipY = originY;
        var steps = Math.Max(Math.Abs(endX - originX), Math.Abs(endY - originY));
        if (steps == 0)
            return false;

        var stepX = Math.Sign(endX - originX);
        var stepY = Math.Sign(endY - originY);
        for (var k = 1; k <= steps; k++)
        {
            var x = originX + stepX * k;
            var y = originY + stepY * k;
            if (!OnForeignRoad(roads, originX, originY, x, y))
                continue;
            clipX = x;
            clipY = y;
            return true;
        }

        return false;
    }

    public static SurveyLine Canonical(SurveyLine line, int size, MirrorMode mode)
    {
        if (size < 2)
            return line.Ordered();
        foreach (var symmetry in BlockSymmetry.Symmetries(mode))
        {
            var a = MapPoint(symmetry, line.X0, line.Y0, size);
            var b = MapPoint(symmetry, line.X1, line.Y1, size);
            if (BlockSymmetry.InSectorVertex(a.X, a.Y, size, mode) && BlockSymmetry.InSectorVertex(b.X, b.Y, size, mode))
                return new SurveyLine(a.X, a.Y, b.X, b.Y).Ordered();
        }

        return line.Ordered();
    }

    public static IEnumerable<SurveyLine> Mirrors(SurveyLine line, int size, MirrorMode mode)
    {
        var seen = new HashSet<(int, int, int, int)>();
        foreach (var symmetry in BlockSymmetry.Symmetries(mode))
        {
            var a = MapPoint(symmetry, line.X0, line.Y0, size);
            var b = MapPoint(symmetry, line.X1, line.Y1, size);
            var copy = new SurveyLine(a.X, a.Y, b.X, b.Y).Ordered();
            if (!InsideBlock(copy.X0, copy.Y0, size, size) || !InsideBlock(copy.X1, copy.Y1, size, size))
                continue;
            if (seen.Add(copy.Key))
                yield return copy;
        }
    }

    /// <summary>
    /// The part of the line that is not on a road. The stored line still meets the centerlines.
    /// </summary>
    public static bool TryVisible(SurveyLine line, IReadOnlyList<RoadLine> roads, out float x0, out float y0, out float x1, out float y1)
    {
        x0 = line.X0;
        y0 = line.Y0;
        x1 = line.X1;
        y1 = line.Y1;
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1e-4f)
            return false;
        var start = Edge(line, roads, fromStart: true);
        var end = Edge(line, roads, fromStart: false);
        if (end - start < 0.05f)
            return false;
        x0 = line.X0 + dx * start;
        y0 = line.Y0 + dy * start;
        x1 = line.X0 + dx * end;
        y1 = line.Y0 + dy * end;
        return true;
    }

    /// <summary>
    /// The cell corner on the nearest surveyor line when the point is within one cell of that line.
    /// </summary>
    public static bool TrySnapToLine(IReadOnlyList<SurveyLine> lines, float x, float y, out int snapX, out int snapY, float radius = 1f)
    {
        snapX = snapY = 0;
        var bestLine = float.MaxValue;
        var bestCorner = float.MaxValue;
        var found = false;
        foreach (var line in lines)
        {
            if (!ClosestPoint(line, x, y, out var px, out var py, out var distance) || distance > radius + 0.001f)
                continue;
            if (!NearestCorner(line, px, py, out var cornerX, out var cornerY))
                continue;
            var dx = cornerX - x;
            var dy = cornerY - y;
            var corner = dx * dx + dy * dy;
            if (distance > bestLine + 0.001f || (distance >= bestLine - 0.001f && corner >= bestCorner))
                continue;
            bestLine = distance;
            bestCorner = corner;
            snapX = cornerX;
            snapY = cornerY;
            found = true;
        }

        return found;
    }

    public static int Hit(IReadOnlyList<SurveyLine> lines, float x, float y, float slop = 0.45f)
    {
        var best = -1;
        var bestDistance = slop;
        for (var i = 0; i < lines.Count; i++)
        {
            var distance = Distance(lines[i], x, y);
            if (distance > bestDistance)
                continue;
            bestDistance = distance;
            best = i;
        }

        return best;
    }

    private static bool ClosestPoint(SurveyLine line, float x, float y, out float px, out float py, out float distance)
    {
        px = py = distance = 0f;
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-8f)
            return false;
        var t = Math.Clamp(((x - line.X0) * dx + (y - line.Y0) * dy) / length, 0f, 1f);
        px = line.X0 + t * dx;
        py = line.Y0 + t * dy;
        var ox = px - x;
        var oy = py - y;
        distance = MathF.Sqrt(ox * ox + oy * oy);
        return true;
    }

    private static bool NearestCorner(SurveyLine line, float px, float py, out int x, out int y)
    {
        var ordered = line.Ordered();
        var dx = ordered.X1 - ordered.X0;
        var dy = ordered.Y1 - ordered.Y0;
        var steps = Math.Max(Math.Abs(MathF.Round(dx * 2f)), Math.Abs(MathF.Round(dy * 2f)));
        x = y = 0;
        if (steps < 1f)
            return false;
        var best = float.MaxValue;
        var found = false;
        for (var i = 0; i <= steps; i++)
        {
            var cx = ordered.X0 + dx * i / steps;
            var cy = ordered.Y0 + dy * i / steps;
            if (MathF.Abs(cx - MathF.Round(cx)) > 0.02f || MathF.Abs(cy - MathF.Round(cy)) > 0.02f)
                continue;
            var ix = (int)MathF.Round(cx);
            var iy = (int)MathF.Round(cy);
            var ox = ix - px;
            var oy = iy - py;
            var dist = ox * ox + oy * oy;
            if (dist >= best)
                continue;
            best = dist;
            x = ix;
            y = iy;
            found = true;
        }

        return found;
    }

    public static bool OnLine(SurveyLine line, double x, double y)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-8)
            return false;
        var t = ((x - line.X0) * dx + (y - line.Y0) * dy) / length;
        t = Math.Clamp(t, 0, 1);
        var px = line.X0 + t * dx - x;
        var py = line.Y0 + t * dy - y;
        return px * px + py * py <= 0.02 * 0.02;
    }

    private static float Edge(SurveyLine line, IReadOnlyList<RoadLine> roads, bool fromStart)
    {
        var covered = fromStart ? 0f : 1f;
        var clear = fromStart ? 1f : 0f;
        var coveredX = line.X0 + (line.X1 - line.X0) * covered;
        var coveredY = line.Y0 + (line.Y1 - line.Y0) * covered;
        if (!RoadGeometry.Covers(roads, coveredX, coveredY))
            return covered;
        for (var i = 0; i < 16; i++)
        {
            var mid = (covered + clear) * 0.5f;
            var x = line.X0 + (line.X1 - line.X0) * mid;
            var y = line.Y0 + (line.Y1 - line.Y0) * mid;
            if (RoadGeometry.Covers(roads, x, y))
                covered = mid;
            else
                clear = mid;
        }

        return clear;
    }

    private static IEnumerable<SurveyLine> Cut(SurveyLine line, IReadOnlyList<RoadLine> roads)
    {
        var ordered = line.Ordered();
        var dx = ordered.X1 - ordered.X0;
        var dy = ordered.Y1 - ordered.Y0;
        var span = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (span < 1e-4f)
            yield break;

        var stepX = Math.Sign(dx);
        var stepY = Math.Sign(dy);
        var cuts = new List<(float X, float Y)> { (ordered.X0, ordered.Y0) };
        var steps = (int)MathF.Floor(span + 1e-3f);
        for (var k = 1; k <= steps; k++)
        {
            var x = ordered.X0 + stepX * k;
            var y = ordered.Y0 + stepY * k;
            if (k == steps || OnRoad(roads, x, y))
                cuts.Add((x, y));
        }

        if (MathF.Abs(cuts[^1].X - ordered.X1) > 0.01f || MathF.Abs(cuts[^1].Y - ordered.Y1) > 0.01f)
            cuts.Add((ordered.X1, ordered.Y1));

        for (var i = 0; i < cuts.Count - 1; i++)
        {
            var a = cuts[i];
            var b = cuts[i + 1];
            if (a.X == b.X && a.Y == b.Y)
                continue;
            if (LiesAlongRoad(a.X, a.Y, b.X, b.Y, roads))
                continue;
            yield return new SurveyLine(a.X, a.Y, b.X, b.Y).Ordered();
        }
    }

    private static bool TryJoin(SurveyLine a, SurveyLine b, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, out SurveyLine joined)
    {
        joined = default;
        a = a.Ordered();
        b = b.Ordered();
        if (!SameLine(a, b))
            return false;

        var a0 = Along(a, atStart: true);
        var a1 = Along(a, atStart: false);
        var b0 = Along(b, atStart: true);
        var b1 = Along(b, atStart: false);
        if (a0 > b0)
        {
            (a0, b0) = (b0, a0);
            (a1, b1) = (b1, a1);
            (a, b) = (b, a);
        }

        if (b0 > a1 + 0.01f)
            return false;
        if (MathF.Abs(b0 - a1) <= 0.01f && MeetsAnother(roads, lines, a, At(a, a1).X, At(a, a1).Y))
            return false;

        joined = FromSpan(a, a0, Math.Max(a1, b1));
        return joined.X0 != joined.X1 || joined.Y0 != joined.Y1;
    }

    private static bool MeetsAnother(IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, SurveyLine self, float x, float y)
    {
        if (OnRoad(roads, x, y))
            return true;
        foreach (var line in lines)
        {
            if (SameLine(line, self))
                continue;
            if (OnLine(line, x, y))
                return true;
        }

        return false;
    }

    private static bool SameLine(SurveyLine a, SurveyLine b)
    {
        var asx = Math.Sign(a.X1 - a.X0);
        var asy = Math.Sign(a.Y1 - a.Y0);
        var bsx = Math.Sign(b.X1 - b.X0);
        var bsy = Math.Sign(b.Y1 - b.Y0);
        if (asx != bsx || asy != bsy)
            return false;
        if (asy == 0)
            return MathF.Abs(a.Y0 - b.Y0) <= 0.01f;
        if (asx == 0)
            return MathF.Abs(a.X0 - b.X0) <= 0.01f;
        if (asx == asy)
            return MathF.Abs((a.X0 - a.Y0) - (b.X0 - b.Y0)) <= 0.01f;
        return MathF.Abs((a.X0 + a.Y0) - (b.X0 + b.Y0)) <= 0.01f;
    }

    private static void Consider(SurveyLine line, float x0, float y0, float x1, float y1, float length, List<float> cuts)
    {
        if (!TryCross(line.X0, line.Y0, line.X1, line.Y1, x0, y0, x1, y1, out var t))
            return;
        Note(line, t, length, cuts);
    }

    private static void NoteEndpoint(SurveyLine line, float x, float y, float length, List<float> cuts)
    {
        if (!OnLine(line, x, y))
            return;
        Note(line, Parameter(line, x, y), length, cuts);
    }

    private static void Note(SurveyLine line, float t, float length, List<float> cuts)
    {
        if (t * length < 0.08f || (1f - t) * length < 0.08f)
            return;
        cuts.Add(Math.Clamp(t, 0f, 1f));
    }

    private static float Length(SurveyLine line)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float Parameter(SurveyLine line, float x, float y)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-8f)
            return 0f;
        return ((x - line.X0) * dx + (y - line.Y0) * dy) / length;
    }

    private static (float X, float Y) AtT(SurveyLine line, float t) =>
        (line.X0 + (line.X1 - line.X0) * t, line.Y0 + (line.Y1 - line.Y0) * t);

    private static bool TryCross(
        float ax, float ay, float bx, float by,
        float cx, float cy, float dx, float dy,
        out float t)
    {
        t = 0f;
        var rx = bx - ax;
        var ry = by - ay;
        var sx = dx - cx;
        var sy = dy - cy;
        var denom = rx * sy - ry * sx;
        if (MathF.Abs(denom) < 1e-4f)
            return false;
        t = ((cx - ax) * sy - (cy - ay) * sx) / denom;
        var u = ((cx - ax) * ry - (cy - ay) * rx) / denom;
        return t >= -0.001f && t <= 1.001f && u >= -0.001f && u <= 1.001f;
    }

    private static float Along(SurveyLine line, bool atStart)
    {
        var useX = MathF.Abs(line.X1 - line.X0) >= MathF.Abs(line.Y1 - line.Y0);
        if (useX)
            return atStart ? line.X0 : line.X1;
        return atStart ? line.Y0 : line.Y1;
    }

    private static (float X, float Y) At(SurveyLine line, float scalar)
    {
        var dx = MathF.Sign(line.X1 - line.X0);
        var dy = MathF.Sign(line.Y1 - line.Y0);
        if (MathF.Abs(line.X1 - line.X0) >= MathF.Abs(line.Y1 - line.Y0))
            return (scalar, line.Y0 + dy * (scalar - line.X0));
        return (line.X0 + dx * (scalar - line.Y0), scalar);
    }

    private static SurveyLine FromSpan(SurveyLine line, float start, float end)
    {
        var a = At(line, start);
        var b = At(line, end);
        return new SurveyLine(a.X, a.Y, b.X, b.Y).Ordered();
    }

    private static bool LiesAlongRoad(float x0, float y0, float x1, float y1, IReadOnlyList<RoadLine> roads)
    {
        var midX = (x0 + x1) * 0.5f;
        var midY = (y0 + y1) * 0.5f;
        foreach (var road in roads)
        {
            if (RoadGeometry.OnCenterline(road, x0, y0)
                && RoadGeometry.OnCenterline(road, x1, y1)
                && RoadGeometry.OnCenterline(road, midX, midY))
                return true;
        }

        return false;
    }

    private static bool OnRing((float X, float Y)[] ring, float x, float y, float tolerance)
    {
        for (var i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            if (DistanceToSegment(x, y, a.X, a.Y, b.X, b.Y) <= tolerance)
                return true;
        }

        return false;
    }

    private static float DistanceToSegment(float x, float y, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var length = dx * dx + dy * dy;
        if (length < 1e-8f)
            return MathF.Sqrt((x - ax) * (x - ax) + (y - ay) * (y - ay));
        var t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / length, 0f, 1f);
        var ox = x - (ax + t * dx);
        var oy = y - (ay + t * dy);
        return MathF.Sqrt(ox * ox + oy * oy);
    }

    private static bool Anchored(List<SurveyLine> pieces, IReadOnlyList<RoadLine> roads, ZoneLayout zones, int skip, float x, float y, int width, int height, MirrorMode mode)
    {
        if (OnRoad(roads, x, y) || OnSectorBorder(x, y, width, height, mode) || OnZoneBoundary(zones, x, y))
            return true;
        for (var i = 0; i < pieces.Count; i++)
        {
            if (i == skip)
                continue;
            if (OnLine(pieces[i], x, y))
                return true;
        }

        return false;
    }

    private static bool OnForeignAnchor(IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> lines, int originX, int originY, int x, int y)
    {
        if (OnForeignRoad(roads, originX, originY, x, y))
            return true;
        foreach (var line in lines)
        {
            if (OnLine(line, x, y) && !OnLine(line, originX, originY))
                return true;
        }

        return false;
    }

    private static bool OnForeignRoad(IReadOnlyList<RoadLine> roads, float originX, float originY, float x, float y)
    {
        foreach (var road in roads)
        {
            if (RoadGeometry.OnCenterline(road, x, y) && !RoadGeometry.OnCenterline(road, originX, originY))
                return true;
        }

        return false;
    }

    private static float Distance(SurveyLine line, float x, float y)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-6f)
            return MathF.Sqrt((x - line.X0) * (x - line.X0) + (y - line.Y0) * (y - line.Y0));
        var t = Math.Clamp(((x - line.X0) * dx + (y - line.Y0) * dy) / length, 0f, 1f);
        var px = line.X0 + t * dx - x;
        var py = line.Y0 + t * dy - y;
        return MathF.Sqrt(px * px + py * py);
    }

    private static (float X, float Y) MapPoint(int symmetry, float x, float y, int size)
    {
        var mapped = BlockSymmetry.Map(symmetry, x, y, size);
        return (MathF.Round(mapped.X * 2f) / 2f, MathF.Round(mapped.Y * 2f) / 2f);
    }

    private static bool InsideBlock(float x, float y, int width, int height) =>
        x >= -0.01f && y >= -0.01f && x <= width + 0.01f && y <= height + 0.01f;

    /// <summary>
    /// Where a diagonal stroke crosses another diagonal between cell corners.
    /// Those crossings sit in the middle of a cell, so no corner lies on both lines.
    /// </summary>
    public static bool TryMeetDiagonal(
        int originX,
        int originY,
        int endX,
        int endY,
        IReadOnlyList<RoadLine> roads,
        IReadOnlyList<SurveyLine> surveys,
        ZoneLayout zones,
        out float x,
        out float y)
    {
        x = endX;
        y = endY;
        var dx = endX - originX;
        var dy = endY - originY;
        if (dx == 0 || dy == 0 || Math.Abs(dx) != Math.Abs(dy))
            return false;
        var sx = Math.Sign(dx);
        var sy = Math.Sign(dy);
        if (MeetsForeign(originX, originY, endX - sx * 0.5f, endY - sy * 0.5f, roads, surveys, zones))
        {
            x = endX - sx * 0.5f;
            y = endY - sy * 0.5f;
            return true;
        }

        if (MeetsForeign(originX, originY, endX + sx * 0.5f, endY + sy * 0.5f, roads, surveys, zones))
        {
            x = endX + sx * 0.5f;
            y = endY + sy * 0.5f;
            return true;
        }

        return false;
    }

    private static bool MeetsForeign(
        float originX,
        float originY,
        float x,
        float y,
        IReadOnlyList<RoadLine> roads,
        IReadOnlyList<SurveyLine> surveys,
        ZoneLayout zones)
    {
        var onOwn = false;
        var onOther = false;
        foreach (var road in roads)
        {
            if (!RoadGeometry.OnCenterline(road, x, y))
                continue;
            if (RoadGeometry.OnCenterline(road, originX, originY))
                onOwn = true;
            else
                onOther = true;
        }

        foreach (var line in surveys)
        {
            if (!OnLine(line, x, y))
                continue;
            if (OnLine(line, originX, originY))
                onOwn = true;
            else
                onOther = true;
        }

        if (onOther)
            return true;
        return !onOwn && OnZoneBoundary(zones, x, y);
    }
}
