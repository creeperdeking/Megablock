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
            const int size = SimConstants.DefaultTemplateSize;
            library.Add(new BlockTemplate(Guid.NewGuid().ToString("N"), "Block", size, size));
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
            session.SetStatus("Paint roads and buildings.");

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
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i].Kind == CellKind.Building)
                cells[i] = Cell.Empty;
        }
        var children = (dto.Children ?? Array.Empty<PlacementDto>())
            .Where(child => !string.IsNullOrWhiteSpace(child.TemplateId))
            .Select(child => new Placement(child.TemplateId, child.X, child.Y, child.Symmetry ?? 0))
            .ToArray();
        var zones = (dto.Zones ?? Array.Empty<ZoneDto>())
            .Select(zone => new ZoneMark(zone.X, zone.Y, (BuildingUse)zone.Use, (byte)Math.Clamp(zone.Floors, 1, SimConstants.MaxBuildingFloors)))
            .ToArray();
        var surveys = (dto.Surveys ?? Array.Empty<SurveyDto>())
            .Select(line => new SurveyLine(line.X0, line.Y0, line.X1, line.Y1))
            .ToArray();
        var hasNetwork = dto.Network?.Nodes != null && dto.Network.Edges != null;
        var roads = hasNetwork
            ? null
            : (dto.Roads ?? Array.Empty<RoadDto>())
                .Select(road => new RoadLine(road.X0, road.Y0, road.X1, road.Y1, road.Thickness, string.IsNullOrWhiteSpace(road.Design) ? null : road.Design))
                .ToArray();
        template.LoadContents(cells, children, roads, zones, surveys);
        if (hasNetwork)
            template.LoadNetwork(ReadNetwork(dto.Network!, dto.Width, dto.Height));
        template.Mirror = dto.Mirror == (int)MirrorMode.Four ? MirrorMode.Four : MirrorMode.Eight;
        var spacingX = dto.RulerSpacing == 0 ? 10 : dto.RulerSpacing;
        var spacingY = dto.RulerSpacingY == 0 ? spacingX : dto.RulerSpacingY;
        template.SetRuler(spacingX, spacingY, dto.RulerOriginX, dto.RulerOriginY);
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
        Mirror = template.Mirror == MirrorMode.Four ? (int)MirrorMode.Four : (int)MirrorMode.Eight,
        RulerSpacing = template.RulerSpacing,
        RulerSpacingY = template.RulerSpacingY,
        RulerOriginX = template.RulerOriginX,
        RulerOriginY = template.RulerOriginY,
        Cells = template.Cells.Select(cell => cell.Pack()).ToArray(),
        Network = WriteNetwork(template.Network),
        Zones = WriteZones(template),
        Surveys = template.Surveys.Count > 0
            ? template.Surveys.Select(line => new SurveyDto { X0 = line.X0, Y0 = line.Y0, X1 = line.X1, Y1 = line.Y1 }).ToArray()
            : null,
        Children = template.Children.Select(ToPlacementDto).ToArray(),
        Stats = new StatsDto
        {
            FloorAreaM2 = template.Stats.FloorAreaM2,
            PopulationCapacity = template.Stats.PopulationCapacity,
            Jobs = template.Stats.Jobs,
            RoadCapacityPerHour = template.Stats.RoadCapacityPerHour,
        },
    };

    private static ZoneDto[]? WriteZones(BlockTemplate template)
    {
        if (template.Zones.Count == 0)
            return null;
        var filled = template.FilledZones();
        var layout = template.ZoneLayout;
        return template.Zones.Select(mark =>
        {
            var dto = new ZoneDto { X = mark.X, Y = mark.Y, Use = (int)mark.Use, Floors = mark.Floors };
            var index = layout.HitIndex(mark.X, mark.Y);
            if (index < 0)
                return dto;
            var face = layout.Faces[index];
            foreach (var zone in filled)
            {
                if (!ReferenceEquals(zone.Face, face))
                    continue;
                dto.NodeArea = zone.NodeAreaM2;
                dto.Area = zone.RealAreaM2;
                dto.Roads = zone.Roads;
                dto.Intersections = zone.Intersections;
                break;
            }

            return dto;
        }).ToArray();
    }

    private static PlacementDto ToPlacementDto(Placement placement) => new()
    {
        TemplateId = placement.TemplateId,
        X = placement.X,
        Y = placement.Y,
        Symmetry = placement.Symmetry == 0 ? null : placement.Symmetry,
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
        public int Mirror { get; set; }
        public int RulerSpacing { get; set; }
        public int RulerSpacingY { get; set; }
        public int RulerOriginX { get; set; }
        public int RulerOriginY { get; set; }
        public int[]? Cells { get; set; }
        public GridCell[]? Entries { get; set; }
        public RoadDto[]? Roads { get; set; }
        public NetworkDto? Network { get; set; }
        public ZoneDto[]? Zones { get; set; }
        public SurveyDto[]? Surveys { get; set; }
        public PlacementDto[]? Children { get; set; }
        public StatsDto? Stats { get; set; }
    }

    private sealed class ZoneDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public int Use { get; set; }
        public int Floors { get; set; }
        public double? NodeArea { get; set; }
        public double? Area { get; set; }
        public int[]? Roads { get; set; }
        public int[]? Intersections { get; set; }
    }

    private sealed class SurveyDto
    {
        public float X0 { get; set; }
        public float Y0 { get; set; }
        public float X1 { get; set; }
        public float Y1 { get; set; }
    }

    private static NetworkDto WriteNetwork(RoadNetwork network) => new()
    {
        Nodes = network.Nodes.Select(node => new NodeDto { Id = node.Id, X = node.X, Y = node.Y, Outside = node.Outside }).ToArray(),
        Edges = network.Edges.Select(edge => new EdgeDto { From = edge.From, To = edge.To, Thickness = edge.ThicknessMeters, Type = edge.Type }).ToArray(),
    };

    private static RoadNetwork ReadNetwork(NetworkDto dto, int width, int height)
    {
        var seen = new HashSet<int>();
        var nodes = new List<RoadNode>();
        foreach (var node in dto.Nodes!.OrderBy(item => item.Id))
        {
            if (!seen.Add(node.Id))
                throw new InvalidDataException("Road network repeats a node id.");
            if (node.X < 0 || node.Y < 0 || node.X > width || node.Y > height)
                throw new InvalidDataException("Road network node is outside the block.");
            var outside = node.X == 0 || node.Y == 0 || node.X == width || node.Y == height;
            nodes.Add(new RoadNode(node.Id, node.X, node.Y, outside));
        }

        var edges = new List<RoadEdge>();
        foreach (var edge in dto.Edges!)
        {
            if (!seen.Contains(edge.From) || !seen.Contains(edge.To) || edge.From == edge.To)
                throw new InvalidDataException("Road network edge does not join two nodes.");
            if (edge.Thickness <= 0f)
                throw new InvalidDataException("Road network edge has no thickness.");
            edges.Add(new RoadEdge(edge.From, edge.To, edge.Thickness, string.IsNullOrWhiteSpace(edge.Type) ? null : edge.Type));
        }

        return new RoadNetwork(nodes, edges);
    }

    private sealed class NetworkDto
    {
        public NodeDto[]? Nodes { get; set; }
        public EdgeDto[]? Edges { get; set; }
    }

    private sealed class NodeDto
    {
        public int Id { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public bool Outside { get; set; }
    }

    private sealed class EdgeDto
    {
        public int From { get; set; }
        public int To { get; set; }
        public float Thickness { get; set; }
        public string? Type { get; set; }
    }

    private sealed class RoadDto
    {
        public int X0 { get; set; }
        public int Y0 { get; set; }
        public int X1 { get; set; }
        public int Y1 { get; set; }
        public float Thickness { get; set; }
        public string? Design { get; set; }
    }

    private sealed class PlacementDto
    {
        public string TemplateId { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int? Symmetry { get; set; }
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
