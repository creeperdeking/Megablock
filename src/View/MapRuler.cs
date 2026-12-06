using Godot;

namespace Megablock;

/// <summary>
/// Spacing and slide for the rulers drawn on the top and left edges of the map.
/// Spacing and the slide are whole cells, so every mark sits on a cell corner.
/// </summary>
public sealed class MapRulerState
{
    public const int MinSpacing = 1;
    public const int MaxSpacing = 1024;

    /// <summary>
    /// Cells between the map edge and the ruler. The ring road extends one cell
    /// outside the edge, and one more cell keeps the ruler off that road.
    /// </summary>
    public const float OffsetCells = 2f;

    public const float ThicknessCells = 2f;

    public int SpacingX { get; private set; } = 10;
    public int SpacingY { get; private set; } = 10;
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

    public static void Draw(CanvasItem item, MapRulerState state, int cellsWide, int cellsHigh) =>
        Draw(item, state.SpacingX, state.SpacingY, state.OriginX, state.OriginY, cellsWide, cellsHigh);

    public static void Draw(CanvasItem item, int spacingX, int spacingY, int originX, int originY, int cellsWide, int cellsHigh)
    {
        if (cellsWide < 1 || cellsHigh < 1 || spacingX < 1 || spacingY < 1)
            return;

        var pixels = ViewScale.CellPixels;
        var thick = pixels * ThicknessCells;
        var gap = pixels * OffsetCells;
        var width = cellsWide * pixels;
        var height = cellsHigh * pixels;
        var panel = UiKit.Panel;
        item.DrawRect(new Rect2(0, -(gap + thick), width, thick), panel, true);
        item.DrawRect(new Rect2(-(gap + thick), 0, thick, height), panel, true);
        item.DrawRect(new Rect2(-(gap + thick), -(gap + thick), thick, thick), panel, true);
        item.DrawLine(new Vector2(0, -gap), new Vector2(width, -gap), UiKit.PanelEdge, 1);
        item.DrawLine(new Vector2(-gap, 0), new Vector2(-gap, height), UiKit.PanelEdge, 1);

        var font = ThemeDB.FallbackFont;
        const int fontSize = 11;
        DrawAxis(item, originX, spacingX, cellsWide, font, fontSize, gap, thick, pixels, horizontal: true);
        DrawAxis(item, originY, spacingY, cellsHigh, font, fontSize, gap, thick, pixels, horizontal: false);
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
        bool horizontal)
    {
        var label = $"{spacing * SimConstants.CellSizeMeters:0} m";
        var textWidth = font.GetStringSize(label, HorizontalAlignment.Left, -1, fontSize).X;
        var step = spacing * pixels;
        var showLabel = step >= textWidth + 6f;
        for (var cell = origin; cell <= cells; cell += spacing)
        {
            var at = cell * pixels;
            if (horizontal)
                item.DrawLine(new Vector2(at, -(gap + thick * 0.58f)), new Vector2(at, -gap), UiKit.Accent, 1);
            else
                item.DrawLine(new Vector2(-(gap + thick * 0.58f), at), new Vector2(-gap, at), UiKit.Accent, 1);

            if (!showLabel || cell + spacing > cells)
                continue;
            var mid = at + step * 0.5f;
            if (horizontal)
            {
                item.DrawString(font, new Vector2(mid - textWidth * 0.5f, -(gap + thick * 0.38f)), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
            }
            else
            {
                item.DrawSetTransform(new Vector2(-(gap + thick * 0.28f), mid), -Mathf.Pi / 2f);
                item.DrawString(font, new Vector2(-textWidth * 0.5f, 0), label, HorizontalAlignment.Left, -1, fontSize, UiKit.Muted);
                item.DrawSetTransform(Vector2.Zero, 0);
            }
        }
    }

    private static int Mod(int value, int spacing)
    {
        var remainder = value % spacing;
        return remainder < 0 ? remainder + spacing : remainder;
    }
}
