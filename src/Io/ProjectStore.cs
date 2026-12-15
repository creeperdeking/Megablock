using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Which map layers are drawn. A missing saved value means every layer is on.</summary>
public readonly record struct MapLayers(bool Altitude, bool Rivers, bool Contours, bool Elevations, bool Blocks, bool Infrastructure)
{
    public static MapLayers All => FromMask(63);

    public int ToMask() =>
        (Altitude ? 1 : 0)
        | (Rivers ? 2 : 0)
        | (Contours ? 4 : 0)
        | (Elevations ? 8 : 0)
        | (Blocks ? 16 : 0)
        | (Infrastructure ? 32 : 0);

    public static MapLayers FromMask(int mask) => new(
        (mask & 1) != 0,
        (mask & 2) != 0,
        (mask & 4) != 0,
        (mask & 8) != 0,
        (mask & 16) != 0,
        (mask & 32) != 0);
}

// Stable identifiers in view.json, independent of the order of the tabs on screen.
public static class EditorTab
{
    public const int Map = 0;
    public const int Block = 1;
    public const int Road = 2;
    public const int Zone = 3;

    public static bool ShowsCity(int tab) => tab == Map;
}

public readonly record struct EditorView(int Tab, float? MapX, float? MapY, float? MapZoom, int Layers = -1)
{
    public static EditorView Default { get; } = new(0, null, null, null);

    public MapLayers ShownLayers => Layers < 0 ? MapLayers.All : MapLayers.FromMask(Layers);

    public bool HasMapCamera =>
        MapX is float x && float.IsFinite(x)
        && MapY is float y && float.IsFinite(y)
        && MapZoom is float zoom && float.IsFinite(zoom) && zoom > 0f;
}

public sealed class LoadResult
{
    public required EditorSession Session { get; init; }
    public bool CreatedDefault { get; init; }
    public EditorView View { get; init; } = EditorView.Default;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public static partial class ProjectStore
{
    private const int CityVersion = 3;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions Compact = new(JsonOptions) { WriteIndented = false };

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

        using var save = new PendingCity(dataDirectory);
        save.Write(CityJson(session.City));
        save.Publish();
    }

    private sealed class PendingCity(string directory) : IDisposable
    {
        private readonly string _temp = Path.Combine(directory, $"city.json.{Guid.NewGuid():N}.tmp");
        internal string Target { get; } = Path.Combine(directory, "city.json");
        internal void Write(string json) => File.WriteAllText(_temp, json);
        internal void Publish() => File.Move(_temp, Target, overwrite: true);
        public void Dispose()
        {
            if (File.Exists(_temp)) File.Delete(_temp);
        }
    }

    internal static string CityJson(CityDocument city)
    {
        var cityDto = new CityDto
        {
            Version = CityVersion,
            Width = city.Width,
            Height = city.Height,
            Year = city.Year,
            Placements = city.Placements.Select(ToPlacementDto).ToArray(),
            Zones = city.Zones.Count == 0
                ? null
                : city.Zones.Select(zone => new CityZoneDto
                {
                    ZoneId = zone.ZoneId,
                    X = zone.X,
                    Y = zone.Y,
                    CellsWide = zone.CellsWide,
                    CellsHigh = zone.CellsHigh,
                    Use = (int)zone.Use,
                }).ToArray(),
            HydroPlants = city.HydroPlants.Count == 0
                ? null
                : city.HydroPlants.Select(plant => new HydroPlantDto { X = plant.X, Y = plant.Y, Power = plant.PowerWatts }).ToArray(),
            HydroConduits = city.HydroConduits.Count == 0
                ? null
                : city.HydroConduits.Select(vertex => new HydroVertexDto
                {
                    PlantX = vertex.PlantX,
                    PlantY = vertex.PlantY,
                    X = vertex.X,
                    Y = vertex.Y,
                    Chain = vertex.Chain,
                }).ToArray(),
            PerimeterRoads = city.PerimeterRoads.Count == 0 ? null
                : JsonSerializer.SerializeToElement(city.PerimeterRoads, JsonOptions),
            Infrastructure = WriteInfrastructure(city.Infrastructure, city.HighwayJunctions, city.HighwayExits) is { } graph
                ? JsonSerializer.SerializeToElement(graph, JsonOptions) : null,
            HalfBlockAltitudes = city.HalfBlockAltitudes is { } grid
                ? JsonSerializer.SerializeToElement(WriteHalfBlockAltitudes(grid)) : null,
        };
        return JsonSerializer.Serialize(cityDto, JsonOptions);
    }

