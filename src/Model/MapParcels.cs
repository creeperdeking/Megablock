namespace Megablock;

public static class MapParcels
{
    public static TrafficParcel[] CaptureParcels(CityDocument city, TemplateLibrary library)
    {
        var parcels = new List<TrafficParcel>(city.Placements.Count);
        foreach (var placement in city.Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            var (width, height) = BlockSymmetry.OrientedSize(template.Width, template.Height, placement.Symmetry);
            var stats = template.Stats;
            parcels.Add(new TrafficParcel(
                placement.X,
                placement.Y,
                width,
                height,
                placement.Stock?.Residents ?? stats.PopulationCapacity,
                placement.Stock?.ActiveJobs.Total ?? stats.Jobs,
                stats.CommercialFloorM2 * (placement.Stock != null && stats.CommercialJobs > 0
                    ? placement.Stock.ActiveJobs.Commercial / stats.CommercialJobs : 1)));
        }

        return parcels.ToArray();
    }
}
