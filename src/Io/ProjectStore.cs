using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Megablock;

// Values are persisted bit positions.
public enum MapLayer
{
    Altitude, Rivers, Contours, Elevations, Blocks,
    Highways, Exits, Arterials, Rail, Gateways, Zoning, Reference = 12, Farmland = 13 // Bit 11 marks the current encoding.
}

public readonly record struct MapLayers(bool Altitude, bool Rivers, bool Contours, bool Elevations, bool Blocks,
    bool Highways, bool Exits, bool Arterials, bool Rail, bool Gateways, bool Zoning = false, bool Reference = false, bool Farmland = false)
{
    private const int Extended = 1 << 11;
    public static MapLayers All => new(true, true, true, true, true, true, true, true, true, true);
    public static MapLayers Minimal => new(true, false, false, false, true, true, false, false, true, false);

    public bool this[MapLayer layer] => (ToMask() & (1 << (int)layer)) != 0;
    public MapLayers With(MapLayer layer, bool visible)
    {
        int bit = 1 << (int)layer;
        return FromMask(visible ? ToMask() | bit : ToMask() & ~bit);
    }

    public int ToMask() =>
        Extended | (Altitude ? 1 : 0)
        | (Rivers ? 2 : 0)
        | (Contours ? 4 : 0)
        | (Elevations ? 8 : 0)
        | (Blocks ? 16 : 0)
        | (Highways ? 32 : 0)
        | (Exits ? 64 : 0)
        | (Arterials ? 128 : 0)
        | (Rail ? 256 : 0)
        | (Gateways ? 512 : 0)
        | (Zoning ? 1024 : 0)
        | (Reference ? 4096 : 0)
        | (Farmland ? 8192 : 0);

    public static MapLayers FromMask(int mask)
    {
        if (mask < 0) return All;
        if ((mask & Extended) == 0)
            mask = (mask & 1024) != 0 ? mask & 1023 : (mask & 31) | ((mask & 32) != 0 ? 0b11111 << 5 : 0);
        bool Has(MapLayer layer) => (mask & (1 << (int)layer)) != 0;
        return new(Has(MapLayer.Altitude), Has(MapLayer.Rivers), Has(MapLayer.Contours),
            Has(MapLayer.Elevations), Has(MapLayer.Blocks), Has(MapLayer.Highways),
            Has(MapLayer.Exits), Has(MapLayer.Arterials), Has(MapLayer.Rail), Has(MapLayer.Gateways),
            Has(MapLayer.Zoning), Has(MapLayer.Reference), Has(MapLayer.Farmland));
    }
}

