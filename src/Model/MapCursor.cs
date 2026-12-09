using System.Globalization;

namespace Megablock;

/// <summary>
/// What the map shows under the pointer. Block coordinates count from the middle of the map,
/// so the block that contains the center is 0, 0.
/// </summary>
public static class MapCursor
{
    public static bool TryBlock(int cellX, int cellY, int width, int height, out int blockX, out int blockY)
    {
        blockX = 0;
        blockY = 0;
        var block = SimConstants.BlockCells;
        if (block < 1 || width < block || height < block || width % block != 0 || height % block != 0)
            return false;
        if (cellX < 0 || cellY < 0 || cellX >= width || cellY >= height)
            return false;

        blockX = cellX / block - width / block / 2;
        blockY = cellY / block - height / block / 2;
        return true;
    }

    public static string Describe(int cellX, int cellY, int width, int height, HalfBlockAltitudes? altitudes)
    {
        if (!TryBlock(cellX, cellY, width, height, out var blockX, out var blockY))
            return "—";

        var place = string.Create(CultureInfo.InvariantCulture, $"{blockX}, {blockY}");
        var text = place;
        if (altitudes != null && altitudes.TrySample(cellX + 0.5f, cellY + 0.5f, out var meters))
        {
            var rounded = (int)MathF.Round(meters);
            text = string.Create(CultureInfo.InvariantCulture, $"{rounded} m · {place}");
        }

        if (width == SimConstants.DefaultCitySize
            && height == SimConstants.DefaultCitySize
            && RiverCourse.TryFlowInBlock(cellX / SimConstants.BlockCells, cellY / SimConstants.BlockCells, width / SimConstants.BlockCells, out var litersPerSecond, out var rivers))
            text = $"{text} · {EditorSession.FormatRiverFlow(rivers, litersPerSecond)}";
        return text;
    }
}
