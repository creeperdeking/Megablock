namespace Megablock;

/// <summary>
/// Altitude at every point of the half-block grid, row by row from the top-left.
/// A saved sample is the elevation at that point: block center, side center, or corner.
/// </summary>
public sealed class HalfBlockAltitudes
{
    public HalfBlockAltitudes(int step, int columns, int rows, float[] meters)
    {
        if (step < 1 || columns < 1 || rows < 1 || meters.Length != columns * rows)
            throw new ArgumentException("Half-block altitude grid does not match its size.");
        Step = step;
        Columns = columns;
        Rows = rows;
        Meters = meters;
    }

    public int Step { get; }
    public int Columns { get; }
    public int Rows { get; }
    public float[] Meters { get; }

    public bool TryAt(int column, int row, out float meters)
    {
        if (column < 0 || row < 0 || column >= Columns || row >= Rows)
        {
            meters = 0;
            return false;
        }

        meters = Meters[row * Columns + column];
        return true;
    }

    /// <summary>Altitude at a cell position, blended from the surrounding half-block samples.</summary>
    public bool TrySample(float cellX, float cellY, out float meters)
    {
        meters = 0;
        if (Step < 1 || Columns < 2 || Rows < 2)
            return false;
        var maxX = (Columns - 1) * (float)Step;
        var maxY = (Rows - 1) * (float)Step;
        if (cellX < 0 || cellY < 0 || cellX > maxX || cellY > maxY)
            return false;

        var gx = cellX / Step;
        var gy = cellY / Step;
        var column = Math.Min((int)MathF.Floor(gx), Columns - 2);
        var row = Math.Min((int)MathF.Floor(gy), Rows - 2);
        var tx = gx - column;
        var ty = gy - row;
        if (!TryAt(column, row, out var topLeft) || !TryAt(column + 1, row, out var topRight)
            || !TryAt(column, row + 1, out var bottomLeft) || !TryAt(column + 1, row + 1, out var bottomRight))
            return false;

        var top = topLeft + (topRight - topLeft) * tx;
        var bottom = bottomLeft + (bottomRight - bottomLeft) * tx;
        meters = top + (bottom - top) * ty;
        return true;
    }
}

public readonly record struct ElevationChange(float Total, float Net)
{
    public string TotalText => $"Total {Format(Total, signed: false)}";
    public string NetText => $"Net {Format(Net, signed: true)}";

    private static string Format(float meters, bool signed)
    {
        var rounded = MathF.Round(meters * 10f) / 10f;
        if (!signed)
            rounded = MathF.Abs(rounded);
        var sign = signed && rounded > 0f ? "+" : "";
        if (MathF.Abs(rounded - MathF.Truncate(rounded)) < 0.001f)
            return $"{sign}{(int)rounded} m";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{sign}{rounded:0.0} m");
    }
}

/// <summary>
/// Altitude on the infrastructure grid. A half-block point in the middle of a block uses that
/// terrain pixel. A point on the shared edge or corner averages the blocks that meet there.
/// </summary>
public static class TerrainElevation
{
    public static bool TryAltitude(int cellX, int cellY, int columns, int rows, ReadOnlySpan<short> samples, out float meters)
    {
        meters = 0;
        var step = EditorConstants.BlockCells;
        if (columns < 1 || rows < 1 || samples.Length < columns * rows || step < 2)
            return false;
        if (!TryBlocks(cellX, step, columns, out var column0, out var column1))
            return false;
        if (!TryBlocks(cellY, step, rows, out var row0, out var row1))
            return false;

        double sum = 0;
        var count = 0;
        for (var row = row0; row <= row1; row++)
        {
            for (var column = column0; column <= column1; column++)
            {
                sum += samples[row * columns + column];
                count++;
            }
        }

        if (count == 0)
            return false;
        meters = (float)(sum / count);
        return true;
    }

    public static HalfBlockAltitudes? BuildGrid(int width, int height, int columns, int rows, ReadOnlySpan<short> samples)
    {
        var step = EditorConstants.InfrastructureCells;
        var block = EditorConstants.BlockCells;
        if (step < 1 || block % step != 0 || width < block || height < block || width % block != 0 || height % block != 0)
            return null;
        if (columns != width / block || rows != height / block || samples.Length < columns * rows)
            return null;

        var across = width / step + 1;
        var down = height / step + 1;
        var meters = new float[across * down];
        var index = 0;
        for (var row = 0; row < down; row++)
        {
            for (var column = 0; column < across; column++)
            {
                if (!TryAltitude(column * step, row * step, columns, rows, samples, out var altitude))
                    return null;
                meters[index++] = altitude;
            }
        }

        return new HalfBlockAltitudes(step, across, down, meters);
    }

