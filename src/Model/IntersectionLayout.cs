namespace Megablock;

/// <summary>Sidewalk depth, in cells, on the two sides of a stored road line.</summary>
public readonly record struct SidewalkDepth(float PositivePerpCells, float NegativePerpCells);

public readonly record struct RoadSlice(int Road, float Along0, float Along1);

public readonly record struct RoadPatch(int Road, (float X, float Y)[] Polygon);

public readonly record struct SidewalkCorner(int RoadA, int RoadB, (float X, float Y)[] Polygon);

/// <summary>
/// How a set of straight roads should be drawn through a junction.
/// Ribbons stop before the crossing. The opening is plain asphalt.
/// A sidewalk turns the corner only where both arms have one on that side.
/// A road that runs straight through, in one design, is left whole.
/// </summary>
public static class IntersectionLayout
{
    public static void Plan(
        IReadOnlyList<RoadLine> roads,
        IReadOnlyList<SidewalkDepth>? sidewalks,
        out List<RoadSlice> slices,
        out List<RoadPatch> asphalt,
        out List<SidewalkCorner> corners)
    {
        slices = new List<RoadSlice>(roads.Count);
        asphalt = new List<RoadPatch>();
        corners = new List<SidewalkCorner>();
        if (roads.Count == 0)
            return;

        var cuts = new List<(float Along, float Inset)>[roads.Count];
        for (var i = 0; i < roads.Count; i++)
            cuts[i] = new List<(float, float)>();

        var meetings = new Dictionary<(int X, int Y), List<Arm>>();
        for (var i = 0; i < roads.Count; i++)
        {
            var road = roads[i];
            if (!Basis(road, out var length, out var ax, out var ay, out _, out _))
                continue;
            var steps = Math.Max(Math.Abs(road.X1 - road.X0), Math.Abs(road.Y1 - road.Y0));
            if (steps == 0)
                continue;
            var step = length / steps;
            for (var s = 0; s <= steps; s++)
            {
                var x = road.X0 + Math.Sign(road.X1 - road.X0) * s;
                var y = road.Y0 + Math.Sign(road.Y1 - road.Y0) * s;
                if (!MeetsOtherAxis(roads, i, x, y))
                    continue;
                var key = (x, y);
                if (!meetings.TryGetValue(key, out var arms))
                {
                    arms = new List<Arm>();
                    meetings[key] = arms;
                }

                AddArm(arms, roads, sidewalks, i, s * step, length, ax, ay, x, y, forward: true);
                AddArm(arms, roads, sidewalks, i, s * step, length, ax, ay, x, y, forward: false);
            }
        }

        foreach (var arms in meetings.Values)
        {
            if (arms.Count < 2)
                continue;
            MarkThrough(arms);
            for (var n = 0; n < arms.Count; n++)
            {
                var arm = arms[n];
                if (arm.Through)
                    continue;
                var inset = Math.Min(Inset(arm, arms), arm.Forward ? arm.Length - arm.Along : arm.Along);
                if (inset < 0.02f)
                    continue;
                arm.InsetUsed = inset;
                arms[n] = arm;
                cuts[arm.Road].Add((arm.Along, inset));
                asphalt.Add(new RoadPatch(arm.Road, AsphaltQuad(roads[arm.Road], arm, inset)));
            }

            AddCorners(arms, corners);
        }

        for (var i = 0; i < roads.Count; i++)
        {
            if (!Basis(roads[i], out var length, out _, out _, out _, out _))
                continue;
            var marks = cuts[i].OrderBy(cut => cut.Along).ToList();
            var cursor = 0f;
            foreach (var cut in marks)
            {
                var end = cut.Along - cut.Inset;
                if (end - cursor > 0.05f)
                    slices.Add(new RoadSlice(i, cursor, end));
                cursor = Math.Max(cursor, cut.Along + cut.Inset);
            }

            if (length - cursor > 0.05f)
                slices.Add(new RoadSlice(i, cursor, length));
        }
    }

