using Godot;

namespace Megablock;

/// <summary>Saved road designs, shown to the right of the map. Choosing one arms the road tool.</summary>
public partial class RoadPalette : PanelContainer
{
    private EditorSession _session = null!;
    private readonly string _directory;
    private GridContainer _grid = null!;
    private Label _empty = null!;
    private int _generation;
    public Action? PicturesReady { get; set; }

    public RoadPalette(string dataDirectory)
    {
        _directory = Path.Combine(dataDirectory, "roads");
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
        box.AddChild(UiKit.Body("Roads"));
        box.AddChild(UiKit.Body("Choose a design, then draw it on the map.", muted: true));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _grid = new GridContainer { Columns = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_grid);
        box.AddChild(scroll);

        _empty = UiKit.Body("No saved roads yet. Design one in the Road editor.", muted: true);
        box.AddChild(_empty);
        Reload();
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
    }
}
