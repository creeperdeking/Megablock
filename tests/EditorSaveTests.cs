using Xunit;

namespace Megablock.Tests;

public sealed class EditorSaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
    private readonly MapCatalog _maps;
    private readonly EditorSession _session;

    public EditorSaveTests()
    {
        var city = new CityDocument(1024, 512) { Year = 1980 };
        _session = new EditorSession(city);
        for (int i = 0; i < 3; i++)
            Assert.True(StampRules.TryPlaceIntoCity(city, 256*i, 0, out _));
        city.Placements[2] = city.Placements[2] with { Source = new(123, 44, 71, 25, 30, 10, 6) };
        city.HydroPlants.Add(new(0, 0, 35));
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 0, 256, 0));
        ProjectStore.Save(_session, _root);
        _maps = MapCatalog.Open(_root);
    }

    [Fact]
    public void Reading_a_saved_reference_never_activates_or_rewrites_it()
    {
        var original = _maps.Current;
        var path = Path.Combine(_root, "maps", original.Id, "city.json");
        var before = File.ReadAllText(path);
        var empty = _maps.CreateEmpty(_root, 1024, 512);
        var working = Path.Combine(_root, "city.json");
        var opened = File.ReadAllText(working);
        var reference = ProjectStore.ReadReference(_root, original);
        Assert.Equal(3, reference.City.Placements.Count);
        Assert.Equal(empty.Id, _maps.CurrentId);
        Assert.Equal(opened, File.ReadAllText(working));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void ManualSaveAndDiscard()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        var view = new EditorView(30, 70, .5f, MapLayers.FromMask(19).ToMask());
        using (var play = new GameSaveSession(_root, _maps))
        {
            _session.UseStamp();
            Assert.True(_session.TryStamp(768, 0));
            _session.City.Year = 1995;
            play.MarkChanged();
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        _session.AdoptCity(ProjectStore.ReadOpenCity(_root).City);
        Assert.Equal(3, _session.City.Placements.Count);
        Assert.False(_session.TryUndo());
        Assert.NotEqual(1995, _session.City.Year);
        using var saving = new GameSaveSession(_root, _maps);
        _session.UseStamp();
        Assert.True(_session.TryStamp(768, 0));
        _session.City.Year = 1995;
        saving.MarkChanged();
        saving.Save(_session, view);
        Assert.False(saving.Dirty);
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
        var loaded = ProjectStore.Load(_root);
        Assert.Equal(view, loaded.View);
        Assert.Equal(1995, loaded.Session.City.Year);
        Assert.Equal(4, loaded.Session.City.Placements.Count);
        saving.Save(_session, view);
    }

    [Theory]
    [InlineData("city.json")]
    [InlineData("slot")]
    [InlineData("maps.json")]
    [InlineData("view.json")]
    public void ManualSaveRejectsExternalEdits(string target)
    {
        using var play = new GameSaveSession(_root, _maps);
        var active = Path.Combine(_root, "city.json");
        var slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        var path = target == "slot" ? slot : Path.Combine(_root, target);
        File.AppendAllText(path, " ");
        var first = File.ReadAllText(active);
        var second = File.ReadAllText(slot);
        play.MarkChanged();
        Assert.Throws<IOException>(() => play.Save(_session, EditorView.Default));
        Assert.True(play.Dirty);
        Assert.True(File.Exists(path));
        Assert.Equal(first, File.ReadAllText(active));
        Assert.Equal(second, File.ReadAllText(slot));
    }

    [Fact]
    public void ManualSaveRecoversFromLockedSlot()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        using var play = new GameSaveSession(_root, _maps);
        _session.City.Year = 1995;
        play.MarkChanged();
        if (OperatingSystem.IsWindows())
        {
            using var locked = new FileStream(slot, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.ThrowsAny<IOException>(() => play.Save(_session, EditorView.Default));
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        play.Save(_session, EditorView.Default);
        Assert.NotEqual(original, File.ReadAllText(active));
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
    }

    [Fact]
    public void SourceCountsSurviveSave()
    {
        var city = _session.City;
        var totals = city.SourceTotals();
        Assert.Equal(123, totals.Residents);
        Assert.Equal(44, totals.Homes);
        Assert.Equal(71, totals.Jobs);
        Assert.Equal(25, city.Placements[2].Source!.Office);
        var json = ProjectStore.CityJson(city);
        var loaded = ProjectStore.ParseCity(json, []);
        Assert.Equal(city.Placements, loaded.Placements);
    }

    [Fact]
    public void RepaintingOneBlockDoesNotDirtyTheMap()
    {
        _session.UseStamp();
        using var saving = new GameSaveSession(_root, _maps);
        _session.Changed += notice =>
        {
            if (notice.Persist) saving.MarkChanged();
        };
        var block = _session.City.Placements[2];
        Assert.True(_session.TryStamp(block.X, block.Y));
        Assert.False(saving.Dirty);
        Assert.Equal(block, _session.City.Placements[2]);
        Assert.False(_session.TryUndo());
    }

    [Fact]
    public void RepeatedStampsStayUndevelopedAfterReload()
    {
        var city = new CityDocument(512,512);
        Assert.True(StampRules.TryPlaceIntoCity(city, 0, 0, out _));
        Assert.True(StampRules.TryPlaceIntoCity(city, 0, 0, out _));
        var loaded = ProjectStore.ParseCity(ProjectStore.CityJson(city), []);
        Assert.Null(Assert.Single(loaded.Placements).Source);
        var empty = loaded.SourceTotals();
        Assert.Equal(0, empty.Residents);
        Assert.Equal(0, empty.Homes);
        Assert.Equal(0, empty.Jobs);
    }

    [Theory]
    [InlineData(StampBrushShape.Square)]
    [InlineData(StampBrushShape.Circle)]
    public void PaintingAnImportedBlockDoesNotCopyOrEraseItsCounts(StampBrushShape shape)
    {
        var city = _session.City;
        var imported = city.Placements[2];
        _session.SetBrush(shape, 3);
        _session.UseStamp();
        Assert.True(_session.TryStamp(imported.X + 1, imported.Y + 1));
        Assert.True(city.Placements.Count > 3);
        Assert.Equal(imported, Assert.Single(city.Placements, p => p.Source != null));
        var totals = city.SourceTotals();
        Assert.Equal(123, totals.Residents);
        Assert.Equal(44, totals.Homes);
        Assert.Equal(71, totals.Jobs);
    }

    [Fact]
    public void AHomeCountDoesNotRequireResidents()
    {
        var p = _session.City.Placements[0] with { Source = new(0, 17, 0, 0, 0, 0, 0) };
        var city = new CityDocument(512, 512);
        city.Placements.Add(p);
        Assert.Equal(17, city.SourceTotals().Homes);
        Assert.Equal(0, city.SourceTotals().Residents);
    }

    [Fact]
    public void LegacyPlacementsUpgradeOnlyOnManualSave()
    {
        var active = Path.Combine(_root, "city.json");
        var slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(active))!;
        legacy["version"] = 3;
        var block = legacy["placements"]![2]!;
        block["templateId"] = "missing";
        block["symmetry"] = 3;
        var original = legacy.ToJsonString();
        File.WriteAllText(active, original);
        File.WriteAllText(slot, original);

        using var saving = new GameSaveSession(_root, _maps);
        var loaded = ProjectStore.Load(_root);
        Assert.Empty(loaded.Warnings);
        Assert.False(loaded.CreatedDefault);
        Assert.Equal(_session.City.Placements, loaded.Session.City.Placements);
        Assert.Equal(_session.City.HydroPlants, loaded.Session.City.HydroPlants);
        Assert.Equal(_session.City.Infrastructure.Links(), loaded.Session.City.Infrastructure.Links());
        Assert.Equal(original, File.ReadAllText(active));
        Assert.Equal(original, File.ReadAllText(slot));

        saving.Save(loaded.Session, loaded.View);
        var saved = File.ReadAllText(active);
        Assert.Equal(saved, File.ReadAllText(slot));
        Assert.Equal(4, System.Text.Json.Nodes.JsonNode.Parse(saved)!["version"]!.GetValue<int>());
        Assert.DoesNotContain("templateId", saved);
        Assert.DoesNotContain("symmetry", saved);
        Assert.Equal(_session.City.Placements, ProjectStore.ReadOpenCity(_root).City.Placements);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
