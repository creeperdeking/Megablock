using System.Text.Json.Nodes;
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
        block.AddRoad(new RoadLine(0, 128, 256, 128, SimConstants.LaneThicknessMeters));
        _session.UseBlockZone(zone);
        block.AddZoneMark(64, 120, BuildingUse.Residential, 5, zone.Id, zone.Design.PeoplePerSquareMeter);
        block.AddZoneMark(64, 136, BuildingUse.Office, 4, "office", 0, .01f);
        TemplateMath.RecomputeAll(_session.Library);
        for (int i = 0; i < 3; i++)
            Assert.True(StampRules.TryPlaceIntoCity(city, _session.Library, block.Id, 256*i, 0, out _));
        _session.SetStock(city.Placements[0].Stock!.Id, .7, .8, .2, 1);
        _session.SetStock(city.Placements[1].Stock!.Id, 0, 0, .9, 1);
        _session.SetStock(city.Placements[2].Stock!.Id, 0, 0, 0, 0);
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
            _session.City.Traffic.BoulevardSpeedKmh = 41;
            play.MarkChanged();
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        _session.AdoptProject(ProjectStore.Load(_root).Session);
        Assert.DoesNotContain(_session.Library.All, t => t.Name == "Temporary");
        Assert.NotEqual(41, _session.City.Traffic.BoulevardSpeedKmh);
        using var saving = new GameSaveSession(_root, _maps);
        _session.CreateTemplate("Permanent", 256);
        _session.City.Traffic.BoulevardSpeedKmh = 41;
        saving.MarkChanged();
        saving.Save(_session, view);
        Assert.False(saving.Dirty);
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
        var loaded = ProjectStore.Load(_root);
        Assert.Equal(view, loaded.View);
        Assert.Equal(41, loaded.Session.City.Traffic.BoulevardSpeedKmh);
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
        _session.City.Traffic.BoulevardSpeedKmh = 41;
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
    public void EditorKeepsHistoricalReportsWithoutRecalculatingThem()
    {
        var city = _session.City;
        var before = JsonNode.Parse(ProjectStore.CityJson(city))!;
        before["lastTurn"] = JsonNode.Parse("""{"year":1980,"rounds":[{"filled":25.5}],"parameters":{"version":"1.9.0"}}""");
        before["expectations"] = JsonNode.Parse("""{"network":"legacy","shopping":[0.5,2.25]}""");
        before["previousTurn"] = JsonNode.Parse("""{"year":1978,"digest":"legacy-archive"}""");
        before["placements"]![0]!["stock"]!["last"] = JsonNode.Parse("""{"year":1980,"employed":25.5,"census":{"income":125}}""");
        var warnings = new List<string>();
        var loaded = ProjectStore.ParseCity(before.ToJsonString(), warnings);
        Assert.Empty(warnings);
        loaded.Reconcile(_session.Library);
        var after = JsonNode.Parse(ProjectStore.CityJson(loaded))!;
        foreach (var key in new[] { "lastTurn", "expectations", "previousTurn" })
            Assert.True(JsonNode.DeepEquals(before[key], after[key]), key);
        Assert.True(JsonNode.DeepEquals(before["placements"]![0]!["stock"]!["last"],
            after["placements"]![0]!["stock"]!["last"]));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
