namespace Megablock;

/// <summary>
/// A road is a straight line between cell corners. It runs along cell edges or
/// diagonally from corner to corner. Thickness is a width in metres, not a cell count.
/// </summary>
public readonly record struct RoadLine(int X0, int Y0, int X1, int Y1, float ThicknessMeters, string? DesignId = null)
{
    public float HalfWidthCells => ThicknessMeters / (2f * SimConstants.CellSizeMeters);

    public RoadLine Ordered()
    {
        if (X0 < X1 || (X0 == X1 && Y0 <= Y1))
            return this;
        return this with { X0 = X1, Y0 = Y1, X1 = X0, Y1 = Y0 };
    }
}

public static class RoadGeometry
{
    public readonly record struct Band(
        float Along0,
        float Along1,
        float PerpInner,
        float PerpOuter,
        float OriginX,
        float OriginY,
        float Ax,
        float Ay,
        float Px,
        float Py,
        float Side)
    {
        public bool ContainsCenter(float x, float y)
        {
            var along = (x - OriginX) * Ax + (y - OriginY) * Ay;
            var perp = (x - OriginX) * Px + (y - OriginY) * Py;
            if (along < Along0 - 0.05f || along > Along1 + 0.05f)
                return false;
            var signed = perp * Side;
            return signed >= PerpInner * Side - 0.05f && signed <= PerpOuter * Side + 0.05f;
        }

        public (float X, float Y)[] Corners()
        {
            const float cap = 0.5f;
            var outer = PerpOuter + Side * cap;
            return new (float, float)[]
            {
                At(Along0 - cap, PerpInner),
                At(Along1 + cap, PerpInner),
                At(Along1 + cap, outer),
                At(Along0 - cap, outer),
            };
        }

        private (float X, float Y) At(float along, float perp) =>
            (OriginX + Ax * along + Px * perp, OriginY + Ay * along + Py * perp);
    }

    public readonly record struct Joint(float X, float Y, float RadiusCells);

    public static float ThicknessMeters(int lanes) =>
        lanes >= 2 ? SimConstants.TwoLaneThicknessMeters : SimConstants.LaneThicknessMeters;

    /// <summary>
    /// How far a cell center may sit from the road center and still be zoned.
    /// The road's half-width is rounded up, then the zoning depth is added.
    /// A 1-cell and a 2-cell road both reach 17; a 3-cell and a 4-cell road both reach 18.
    /// </summary>
    public static float ZoneReachCells(RoadLine line)
    {
        var roundedHalf = MathF.Ceiling(line.HalfWidthCells - 0.001f);
        return roundedHalf + SimConstants.ZoningDepth;
    }

    public static bool OnVertex(int x, int y, int width, int height) =>
        x >= 0 && y >= 0 && x <= width && y <= height;

    /// <summary>
    /// The cell corner on the block border closest to a point that lies outside the block.
    /// </summary>
    public static bool TryNearestBorder(float x, float y, int width, int height, out int borderX, out int borderY)
    {
        borderX = 0;
        borderY = 0;
        if (width < 1 || height < 1)
            return false;
        var outsideX = x < 0 || x > width;
        var outsideY = y < 0 || y > height;
        if (!outsideX && !outsideY)
            return false;

        if (outsideX && outsideY)
        {
            borderX = x < 0 ? 0 : width;
            borderY = y < 0 ? 0 : height;
            return true;
        }

        if (outsideX)
        {
            borderX = x < 0 ? 0 : width;
            borderY = Math.Clamp((int)MathF.Round(y), 0, height);
            return true;
        }

        borderY = y < 0 ? 0 : height;
        borderX = Math.Clamp((int)MathF.Round(x), 0, width);
        return true;
    }

    /// <summary>
    /// Shortens a straight or diagonal road so both corners stay on the block.
    /// The last corner is the block border when the stroke would otherwise leave it.
    /// </summary>
    public static bool TryClipToBlock(int originX, int originY, int endX, int endY, int width, int height, out int clipX, out int clipY)
    {
        clipX = originX;
        clipY = originY;
        var steps = Math.Max(Math.Abs(endX - originX), Math.Abs(endY - originY));
        if (steps == 0 || !OnVertex(originX, originY, width, height))
            return false;

        var stepX = Math.Sign(endX - originX);
        var stepY = Math.Sign(endY - originY);
        var kept = 0;
        for (var k = 1; k <= steps; k++)
        {
            var x = originX + stepX * k;
            var y = originY + stepY * k;
            if (!OnVertex(x, y, width, height))
                break;
            kept = k;
        }

        if (kept == 0)
            return false;
        clipX = originX + stepX * kept;
        clipY = originY + stepY * kept;
        return true;
    }

    public static bool TryLine(int x0, int y0, int x1, int y1, int width, int height, float thickness, out RoadLine line)
    {
        var (endX, endY) = RoadStroke.Project(x0, y0, x1, y1);
        line = default;
        if ((endX == x0 && endY == y0) || !OnVertex(x0, y0, width, height) || !OnVertex(endX, endY, width, height))
            return false;
        line = new RoadLine(x0, y0, endX, endY, thickness).Ordered();
        return true;
    }

    public static (float X, float Y)[] Corners(RoadLine line)
    {
        if (!Basis(line, out var length, out var ax, out var ay, out var px, out var py))
            return Array.Empty<(float, float)>();
        var half = line.HalfWidthCells;
        var x1 = line.X0 + ax * length;
        var y1 = line.Y0 + ay * length;
        return new (float, float)[]
        {
            (line.X0 + px * half, line.Y0 + py * half),
            (x1 + px * half, y1 + py * half),
            (x1 - px * half, y1 - py * half),
            (line.X0 - px * half, line.Y0 - py * half),
        };
    }

