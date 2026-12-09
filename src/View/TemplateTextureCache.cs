using Godot;

namespace Megablock;

public sealed class TemplateTextureCache
{
    private const int MaxTextureSide = 2048;
    private readonly RoadTextureCache _roads;
    private readonly Dictionary<(string Id, int Revision, int PixelsPerCell, long Roads), ImageTexture> _cache = new();

    public TemplateTextureCache(RoadTextureCache roads) => _roads = roads;

    public ImageTexture Get(BlockTemplate template, TemplateLibrary library, int pixelsPerCell)
    {
        pixelsPerCell = Math.Min(pixelsPerCell, MaxTextureSide / Math.Max(template.Width, template.Height));
        var key = (template.Id, template.Revision, pixelsPerCell, _roads.LibraryStamp());
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var pixels = TemplateImage.Bake(template, library, pixelsPerCell, _roads.All(), _roads.Sidewalks());
        var image = Image.CreateFromData(
            template.Width * pixelsPerCell,
            template.Height * pixelsPerCell,
            false,
            Image.Format.Rgba8,
            TemplateImage.ToBytes(pixels));
        var texture = ImageTexture.CreateFromImage(image);
        _cache[key] = texture;
        return texture;
    }

    public void Trim(TemplateLibrary library)
    {
        var live = library.All.ToDictionary(template => template.Id, template => template.Revision);
        var stale = _cache.Keys.Where(key => !live.TryGetValue(key.Id, out var revision) || revision != key.Revision).ToList();
        foreach (var key in stale)
            _cache.Remove(key);
    }
}
