using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

public sealed class MapSlot
{
    public required string Id { get; init; }
    public required string Name { get; set; }
}

/// <summary>
/// Named map saves beside the open city.json. The open files stay the map ProjectStore loads.
/// Each save is a copy under data/maps/&lt;id&gt;/.
/// </summary>
public sealed class MapCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly List<MapSlot> _maps = new();

    public string CurrentId { get; private set; } = "";

    public IReadOnlyList<MapSlot> Maps => _maps;

    public MapSlot Current => _maps.First(slot => slot.Id == CurrentId);

    internal static MapCatalog ForCapture(string dataDirectory, string name)
    {
        var catalog = new MapCatalog();
        catalog.Read(CatalogPath(dataDirectory));
        var slot = catalog.Maps.FirstOrDefault(m => IsSafeId(m.Id) && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"Unknown capture map {name}.");
        catalog.CurrentId = slot.Id;
        return catalog;
    }

    public static MapCatalog Open(string dataDirectory, bool readOnly = false)
    {
        var catalog = new MapCatalog();
        var path = CatalogPath(dataDirectory);
        if (readOnly)
        {
            if (File.Exists(path)) catalog.Read(path);
            catalog._maps.RemoveAll(slot => !IsSafeId(slot.Id) ||
                !File.Exists(Path.Combine(SlotDirectory(dataDirectory, slot.Id), "city.json")));
            return catalog;
        }
        Directory.CreateDirectory(dataDirectory);
        if (File.Exists(path))
        {
            try
            {
                catalog.Read(path);
            }
            catch (Exception)
            {
                File.Copy(path, path + ".invalid", overwrite: true);
                catalog = new MapCatalog();
            }
        }

        catalog.Repair(dataDirectory);
        return catalog;
    }

    public void Store(string dataDirectory)
    {
        if (!IsSafeId(CurrentId))
            return;
        var slotDirectory = SlotDirectory(dataDirectory, CurrentId);
        Directory.CreateDirectory(slotDirectory);
        var city = Path.Combine(dataDirectory, "city.json");
        if (File.Exists(city))
            CopyOver(city, Path.Combine(slotDirectory, "city.json"));
        var view = Path.Combine(dataDirectory, "view.json");
        if (File.Exists(view))
            CopyOver(view, Path.Combine(slotDirectory, "view.json"));
    }

    public MapSlot CreateEmpty(string dataDirectory, int width, int height)
    {
        var slot = new MapSlot { Id = NewId(), Name = NextNewMapName() };
        var slotDirectory = SlotDirectory(dataDirectory, slot.Id);
        Directory.CreateDirectory(slotDirectory);
        ProjectStore.WriteEmptyCity(Path.Combine(slotDirectory, "city.json"), width, height);
        ProjectStore.SaveView(slotDirectory, EditorView.Default);
        CopyOver(Path.Combine(slotDirectory, "city.json"), Path.Combine(dataDirectory, "city.json"));
        ProjectStore.SaveView(dataDirectory, EditorView.Default);
        _maps.Add(slot);
        CurrentId = slot.Id;
        Write(dataDirectory);
        return slot;
    }

    public void Activate(string dataDirectory, string id)
    {
        if (_maps.All(slot => slot.Id != id))
            throw new InvalidOperationException("That map is not in the save list.");
        CopyOver(Path.Combine(SlotDirectory(dataDirectory, id), "city.json"), Path.Combine(dataDirectory, "city.json"));
        var view = Path.Combine(SlotDirectory(dataDirectory, id), "view.json");
        if (File.Exists(view))
            CopyOver(view, Path.Combine(dataDirectory, "view.json"));
        else
            ProjectStore.SaveView(dataDirectory, EditorView.Default);
        CurrentId = id;
        Write(dataDirectory);
    }

    public bool Rename(string dataDirectory, string id, string name)
    {
        var slot = _maps.Find(item => item.Id == id);
        if (slot == null)
            return false;
        name = name.Trim();
        if (name.Length > 80)
            name = name[..80].Trim();
        if (name.Length == 0)
            return false;
        if (slot.Name == name)
            return true;
        slot.Name = name;
        Write(dataDirectory);
        return true;
    }

    /// <summary>Returns true when the open map changed and city.json now holds a different save.</summary>
    public bool Remove(string dataDirectory, string id, int emptyWidth, int emptyHeight)
    {
        var index = _maps.FindIndex(slot => slot.Id == id);
        if (index < 0)
            return false;
        var wasCurrent = _maps[index].Id == CurrentId;
        _maps.RemoveAt(index);
        var directory = SlotDirectory(dataDirectory, id);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        if (!wasCurrent)
        {
            Write(dataDirectory);
            return false;
        }

        if (_maps.Count == 0)
            CreateEmpty(emptyWidth, emptyHeight, dataDirectory);
        else
            Activate(dataDirectory, _maps[0].Id);
        return true;
    }

    private void CreateEmpty(int width, int height, string dataDirectory) =>
        CreateEmpty(dataDirectory, width, height);

    private void Repair(string dataDirectory)
    {
        var before = _maps.Count;
        _maps.RemoveAll(slot => !IsSafeId(slot.Id) || !File.Exists(Path.Combine(SlotDirectory(dataDirectory, slot.Id), "city.json")));
        var changed = _maps.Count != before;
        if (_maps.Count == 0)
        {
            AdoptWorkingCopy(dataDirectory, "Los Angeles");
            return;
        }

        if (_maps.All(slot => slot.Id != CurrentId))
        {
            CurrentId = _maps[0].Id;
            changed = true;
        }

        var working = Path.Combine(dataDirectory, "city.json");
        if (!File.Exists(working))
        {
            CopyOver(Path.Combine(SlotDirectory(dataDirectory, CurrentId), "city.json"), working);
            changed = true;
        }

        var workingView = Path.Combine(dataDirectory, "view.json");
        var slotView = Path.Combine(SlotDirectory(dataDirectory, CurrentId), "view.json");
        if (!File.Exists(workingView) && File.Exists(slotView))
        {
            CopyOver(slotView, workingView);
            changed = true;
        }

        if (changed)
            Write(dataDirectory);
    }

    private void AdoptWorkingCopy(string dataDirectory, string name)
    {
        var slot = new MapSlot { Id = NewId(), Name = name };
        var slotDirectory = SlotDirectory(dataDirectory, slot.Id);
        Directory.CreateDirectory(slotDirectory);
        var working = Path.Combine(dataDirectory, "city.json");
        if (!File.Exists(working))
            ProjectStore.WriteEmptyCity(working, EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
        CopyOver(working, Path.Combine(slotDirectory, "city.json"));
        var view = Path.Combine(dataDirectory, "view.json");
        if (File.Exists(view))
            CopyOver(view, Path.Combine(slotDirectory, "view.json"));
        else
            ProjectStore.SaveView(slotDirectory, EditorView.Default);
        _maps.Add(slot);
        CurrentId = slot.Id;
        Write(dataDirectory);
    }

    private string NextNewMapName()
    {
        var taken = new HashSet<string>(_maps.Select(slot => slot.Name), StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains("New map"))
            return "New map";
        for (var number = 2; ; number++)
        {
            var name = $"New map {number}";
            if (!taken.Contains(name))
                return name;
        }
    }

    private void Read(string path)
    {
        var dto = JsonSerializer.Deserialize<CatalogDto>(File.ReadAllText(path), JsonOptions) ?? new CatalogDto();
        foreach (var slot in dto.Maps ?? Array.Empty<SlotDto>())
        {
            if (string.IsNullOrWhiteSpace(slot.Id))
                continue;
            _maps.Add(new MapSlot
            {
                Id = slot.Id.Trim(),
                Name = string.IsNullOrWhiteSpace(slot.Name) ? "Map" : slot.Name.Trim(),
            });
        }

        CurrentId = dto.Current?.Trim() ?? "";
    }

    private void Write(string dataDirectory)
    {
        var dto = new CatalogDto
        {
            Current = CurrentId,
            Maps = _maps.Select(slot => new SlotDto { Id = slot.Id, Name = slot.Name }).ToArray(),
        };
        File.WriteAllText(CatalogPath(dataDirectory), JsonSerializer.Serialize(dto, JsonOptions));
    }

    private static string CatalogPath(string dataDirectory) => Path.Combine(dataDirectory, "maps.json");

    private static string SlotDirectory(string dataDirectory, string id) => Path.Combine(dataDirectory, "maps", id);

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static bool IsSafeId(string id) =>
        id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit);

    private static void CopyOver(string from, string to)
    {
        var directory = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.Copy(from, to, overwrite: true);
    }

    private sealed class CatalogDto
    {
        public string? Current { get; set; }
        public SlotDto[]? Maps { get; set; }
    }

    private sealed class SlotDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
    }
}
