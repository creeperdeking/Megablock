using Godot;

namespace Megablock;

/// <summary>
/// Each half-block altitude sample sits at the center of one texel.
/// </summary>
public static class TerrainMesh
{
    private static readonly (float Meters, Color Color)[] Land =
    [
        (1f, new Color(198 / 255f, 176 / 255f, 118 / 255f)),
        (80f, new Color(126 / 255f, 142 / 255f, 74 / 255f)),
        (400f, new Color(78 / 255f, 108 / 255f, 62 / 255f)),
        (900f, new Color(142 / 255f, 112 / 255f, 72 / 255f)),
        (1700f, new Color(154 / 255f, 146 / 255f, 136 / 255f)),
        (3100f, new Color(214 / 255f, 208 / 255f, 198 / 255f)),
        (3600f, new Color(244 / 255f, 240 / 255f, 232 / 255f)),
    ];

    private static readonly (float Depth, Color Color)[] Sea =
    [
        (0f, new Color(118 / 255f, 186 / 255f, 188 / 255f)),
        (40f, new Color(52 / 255f, 140 / 255f, 162 / 255f)),
        (150f, new Color(28 / 255f, 96 / 255f, 128 / 255f)),
        (500f, new Color(14 / 255f, 54 / 255f, 88 / 255f)),
        (1200f, new Color(6 / 255f, 28 / 255f, 52 / 255f)),
    ];

    public static (ArrayMesh? Mesh, ImageTexture? Texture) Build(HalfBlockAltitudes? grid, float cellPixels)
    {
        if (grid == null || grid.Columns < 2 || grid.Rows < 2)
            return (null, null);

        var rgba = new byte[grid.Meters.Length * 4];
        for (int i = 0; i < grid.Meters.Length; i++)
        {
            var color = Shade(grid.Meters[i]);
            rgba[4 * i] = (byte)color.R8;
            rgba[4 * i + 1] = (byte)color.G8;
            rgba[4 * i + 2] = (byte)color.B8;
            rgba[4 * i + 3] = 255;
        }
        using var image = Image.CreateFromData(grid.Columns, grid.Rows, false, Image.Format.Rgba8, rgba);
        var step = grid.Step * cellPixels;
        float w = (grid.Columns - 1) * step, h = (grid.Rows - 1) * step;
        float u = 0.5f / grid.Columns, v = 0.5f / grid.Rows;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector2[] { new(0, 0), new(w, 0), new(w, h), new(0, h) };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(u, v), new(1 - u, v), new(1 - u, 1 - v), new(u, 1 - v) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return (mesh, ImageTexture.CreateFromImage(image));
    }

    public static Color Shade(float meters)
    {
        if (meters <= 0f)
            return Ramp(Sea, -meters);
        return Ramp(Land, meters);
    }

    private static Color Ramp((float At, Color Color)[] stops, float meters)
    {
        if (meters <= stops[0].At)
            return stops[0].Color;
        var last = stops[^1];
        if (meters >= last.At)
            return last.Color;
        for (var index = 1; index < stops.Length; index++)
        {
            var right = stops[index];
            if (meters > right.At)
                continue;
            var left = stops[index - 1];
            var span = right.At - left.At;
            var mix = span == 0f ? 0f : (meters - left.At) / span;
            return left.Color.Lerp(right.Color, mix);
        }

        return last.Color;
    }
}
