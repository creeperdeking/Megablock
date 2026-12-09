namespace Megablock;

public static class TemplateMath
{
    public static void Recompute(BlockTemplate template, TemplateLibrary library)
    {
        var floor = 0.0;
        var population = 0.0;
        var jobs = 0.0;
        var road = 0.0;
        var cellArea = SimConstants.CellSizeMeters * SimConstants.CellSizeMeters;

        foreach (var cell in template.Cells)
        {
            if (cell.Kind == CellKind.Building)
            {
                var area = cellArea * cell.Floors;
                floor += area;
                switch (cell.Use)
                {
                    case BuildingUse.Office:
                    case BuildingUse.Commercial:
                    case BuildingUse.Industrial:
                    case BuildingUse.Services:
                        jobs += area / SimConstants.SquareMetersPerJob;
                        break;
                    case BuildingUse.Mixed:
                        population += area / (SimConstants.SquareMetersPerResident * 2.0);
                        jobs += area / (SimConstants.SquareMetersPerJob * 2.0);
                        break;
                    default:
                        population += area / SimConstants.SquareMetersPerResident;
                        break;
                }
            }
            else if (cell.IsRoad)
            {
                // A crossing is still road surface, so it keeps the per-cell capacity.
                road += SimConstants.RoadVehiclesPerHourPerCell;
            }
        }

        road += RoadGeometry.Capacity(template.Roads);
        foreach (var zone in template.FilledZones())
        {
            var area = zone.RealAreaM2 * zone.Floors;
            floor += area;
            if (zone.PeoplePerSquareMeter > 0f)
            {
                population += zone.RealAreaM2 * zone.PeoplePerSquareMeter;
                continue;
            }

            switch (zone.Use)
            {
                case BuildingUse.Office:
                case BuildingUse.Commercial:
                case BuildingUse.Industrial:
                case BuildingUse.Services:
                    jobs += area / SimConstants.SquareMetersPerJob;
                    break;
                case BuildingUse.Mixed:
                    population += area / (SimConstants.SquareMetersPerResident * 2.0);
                    jobs += area / (SimConstants.SquareMetersPerJob * 2.0);
                    break;
                default:
                    population += area / SimConstants.SquareMetersPerResident;
                    break;
            }
        }

        foreach (var child in template.Children)
        {
            var stamped = library.Find(child.TemplateId);
            if (stamped == null)
                continue;
            floor += stamped.Stats.FloorAreaM2;
            population += stamped.Stats.PopulationCapacity;
            jobs += stamped.Stats.Jobs;
            road += stamped.Stats.RoadCapacityPerHour;
        }

        template.ApplyStats(new TemplateStats(floor, population, jobs, road));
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
