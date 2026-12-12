namespace Megablock;

public sealed class TemplateLibrary
{
    private readonly Dictionary<string, BlockTemplate> _byId = new();
    internal Dictionary<string, float> HouseholdSizes { get; } = new();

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
