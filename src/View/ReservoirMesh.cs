using Godot;

namespace Megablock;

/// <summary>Blue water filling the polygon a dam closes against a contour.</summary>
public static class ReservoirMesh
{
    private static readonly Color Water = new(118 / 255f, 186 / 255f, 188 / 255f, 0.92f);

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
