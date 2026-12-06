using Godot;

namespace Megablock;

/// <summary>
/// One generated mesh per template. Every placement of that template is a quad
/// in the mesh, textured with the baked block. Cells are not nodes.
/// </summary>
public static class CityMeshBuilder
{
    public static ArrayMesh Build(IReadOnlyList<Placement> placements, int cellWidth, int cellHeight, float cellPixels)
    {
        var vertices = new Vector3[placements.Count * 6];
        var uvs = new Vector2[placements.Count * 6];
        var write = 0;
        foreach (var placement in placements)
        {
            var x0 = placement.X * cellPixels;
            var y0 = placement.Y * cellPixels;
            var x1 = x0 + cellWidth * cellPixels;
            var y1 = y0 + cellHeight * cellPixels;
            WriteQuad(vertices, uvs, ref write, x0, y0, x1, y1);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static void WriteQuad(Vector3[] vertices, Vector2[] uvs, ref int write, float x0, float y0, float x1, float y1)
    {
        vertices[write] = new Vector3(x0, y0, 0);
        uvs[write++] = new Vector2(0, 0);
        vertices[write] = new Vector3(x1, y0, 0);
        uvs[write++] = new Vector2(1, 0);
        vertices[write] = new Vector3(x1, y1, 0);
        uvs[write++] = new Vector2(1, 1);

        vertices[write] = new Vector3(x0, y0, 0);
        uvs[write++] = new Vector2(0, 0);
        vertices[write] = new Vector3(x1, y1, 0);
        uvs[write++] = new Vector2(1, 1);
        vertices[write] = new Vector3(x0, y1, 0);
        uvs[write++] = new Vector2(0, 1);
    }
}
