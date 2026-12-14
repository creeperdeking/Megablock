using Godot;

namespace Megablock;

/// <summary>
/// Only the built and buildable slices need geometry. Omit the capped portion of
/// the same texture. The faded area shows remaining zoning capacity.
/// </summary>
public static class CityMeshBuilder
{
    public static ArrayMesh Build(IReadOnlyList<Placement> placements, BlockTemplate template, float cellPixels)
    {
        var bands = new (float Built,float Allowed)[placements.Count];
        int quads=0;
        for (int i=0;i<placements.Count;i++)
        {
            var (built,allowed)=placements[i].Stock?.DevelopmentBands(template.Stats) ?? (1d,1d);
            bands[i]=((float)built,(float)allowed);
            if (bands[i].Built>0) quads++;
            if (bands[i].Built<bands[i].Allowed) quads++;
        }
        if (quads==0) return new ArrayMesh();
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
            var (built,allowed)=bands[i];
            float top=1-allowed;
            float cut=1-built;
            float split=y0+(y1-y0)*cut;
            if (built<allowed)
            {
                Array.Fill(colors,new Color(.85f,.88f,.95f,.30f),write,6);
                WriteQuad(vertices,uvs,ref write,x0,y0+(y1-y0)*top,x1,split,top,cut);
            }
            if (built>0)
            {
                Array.Fill(colors,Colors.White,write,6);
                WriteQuad(vertices,uvs,ref write,x0,split,x1,y1,cut,1);
            }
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

    private static void WriteQuad(Vector3[] vertices, Vector2[] uvs, ref int write, float x0, float y0, float x1, float y1,
        float top,float bottom)
    {
        vertices[write] = new Vector3(x0, y0, 0);
        uvs[write++] = new Vector2(0, top);
        vertices[write] = new Vector3(x1, y0, 0);
        uvs[write++] = new Vector2(1, top);
        vertices[write] = new Vector3(x1, y1, 0);
        uvs[write++] = new Vector2(1, bottom);

        vertices[write] = new Vector3(x0, y0, 0);
        uvs[write++] = new Vector2(0, top);
        vertices[write] = new Vector3(x1, y1, 0);
        uvs[write++] = new Vector2(1, bottom);
        vertices[write] = new Vector3(x0, y1, 0);
        uvs[write++] = new Vector2(0, bottom);
    }
}
