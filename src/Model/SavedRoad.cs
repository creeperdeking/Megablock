namespace Megablock;

/// <summary>A named road cross-section the player can load again.</summary>
public sealed class SavedRoad
{
    public SavedRoad(string id, string name, int speedIndex, int divider, IReadOnlyList<RoadLane> lanes)
    {
        Id = id;
        Name = name;
        SpeedIndex = speedIndex;
        Divider = divider;
        Lanes = lanes.ToArray();
    }

    public string Id { get; }
    public string Name { get; }
    public int SpeedIndex { get; }
    public int Divider { get; }
    public IReadOnlyList<RoadLane> Lanes { get; }
}
