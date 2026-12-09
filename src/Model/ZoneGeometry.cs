namespace Megablock;

public readonly record struct ZoneMark(
    float X,
    float Y,
    BuildingUse Use,
    byte Floors,
    string? ZoneId = null,
    float PeoplePerSquareMeter = 0f,
    float JobsPerSquareMeter = 0f);

public readonly record struct FilledZone(
    ZoneFace Face,
    BuildingUse Use,
    byte Floors,
    double NodeAreaM2,
    double RealAreaM2,
    int[] Roads,
    int[] Intersections,
    string? ZoneId = null,
    float PeoplePerSquareMeter = 0f,
    float JobsPerSquareMeter = 0f);

public sealed class ZoneFace
{
    public (float X, float Y)[] Outer { get; }
    public (float X, float Y)[][] Holes { get; }
    public (float X, float Y) Sample { get; }
    public double Area { get; }
    public (float X, float Y)[][] Triangles { get; }
    public bool HasHoles => Holes.Length > 0;

    internal ZoneFace(
        (float X, float Y)[] outer,
        (float X, float Y)[][] holes,
        (float X, float Y) sample,
        double area,
        (float X, float Y)[][] triangles)
    {
        Outer = outer;
        Holes = holes;
        Sample = sample;
        Area = area;
        Triangles = triangles;
    }

    public bool Contains(float x, float y)
    {
        if (!ZoneGeometry.Inside(Outer, x, y, boundary: true))
            return false;
        foreach (var hole in Holes)
        {
            if (ZoneGeometry.Inside(hole, x, y, boundary: false))
                return false;
        }

        return true;
    }
}

public sealed class ZoneLayout
{
    private readonly ZoneFace[] _faces;

    internal ZoneLayout(ZoneFace[] faces) => _faces = faces;

    public IReadOnlyList<ZoneFace> Faces => _faces;

    public int HitIndex(float x, float y)
    {
        var best = -1;
        var bestArea = double.MaxValue;
        for (var i = 0; i < _faces.Length; i++)
        {
            if (!_faces[i].Contains(x, y) || _faces[i].Area >= bestArea)
                continue;
            best = i;
            bestArea = _faces[i].Area;
        }

        return best;
    }

    public ZoneFace? Hit(float x, float y)
    {
        var index = HitIndex(x, y);
        return index < 0 ? null : _faces[index];
    }
}

/// <summary>
/// Zoneable regions are the union of each road's reach rectangle, clipped to the block
/// and split by road centerlines. A region may be a ring with a hole.
/// </summary>
public static class ZoneGeometry
{
    private const double Quantize = 1e-4;

    public static ZoneLayout Build(int width, int height, IReadOnlyList<RoadLine> roads) =>
        Build(width, height, roads, Array.Empty<SurveyLine>());

    public static ZoneLayout Build(int width, int height, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> surveys)
    {
        var segments = new List<Seg>();
        segments.Add(new Seg(0, 0, width, 0));
        segments.Add(new Seg(width, 0, width, height));
        segments.Add(new Seg(width, height, 0, height));
        segments.Add(new Seg(0, height, 0, 0));
        foreach (var road in roads)
            AddRoad(segments, road);
        foreach (var survey in surveys)
            segments.Add(new Seg(survey.X0, survey.Y0, survey.X1, survey.Y1));

        if (segments.Count == 0)
            return new ZoneLayout(Array.Empty<ZoneFace>());

        var splits = new List<Split>[segments.Count];
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            splits[i] = new List<Split>
            {
                new(0, segment.X0, segment.Y0),
                new(1, segment.X1, segment.Y1),
            };
        }

        for (var i = 0; i < segments.Count; i++)
        {
            for (var j = i + 1; j < segments.Count; j++)
                Cut(segments[i], segments[j], splits[i], splits[j]);
        }

        var map = new Dictionary<(long X, long Y), int>();
        var verts = new List<Pt>();
        var adj = new List<List<int>>();
        foreach (var split in splits)
        {
            split.Sort((a, b) => a.T.CompareTo(b.T));
            var previous = -1;
            double lastT = -1;
            foreach (var point in split)
            {
                if (previous >= 0 && point.T - lastT < 1e-8)
                    continue;
                var index = Vertex(map, verts, adj, point.X, point.Y);
                if (previous >= 0 && previous != index)
                    Link(adj, previous, index);
                previous = index;
                lastT = point.T;
            }
        }

