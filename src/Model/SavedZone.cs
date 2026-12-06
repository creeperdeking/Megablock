namespace Megablock;

/// <summary>A named zone design the player can load again.</summary>
public sealed class SavedZone
{
    public SavedZone(string id, string name, ZoneDesign design)
    {
        Id = id;
        Name = name;
        Design = design;
    }

    public string Id { get; }
    public string Name { get; }
    public ZoneDesign Design { get; }
}
