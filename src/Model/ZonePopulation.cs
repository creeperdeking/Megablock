namespace Megablock;

/// <summary>
/// Block population for a saved zone is that zone's households spread across the filled land.
/// </summary>
public static class ZonePopulation
{
    public static bool Apply(TemplateLibrary library, IReadOnlyList<SavedZone> zones)
    {
        var sizes = library.HouseholdSizes;
        var next = new Dictionary<string, float>();
        foreach (var zone in zones) next[zone.Id] = zone.Design.PeoplePerHousehold;
        var changed = library.All.Any(t => t.Zones.Any(z => z.ZoneId is { } id &&
            sizes.GetValueOrDefault(id) != next.GetValueOrDefault(id)));
        sizes.Clear();
        foreach (var pair in next) sizes.Add(pair.Key, pair.Value);
        foreach (var template in library.All)
            changed |= template.ApplyZonePopulation(zones);
        return changed;
    }

    internal static bool TryDesign(
        ZoneMark mark,
        IReadOnlyDictionary<string, SavedZone> byId,
        IReadOnlyList<SavedZone> zones,
        out string id,
        out ZoneDesign design)
    {
        if (!string.IsNullOrEmpty(mark.ZoneId))
        {
            if (!byId.TryGetValue(mark.ZoneId, out var saved))
            {
                id = "";
                design = default;
                return false;
            }

            id = saved.Id;
            design = saved.Design;
            return true;
        }

        SavedZone? match = null;
        foreach (var zone in zones)
        {
            if (zone.Design.Use != mark.Use || zone.Design.MaxFloors != mark.Floors)
                continue;
            if (match != null)
            {
                id = "";
                design = default;
                return false;
            }

            match = zone;
        }

        if (match == null)
        {
            id = "";
            design = default;
            return false;
        }

        id = match.Id;
        design = match.Design;
        return true;
    }
}
