namespace Megablock;

/// <summary>Footprint of a placed block in map cells, in placement order.</summary>
public readonly record struct MapParcel(int X, int Y, int Width, int Height)
{
    public static int Find(MapParcel[] parcels, double x, double y)
    {
        for (var i = parcels.Length - 1; i >= 0; i--)
        {
            var p = parcels[i];
            if (x >= p.X && y >= p.Y && x < p.X + p.Width && y < p.Y + p.Height)
            {
                return i;
            }
        }
        return -1;
    }
}

public static class MapParcels
{
    public static MapParcel[] CaptureParcels(CityDocument city, TemplateLibrary library)
    {
        var parcels = new MapParcel[city.Placements.Count];
        for (int i = 0; i < parcels.Length; i++)
        {
            var placement = city.Placements[i];
            if (library.Find(placement.TemplateId) is not { } template) continue;
            var (width, height) = BlockSymmetry.OrientedSize(template.Width, template.Height, placement.Symmetry);
            parcels[i] = new MapParcel(placement.X, placement.Y, width, height);
        }
        return parcels;
    }
}