        for (var i = 0; i < adj.Count; i++)
        {
            var origin = verts[i];
            adj[i].Sort((a, b) =>
            {
                var aa = Math.Atan2(verts[a].Y - origin.Y, verts[a].X - origin.X);
                var bb = Math.Atan2(verts[b].Y - origin.Y, verts[b].X - origin.X);
                return aa.CompareTo(bb);
            });
        }

        KeepBoundaries(verts, adj, width, height, roads, surveys);
        var cycles = Walk(verts, adj);
        var zoneable = new List<Cycle>();
        foreach (var cycle in cycles)
        {
            if (Math.Abs(cycle.Area) < 0.05)
                continue;
            if (!Zoneable(cycle.Sample.X, cycle.Sample.Y, width, height, roads))
                continue;
            // A closed surveyor loop inside the reach is its own face. Keep it only when
            // that face meets a road. The opposite winding stays, so the loop is cut out of the land around it.
            if (cycle.Area > 0 && !TouchesRoad(cycle, roads))
                continue;
            zoneable.Add(cycle);
        }

        var shells = zoneable.Where(cycle => cycle.Area > 0).OrderBy(cycle => cycle.Area).ToList();
        var holes = zoneable.Where(cycle => cycle.Area < 0).ToList();
        var groups = shells.Select(shell => new List<Cycle>()).ToList();
        foreach (var hole in holes)
        {
            var parent = -1;
            for (var i = 0; i < shells.Count; i++)
            {
                if (!Inside(shells[i].Points, hole.Sample.X, hole.Sample.Y))
                    continue;
                parent = i;
                break;
            }

            if (parent >= 0)
                groups[parent].Add(hole);
        }

        var faces = new List<ZoneFace>();
        for (var i = 0; i < shells.Count; i++)
        {
            var outer = ToFloat(shells[i].Points);
            var holeRings = groups[i].Select(hole => ToFloat(hole.Points)).ToArray();
            var area = shells[i].Area + groups[i].Sum(hole => hole.Area);
            if (area < 0.05)
                continue;
            var triangles = Triangulate(shells[i].Points, groups[i].Select(hole => hole.Points).ToList());
            faces.Add(new ZoneFace(outer, holeRings, shells[i].Sample, area, triangles));
        }

