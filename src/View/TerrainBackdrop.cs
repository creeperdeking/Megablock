using Godot;

namespace Megablock;

/// <summary>
/// Elevation and rivers for the regional map, sampled at 768 meters per pixel.
/// </summary>
public static class TerrainBackdrop
{
    private const string ImagePath = "res://data/terrain/elevation.png";
    private const string RiverPath = "res://data/terrain/rivers.json";

    private static ImageTexture? _texture;
    private static Vector2[][] _rivers = [];
    private static short[] _elevations = [];
    private static int _columns;
    private static int _rows;
    private static bool _ready;
    private static bool _failed;
    private static bool _elevationsReady;

    public static ImageTexture? Texture
    {
        get
        {
            EnsureLoaded();
            return _texture;
        }
    }

    public static IReadOnlyList<Vector2[]> Rivers
    {
        get
        {
            EnsureLoaded();
            return _rivers;
        }
    }

    public static bool TryStretchChange(int x0, int y0, int x1, int y1, out ElevationChange change)
    {
        EnsureLoaded();
        if (!_elevationsReady)
            LoadElevations(EditorConstants.MapBlocks, EditorConstants.MapBlocks);
        return TerrainElevation.TryDifference(x0, y0, x1, y1, _columns, _rows, _elevations, out change);
    }

    private static void EnsureLoaded()
    {
        if (_ready || _failed)
            return;

        var imagePath = ProjectSettings.GlobalizePath(ImagePath);
        var image = Image.LoadFromFile(imagePath);
        if (image == null || image.GetWidth() < 2 || image.GetHeight() < 2)
        {
            _failed = true;
            GD.PushWarning($"Terrain image could not be loaded from {imagePath}.");
            return;
        }

        _texture = ImageTexture.CreateFromImage(image);
        LoadElevations(image.GetWidth(), image.GetHeight());
        var text = File.ReadAllText(ProjectSettings.GlobalizePath(RiverPath));
        var parsed = Json.ParseString(text);
        if (parsed.VariantType != Variant.Type.Dictionary)
        {
            _failed = true;
            GD.PushWarning("Terrain rivers could not be read.");
            return;
        }

        var root = parsed.AsGodotDictionary();
        var width = image.GetWidth();
        var height = image.GetHeight();
        if (!TryReadGraph(root, width, height, out var graph, out var drawn))
        {
            _failed = true;
            GD.PushWarning("Terrain rivers could not be read.");
            return;
        }

        RiverCourse.Use(graph);
        _rivers = drawn;
        _ready = true;
    }

    private static void LoadElevations(int columns, int rows)
    {
        if (_elevationsReady)
            return;
        _elevationsReady = true;
        var path = ProjectSettings.GlobalizePath("res://data/terrain/elevation.bin");
        if (!File.Exists(path))
            return;
        var bytes = File.ReadAllBytes(path);
        if (columns < 1 || rows < 1 || bytes.Length != columns * rows * sizeof(short))
            return;
        var samples = new short[columns * rows];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        _columns = columns;
        _rows = rows;
        _elevations = samples;
    }

    private static bool TryReadGraph(
        Godot.Collections.Dictionary root,
        int width,
        int height,
        out RiverGraph graph,
        out Vector2[][] drawn)
    {
        graph = RiverGraph.Empty;
        drawn = [];
        if (!root.ContainsKey("nodes") || !root.ContainsKey("edges"))
            return false;

        var nodeValues = root["nodes"].AsGodotArray();
        var nodes = new RiverNode[nodeValues.Count];
        for (var index = 0; index < nodeValues.Count; index++)
        {
            var pair = nodeValues[index].AsGodotArray();
            if (pair.Count < 2)
                return false;
            nodes[index] = new RiverNode(Fraction(pair[0], width), Fraction(pair[1], height));
        }

        var edgeValues = root["edges"].AsGodotArray();
        var edges = new List<RiverEdge>(edgeValues.Count);
        var lines = new List<Vector2[]>(edgeValues.Count);
        foreach (var entry in edgeValues)
        {
            var edge = entry.AsGodotDictionary();
            if (!edge.ContainsKey("from") || !edge.ContainsKey("to") || !edge.ContainsKey("litersPerSecond") || !edge.ContainsKey("points"))
                return false;
            var points = edge["points"].AsGodotArray();
            if (points.Count < 2)
                continue;
            var course = new (float X, float Y)[points.Count];
            var vectors = new Vector2[points.Count];
            for (var index = 0; index < points.Count; index++)
            {
                var pair = points[index].AsGodotArray();
                if (pair.Count < 2)
                    return false;
                // A stored number is the block whose center is the point, the same frame as the elevation samples.
                // The map origin is the corner, half a block away.
                var x = Fraction(pair[0], width);
                var y = Fraction(pair[1], height);
                course[index] = (x, y);
                vectors[index] = new Vector2(x, y);
            }

            var from = Whole(edge["from"]);
            var to = Whole(edge["to"]);
            if (from < 0 || to < 0 || from >= nodes.Length || to >= nodes.Length)
                return false;
            edges.Add(new RiverEdge(from, to, (float)Number(edge["litersPerSecond"]), course));
            lines.Add(vectors);
        }

        graph = new RiverGraph(nodes, edges);
        drawn = lines.ToArray();
        return true;
    }

    private static float Fraction(Variant value, int span) => ((float)Number(value) + 0.5f) / span;

    private static int Whole(Variant value) =>
        value.VariantType == Variant.Type.Int ? (int)value.AsInt64() : (int)Math.Round(value.AsDouble());

    private static double Number(Variant value) =>
        value.VariantType == Variant.Type.Int ? value.AsInt64() : value.AsDouble();
}
