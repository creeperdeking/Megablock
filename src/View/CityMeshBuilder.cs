using Godot;

namespace Megablock;

/// <summary>
/// One mesh for the entire map. The shader keeps borders thin at every zoom.
/// </summary>
public static class CityMeshBuilder
{
    private static readonly Color Developed = new("e5c595");
    private static readonly Color Undeveloped = new("badcf078");

    public static ShaderMaterial CreateMaterial() => new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type canvas_item;

                void fragment() {
                    vec2 pixel = fwidth(UV);
                    vec2 distance_px = min(UV, 1.0 - UV) / pixel;
                    float edge = 1.0 - smoothstep(0.0, 1.0, min(distance_px.x, distance_px.y));
                    COLOR.rgb *= 1.0 - 0.32 * edge;
                }
                """
        }
    };

    public static ArrayMesh Build(IReadOnlyList<Placement> placements, float cellPixels)
    {
        int quads = placements.Count;
        if (quads == 0) return new ArrayMesh();
        var vertices = new Vector3[quads * 6];
        var uvs = new Vector2[vertices.Length];
        var colors = new Color[vertices.Length];
        var write = 0;
        for (int i = 0; i < placements.Count; i++)
        {
            var placement = placements[i];
            var x0 = placement.X * cellPixels;
            var y0 = placement.Y * cellPixels;
            var x1 = x0 + EditorConstants.BlockCells * cellPixels;
            var y1 = y0 + EditorConstants.BlockCells * cellPixels;
            Array.Fill(colors, placement.Source is null ? Undeveloped : Developed, write, 6);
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