        return new ZoneLayout(faces.ToArray());
    }

    private static bool Inside(List<Pt> ring, float x, float y)
    {
        var points = ToFloat(ring);
        return Inside(points, x, y, boundary: true);
    }

    public static bool Inside((float X, float Y)[] ring, float x, float y, bool boundary)
    {
        if (ring.Length < 3)
            return false;
        for (var i = 0; i < ring.Length; i++)
        {
            var next = ring[(i + 1) % ring.Length];
            if (DistanceToSegment(x, y, ring[i].X, ring[i].Y, next.X, next.Y) <= 1e-3)
                return boundary;
        }

        var crossings = false;
        for (var i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            if ((a.Y > y) == (b.Y > y))
                continue;
            var xHit = a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            if (xHit > x)
                crossings = !crossings;
        }

        return crossings;
    }

    private static void AddRoad(List<Seg> segments, RoadLine road)
    {
        var dx = road.X1 - road.X0;
        var dy = road.Y1 - road.Y0;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-6)
            return;
        var ax = dx / length;
        var ay = dy / length;
        var px = -ay;
        var py = ax;
        var reach = RoadGeometry.ZoneReachCells(road);
        var x0 = road.X0 + px * reach;
        var y0 = road.Y0 + py * reach;
        var x1 = road.X1 + px * reach;
        var y1 = road.Y1 + py * reach;
        var x2 = road.X1 - px * reach;
        var y2 = road.Y1 - py * reach;
        var x3 = road.X0 - px * reach;
        var y3 = road.Y0 - py * reach;
        segments.Add(new Seg(x0, y0, x1, y1));
        segments.Add(new Seg(x1, y1, x2, y2));
        segments.Add(new Seg(x2, y2, x3, y3));
        segments.Add(new Seg(x3, y3, x0, y0));
        segments.Add(new Seg(road.X0, road.Y0, road.X1, road.Y1));
    }

    private static bool Zoneable(double x, double y, int width, int height, IReadOnlyList<RoadLine> roads)
    {
        if (x < -1e-3 || y < -1e-3 || x > width + 1e-3 || y > height + 1e-3)
            return false;
        foreach (var road in roads)
        {
            var dx = road.X1 - road.X0;
            var dy = road.Y1 - road.Y0;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-6)
                continue;
            var ax = dx / length;
            var ay = dy / length;
            var along = (x - road.X0) * ax + (y - road.Y0) * ay;
            var perp = (x - road.X0) * -ay + (y - road.Y0) * ax;
            if (along >= -1e-3 && along <= length + 1e-3 && Math.Abs(perp) <= RoadGeometry.ZoneReachCells(road) + 1e-3)
                return true;
        }

        return false;
    }

    private static void Cut(Seg a, Seg b, List<Split> onA, List<Split> onB)
    {
        var rx = a.X1 - a.X0;
        var ry = a.Y1 - a.Y0;
        var sx = b.X1 - b.X0;
        var sy = b.Y1 - b.Y0;
        var denom = rx * sy - ry * sx;
        var qpx = b.X0 - a.X0;
        var qpy = b.Y0 - a.Y0;
        if (Math.Abs(denom) <= 1e-8 * (Math.Abs(rx) + Math.Abs(ry) + Math.Abs(sx) + Math.Abs(sy) + 1))
        {
            if (Math.Abs(qpx * ry - qpy * rx) > 1e-6 * (Math.Abs(rx) + Math.Abs(ry) + 1))
                return;
            var lenA = rx * rx + ry * ry;
            var lenB = sx * sx + sy * sy;
            if (lenA < 1e-12 || lenB < 1e-12)
                return;
            AddCollinear(onA, ((b.X0 - a.X0) * rx + (b.Y0 - a.Y0) * ry) / lenA, b.X0, b.Y0);
            AddCollinear(onA, ((b.X1 - a.X0) * rx + (b.Y1 - a.Y0) * ry) / lenA, b.X1, b.Y1);
            AddCollinear(onB, ((a.X0 - b.X0) * sx + (a.Y0 - b.Y0) * sy) / lenB, a.X0, a.Y0);
            AddCollinear(onB, ((a.X1 - b.X0) * sx + (a.Y1 - b.Y0) * sy) / lenB, a.X1, a.Y1);
            return;
        }

        var t = (qpx * sy - qpy * sx) / denom;
        var u = (qpx * ry - qpy * rx) / denom;
        if (t < -1e-8 || t > 1 + 1e-8 || u < -1e-8 || u > 1 + 1e-8)
            return;
        t = Math.Clamp(t, 0, 1);
        u = Math.Clamp(u, 0, 1);
        var x = a.X0 + t * rx;
        var y = a.Y0 + t * ry;
        onA.Add(new Split(t, x, y));
        onB.Add(new Split(u, x, y));
    }

    private static void AddCollinear(List<Split> splits, double t, double x, double y)
    {
        if (t < -1e-8 || t > 1 + 1e-8)
            return;
        splits.Add(new Split(Math.Clamp(t, 0, 1), x, y));
    }

    private static int Vertex(Dictionary<(long X, long Y), int> map, List<Pt> verts, List<List<int>> adj, double x, double y)
    {
        var key = ((long)Math.Round(x / Quantize), (long)Math.Round(y / Quantize));
        if (map.TryGetValue(key, out var index))
            return index;
        index = verts.Count;
        map[key] = index;
        verts.Add(new Pt(x, y));
        adj.Add(new List<int>());
        return index;
    }

    private static void Link(List<List<int>> adj, int a, int b)
    {
        if (!adj[a].Contains(b))
            adj[a].Add(b);
        if (!adj[b].Contains(a))
            adj[b].Add(a);
    }

    private static void KeepBoundaries(List<Pt> verts, List<List<int>> adj, int width, int height, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> surveys)
    {
        var drop = new List<(int A, int B)>();
        for (var a = 0; a < adj.Count; a++)
        {
            foreach (var b in adj[a])
            {
                if (a > b)
                    continue;
                var dx = verts[b].X - verts[a].X;
                var dy = verts[b].Y - verts[a].Y;
                var length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-8)
                {
                    drop.Add((a, b));
                    continue;
                }

                var midX = (verts[a].X + verts[b].X) * 0.5;
                var midY = (verts[a].Y + verts[b].Y) * 0.5;
                var leftX = -dy / length;
                var leftY = dx / length;
                var left = Zoneable(midX + leftX * 0.05, midY + leftY * 0.05, width, height, roads);
                var right = Zoneable(midX - leftX * 0.05, midY - leftY * 0.05, width, height, roads);
                if (!OnBoundary(midX, midY, roads, surveys) && left == right)
                    drop.Add((a, b));
            }
        }

        foreach (var (a, b) in drop)
        {
            adj[a].Remove(b);
            adj[b].Remove(a);
        }
    }

    private static bool OnBoundary(double x, double y, IReadOnlyList<RoadLine> roads, IReadOnlyList<SurveyLine> surveys)
    {
        if (OnCenterline(x, y, roads))
            return true;
        foreach (var survey in surveys)
        {
            if (SurveyGeometry.OnLine(survey, x, y))
                return true;
        }

        return false;
    }

    private static bool TouchesRoad(Cycle cycle, IReadOnlyList<RoadLine> roads)
    {
        var ring = cycle.Points;
        for (var i = 0; i < ring.Count; i++)
        {
            var next = ring[(i + 1) % ring.Count];
            if (OnCenterline(ring[i].X, ring[i].Y, roads))
                return true;
            if (OnCenterline((ring[i].X + next.X) * 0.5, (ring[i].Y + next.Y) * 0.5, roads))
                return true;
        }

        return false;
    }

    private static bool OnCenterline(double x, double y, IReadOnlyList<RoadLine> roads)
    {
        foreach (var road in roads)
        {
            var dx = road.X1 - road.X0;
            var dy = road.Y1 - road.Y0;
            var length = dx * dx + dy * dy;
            if (length < 1e-8)
                continue;
            var t = ((x - road.X0) * dx + (y - road.Y0) * dy) / length;
            t = Math.Clamp(t, 0, 1);
            var px = road.X0 + t * dx - x;
            var py = road.Y0 + t * dy - y;
            if (px * px + py * py <= 0.02 * 0.02)
                return true;
        }

        return false;
    }

    private static List<Cycle> Walk(List<Pt> verts, List<List<int>> adj)
    {
        var used = new HashSet<long>();
        var cycles = new List<Cycle>();
        for (var start = 0; start < verts.Count; start++)
        {
            foreach (var next in adj[start])
            {
                var key = EdgeKey(start, next, verts.Count);
                if (!used.Add(key))
                    continue;

                var cycle = new List<Pt> { verts[start] };
                var prev = start;
                var current = next;
                var closed = false;
                for (var guard = 0; guard < verts.Count * 4; guard++)
                {
                    var neighbors = adj[current];
                    var incoming = neighbors.IndexOf(prev);
                    if (incoming < 0 || neighbors.Count == 0)
                        break;
                    var outgoing = neighbors[(incoming - 1 + neighbors.Count) % neighbors.Count];
                    if (!used.Add(EdgeKey(current, outgoing, verts.Count)))
                        break;
                    cycle.Add(verts[current]);
                    if (outgoing == start)
                    {
                        closed = true;
                        break;
                    }

                    prev = current;
                    current = outgoing;
                }

                if (!closed || cycle.Count < 3)
                    continue;
                Simplify(cycle);
                if (cycle.Count < 3)
                    continue;
                var area = Shoelace(cycle);
                var sample = Sample(cycle);
                cycles.Add(new Cycle(cycle, area, sample));
            }
        }

        return cycles;
    }

    private static long EdgeKey(int a, int b, int count) => (long)a * count + b;

    private static void Simplify(List<Pt> ring)
    {
        var changed = true;
        while (changed && ring.Count >= 3)
        {
            changed = false;
            for (var i = 0; i < ring.Count; i++)
            {
                var previous = ring[(i - 1 + ring.Count) % ring.Count];
                var current = ring[i];
                var next = ring[(i + 1) % ring.Count];
                var abx = current.X - previous.X;
                var aby = current.Y - previous.Y;
                var bcx = next.X - current.X;
                var bcy = next.Y - current.Y;
                var duplicate = abx * abx + aby * aby < 1e-10;
                var collinear = Math.Abs(abx * bcy - aby * bcx) <= 1e-6 * (Math.Abs(abx) + Math.Abs(aby) + Math.Abs(bcx) + Math.Abs(bcy) + 1);
                if (!duplicate && !collinear)
                    continue;
                ring.RemoveAt(i);
                changed = true;
                break;
            }
        }
    }

    private static double Shoelace(List<Pt> ring)
    {
        double area = 0;
        for (var i = 0; i < ring.Count; i++)
        {
            var next = ring[(i + 1) % ring.Count];
            area += ring[i].X * next.Y - next.X * ring[i].Y;
        }

        return area * 0.5;
    }

    private static (float X, float Y) Sample(List<Pt> ring)
    {
        var best = 0;
        var bestLength = -1.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var next = ring[(i + 1) % ring.Count];
            var length = Math.Abs(next.X - ring[i].X) + Math.Abs(next.Y - ring[i].Y);
            if (length > bestLength)
            {
                best = i;
                bestLength = length;
            }
        }

        var a = ring[best];
        var b = ring[(best + 1) % ring.Count];
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length2 = Math.Sqrt(dx * dx + dy * dy);
        if (length2 < 1e-8)
            return ((float)a.X, (float)a.Y);
        var leftX = -dy / length2;
        var leftY = dx / length2;
        var midX = (a.X + b.X) * 0.5;
        var midY = (a.Y + b.Y) * 0.5;
        return ((float)(midX + leftX * 0.05), (float)(midY + leftY * 0.05));
    }

    private static (float X, float Y)[] ToFloat(List<Pt> ring)
    {
        var result = new (float X, float Y)[ring.Count];
        for (var i = 0; i < ring.Count; i++)
            result[i] = ((float)ring[i].X, (float)ring[i].Y);
        return result;
    }

    private static (float X, float Y)[][] Triangulate(List<Pt> outer, List<List<Pt>> holes)
    {
        var ring = new List<Pt>(outer);
        foreach (var hole in holes.OrderByDescending(MaxX))
            Bridge(ring, hole);
        var triangles = EarClip(ring);
        var result = new (float X, float Y)[triangles.Count][];
        for (var i = 0; i < triangles.Count; i++)
        {
            var (a, b, c) = triangles[i];
            result[i] = new[] { ((float)a.X, (float)a.Y), ((float)b.X, (float)b.Y), ((float)c.X, (float)c.Y) };
        }

        return result;
    }

    private static double MaxX(List<Pt> ring)
    {
        var max = double.MinValue;
        foreach (var point in ring)
        {
            if (point.X > max)
                max = point.X;
        }

        return max;
    }

    private static void Bridge(List<Pt> outer, List<Pt> hole)
    {
        if (outer.Count < 3 || hole.Count < 3)
            return;
        var holeIndex = 0;
        for (var i = 1; i < hole.Count; i++)
        {
            if (hole[i].X > hole[holeIndex].X)
                holeIndex = i;
        }

        var hx = hole[holeIndex].X;
        var hy = hole[holeIndex].Y;
        var best = double.MaxValue;
        var edge = -1;
        var hitX = 0.0;
        for (var i = 0; i < outer.Count; i++)
        {
            var a = outer[i];
            var b = outer[(i + 1) % outer.Count];
            if ((a.Y > hy) == (b.Y >= hy))
                continue;
            var x = a.X + (hy - a.Y) * (b.X - a.X) / (b.Y - a.Y);
            if (x < hx - 1e-6)
                continue;
            var distance = x - hx;
            if (distance >= best)
                continue;
            best = distance;
            edge = i;
            hitX = x;
        }

        if (edge < 0)
            return;

        var insertAt = edge + 1;
        var left = outer[edge];
        var right = outer[insertAt % outer.Count];
        var hit = new Pt(hitX, hy);
        if (Math.Abs(left.X - hit.X) + Math.Abs(left.Y - hit.Y) < 1e-4)
            insertAt = edge;
        else if (Math.Abs(right.X - hit.X) + Math.Abs(right.Y - hit.Y) < 1e-4)
            insertAt = (edge + 1) % outer.Count;
        else
            outer.Insert(edge + 1, hit);

        if (insertAt > edge && insertAt != edge + 1 && outer[insertAt] != hit && Math.Abs(outer[Math.Min(insertAt, outer.Count - 1)].X - hit.X) > 1e-4)
            insertAt = edge + 1;

        var connect = outer[Math.Clamp(insertAt, 0, outer.Count - 1)];
        if (Math.Abs(connect.X - hit.X) + Math.Abs(connect.Y - hit.Y) > 1e-4 && insertAt == edge + 1)
            connect = outer[edge + 1];

        var merged = new List<Pt>(outer.Count + hole.Count + 2);
        var join = IndexOf(outer, connect);
        if (join < 0)
            join = Math.Min(edge + 1, outer.Count - 1);
        for (var i = 0; i <= join; i++)
            merged.Add(outer[i]);
        for (var k = 0; k < hole.Count; k++)
            merged.Add(hole[(holeIndex + k) % hole.Count]);
        merged.Add(hole[holeIndex]);
        for (var i = join; i < outer.Count; i++)
            merged.Add(outer[i]);
        outer.Clear();
        outer.AddRange(merged);
    }

    private static int IndexOf(List<Pt> ring, Pt point)
    {
        for (var i = 0; i < ring.Count; i++)
        {
            if (Math.Abs(ring[i].X - point.X) + Math.Abs(ring[i].Y - point.Y) < 1e-4)
                return i;
        }

        return -1;
    }

    private static List<(Pt A, Pt B, Pt C)> EarClip(List<Pt> ring)
    {
        var triangles = new List<(Pt, Pt, Pt)>();
        var index = new List<int>(ring.Count);
        for (var i = 0; i < ring.Count; i++)
            index.Add(i);
        var guard = ring.Count * ring.Count;
        while (index.Count > 3 && guard-- > 0)
        {
            var clipped = false;
            for (var i = 0; i < index.Count; i++)
            {
                var previous = index[(i + index.Count - 1) % index.Count];
                var current = index[i];
                var next = index[(i + 1) % index.Count];
                if (Cross(ring[previous], ring[current], ring[next]) <= 1e-8)
                    continue;
                var blocked = false;
                for (var j = 0; j < index.Count; j++)
                {
                    var other = index[j];
                    if (other == previous || other == current || other == next)
                        continue;
                    if (PointInTriangle(ring[other], ring[previous], ring[current], ring[next]))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (blocked)
                    continue;
                triangles.Add((ring[previous], ring[current], ring[next]));
                index.RemoveAt(i);
                clipped = true;
                break;
            }

            if (!clipped)
                break;
        }

        if (index.Count == 3)
            triangles.Add((ring[index[0]], ring[index[1]], ring[index[2]]));
        return triangles;
    }

    private static double Cross(Pt a, Pt b, Pt c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool PointInTriangle(Pt p, Pt a, Pt b, Pt c)
    {
        var ab = Cross(a, b, p);
        var bc = Cross(b, c, p);
        var ca = Cross(c, a, p);
        return ab > 1e-8 && bc > 1e-8 && ca > 1e-8;
    }

    private static double DistanceToSegment(float x, float y, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var len = dx * dx + dy * dy;
        if (len < 1e-12f)
            return Math.Sqrt((x - ax) * (x - ax) + (y - ay) * (y - ay));
        var t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len, 0f, 1f);
        var px = ax + t * dx - x;
        var py = ay + t * dy - y;
        return Math.Sqrt(px * px + py * py);
    }

    private readonly record struct Pt(double X, double Y);
    private readonly record struct Seg(double X0, double Y0, double X1, double Y1);
    private readonly record struct Split(double T, double X, double Y);
    private readonly record struct Cycle(List<Pt> Points, double Area, (float X, float Y) Sample);
}
