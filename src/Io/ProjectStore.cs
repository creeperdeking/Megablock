using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

public sealed class LoadResult
{
    public required EditorSession Session { get; init; }
    public bool CreatedDefault { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public static class ProjectStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Save(EditorSession session, string dataDirectory)
    {
        var templatesDirectory = Path.Combine(dataDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);

        var live = new HashSet<string>(session.Library.All.Select(template => SafeFileName(template.Id) + ".json"), StringComparer.OrdinalIgnoreCase);
        foreach (var existing in Directory.EnumerateFiles(templatesDirectory, "*.json"))
        {
            if (!live.Contains(Path.GetFileName(existing)))
                File.Delete(existing);
        }

        foreach (var template in session.Library.All)
        {
            var dto = ToDto(template);
            var json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(Path.Combine(templatesDirectory, SafeFileName(template.Id) + ".json"), json);
        }

        var cityDto = new CityDto
        {
            Version = SimConstants.DocumentVersion,
            Width = session.City.Width,
            Height = session.City.Height,
            Placements = session.City.Placements.Select(ToPlacementDto).ToArray(),
        };
        File.WriteAllText(Path.Combine(dataDirectory, "city.json"), JsonSerializer.Serialize(cityDto, JsonOptions));
    }

    public static LoadResult Load(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        var warnings = new List<string>();
        var library = new TemplateLibrary();
        var templatesDirectory = Path.Combine(dataDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);

        foreach (var path in Directory.EnumerateFiles(templatesDirectory, "*.json"))
        {
            try
            {
                var template = ReadTemplate(path);
                if (library.Find(template.Id) != null)
                {
                    warnings.Add($"Skipped duplicate block id {template.Id}.");
                    continue;
                }

                library.Add(template);
            }
            catch (Exception ex)
            {
                warnings.Add($"Skipped {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        var cityPath = Path.Combine(dataDirectory, "city.json");
        CityDocument city;
        var createdDefault = !File.Exists(cityPath);
        if (!File.Exists(cityPath))
        {
            city = new CityDocument(SimConstants.DefaultCitySize, SimConstants.DefaultCitySize);
        }
        else
        {
            try
            {
                city = ReadCity(cityPath, warnings);
            }
            catch (Exception ex)
            {
                var backup = cityPath + ".invalid";
                File.Copy(cityPath, backup, overwrite: true);
                warnings.Add($"City file could not be read ({ex.Message}). A new city was started.");
                city = new CityDocument(SimConstants.DefaultCitySize, SimConstants.DefaultCitySize);
                createdDefault = true;
            }
        }

        if (library.Count == 0)
        {
            library.Add(new BlockTemplate(Guid.NewGuid().ToString("N"), "Block", 16, 16));
            createdDefault = true;
        }

        warnings.AddRange(TemplateMath.Normalize(library));
        DropInvalidCityPlacements(city, library, warnings);

        var session = new EditorSession(city);
        foreach (var template in library.All.OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase))
            session.AdoptLoaded(template, select: false);

        var first = session.Library.All.OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase).First();
        session.SelectLoaded(first.Id);
        if (warnings.Count > 0)
            session.SetStatus(string.Join(" ", warnings));
        else if (createdDefault)
            session.SetStatus("Paint roads, intersections, and buildings.");

        return new LoadResult
        {
            Session = session,
            CreatedDefault = createdDefault,
            Warnings = warnings,
        };
    }

    private static void DropInvalidCityPlacements(CityDocument city, TemplateLibrary library, List<string> warnings)
    {
        var kept = new List<Placement>();
        foreach (var placement in city.Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template == null)
            {
                warnings.Add("Removed a city placement that pointed at a missing block.");
                continue;
            }

            if (!StampRules.Fits(city.Width, city.Height, placement.X, placement.Y, template.Width, template.Height))
            {
                warnings.Add("Removed a city placement that did not fit.");
                continue;
            }

            var overlaps = false;
            foreach (var earlier in kept)
            {
                var other = library.Find(earlier.TemplateId);
                if (other != null && StampRules.Overlaps(placement.X, placement.Y, template.Width, template.Height, earlier.X, earlier.Y, other.Width, other.Height))
                {
                    overlaps = true;
                    break;
                }
            }

            if (overlaps)
            {
                warnings.Add("Removed an overlapping city placement.");
                continue;
            }

            kept.Add(placement);
        }

        if (kept.Count == city.Placements.Count)
            return;

        city.Placements.Clear();
        city.Placements.AddRange(kept);
    }

    private static BlockTemplate ReadTemplate(string path)
    {
        var dto = JsonSerializer.Deserialize<TemplateDto>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Block file is empty.");
        if (dto.Version > SimConstants.DocumentVersion)
            throw new InvalidDataException($"Block file version {dto.Version} is newer than this editor.");
        if (string.IsNullOrWhiteSpace(dto.Id))
            throw new InvalidDataException("Block file is missing an id.");
        SafeFileName(dto.Id);
        if (dto.Width < 1 || dto.Height < 1 || dto.Width > SimConstants.MaxTemplateSize || dto.Height > SimConstants.MaxTemplateSize)
            throw new InvalidDataException("Block size is out of range.");
        if (dto.Cells == null || dto.Cells.Length != dto.Width * dto.Height)
            throw new InvalidDataException("Block cell count does not match its size.");

        var template = new BlockTemplate(dto.Id, dto.Name ?? "Block", dto.Width, dto.Height);
        var cells = dto.Cells.Select(Cell.Unpack).ToArray();
        var children = (dto.Children ?? Array.Empty<PlacementDto>())
            .Where(child => !string.IsNullOrWhiteSpace(child.TemplateId))
            .Select(child => new Placement(child.TemplateId, child.X, child.Y))
            .ToArray();
        template.LoadContents(cells, children);
        return template;
    }

    private static CityDocument ReadCity(string path, List<string> warnings)
    {
        var dto = JsonSerializer.Deserialize<CityDto>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("City file is empty.");
        if (dto.Version > SimConstants.DocumentVersion)
            throw new InvalidDataException($"City file version {dto.Version} is newer than this editor.");
        var city = new CityDocument(dto.Width, dto.Height);
        foreach (var placement in dto.Placements ?? Array.Empty<PlacementDto>())
        {
            if (string.IsNullOrWhiteSpace(placement.TemplateId))
            {
                warnings.Add("Skipped a city placement with no block id.");
                continue;
            }

            city.Placements.Add(new Placement(placement.TemplateId, placement.X, placement.Y));
        }

        return city;
    }

    private static TemplateDto ToDto(BlockTemplate template) => new()
    {
        Version = SimConstants.DocumentVersion,
        Id = template.Id,
        Name = template.Name,
        Width = template.Width,
        Height = template.Height,
        Cells = template.Cells.Select(cell => cell.Pack()).ToArray(),
        Children = template.Children.Select(ToPlacementDto).ToArray(),
        Stats = new StatsDto
        {
            FloorAreaM2 = template.Stats.FloorAreaM2,
            PopulationCapacity = template.Stats.PopulationCapacity,
            Jobs = template.Stats.Jobs,
            RoadCapacityPerHour = template.Stats.RoadCapacityPerHour,
        },
    };

    private static PlacementDto ToPlacementDto(Placement placement) => new()
    {
        TemplateId = placement.TemplateId,
        X = placement.X,
        Y = placement.Y,
    };

    private static string SafeFileName(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 80 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new InvalidDataException("Block id cannot be used as a file name.");
        return id;
    }

    private sealed class TemplateDto
    {
        public int Version { get; set; }
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int[]? Cells { get; set; }
        public PlacementDto[]? Children { get; set; }
        public StatsDto? Stats { get; set; }
    }

    private sealed class PlacementDto
    {
        public string TemplateId { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
    }

    private sealed class StatsDto
    {
        public double FloorAreaM2 { get; set; }
        public double PopulationCapacity { get; set; }
        public double Jobs { get; set; }
        public double RoadCapacityPerHour { get; set; }
    }

    private sealed class CityDto
    {
        public int Version { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public PlacementDto[]? Placements { get; set; }
    }
}
