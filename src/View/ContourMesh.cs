using Godot;

namespace Megablock;

public static class ContourMesh
{
    private static readonly Color Minor = new(0.42f, 0.32f, 0.18f, 0.72f);
    private static readonly Color Index = new(0.16f, 0.11f, 0.07f, 0.95f);

    public static ArrayMesh? Build(IReadOnlyList<ContourSegment> lines, float cellPixels)
    {
        var count = 0;
        foreach (var line in lines)
        {
            if (!line.SeaLevel)
                count++;
        }

        if (count == 0)
            return null;

        var vertices = new Vector2[count * 2];
        var colors = new Color[count * 2];
        var write = 0;
        foreach (var line in lines)
        {
            if (line.SeaLevel)
                continue;
            var color = line.Index ? Index : Minor;
            vertices[write] = new Vector2(line.X0, line.Y0) * cellPixels;
            vertices[write + 1] = new Vector2(line.X1, line.Y1) * cellPixels;
            colors[write] = color;
            colors[write + 1] = color;
            write += 2;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
        return mesh;
    }

    /// <summary>
    /// Group by start point, but include segments that cross a chunk edge in its bounds.
    /// </summary>
    public static ContourChunk[] BuildChunks(IReadOnlyList<ContourSegment> lines, float cellPixels, float chunkWorld)
    {
        var groups = new Dictionary<(int X, int Y), List<ContourSegment>>();
        foreach (var line in lines)
        {
            if (line.SeaLevel || chunkWorld <= 1f)
                continue;
            var key = ((int)MathF.Floor(line.X0 * cellPixels / chunkWorld), (int)MathF.Floor(line.Y0 * cellPixels / chunkWorld));
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<ContourSegment>();
                groups[key] = list;
            }

            list.Add(line);
        }

        var chunks = new List<ContourChunk>(groups.Count);
        foreach (var list in groups.Values)
        {
            var mesh = Build(list, cellPixels);
            if (mesh == null)
                continue;
            var bounds = mesh.GetAabb();
            chunks.Add(new ContourChunk(mesh, new Rect2(bounds.Position.X, bounds.Position.Y, bounds.Size.X, bounds.Size.Y)));
        }

        return chunks.ToArray();
    }
}

public readonly record struct ContourChunk(ArrayMesh Mesh, Rect2 Bounds);
