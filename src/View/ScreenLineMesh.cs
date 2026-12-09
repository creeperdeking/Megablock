using Godot;

namespace Megablock;

/// <summary>
/// Wide lines stored as a mesh. A shader keeps the stroke a fixed number of screen pixels
/// while the camera zooms, so the line is not rebuilt on the CPU.
/// </summary>
public static class ScreenLineMesh
{
    private const float MinLengthSquared = 1e-4f;

    private const string ShaderCode =
        """
        shader_type canvas_item;
        render_mode unshaded;

        uniform float screen_width = 2.0;
        uniform vec4 line_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);

        void vertex() {
            vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
            float pixels_per_local = max(length(basis), 0.00001);
            VERTEX += UV * (screen_width * 0.5) / pixels_per_local;
        }

        void fragment() {
            COLOR = line_color;
        }
        """;

    private static Shader? _shader;

    public static ShaderMaterial Material(float screenWidth, Color color)
    {
        var material = new ShaderMaterial { Shader = Shader() };
        material.SetShaderParameter("screen_width", screenWidth);
        material.SetShaderParameter("line_color", color);
        return material;
    }

    public static ArrayMesh? FromPolylines(IReadOnlyList<Vector2[]> lines) => FromPolylines(lines, null);

    /// <summary>
    /// <paramref name="widthScales"/> multiplies the material width per line. One means the uniform stroke.
    /// </summary>
    public static ArrayMesh? FromPolylines(IReadOnlyList<Vector2[]> lines, IReadOnlyList<float>? widthScales)
    {
        var count = 0;
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            for (var index = 1; index < line.Length; index++)
            {
                if (line[index].DistanceSquaredTo(line[index - 1]) >= MinLengthSquared)
                    count++;
            }
        }

        if (count == 0)
            return null;

        Allocate(count, out var vertices, out var uvs, out var indices);
        var quad = 0;
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var scale = widthScales != null && lineIndex < widthScales.Count ? widthScales[lineIndex] : 1f;
            for (var index = 1; index < line.Length; index++)
            {
                if (WriteQuad(vertices, uvs, indices, quad, line[index - 1], line[index], scale))
                    quad++;
            }
        }

        return Surface(vertices, uvs, indices);
    }

    public static ArrayMesh? FromSegments(IReadOnlyList<(Vector2 A, Vector2 B)> segments)
    {
        var count = 0;
        foreach (var (a, b) in segments)
        {
            if (a.DistanceSquaredTo(b) >= MinLengthSquared)
                count++;
        }

        if (count == 0)
            return null;

        Allocate(count, out var vertices, out var uvs, out var indices);
        var quad = 0;
        foreach (var (a, b) in segments)
        {
            if (WriteQuad(vertices, uvs, indices, quad, a, b))
                quad++;
        }

        return Surface(vertices, uvs, indices);
    }

    private static Shader Shader()
    {
        if (_shader != null)
            return _shader;
        _shader = new Shader { Code = ShaderCode };
        return _shader;
    }

    private static void Allocate(int count, out Vector2[] vertices, out Vector2[] uvs, out int[] indices)
    {
        vertices = new Vector2[count * 4];
        uvs = new Vector2[count * 4];
        indices = new int[count * 6];
    }

    /// <summary>
    /// UV stores the extrusion: sideways by the unit perpendicular, and past each end by the same amount,
    /// so neighbouring segments overlap instead of leaving a gap.
    /// </summary>
    private static bool WriteQuad(Vector2[] vertices, Vector2[] uvs, int[] indices, int quad, Vector2 a, Vector2 b, float widthScale = 1f)
    {
        var delta = b - a;
        var lengthSquared = delta.LengthSquared();
        if (lengthSquared < MinLengthSquared)
            return false;

        var along = delta / Mathf.Sqrt(lengthSquared);
        var perp = new Vector2(-along.Y, along.X);
        if (widthScale != 1f)
        {
            along *= widthScale;
            perp *= widthScale;
        }
        var vertex = quad * 4;
        vertices[vertex] = a;
        vertices[vertex + 1] = a;
        vertices[vertex + 2] = b;
        vertices[vertex + 3] = b;
        uvs[vertex] = perp - along;
        uvs[vertex + 1] = -perp - along;
        uvs[vertex + 2] = -perp + along;
        uvs[vertex + 3] = perp + along;
        var index = quad * 6;
        indices[index] = vertex;
        indices[index + 1] = vertex + 1;
        indices[index + 2] = vertex + 2;
        indices[index + 3] = vertex;
        indices[index + 4] = vertex + 2;
        indices[index + 5] = vertex + 3;
        return true;
    }

    private static ArrayMesh Surface(Vector2[] vertices, Vector2[] uvs, int[] indices)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
