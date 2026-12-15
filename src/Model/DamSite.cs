namespace Megablock;

/// <summary>
/// The far end of a dam. From the first point, walk in the aimed direction and take the nearest place
/// where the land, after leaving the start altitude, meets it again. The walk stops at 4 km.
/// </summary>
public static class DamSite
{
    public const float ReachMeters = 4000f;

    /// <summary>How far the land must move from the start altitude before a later meeting counts.</summary>
    public const float DepartureMeters = 1f;

    /// <summary>A meeting that never quite crosses still counts when it comes back at least this close.</summary>
    public const float ApproachMeters = 0.5f;

    public static bool TryFind(
        HalfBlockAltitudes grid,
        float originX,
        float originY,
        float aimX,
        float aimY,
        out float endX,
        out float endY)
    {
        endX = 0;
        endY = 0;
        var dx = aimX - originX;
        var dy = aimY - originY;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f || !grid.TrySample(originX, originY, out var start) || start <= 0f)
            return false;

        var ux = dx / length;
        var uy = dy / length;
        var limit = ReachMeters / EditorConstants.CellSizeMeters;
        var away = false;
        var previous = start;
        var previousT = 0f;
        var approachT = 0f;
        var approachGap = float.MaxValue;
        var steps = (int)MathF.Floor(limit);

        for (var index = 1; index <= steps; index++)
        {
            var t = (float)index;
            if (!grid.TrySample(originX + ux * t, originY + uy * t, out var altitude))
                break;

            var delta = altitude - start;
            if (!away)
            {
                if (MathF.Abs(delta) > DepartureMeters)
                    away = true;
                previous = altitude;
                previousT = t;
                continue;
            }

            var previousDelta = previous - start;
            if (previousDelta * delta <= 0f)
                return Accept(originX, originY, ux, uy, Cross(grid, originX, originY, ux, uy, previousT, t, start, previous), out endX, out endY);

            var gap = MathF.Abs(delta);
            if (gap <= ApproachMeters && gap < approachGap)
            {
                approachGap = gap;
                approachT = t;
            }

            previous = altitude;
            previousT = t;
        }

        if (approachGap > ApproachMeters)
            return false;
        return Accept(originX, originY, ux, uy, approachT, out endX, out endY);
    }

    private static float Cross(
        HalfBlockAltitudes grid,
        float originX,
        float originY,
        float ux,
        float uy,
        float lo,
        float hi,
        float start,
        float sideAltitude)
    {
        var side = sideAltitude - start;
        for (var iteration = 0; iteration < 24; iteration++)
        {
            var mid = (lo + hi) * 0.5f;
            if (!grid.TrySample(originX + ux * mid, originY + uy * mid, out var altitude) || (altitude - start) * side > 0f)
                lo = mid;
            else
                hi = mid;
        }

        return hi;
    }

    private static bool Accept(float originX, float originY, float ux, float uy, float t, out float endX, out float endY)
    {
        endX = originX + ux * t;
        endY = originY + uy * t;
        var ex = endX - originX;
        var ey = endY - originY;
        if (ex * ex + ey * ey < 1e-4f)
            return false;
        if (ex * ux + ey * uy <= 0f)
            return false;
        var cells = MathF.Sqrt(ex * ex + ey * ey);
        return cells * EditorConstants.CellSizeMeters <= ReachMeters + EditorConstants.CellSizeMeters;
    }
}
