using System.Text.Json;

namespace Megablock;

public static partial class ProjectStore
{
    private sealed record Designs(TemplateDto[] Blocks, Dictionary<string, ZoneDesign> Zones,
        Dictionary<string,SavedRoad>? Roads=null);

    // Dependencies precede their parents. Only designs actually used by this
    // map belong to its history. The live library is shared between maps.
    internal static string CaptureDesigns(CityDocument city, TemplateLibrary library)
    {
        var seen = new HashSet<string>();
        var blocks = new List<TemplateDto>();
        var zones = new Dictionary<string, ZoneDesign>();
        var roads = new Dictionary<string,SavedRoad>();
        void Visit(string id)
        {
            if (!seen.Add(id)) return;
            var block = library.Find(id) ?? throw new InvalidDataException("A placed block design is missing.");
            foreach (var child in block.Children) Visit(child.TemplateId);
            foreach (var line in block.Roads)
                if (line.DesignId is { } roadId && library.RoadDesigns.TryGetValue(roadId,out var road))
                    roads[roadId]=road;
            foreach (var z in block.Zones)
                if (z.ZoneId is { } key && library.ZoneDesigns.TryGetValue(key, out var zone))
                    zones[key] = zone;
            blocks.Add(ToDto(block));
        }
        foreach (var p in city.Placements) Visit(p.TemplateId);
        return JsonSerializer.Serialize(new Designs(blocks.ToArray(), zones,roads), Compact);
    }

    internal static void RestoreDesigns(CityDocument city, TemplateLibrary library, string json, string root)
    {
        var saved = JsonSerializer.Deserialize<Designs>(json, Compact)
            ?? throw new InvalidDataException("Missing historical block designs.");
        var staged = new TemplateLibrary();
        staged.UpdateRoads(library.RoadDesigns.Values);
        var restoredRoads=new Dictionary<string,SavedRoad>();
        if (saved.Roads!=null)
            foreach (var (id,road) in saved.Roads)
            {
                if (library.RoadDesigns.TryGetValue(id,out var live) && live.Lanes.SequenceEqual(road.Lanes)
                    && live.Divider==road.Divider && live.SpeedIndex==road.SpeedIndex) continue;
                var copy=new SavedRoad(Guid.NewGuid().ToString("N"),$"Restored {city.Year} · {road.Name}",
                    road.SpeedIndex,road.Divider,road.Lanes);
                restoredRoads[id]=copy;
                staged.RoadDesigns.Add(copy.Id,copy);
            }
        var zones = new List<SavedZone>();
        var blocks = new List<BlockTemplate>();
        var zoneIds = new Dictionary<string, string>();
        var blockIds = new Dictionary<string, string>();
        foreach (var pair in saved.Zones)
        {
            string key = pair.Key;
            if (!library.ZoneDesigns.TryGetValue(key, out var existing) || existing != pair.Value)
            {
                key = Guid.NewGuid().ToString("N");
                zones.Add(new SavedZone(key, $"Restored {city.Year} · {pair.Value.Use}", pair.Value));
            }
            staged.ZoneDesigns.Add(key, pair.Value);
            zoneIds.Add(pair.Key, key);
        }

        foreach (var dto in saved.Blocks)
        {
            foreach (var edge in dto.Network?.Edges ?? [])
                if (edge.Type is { } id && restoredRoads.TryGetValue(id,out var road))
                    edge.Type=road.Id;
            foreach (var child in dto.Children ?? [])
                child.TemplateId = blockIds[child.TemplateId];
            foreach (var zone in dto.Zones ?? [])
                if (zone.ZoneId is { } id && zoneIds.TryGetValue(id, out string? restored))
                    zone.ZoneId = restored;

            string original = dto.Id;
            var current = library.Find(original);
            if (current != null && JsonSerializer.Serialize(ToDto(current), Compact) == JsonSerializer.Serialize(dto, Compact))
                staged.Add(current);
            else
            {
                dto.Id = Guid.NewGuid().ToString("N");
                dto.Name = $"{dto.Name} ({city.Year})";
                var copy = FromDto(dto);
                TemplateMath.Recompute(copy, staged);
                staged.Add(copy);
                blocks.Add(copy);
            }
            blockIds.Add(original, dto.Id);
        }

        for (int i = 0; i < city.Placements.Count; i++)
        {
            var p = city.Placements[i];
            city.Placements[i] = p with { TemplateId = blockIds[p.TemplateId] };
        }
        var originalStock = city.Placements.ToArray();
        var warnings = new List<string>();
        DropInvalidCityPlacements(city, staged, warnings);
        if (warnings.Count > 0 || !originalStock.SequenceEqual(city.Placements))
            throw new InvalidDataException("Restoring these designs would change historical stock.");

        // Write new IDs only. Never replace the player's shared templates.
        foreach (var road in restoredRoads.Values) RoadStore.Write(Path.Combine(root,"roads"),road);
        foreach (var zone in zones) ZoneStore.Write(Path.Combine(root, "zones"), zone);
        foreach (var block in blocks)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "templates"));
            File.WriteAllText(Path.Combine(folder.FullName, block.Id + ".json"),
                JsonSerializer.Serialize(ToDto(block), JsonOptions));
        }
        foreach (var zone in zones) library.ZoneDesigns.Add(zone.Id, zone.Design);
        foreach (var road in restoredRoads.Values) library.RoadDesigns.Add(road.Id,road);
        foreach (var block in blocks) library.Add(block);
    }
}