    private static void AddArm(
        List<Arm> arms,
        IReadOnlyList<RoadLine> roads,
        IReadOnlyList<SidewalkDepth>? sidewalks,
        int index,
        float along,
        float length,
        float ax,
        float ay,
        float x,
        float y,
        bool forward)
    {
        if (forward && along >= length - 0.01f)
            return;
        if (!forward && along <= 0.01f)
            return;
        foreach (var existing in arms)
        {
            if (existing.Road == index && existing.Forward == forward)
                return;
        }

        var dress = sidewalks != null && index < sidewalks.Count ? sidewalks[index] : default;
        var dirX = forward ? ax : -ax;
        var dirY = forward ? ay : -ay;
        arms.Add(new Arm(
            index,
            along,
            length,
            dirX,
            dirY,
            roads[index].HalfWidthCells,
            AxisOf(dirX, dirY),
            roads[index].DesignId ?? "",
            forward,
            x,
            y,
            forward ? dress.PositivePerpCells : dress.NegativePerpCells,
            forward ? dress.NegativePerpCells : dress.PositivePerpCells));
    }

    private static bool MeetsOtherAxis(IReadOnlyList<RoadLine> roads, int index, int x, int y)
    {
        var axis = AxisOf(roads[index]);
        for (var other = 0; other < roads.Count; other++)
        {
            if (other == index || AxisOf(roads[other]) == axis)
                continue;
            if (RoadPattern.OnCenterline(roads[other], x, y))
                return true;
        }

        return false;
    }

    private static void MarkThrough(List<Arm> arms)
    {
        var pairA = -1;
        var pairB = -1;
        var pairs = 0;
        for (var i = 0; i < arms.Count; i++)
        {
            for (var j = i + 1; j < arms.Count; j++)
            {
                var a = arms[i];
                var b = arms[j];
                if (a.Axis != b.Axis || a.Design != b.Design)
                    continue;
                if (Math.Abs(a.Half - b.Half) > 0.05f)
                    continue;
                if (a.DirX * b.DirX + a.DirY * b.DirY > -0.99f)
                    continue;
                pairs++;
                pairA = i;
                pairB = j;
            }
        }

        if (pairs != 1)
            return;
        var first = arms[pairA];
        var second = arms[pairB];
        first.Through = true;
        second.Through = true;
        arms[pairA] = first;
        arms[pairB] = second;
    }

    private static float Inset(Arm arm, List<Arm> arms)
    {
        var inset = 0f;
        foreach (var other in arms)
        {
            if (other.Road == arm.Road)
                continue;
            var sin = Math.Abs(arm.DirX * other.DirY - arm.DirY * other.DirX);
            if (sin < 0.2f)
                continue;
            var cos = Math.Abs(arm.DirX * other.DirX + arm.DirY * other.DirY);
            inset = Math.Max(inset, (other.Half + arm.Half * cos) / sin);
        }

        return inset;
    }

    private static (float X, float Y)[] AsphaltQuad(RoadLine road, Arm arm, float inset)
    {
        Basis(road, out _, out var ax, out var ay, out var px, out var py);
        var along0 = arm.Along;
        var along1 = arm.Forward ? arm.Along + inset : arm.Along - inset;
        var half = arm.Half;
        return new[]
        {
            At(road, along0, half, ax, ay, px, py),
            At(road, along1, half, ax, ay, px, py),
            At(road, along1, -half, ax, ay, px, py),
            At(road, along0, -half, ax, ay, px, py),
        };
    }

    private static void AddCorners(List<Arm> arms, List<SidewalkCorner> corners)
    {
        if (arms.Count < 2)
            return;
        var ordered = arms.ToList();
        ordered.Sort((a, b) => MathF.Atan2(a.DirY, a.DirX).CompareTo(MathF.Atan2(b.DirY, b.DirX)));
        for (var i = 0; i < ordered.Count; i++)
        {
            var a = ordered[i];
            var b = ordered[(i + 1) % ordered.Count];
            if (a.InsetUsed < 0.02f || b.InsetUsed < 0.02f)
                continue;
            if (a.LeftSidewalk < 0.02f || b.RightSidewalk < 0.02f)
                continue;
            var gap = CornerGap(a, b);
            if (gap < 0.2f || gap > 3.4f)
                continue;
            var polygon = Corner(a, b);
            if (polygon != null)
                corners.Add(new SidewalkCorner(a.Road, b.Road, polygon));
        }
    }

