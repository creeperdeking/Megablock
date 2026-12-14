namespace Megablock;

public sealed class TemplateLibrary
{
    private readonly Dictionary<string, BlockTemplate> _byId = new();
    internal Dictionary<string, ZoneDesign> ZoneDesigns { get; } = new();
    internal Dictionary<string, SavedRoad> RoadDesigns { get; } = new();

    internal bool UpdateRoads(IEnumerable<SavedRoad> roads)
    {
        var old = RoadDesigns.ToDictionary(p=>p.Key,p=>p.Value.Lanes.Count(l=>l.Kind==LaneKind.Parking));
        RoadDesigns.Clear();
        foreach (var road in roads) RoadDesigns[road.Id]=road;
        return old.Any(p=>p.Value>0 && !RoadDesigns.ContainsKey(p.Key)) ||
            RoadDesigns.Any(p=>old.GetValueOrDefault(p.Key)!=p.Value.Lanes.Count(l=>l.Kind==LaneKind.Parking));
    }

    public IReadOnlyCollection<BlockTemplate> All => _byId.Values;

    public int Count => _byId.Count;

    public BlockTemplate? Find(string? id) =>
        id != null && _byId.TryGetValue(id, out var template) ? template : null;

    public void Add(BlockTemplate template)
    {
        if (!_byId.TryAdd(template.Id, template))
            throw new InvalidOperationException($"Block id {template.Id} already exists.");
    }

    public bool Remove(string id) => _byId.Remove(id);
}
