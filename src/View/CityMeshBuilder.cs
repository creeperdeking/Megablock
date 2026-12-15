using Godot;

namespace Megablock;

/// <summary>
/// Each placement draws its full footprint. Empty zoning is translucent.
/// </summary>
public static class CityMeshBuilder
{
    public static ArrayMesh Build(IReadOnlyList<Placement> placements, BlockTemplate template, float cellPixels)
    {
        int quads = placements.Count;
        if (quads == 0) return new ArrayMesh();
        var vertices = new Vector3[quads * 6];
        var uvs = new Vector2[vertices.Length];
        var colors = new Color[vertices.Length];
        var write = 0;
        for (int i=0;i<placements.Count;i++)
        {
            var placement=placements[i];
            var x0 = placement.X * cellPixels;
            var y0 = placement.Y * cellPixels;
            var x1 = x0 + template.Width * cellPixels;
            var y1 = y0 + template.Height * cellPixels;
            Array.Fill(colors, placement.Source is null ? new Color(.85f,.88f,.95f,.30f) : Colors.White, write, 6);
            WriteQuad(vertices, uvs, ref write, x0, y0, x1, y1);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Color] = colors;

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
