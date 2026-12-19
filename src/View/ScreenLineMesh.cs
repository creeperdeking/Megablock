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
        uniform float vertex_colors = 0.0;

        void vertex() {
            vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
            float pixels_per_local = max(length(basis), 0.00001);
            VERTEX += UV * (screen_width * 0.5) / pixels_per_local;
        }

        void fragment() {
            COLOR = mix(line_color, COLOR, vertex_colors);
        }
        """;

    // Transport quads carry both endpoint offsets. Resolve the actual tangent after
    // zooming so even a short shared-corridor taper gets perpendicular sleepers.
    internal enum Pattern { Solid = 1, Boulevard, Highway, Freight }

    internal static ShaderMaterial TransportMaterial()
    {
        var material = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = """
                shader_type canvas_item;
                render_mode unshaded;
                uniform vec4 casing : source_color;
                varying vec2 point_px;
                varying float length_px;
                varying float half_width;
                varying flat float pattern;

                void vertex() {
                    vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
                    float scale = max(length(basis), 0.00001);
                    vec2 axis = normalize(CUSTOM0.xy);
                    vec2 normal = vec2(-axis.y, axis.x);
                    vec2 delta = CUSTOM0.xy * scale + normal * (CUSTOM0.w - CUSTOM0.z);
                    length_px = length(delta);
                    vec2 tangent = delta / length_px;
                    pattern = abs(UV.x);
                    half_width = abs(UV.y);
                    float extent = pattern == 4.0 ? 4.5 : half_width + (pattern == 2.0 ? 1.3 : 0.6);
                    float cap = sign(UV.x) * (half_width + 1.3);
                    float side = sign(UV.y) * extent;
                    bool end_point = UV.x > 0.0;
                    point_px = vec2((end_point ? length_px : 0.0) + cap, side);
                    vec2 shift = normal * (end_point ? CUSTOM0.w : CUSTOM0.z);
                    VERTEX += (shift + tangent * cap + vec2(-tangent.y, tangent.x) * side) / scale;
                }

                void fragment() {
                    float beyond = max(-point_px.x, point_px.x - length_px);
                    float d = length(vec2(max(beyond, 0.0), point_px.y));
                    float edge = d - half_width;
                    if (pattern == 2.0) {
                        COLOR.rgb = mix(COLOR.rgb, casing.rgb, smoothstep(-0.5, 0.5, edge));
                        edge -= 0.7;
                    } else if (pattern == 3.0) {
                        COLOR.rgb = mix(casing.rgb, COLOR.rgb, smoothstep(0.1, 1.1, abs(point_px.y)));
                    } else if (pattern == 4.0) {
                        float tick = abs(mod(point_px.x, 9.0) - 4.5) - 0.7;
                        edge = min(edge, max(max(tick, abs(point_px.y) - 4.0), beyond));
                    }
                    COLOR.a *= 1.0 - smoothstep(-0.5, 0.5, edge);
                }
                """
            }
        };
        material.SetShaderParameter("casing", InfrastructureStyle.Casing);
        return material;
    }

    private static Shader? _shader;

    public static ShaderMaterial Material(float screenWidth, Color color)
    {
        var material = new ShaderMaterial { Shader = Shader() };
        material.SetShaderParameter("screen_width", screenWidth);
        material.SetShaderParameter("line_color", color);
        return material;
    }

    public static ArrayMesh? FromPolylines(IReadOnlyList<Vector2[]> lines) => FromPolylines(lines, null, null);

    /// <summary>
    /// <paramref name="widthScales"/> multiplies the material width per line. One means the uniform stroke.
    /// <paramref name="colors"/> tints each line when the material's vertex_colors uniform is 1.
    /// </summary>
    public static ArrayMesh? FromPolylines(IReadOnlyList<Vector2[]> lines, IReadOnlyList<float>? widthScales, IReadOnlyList<Color>? colors = null,
        IReadOnlyList<Vector2[]?>? screenOffsets = null) =>
        FromPolylines(lines, widthScales, colors, screenOffsets, null);

    internal static ArrayMesh? FromPolylines(IReadOnlyList<Vector2[]> lines, IReadOnlyList<float>? widthScales,
        IReadOnlyList<Color>? colors, IReadOnlyList<Vector2[]?>? screenOffsets, IReadOnlyList<Pattern>? patterns)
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
        var transport = patterns == null ? null : new float[count * 16];
        var painted = colors == null ? null : new Color[count * 4];
        var quad = 0;
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var scale = widthScales != null && lineIndex < widthScales.Count ? widthScales[lineIndex] : 1f;
            var color = colors != null && lineIndex < colors.Count ? colors[lineIndex] : Colors.White;
            for (var index = 1; index < line.Length; index++)
            {
                if (transport != null)
                {
                    var a = line[index - 1];
                    var b = line[index];
                    if (a.DistanceSquaredTo(b) < MinLengthSquared) continue;
                    var shifts = screenOffsets?[lineIndex];
                    WriteTransportQuad(vertices, uvs, indices, transport, quad, a, b, scale, patterns![lineIndex],
                        shifts?[index - 1] ?? Vector2.Zero, shifts?[index] ?? Vector2.Zero);
                }
                else if (!WriteQuad(vertices, uvs, indices, quad, line[index - 1], line[index], scale))
                    continue;
                // UV already carries the extrusion in half-width units.
                // Add each endpoint's centerline displacement in the same
                // units (the infrastructure material has screen_width = 1).
                if (transport == null && screenOffsets?[lineIndex] is { } offsets)
                {
                    int first = quad * 4;
                    uvs[first] += 2 * offsets[index - 1];
                    uvs[first + 1] += 2 * offsets[index - 1];
                    uvs[first + 2] += 2 * offsets[index];
                    uvs[first + 3] += 2 * offsets[index];
                }
                if (painted != null)
                {
                    var vertex = quad * 4;
                    painted[vertex] = color;
                    painted[vertex + 1] = color;
                    painted[vertex + 2] = color;
                    painted[vertex + 3] = color;
                }

                quad++;
            }
        }

        return Surface(vertices, uvs, indices, painted, transport);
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

        return Surface(vertices, uvs, indices, null);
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
        WriteIndices(indices, quad, vertex);
        return true;
    }

    private static void WriteTransportQuad(Vector2[] vertices, Vector2[] uvs, int[] indices, float[] data,
        int quad, Vector2 a, Vector2 b, float width, Pattern pattern, Vector2 startShift, Vector2 endShift)
    {
        Vector2 delta = b - a;
        Vector2 normal = new Vector2(-delta.Y, delta.X).Normalized();
        int first = quad * 4;
        for (int j = 0; j < 4; j++)
        {
            int v = first + j;
            vertices[v] = j < 2 ? a : b;
            // Signs identify corners, magnitudes encode pattern and half-width.
            uvs[v] = new Vector2(j < 2 ? -(float)pattern : (float)pattern, j is 0 or 3 ? width / 2 : -width / 2);
            data[4 * v] = delta.X;
            data[4 * v + 1] = delta.Y;
            data[4 * v + 2] = normal.Dot(startShift);
            data[4 * v + 3] = normal.Dot(endShift);
        }
        WriteIndices(indices, quad, first);
    }

    private static void WriteIndices(int[] indices, int quad, int vertex)
    {
        var index = quad * 6;
        indices[index] = vertex;
        indices[index + 1] = vertex + 1;
        indices[index + 2] = vertex + 2;
        indices[index + 3] = vertex;
        indices[index + 4] = vertex + 2;
        indices[index + 5] = vertex + 3;
    }

    private static ArrayMesh Surface(Vector2[] vertices, Vector2[] uvs, int[] indices, Color[]? colors, float[]? transport = null)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        if (colors != null)
            arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        Mesh.ArrayFormat flags = 0;
        if (transport != null)
        {
            arrays[(int)Mesh.ArrayType.Custom0] = transport;
            flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
        if (transport != null) mesh.CustomAabb = mesh.GetAabb().Grow(32f / ViewScale.MinZoom);
        return mesh;
    }
}
