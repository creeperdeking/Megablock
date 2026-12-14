namespace Megablock;

/// <summary>Sidewalk depth, in cells, on the two sides of a stored road line.</summary>
public readonly record struct SidewalkDepth(float PositivePerpCells, float NegativePerpCells);

public readonly record struct RoadSlice(
    int Road,
    float Along0,
    float Along1,
    float Pos0,
    float Neg0,
    float Pos1,
    float Neg1,
    float NearAcross = float.NaN,
    float FarAcross = float.NaN)
{
    public RoadSlice(int road, float along0, float along1)
        : this(road, along0, along1, along0, along0, along1, along1)
    {
    }

    /// <summary>
    /// A triangle of picture between the two curb corners, drawn with the road's own
    /// across and along so the markings stay round. The long edge is <see cref="NearAcross"/>.
    /// </summary>
    public bool IsShoulder => !float.IsNaN(NearAcross);
}

public readonly record struct RoadPatch(int Road, (float X, float Y)[] Polygon, int Also = -1, bool Apron = false, bool Cover = false);

public readonly record struct SidewalkCorner(int RoadA, int RoadB, (float X, float Y)[] Polygon);

/// <summary>
/// How a set of straight roads should be drawn through a junction.
/// Three or more roads that all end here share one asphalt mouth. The picture on
/// each arm stops where its whole carriageway has cleared the other roads, so the
/// markings do not run across another carriageway.
/// A crossing of two roads cuts each arm on a square line, past the other road's corners,
/// so the pattern is not sheared and does not cover the carriageway. Plain asphalt fills from that line through the middle.
/// Two roads that only meet at an elbow keep a square pattern too; the wedge past the square end is plain asphalt.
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

        var seams = new List<Seam>[roads.Count];
        var caps = new Cap[roads.Count];
        for (var i = 0; i < roads.Count; i++)
            seams[i] = new List<Seam>();

        foreach (var arms in meetings.Values)
        {
            if (arms.Count < 2)
                continue;
            MarkThrough(arms);
            if (arms.Count >= 3 && !arms.Exists(arm => arm.Through) && TryPaveMouth(arms, roads, slices, asphalt, seams))
            {
                AddCorners(arms, corners);
                continue;
            }

            var cutAny = false;
            for (var n = 0; n < arms.Count; n++)
            {
                var arm = arms[n];
                if (arm.Through)
                    continue;
                if (arms.Count == 2)
                {
                    if (TryExtend(arm, arms, roads, out var extPos, out var extNeg))
                        RememberExtension(caps, arm, extPos, extNeg);
                    continue;
                }
                if (!ClipArm(arm, arms, roads, out var pos, out var neg, out var posCurb, out var negCurb))
                    continue;
                var outer = arm.Forward ? Math.Max(pos, neg) : Math.Min(pos, neg);
                if (Math.Abs(pos - neg) > 0.05f)
                {
                    pos = neg = outer;
                    posCurb = negCurb = outer;
                }

                var cleared = PastOtherCorners(arm, arms, roads, outer);
                pos = neg = posCurb = negCurb = cleared;
                AddApron(asphalt, roads[arm.Road], arm.Road, arm.Along, cleared, arm.Half);

                arm.PosOuter = pos;
                arm.NegOuter = neg;
                arm.PosCurb = posCurb;
                arm.NegCurb = negCurb;
                arm.HasCut = true;
                arm.InsetUsed = Math.Max(Math.Abs(pos - arm.Along), Math.Abs(neg - arm.Along));
                arms[n] = arm;
                AddSeam(seams[arm.Road], arm, pos, neg);
                cutAny = true;
            }

            if (cutAny)
            {
                var opening = Opening(roads, arms);
                if (opening.Polygon.Length >= 3)
                    asphalt.Add(opening);
            }

            AddCorners(arms, corners);
        }

        for (var i = 0; i < roads.Count; i++)
        {
            if (!Basis(roads[i], out var length, out _, out _, out _, out _))
                continue;
            Emit(slices, asphalt, roads[i], i, length, seams[i], caps[i]);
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

    private static bool ClipArm(
        Arm arm,
        List<Arm> arms,
        IReadOnlyList<RoadLine> roads,
        out float pos,
        out float neg,
        out float posCurb,
        out float negCurb)
    {
        pos = neg = posCurb = negCurb = arm.Along;
        var continues = false;
        foreach (var peer in arms)
        {
            if (peer.Road == arm.Road && peer.Forward != arm.Forward)
            {
                continues = true;
                break;
            }
        }

        var gotPos = false;
        var gotNeg = false;
        var gotPosCurb = false;
        var gotNegCurb = false;
        var seen = new HashSet<int>();
        foreach (var other in arms)
        {
            if (other.Road == arm.Road || !seen.Add(other.Road))
                continue;
            var otherForward = false;
            var otherBackward = false;
            foreach (var peer in arms)
            {
                if (peer.Road != other.Road)
                    continue;
                if (peer.Forward)
                    otherForward = true;
                else
                    otherBackward = true;
            }

            var allowBehind = !continues;
            var posSidewalk = arm.Forward ? arm.LeftSidewalk : arm.RightSidewalk;
            var negSidewalk = arm.Forward ? arm.RightSidewalk : arm.LeftSidewalk;
            Take(arm.Half, ref pos, ref gotPos);
            Take(-arm.Half, ref neg, ref gotNeg);
            Take(Math.Max(0f, arm.Half - posSidewalk), ref posCurb, ref gotPosCurb);
            Take(-Math.Max(0f, arm.Half - negSidewalk), ref negCurb, ref gotNegCurb);

            void Take(float side, ref float station, ref bool got)
            {
                if (!TrySide(arm, roads[arm.Road], roads[other.Road], other.Half, side, allowBehind, otherForward, otherBackward, out var hit))
                    return;
                if (!got || (arm.Forward ? hit > station : hit < station))
                    station = hit;
                got = true;
            }
        }

        if (!gotPos && !gotNeg)
            return false;
        if (!gotPos)
            pos = neg;
        if (!gotNeg)
            neg = pos;
        if (!gotPosCurb)
            posCurb = pos;
        if (!gotNegCurb)
            negCurb = neg;
        const float overlap = 0.03f;
        var slack = Math.Max(arm.Half * 2f, 1f);
        if (arm.Forward)
        {
            pos = Math.Clamp(pos - overlap, arm.Along - slack, arm.Length);
            neg = Math.Clamp(neg - overlap, arm.Along - slack, arm.Length);
            posCurb = Math.Clamp(posCurb - overlap, arm.Along - slack, arm.Length);
            negCurb = Math.Clamp(negCurb - overlap, arm.Along - slack, arm.Length);
        }
        else
        {
            pos = Math.Clamp(pos + overlap, -slack, arm.Along + slack);
            neg = Math.Clamp(neg + overlap, -slack, arm.Along + slack);
            posCurb = Math.Clamp(posCurb + overlap, -slack, arm.Along + slack);
            negCurb = Math.Clamp(negCurb + overlap, -slack, arm.Along + slack);
        }

        return Math.Max(Math.Abs(pos - arm.Along), Math.Abs(neg - arm.Along)) >= 0.02f;
    }

    /// <summary>
    /// A square cut on the centerline can still leave the other road's corner inside
    /// this carriageway. Move the cut out until those corners are on the asphalt side.
    /// </summary>
    private static float PastOtherCorners(Arm arm, List<Arm> arms, IReadOnlyList<RoadLine> roads, float station)
    {
        var road = roads[arm.Road];
        if (!Basis(road, out var length, out var ax, out var ay, out var px, out var py))
            return station;
        var best = station;
        var seen = new HashSet<int>();
        foreach (var other in arms)
        {
            if (other.Road == arm.Road || !seen.Add(other.Road))
                continue;
            foreach (var corner in RoadGeometry.Corners(roads[other.Road]))
            {
                var along = (corner.X - road.X0) * ax + (corner.Y - road.Y0) * ay;
                var across = (corner.X - road.X0) * px + (corner.Y - road.Y0) * py;
                if (Math.Abs(across) > arm.Half + 0.02f || along < -0.02f || along > length + 0.02f)
                    continue;
                var outward = arm.Forward ? along - arm.Along : arm.Along - along;
                if (outward < 0.02f || outward > Math.Max(arm.Half, other.Half) * 4f)
                    continue;
                if (arm.Forward ? along > best : along < best)
                    best = along;
            }
        }

        if (Math.Abs(best - station) < 0.001f)
            return station;
        const float margin = 0.08f;
        return arm.Forward ? Math.Min(length, best + margin) : Math.Max(0f, best - margin);
    }

    private static void AddApron(List<RoadPatch> asphalt, RoadLine road, int index, float along, float outer, float half)
    {
        if (!Basis(road, out var length, out var ax, out var ay, out var px, out var py))
            return;
        var away = outer >= along ? 1f : -1f;
        var near = Math.Clamp(along - away * 0.04f, 0f, length);
        var far = Math.Clamp(outer + away * 0.04f, 0f, length);
        if (Math.Abs(far - near) < 0.02f)
            return;
        var start = Math.Min(near, far);
        var end = Math.Max(near, far);
        (float X, float Y) At(float station, float side) =>
            (road.X0 + ax * station + px * side, road.Y0 + ay * station + py * side);
        asphalt.Add(new RoadPatch(index, new[]
        {
            At(start, half),
            At(end, half),
            At(end, -half),
            At(start, -half),
        }, Apron: true));
    }

    /// <summary>
    /// One paved mouth for a fork. The vertices are the curb corners where neighbouring
    /// edges meet, and each arm's picture stops on the line between its two corners.
    /// </summary>
    private static bool TryPaveMouth(
        List<Arm> arms,
        IReadOnlyList<RoadLine> roads,
        List<RoadSlice> slices,
        List<RoadPatch> asphalt,
        List<Seam>[] seams)
    {
        var order = new List<int>(arms.Count);
        for (var i = 0; i < arms.Count; i++)
            order.Add(i);
        order.Sort((a, b) => MathF.Atan2(arms[a].DirY, arms[a].DirX).CompareTo(MathF.Atan2(arms[b].DirY, arms[b].DirX)));
        var seen = new HashSet<int>();
        foreach (var index in order)
        {
            if (!seen.Add(arms[index].Road))
                return false;
        }

        var hits = new List<(float Outward, float Side)>[arms.Count];
        for (var i = 0; i < arms.Count; i++)
            hits[i] = new List<(float, float)>();
        var polygon = new (float X, float Y)[order.Count];
        for (var i = 0; i < order.Count; i++)
        {
            var a = order[i];
            var b = order[(i + 1) % order.Count];
            if (!TryCurbReturn(arms[a], arms[b], out var outwardA, out var outwardB, out var sideA, out var sideB, out var point))
                return false;
            polygon[i] = point;
            hits[a].Add((outwardA, sideA));
            hits[b].Add((outwardB, sideB));
        }

        for (var i = 0; i < polygon.Length; i++)
        {
            var next = polygon[(i + 1) % polygon.Length];
            var dx = next.X - polygon[i].X;
            var dy = next.Y - polygon[i].Y;
            if (dx * dx + dy * dy < 0.04f)
                return false;
        }

        for (var n = 0; n < arms.Count; n++)
        {
            if (hits[n].Count != 2)
                return false;
        }

        for (var n = 0; n < arms.Count; n++)
        {
            var arm = arms[n];
            var first = hits[n][0];
            var second = hits[n][1];
            var farHit = first.Outward >= second.Outward ? first : second;
            var nearHit = first.Outward >= second.Outward ? second : first;
            // The whole cross-section has left every neighbouring carriageway only at the
            // further curb. Picture before that still lies on another road, so it stays asphalt.
            var cleared = Absolute(arm, farHit.Outward + 0.06f);
            arm.PosOuter = arm.NegOuter = arm.PosCurb = arm.NegCurb = cleared;
            PutCurb(ref arm, farHit.Side, farHit.Outward);
            PutCurb(ref arm, nearHit.Side, nearHit.Outward);
            arm.HasCut = true;
            arm.InsetUsed = farHit.Outward;
            arms[n] = arm;
            AddSeam(seams[arm.Road], arm, cleared, cleared);
            AddApron(asphalt, roads[arm.Road], arm.Road, arm.Along, cleared, arm.Half);
        }

        asphalt.Add(new RoadPatch(order[0] >= 0 ? arms[order[0]].Road : arms[0].Road, polygon, arms[order[1]].Road, Cover: true));
        return true;
    }

    private static void PutCurb(ref Arm arm, float side, float outward)
    {
        var station = Absolute(arm, outward);
        if (arm.Forward == side > 0f)
            arm.PosOuter = arm.PosCurb = station;
        else
            arm.NegOuter = arm.NegCurb = station;
    }

    private static float Absolute(Arm arm, float outward) =>
        Math.Clamp(arm.Forward ? arm.Along + outward : arm.Along - outward, 0f, arm.Length);

    private static bool TryCurbReturn(
        Arm a,
        Arm b,
        out float outwardA,
        out float outwardB,
        out float sideA,
        out float sideB,
        out (float X, float Y) point)
    {
        outwardA = outwardB = sideA = sideB = 0f;
        point = default;
        var pax = -a.DirY;
        var pay = a.DirX;
        var pbx = -b.DirY;
        var pby = b.DirX;
        var best = float.MaxValue;
        var found = false;
        foreach (var s1 in new[] { 1f, -1f })
        {
            foreach (var s2 in new[] { 1f, -1f })
            {
                var rhsX = s2 * b.Half * pbx - s1 * a.Half * pax;
                var rhsY = s2 * b.Half * pby - s1 * a.Half * pay;
                var det = a.DirX * -b.DirY - -b.DirX * a.DirY;
                if (Math.Abs(det) < 1e-4f)
                    continue;
                var t = (rhsX * -b.DirY - -b.DirX * rhsY) / det;
                var u = (a.DirX * rhsY - a.DirY * rhsX) / det;
                if (t < 0.05f || u < 0.05f || t > a.Half * 8f || u > b.Half * 8f || t + u >= best)
                    continue;
                best = t + u;
                outwardA = t;
                outwardB = u;
                sideA = s1;
                sideB = s2;
                point = (a.X + t * a.DirX + s1 * a.Half * pax, a.Y + t * a.DirY + s1 * a.Half * pay);
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Where one edge of this arm meets the other road's curb. Each edge is
    /// clipped on its own, so a fork still stops when the two neighbours
    /// cross opposite sides.
    /// </summary>
    private static bool TrySide(
        Arm arm,
        RoadLine road,
        RoadLine other,
        float otherHalf,
        float side,
        bool allowBehind,
        bool otherForward,
        bool otherBackward,
        out float along)
    {
        along = arm.Along;
        if (!Basis(road, out _, out var ax, out var ay, out var px, out var py))
            return false;
        if (!Basis(other, out _, out var ox, out var oy, out var qx, out var qy))
            return false;
        if (Math.Abs(arm.DirX * oy - arm.DirY * ox) < 0.2f || otherHalf < 0.02f)
            return false;
        var facing = arm.DirX * qx + arm.DirY * qy;
        if (Math.Abs(facing) < 1e-4f)
            return false;
        return TryEdge(arm, ax, ay, px, py, side, qx, qy, ox, oy, otherHalf, Math.Sign(facing), allowBehind, otherForward, otherBackward, out along);
    }

    private static bool TryEdge(
        Arm arm,
        float ax,
        float ay,
        float px,
        float py,
        float side,
        float qx,
        float qy,
        float ox,
        float oy,
        float otherHalf,
        float facingSign,
        bool allowBehind,
        bool otherForward,
        bool otherBackward,
        out float along)
    {
        along = arm.Along;
        if (Hit(facingSign, out var facingAlong, out var facingOut, out var facingOn) && facingOn && facingOut >= -0.02f)
        {
            along = facingAlong;
            return true;
        }

        if (Hit(-facingSign, out var oppositeAlong, out var oppositeOut, out var oppositeOn) && oppositeOn && oppositeOut >= -0.02f)
        {
            along = oppositeAlong;
            return true;
        }

        if (allowBehind && Hit(facingSign, out facingAlong, out facingOut, out facingOn) && facingOn && facingOut >= -Math.Max(arm.Half, otherHalf) * 3f)
        {
            along = facingAlong;
            return true;
        }

        return false;

        bool Hit(float sign, out float station, out float outward, out bool onRoad)
        {
            station = arm.Along;
            outward = 0f;
            onRoad = false;
            var edgeX = arm.X + qx * otherHalf * sign;
            var edgeY = arm.Y + qy * otherHalf * sign;
            var originX = arm.X + px * side;
            var originY = arm.Y + py * side;
            var cross = ax * oy - ay * ox;
            if (Math.Abs(cross) < 1e-5f)
                return false;
            var t = ((edgeX - originX) * oy - (edgeY - originY) * ox) / cross;
            var s = ((edgeX - originX) * ay - (edgeY - originY) * ax) / cross;
            station = arm.Along + t;
            outward = arm.Forward ? t : -t;
            var shoulder = otherHalf + 0.08f;
            onRoad = (otherForward && s >= -shoulder) || (otherBackward && s <= shoulder);
            return true;
        }
    }

    private static void AddSeam(List<Seam> seams, Arm arm, float pos, float neg)
    {
        var at = -1;
        for (var i = 0; i < seams.Count; i++)
        {
            if (Math.Abs(seams[i].At - arm.Along) < 0.02f)
            {
                at = i;
                break;
            }
        }

        var seam = at < 0 ? new Seam(arm.Along) : seams[at];
        if (arm.Forward)
        {
            seam.HasFore = true;
            seam.ForePos = pos;
            seam.ForeNeg = neg;
        }
        else
        {
            seam.HasBack = true;
            seam.BackPos = pos;
            seam.BackNeg = neg;
        }

        if (at < 0)
            seams.Add(seam);
        else
            seams[at] = seam;
    }

    private static void RememberExtension(Cap[] caps, Arm arm, float pos, float neg)
    {
        var cap = caps[arm.Road];
        if (arm.Forward)
        {
            if (!cap.HasStart || pos < cap.StartPos)
                cap.StartPos = pos;
            if (!cap.HasStart || neg < cap.StartNeg)
                cap.StartNeg = neg;
            cap.HasStart = true;
        }
        else
        {
            if (!cap.HasEnd || pos > cap.EndPos)
                cap.EndPos = pos;
            if (!cap.HasEnd || neg > cap.EndNeg)
                cap.EndNeg = neg;
            cap.HasEnd = true;
        }

        caps[arm.Road] = cap;
    }

    /// <summary>
    /// Carry an elbow past its recorded end until both edges meet the other curb.
    /// Stopping on the square end leaves the wedge between the two caps empty.
    /// </summary>
    private static bool TryExtend(Arm arm, List<Arm> arms, IReadOnlyList<RoadLine> roads, out float pos, out float neg)
    {
        pos = neg = arm.Along;
        var gotPos = false;
        var gotNeg = false;
        foreach (var other in arms)
        {
            if (other.Road == arm.Road)
                continue;
            var otherForward = false;
            var otherBackward = false;
            foreach (var peer in arms)
            {
                if (peer.Road != other.Road)
                    continue;
                if (peer.Forward)
                    otherForward = true;
                else
                    otherBackward = true;
            }

            if (otherForward && otherBackward)
                continue;
            if (!Basis(roads[arm.Road], out _, out var ax, out var ay, out var px, out var py))
                return false;
            if (!Basis(roads[other.Road], out _, out var ox, out var oy, out var qx, out var qy))
                continue;
            if (Math.Abs(arm.DirX * oy - arm.DirY * ox) < 0.2f || other.Half < 0.02f)
                continue;
            if (!PastCurb(arm, ax, ay, px, py, arm.Half, qx, qy, ox, oy, other.Half, out var nextPos))
                continue;
            if (!PastCurb(arm, ax, ay, px, py, -arm.Half, qx, qy, ox, oy, other.Half, out var nextNeg))
                continue;
            if (!gotPos || Further(arm, nextPos, pos))
                pos = nextPos;
            if (!gotNeg || Further(arm, nextNeg, neg))
                neg = nextNeg;
            gotPos = true;
            gotNeg = true;
        }

        if (!gotPos || !gotNeg)
            return false;
        const float overlap = 0.04f;
        if (arm.Forward)
        {
            pos -= overlap;
            neg -= overlap;
        }
        else
        {
            pos += overlap;
            neg += overlap;
        }

        return true;
    }

    private static bool Further(Arm arm, float candidate, float current) =>
        arm.Forward ? candidate < current : candidate > current;

    private static bool PastCurb(
        Arm arm,
        float ax,
        float ay,
        float px,
        float py,
        float side,
        float qx,
        float qy,
        float ox,
        float oy,
        float otherHalf,
        out float station)
    {
        station = arm.Along;
        var found = false;
        var reach = (Math.Abs(arm.Half) + otherHalf) * 4f;
        var originX = arm.X + px * side;
        var originY = arm.Y + py * side;
        var originOffset = (originX - arm.X) * -oy + (originY - arm.Y) * ox;
        if (Math.Abs(originOffset) > otherHalf + 0.08f)
            return false;
        foreach (var sign in new[] { 1f, -1f })
        {
            var edgeX = arm.X + qx * otherHalf * sign;
            var edgeY = arm.Y + qy * otherHalf * sign;
            var cross = ax * oy - ay * ox;
            if (Math.Abs(cross) < 1e-5f)
                continue;
            var t = ((edgeX - originX) * oy - (edgeY - originY) * ox) / cross;
            var s = ((edgeX - originX) * ay - (edgeY - originY) * ax) / cross;
            var along = arm.Along + t;
            if (Math.Abs(along - arm.Along) > reach || Math.Abs(s) > reach)
                continue;
            var past = arm.Forward ? along < arm.Along - 0.02f : along > arm.Along + 0.02f;
            if (!past)
                continue;
            if (!found || (arm.Forward ? along > station : along < station))
                station = along;
            found = true;
        }

        return found;
    }

    private static void Emit(List<RoadSlice> slices, List<RoadPatch> asphalt, RoadLine road, int index, float length, List<Seam> seams, Cap cap)
    {
        var ordered = seams.OrderBy(seam => seam.At).ToList();
        var startPos = cap.HasStart ? cap.StartPos : 0f;
        var startNeg = cap.HasStart ? cap.StartNeg : 0f;
        var drawing = true;
        foreach (var seam in ordered)
        {
            if (drawing && seam.HasBack && seam.BackPos > startPos + 0.02f && seam.BackNeg > startNeg + 0.02f)
            {
                AddDrawn(slices, asphalt, road, index, startPos, startNeg, seam.BackPos, seam.BackNeg, length);
                drawing = false;
            }

            if (!seam.HasFore)
                continue;
            startPos = seam.ForePos;
            startNeg = seam.ForeNeg;
            drawing = true;
        }

        var endPos = cap.HasEnd ? cap.EndPos : length;
        var endNeg = cap.HasEnd ? cap.EndNeg : length;
        if (drawing && endPos > startPos + 0.02f && endNeg > startNeg + 0.02f)
            AddDrawn(slices, asphalt, road, index, startPos, startNeg, endPos, endNeg, length);
    }

    /// <summary>
    /// The picture is drawn on a rectangle, where both edges of the road exist.
    /// A miter leaves a triangle past that rectangle; that triangle is plain asphalt,
    /// so the markings are not stretched across it.
    /// </summary>
    private static void AddDrawn(
        List<RoadSlice> slices,
        List<RoadPatch> asphalt,
        RoadLine road,
        int index,
        float pos0,
        float neg0,
        float pos1,
        float neg1,
        float length)
    {
        if (!Basis(road, out _, out var ax, out var ay, out var px, out var py))
            return;
        var half = road.HalfWidthCells;
        var posLo = Math.Min(pos0, pos1);
        var posHi = Math.Max(pos0, pos1);
        var negLo = Math.Min(neg0, neg1);
        var negHi = Math.Max(neg0, neg1);
        var lo = Math.Max(posLo, negLo);
        var hi = Math.Min(posHi, negHi);
        var texLo = Math.Max(lo, 0f);
        var texHi = Math.Min(hi, length);
        if (texHi > texLo + 0.02f)
            slices.Add(new RoadSlice(index, texLo, texHi));

        (float X, float Y) At(float along, float side) =>
            (road.X0 + ax * along + px * side, road.Y0 + ay * along + py * side);
        void Triangle(float aAlong, float aSide, float bAlong, float bSide, float cAlong, float cSide) =>
            asphalt.Add(new RoadPatch(index, new[] { At(aAlong, aSide), At(bAlong, bSide), At(cAlong, cSide) }, Apron: true));

        if (posLo < texLo - 0.02f)
            Triangle(posLo, half, texLo, half, texLo, -half);
        if (negLo < texLo - 0.02f)
            Triangle(negLo, -half, texLo, -half, texLo, half);
        if (posHi > texHi + 0.02f)
            Triangle(posHi, half, texHi, half, texHi, -half);
        if (negHi > texHi + 0.02f)
            Triangle(negHi, -half, texHi, -half, texHi, half);
    }

    private static RoadPatch Opening(IReadOnlyList<RoadLine> roads, List<Arm> arms)
    {
        var owner = -1;
        var also = -1;
        var reach = 4f;
        foreach (var arm in arms)
        {
            reach = Math.Max(reach, Math.Max(1f, arm.Half) * 16f);
            if (!arm.Through && owner < 0)
                owner = arm.Road;
            else if (owner >= 0 && arm.Road != owner && also < 0)
                also = arm.Road;
        }

        if (owner < 0)
            owner = arms[0].Road;
        if (also < 0)
        {
            foreach (var arm in arms)
            {
                if (arm.Road == owner)
                    continue;
                also = arm.Road;
                break;
            }
        }

        var junction = (arms[0].X, arms[0].Y);
        var polygon = new List<(float X, float Y)>
        {
            (junction.X - reach, junction.Y - reach),
            (junction.X + reach, junction.Y - reach),
            (junction.X + reach, junction.Y + reach),
            (junction.X - reach, junction.Y + reach),
        };
        var seen = new HashSet<int>();
        foreach (var arm in arms)
        {
            if (!seen.Add(arm.Road))
                continue;
            if (!Basis(roads[arm.Road], out _, out var ax, out var ay, out var px, out var py))
                continue;
            polygon = Clip(polygon, junction, px, py, arm.Half);
            polygon = Clip(polygon, junction, -px, -py, arm.Half);
            var forward = false;
            var backward = false;
            foreach (var other in arms)
            {
                if (Math.Abs(other.DirX * ay - other.DirY * ax) > 0.2f)
                    continue;
                if (other.DirX * ax + other.DirY * ay > 0f)
                    forward = true;
                else
                    backward = true;
            }

            if (!forward)
                polygon = Clip(polygon, junction, ax, ay, 0.02f);
            if (!backward)
                polygon = Clip(polygon, junction, -ax, -ay, 0.02f);
        }

        return new RoadPatch(owner, polygon.ToArray(), also);
    }

    private static List<(float X, float Y)> Clip(
        List<(float X, float Y)> polygon,
        (float X, float Y) origin,
        float nx,
        float ny,
        float limit)
    {
        var next = new List<(float X, float Y)>();
        if (polygon.Count == 0)
            return next;
        var previous = polygon[^1];
        var previousIn = Inside(previous);
        foreach (var current in polygon)
        {
            var currentIn = Inside(current);
            if (currentIn)
            {
                if (!previousIn)
                    next.Add(Cross(previous, current));
                next.Add(current);
            }
            else if (previousIn)
                next.Add(Cross(previous, current));
            previous = current;
            previousIn = currentIn;
        }

        return next;

        bool Inside((float X, float Y) point) =>
            (point.X - origin.X) * nx + (point.Y - origin.Y) * ny <= limit + 1e-3f;

        (float X, float Y) Cross((float X, float Y) a, (float X, float Y) b)
        {
            var da = (a.X - origin.X) * nx + (a.Y - origin.Y) * ny - limit;
            var db = (b.X - origin.X) * nx + (b.Y - origin.Y) * ny - limit;
            var t = Math.Abs(da - db) < 1e-8f ? 0f : da / (da - db);
            return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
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
            if (!a.HasCut || !b.HasCut)
                continue;
            if (a.LeftSidewalk < 0.02f || b.RightSidewalk < 0.02f)
                continue;
            var gap = CornerGap(a, b);
            if (gap < 0.2f || gap > 3.4f)
                continue;
            var polygon = Corner(a, b);
            if (polygon == null || !SmallFillet(polygon))
                continue;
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
        var outerA = ArmPoint(a, left: true, curb: false);
        var innerA = ArmPoint(a, left: true, curb: true);
        var outerB = ArmPoint(b, left: false, curb: false);
        var innerB = ArmPoint(b, left: false, curb: true);
        var span = outerA.X - outerB.X;
        var rise = outerA.Y - outerB.Y;
        if (span * span + rise * rise > 1f)
            return null;
        if (!LineHit(innerA, (a.DirX, a.DirY), innerB, (b.DirX, b.DirY), out var hit))
            return new[] { outerA, innerA, innerB, outerB };
        return new[] { outerA, innerA, hit, innerB, outerB };
    }

    /// <summary>
    /// A corner fillet is the little piece between the two curbs. Anything that
    /// spreads across the junction, or fills the wedge between the roads, is rejected.
    /// </summary>
    private static bool SmallFillet((float X, float Y)[] polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Length; i++)
        {
            var p = polygon[i];
            var q = polygon[(i + 1) % polygon.Length];
            area += p.X * q.Y - q.X * p.Y;
        }

        area = MathF.Abs(area) * 0.5f;
        var minX = polygon.Min(point => point.X);
        var maxX = polygon.Max(point => point.X);
        var minY = polygon.Min(point => point.Y);
        var maxY = polygon.Max(point => point.Y);
        var box = (maxX - minX) * (maxY - minY);
        return area < 4f && box < 8f;
    }

    private static (float X, float Y) ArmPoint(Arm arm, bool left, bool curb)
    {
        var positive = arm.Forward == left;
        var along = curb
            ? (positive ? arm.PosCurb : arm.NegCurb)
            : (positive ? arm.PosOuter : arm.NegOuter);
        var depth = curb ? (left ? arm.LeftSidewalk : arm.RightSidewalk) : 0f;
        var magnitude = Math.Max(0f, arm.Half - depth);
        var side = positive ? magnitude : -magnitude;
        var axisX = arm.Forward ? arm.DirX : -arm.DirX;
        var axisY = arm.Forward ? arm.DirY : -arm.DirY;
        var px = -axisY;
        var py = axisX;
        var delta = along - arm.Along;
        return (arm.X + axisX * delta + px * side, arm.Y + axisY * delta + py * side);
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
        public float PosOuter;
        public float NegOuter;
        public float PosCurb;
        public float NegCurb;
        public bool HasCut;
    }

    private struct Seam
    {
        public Seam(float at) => At = at;
        public float At;
        public bool HasBack;
        public bool HasFore;
        public float BackPos;
        public float BackNeg;
        public float ForePos;
        public float ForeNeg;
    }

    private struct Cap
    {
        public bool HasStart;
        public bool HasEnd;
        public float StartPos;
        public float StartNeg;
        public float EndPos;
        public float EndNeg;
    }
}
