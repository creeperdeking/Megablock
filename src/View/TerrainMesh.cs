using Godot;

namespace Megablock;

/// <summary>
/// Vertex-colored terrain. One vertex per half-block sample, two triangles per sample cell.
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

    public static ArrayMesh? Build(HalfBlockAltitudes grid, float cellPixels)
    {
        if (grid.Columns < 2 || grid.Rows < 2)
            return null;

        var count = grid.Columns * grid.Rows;
        var vertices = new Vector3[count];
        var colors = new Color[count];
        var uvs = new Vector2[count];
        var step = grid.Step * cellPixels;
        for (var row = 0; row < grid.Rows; row++)
        {
            for (var column = 0; column < grid.Columns; column++)
            {
                var index = row * grid.Columns + column;
                vertices[index] = new Vector3(column * step, row * step, 0);
                colors[index] = Shade(grid.Meters[index]);
            }
        }

        var cellsX = grid.Columns - 1;
        var cellsY = grid.Rows - 1;
        var indices = new int[cellsX * cellsY * 6];
        var cursor = 0;
        for (var row = 0; row < cellsY; row++)
        {
            var rowStart = row * grid.Columns;
            var next = rowStart + grid.Columns;
            for (var column = 0; column < cellsX; column++)
            {
                var topLeft = rowStart + column;
                var topRight = topLeft + 1;
                var bottomLeft = next + column;
                var bottomRight = bottomLeft + 1;
                indices[cursor++] = topLeft;
                indices[cursor++] = topRight;
                indices[cursor++] = bottomRight;
                indices[cursor++] = topLeft;
                indices[cursor++] = bottomRight;
                indices[cursor++] = bottomLeft;
            }
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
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
