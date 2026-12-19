using System.Text.Json;

namespace Megablock;

public static class RiverStore
{
    public static RiverGraph Load(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(path));
        // Match TerrainBackdrop's half-block shift from sample centres to map corners.
        static (float X, float Y) Point(JsonElement p) =>
            ((p[0].GetSingle() + 0.5f) / EditorConstants.MapBlocks, (p[1].GetSingle() + 0.5f) / EditorConstants.MapBlocks);
        var nodes = json.RootElement.GetProperty("nodes").EnumerateArray().Select(Point)
            .Select(p => new RiverNode(p.X, p.Y)).ToArray();
        var edges = json.RootElement.GetProperty("edges").EnumerateArray().Select(e =>
            new RiverEdge(e.GetProperty("from").GetInt32(), e.GetProperty("to").GetInt32(),
                e.GetProperty("litersPerSecond").GetSingle(), e.GetProperty("points").EnumerateArray().Select(Point).ToArray()));
        return new(nodes, edges.ToArray());
    }
}
