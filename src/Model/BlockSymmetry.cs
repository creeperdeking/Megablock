namespace Megablock;

public enum MirrorMode
{
    /// <summary>Older files stored this for diagonal mirroring. The editor now always uses <see cref="Four"/>.</summary>
    Eight,
    /// <summary>Reflections across the vertical and horizontal axes.</summary>
    Four,
}

public readonly record struct StampCopy(int X, int Y, int Width, int Height, int Symmetry);

/// <summary>
/// Eight-fold symmetry of a square block. Any wedge can be edited. The edit is
/// stored in the wedge from the centre to the left edge and the top-left corner,
/// then copied to the other seven.
/// </summary>
public static class BlockSymmetry
{
    public static bool Applies(BlockTemplate block) => block.Width == block.Height && block.Width >= 2;

    public static bool IsEditable(int x, int y, int size)
    {
        var rx = x + 0.5 - size / 2.0;
        var ry = y + 0.5 - size / 2.0;
        return rx <= 0 && ry <= 0 && Math.Abs(rx) >= Math.Abs(ry);
    }

    /// <summary>
    /// A cell corner, including the corners that lie on the wedge boundary.
    /// </summary>
    public static bool IsEditableVertex(int x, int y, int size)
    {
        var rx = x - size / 2.0;
        var ry = y - size / 2.0;
        return rx <= 0 && ry <= 0 && Math.Abs(rx) >= Math.Abs(ry);
    }

    /// <summary>
    /// Shortens a straight or diagonal road so it stays in the wedge that contains the origin.
    /// The last corner is the wedge border when the stroke would otherwise cross it.
    /// </summary>
    public static bool TryClipToWedge(int originX, int originY, int endX, int endY, int size, out int clipX, out int clipY) =>
        TryClipToSector(originX, originY, endX, endY, size, MirrorMode.Eight, out clipX, out clipY);

    /// <summary>
    /// Shortens a road so it stays in the sector that contains the origin: one wedge, or one quadrant.
    /// </summary>
    public static bool TryClipToSector(int originX, int originY, int endX, int endY, int size, MirrorMode mode, out int clipX, out int clipY)
    {
        clipX = originX;
        clipY = originY;
        var steps = Math.Max(Math.Abs(endX - originX), Math.Abs(endY - originY));
        if (steps == 0)
            return false;

        var stepX = Math.Sign(endX - originX);
        var stepY = Math.Sign(endY - originY);
        var symmetry = SectorSymmetry(originX, originY, originX + stepX, originY + stepY, size, mode);
        var kept = 0;
        for (var k = 1; k <= steps; k++)
        {
            var x = originX + stepX * k;
            var y = originY + stepY * k;
            var image = MapVertex(symmetry, x, y, size);
            if (!InSectorVertex(image.X, image.Y, size, mode))
                break;
            kept = k;
        }

        if (kept == 0)
            return false;
        clipX = originX + stepX * kept;
        clipY = originY + stepY * kept;
        return true;
    }

    public static int[] Symmetries(MirrorMode mode) =>
        mode == MirrorMode.Four ? new[] { 0, 1, 2, 3 } : new[] { 0, 1, 2, 3, 4, 5, 6, 7 };

    public static bool InSectorVertex(int x, int y, int size, MirrorMode mode) =>
        InSectorVertex((float)x, y, size, mode);

    public static bool InSectorVertex(float x, float y, int size, MirrorMode mode)
    {
        var rx = x - size / 2.0;
        var ry = y - size / 2.0;
        if (rx > 0.01 || ry > 0.01)
            return false;
        return mode == MirrorMode.Four || Math.Abs(rx) + 0.01 >= Math.Abs(ry);
    }

    /// <summary>
    /// The reflection that stores this stroke. A start on the mirror axis follows the
    /// side the first step enters, so a diagonal off the middle of an edge is kept.
    /// </summary>
    private static int SectorSymmetry(int originX, int originY, int probeX, int probeY, int size, MirrorMode mode)
    {
        var fallback = 0;
        var foundOrigin = false;
        foreach (var symmetry in Symmetries(mode))
        {
            var origin = MapVertex(symmetry, originX, originY, size);
            if (!InSectorVertex(origin.X, origin.Y, size, mode))
                continue;
            if (!foundOrigin)
            {
                fallback = symmetry;
                foundOrigin = true;
            }

            var probe = MapVertex(symmetry, probeX, probeY, size);
            if (InSectorVertex(probe.X, probe.Y, size, mode))
                return symmetry;
        }

        return fallback;
    }

    private static GridCell MapVertex(int symmetry, int x, int y, int size)
    {
        var mapped = Map(symmetry, x, y, size);
        return new GridCell((int)MathF.Round(mapped.X), (int)MathF.Round(mapped.Y));
    }

    /// <summary>The symmetry that carries this cell into the stored wedge. Identity when it is already there.</summary>
    public static int SymmetryOf(int x, int y, int size)
    {
        for (var symmetry = 0; symmetry < 8; symmetry++)
        {
            var image = Apply(symmetry, x, y, size);
            if (IsEditable(image.X, image.Y, size))
                return symmetry;
        }

        return 0;
    }

