using System.Security.Cryptography;

namespace Megablock;

/// <summary>Unsaved turns and restored designs live only in this session's scratch directory.
/// The active city, named slot and shared templates are published together on Save.</summary>
internal sealed class GameSaveSession : IDisposable
{
    private readonly string _root, _slot, _scratch;
    private readonly MapCatalog _maps;
    private Dictionary<string,string> _opened;
    internal TurnHistory History { get; }
    internal bool Dirty { get; private set; }

    internal GameSaveSession(string root, MapCatalog maps)
    {
        _root = root;
        _maps = maps;
        _slot = Path.Combine("maps", maps.CurrentId);
        _opened = Snapshot();
        _scratch = Directory.CreateTempSubdirectory("megablock-session-").FullName;
        History = new TurnHistory(_scratch, maps.CurrentId, root);
    }

    internal void MarkChanged() => Dirty = true;

    internal IEnumerable<SavedRoad> Roads() => RoadStore.ReadAll(Path.Combine(_root, "roads"))
        .Concat(RoadStore.ReadAll(Path.Combine(_scratch, "roads")));

    internal SavedZone[] Zones() => ZoneStore.ReadAll(Path.Combine(_root, "zones"))
        .Concat(ZoneStore.ReadAll(Path.Combine(_scratch, "zones"))).ToArray();

    private static string Digest(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private Dictionary<string,string> Snapshot()
    {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in new[] { "maps.json", "city.json", Path.Combine(_slot, "city.json"),
            "view.json", Path.Combine(_slot, "view.json") })
        {
            string path = Path.Combine(_root, relative);
            if (File.Exists(path)) result.Add(relative, Digest(path));
        }
        var folder = Path.Combine(_root, "templates");
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
                result.Add(Path.GetRelativePath(_root, file), Digest(file));
        return result;
    }

    internal void CheckUnchanged()
    {
        var now = Snapshot();
        if (now.Count != _opened.Count || now.Any(p => _opened.GetValueOrDefault(p.Key) != p.Value))
            throw new IOException("The map or block library changed on disk. No changes were written. " +
                "Close without saving and reopen the game to load the newer files.");
    }

    // Rename and deletion of a different map only change the catalogue.
    internal void CatalogChanged() => _opened["maps.json"] = Digest(Path.Combine(_root, "maps.json"));

    internal void Save(EditorSession session, EditorView view)
    {
        CheckUnchanged();
        var output = Path.Combine(_scratch, "publish");
        ProjectStore.Save(session, output);
        ProjectStore.SaveView(output, view);
        _maps.Store(output);

        // Only publish completed archives. A rewind can also produce a recovery
        // city and new road/zone IDs. ProjectStore.Save already stages all blocks.
        var files = Directory.EnumerateFiles(output, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(output, f), f => f, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { "roads", "zones", Path.Combine(_slot, "turns") })
        {
            string source = Path.Combine(_scratch, folder);
            if (!Directory.Exists(source)) continue;
            foreach (var path in Directory.EnumerateFiles(source))
                if (path.EndsWith(".zip") || path.EndsWith(".json"))
                    files.Add(Path.GetRelativePath(_scratch, path), path);
        }
        CheckUnchanged();
        Publish(files);
        _opened = Snapshot();
        Dirty = false;
        // The archive reader now falls back to the saved chain. Keeping the
        // overlay would republish old archives and shadow later road edits.
        ClearScratch();
    }

    // Copy to a sibling first so a locked target or failed copy never truncates
    // the old save. Keep rollback copies until both city files are in place.
    private void Publish(Dictionary<string,string> files)
    {
        var replaced = new Stack<(string Target, string? Backup)>();
        var suffix = "." + Guid.NewGuid().ToString("N");
        try
        {
            // Install history and designs before the city that references them.
            var removed = _opened.Keys.Where(p => Path.GetDirectoryName(p) == "templates" && !files.ContainsKey(p));
            var ordered = files.Keys.OrderBy(p => p == "city.json" || p == Path.Combine(_slot, "city.json"));
            foreach (var relative in ordered.Concat(removed))
            {
                string target = Path.Combine(_root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string backup = target + suffix + ".bak";
                if (!files.TryGetValue(relative, out var source))
                {
                    File.Move(target, backup);
                    replaced.Push((target, backup));
                    continue;
                }
                bool exists = File.Exists(target);
                if (exists && _opened.GetValueOrDefault(relative) == Digest(source)) continue;
                string temp = target + suffix + ".tmp";
                try
                {
                    File.Copy(source, temp);
                    if (exists) File.Replace(temp, target, backup);
                    else File.Move(temp, target);
                    replaced.Push((target, exists ? backup : null));
                }
                finally { File.Delete(temp); }
            }
        }
        catch
        {
            foreach (var (target, backup) in replaced)
                if (backup == null) File.Delete(target);
                else File.Move(backup, target, overwrite: true);
            throw;
        }
        foreach (var (_, backup) in replaced)
        {
            if (backup == null) continue;
            // A locked backup does not turn a completed save into a failed one.
            try { File.Delete(backup); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public void Dispose() => ClearScratch();

    private void ClearScratch()
    {
        try { Directory.Delete(_scratch, recursive: true); }
        catch (IOException) { /* A cancelled worker may still be closing its temporary archive. */ }
        catch (UnauthorizedAccessException) { }
    }
}
