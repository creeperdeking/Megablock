namespace Megablock;

public enum StampBrushShape
{
    Square,
    Circle,
}

/// <summary>
/// City-block brush for placing several copies of a block at once.
/// The size is the brush width in city blocks. The block under the cursor stays at the middle.
/// </summary>
public static class StampBrush
{
    public const int MinSize = 1;
    public const int MaxSize = 64;

    public static int ClampSize(int size) => Math.Clamp(size, MinSize, MaxSize);

    public static (double Offset, double Radius) Center(int size)
    {
        size = ClampSize(size);
        var low = (size - 1) / 2;
        var high = size / 2;
        return ((-low + high) / 2.0, size / 2.0);
    }

    public static bool Contains(int dx, int dy, StampBrushShape shape, int size)
    {
        size = ClampSize(size);
        var low = (size - 1) / 2;
        var high = size / 2;
        if (dx < -low || dx > high || dy < -low || dy > high)
            return false;
        if (shape == StampBrushShape.Square)
            return true;
        var (offset, radius) = Center(size);
        var across = dx - offset;
        var down = dy - offset;
        return across * across + down * down <= radius * radius + 1e-9;
    }

    public static void Collect(
        int originX,
        int originY,
        int cityWidth,
        int cityHeight,
        StampBrushShape shape,
        int size,
        List<(int X, int Y)> into)
    {
        into.Clear();
        var step = EditorConstants.BlockCells;
        if (step <= 0)
            return;
        size = ClampSize(size);
        var low = (size - 1) / 2;
        var high = size / 2;
        for (var dy = -low; dy <= high; dy++)
        {
            for (var dx = -low; dx <= high; dx++)
            {
                if (!Contains(dx, dy, shape, size))
                    continue;
                var x = originX + dx * step;
                var y = originY + dy * step;
                if (x < 0 || y < 0 || x >= cityWidth || y >= cityHeight)
                    continue;
                into.Add((x, y));
            }
        }
    }
}