public readonly record struct EditorView(float? MapX, float? MapY, float? MapZoom, int Layers = -1, float UiScale = 0f)
{
    public static EditorView Default { get; } = new(null, null, null);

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

public static class ProjectStore
{
    private const int CityVersion = 4;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Save(EditorSession session, string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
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
            Wind = city.Wind,
            Gateways = city.Gateways.Count == 0 ? null : city.Gateways.ToArray(),
            Policy = city.Policy == CityPolicy.Default ? null : city.Policy,
            LandZoning = city.LandZoning.Count == 0 ? null : city.LandZoning.Select(z =>
                new[] { z.Key.Bx, z.Key.By, (int)z.Value.MaxResidential, (int)z.Value.AllowedUses }).ToArray(),
            Placements = city.Placements.ToArray(),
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
            Infrastructure = WriteInfrastructure(city.Infrastructure, city.HighwayJunctions) is { } graph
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
        var dto = new ViewDto
        {
            Tab = 0,
            MapX = view.MapX,
            MapY = view.MapY,
            MapZoom = view.MapZoom,
            Layers = view.ShownLayers.ToMask(),
            UiScale = view.UiScale,
        };
        File.WriteAllText(Path.Combine(dataDirectory, "view.json"), JsonSerializer.Serialize(dto, JsonOptions));
    }

    // Reading a reference never creates, repairs or activates a save slot.
    public static ReferenceCity ReadReference(string dataDirectory, MapSlot slot)
    {
        var warnings = new List<string>();
        if (slot.Id.Length is 0 or > 64 || !slot.Id.All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException("Invalid reference map ID.");
        var city = ReadCity(Path.Combine(dataDirectory, "maps", slot.Id, "city.json"), warnings);
        DropInvalidCityPlacements(city, warnings);
        if (warnings.Count != 0) throw new InvalidDataException(warnings[0]);
        return new ReferenceCity(slot.Name, city);
    }

    public static LoadResult Load(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        var warnings = new List<string>();

        var cityPath = Path.Combine(dataDirectory, "city.json");
        CityDocument city;
        var createdDefault = !File.Exists(cityPath);
        if (createdDefault)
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

        DropInvalidCityPlacements(city, warnings);
        ApplyHalfBlockAltitudes(city, dataDirectory);

        var session = new EditorSession(city);
        if (warnings.Count > 0)
            session.SetStatus(string.Join(" ", warnings));
        else if (createdDefault)
            session.SetStatus("Choose Place blocks to start building.");

        return new LoadResult
        {
            Session = session,
            CreatedDefault = createdDefault,
            View = ReadView(dataDirectory),
            Warnings = warnings,
        };
    }

    public static (CityDocument City, EditorView View, IReadOnlyList<string> Warnings) ReadOpenCity(string dataDirectory)
    {
        var loaded = Load(dataDirectory);
        return (loaded.Session.City, loaded.View, loaded.Warnings);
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
            Wind = PrevailingWind.Default,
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
            // Older saves could open a design tab. Only tab 0 stored a map camera.
            var layers = dto.Layers ?? -1;
            float scale = dto.UiScale is >= 1 and <= 2.25f ? dto.UiScale : 0;
            return dto.Tab == 0
                ? new EditorView(dto.MapX, dto.MapY, dto.MapZoom, layers, scale)
                : new EditorView(null, null, null, layers, scale);
        }
        catch (Exception)
        {
            return EditorView.Default;
        }
    }

    private static void DropInvalidCityPlacements(CityDocument city, List<string> warnings)
    {
        // Grid-aligned blocks overlap only at identical origins. Older maps can also have offset blocks.
        const int size = EditorConstants.BlockCells;
        bool aligned = city.Placements.TrueForAll(p => p.X % size == 0 && p.Y % size == 0);
        var origins = new HashSet<(int X, int Y)>();
        var kept = new List<Placement>(city.Placements.Count);
        foreach (var placement in city.Placements)
        {
            if (!StampRules.Fits(city, placement.X, placement.Y))
            {
                warnings.Add("Removed a city placement that did not fit.");
                continue;
            }

            bool overlaps = aligned
                ? !origins.Add((placement.X, placement.Y))
                : kept.Exists(p => StampRules.Overlaps(p, placement.X, placement.Y));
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
    }

    private static CityDocument ReadCity(string path, List<string> warnings) =>
        ParseCity(File.ReadAllText(path), warnings);

    internal static CityDocument ParseCity(string json, List<string> warnings)
    {
        var dto = JsonSerializer.Deserialize<CityDto>(json, JsonOptions)
            ?? throw new InvalidDataException("City file is empty.");
        if (dto.Version is not (3 or CityVersion))
            throw new InvalidDataException($"Expected city file version 3 or {CityVersion}, found {dto.Version}.");
        var city = new CityDocument(dto.Width, dto.Height)
        {
            Year = dto.Year == 0 ? CityDocument.StartYear : dto.Year,
            Wind = dto.Wind ?? PrevailingWind.Default,
        };

        // Legacy v3 templateId and symmetry are ignored by the placement serializer.
        city.Policy = dto.Policy ?? CityPolicy.Default;
        if (dto.Gateways != null) city.Gateways.AddRange(dto.Gateways);
        if (dto.Placements != null) city.Placements.AddRange(dto.Placements);

        if (dto.PerimeterRoads is { } roads)
        {
            if (roads.ValueKind != JsonValueKind.Array) warnings.Add("Skipped invalid perimeter roads.");
            var sections = new Dictionary<(bool, int), List<PerimeterRoad>>();
            if (roads.ValueKind == JsonValueKind.Array)
            foreach (var entry in roads.EnumerateArray())
            {
                if (!TryProfile<PerimeterRoad>(entry, out var r) || !r.Fits(city) ||
                    (sections.TryGetValue((r.Vertical, r.At), out var existing) &&
                        existing.Any(old => old.Start < r.End && old.End > r.Start)))
                    warnings.Add("Skipped an invalid or overlapping perimeter road.");
                else if (r.Lanes != PerimeterRoad.DefaultLanes)
                {
                    if (existing == null) sections[(r.Vertical, r.At)] = existing = [];
                    existing.Add(r);
                    city.PerimeterRoads.Add(r);
                }
            }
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

        if (dto.LandZoning != null)
        {
            const int size = EditorConstants.BlockCells;
            var built = city.Placements.Select(p => (p.X / size, p.Y / size)).ToHashSet();
            foreach (var row in dto.LandZoning)
            {
                if (row is [var x, var y, >= 0 and <= 6, >= 0 and <= 31] && city.IsLand(x, y) && !built.Contains((x, y)))
                    city.LandZoning[(x, y)] = new((ResidentialDensityTier)row[2], (BlockUses)row[3]);
                else warnings.Add("Skipped invalid land zoning.");
            }
        }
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
        IReadOnlyList<HighwayJunction> junctions)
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
                Rail = edge.Rail,
            }).ToArray(),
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
                RailSpec? rail = null;
                if (kind == InfrastructureKind.Railway && edge.TryGetProperty("rail", out var spec))
                {
                    if (TryProfile<RailSpec>(spec, out var savedRail) && Enum.IsDefined(savedRail.Mode))
                        rail = savedRail;
                    else warnings.Add("Invalid rail profile. Using single-line subway.");
                }
                edges.Add(new InfrastructureEdge(from, to, kind, height, volume, name, lanes, rail));
            }
        }

        city.Infrastructure.Restore(nodes, edges);
        city.Infrastructure.SplitCrossings();
        city.Infrastructure.MergeStraightRuns();
        // Legacy exit arrays are ignored. Exits are derived from the current map.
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

    private sealed class CityDto
    {
        public int Version { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Year { get; set; }
        public PrevailingWind? Wind { get; set; }
        public CityGateway[]? Gateways { get; set; }
        public CityPolicy? Policy { get; set; }
        public int[][]? LandZoning { get; set; }
        public Placement[]? Placements { get; set; }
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

    private sealed class InfrastructureGraphDto
    {
        public InfrastructureNodeDto[]? Nodes { get; set; }
        public InfrastructureEdgeDto[]? Edges { get; set; }
        public HighwayJunctionDto[]? Junctions { get; set; }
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
        public RailSpec? Rail { get; set; }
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
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public float UiScale { get; set; }
    }
}
