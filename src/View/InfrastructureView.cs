namespace Megablock;

/// <summary>Camera bounds in cells, including markers whose centers are just off screen.</summary>
internal readonly record struct InfrastructureView(double Left, double Top, double Right, double Bottom)
{
    internal static InfrastructureView Camera(double x, double y, double width, double height, double pixelsPerCell)
    {
        double w = (width * .5 + 32) / pixelsPerCell, h = (height * .5 + 32) / pixelsPerCell;
        return new(x - w, y - h, x + w, y + h);
    }

    internal bool Contains(double x, double y, double radius = 0) =>
        x >= Left - radius && x <= Right + radius && y >= Top - radius && y <= Bottom + radius;

    internal bool Intersects(double x0, double y0, double x1, double y1) =>
        Math.Max(x0, x1) >= Left && Math.Min(x0, x1) <= Right &&
        Math.Max(y0, y1) >= Top && Math.Min(y0, y1) <= Bottom;
}
