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
        var zone = new SavedZone("homes", "Homes", ZoneDesign.Residential());
        ZoneStore.Write(Path.Combine(_root, "zones"), zone);
        var block = _session.CreateTemplate("Town", 256);
        block.AddRoad(new RoadLine(0, 128, 256, 128, EditorConstants.LaneThicknessMeters));
        _session.UseBlockZone(zone);
        block.AddZoneMark(64, 120, BuildingUse.Residential, 5, zone.Id);
        block.AddZoneMark(64, 136, BuildingUse.Office, 4, "office");
        TemplateMath.RecomputeAll(_session.Library);
        for (int i = 0; i < 3; i++)
            Assert.True(StampRules.TryPlaceIntoCity(city, _session.Library, block.Id, 256*i, 0, out _));
        city.Placements[2] = city.Placements[2] with { Source = new(123, 44, 71, 25, 30, 10, 6) };
        city.HydroPlants.Add(new(0, 0, 35));
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 0, 256, 0));
        ProjectStore.Save(_session, _root);
        _maps = MapCatalog.Open(_root);
    }

    [Fact]
    public void ManualSaveAndDiscard()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        var view = new EditorView(EditorTab.Map, 30, 70, .5f, 19);
        using (var play = new GameSaveSession(_root, _maps))
        {
            _session.CreateTemplate("Temporary", 256);
            _session.City.Year = 1995;
            play.MarkChanged();
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        _session.AdoptProject(ProjectStore.Load(_root).Session);
        Assert.DoesNotContain(_session.Library.All, t => t.Name == "Temporary");
        Assert.NotEqual(1995, _session.City.Year);
        using var saving = new GameSaveSession(_root, _maps);
        _session.CreateTemplate("Permanent", 256);
        _session.City.Year = 1995;
        saving.MarkChanged();
        saving.Save(_session, view);
        Assert.False(saving.Dirty);
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
        var loaded = ProjectStore.Load(_root);
        Assert.Equal(view, loaded.View);
        Assert.Equal(1995, loaded.Session.City.Year);
        Assert.Contains(loaded.Session.Library.All, t => t.Name == "Permanent");
        saving.Save(_session, view);
    }

    [Theory]
    [InlineData("city.json")]
    [InlineData("slot")]
    [InlineData("maps.json")]
    [InlineData("templates/another.json")]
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
    public void SourceCountsSurviveTemplateEditsAndSave()
    {
        var city = _session.City;
        var block = _session.Library.Find(city.Placements[2].TemplateId)!;
        block.ApplyStats(new(100, 1, 2, 0));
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
    public void RepeatedStampsStayUndevelopedAfterReload()
    {
        var city = new CityDocument(512,512);
        var library = new TemplateLibrary();
        var design = new BlockTemplate("mixed", "Mixed", 256, 256);
        library.Add(design);
        design.ApplyStats(new(500, 20, 12, 0));
        Assert.True(StampRules.TryPlaceIntoCity(city, library, design.Id, 0, 0, out _));
        Assert.True(StampRules.TryPlaceIntoCity(city, library, design.Id, 0, 0, out _));
        var loaded = ProjectStore.ParseCity(ProjectStore.CityJson(city), []);
        Assert.Null(Assert.Single(loaded.Placements).Source);
        var empty = loaded.SourceTotals();
        Assert.Equal(0, empty.Residents);
        Assert.Equal(0, empty.Homes);
        Assert.Equal(0, empty.Jobs);
        Assert.Equal(500, design.Stats.FloorAreaM2);
    }

    [Theory]
    [InlineData(StampBrushShape.Square)]
    [InlineData(StampBrushShape.Circle)]
    public void PaintingAnImportedDesignDoesNotCopyOrEraseItsCounts(StampBrushShape shape)
    {
        var city = _session.City;
        var imported = city.Placements[2];
        _session.SetMode(EditorMode.City);
        _session.SetBrush(shape, 3);
        _session.UseStamp(imported.TemplateId);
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

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
