using Godot;

namespace Megablock;

/// <summary>
/// Spacing and slide for the rulers drawn on the top and left edges of the map.
/// Spacing and the slide are whole cells, so every mark sits on a cell corner.
/// </summary>
public sealed class MapRulerState
{
    public const int MinSpacing = 1;
    public const int MaxSpacing = 65536;

    /// <summary>Cells between the map edge and the ruler in the block editor.</summary>
    public const float OffsetCells = 2f;

    public const float ThicknessCells = 2f;

    /// <summary>Screen pixels for the city ruler, so it stays readable when the map is zoomed out.</summary>
    public const float ScreenGap = 14f;
    public const float ScreenThickness = 28f;
    public const int ScreenFont = 13;

    /// <summary>10 km, on the 3 m cell grid. 3333 cells is 9999 m.</summary>
    public const int CitySpacingCells = 3333;

    public int SpacingX { get; private set; } = CitySpacingCells;
    public int SpacingY { get; private set; } = CitySpacingCells;
    public int OriginX { get; private set; }
    public int OriginY { get; private set; }

    public event Action? Changed;

    public void SetSpacing(bool horizontal, int cells)
    {
        cells = Math.Clamp(cells, MinSpacing, MaxSpacing);
        if (horizontal)
        {
            if (cells == SpacingX)
                return;
            SpacingX = cells;
            OriginX = Mod(OriginX, SpacingX);
        }
        else
        {
            if (cells == SpacingY)
                return;
            SpacingY = cells;
            OriginY = Mod(OriginY, SpacingY);
        }

        Changed?.Invoke();
    }

    public void SetOrigin(bool horizontal, int cells)
    {
        cells = Mod(cells, horizontal ? SpacingX : SpacingY);
        if (horizontal)
        {
            if (cells == OriginX)
                return;
            OriginX = cells;
        }
        else
        {
            if (cells == OriginY)
                return;
            OriginY = cells;
        }

        Changed?.Invoke();
    }

    public static void Draw(CanvasItem item, MapRulerState state, int cellsWide, int cellsHigh, float zoom = 1f, bool constantScreenSize = false) =>
        Draw(item, state.SpacingX, state.SpacingY, state.OriginX, state.OriginY, cellsWide, cellsHigh, zoom, constantScreenSize);

    public static void Margins(float zoom, bool constantScreenSize, out float gapWorld, out float outerWorld)
    {
        if (!constantScreenSize)
        {
            gapWorld = ViewScale.CellPixels * OffsetCells;
            outerWorld = gapWorld + ViewScale.CellPixels * ThicknessCells;
            return;
        }

        var z = Math.Max(zoom, 0.0001f);
        gapWorld = ScreenGap / z;
        outerWorld = gapWorld + ScreenThickness / z;
    }

    public static string GapLabel(int spacingCells)
    {
        var meters = spacingCells * SimConstants.CellSizeMeters;
        if (meters >= 950f)
        {
            var km = meters / 1000f;
            var rounded = MathF.Round(km);
            if (MathF.Abs(km - rounded) <= 0.05f)
                return $"{(int)rounded} km";
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{km:0.#} km");
        }

        var whole = MathF.Round(meters);
        if (MathF.Abs(meters - whole) < 0.05f)
            return $"{(int)whole} m";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{meters:0.#} m");
    }

    public static void Draw(CanvasItem item, int spacingX, int spacingY, int originX, int originY, int cellsWide, int cellsHigh, float zoom = 1f, bool constantScreenSize = false)
    {
        if (cellsWide < 1 || cellsHigh < 1 || spacingX < 1 || spacingY < 1)
            return;

        var scale = Vector2.One;
        var unit = 1f;
        if (constantScreenSize)
        {
            unit = Math.Max(zoom, 0.0001f);
            scale = new Vector2(1f / unit, 1f / unit);
            item.DrawSetTransform(Vector2.Zero, 0, scale);
        }

        var pixels = ViewScale.CellPixels * unit;
        var thick = constantScreenSize ? ScreenThickness : ViewScale.CellPixels * ThicknessCells;
        var gap = constantScreenSize ? ScreenGap : ViewScale.CellPixels * OffsetCells;
        var fontSize = constantScreenSize ? ScreenFont : 11;
        var lineW = constantScreenSize ? 1.5f : 1f;
        var width = cellsWide * pixels;
        var height = cellsHigh * pixels;
        var panel = UiKit.Panel;
        item.DrawRect(new Rect2(0, -(gap + thick), width, thick), panel, true);
        item.DrawRect(new Rect2(-(gap + thick), 0, thick, height), panel, true);
        item.DrawRect(new Rect2(-(gap + thick), -(gap + thick), thick, thick), panel, true);
        item.DrawLine(new Vector2(0, -gap), new Vector2(width, -gap), UiKit.PanelEdge, lineW);
        item.DrawLine(new Vector2(-gap, 0), new Vector2(-gap, height), UiKit.PanelEdge, lineW);

        var font = ThemeDB.FallbackFont;
        DrawAxis(item, originX, spacingX, cellsWide, font, fontSize, gap, thick, pixels, lineW, scale, unit, horizontal: true);
        DrawAxis(item, originY, spacingY, cellsHigh, font, fontSize, gap, thick, pixels, lineW, scale, unit, horizontal: false);
        if (constantScreenSize)
            item.DrawSetTransform(Vector2.Zero, 0);
    }

    private static void DrawAxis(
        CanvasItem item,
        int origin,
        int spacing,
        int cells,
        Font font,
        int fontSize,
        float gap,
        float thick,
        float pixels,
        float lineW,
        Vector2 scale,
        float unit,
        bool horizontal)
    {
        var label = GapLabel(spacing);
        var textWidth = font.GetStringSize(label, HorizontalAlignment.Left, -1, fontSize).X;
        var step = spacing * pixels;
        var showLabel = step >= textWidth + 6f;
        for (var cell = origin; cell <= cells; cell += spacing)
        {
            var at = cell * pixels;
            if (horizontal)
                item.DrawLine(new Vector2(at, -(gap + thick * 0.58f)), new Vector2(at, -gap), UiKit.Accent, lineW);
            else
                item.DrawLine(new Vector2(-(gap + thick * 0.58f), at), new Vector2(-gap, at), UiKit.Accent, lineW);

            if (!showLabel || cell + spacing > cells)
                continue;
            var mid = at + step * 0.5f;
            if (horizontal)
            {
                item.DrawString(font, new Vector2(mid - textWidth * 0.5f, -(gap + thick * 0.38f)), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
            }
            else
            {
                var originPoint = new Vector2(-(gap + thick * 0.28f), mid) / unit;
                item.DrawSetTransform(originPoint, -Mathf.Pi / 2f, scale);
                item.DrawString(font, new Vector2(-textWidth * 0.5f, 0), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
                item.DrawSetTransform(Vector2.Zero, 0, scale);
            }
        }
    }

    private static int Mod(int value, int spacing)
    {
        var remainder = value % spacing;
        return remainder < 0 ? remainder + spacing : remainder;
    }
}
