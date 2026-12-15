using Godot;

namespace Megablock;

/// <summary>
/// Spacing and slide for the rulers on the top and left of the view.
/// Spacing and the slide are whole cells, so every mark sits on a cell corner.
/// Both the block editor and the city keep these rulers on the panel.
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
        var meters = spacingCells * EditorConstants.CellSizeMeters;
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

    /// <summary>
    /// City rulers, stuck to the top and left of the map panel.
    /// A mark's screen position is its cell times the zoom, so the scale grows and shrinks with the view.
    /// </summary>
    public static void DrawPinned(CanvasItem item, MapRulerState state, int cellsWide, int cellsHigh, Vector2 viewSize, Vector2 cameraCenter, float zoom) =>
        DrawPinned(item, state.SpacingX, state.SpacingY, state.OriginX, state.OriginY, cellsWide, cellsHigh, viewSize, cameraCenter, zoom);

    public static void DrawPinned(CanvasItem item, int spacingX, int spacingY, int originX, int originY, int cellsWide, int cellsHigh, Vector2 viewSize, Vector2 cameraCenter, float zoom)
    {
        if (viewSize.X < 10f || viewSize.Y < 10f || cellsWide < 1 || cellsHigh < 1)
            return;

        zoom = Math.Max(zoom, 0.0001f);
        var topLeft = cameraCenter - viewSize * 0.5f / zoom;
        var scale = new Vector2(1f / zoom, 1f / zoom);
        item.DrawSetTransform(topLeft, 0, scale);
        var thick = ScreenThickness;
        item.DrawRect(new Rect2(0, 0, viewSize.X, thick), UiKit.Panel, true);
        item.DrawRect(new Rect2(0, 0, thick, viewSize.Y), UiKit.Panel, true);
        item.DrawLine(new Vector2(0, thick), new Vector2(viewSize.X, thick), UiKit.PanelEdge, 1.5f);
        item.DrawLine(new Vector2(thick, 0), new Vector2(thick, viewSize.Y), UiKit.PanelEdge, 1.5f);
        var font = ThemeDB.FallbackFont;
        DrawPinnedAxis(item, font, originX, spacingX, cellsWide, topLeft.X, viewSize.X, zoom, thick, topLeft, scale, horizontal: true);
        DrawPinnedAxis(item, font, originY, spacingY, cellsHigh, topLeft.Y, viewSize.Y, zoom, thick, topLeft, scale, horizontal: false);
        item.DrawSetTransform(Vector2.Zero);
    }

    private static void DrawPinnedAxis(
        CanvasItem item,
        Font font,
        int origin,
        int spacing,
        int cells,
        float worldAtScreenZero,
        float span,
        float zoom,
        float thick,
        Vector2 topLeft,
        Vector2 scale,
        bool horizontal)
    {
        if (spacing < 1)
            return;

        const int fontSize = ScreenFont;
        var label = GapLabel(spacing);
        var textWidth = font.GetStringSize(label, HorizontalAlignment.Left, -1, fontSize).X;
        var ascent = font.GetAscent(fontSize);
        var baseline = (thick + ascent) * 0.5f;
        var stepPx = spacing * ViewScale.CellPixels * zoom;
        var showLabel = stepPx >= textWidth + 6f;
        var drawTicks = stepPx >= 1.5f;
        var cellAtStart = (int)Math.Floor(worldAtScreenZero / ViewScale.CellPixels);
        var first = cellAtStart < origin ? origin : origin + (cellAtStart - origin) / spacing * spacing;
        var placed = false;
        var guard = 0;
        for (var cell = first; cell <= cells && guard < 4096; cell += spacing, guard++)
        {
            var screen = (cell * ViewScale.CellPixels - worldAtScreenZero) * zoom;
            if (screen > span + stepPx)
                break;
            if (drawTicks && screen >= thick && screen <= span)
            {
                if (horizontal)
                    item.DrawLine(new Vector2(screen, thick * 0.42f), new Vector2(screen, thick), UiKit.Accent, 1.5f);
                else
                    item.DrawLine(new Vector2(thick * 0.42f, screen), new Vector2(thick, screen), UiKit.Accent, 1.5f);
            }

            if (!showLabel || cell + spacing > cells)
                continue;
            var mid = screen + stepPx * 0.5f;
            if (mid - textWidth * 0.5f < thick || mid + textWidth * 0.5f > span)
                continue;
            DrawPinnedLabel(item, font, fontSize, label, textWidth, baseline, mid, topLeft, zoom, scale, horizontal);
            placed = true;
        }

        if (!showLabel || placed || textWidth + thick + 8f > span)
            return;
        DrawPinnedLabel(item, font, fontSize, label, textWidth, baseline, (thick + span) * 0.5f, topLeft, zoom, scale, horizontal);
    }

    private static void DrawPinnedLabel(
        CanvasItem item,
        Font font,
        int fontSize,
        string label,
        float textWidth,
        float baseline,
        float mid,
        Vector2 topLeft,
        float zoom,
        Vector2 scale,
        bool horizontal)
    {
        if (horizontal)
        {
            item.DrawString(font, new Vector2(mid - textWidth * 0.5f, baseline), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
            return;
        }

        var at = topLeft + new Vector2(baseline, mid) / zoom;
        item.DrawSetTransform(at, -Mathf.Pi / 2f, scale);
        item.DrawString(font, new Vector2(-textWidth * 0.5f, 0), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
        item.DrawSetTransform(topLeft, 0, scale);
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