    /// <summary>True when one symmetry carries the whole footprint into the stored wedge.</summary>
    public static bool LiesInOneWedge(int x, int y, int width, int height, int size, MirrorMode mode = MirrorMode.Four)
    {
        foreach (var symmetry in Symmetries(mode))
        {
            var fits = true;
            for (var row = 0; row < height && fits; row++)
            {
                for (var col = 0; col < width; col++)
                {
                    var cell = Apply(symmetry, x + col, y + row, size);
                    if (InSectorCell(cell.X, cell.Y, size, mode))
                        continue;
                    fits = false;
                    break;
                }
            }

            if (fits)
                return true;
        }

        return false;
    }

    public static (float X, float Y) Map(int symmetry, float x, float y, int size)
    {
        var (nx, ny) = Transform(symmetry, x - size / 2.0, y - size / 2.0);
        return ((float)(nx + size / 2.0), (float)(ny + size / 2.0));
    }

    public static GridCell Apply(int symmetry, int x, int y, int size)
    {
        var rx = x + 0.5 - size / 2.0;
        var ry = y + 0.5 - size / 2.0;
        var (nx, ny) = Transform(symmetry, rx, ry);
        return new GridCell(ToCell(nx, size), ToCell(ny, size));
    }

    public static GridCell Canonical(int x, int y, int size)
    {
        for (var symmetry = 0; symmetry < 8; symmetry++)
        {
            var image = Apply(symmetry, x, y, size);
            if (IsEditable(image.X, image.Y, size))
                return image;
        }

        return new GridCell(x, y);
    }

    public static List<GridCell> Images(int x, int y, int size)
    {
        var images = new List<GridCell>(8);
        var seen = new HashSet<GridCell>();
        for (var symmetry = 0; symmetry < 8; symmetry++)
        {
            var image = Apply(symmetry, x, y, size);
            if (seen.Add(image))
                images.Add(image);
        }

        return images;
    }

    public static (int Width, int Height) OrientedSize(int width, int height, int symmetry) =>
        symmetry >= 4 ? (height, width) : (width, height);

    public static bool InSectorCell(int x, int y, int size, MirrorMode mode)
    {
        var rx = x + 0.5 - size / 2.0;
        var ry = y + 0.5 - size / 2.0;
        if (rx > 0 || ry > 0)
            return false;
        return mode == MirrorMode.Four || Math.Abs(rx) >= Math.Abs(ry);
    }

    public static List<StampCopy> StampCopies(int x, int y, int width, int height, int size, MirrorMode mode = MirrorMode.Four)
    {
        var copies = new List<StampCopy>();
        var seen = new HashSet<(int X, int Y, int Width, int Height)>();
        foreach (var symmetry in Symmetries(mode))
        {
            var minX = int.MaxValue;
            var minY = int.MaxValue;
            var maxX = int.MinValue;
            var maxY = int.MinValue;
            for (var row = 0; row < height; row++)
            {
                for (var col = 0; col < width; col++)
                {
                    var cell = Apply(symmetry, x + col, y + row, size);
                    if (cell.X < minX) minX = cell.X;
                    if (cell.Y < minY) minY = cell.Y;
                    if (cell.X > maxX) maxX = cell.X;
                    if (cell.Y > maxY) maxY = cell.Y;
                }
            }

            var copyWidth = maxX - minX + 1;
            var copyHeight = maxY - minY + 1;
            if (seen.Add((minX, minY, copyWidth, copyHeight)))
                copies.Add(new StampCopy(minX, minY, copyWidth, copyHeight, symmetry));
        }

        return copies;
    }

    public static (int X, int Y) MapPixel(int u, int v, int width, int height, int symmetry) => symmetry switch
    {
        1 => (width - 1 - u, v),
        2 => (u, height - 1 - v),
        3 => (width - 1 - u, height - 1 - v),
        4 => (height - 1 - v, u),
        5 => (v, width - 1 - u),
        6 => (v, u),
        7 => (height - 1 - v, width - 1 - u),
        _ => (u, v),
    };

    public static void Reflect(BlockTemplate block)
    {
        block.ReflectZones();
    }

    public static bool InWedge(float x, float y, int size)
    {
        var rx = x - size / 2.0;
        var ry = y - size / 2.0;
        return rx <= 1e-4 && ry <= 1e-4 && Math.Abs(rx) + 1e-4 >= Math.Abs(ry);
    }

    public static (float X, float Y) CanonicalPoint(float x, float y, int size)
    {
        for (var symmetry = 0; symmetry < 8; symmetry++)
        {
            var point = Map(symmetry, x, y, size);
            if (InWedge(point.X, point.Y, size))
                return point;
        }

        return (x, y);
    }

    private static (double X, double Y) Transform(int symmetry, double x, double y) => symmetry switch
    {
        1 => (-x, y),
        2 => (x, -y),
        3 => (-x, -y),
        4 => (-y, x),
        5 => (y, -x),
        6 => (y, x),
        7 => (-y, -x),
        _ => (x, y),
    };

    private static int ToCell(double offset, int size) =>
        (int)Math.Round(offset + size / 2.0 - 0.5, MidpointRounding.AwayFromZero);
}
