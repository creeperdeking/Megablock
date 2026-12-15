namespace Megablock;

public static class TemplateMath
{
    public static void Recompute(BlockTemplate template, TemplateLibrary library)
    {
        double floor = 0, homes = 0, unspecified = 0;
        double cellArea = EditorConstants.CellSizeMeters * EditorConstants.CellSizeMeters;
        foreach (var cell in template.Cells)
            if (cell.Kind == CellKind.Building)
                floor += cellArea * cell.Floors;

        foreach (var zone in template.FilledZones())
        {
            // A fill describes land. A linked design supplies the footprint and dwelling count.
            if (zone.ZoneId is not string id || !library.ZoneDesigns.TryGetValue(id, out var design))
            {
                unspecified += zone.RealAreaM2;
                continue;
            }
            if (!design.Building().HasBuilding) continue;
            floor += zone.RealAreaM2 * design.Coverage * design.MaxFloors;
            homes += zone.RealAreaM2 * design.DwellingsPerSquareMeter;
        }

        var stats = new TemplateStats(floor, homes, CurbParking.Count(template.Roads, library), unspecified);
        foreach (var child in template.Children)
            if (library.Find(child.TemplateId) is { } nested)
                stats += nested.Stats;
        template.ApplyStats(stats);
    }

    public static void RecomputeAll(TemplateLibrary library)
    {
        var done = new HashSet<string>();
        foreach (var template in library.All.ToList())
            RecomputeRecursive(template, library, new HashSet<string>(), done);
    }

    public static void BumpAncestors(TemplateLibrary library, string editedId)
    {
        foreach (var template in library.All.ToList())
        {
            if (template.Id == editedId)
                continue;
            if (StampRules.ContainsTemplate(template, editedId, library, new HashSet<string>()))
                template.BumpRevision();
        }
    }

    public static List<string> Normalize(TemplateLibrary library)
    {
        var warnings = new List<string>();
        foreach (var template in library.All.ToList())
        {
            var kept = new List<Placement>();
            foreach (var child in template.Children.ToList())
            {
                var stamped = library.Find(child.TemplateId);
                if (stamped == null)
                {
                    warnings.Add($"Block \"{template.Name}\" references missing block {child.TemplateId}.");
                    continue;
                }

                if (!StampRules.Fits(template.Width, template.Height, child.X, child.Y, stamped.Width, stamped.Height))
                {
                    warnings.Add($"A stamp in \"{template.Name}\" did not fit and was removed.");
                    continue;
                }

                var overlaps = false;
                foreach (var earlier in kept)
                {
                    var other = library.Find(earlier.TemplateId);
                    if (other != null && StampRules.Overlaps(child.X, child.Y, stamped.Width, stamped.Height, earlier.X, earlier.Y, other.Width, other.Height))
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (overlaps)
                {
                    warnings.Add($"An overlapping stamp in \"{template.Name}\" was removed.");
                    continue;
                }

                kept.Add(child);
                template.ClearCells(child.X, child.Y, stamped.Width, stamped.Height);
            }

            if (kept.Count != template.Children.Count)
            {
                while (template.Children.Count > 0)
                    template.RemoveChildAt(template.Children.Count - 1);
                foreach (var child in kept)
                    template.AddChild(child);
            }
            template.ClearBuildingsWithoutStraightRoadAccess();
        }

        RecomputeAll(library);
        return warnings;
    }

    private static void RecomputeRecursive(
        BlockTemplate template,
        TemplateLibrary library,
        HashSet<string> visiting,
        HashSet<string> done)
    {
        if (done.Contains(template.Id))
            return;
        if (!visiting.Add(template.Id))
            return;

        foreach (var child in template.Children)
        {
            var stamped = library.Find(child.TemplateId);
            if (stamped != null)
                RecomputeRecursive(stamped, library, visiting, done);
        }

        visiting.Remove(template.Id);
        Recompute(template, library);
        done.Add(template.Id);
    }
}
