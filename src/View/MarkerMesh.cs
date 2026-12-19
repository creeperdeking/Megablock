using Godot;
using Megablock.Sim;

namespace Megablock;

/// <summary>One indexed quad per marker. Only the shader depends on the camera.</summary>
internal static class MarkerMesh
{
    private static readonly Vector2[] Corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)];

    internal static ShaderMaterial SymbolMaterial(bool stations = false)
    {
        var material = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = """
                shader_type canvas_item;
                render_mode unshaded;
                uniform vec4 outline : source_color;
                uniform bool stations;
                varying vec2 p;
                varying float radius;
                varying float shape;

                void vertex() {
                    vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
                    radius = CUSTOM0.x;
                    shape = CUSTOM0.y;
                    p = UV * (radius + 2.0);
                    VERTEX += p / max(length(basis), 0.00001);
                }

                void fragment() {
                    float d = length(p) - radius;
                    if (shape == 1.0) d = max(abs(p.x), abs(p.y)) - radius;
                    if (shape == 2.0) d = (abs(p.x) + abs(p.y) - radius) * 0.7071;
                    if (shape == 3.0) d = max(p.y - radius * 0.65, 0.866 * abs(p.x) - 0.5 * (p.y + radius));
                    if (shape == 4.0) d = max(abs(p.y), dot(abs(p), vec2(0.8660254, 0.5))) - radius * 0.8660254;
                    vec3 fill = stations ? COLOR.rgb : mix(COLOR.rgb, vec3(1.0), smoothstep(-1.6, -0.6, d));
                    COLOR = vec4(mix(fill, outline.rgb, smoothstep(-0.4, 0.4, d)),
                                 COLOR.a * (1.0 - smoothstep(0.6, 1.6, d)));
                }
                """
            }
        };
        material.SetShaderParameter("outline", InfrastructureStyle.Outline);
        material.SetShaderParameter("stations", stations);
        return material;
    }

    internal static ArrayMesh? GatewayDiff(ReferenceDiff diff) =>
        Symbols(diff.ExtraGateways.Length + diff.MissingGateways.Length, i =>
        {
            bool extra = i < diff.ExtraGateways.Length;
            var g = extra ? diff.ExtraGateways[i] : diff.MissingGateways[i - diff.ExtraGateways.Length];
            return (new Vector2(g.X, g.Y), extra ? 12f : 10f, (int)g.Kind + 1,
                new Color(extra ? "ff736eb0" : "63fbffb0"));
        });

    internal static ArrayMesh? Gateways(IReadOnlyList<CityGateway> gateways) =>
        Symbols(gateways.Count, i =>
        {
            var g = gateways[i];
            var center = new Vector2(g.X, g.Y);
            return g.Kind switch
            {
                CityGatewayKind.Seaport => (center, 6f, 1, new Color("1971c2")),
                CityGatewayKind.Airport => (center, 9f, 2, new Color("22d3ee")),
                CityGatewayKind.RailDepot => (center, 7.5f, 4, new Color("cc692e")),
                _ => (center, 8f, 3, new Color("ffb020"))
            };
        });

    internal static ArrayMesh? Stations(IReadOnlyList<RailStation> stations) =>
        Symbols(stations.Count, i =>
        {
            var s = stations[i];
            var at = new Vector2((float)s.XCells, (float)s.YCells);
            if (s.IsHub) return (at, 5.2f, 0, InfrastructureStyle.Hub);
            var symbol = InfrastructureStyle.Rail(s.Mode);
            return (at, symbol.Radius, symbol.Shape, symbol.Color);
        });

    private static ArrayMesh? Symbols(int count, Func<int, (Vector2, float, int, Color)> symbol)
    {
        if (count == 0) return null;
        var batch = new Quads(count);
        var data = new float[count * 16];
        for (int i = 0; i < count; i++)
        {
            var (point, radius, shape, color) = symbol(i);
            batch.Add(i, point * ViewScale.CellPixels, 0, color);
            for (int j = 0; j < 4; j++)
            {
                data[16 * i + 4 * j] = radius;
                data[16 * i + 4 * j + 1] = shape;
            }
        }
        return batch.Build(data);
    }

    internal static ShaderMaterial ExitMaterial() => new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type canvas_item;
                render_mode unshaded;

                uniform vec4 ink : source_color = vec4(0.06667, 0.14118, 0.17255, 1.0);
                varying vec2 point_px;
                varying float radius;
                varying float detail;

                void vertex() {
                    vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
                    float pixels_per_local = max(length(basis), 0.00001);
                    detail = smoothstep(0.002, 0.004, pixels_per_local);
                    radius = mix(2.5, CUSTOM0.x, detail);
                    point_px = UV * (radius + 2.0 * detail + 1.0);
                    VERTEX += point_px / pixels_per_local;
                }

                void fragment() {
                    float d = length(point_px);
                    float aa = max(0.5 * fwidth(d), 0.5);
                    float outer = radius + 2.0 * detail;
                    float coverage = 1.0 - smoothstep(outer - aa, outer + aa, d);
                    float ring = detail * smoothstep(radius - aa, radius + aa, d);
                    float dot_px = 3.0 * detail;
                    float center = detail * (1.0 - smoothstep(dot_px - aa, dot_px + aa, d));
                    COLOR = vec4(mix(COLOR.rgb, ink.rgb, max(ring, center)), coverage);
                }
                """
        }
    };

    internal static ShaderMaterial JunctionMaterial() => new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type canvas_item;
                render_mode unshaded;

                void vertex() {
                    vec2 basis = (CANVAS_MATRIX * MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy;
                    VERTEX += UV / max(length(basis), 0.00001);
                }

                void fragment() {
                    vec2 distance_px = (1.0 - abs(UV)) / fwidth(UV);
                    float border = 1.0 - smoothstep(1.5, 2.5, min(distance_px.x, distance_px.y));
                    bool connected = COLOR.r > 0.5;
                    vec4 fill = connected ? vec4(0.90, 0.72, 0.28, 0.30) : vec4(0.82, 0.80, 0.72, 0.34);
                    vec4 edge = connected ? vec4(0.95, 0.80, 0.38, 0.95) : vec4(0.94, 0.92, 0.84, 0.95);
                    COLOR = mix(fill, edge, border);
                }
                """
        }
    };

    private static float ExitRadius(HighwayExit site) => site.Ramps is { Entry: 3600 } ? 9f : 7f;

    internal static float ExitRadius(HighwayExit site, float zoom) =>
        Mathf.Lerp(2.5f, ExitRadius(site), Mathf.SmoothStep(0.002f, 0.004f, zoom));

    internal static ArrayMesh? Exits(IReadOnlyList<HighwayExit> markers)
    {
        var teal = new Color("62edbc");
        var gold = new Color("ffc44d");
        return Symbols(markers.Count, i =>
        {
            var site = markers[i];
            return (new Vector2((float)site.X, (float)site.Y), ExitRadius(site), 0,
                site.Ramps is { Entry: 3600 } ? gold : teal);
        });
    }

    internal static ArrayMesh? Junctions(IReadOnlyList<(int X, int Y, HighwayJunctionKind Kind)> layout)
    {
        if (layout.Count == 0) return null;
        var batch = new Quads(layout.Count);
        for (int i = 0; i < layout.Count; i++)
        {
            var (x, y, kind) = layout[i];
            float half = HighwayJunctions.FootprintCells(kind) * 0.5f * ViewScale.CellPixels;
            var connected = kind == HighwayJunctionKind.Connected;
            batch.Add(i, new Vector2(x, y) * ViewScale.CellPixels, half, connected ? Colors.White : Colors.Black);
        }
        return batch.Build();
    }

    private sealed class Quads(int count)
    {
        private readonly Vector2[] _vertices = new Vector2[count * 4];
        private readonly Vector2[] _uv = new Vector2[count * 4];
        private readonly Color[] _colors = new Color[count * 4];
        private readonly int[] _indices = new int[count * 6];

        internal void Add(int i, Vector2 center, float half, Color color)
        {
            int v = 4 * i;
            for (int j = 0; j < 4; j++)
            {
                _vertices[v + j] = center + Corners[j] * half;
                _uv[v + j] = Corners[j];
                _colors[v + j] = color;
            }
            int k = 6 * i;
            _indices[k] = _indices[k + 3] = v;
            _indices[k + 1] = v + 1;
            _indices[k + 2] = _indices[k + 4] = v + 2;
            _indices[k + 5] = v + 3;
        }

        internal ArrayMesh Build(float[]? handles = null)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _vertices;
            arrays[(int)Mesh.ArrayType.TexUV] = _uv;
            arrays[(int)Mesh.ArrayType.Color] = _colors;
            arrays[(int)Mesh.ArrayType.Index] = _indices;
            Mesh.ArrayFormat flags = 0;
            if (handles != null)
            {
                arrays[(int)Mesh.ArrayType.Custom0] = handles;
                flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
            }
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
            // Shader expansion can put a handle on screen while all centers are outside.
            mesh.CustomAabb = mesh.GetAabb().Grow((handles == null ? 1f : 29f) / ViewScale.MinZoom);
            return mesh;
        }
    }
}
