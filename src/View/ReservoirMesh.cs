using Godot;

namespace Megablock;

/// <summary>Blue water filling the polygon a dam closes against a contour.</summary>
public static class ReservoirMesh
{
    private static readonly Color Water = new(118 / 255f, 186 / 255f, 188 / 255f, 0.92f);

    private const string CheckerCode =
        """
        shader_type canvas_item;
        render_mode unshaded, blend_mix;

        uniform float pitch = 8.0;
        uniform vec4 dark : source_color = vec4(0.463, 0.729, 0.737, 0.78);
        uniform vec4 pale : source_color = vec4(0.86, 0.94, 0.94, 0.22);

        void fragment() {
            vec2 cell = floor(FRAGCOORD.xy / pitch);
            COLOR = mod(cell.x + cell.y, 2.0) < 0.5 ? dark : pale;
        }
        """;

    private static Shader? _checker;

    /// <summary>Screen-space checks for a lake whose dam crosses no river.</summary>
    public static ShaderMaterial CheckerMaterial()
    {
        _checker ??= new Shader { Code = CheckerCode };
        return new ShaderMaterial { Shader = _checker };
    }

    public static ArrayMesh? Build(IReadOnlyList<(float X, float Y)[]> lakes, float cellPixels)
    {
        var shapes = new List<(Vector2[] Polygon, int[] Indices)>();
        var vertices = 0;
        var indices = 0;
        foreach (var lake in lakes)
        {
            if (lake.Length < 3)
                continue;
            var polygon = new Vector2[lake.Length];
            for (var index = 0; index < lake.Length; index++)
                polygon[index] = new Vector2(lake[index].X, lake[index].Y) * cellPixels;
            var triangles = Triangulate(polygon);
            if (triangles == null)
                continue;
            shapes.Add((polygon, triangles));
            vertices += polygon.Length;
            indices += triangles.Length;
        }

        if (shapes.Count == 0)
            return null;

        var points = new Vector3[vertices];
        var colors = new Color[vertices];
        var uvs = new Vector2[vertices];
        var indexBuffer = new int[indices];
        var vertex = 0;
        var cursor = 0;
        foreach (var (polygon, triangles) in shapes)
        {
            for (var index = 0; index < polygon.Length; index++)
            {
                points[vertex + index] = new Vector3(polygon[index].X, polygon[index].Y, 0);
                colors[vertex + index] = Water;
            }

            for (var index = 0; index < triangles.Length; index++)
                indexBuffer[cursor++] = vertex + triangles[index];
            vertex += polygon.Length;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indexBuffer;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static int[]? Triangulate(Vector2[] polygon)
    {
        var direct = Geometry2D.TriangulatePolygon(polygon);
        if (direct.Length >= 3)
            return direct;
        var reversed = (Vector2[])polygon.Clone();
        Array.Reverse(reversed);
        var flipped = Geometry2D.TriangulatePolygon(reversed);
        if (flipped.Length < 3)
            return null;
        for (var index = 0; index < flipped.Length; index++)
            flipped[index] = polygon.Length - 1 - flipped[index];
        return flipped;
    }
}
