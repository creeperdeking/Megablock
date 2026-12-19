namespace Megablock;

/// <summary>Footprint of a placed block in map cells, in placement order.</summary>
public readonly record struct MapParcel(int X, int Y, int Width, int Height);

/// <summary>Index of the non-overlapping, block-sized placements captured for the map.</summary>
internal sealed class MapParcelIndex
{
    private const int Side = EditorConstants.MapBlocks;
    private const int Size = EditorConstants.BlockCells;
    private readonly int[] _origins = new int[Side * Side];
    private MapParcel[] _parcels = [];

    internal void Rebuild(MapParcel[] parcels)
    {
        _parcels = parcels;
        Array.Clear(_origins);
        // Two origins in one bucket would imply overlapping blocks. Zero means empty.
        for (int i = 0; i < parcels.Length; i++)
        {
            var p = parcels[i];
            _origins[p.Y / Size * Side + p.X / Size] = i + 1;
        }
    }

    internal int Find(int x, int y)
    {
        if ((uint)x >= Side * Size || (uint)y >= Side * Size) return -1;
        // Legacy offset placements may start one bucket above or to the left.
        int col = x / Size, row = y / Size;
        for (int r = row; r >= Math.Max(0, row - 1); r--)
        for (int c = col; c >= Math.Max(0, col - 1); c--)
        {
            int i = _origins[r * Side + c] - 1;
            if (i < 0) continue;
            var p = _parcels[i];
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
    public static MapParcel[] CaptureParcels(CityDocument city) =>
        city.Placements.Select(p => new MapParcel(p.X, p.Y, EditorConstants.BlockCells, EditorConstants.BlockCells)).ToArray();
}
