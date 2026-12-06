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
            LotWidth = zone.Design.LotWidthMeters,
            Depth = zone.Design.LotDepthMeters,
            Coverage = zone.Design.Coverage,
            Front = zone.Design.FrontSetbackMeters,
            Back = zone.Design.BackSetbackMeters,
            Side = zone.Design.SideSetbackMeters,
            Households = zone.Design.Households,
            People = zone.Design.PeoplePerHousehold,
            PerPerson = zone.Design.LivingSpacePerPersonM2,
            Parking = zone.Design.ParkingPerHousehold,
            Wealth = zone.Design.HouseholdWealth,
            Construction = zone.Design.ConstructionDollarsPerHour,
            Material = zone.Design.MaterialDollarsPerCubicMeter,
            Land = zone.Design.LandDollarsPerSquareMeter,
            Electricity = zone.Design.ElectricityCentsPerKwh,
            Transport = zone.Design.TransportDollarsPerTon,
        };
        File.WriteAllText(Path.Combine(directory, zone.Id + ".json"), JsonSerializer.Serialize(dto, JsonOptions));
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

    private static SavedZone Read(string path)
    {
        var dto = JsonSerializer.Deserialize<ZoneFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Zone file is empty.");
        if (string.IsNullOrWhiteSpace(dto.Id) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidDataException("Zone file has no id or name.");
        var (front, back, side) = Setbacks(dto);
        var households = dto.Households ?? 1;
        var people = dto.People ?? 2.5f;
        var depth = dto.Depth ?? ZoneDesign.ParcelDepthMeters;
        if (dto.LotWidth <= 0f || depth <= 0f || depth > ZoneDesign.ParcelDepthMeters
            || dto.Coverage < 0f || dto.Coverage > 1f || dto.Floors < 1
            || front < 0f || back < 0f || side < 0f
            || households < 1 || people <= 0f || dto.Living is < 0f || dto.PerPerson is < 0f
            || dto.Parking is < 0f
            || dto.Wealth is < 0f || dto.Construction is < 0f || dto.Material is < 0f
            || dto.Land is < 0f || dto.Electricity is < 0f || dto.Transport is < 0f)
            throw new InvalidDataException("Zone file has a value that cannot be read.");
        var use = (BuildingUse)dto.Use;
        if (use != BuildingUse.Residential)
            use = BuildingUse.Residential;
        var floors = Math.Clamp(dto.Floors, 1, SimConstants.MaxBuildingFloors);
            var living = LivingPerPerson(dto, floors, households, people, depth);
        var design = new ZoneDesign(
            use,
            floors,
            dto.LotWidth,
            dto.Coverage,
            front,
            back,
            side,
            households,
            people,
            living,
            dto.Parking ?? 1f,
            depth,
            dto.Wealth ?? 80_000f,
            dto.Construction ?? 45f,
            dto.Material ?? 120f,
            dto.Land ?? 250f,
            dto.Electricity ?? 18f,
            dto.Transport ?? 30f);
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
        public float? Setback { get; set; }
        public float? Front { get; set; }
        public float? Back { get; set; }
        public float? Side { get; set; }
        public int? Households { get; set; }
        public float? People { get; set; }
        public float? PerPerson { get; set; }
        public float? Parking { get; set; }
        public float? Wealth { get; set; }
        public float? Construction { get; set; }
        public float? Material { get; set; }
        public float? Land { get; set; }
        public float? Electricity { get; set; }
        public float? Transport { get; set; }
        public float? Living { get; set; }
    }

    /// <summary>
    /// Cubic metres per household, from when a storey was taken as 3 m tall.
    /// </summary>
    private const float LegacyStoreyMeters = 3f;

    /// <summary>
    /// Older files stored cubic metres per household, or only a coverage.
    /// Either one becomes square metres per person that keep the old footprint.
    /// </summary>
    private static float LivingPerPerson(ZoneFile dto, int floors, int households, float people, float depth)
    {
        if (dto.PerPerson is float perPerson)
            return perPerson;
        if (dto.Living is float cubic)
            return cubic / LegacyStoreyMeters / people;
        var footprint = Math.Clamp(dto.Coverage, 0f, 1f) * dto.LotWidth * depth;
        return footprint * floors / (households * people);
    }

    /// <summary>
    /// Older files stored one setback. It applies to the front, the back, and both sides.
    /// </summary>
    private static (float Front, float Back, float Side) Setbacks(ZoneFile dto)
    {
        if (dto.Front is null && dto.Back is null && dto.Side is null)
        {
            var shared = dto.Setback ?? 0f;
            return (shared, shared, shared);
        }

        return (dto.Front ?? 0f, dto.Back ?? 0f, dto.Side ?? 0f);
    }
}
