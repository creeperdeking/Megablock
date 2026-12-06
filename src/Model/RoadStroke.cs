namespace Megablock;

public readonly record struct GridCell(int X, int Y);

/// <summary>
/// Snaps a second cell corner onto the nearer horizontal, vertical, or 45° line.
/// </summary>
public static class RoadStroke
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

    public static bool IsEntryCell(int x, int y, int width, int height) =>
        x >= -1 && y >= -1 && x <= width && y <= height
        && (x == -1 || y == -1 || x == width || y == height);
}
