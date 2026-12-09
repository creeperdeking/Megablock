using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

public static class RoadStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IReadOnlyList<SavedRoad> ReadAll(string directory)
    {
        Directory.CreateDirectory(directory);
        var roads = new List<SavedRoad>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                roads.Add(Read(path));
            }
            catch (Exception)
            {
                // A damaged file stays on disk and is left out of the list.
            }
        }

        return roads;
    }

    public static void Write(string directory, SavedRoad road)
    {
        Directory.CreateDirectory(directory);
        var dto = new RoadFile
        {
            Id = road.Id,
            Name = road.Name,
            Speed = road.SpeedIndex,
            Divider = road.Divider,
            Lanes = road.Lanes.Select(lane => new LaneFile
            {
                Kind = (int)lane.Kind,
                Paved = lane.PavedMeters,
                Grass = lane.GrassMeters,
                Tram = lane.Tram ? true : null,
                Forested = lane.Forested ? true : null,
            }).ToArray(),
        };
        File.WriteAllText(Path.Combine(directory, road.Id + ".json"), JsonSerializer.Serialize(dto, JsonOptions));
    }

    public static string PreviewPath(string directory, string id) =>
        Path.Combine(directory, id + ".png");

    public static void Delete(string directory, string id)
    {
        var path = Path.Combine(directory, id + ".json");
        if (File.Exists(path))
            File.Delete(path);
        var preview = PreviewPath(directory, id);
        if (File.Exists(preview))
            File.Delete(preview);
    }

    private static SavedRoad Read(string path)
    {
        var dto = JsonSerializer.Deserialize<RoadFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Road file is empty.");
        if (string.IsNullOrWhiteSpace(dto.Id) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidDataException("Road file has no id or name.");
        var lanes = new List<RoadLane>();
        foreach (var lane in dto.Lanes ?? Array.Empty<LaneFile>())
        {
            if (!Enum.IsDefined(typeof(LaneKind), lane.Kind) || lane.Paved + lane.Grass <= 0f)
                throw new InvalidDataException("Road file has a lane that cannot be read.");
            lanes.Add(new RoadLane((LaneKind)lane.Kind, lane.Paved, lane.Grass, lane.Tram == true, lane.Forested == true));
        }

        return new SavedRoad(dto.Id, dto.Name, dto.Speed, dto.Divider, lanes);
    }

    private sealed class RoadFile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Speed { get; set; }
        public int Divider { get; set; }
        public LaneFile[]? Lanes { get; set; }
    }

    private sealed class LaneFile
    {
        public int Kind { get; set; }
        public float Paved { get; set; }
        public float Grass { get; set; }
        public bool? Tram { get; set; }
        public bool? Forested { get; set; }
    }
}
