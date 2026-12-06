using Godot;

namespace Megablock;

public partial class SidePanel : VBoxContainer
{
    private EditorSession _session = null!;
    private bool _syncing;
    private string? _pendingDelete;
    private ButtonGroup _modeGroup = null!;
    private ButtonGroup _toolGroup = null!;
    private Button _blockMode = null!;
    private Button _cityMode = null!;
    private Button _empty = null!;
    private Button _measure = null!;
    private Button _building = null!;
    private Button _survey = null!;
    private Button _stamp = null!;
    private LineEdit _name = null!;
    private OptionButton _size = null!;
    private SpinBox _floors = null!;
    private OptionButton _use = null!;
    private ItemList _list = null!;
    private Label _stats = null!;
    private Label _lattice = null!;
    private Label _status = null!;
    private ConfirmationDialog _confirm = null!;

    public EditorSession Session
    {
        get => _session;
        set => _session = value;
    }

    public override void _Ready()
    {
        if (_session == null)
            throw new InvalidOperationException("SidePanel is missing its session.");

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 6);
        Build();
        Apply(new SessionNotice(true, false, false, true));
    }

    public void Apply(SessionNotice notice)
    {
        if (_stats == null)
            return;

        if (notice.RefreshChrome)
            SyncChrome();
        if (notice.RefreshLibrary)
            RebuildList();
        UpdateLabels();
    }

    private void Build()
    {
        _modeGroup = new ButtonGroup();
        _toolGroup = new ButtonGroup();

        AddChild(UiKit.Title("Megablock"));
        var intro = UiKit.Body("Draw in any wedge. The edit is mirrored to the other seven. A two-lane road rings the block and stays. A new road starts anywhere on a road and snaps to its centerline. The other end snaps the same way when the click is on a road, then follows the nearer straight or diagonal line. It stops at a wedge border or the block edge. A surveyor line can cross roads and other surveyor lines, and ends on a road, a surveyor line, a zone boundary, or a quadrant border. Zone fills one region bounded by roads, surveyor lines, and the zoning limit.", muted: true);
        intro.CustomMinimumSize = new Vector2(280, 0);
        AddChild(intro);

        var modes = new HBoxContainer();
        modes.AddThemeConstantOverride("separation", 6);
        _blockMode = UiKit.MakeButton("Block", toggle: true, group: _modeGroup);
        _cityMode = UiKit.MakeButton("City", toggle: true, group: _modeGroup);
        _blockMode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _cityMode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _blockMode.Toggled += pressed => OnMode(EditorMode.Block, pressed);
        _cityMode.Toggled += pressed => OnMode(EditorMode.City, pressed);
        modes.AddChild(_blockMode);
        modes.AddChild(_cityMode);
        AddChild(modes);

        _stats = UiKit.Body("");
        AddChild(_stats);
        _lattice = UiKit.Body("", muted: true);
        AddChild(_lattice);
        var note = UiKit.Body("Population and jobs are floor area over a fixed area per person. Traffic is not solved yet.", muted: true);
        note.CustomMinimumSize = new Vector2(280, 0);
        AddChild(note);
        AddChild(new HSeparator());

        _name = new LineEdit { PlaceholderText = "Block name" };
        _name.TextSubmitted += text => _session.RenameEditing(text);
        _name.FocusExited += () => _session.RenameEditing(_name.Text);
        AddChild(_name);

        var sizeRow = new HBoxContainer();
        sizeRow.AddThemeConstantOverride("separation", 6);
        sizeRow.AddChild(new Label { Text = "Block size" });
        _size = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        for (var size = SimConstants.MinTemplateSize; size <= SimConstants.MaxTemplateSize; size *= 2)
        {
            _size.AddItem($"{size}×{size}", size);
            if (size == SimConstants.DefaultTemplateSize)
                _size.Select(_size.ItemCount - 1);
        }
        sizeRow.AddChild(_size);
        AddChild(sizeRow);
        var create = UiKit.MakeButton("New block");
        create.Pressed += OnCreate;
        AddChild(create);
        AddChild(new HSeparator());

        AddChild(UiKit.Body("Brush"));
        var tools = new GridContainer { Columns = 2 };
        tools.AddThemeConstantOverride("h_separation", 6);
        tools.AddThemeConstantOverride("v_separation", 6);
        _measure = Tool("Measure", PaintTool.Measure);
        _measure.TooltipText = "Click two cell corners. The line snaps straight or diagonal and shows its length.";
        _building = Tool("Zone", PaintTool.Building);
        _building.TooltipText = "Click a region bounded by roads, surveyor lines, and the zoning limit. The fill can be a ring with a hole.";
        _survey = Tool("Surveyor", PaintTool.Survey);
        _survey.TooltipText = "Click a road, a surveyor line, a zone boundary, or a quadrant border, then another. A click on a road snaps to its centerline. A click within one cell of a surveyor line snaps onto that line. The line snaps straight or diagonal and can cross roads and surveyor lines on the way.";
        _empty = Tool("Erase", PaintTool.Empty);
        _empty.TooltipText = "Click a zone to clear it, or a surveyor line or a road to remove the stretch between the nearest intersections. The road around the block stays.";
        tools.AddChild(_measure);
        tools.AddChild(_building);
        tools.AddChild(_survey);
        tools.AddChild(_empty);
        AddChild(tools);

        var buildingRow = new HBoxContainer();
        buildingRow.AddThemeConstantOverride("separation", 6);
        _floors = Spin(1, SimConstants.MaxBuildingFloors, 5);
        _floors.Prefix = "Floors ";
        _floors.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _floors.TooltipText = "Floors counted for a filled zone.";
        _floors.ValueChanged += value => _session.BuildingFloors = (byte)Math.Clamp((int)value, 1, SimConstants.MaxBuildingFloors);
        _use = new OptionButton();
        _use.AddItem("Residential", (int)BuildingUse.Residential);
        _use.AddItem("Offices", (int)BuildingUse.Office);
        _use.AddItem("Factories", (int)BuildingUse.Industrial);
        _use.AddItem("Commercial", (int)BuildingUse.Commercial);
        _use.AddItem("City services", (int)BuildingUse.Services);
        _use.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _use.ItemSelected += index => _session.BuildingUse = (BuildingUse)_use.GetItemId((int)index);
        buildingRow.AddChild(_floors);
        buildingRow.AddChild(_use);
        AddChild(buildingRow);
        AddChild(new HSeparator());

        AddChild(UiKit.Body("Library"));
        var libraryButtons = new HBoxContainer();
        libraryButtons.AddThemeConstantOverride("separation", 6);
        var edit = UiKit.MakeButton("Edit");
        var stamp = UiKit.MakeButton("Stamp", toggle: true, group: _toolGroup);
        var delete = UiKit.MakeButton("Delete");
        edit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        stamp.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        delete.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        edit.Pressed += () => EditAt(_list.GetSelectedItems().Length == 0 ? -1 : _list.GetSelectedItems()[0]);
        stamp.Toggled += OnStampToggled;
        delete.Pressed += OnDeletePressed;
        _stamp = stamp;
        libraryButtons.AddChild(edit);
        libraryButtons.AddChild(stamp);
        libraryButtons.AddChild(delete);
        AddChild(libraryButtons);

        _list = new ItemList();
        _list.CustomMinimumSize = new Vector2(0, 96);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _list.ItemActivated += index => EditAt((int)index);
        AddChild(_list);

        _status = UiKit.Body("");
        _status.CustomMinimumSize = new Vector2(280, 36);
        AddChild(_status);

        _confirm = new ConfirmationDialog
        {
            Title = "Delete block",
            OkButtonText = "Delete",
        };
        _confirm.Confirmed += OnDeleteConfirmed;
        AddChild(_confirm);
    }

    private Button Tool(string text, PaintTool tool)
    {
        var button = UiKit.MakeButton(text, toggle: true, group: _toolGroup);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            _session.SetTool(tool);
        };
        return button;
    }

    private static SpinBox Spin(int min, int max, int value)
    {
        return new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Step = 1,
            Value = value,
            Rounded = true,
            AllowGreater = false,
            AllowLesser = false,
        };
    }

    private void OnMode(EditorMode mode, bool pressed)
    {
        if (_syncing || !pressed)
            return;
        _session.SetMode(mode);
    }

    private void OnCreate()
    {
        _session.CreateTemplate(_name.Text, _size.GetSelectedId());
    }

    private void OnStampToggled(bool pressed)
    {
        if (_syncing || !pressed)
            return;
        var id = SelectedId();
        if (id == null)
        {
            _session.SetStatus("Select a block to stamp.");
            _syncing = true;
            _stamp.SetPressedNoSignal(false);
            _syncing = false;
            return;
        }

        _session.UseStamp(id);
    }

    private void OnDeletePressed()
    {
        var id = SelectedId();
        if (id == null)
        {
            _session.SetStatus("Select a block to delete.");
            return;
        }

        var template = _session.Library.Find(id);
        _pendingDelete = id;
        _confirm.DialogText = $"Delete \"{template?.Name}\"? This only works if nothing still stamps it.";
        _confirm.PopupCentered();
    }

    private void OnDeleteConfirmed()
    {
        if (_pendingDelete == null)
            return;
        _session.TryDelete(_pendingDelete, out _);
        _pendingDelete = null;
    }

    private void EditAt(int index)
    {
        if (index < 0 || index >= _list.ItemCount)
            return;
        var id = _list.GetItemMetadata(index).AsString();
        _session.TryEdit(id, out _);
    }

    private string? SelectedId()
    {
        var selected = _list.GetSelectedItems();
        if (selected.Length == 0)
            return _session.Editing?.Id;
        return _list.GetItemMetadata(selected[0]).AsString();
    }

    private void SyncChrome()
    {
        _syncing = true;
        _blockMode.SetPressedNoSignal(_session.Mode == EditorMode.Block);
        _cityMode.SetPressedNoSignal(_session.Mode == EditorMode.City);
        _measure.SetPressedNoSignal(_session.Tool == PaintTool.Measure);
        _building.SetPressedNoSignal(_session.Tool == PaintTool.Building);
        _survey.SetPressedNoSignal(_session.Tool == PaintTool.Survey);
        _empty.SetPressedNoSignal(_session.Tool == PaintTool.Empty);
        _stamp.SetPressedNoSignal(_session.Tool == PaintTool.Stamp);
        var blockMode = _session.Mode == EditorMode.Block;
        _building.Disabled = !blockMode;
        _survey.Disabled = !blockMode;
        _empty.Disabled = !blockMode;
        _floors.Editable = blockMode;
        _use.Disabled = !blockMode;
        var stamp = _session.StampTemplateId == null ? null : _session.Library.Find(_session.StampTemplateId);
        _stamp.Text = stamp == null ? "Stamp" : stamp.Name;
        _syncing = false;
    }

    private void RebuildList()
    {
        _list.Clear();
        var select = -1;
        var index = 0;
        foreach (var template in _session.Library.All.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            _list.AddItem($"{template.Name}   {template.Width}×{template.Height}");
            _list.SetItemMetadata(index, template.Id);
            if (template.Id == _session.Editing?.Id)
                select = index;
            index++;
        }

        if (select >= 0)
            _list.Select(select);
    }

    private void UpdateLabels()
    {
        if (!_name.HasFocus() && _session.Editing != null && _name.Text != _session.Editing.Name)
            _name.Text = _session.Editing.Name;

        var stats = _session.Mode == EditorMode.City
            ? _session.City.SumPlacements(_session.Library)
            : _session.Editing?.Stats ?? TemplateStats.Zero;
        var grid = _session.Mode == EditorMode.City
            ? $"{_session.City.Width}×{_session.City.Height} city"
            : _session.Editing == null ? "No block" : $"{_session.Editing.Width}×{_session.Editing.Height} block";
        _stats.Text =
            $"{grid} · {SimConstants.CellSizeMeters:0} m cells\n" +
            $"Floor area  {stats.FloorAreaM2:N0} m²\n" +
            $"Population  {stats.PopulationCapacity:N1}\n" +
            $"Jobs  {stats.Jobs:N1}\n" +
            $"Road capacity  {stats.RoadCapacityPerHour:N0} veh/h";

        var lattice = _session.City.Lattice;
        _lattice.Text = _session.Mode == EditorMode.City
            ? $"Traffic lattice {lattice.CornerWidth}×{lattice.CornerHeight} corners. Flows are idle."
            : $"{_session.City.Placements.Count} blocks placed in the city.";
        _status.Text = _session.Status;
    }
}
