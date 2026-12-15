using Godot;

namespace Megablock;

/// <summary>
/// Loads the saved-road pictures. The same image is the list icon and the pattern tiled on the map.
/// </summary>
public sealed class RoadTextureCache
{
    private readonly string _directory;
    private readonly Dictionary<string, Entry> _cache = new();
    private Dictionary<string, SidewalkDepth>? _sidewalks;
    private long _sidewalkStamp = -1;

    public RoadTextureCache(string directory) => _directory = directory;

    public Texture2D? Texture(string? id) => Load(id)?.Texture;

    public SidewalkDepth SidewalkOf(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return default;
        var depths = Sidewalks();
        return depths.TryGetValue(id, out var depth) ? depth : default;
    }

    public IReadOnlyDictionary<string, SidewalkDepth> Sidewalks()
    {
        var stamp = LibraryStamp();
        if (_sidewalks != null && _sidewalkStamp == stamp)
            return _sidewalks;
        var map = new Dictionary<string, SidewalkDepth>();
        foreach (var saved in RoadStore.ReadAll(_directory))
        {
            var section = new RoadCrossSection();
            section.Replace(saved.Divider, saved.Lanes);
            map[saved.Id] = new SidewalkDepth(
                section.OuterSidewalkMeters(positivePerp: true) / EditorConstants.CellSizeMeters,
                section.OuterSidewalkMeters(positivePerp: false) / EditorConstants.CellSizeMeters);
        }

        _sidewalks = map;
        _sidewalkStamp = stamp;
        return map;
    }

    public long LibraryStamp()
    {
        if (!Directory.Exists(_directory))
            return 0;
        long stamp = 0;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.png"))
            stamp ^= File.GetLastWriteTimeUtc(file).Ticks;
        return stamp;
    }

    public IReadOnlyDictionary<string, RoadTile> All()
    {
        var tiles = new Dictionary<string, RoadTile>();
        if (!Directory.Exists(_directory))
            return tiles;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.png"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            var entry = Load(id);
            if (entry?.Tile is { } tile)
                tiles[id] = tile;
        }

        return tiles;
    }

    private Entry? Load(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        var path = RoadStore.PreviewPath(_directory, id);
        if (!File.Exists(path))
            return null;
        var stamp = File.GetLastWriteTimeUtc(path).Ticks;
        if (_cache.TryGetValue(id, out var hit) && hit.Stamp == stamp)
            return hit;

        var image = Image.LoadFromFile(path);
        if (image == null || image.GetWidth() < 1 || image.GetHeight() < 1)
            return null;
        if (image.GetFormat() != Image.Format.Rgba8)
            image.Convert(Image.Format.Rgba8);
        var bytes = image.GetData();
        var width = image.GetWidth();
        var height = image.GetHeight();
        var pixels = new Rgba[width * height];
        for (var i = 0; i < pixels.Length; i++)
        {
            var o = i * 4;
            pixels[i] = new Rgba(bytes[o], bytes[o + 1], bytes[o + 2], bytes[o + 3]);
        }

        // Lower-resolution copies let thin marks fade as the road shrinks on screen, instead of popping.
        image.GenerateMipmaps();
        var entry = new Entry
        {
            Stamp = stamp,
            Texture = ImageTexture.CreateFromImage(image),
            Tile = new RoadTile(width, height, pixels, height / RoadPattern.PixelsPerMeter),
        };
        _cache[id] = entry;
        return entry;
    }

    private sealed class Entry
    {
        public long Stamp;
        public ImageTexture? Texture;
        public RoadTile? Tile;
    }
}
