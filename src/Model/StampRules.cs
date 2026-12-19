namespace Megablock;

public static class StampRules
{
    private const int Size = EditorConstants.BlockCells;

    internal static bool Fits(CityDocument city, int x, int y) =>
        x >= 0 && y >= 0 && x <= city.Width - Size && y <= city.Height - Size;

    internal static bool Overlaps(Placement block, int x, int y) =>
        x < block.X + Size && x + Size > block.X && y < block.Y + Size && y + Size > block.Y;

    public static bool CanPlaceIntoCity(CityDocument city, int x, int y, out string? error)
    {
        if (!Fits(city, x, y))
        {
            error = "The block does not fit in the city.";
            return false;
        }

        error = null;
        return true;
    }

    public static bool TryPlaceIntoCity(CityDocument city, int x, int y, out string? error)
    {
        if (!CanPlaceIntoCity(city, x, y, out error))
            return false;

        // Repainting a block preserves its imported counts and placement order.
        if (city.Placements.Exists(p => p.X == x && p.Y == y))
            return true;

        var removed = city.Placements.FindAll(p => Overlaps(p, x, y));
        if (removed.Count > 0) city.Placements.RemoveAll(p => Overlaps(p, x, y));
        var key = (x / Size, y / Size);
        city.Placements.Add(new Placement(x, y) { Zoning = city.LandZoning.Remove(key, out var zone) ? zone : null });
        if (removed.Count > 0) city.PrunePerimeterRoads(removed);
        return true;
    }
}
