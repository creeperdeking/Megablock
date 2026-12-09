using Godot;

namespace Megablock;

/// <summary>Saved roads and zones, shown to the right of the block. Choosing one arms that tool.</summary>
public partial class RoadPalette : PanelContainer
{
    private EditorSession _session = null!;
    private readonly string _directory;
    private readonly string _zoneDirectory;
    private GridContainer _grid = null!;
    private GridContainer _zones = null!;
    private Label _empty = null!;
    private Label _zonesEmpty = null!;
    private int _generation;
    private int _zoneGeneration;
    public Action? PicturesReady { get; set; }

    public RoadPalette(string dataDirectory)
    {
        _directory = Path.Combine(dataDirectory, "roads");
        _zoneDirectory = Path.Combine(dataDirectory, "zones");
    }

    public void Bind(EditorSession session)
    {
        _session = session;
        _session.Changed += _ => SyncSelection();
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(280, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());

        var box = new VBoxContainer();
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);

        var roads = new VBoxContainer();
        roads.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        roads.SizeFlagsVertical = SizeFlags.ExpandFill;
        roads.AddThemeConstantOverride("separation", 8);
        box.AddChild(roads);
        roads.AddChild(UiKit.Body("Roads"));
        roads.AddChild(UiKit.Body("Choose a design, then draw it on the map.", muted: true));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _grid = new GridContainer { Columns = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_grid);
        roads.AddChild(scroll);

        _empty = UiKit.Body("No saved roads yet. Design one in the Road editor.", muted: true);
        roads.AddChild(_empty);

        box.AddChild(new HSeparator());

        var zones = new VBoxContainer();
        zones.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        zones.SizeFlagsVertical = SizeFlags.ExpandFill;
        zones.AddThemeConstantOverride("separation", 8);
        box.AddChild(zones);
        zones.AddChild(UiKit.Body("Zones"));
        zones.AddChild(UiKit.Body("Choose a saved zone, then draw it on the block.", muted: true));

        var zoneScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _zones = new GridContainer { Columns = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _zones.AddThemeConstantOverride("v_separation", 8);
        zoneScroll.AddChild(_zones);
        zones.AddChild(zoneScroll);

        _zonesEmpty = UiKit.Body("No saved zones yet. Design one in the Zone editor.", muted: true);
        zones.AddChild(_zonesEmpty);
        Reload();
        ReloadZones();
    }

    public async void Reload()
    {
        if (_grid == null)
            return;
        var generation = ++_generation;
        var roads = RoadStore.ReadAll(_directory).OrderBy(road => road.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var road in roads)
        {
            if (generation != _generation)
                return;
            var section = new RoadCrossSection();
            section.Replace(road.Divider, road.Lanes.ToArray());
            await RoadPictures.Write(this, _directory, road.Id, section);
        }

        if (generation != _generation || !IsInstanceValid(this))
            return;
        foreach (var child in _grid.GetChildren())
            child.Free();
        _empty.Visible = roads.Length == 0;
        foreach (var road in roads)
        {
            var card = new SavedRoadCard(road.Id, road.Name, RoadStore.PreviewPath(_directory, road.Id));
            var chosen = road;
            card.Activated += _ => _session.UseRoad(chosen);
            _grid.AddChild(card);
        }

        SyncSelection();
        PicturesReady?.Invoke();
    }

    public void ReloadZones()
    {
        if (_zones == null)
            return;
        var generation = ++_zoneGeneration;
        var zones = ZoneStore.ReadAll(_zoneDirectory).OrderBy(zone => zone.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (generation != _zoneGeneration || !IsInstanceValid(this))
            return;
        foreach (var child in _zones.GetChildren())
            child.Free();
        _zonesEmpty.Visible = zones.Length == 0;
        foreach (var zone in zones)
        {
            var card = new SavedRoadCard(zone.Id, zone.Name, ZoneStore.PreviewPath(_zoneDirectory, zone.Id));
            var chosen = zone;
            card.Activated += _ => _session.UseBlockZone(chosen);
            _zones.AddChild(card);
        }

        SyncSelection();
    }

    private void SyncSelection()
    {
        if (_grid == null || _session == null)
            return;
        var armed = _session.Tool == PaintTool.Road ? _session.PlacingRoadId : null;
        foreach (var child in _grid.GetChildren())
        {
            if (child is SavedRoadCard card)
                card.SetSelected(card.RoadId == armed);
        }

        if (_zones == null)
            return;
        var zoneId = _session.Tool == PaintTool.Building ? _session.PlacingBlockZoneId : null;
        foreach (var child in _zones.GetChildren())
        {
            if (child is SavedRoadCard card)
                card.SetSelected(card.RoadId == zoneId);
        }
    }
}
