namespace Megablock;

public static class CurbParking
{
    public const float StallMeters = EditorDefaults.Parking.StallMeters;

    internal static double Count(IReadOnlyList<RoadLine> roads, TemplateLibrary library)
    {
        var lanes = new int[roads.Count];
        for (int i = 0; i < roads.Count; i++)
            if (roads[i].DesignId is { } id && library.RoadDesigns.TryGetValue(id, out var road))
                lanes[i] = road.Lanes.Count(lane => lane.Kind == LaneKind.Parking);
        if (!lanes.Any(count => count > 0)) return 0;

        // Count only uninterrupted sections, as drawn by the road editor.
        IntersectionLayout.Plan(roads, null, out var slices, out _, out _);
        double total = 0;
        foreach (var slice in slices)
        {
            if (slice.IsShoulder) continue;
            double length = Math.Min(slice.Pos1 - slice.Pos0, slice.Neg1 - slice.Neg0) * EditorConstants.CellSizeMeters;
            total += lanes[slice.Road] * Math.Floor(Math.Max(0, length) / StallMeters);
        }
        return total;
    }
}
