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
            DwellingM2 = zone.Design.DwellingM2,
            PerJob = zone.Design.SquareMetersPerJob,
            ParkingPerHousehold = zone.Design.ParkingPerHousehold,
            ParkingPerJob = zone.Design.ParkingPerJob,
            CommercialM2PerParkingSpace = zone.Design.CommercialM2PerParkingSpace,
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
        var households = dto.Dwellings ?? dto.Households ?? 1;
        var people = dto.People ?? 2.5f;
        var depth = dto.Depth is > 0f and <= ZoneDesign.ParcelDepthMeters ? dto.Depth.Value : ZoneDesign.ParcelDepthMeters;
        if (dto.Coverage < 0f || dto.Coverage > 1f || dto.Floors < 1
            || households < 1 || people <= 0f || dto.Living is < 0f || dto.PerPerson is < 0f
            || dto.PerJob is <= 0f || dto.ParkingPerHousehold is <0 || dto.ParkingPerJob is <0
            || dto.CommercialM2PerParkingSpace is <0
            || dto.DwellingM2 is <= 0f || (dto.DwellingM2 is null && dto.PerPerson is null && dto.Living is null && dto.LotWidth <= 0f))
            throw new InvalidDataException("Zone file has a value that cannot be read.");
        var use = (BuildingUse)dto.Use;
        if (use is not (BuildingUse.Residential or BuildingUse.Office or BuildingUse.Mixed or BuildingUse.Commercial or BuildingUse.Industrial or BuildingUse.Services))
            use = BuildingUse.Residential;
        var floors = Math.Clamp(dto.Floors, 1, SimConstants.MaxBuildingFloors);
        var living = dto.DwellingM2 ?? LegacyArea(dto, floors, households, people, depth);
        var design = new ZoneDesign(
            use,
            floors,
            dto.Coverage,
            households,
            living,
            dto.PerJob ?? SimConstants.SquareMetersPerJob,
            dto.ParkingPerHousehold ?? 1, dto.ParkingPerJob ?? 1, dto.CommercialM2PerParkingSpace ?? 50);
        return new SavedZone(dto.Id, dto.Name, design);
    }

    private sealed class ZoneFile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Use { get; set; }
        public int Floors { get; set; }
        public float LotWidth { get; set; }
        public float? Depth { get; set; }
        public float Coverage { get; set; }
        public int? Dwellings { get; set; }
        public float? DwellingM2 { get; set; }
        public int? Households { get; set; }
        public float? People { get; set; }
        public float? PerPerson { get; set; }
        public float? PerJob { get; set; }
        public double? ParkingPerHousehold { get; set; }
        public double? ParkingPerJob { get; set; }
        public double? CommercialM2PerParkingSpace { get; set; }
        public float? Living { get; set; }
    }

    /// <summary>
    /// Cubic metres per household, from when a storey was taken as 3 m tall.
    /// </summary>
    private const float LegacyStoreyMeters = 3f;

    /// <summary>
    /// Older files stored cubic metres per household, or only a coverage.
    /// Preserve the usable area per dwelling when reading all previous formats.
    /// </summary>
    private static float LegacyArea(ZoneFile dto, int floors, int households, float people, float depth)
    {
        if (dto.PerPerson is float perPerson)
            return perPerson * people;
        if (dto.Living is float cubic)
            return cubic / LegacyStoreyMeters;
        var footprint = Math.Clamp(dto.Coverage, 0f, 1f) * dto.LotWidth * depth;
        return footprint * floors / households;
    }
}
