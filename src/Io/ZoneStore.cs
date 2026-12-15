using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

public static class ZoneStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IReadOnlyList<SavedZone> ReadAll(string directory)
    {
        Directory.CreateDirectory(directory);
        var zones = new List<SavedZone>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                zones.Add(Read(path));
            }
            catch (Exception)
            {
                // A damaged file stays on disk and is left out of the list.
            }
        }

        return zones;
    }

    public static void Write(string directory, SavedZone zone)
    {
        Directory.CreateDirectory(directory);
        var dto = new ZoneFile
        {
            Id = zone.Id,
            Name = zone.Name,
            Use = (int)zone.Design.Use,
            Floors = zone.Design.MaxFloors,
            Coverage = zone.Design.Coverage,
            Dwellings = zone.Design.Dwellings,
            UsableAreaM2 = zone.Design.UsableAreaM2,
        };
        File.WriteAllText(Path.Combine(directory, zone.Id + ".json"), JsonSerializer.Serialize(dto, JsonOptions));
    }

    public static string PreviewPath(string directory, string id) =>
        Path.Combine(directory, id + ".png");

    public static void Remember(string directory, string id)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "last.txt"), id);
    }

    public static string? LastId(string directory)
    {
        var path = Path.Combine(directory, "last.txt");
        if (!File.Exists(path))
            return null;
        var id = File.ReadAllText(path).Trim();
        return id.Length == 0 ? null : id;
    }

    public static void Forget(string directory, string id)
    {
        if (LastId(directory) == id && File.Exists(Path.Combine(directory, "last.txt")))
            File.Delete(Path.Combine(directory, "last.txt"));
    }

    public static void Delete(string directory, string id)
    {
        var path = Path.Combine(directory, id + ".json");
        if (File.Exists(path))
            File.Delete(path);
        var preview = PreviewPath(directory, id);
        if (File.Exists(preview))
            File.Delete(preview);
    }

    private static SavedZone Read(string path)
    {
        var dto = JsonSerializer.Deserialize<ZoneFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Zone file is empty.");
        if (string.IsNullOrWhiteSpace(dto.Id) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidDataException("Zone file has no id or name.");
        var use = (BuildingUse)dto.Use;
        if (!Enum.IsDefined(use) || use == BuildingUse.None || dto.Use != (int)use
            || dto.Coverage is < 0 or > 1 || dto.Floors is < 1 or > EditorConstants.MaxBuildingFloors
            || dto.UsableAreaM2 <= 0 || dto.Dwellings < 0
            || (use == BuildingUse.Residential && dto.Dwellings == 0)
            || (use != BuildingUse.Residential && dto.Dwellings != 0))
            throw new InvalidDataException("Zone file has invalid dimensions or use.");
        return new SavedZone(dto.Id, dto.Name,
            new ZoneDesign(use, dto.Floors, dto.Coverage, dto.Dwellings, dto.UsableAreaM2));
    }

    private sealed class ZoneFile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Use { get; set; }
        public int Floors { get; set; }
        public float Coverage { get; set; }
        public int Dwellings { get; set; }
        public float UsableAreaM2 { get; set; }
    }
}