    /// <summary>
    /// Round caps for ends that do not meet another road. An end on a centerline stops square.
    /// </summary>
    public static List<Joint> Joints(IReadOnlyList<RoadLine> roads, IReadOnlyList<RoadLine>? among = null)
    {
        var world = among ?? roads;
        var radius = new Dictionary<(int X, int Y), float>();
        foreach (var road in roads)
        {
            Consider(road, road.X0, road.Y0);
            Consider(road, road.X1, road.Y1);
        }

        return radius.Select(pair => new Joint(pair.Key.X, pair.Key.Y, pair.Value)).ToList();

        void Consider(RoadLine road, int x, int y)
        {
            if (!EndsAlone(world, road, x, y))
                return;
            var half = road.HalfWidthCells;
            if (!radius.TryGetValue((x, y), out var current) || half > current)
                radius[(x, y)] = half;
        }
    }

    private static bool EndsAlone(IReadOnlyList<RoadLine> roads, RoadLine road, int x, int y)
    {
        var key = Key(road);
        foreach (var other in roads)
        {
            if (Key(other) == key)
                continue;
            if (OnCenterline(other, x, y))
                return false;
        }

        return true;
    }

    /// <summary>
    /// A corner or crossing: two different directions meet at one cell corner.
    /// </summary>
    public static List<(float X, float Y)> Junctions(IReadOnlyList<RoadLine> roads)
    {
        var axes = new Dictionary<(int X, int Y), int>();
        foreach (var road in roads)
        {
            var axis = Axis(road);
            if (axis == 0)
                continue;
            foreach (var vertex in Vertices(road))
                axes[vertex] = axes.GetValueOrDefault(vertex) | axis;
        }

        var marks = new List<(float X, float Y)>();
        foreach (var (vertex, mask) in axes)
        {
            var count = (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1) + ((mask >> 3) & 1);
            if (count >= 2)
                marks.Add((vertex.X, vertex.Y));
        }

        return marks;
    }

    /// <summary>The most approaches that may meet at one corner. A through road counts as two.</summary>
    public const int MaxIntersectionWays = 4;

    /// <summary>Distinct directions in which a road leaves this corner.</summary>
    public static int Approaches(IReadOnlyList<RoadLine> roads, int x, int y)
    {
        var ways = new HashSet<(int X, int Y)>();
        foreach (var road in roads)
        {
            if (!OnCenterline(road, x, y))
                continue;
            if (x != road.X1 || y != road.Y1)
                ways.Add((Math.Sign(road.X1 - x), Math.Sign(road.Y1 - y)));
            if (x != road.X0 || y != road.Y0)
                ways.Add((Math.Sign(road.X0 - x), Math.Sign(road.Y0 - y)));
        }

        ways.Remove((0, 0));
        return ways.Count;
    }

    /// <summary>
    /// True when every corner these roads touch still has at most four approaches.
    /// Existing corners the new roads do not touch are left alone.
    /// The middle of each side of a square block is the exception: one diagonal is
    /// mirrored onto both sides of that same point, so it may join the ring and a straight road.
    /// </summary>
    public static bool WithinFourWays(IReadOnlyList<RoadLine> existing, IReadOnlyList<RoadLine> added, int width, int height)
    {
        if (added.Count == 0)
            return true;
        var combined = new List<RoadLine>(existing.Count + added.Count);
        combined.AddRange(existing);
        combined.AddRange(added);
        var seen = new HashSet<(int X, int Y)>();
        foreach (var road in added)
        {
            foreach (var vertex in Vertices(road))
            {
                if (!seen.Add(vertex))
                    continue;
                if (Approaches(combined, vertex.X, vertex.Y) > ApproachLimit(vertex.X, vertex.Y, width, height))
                    return false;
            }
        }

        return true;
    }

    private static int ApproachLimit(int x, int y, int width, int height)
    {
        if (width != height || width < 2)
            return MaxIntersectionWays;
        var mid = width / 2;
        var edgeMiddle = (y == mid && (x == 0 || x == width)) || (x == mid && (y == 0 || y == height));
        return edgeMiddle ? MaxIntersectionWays + 1 : MaxIntersectionWays;
    }

    /// <summary>Cells between outside connection points. 96 m at 3 m per cell.</summary>
    public static int ExternalConnectionCells { get; } =
        Math.Max(1, (int)MathF.Round(SimConstants.ExternalConnectionMeters / SimConstants.CellSizeMeters));

    /// <summary>
    /// A cell corner on the block boundary where a road is allowed to meet the outside.
    /// Points sit every 96 m along each edge, measured from the block origin, and a corner
    /// also counts when its position along either edge lands on that spacing.
    /// </summary>
    public static bool IsExternalConnection(int x, int y, int width, int height)
    {
        if (width < 1 || height < 1 || x < 0 || y < 0 || x > width || y > height)
            return false;
        var step = ExternalConnectionCells;
        var horizontal = y == 0 || y == height;
        var vertical = x == 0 || x == width;
        if (!horizontal && !vertical)
            return false;
        if (horizontal && x % step == 0)
            return true;
        return vertical && y % step == 0;
    }

    /// <summary>The outside connection points of a block, one every 96 m along the boundary.</summary>
    public static List<(int X, int Y)> ExternalConnections(int width, int height)
    {
        var marks = new List<(int X, int Y)>();
        var step = ExternalConnectionCells;
        if (step < 1 || width < 1 || height < 1)
            return marks;

        for (var x = 0; x <= width; x += step)
        {
            Consider(x, 0);
            Consider(x, height);
        }

        if (width % step != 0)
        {
            Consider(width, 0);
            Consider(width, height);
        }

        for (var y = step; y < height; y += step)
        {
            Consider(0, y);
            Consider(width, y);
        }

        if (height % step != 0)
        {
            Consider(0, height);
            Consider(width, height);
        }

        return marks;

        void Consider(int x, int y)
        {
            if (IsExternalConnection(x, y, width, height) && !marks.Contains((x, y)))
                marks.Add((x, y));
        }
    }