    /// <summary>
    /// Writes the half-block altitude grid into an existing city file when the terrain samples are available.
    /// </summary>
    public static bool StoreHalfBlockAltitudes(string dataDirectory)
    {
        var cityPath = Path.Combine(dataDirectory, "city.json");
        if (!File.Exists(cityPath))
            return false;
        var warnings = new List<string>();
        var city = ReadCity(cityPath, warnings);
        ApplyHalfBlockAltitudes(city, dataDirectory);
        if (city.HalfBlockAltitudes == null)
            return false;

        var root = JsonNode.Parse(File.ReadAllText(cityPath))!.AsObject();
        root["halfBlockAltitudes"] = WriteHalfBlockAltitudes(city.HalfBlockAltitudes);
        File.WriteAllText(cityPath, root.ToJsonString(JsonOptions));
        return true;
    }

    public static void SaveView(string dataDirectory, EditorView view)
    {
        Directory.CreateDirectory(dataDirectory);
        bool saveCamera = EditorTab.ShowsCity(view.Tab);
        var dto = new ViewDto
        {
            Tab = Math.Max(0, view.Tab),
            MapX = saveCamera ? view.MapX : null,
            MapY = saveCamera ? view.MapY : null,
            MapZoom = saveCamera ? view.MapZoom : null,
            Layers = view.ShownLayers.ToMask(),
        };
        File.WriteAllText(Path.Combine(dataDirectory, "view.json"), JsonSerializer.Serialize(dto, JsonOptions));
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
            city = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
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
                city = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
                createdDefault = true;
            }
        }

        if (library.Count == 0)
        {
            const int size = EditorConstants.DefaultTemplateSize;
            library.Add(new BlockTemplate(Guid.NewGuid().ToString("N"), "Block", size, size));
            createdDefault = true;
        }

        var zoneDirectory = Path.Combine(dataDirectory, "zones");
        var roadsDirectory = Path.Combine(dataDirectory, "roads");
        if (Directory.Exists(roadsDirectory)) library.UpdateRoads(RoadStore.ReadAll(roadsDirectory));
        if (Directory.Exists(zoneDirectory))
            library.UpdateZones(ZoneStore.ReadAll(zoneDirectory));
        warnings.AddRange(TemplateMath.Normalize(library));
        DropInvalidCityPlacements(city, library, warnings);
        ApplyHalfBlockAltitudes(city, dataDirectory);

        var session = new EditorSession(city);
        foreach (var design in library.ZoneDesigns) session.Library.ZoneDesigns.Add(design.Key, design.Value);
        session.Library.UpdateRoads(library.RoadDesigns.Values);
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
            View = ReadView(dataDirectory),
            Warnings = warnings,
        };
    }

    /// <summary>Reads the open city.json and view.json. Terrain files in the data directory replace stored altitudes, as Load does.</summary>
    public static (CityDocument City, EditorView View, IReadOnlyList<string> Warnings) ReadOpenCity(string dataDirectory, TemplateLibrary library)
    {
        var warnings = new List<string>();
        var cityPath = Path.Combine(dataDirectory, "city.json");
        CityDocument city;
        if (!File.Exists(cityPath))
        {
            city = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
        }
        else
        {
            try
            {
                city = ReadCity(cityPath, warnings);
            }
            catch (Exception ex)
            {
                File.Copy(cityPath, cityPath + ".invalid", overwrite: true);
                warnings.Add($"City file could not be read ({ex.Message}). A new city was started.");
                city = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
            }
        }

        DropInvalidCityPlacements(city, library, warnings);
        ApplyHalfBlockAltitudes(city, dataDirectory);
        return (city, ReadView(dataDirectory), warnings);
    }

    public static void WriteEmptyCity(string path, int width, int height)
    {
        if (width < 1 || height < 1 || width > EditorConstants.MaxCitySize || height > EditorConstants.MaxCitySize)
            throw new ArgumentOutOfRangeException(nameof(width), "City size is out of range.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var dto = new CityDto
        {
            Version = CityVersion,
            Width = width,
            Height = height,
            Year = CityDocument.StartYear,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(dto, JsonOptions));
    }

    private static EditorView ReadView(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "view.json");
        if (!File.Exists(path))
            return EditorView.Default;

        try
        {
            var dto = JsonSerializer.Deserialize<ViewDto>(File.ReadAllText(path), JsonOptions);
            if (dto == null)
                return EditorView.Default;
            return new EditorView(Math.Max(0, dto.Tab), dto.MapX, dto.MapY, dto.MapZoom, dto.Layers ?? -1);
        }
        catch (Exception)
        {
            return EditorView.Default;
        }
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

        if (kept.Count != city.Placements.Count)
        {
            city.Placements.Clear();
            city.Placements.AddRange(kept);
        }
        city.PrunePerimeterRoads(library);
        if (city.PruneHighwayExits(library) > 0) warnings.Add("Skipped invalid or closely spaced highway exits.");
    }

    private static BlockTemplate ReadTemplate(string path)
    {
        var dto = JsonSerializer.Deserialize<TemplateDto>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Block file is empty.");
        return FromDto(dto);
    }

    private static BlockTemplate FromDto(TemplateDto dto)
    {
        if (dto.Version > EditorConstants.DocumentVersion)
            throw new InvalidDataException($"Block file version {dto.Version} is newer than this editor.");
        if (string.IsNullOrWhiteSpace(dto.Id))
            throw new InvalidDataException("Block file is missing an id.");
        SafeFileName(dto.Id);
        if (dto.Width < 1 || dto.Height < 1 || dto.Width > EditorConstants.MaxTemplateSize || dto.Height > EditorConstants.MaxTemplateSize)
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
            .Select(zone => new ZoneMark(
                zone.X,
                zone.Y,
                (BuildingUse)zone.Use,
                (byte)Math.Clamp(zone.Floors, 1, EditorConstants.MaxBuildingFloors),
                string.IsNullOrWhiteSpace(zone.ZoneId) ? null : zone.ZoneId))
            .ToArray();
        var surveys = (dto.Surveys ?? Array.Empty<SurveyDto>())
            .Select(line => new SurveyLine(line.X0, line.Y0, line.X1, line.Y1))
            .ToArray();
        if (dto.Network?.Nodes == null || dto.Network.Edges == null)
            throw new InvalidDataException("Block file is missing its road network.");
        template.LoadContents(cells, children, zones: zones, surveys: surveys);
        template.LoadNetwork(ReadNetwork(dto.Network, dto.Width, dto.Height));
        template.Mirror = MirrorMode.Four;
        var spacingX = dto.RulerSpacing == 0 ? BlockTemplate.DefaultRulerSpacing : dto.RulerSpacing;
        var spacingY = dto.RulerSpacingY == 0 ? spacingX : dto.RulerSpacingY;
        template.SetRuler(spacingX, spacingY, dto.RulerOriginX, dto.RulerOriginY);
        return template;
    }

    private static CityDocument ReadCity(string path, List<string> warnings) =>
        ParseCity(File.ReadAllText(path), warnings);

    internal static CityDocument ParseCity(string json, List<string> warnings)
    {
        var dto = JsonSerializer.Deserialize<CityDto>(json, JsonOptions)
            ?? throw new InvalidDataException("City file is empty.");
        if (dto.Version != CityVersion)
            throw new InvalidDataException($"Expected city file version {CityVersion}, found {dto.Version}.");
        var city = new CityDocument(dto.Width, dto.Height)
        {
            Year = dto.Year == 0 ? CityDocument.StartYear : dto.Year,
        };
        foreach (var placement in dto.Placements ?? Array.Empty<PlacementDto>())
        {
            if (string.IsNullOrWhiteSpace(placement.TemplateId))
            {
                warnings.Add("Skipped a city placement with no block id.");
                continue;
            }

            city.Placements.Add(new Placement(placement.TemplateId, placement.X, placement.Y, placement.Symmetry ?? 0)
                { Source = placement.Source });
        }

        if (dto.PerimeterRoads is { } roads)
        {
            if (roads.ValueKind != JsonValueKind.Array) warnings.Add("Skipped invalid perimeter roads.");
            else foreach (var entry in roads.EnumerateArray())
            {
                if (!TryProfile<PerimeterRoad>(entry, out var r) || !r.Fits(city) ||
                    city.PerimeterRoads.Any(old => old.Vertical == r.Vertical && old.At == r.At &&
                        old.Start < r.End && old.End > r.Start))
                    warnings.Add("Skipped an invalid or overlapping perimeter road.");
                else if (r.Lanes != PerimeterRoad.DefaultLanes)
                    city.PerimeterRoads.Add(r);
            }
        }

        foreach (var zone in dto.Zones ?? Array.Empty<CityZoneDto>())
        {
            if (string.IsNullOrWhiteSpace(zone.ZoneId) || zone.CellsWide < 1 || zone.CellsHigh < 1)
            {
                warnings.Add("Skipped a city zone with no design.");
                continue;
            }

            if (zone.X < 0 || zone.Y < 0 || zone.X + zone.CellsWide > city.Width || zone.Y + zone.CellsHigh > city.Height)
            {
                warnings.Add("Skipped a city zone that did not fit.");
                continue;
            }

            city.Zones.Add(new CityZone(zone.ZoneId, zone.X, zone.Y, zone.CellsWide, zone.CellsHigh, (BuildingUse)zone.Use));
        }

        var step = EditorConstants.InfrastructureCells;
        foreach (var plant in dto.HydroPlants ?? Array.Empty<HydroPlantDto>())
        {
            if (plant.X < 0 || plant.Y < 0 || plant.X + step > city.Width || plant.Y + step > city.Height)
            {
                warnings.Add("Skipped a hydro powerplant that did not fit.");
                continue;
            }

            city.HydroPlants.Add(new HydroPlant(plant.X, plant.Y, MathF.Max(0f, plant.Power)));
        }

        foreach (var vertex in dto.HydroConduits ?? Array.Empty<HydroVertexDto>())
        {
            if (vertex.X < -1f || vertex.Y < -1f || vertex.X > city.Width + 1f || vertex.Y > city.Height + 1f)
            {
                warnings.Add("Skipped a conduit point outside the map.");
                continue;
            }

            city.HydroConduits.Add(new HydroVertex(vertex.PlantX, vertex.PlantY, vertex.X, vertex.Y, Math.Max(0, vertex.Chain)));
        }


        if (dto.Infrastructure is { } infrastructure)
            ReadInfrastructure(infrastructure, city, warnings);
        if (dto.HalfBlockAltitudes is { } altitudes)
            ReadHalfBlockAltitudes(altitudes, city, warnings);

        return city;
    }

    private static JsonObject WriteHalfBlockAltitudes(HalfBlockAltitudes grid)
    {
        var bytes = new byte[grid.Meters.Length * sizeof(float)];
        Buffer.BlockCopy(grid.Meters, 0, bytes, 0, bytes.Length);
        return new JsonObject
        {
            ["step"] = grid.Step,
            ["columns"] = grid.Columns,
            ["rows"] = grid.Rows,
            ["meters"] = Convert.ToBase64String(bytes),
        };
    }

    private static void ReadHalfBlockAltitudes(JsonElement grid, CityDocument city, List<string> warnings)
    {
        if (!grid.TryGetProperty("step", out var stepValue)
            || !grid.TryGetProperty("columns", out var columnsValue)
            || !grid.TryGetProperty("rows", out var rowsValue)
            || !grid.TryGetProperty("meters", out var metersValue)
            || metersValue.ValueKind != JsonValueKind.String)
        {
            warnings.Add("Skipped half-block altitudes that could not be read.");
            return;
        }

        var step = stepValue.GetInt32();
        var columns = columnsValue.GetInt32();
        var rows = rowsValue.GetInt32();
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(metersValue.GetString() ?? "");
        }
        catch (FormatException)
        {
            warnings.Add("Skipped half-block altitudes that could not be read.");
            return;
        }

        if (step != EditorConstants.InfrastructureCells
            || columns < 1
            || rows < 1
            || columns != city.Width / step + 1
            || rows != city.Height / step + 1
            || bytes.Length != columns * rows * sizeof(float))
        {
            warnings.Add("Skipped half-block altitudes that did not match the map.");
            return;
        }

        var meters = new float[columns * rows];
        Buffer.BlockCopy(bytes, 0, meters, 0, bytes.Length);
        city.HalfBlockAltitudes = new HalfBlockAltitudes(step, columns, rows, meters);
    }

    private static void ApplyHalfBlockAltitudes(CityDocument city, string dataDirectory)
    {
        var sampled = TryReadSampledHalfBlocks(dataDirectory, city.Width, city.Height);
        if (sampled != null)
            city.HalfBlockAltitudes = sampled;
        else
            city.HalfBlockAltitudes ??= TryBuildHalfBlockAltitudes(dataDirectory, city.Width, city.Height);
    }

    /// <summary>
    /// Direct terrarium samples on the half-block lattice, including side centers and block centers.
    /// </summary>
    private static HalfBlockAltitudes? TryReadSampledHalfBlocks(string dataDirectory, int width, int height)
    {
        var path = Path.Combine(dataDirectory, "terrain", "elevation-half.bin");
        if (!File.Exists(path))
            return null;
        var step = EditorConstants.InfrastructureCells;
        var block = EditorConstants.BlockCells;
        if (step < 1 || width < block || height < block || width % block != 0 || height % block != 0)
            return null;
        var columns = width / step + 1;
        var rows = height / step + 1;
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length != columns * rows * sizeof(short))
            return null;
        var meters = new float[columns * rows];
        for (var index = 0; index < meters.Length; index++)
            meters[index] = BitConverter.ToInt16(bytes, index * sizeof(short));
        return new HalfBlockAltitudes(step, columns, rows, meters);
    }

    private static HalfBlockAltitudes? TryBuildHalfBlockAltitudes(string dataDirectory, int width, int height)
    {
        var path = Path.Combine(dataDirectory, "terrain", "elevation.bin");
        if (!File.Exists(path))
            return null;
        var block = EditorConstants.BlockCells;
        if (width < block || height < block || width % block != 0 || height % block != 0)
            return null;
        var columns = width / block;
        var rows = height / block;
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length != columns * rows * sizeof(short))
            return null;
        var samples = new short[columns * rows];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return TerrainElevation.BuildGrid(width, height, columns, rows, samples);
    }

    private static InfrastructureGraphDto? WriteInfrastructure(InfrastructureNetwork network,
        IReadOnlyList<HighwayJunction> junctions, IReadOnlyList<HighwayExit> exits)
    {
        if (network.Edges.Count == 0 && junctions.Count == 0)
            return null;
        return new InfrastructureGraphDto
        {
            Nodes = network.Nodes.Select(node => new InfrastructureNodeDto
            {
                Id = node.Id,
                X = node.Anchored ? node.AnchorX : node.X,
                Y = node.Anchored ? node.AnchorY : node.Y,
            }).ToArray(),
            Edges = network.Edges.Select(edge => new InfrastructureEdgeDto
            {
                From = edge.From,
                To = edge.To,
                Kind = edge.Kind.ToString(),
                Height = edge.HeightMeters,
                Volume = edge.VolumeCubicMeters,
                Name = edge.Name,
                Lanes = edge.Lanes,
            }).ToArray(),
            Exits = exits.Count == 0 ? null : exits.ToArray(),
            Junctions = junctions.Count == 0
                ? null
                : junctions.Select(junction => new HighwayJunctionDto { X = junction.X, Y = junction.Y, Kind = junction.Kind.ToString(), Turns = junction.Turns }).ToArray(),
        };
    }

    private static bool IsWhole(double value) => Math.Abs(value - Math.Round(value)) <= 1e-4;

    private static void ReadInfrastructure(JsonElement infrastructure, CityDocument city, List<string> warnings)
    {
        if (infrastructure.ValueKind == JsonValueKind.Array)
        {
            foreach (var line in infrastructure.EnumerateArray())
            {
                if (!line.TryGetProperty("kind", out var kindValue) || !Enum.TryParse<InfrastructureKind>(kindValue.GetString(), out var kind))
                {
                    warnings.Add("Skipped an unknown infrastructure line.");
                    continue;
                }

                if (!line.TryGetProperty("x0", out var x0Value) || !line.TryGetProperty("y0", out var y0Value)
                    || !line.TryGetProperty("x1", out var x1Value) || !line.TryGetProperty("y1", out var y1Value))
                {
                    warnings.Add("Skipped an infrastructure line that did not fit.");
                    continue;
                }

                var x0 = x0Value.GetInt32();
                var y0 = y0Value.GetInt32();
                var x1 = x1Value.GetInt32();
                var y1 = y1Value.GetInt32();
                if (x0 < 0 || y0 < 0 || x1 < 0 || y1 < 0
                    || x0 > city.Width || y0 > city.Height || x1 > city.Width || y1 > city.Height
                    || (x0 == x1 && y0 == y1))
                {
                    warnings.Add("Skipped an infrastructure line that did not fit.");
                    continue;
                }

                city.Infrastructure.TryConnect(kind, x0, y0, x1, y1);
            }

            city.Infrastructure.SplitCrossings();
            city.Infrastructure.MergeStraightRuns();
            return;
        }

        if (infrastructure.ValueKind != JsonValueKind.Object)
            return;

        var nodes = new List<InfrastructureNode>();
        var seen = new HashSet<int>();
        if (infrastructure.TryGetProperty("nodes", out var nodeArray))
        {
            foreach (var node in nodeArray.EnumerateArray())
            {
                var id = node.GetProperty("id").GetInt32();
                var x = node.GetProperty("x").GetDouble();
                var y = node.GetProperty("y").GetDouble();
                if (!seen.Add(id) || x < 0 || y < 0 || x > city.Width || y > city.Height)
                {
                    warnings.Add("Skipped an infrastructure node that did not fit.");
                    continue;
                }

                var whole = IsWhole(x) && IsWhole(y);
                var column = (int)Math.Round(x);
                var row = (int)Math.Round(y);
                nodes.Add(whole
                    ? new InfrastructureNode(id, column, row)
                    : new InfrastructureNode(id, column, row, (float)x, (float)y, true));
            }
        }

        var ids = seen;
        var points = nodes.ToDictionary(n=>n.Id);
        var edges = new List<InfrastructureEdge>();
        if (infrastructure.TryGetProperty("edges", out var edgeArray))
        {
            foreach (var edge in edgeArray.EnumerateArray())
            {
                var from = edge.GetProperty("from").GetInt32();
                var to = edge.GetProperty("to").GetInt32();
                var kindText = edge.TryGetProperty("kind", out var kindValue) ? kindValue.GetString() : null;
                if (!Enum.TryParse<InfrastructureKind>(kindText, out var kind) || !ids.Contains(from) || !ids.Contains(to) || from == to)
                {
                    warnings.Add("Skipped an infrastructure edge that did not fit.");
                    continue;
                }

                float? height = edge.TryGetProperty("height", out var heightValue) && heightValue.TryGetSingle(out var heightMeters) ? heightMeters : null;
                float? volume = edge.TryGetProperty("volume", out var volumeValue) && volumeValue.TryGetSingle(out var volumeMeters) ? volumeMeters : null;
                var name = edge.TryGetProperty("name", out var nameValue) && nameValue.ValueKind == JsonValueKind.String ? nameValue.GetString() : null;
                if (string.IsNullOrWhiteSpace(name))
                    name = null;
                HighwayLanes? lanes = null;
                if (kind == InfrastructureKind.SurfaceRoad)
                {
                    if (!points.TryGetValue(from,out var a) || !points.TryGetValue(to,out var b) ||
                        a.Anchored || b.Anchored || !SurfaceRoad.Straight(a.X,a.Y,b.X,b.Y) ||
                        !edge.TryGetProperty("lanes",out var width) || !TryProfile<HighwayLanes>(width,out var pair) ||
                        !SurfaceRoad.Valid(pair))
                    {
                        warnings.Add("Skipped a malformed surface road.");
                        continue;
                    }
                    lanes=pair;
                }
                if (kind == InfrastructureKind.Highway && edge.TryGetProperty("lanes", out var section))
                {
                    if (TryProfile<HighwayLanes>(section, out var profile) && profile.Valid)
                        lanes = profile.Override;
                    else warnings.Add("Invalid highway lane counts. Using three lanes each way.");
                }
                edges.Add(new InfrastructureEdge(from, to, kind, height, volume, name, lanes));
            }
        }

        city.Infrastructure.Restore(nodes, edges);
        city.Infrastructure.SplitCrossings();
        city.Infrastructure.MergeStraightRuns();
        if (infrastructure.TryGetProperty("exits", out var exits) && exits.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in exits.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Object &&
                    value.TryGetProperty("x",out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out double px) &&
                    value.TryGetProperty("y",out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetDouble(out double py) &&
                    value.TryGetProperty("dx",out var dx) && dx.ValueKind == JsonValueKind.Number && dx.TryGetInt32(out int vx) &&
                    value.TryGetProperty("dy",out var dy) && dy.ValueKind == JsonValueKind.Number && dy.TryGetInt32(out int vy))
                {
                    RampPair? ReadPair(string key)
                    {
                        if (!value.TryGetProperty(key, out var pair)) return null;
                        if (TryProfile<RampPair>(pair, out var r) && r.Valid) return r;
                        warnings.Add("Invalid ramp capacity. Using standard ramps.");
                        return RampPair.Standard;
                    }
                    city.HighwayExits.Add(new(px,py,vx,vy,ReadPair("ramps"),ReadPair("reverse")));
                }
                else warnings.Add("Skipped a malformed highway exit.");
            }
        }
        if (!infrastructure.TryGetProperty("junctions", out var junctionArray) || junctionArray.ValueKind != JsonValueKind.Array)
            return;
        foreach (var junction in junctionArray.EnumerateArray())
        {
            if (!junction.TryGetProperty("x", out var xValue) || !junction.TryGetProperty("y", out var yValue)
                || !junction.TryGetProperty("kind", out var kindValue)
                || kindValue.ValueKind != JsonValueKind.String
                || !Enum.TryParse<HighwayJunctionKind>(kindValue.GetString(), out var kind)
                || !Enum.IsDefined(kind))
            {
                warnings.Add("Skipped a highway junction that did not fit.");
                continue;
            }

            var x = xValue.GetInt32();
            var y = yValue.GetInt32();
            if (x < 0 || y < 0 || x > city.Width || y > city.Height)
            {
                warnings.Add("Skipped a highway junction that did not fit.");
                continue;
            }

            city.HighwayJunctions.RemoveAll(existing => existing.X == x && existing.Y == y);
            HighwayTurn[]? turns = null;
            if (kind == HighwayJunctionKind.Connected)
            {
                if (junction.TryGetProperty("turns", out var list) && list.ValueKind == JsonValueKind.Array
                    && TryProfile<HighwayTurn[]>(list, out var saved) && saved.Length > 0
                    && saved.All(t => t.Valid) && saved.DistinctBy(t => (t.From,t.To)).Count() == saved.Length)
                    turns = saved;
                else
                {
                    warnings.Add("Invalid highway connectors. Keeping the highways separate.");
                    kind = HighwayJunctionKind.GradeSeparated;
                }
            }
            city.HighwayJunctions.Add(new HighwayJunction(x, y, kind, turns));
        }
    }

    private static bool TryProfile<T>(JsonElement element, out T value)
    {
        try
        {
            value = element.Deserialize<T>(JsonOptions)!;
            return value != null;
        }
        catch (JsonException)
        {
            value = default!;
            return false;
        }
    }

    private static TemplateDto ToDto(BlockTemplate template) => new()
    {
        Version = EditorConstants.DocumentVersion,
        Id = template.Id,
        Name = template.Name,
        Width = template.Width,
        Height = template.Height,
        Mirror = (int)MirrorMode.Four,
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
    };

    private static ZoneDto[]? WriteZones(BlockTemplate template)
    {
        if (template.Zones.Count == 0)
            return null;
        var filled = template.FilledZones();
        var layout = template.ZoneLayout;
        return template.Zones.Select(mark =>
        {
            var dto = new ZoneDto
            {
                X = mark.X,
                Y = mark.Y,
                Use = (int)mark.Use,
                Floors = mark.Floors,
                ZoneId = mark.ZoneId,
            };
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
        Source = placement.Source,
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

    // Keep the flat array compatible with existing templates.
    // Indenting each cell adds 65,536 lines to a standard block.
    private sealed class PackedCellsConverter : JsonConverter<int[]>
    {
        public override int[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<int[]>(ref reader, options);

        public override void Write(Utf8JsonWriter writer, int[] value, JsonSerializerOptions options) =>
            writer.WriteRawValue(JsonSerializer.SerializeToUtf8Bytes(value, Compact), skipInputValidation: true);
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
        [JsonConverter(typeof(PackedCellsConverter))]
        public int[]? Cells { get; set; }
        public GridCell[]? Entries { get; set; }
        public NetworkDto? Network { get; set; }
        public ZoneDto[]? Zones { get; set; }
        public SurveyDto[]? Surveys { get; set; }
        public PlacementDto[]? Children { get; set; }
    }

    private sealed class ZoneDto
    {
        public float X { get; set; }
        public float Y { get; set; }
        public int Use { get; set; }
        public int Floors { get; set; }
        public string? ZoneId { get; set; }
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

    private sealed class PlacementDto
    {
        public SourceCounts? Source { get; set; }
        public string TemplateId { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int? Symmetry { get; set; }
    }

    private sealed class CityDto
    {
        public int Version { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Year { get; set; }
        public PlacementDto[]? Placements { get; set; }
        public CityZoneDto[]? Zones { get; set; }
        public HydroPlantDto[]? HydroPlants { get; set; }
        public HydroVertexDto[]? HydroConduits { get; set; }
        public JsonElement? PerimeterRoads { get; set; }
        public JsonElement? Infrastructure { get; set; }
        public JsonElement? HalfBlockAltitudes { get; set; }
    }

    private sealed class HydroPlantDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public float Power { get; set; }
    }

    private sealed class HydroVertexDto
    {
        public int PlantX { get; set; }
        public int PlantY { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public int Chain { get; set; }
    }

    private sealed class CityZoneDto
    {
        public string ZoneId { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int CellsWide { get; set; }
        public int CellsHigh { get; set; }
        public int Use { get; set; }
    }

    private sealed class InfrastructureGraphDto
    {
        public InfrastructureNodeDto[]? Nodes { get; set; }
        public InfrastructureEdgeDto[]? Edges { get; set; }
        public HighwayJunctionDto[]? Junctions { get; set; }
        public HighwayExit[]? Exits { get; set; }
    }

    private sealed class HighwayJunctionDto
    {
        public HighwayTurn[]? Turns { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string? Kind { get; set; }
    }

    private sealed class InfrastructureNodeDto
    {
        public int Id { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
    }

    private sealed class InfrastructureEdgeDto
    {
        public HighwayLanes? Lanes { get; set; }
        public int From { get; set; }
        public int To { get; set; }
        public string? Kind { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Height { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Volume { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }
    }

    private sealed class ViewDto
    {
        public int Tab { get; set; }
        public float? MapX { get; set; }
        public float? MapY { get; set; }
        public float? MapZoom { get; set; }
        public int? Layers { get; set; }
    }
}