    private static float CornerGap(Arm a, Arm b)
    {
        var from = MathF.Atan2(a.DirY, a.DirX);
        var to = MathF.Atan2(b.DirY, b.DirX);
        var gap = to - from;
        if (gap < 0f)
            gap += MathF.Tau;
        return gap;
    }

    private static (float X, float Y)[]? Corner(Arm a, Arm b)
    {
        var centerA = (a.X + a.DirX * a.InsetUsed, a.Y + a.DirY * a.InsetUsed);
        var centerB = (b.X + b.DirX * b.InsetUsed, b.Y + b.DirY * b.InsetUsed);
        var perpA = (-a.DirY, a.DirX);
        var perpB = (-b.DirY, b.DirX);
        var outerA = Add(centerA, perpA, a.Half);
        var innerA = Add(centerA, perpA, Math.Max(0f, a.Half - a.LeftSidewalk));
        var outerB = Add(centerB, perpB, -b.Half);
        var innerB = Add(centerB, perpB, -Math.Max(0f, b.Half - b.RightSidewalk));
        if (!LineHit(innerA, (a.DirX, a.DirY), innerB, (b.DirX, b.DirY), out var hit))
            return new[] { outerA, innerA, innerB, outerB };
        return new[] { outerA, innerA, hit, innerB, outerB };
    }

    private static bool LineHit(
        (float X, float Y) originA,
        (float X, float Y) dirA,
        (float X, float Y) originB,
        (float X, float Y) dirB,
        out (float X, float Y) hit)
    {
        hit = default;
        var cross = dirA.X * dirB.Y - dirA.Y * dirB.X;
        if (Math.Abs(cross) < 1e-4f)
            return false;
        var dx = originB.X - originA.X;
        var dy = originB.Y - originA.Y;
        var t = (dx * dirB.Y - dy * dirB.X) / cross;
        hit = (originA.X + dirA.X * t, originA.Y + dirA.Y * t);
        return true;
    }

    private static (float X, float Y) Add((float X, float Y) origin, (float X, float Y) dir, float distance) =>
        (origin.X + dir.X * distance, origin.Y + dir.Y * distance);

    private static (float X, float Y) At(RoadLine road, float along, float perp, float ax, float ay, float px, float py) =>
        (road.X0 + ax * along + px * perp, road.Y0 + ay * along + py * perp);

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

    private static int AxisOf(RoadLine line) => AxisOf(line.X1 - line.X0, line.Y1 - line.Y0);

    private static int AxisOf(float dx, float dy)
    {
        if (Math.Abs(dx) < 1e-4f && Math.Abs(dy) < 1e-4f)
            return 0;
        if (Math.Abs(dy) < 1e-4f)
            return 1;
        if (Math.Abs(dx) < 1e-4f)
            return 2;
        return Math.Sign(dx) == Math.Sign(dy) ? 4 : 8;
    }

    private struct Arm
    {
        public Arm(
            int road,
            float along,
            float length,
            float dirX,
            float dirY,
            float half,
            int axis,
            string design,
            bool forward,
            float x,
            float y,
            float leftSidewalk,
            float rightSidewalk)
        {
            Road = road;
            Along = along;
            Length = length;
            DirX = dirX;
            DirY = dirY;
            Half = half;
            Axis = axis;
            Design = design;
            Forward = forward;
            LeftSidewalk = leftSidewalk;
            RightSidewalk = rightSidewalk;
            X = x;
            Y = y;
            InsetUsed = 0;
        }

        public int Road;
        public float Along;
        public float Length;
        public float DirX;
        public float DirY;
        public float Half;
        public int Axis;
        public string Design;
        public bool Forward;
        public bool Through;
        public float LeftSidewalk;
        public float RightSidewalk;
        public float X;
        public float Y;
        public float InsetUsed;
    }
}
