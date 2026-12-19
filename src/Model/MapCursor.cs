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
        var block = EditorConstants.BlockCells;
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

        if (width == EditorConstants.DefaultCitySize
            && height == EditorConstants.DefaultCitySize
            && RiverCourse.TryFlowInBlock(cellX / EditorConstants.BlockCells, cellY / EditorConstants.BlockCells, width / EditorConstants.BlockCells, out var litersPerSecond, out var rivers))
            text = $"{text} · {EditorSession.FormatRiverFlow(rivers, litersPerSecond)}";
        return text;
    }
}

public readonly record struct GridCell(int X, int Y);

/// <summary>
/// Snaps a second cell corner onto the nearer horizontal, vertical, or 45° line.
/// </summary>
internal static class RoadStroke
{
    public static (int X, int Y) Project(int originX, int originY, int mouseX, int mouseY)
    {
        var dx = mouseX - originX;
        var dy = mouseY - originY;
        var adx = Math.Abs(dx);
        var ady = Math.Abs(dy);
        if (adx == 0 && ady == 0)
            return (originX, originY);
        if (Nearer(adx, ady))
            return (mouseX, originY);
        if (Nearer(ady, adx))
            return (originX, mouseY);

        var steps = (adx + ady + 1) / 2;
        return (originX + Math.Sign(dx) * steps, originY + Math.Sign(dy) * steps);
    }

    /// <summary>
    /// True when <paramref name="minor"/> is closer to the major axis than to the 45° line.
    /// The boundary is 22.5°, where tan is √2 − 1.
    /// </summary>
    private static bool Nearer(int major, int minor)
    {
        var sum = (long)major + minor;
        return sum * sum <= 2L * major * major;
    }
}
