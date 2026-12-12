namespace Megablock;

public static class TemplateMath
{
    public static void Recompute(BlockTemplate template, TemplateLibrary library)
    {
        var tally = new JobTally();
        double homes = 0, represented = 0;
        var cellArea = SimConstants.CellSizeMeters * SimConstants.CellSizeMeters;

        foreach (var cell in template.Cells)
        {
            if (cell.Kind == CellKind.Building)
            {
                var area = cellArea * cell.Floors;
                tally.Floor += area;
                if (cell.Use == BuildingUse.Commercial)
                    tally.CommercialFloor += area;
                switch (cell.Use)
                {
                    case BuildingUse.Office:
                    case BuildingUse.Commercial:
                    case BuildingUse.Industrial:
                    case BuildingUse.Services:
                        tally.AddJobs(cell.Use, area / SimConstants.SquareMetersPerJob);
                        break;
                    case BuildingUse.Mixed:
                        tally.Population += area / (SimConstants.SquareMetersPerResident * 2.0);
                        tally.AddJobs(BuildingUse.Mixed, area / (SimConstants.SquareMetersPerJob * 2.0));
                        break;
                    default:
                        tally.Population += area / SimConstants.SquareMetersPerResident;
                        break;
                }
            }
            else if (cell.IsRoad)
            {
                // A crossing is still road surface, so it keeps the per-cell capacity.
                tally.Road += SimConstants.RoadVehiclesPerHourPerCell;
            }
        }

        tally.Road += RoadGeometry.Capacity(template.Roads);
        foreach (var zone in template.FilledZones())
        {
            var area = zone.RealAreaM2 * zone.Floors;
            tally.Floor += area;
            if (zone.Use == BuildingUse.Commercial)
                tally.CommercialFloor += area;
            if (zone.JobsPerSquareMeter > 0f)
                tally.AddJobs(zone.Use, zone.RealAreaM2 * zone.JobsPerSquareMeter);
            if (zone.PeoplePerSquareMeter > 0f)
            {
                tally.Population += zone.RealAreaM2 * zone.PeoplePerSquareMeter;
                if (zone.ZoneId != null && library.HouseholdSizes.TryGetValue(zone.ZoneId, out float size) && size > 0)
                {
                    double residents = zone.RealAreaM2 * zone.PeoplePerSquareMeter;
                    represented += residents;
                    homes += residents / size;
                }
            }
            if (zone.JobsPerSquareMeter > 0f || zone.PeoplePerSquareMeter > 0f)
                continue;

            switch (zone.Use)
            {
                case BuildingUse.Office:
                case BuildingUse.Commercial:
                case BuildingUse.Industrial:
                case BuildingUse.Services:
                    tally.AddJobs(zone.Use, area / SimConstants.SquareMetersPerJob);
                    break;
                case BuildingUse.Mixed:
                    tally.Population += area / (SimConstants.SquareMetersPerResident * 2.0);
                    tally.AddJobs(BuildingUse.Mixed, area / (SimConstants.SquareMetersPerJob * 2.0));
                    break;
                default:
                    tally.Population += area / SimConstants.SquareMetersPerResident;
                    break;
            }
        }

        foreach (var child in template.Children)
        {
            var stamped = library.Find(child.TemplateId);
            if (stamped == null)
                continue;
            tally.Floor += stamped.Stats.FloorAreaM2;
            tally.Population += stamped.Stats.PopulationCapacity;
            if (stamped.Stats.Dwellings is double units)
            {
                represented += stamped.Stats.PopulationCapacity;
                homes += units;
            }
            tally.Jobs += stamped.Stats.Jobs;
            tally.Office += stamped.Stats.OfficeJobs;
            tally.Commercial += stamped.Stats.CommercialJobs;
            tally.Industry += stamped.Stats.IndustrialJobs;
            tally.Services += stamped.Stats.ServicesJobs;
            tally.CommercialFloor += stamped.Stats.CommercialFloorM2;
            tally.Road += stamped.Stats.RoadCapacityPerHour;
        }

        template.ApplyStats(new TemplateStats(
            tally.Floor,
            tally.Population,
            tally.Jobs,
            tally.Road,
            tally.Office,
            tally.Commercial,
            tally.Industry,
            tally.Services,
            tally.CommercialFloor,
            tally.Population > 0 && represented == tally.Population ? homes : null));
    }

    private struct JobTally
    {
        public double Floor;
        public double Population;
        public double Jobs;
        public double Road;
        public double Office;
        public double Commercial;
        public double Industry;
        public double Services;
        public double CommercialFloor;

        public void AddJobs(BuildingUse use, double amount)
        {
            Jobs += amount;
            switch (use)
            {
                case BuildingUse.Office:
                    Office += amount;
                    break;
                case BuildingUse.Commercial:
                    Commercial += amount;
                    break;
                case BuildingUse.Industrial:
                    Industry += amount;
                    break;
                case BuildingUse.Services:
                    Services += amount;
                    break;
            }
        }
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