    /// <summary>
    /// The nearest outside connection when the point is on the perimeter road or outside the block.
    /// The perimeter road is the two-lane ring, so the inside reach is its half-width.
    /// </summary>
    public static bool TrySnapExternalConnection(float x, float y, int width, int height, out int snapX, out int snapY)
    {
        snapX = 0;
        snapY = 0;
        if (!NearOutside(x, y, width, height))
            return false;

        var best = double.MaxValue;
        var found = false;
        foreach (var (cx, cy) in ExternalConnections(width, height))
        {
            var dx = x - cx;
            var dy = y - cy;
            var distance = dx * dx + dy * dy;
            if (distance >= best)
                continue;
            best = distance;
            snapX = cx;
            snapY = cy;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// A road may meet the block boundary only at an outside connection.
    /// An end in the interior is always allowed.
    /// </summary>
    public static bool AllowsOutsideContact(RoadLine line, int width, int height) =>
        AllowsOutsideContact(line.X0, line.Y0, width, height)
        && AllowsOutsideContact(line.X1, line.Y1, width, height);

    public static bool AllowsOutsideContact(int x, int y, int width, int height)
    {
        if (x != 0 && y != 0 && x != width && y != height)
            return true;
        return IsExternalConnection(x, y, width, height);
    }

    private static bool NearOutside(float x, float y, int width, int height)
    {
        if (width < 1 || height < 1)
            return false;
        if (x < 0f || y < 0f || x > width || y > height)
            return true;
        var reach = SimConstants.TwoLaneThicknessMeters / (2f * SimConstants.CellSizeMeters);
        var inset = MathF.Min(MathF.Min(x, width - x), MathF.Min(y, height - y));
        return inset <= reach + 0.001f;
    }

    /// <summary>
    /// Where a road that is not the block ring meets the outside edge.
    /// The ring's own corners are not connections.
    /// </summary>
    public static List<(float X, float Y)> BorderConnections(IReadOnlyList<RoadLine> roads, int width, int height)
    {
        var marks = new List<(float X, float Y)>();
        var seen = new HashSet<(int X, int Y)>();
        foreach (var road in roads)
        {
            if (IsBorder(road, width, height))
                continue;
            Consider(road.X0, road.Y0);
            Consider(road.X1, road.Y1);
        }

        return marks;

        void Consider(int x, int y)
        {
            if (x != 0 && y != 0 && x != width && y != height)
                return;
            if (seen.Add((x, y)))
                marks.Add((x, y));
        }
    }

    public static double Capacity(IReadOnlyList<RoadLine> roads)
    {
        var sum = 0.0;
        foreach (var road in roads)
        {
            if (!Basis(road, out var length, out _, out _, out _, out _))
                continue;
            var lanes = road.ThicknessMeters / SimConstants.LaneThicknessMeters;
            sum += length * lanes * SimConstants.RoadVehiclesPerHourPerCell;
        }

        return sum;
    }

    public static void MarkZoneable(BlockTemplate template, bool[] zoning)
    {
        for (var y = 0; y < template.Height; y++)
        {
            for (var x = 0; x < template.Width; x++)
            {
                if (InZone(template.Roads, x + 0.5f, y + 0.5f))
                    zoning[template.Index(x, y)] = true;
            }
        }
    }

    public static bool InZone(IReadOnlyList<RoadLine> roads, float x, float y)
    {
        var inside = false;
        foreach (var road in roads)
        {
            if (!Frame(road, x, y, out var along, out var perp, out var length))
                continue;
            if (along < -0.05f || along > length + 0.05f)
                continue;
            var distance = MathF.Abs(perp);
            var half = road.HalfWidthCells;
            if (distance <= half + 0.02f)
                return false;
            if (distance <= ZoneReachCells(road) + 0.05f)
                inside = true;
        }

        return inside;
    }

    /// <summary>True when the point lies on the drawn road, including the round caps at its ends.</summary>
    public static bool Covers(IReadOnlyList<RoadLine> roads, float x, float y)
    {
        foreach (var road in roads)
        {
            if (Covers(road, x, y))
                return true;
        }

        return false;
    }

    public static bool Covers(RoadLine road, float x, float y)
    {
        if (!Frame(road, x, y, out var along, out var perp, out var length))
            return false;
        var half = road.HalfWidthCells;
        if (MathF.Abs(perp) > half + 0.001f)
            return false;
        if (along >= -0.001f && along <= length + 0.001f)
            return true;
        var cap = along < 0 ? along : along - length;
        return cap * cap + perp * perp <= half * half + 0.001f;
    }

    public static bool OnCenterline(RoadLine road, float x, float y)
    {
        if (!Frame(road, x, y, out var along, out var perp, out var length))
            return false;
        return along >= -0.02f && along <= length + 0.02f && MathF.Abs(perp) <= 0.02f;
    }

    public static bool OnCenterline(IReadOnlyList<RoadLine> roads, float x, float y)
    {
        foreach (var road in roads)
        {
            if (OnCenterline(road, x, y))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The cell corner on the nearest road centerline when the point lies on that road's width, including its round ends.
    /// </summary>
    public static bool TrySnapToCenterline(IReadOnlyList<RoadLine> roads, float x, float y, out int snapX, out int snapY)
    {
        snapX = snapY = 0;
        var best = float.MaxValue;
        var found = false;
        foreach (var road in roads)
        {
            if (!Covers(road, x, y) || !Frame(road, x, y, out var along, out var perp, out var length))
                continue;
            var clamped = Math.Clamp(along, 0f, length);
            var off = along - clamped;
            var distance = MathF.Sqrt(off * off + perp * perp);
            if (distance >= best || !TryVertexAt(road, clamped, out var vertexX, out var vertexY))
                continue;
            best = distance;
            snapX = vertexX;
            snapY = vertexY;
            found = true;
        }

        return found;
    }

    /// <summary>A road that runs along one outer edge of the block.</summary>
    public static bool IsBorder(RoadLine line, int width, int height)
    {
        var road = line.Ordered();
        if (road.X0 == road.X1 && road.Y0 == road.Y1)
            return false;
        if (road.Y0 == 0 && road.Y1 == 0)
            return true;
        if (road.Y0 == height && road.Y1 == height)
            return true;
        if (road.X0 == 0 && road.X1 == 0)
            return true;
        return road.X0 == width && road.X1 == width;
    }

    public static int Hit(IReadOnlyList<RoadLine> roads, float x, float y)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < roads.Count; i++)
        {
            if (!Frame(roads[i], x, y, out var along, out var perp, out var length))
                continue;
            if (along < -0.35f || along > length + 0.35f)
                continue;
            var distance = MathF.Abs(perp);
            if (distance <= roads[i].HalfWidthCells + 0.7f && distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    /// <summary>
    /// The stretch of this road between the intersections on either side of the point.
    /// A crossing, or another road that ends on this one, splits it. The road's own ends count.
    /// </summary>
    public static RoadLine SectionAt(IReadOnlyList<RoadLine> roads, RoadLine road, float x, float y)
    {
        var ordered = road.Ordered();
        if (!Frame(ordered, x, y, out var along, out _, out var length))
            return ordered;
        var verts = Vertices(ordered).ToList();
        if (verts.Count < 2)
            return ordered;

        var cuts = new bool[verts.Count];
        cuts[0] = true;
        cuts[^1] = true;
        for (var i = 1; i < verts.Count - 1; i++)
        {
            if (MeetsAnother(roads, ordered, verts[i].X, verts[i].Y))
                cuts[i] = true;
        }

        along = Math.Clamp(along, 0f, length);
        var steps = verts.Count - 1;
        var left = 0;
        var right = steps;
        for (var i = 0; i < verts.Count; i++)
        {
            if (!cuts[i])
                continue;
            var at = length * i / steps;
            if (at <= along + 0.01f)
                left = i;
            if (at >= along - 0.01f)
            {
                right = i;
                break;
            }
        }

        if (left == right)
        {
            if (right < steps)
            {
                for (var i = right + 1; i < verts.Count; i++)
                {
                    if (!cuts[i])
                        continue;
                    right = i;
                    break;
                }
            }
            else
            {
                for (var i = left - 1; i >= 0; i--)
                {
                    if (!cuts[i])
                        continue;
                    left = i;
                    break;
                }
            }
        }

        var start = verts[left];
        var end = verts[right];
        return new RoadLine(start.X, start.Y, end.X, end.Y, ordered.ThicknessMeters, ordered.DesignId).Ordered();
    }

    /// <summary>True when the stretch lies on this road, including matching its thickness.</summary>
    public static bool LiesOn(RoadLine road, RoadLine section)
    {
        if (ThicknessKey(road) != ThicknessKey(section))
            return false;
        if (!TrySpan(road, out var kind, out var origin, out var lo, out var hi))
            return false;
        if (!TrySpan(section, out var sectionKind, out var sectionOrigin, out var sectionLo, out var sectionHi))
            return false;
        return sectionKind == kind && sectionOrigin == origin && sectionLo >= lo && sectionHi <= hi && sectionHi > sectionLo;
    }

    /// <summary>This road with one stretch taken out.</summary>
    public static RoadLine[] Without(RoadLine road, RoadLine section)
    {
        var ordered = road.Ordered();
        if (!LiesOn(ordered, section))
            return new[] { ordered };
        TrySpan(ordered, out var kind, out var origin, out var lo, out var hi);
        TrySpan(section, out _, out _, out var sectionLo, out var sectionHi);
        var blockers = new List<(int Lo, int Hi)> { (sectionLo, sectionHi) };
        return Subtract((lo, hi), blockers)
            .Select(span => Build(kind, origin, span.Lo, span.Hi, ordered.ThicknessMeters))
            .ToArray();
    }

    public static bool TryDragBand(IReadOnlyList<RoadLine> roads, float x0, float y0, float x1, float y1, out Band band)
    {
        band = default;
        if (!TryNearest(roads, x0, y0, out var index, out _, out _, out _)
            && !TryNearest(roads, x1, y1, out index, out _, out _, out _))
            return false;
        var line = roads[index];
        if (!Basis(line, out var length, out var ax, out var ay, out var px, out var py))
            return false;

        float Along(float x, float y) => (x - line.X0) * ax + (y - line.Y0) * ay;
        float Perp(float x, float y) => (x - line.X0) * px + (y - line.Y0) * py;
        var p0 = Perp(x0, y0);
        var p1 = Perp(x1, y1);
        var side = (float)(MathF.Abs(p1) >= MathF.Abs(p0) ? Math.Sign(p1) : Math.Sign(p0));
        if (side == 0f)
            side = 1f;
        var edge = side * line.HalfWidthCells;
        var reach = MathF.Max(MathF.Abs(p0), MathF.Abs(p1));
        if (reach < line.HalfWidthCells + 0.15f)
            reach = line.HalfWidthCells + 0.75f;
        var limit = ZoneReachCells(line);
        if (reach > limit)
            reach = limit;
        var along0 = Math.Clamp(MathF.Min(Along(x0, y0), Along(x1, y1)), 0f, length);
        var along1 = Math.Clamp(MathF.Max(Along(x0, y0), Along(x1, y1)), 0f, length);
        band = new Band(along0, along1, edge, side * reach, line.X0, line.Y0, ax, ay, px, py, side);
        return true;
    }

    public static List<(Cell Cell, (float X, float Y)[] Polygon)> Pieces(BlockTemplate template)
    {
        var pieces = new List<(Cell, (float, float)[])>();
        var groups = new Dictionary<(int Road, int Side, BuildingUse Use), List<(float Along, float Perp)>>();
        var sample = new Dictionary<(int Road, int Side, BuildingUse Use), Cell>();
        for (var y = 0; y < template.Height; y++)
        {
            for (var x = 0; x < template.Width; x++)
            {
                var cell = template.Get(x, y);
                if (cell.Kind != CellKind.Building)
                    continue;
                if (!TryNearest(template.Roads, x + 0.5f, y + 0.5f, out var index, out var along, out var perp, out var length)
                    || along < -0.05f || along > length + 0.05f
                    || MathF.Abs(perp) <= template.Roads[index].HalfWidthCells + 0.02f)
                {
                    pieces.Add((cell, Square(x, y)));
                    continue;
                }

                var side = Math.Sign(perp);
                if (side == 0)
                    side = 1;
                var key = (index, side, cell.Use);
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<(float, float)>();
                    groups[key] = list;
                    sample[key] = cell;
                }

                list.Add((along, perp));
            }
        }

        foreach (var (key, points) in groups)
        {
            var road = template.Roads[key.Road];
            if (!Basis(road, out _, out var ax, out var ay, out var px, out var py))
            {
                continue;
            }

            var ordered = points.OrderBy(point => point.Along).ToList();
            var columns = new List<(float Along, float Reach)>();
            foreach (var point in ordered)
            {
                var reach = point.Perp * key.Side;
                if (columns.Count == 0 || point.Along - columns[^1].Along > 0.6f)
                    columns.Add((point.Along, reach));
                else
                    columns[^1] = (columns[^1].Along, MathF.Max(columns[^1].Reach, reach));
            }

            var runStart = 0;
            var runReach = columns[0].Reach;
            for (var i = 1; i <= columns.Count; i++)
            {
                var split = i == columns.Count
                    || columns[i].Along - columns[i - 1].Along > 2f
                    || MathF.Abs(columns[i].Reach - runReach) > 0.5f;
                if (!split)
                {
                    runReach = MathF.Max(runReach, columns[i].Reach);
                    continue;
                }

                var edge = key.Side * road.HalfWidthCells;
                var band = new Band(
                    columns[runStart].Along,
                    columns[i - 1].Along,
                    edge,
                    key.Side * runReach,
                    road.X0,
                    road.Y0,
                    ax,
                    ay,
                    px,
                    py,
                    key.Side);
                pieces.Add((sample[key], band.Corners()));
                if (i < columns.Count)
                {
                    runStart = i;
                    runReach = columns[i].Reach;
                }
            }
        }

        return pieces;
    }

    public static void ConnectBuildings(BlockTemplate template, bool[] connected)
    {
        var pending = new List<(int Index, int X, int Y, float Distance, int StepX, int StepY, int Road)>();
        for (var y = 0; y < template.Height; y++)
        {
            for (var x = 0; x < template.Width; x++)
            {
                if (template.Get(x, y).Kind != CellKind.Building)
                    continue;
                if (!TryNearest(template.Roads, x + 0.5f, y + 0.5f, out var index, out var along, out var perp, out var length))
                    continue;
                var road = template.Roads[index];
                var distance = MathF.Abs(perp);
                var half = road.HalfWidthCells;
                if (along < -0.05f || along > length + 0.05f || distance <= half + 0.02f || distance > ZoneReachCells(road) + 0.05f)
                    continue;
                if (!Basis(road, out _, out _, out _, out var px, out var py))
                    continue;
                var stepX = -MathF.Sign(perp) * MathF.Sign(px);
                var stepY = -MathF.Sign(perp) * MathF.Sign(py);
                if (stepX == 0 && stepY == 0)
                    continue;
                pending.Add((template.Index(x, y), x, y, distance, stepX, stepY, index));
            }
        }

        pending.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var cell in pending)
        {
            if (connected[cell.Index])
                continue;
            var road = template.Roads[cell.Road];
            var nx = cell.X + cell.StepX;
            var ny = cell.Y + cell.StepY;
            if (!Frame(road, cell.X + 0.5f, cell.Y + 0.5f, out _, out var perp, out _))
                continue;
            var borders = !template.InBounds(nx, ny);
            if (!borders && Frame(road, nx + 0.5f, ny + 0.5f, out _, out var nextPerp, out _))
            {
                var half = road.HalfWidthCells;
                borders = MathF.Abs(nextPerp) <= half + 0.02f
                    || MathF.Sign(nextPerp) != MathF.Sign(perp)
                    || MathF.Abs(nextPerp) >= cell.Distance - 0.01f;
            }

            if (borders)
            {
                connected[cell.Index] = true;
                continue;
            }

            var neighbor = template.Get(nx, ny);
            var here = template.Get(cell.X, cell.Y);
            if (neighbor.Kind == CellKind.Building && neighbor.Use == here.Use && connected[template.Index(nx, ny)])
                connected[cell.Index] = true;
        }
    }

    public static bool CrossesStamp(BlockTemplate block, TemplateLibrary library, RoadLine line)
    {
        foreach (var cell in CellsCrossed(line))
        {
            if (block.InBounds(cell.X, cell.Y) && StampRules.CellCovered(block, library, cell.X, cell.Y))
                return true;
        }

        return false;
    }

    public static RoadLine Canonical(RoadLine line, int size, MirrorMode mode = MirrorMode.Four)
    {
        if (size < 2)
            return line.Ordered();
        foreach (var symmetry in BlockSymmetry.Symmetries(mode))
        {
            var a = MapVertex(symmetry, line.X0, line.Y0, size);
            var b = MapVertex(symmetry, line.X1, line.Y1, size);
            if (BlockSymmetry.InSectorVertex(a.X, a.Y, size, mode) && BlockSymmetry.InSectorVertex(b.X, b.Y, size, mode))
                return new RoadLine(a.X, a.Y, b.X, b.Y, line.ThicknessMeters, line.DesignId).Ordered();
        }

        return line.Ordered();
    }

    public static IEnumerable<RoadLine> Mirrors(RoadLine line, int size, MirrorMode mode = MirrorMode.Four)
    {
        var seen = new HashSet<(int, int, int, int, int)>();
        foreach (var symmetry in BlockSymmetry.Symmetries(mode))
        {
            var a = MapVertex(symmetry, line.X0, line.Y0, size);
            var b = MapVertex(symmetry, line.X1, line.Y1, size);
            var copy = new RoadLine(a.X, a.Y, b.X, b.Y, line.ThicknessMeters, line.DesignId).Ordered();
            if (!OnVertex(copy.X0, copy.Y0, size, size) || !OnVertex(copy.X1, copy.Y1, size, size))
                continue;
            if (seen.Add(Key(copy)))
                yield return copy;
        }
    }

    public static (int X, int Y, int X2, int Y2, int Thickness) Key(RoadLine line)
    {
        var ordered = line.Ordered();
        return (ordered.X0, ordered.Y0, ordered.X1, ordered.Y1, ThicknessKey(ordered));
    }

    /// <summary>
    /// Joins collinear roads of the same thickness that touch or overlap.
    /// A thinner road on that line is cut back so it stops at the thicker one.
    /// </summary>
    public static RoadLine[] Coalesce(IReadOnlyList<RoadLine> roads)
    {
        var passthrough = new List<RoadLine>();
        var groups = new Dictionary<(int Kind, int Origin), List<Span>>();
        foreach (var road in roads)
        {
            if (!TrySpan(road, out var kind, out var origin, out var lo, out var hi))
            {
                passthrough.Add(road.Ordered());
                continue;
            }

            var key = (kind, origin);
            if (!groups.TryGetValue(key, out var spans))
            {
                spans = new List<Span>();
                groups[key] = spans;
            }

            spans.Add(new Span(lo, hi, ThicknessKey(road), road.ThicknessMeters, road.DesignId));
        }

        var result = new List<RoadLine>(passthrough);
        foreach (var ((kind, origin), spans) in groups)
        {
            var byDesign = new Dictionary<(int Key, string? Design), (float Thickness, string? Design, List<(int Lo, int Hi)> Intervals)>();
            foreach (var span in spans)
            {
                var id = (span.Key, span.DesignId);
                if (!byDesign.TryGetValue(id, out var group))
                    group = (span.Thickness, span.DesignId, new List<(int, int)>());
                group.Intervals.Add((span.Lo, span.Hi));
                byDesign[id] = group;
            }

            var placed = new List<(int Key, List<(int Lo, int Hi)> Intervals)>();
            foreach (var (id, group) in byDesign.OrderByDescending(pair => pair.Key.Key))
            {
                var covered = Merge(group.Intervals);
                var blockers = new List<(int Lo, int Hi)>();
                foreach (var previous in placed)
                {
                    if (previous.Key > id.Key)
                        blockers.AddRange(previous.Intervals);
                }

                foreach (var interval in covered)
                {
                    foreach (var (lo, hi) in Subtract(interval, blockers))
                        result.Add(Build(kind, origin, lo, hi, group.Thickness, group.Design));
                }

                placed.Add((id.Key, covered));
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// Pieces of a line that sit outside any thicker road on the same centerline.
    /// </summary>
    public static RoadLine[] TrimAgainstThicker(RoadLine line, IReadOnlyList<RoadLine> roads)
    {
        if (!TrySpan(line, out var kind, out var origin, out var lo, out var hi))
            return new[] { line.Ordered() };

        var key = ThicknessKey(line);
        var blockers = new List<(int Lo, int Hi)>();
        foreach (var road in roads)
        {
            if (ThicknessKey(road) <= key)
                continue;
            if (!TrySpan(road, out var otherKind, out var otherOrigin, out var otherLo, out var otherHi))
                continue;
            if (otherKind != kind || otherOrigin != origin)
                continue;
            blockers.Add((otherLo, otherHi));
        }

        if (blockers.Count == 0)
            return new[] { line.Ordered() };

        return Subtract((lo, hi), Merge(blockers))
            .Select(span => Build(kind, origin, span.Lo, span.Hi, line.ThicknessMeters, line.DesignId))
            .ToArray();
    }

    /// <summary>True when the point lies on the road ribbon, not in the zone beside it.</summary>
    public static bool OnRoad(RoadLine line, float x, float y)
    {
        if (!Frame(line, x, y, out var along, out var perp, out var length))
            return false;
        if (along < -0.05f || along > length + 0.05f)
            return false;
        return MathF.Abs(perp) <= line.HalfWidthCells + 0.02f;
    }

    public static bool TryRoadAt(IReadOnlyList<RoadLine> roads, float x, float y, out RoadLine line)
    {
        line = default;
        var best = float.MaxValue;
        var found = false;
        foreach (var road in roads)
        {
            if (!Frame(road, x, y, out var along, out var perp, out var length))
                continue;
            if (along < -0.05f || along > length + 0.05f)
                continue;
            var distance = MathF.Abs(perp);
            if (distance > road.HalfWidthCells + 0.02f || distance >= best)
                continue;
            best = distance;
            line = road;
            found = true;
        }

        return found;
    }

    /// <summary>True when the road centerline crosses or lies inside the polygon.</summary>
    public static bool CenterlineCrosses(RoadLine line, (float X, float Y)[] polygon)
    {
        if (polygon.Length < 3)
            return false;
        if (ContainsPoint(polygon, line.X0, line.Y0) || ContainsPoint(polygon, line.X1, line.Y1))
            return true;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            if (SegmentsCross(line.X0, line.Y0, line.X1, line.Y1, a.X, a.Y, b.X, b.Y))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Cuts a road against a zone polygon. Kept pieces are the centerline outside the zone.
    /// </summary>
    public static RoadClip Clip(RoadLine line, (float X, float Y)[] polygon)
    {
        var verts = Vertices(line).ToList();
        if (verts.Count < 2 || polygon.Length < 3)
            return new RoadClip(new[] { line.Ordered() }, Array.Empty<RoadLine>());

        var drop = new bool[verts.Count];
        for (var i = 0; i < verts.Count; i++)
            drop[i] = ContainsPoint(polygon, verts[i].X, verts[i].Y);

        var removed = new bool[verts.Count - 1];
        for (var i = 0; i < removed.Length; i++)
        {
            if (drop[i] || drop[i + 1])
            {
                removed[i] = true;
                continue;
            }

            var step = new RoadLine(verts[i].X, verts[i].Y, verts[i + 1].X, verts[i + 1].Y, line.ThicknessMeters);
            removed[i] = CenterlineCrosses(step, polygon);
        }

        return new RoadClip(Runs(line, verts, removed, false), Runs(line, verts, removed, true));
    }

    public readonly record struct RoadClip(RoadLine[] Kept, RoadLine[] Removed);

    public static bool ContainsPoint((float X, float Y)[] polygon, float x, float y)
    {
        var sign = 0;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
            if (MathF.Abs(cross) <= 1e-4f)
                continue;
            var next = Math.Sign(cross);
            if (sign == 0)
                sign = next;
            else if (next != sign)
                return false;
        }

        return sign != 0;
    }

    private static bool SegmentsCross(
        float x1, float y1, float x2, float y2,
        float x3, float y3, float x4, float y4)
    {
        var d1X = x2 - x1;
        var d1Y = y2 - y1;
        var d2X = x4 - x3;
        var d2Y = y4 - y3;
        var denom = d1X * d2Y - d1Y * d2X;
        if (MathF.Abs(denom) < 1e-5f)
            return false;
        var t = ((x3 - x1) * d2Y - (y3 - y1) * d2X) / denom;
        var u = ((x3 - x1) * d1Y - (y3 - y1) * d1X) / denom;
        return t >= -0.01f && t <= 1.01f && u >= -0.01f && u <= 1.01f;
    }

    private static bool TryNearest(
        IReadOnlyList<RoadLine> roads,
        float x,
        float y,
        out int index,
        out float along,
        out float perp,
        out float length)
    {
        index = -1;
        along = perp = length = 0f;
        var best = float.MaxValue;
        for (var i = 0; i < roads.Count; i++)
        {
            if (!Frame(roads[i], x, y, out var candidateAlong, out var candidatePerp, out var candidateLength))
                continue;
            var clamped = Math.Clamp(candidateAlong, 0f, candidateLength);
            var score = MathF.Abs(candidatePerp) + MathF.Abs(candidateAlong - clamped) * 4f;
            if (score >= best)
                continue;
            best = score;
            index = i;
            along = candidateAlong;
            perp = candidatePerp;
            length = candidateLength;
        }

        return index >= 0;
    }

    private static bool Frame(RoadLine line, float x, float y, out float along, out float perp, out float length)
    {
        along = perp = length = 0f;
        if (!Basis(line, out length, out var ax, out var ay, out var px, out var py))
            return false;
        along = (x - line.X0) * ax + (y - line.Y0) * ay;
        perp = (x - line.X0) * px + (y - line.Y0) * py;
        return true;
    }

    private static bool Basis(RoadLine line, out float length, out float ax, out float ay, out float px, out float py)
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

    private static bool TryVertexAt(RoadLine road, float along, out int x, out int y)
    {
        x = road.X0;
        y = road.Y0;
        var dx = Math.Sign(road.X1 - road.X0);
        var dy = Math.Sign(road.Y1 - road.Y0);
        var steps = Math.Max(Math.Abs(road.X1 - road.X0), Math.Abs(road.Y1 - road.Y0));
        if (steps == 0 || !Basis(road, out var length, out _, out _, out _, out _))
            return false;
        var index = (int)MathF.Round(along / (length / steps));
        index = Math.Clamp(index, 0, steps);
        x = road.X0 + dx * index;
        y = road.Y0 + dy * index;
        return true;
    }

    /// <summary>
    /// Breaks each road where another road meets it, so every piece can be one graph edge.
    /// </summary>
    public static RoadLine[] SplitAtJunctions(IReadOnlyList<RoadLine> roads)
    {
        var result = new List<RoadLine>(roads.Count);
        foreach (var road in roads)
        {
            var ordered = road.Ordered();
            var verts = Vertices(ordered).ToList();
            if (verts.Count < 2)
                continue;
            var cuts = new bool[verts.Count];
            cuts[0] = true;
            cuts[^1] = true;
            for (var i = 1; i < verts.Count - 1; i++)
            {
                if (MeetsAnother(roads, ordered, verts[i].X, verts[i].Y))
                    cuts[i] = true;
            }

            var start = 0;
            for (var i = 1; i < verts.Count; i++)
            {
                if (!cuts[i])
                    continue;
                var a = verts[start];
                var b = verts[i];
                if (a.X != b.X || a.Y != b.Y)
                    result.Add(new RoadLine(a.X, a.Y, b.X, b.Y, ordered.ThicknessMeters, ordered.DesignId).Ordered());
                start = i;
            }
        }

        return result.ToArray();
    }

    private static bool MeetsAnother(IReadOnlyList<RoadLine> roads, RoadLine road, int x, int y)
    {
        var key = Key(road);
        var axis = Axis(road);
        foreach (var other in roads)
        {
            if (Key(other) == key || !OnCenterline(other, x, y))
                continue;
            if (Axis(other) != axis)
                return true;
            if ((other.X0 == x && other.Y0 == y) || (other.X1 == x && other.Y1 == y))
                return true;
        }

        return false;
    }

    private static int Axis(RoadLine line)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        if (dx == 0 && dy == 0)
            return 0;
        if (dy == 0)
            return 1;
        if (dx == 0)
            return 2;
        return Math.Sign(dx) == Math.Sign(dy) ? 4 : 8;
    }

    private static RoadLine[] Runs(RoadLine line, List<(int X, int Y)> verts, bool[] removed, bool wantRemoved)
    {
        var pieces = new List<RoadLine>();
        var i = 0;
        while (i < removed.Length)
        {
            if (removed[i] != wantRemoved)
            {
                i++;
                continue;
            }

            var end = i;
            while (end + 1 < removed.Length && removed[end + 1] == wantRemoved)
                end++;
            var a = verts[i];
            var b = verts[end + 1];
            if (a.X != b.X || a.Y != b.Y)
                pieces.Add(new RoadLine(a.X, a.Y, b.X, b.Y, line.ThicknessMeters, line.DesignId).Ordered());
            i = end + 1;
        }

        return pieces.ToArray();
    }

    private static IEnumerable<(int X, int Y)> Vertices(RoadLine line)
    {
        var dx = Math.Sign(line.X1 - line.X0);
        var dy = Math.Sign(line.Y1 - line.Y0);
        var steps = Math.Max(Math.Abs(line.X1 - line.X0), Math.Abs(line.Y1 - line.Y0));
        for (var i = 0; i <= steps; i++)
            yield return (line.X0 + dx * i, line.Y0 + dy * i);
    }

    private static IEnumerable<GridCell> CellsCrossed(RoadLine line)
    {
        var dx = Math.Sign(line.X1 - line.X0);
        var dy = Math.Sign(line.Y1 - line.Y0);
        var steps = Math.Max(Math.Abs(line.X1 - line.X0), Math.Abs(line.Y1 - line.Y0));
        if (dy == 0)
        {
            var x = Math.Min(line.X0, line.X1);
            for (var i = 0; i < steps; i++)
            {
                yield return new GridCell(x + i, line.Y0 - 1);
                yield return new GridCell(x + i, line.Y0);
            }

            yield break;
        }

        if (dx == 0)
        {
            var y = Math.Min(line.Y0, line.Y1);
            for (var i = 0; i < steps; i++)
            {
                yield return new GridCell(line.X0 - 1, y + i);
                yield return new GridCell(line.X0, y + i);
            }

            yield break;
        }

        for (var i = 0; i < steps; i++)
        {
            var x = line.X0 + dx * i;
            var y = line.Y0 + dy * i;
            yield return new GridCell(dx > 0 ? x : x - 1, dy > 0 ? y : y - 1);
        }
    }

    private static (float X, float Y)[] Square(int x, int y) =>
        new (float, float)[] { (x, y), (x + 1f, y), (x + 1f, y + 1f), (x, y + 1f) };

    private static GridCell MapVertex(int symmetry, int x, int y, int size)
    {
        var mapped = BlockSymmetry.Map(symmetry, x, y, size);
        return new GridCell((int)MathF.Round(mapped.X), (int)MathF.Round(mapped.Y));
    }

    private readonly record struct Span(int Lo, int Hi, int Key, float Thickness, string? DesignId);

    private static int ThicknessKey(RoadLine line) =>
        (int)MathF.Round(line.ThicknessMeters * 100f);

    private static bool TrySpan(RoadLine line, out int kind, out int origin, out int lo, out int hi)
    {
        var ordered = line.Ordered();
        var dx = ordered.X1 - ordered.X0;
        var dy = ordered.Y1 - ordered.Y0;
        kind = 0;
        origin = 0;
        lo = 0;
        hi = 0;
        if (dx == 0 && dy == 0)
            return false;
        if (dy == 0)
        {
            kind = 0;
            origin = ordered.Y0;
            lo = ordered.X0;
            hi = ordered.X1;
            return true;
        }

        if (dx == 0)
        {
            kind = 1;
            origin = ordered.X0;
            lo = ordered.Y0;
            hi = ordered.Y1;
            return true;
        }

        if (dy == dx)
        {
            kind = 2;
            origin = ordered.Y0 - ordered.X0;
            lo = ordered.X0;
            hi = ordered.X1;
            return true;
        }

        if (dy == -dx)
        {
            kind = 3;
            origin = ordered.X0 + ordered.Y0;
            lo = ordered.X0;
            hi = ordered.X1;
            return true;
        }

        return false;
    }

    private static RoadLine Build(int kind, int origin, int lo, int hi, float thickness, string? designId = null) => kind switch
    {
        0 => new RoadLine(lo, origin, hi, origin, thickness, designId),
        1 => new RoadLine(origin, lo, origin, hi, thickness, designId),
        2 => new RoadLine(lo, lo + origin, hi, hi + origin, thickness, designId),
        3 => new RoadLine(lo, origin - lo, hi, origin - hi, thickness, designId),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static List<(int Lo, int Hi)> Merge(List<(int Lo, int Hi)> spans)
    {
        var ordered = spans.OrderBy(span => span.Lo).ThenBy(span => span.Hi).ToList();
        var merged = new List<(int Lo, int Hi)>();
        foreach (var span in ordered)
        {
            if (span.Hi <= span.Lo)
                continue;
            if (merged.Count == 0 || span.Lo > merged[^1].Hi)
                merged.Add(span);
            else
                merged[^1] = (merged[^1].Lo, Math.Max(merged[^1].Hi, span.Hi));
        }

        return merged;
    }

    private static List<(int Lo, int Hi)> Subtract((int Lo, int Hi) span, List<(int Lo, int Hi)> blockers)
    {
        var parts = new List<(int Lo, int Hi)> { span };
        foreach (var block in blockers)
        {
            var next = new List<(int Lo, int Hi)>();
            foreach (var part in parts)
            {
                if (block.Hi <= part.Lo || block.Lo >= part.Hi)
                {
                    next.Add(part);
                    continue;
                }

                if (part.Lo < block.Lo)
                    next.Add((part.Lo, block.Lo));
                if (block.Hi < part.Hi)
                    next.Add((block.Hi, part.Hi));
            }

            parts = next;
        }

        return parts;
    }
}