    /// <summary>
    /// Elevation along a straight or diagonal stretch, one half-block step at a time.
    /// Total is the sum of the absolute changes. Net is the signed change from start to end.
    /// A rise of 4 m followed by a drop of 6 m is a total of 10 m and a net of −2 m.
    /// </summary>
    public static bool TryDifference(int x0, int y0, int x1, int y1, int columns, int rows, ReadOnlySpan<short> samples, out ElevationChange change)
    {
        change = default;
        var step = EditorConstants.InfrastructureCells;
        var runX = x1 - x0;
        var runY = y1 - y0;
        if (step < 1 || (runX == 0 && runY == 0) || runX % step != 0 || runY % step != 0)
            return false;

        var stepsX = runX / step;
        var stepsY = runY / step;
        var count = Math.Max(Math.Abs(stepsX), Math.Abs(stepsY));
        if (count == 0 || (stepsX != 0 && stepsY != 0 && Math.Abs(stepsX) != Math.Abs(stepsY)))
            return false;

        var stepX = stepsX == 0 ? 0 : Math.Sign(runX) * step;
        var stepY = stepsY == 0 ? 0 : Math.Sign(runY) * step;
        if (!TryAltitude(x0, y0, columns, rows, samples, out var previous))
            return false;

        var total = 0f;
        var net = 0f;
        for (var index = 1; index <= count; index++)
        {
            if (!TryAltitude(x0 + stepX * index, y0 + stepY * index, columns, rows, samples, out var next))
                return false;
            var stepChange = next - previous;
            total += MathF.Abs(stepChange);
            net += stepChange;
            previous = next;
        }

        change = new ElevationChange(total, net);
        return true;
    }

    /// <summary>
    /// Same walk as <see cref="TryDifference"/>, reading the stored sample at each half-block point.
    /// </summary>
    public static bool TryAlongGrid(HalfBlockAltitudes grid, int x0, int y0, int x1, int y1, out ElevationChange change)
    {
        change = default;
        var step = grid.Step;
        var runX = x1 - x0;
        var runY = y1 - y0;
        if (step < 1 || (runX == 0 && runY == 0) || runX % step != 0 || runY % step != 0)
            return false;

        var stepsX = runX / step;
        var stepsY = runY / step;
        var count = Math.Max(Math.Abs(stepsX), Math.Abs(stepsY));
        if (count == 0 || (stepsX != 0 && stepsY != 0 && Math.Abs(stepsX) != Math.Abs(stepsY)))
            return false;

        var stepX = stepsX == 0 ? 0 : Math.Sign(runX) * step;
        var stepY = stepsY == 0 ? 0 : Math.Sign(runY) * step;
        if (!TrySample(grid, x0, y0, out var previous))
            return false;

        var total = 0f;
        var net = 0f;
        for (var index = 1; index <= count; index++)
        {
            if (!TrySample(grid, x0 + stepX * index, y0 + stepY * index, out var next))
                return false;
            var stepChange = next - previous;
            total += MathF.Abs(stepChange);
            net += stepChange;
            previous = next;
        }

        change = new ElevationChange(total, net);
        return true;
    }

    private static bool TrySample(HalfBlockAltitudes grid, int cellX, int cellY, out float meters)
    {
        meters = 0;
        if (cellX % grid.Step != 0 || cellY % grid.Step != 0)
            return false;
        return grid.TryAt(cellX / grid.Step, cellY / grid.Step, out meters);
    }

    private static bool TryBlocks(int cell, int step, int blocks, out int first, out int last)
    {
        first = 0;
        last = 0;
        if (cell < 0 || cell > blocks * step)
            return false;
        if (cell % step == 0)
        {
            first = Math.Max(0, cell / step - 1);
            last = Math.Min(blocks - 1, cell / step);
            return first <= last;
        }

        first = last = cell / step;
        return first >= 0 && first < blocks;
    }
}
