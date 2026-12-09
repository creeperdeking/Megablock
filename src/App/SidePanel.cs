using Godot;

namespace Megablock;

public partial class SidePanel : VBoxContainer
{
    private EditorSession _session = null!;
    private bool _syncing;
    private string? _pendingDelete;
    private ButtonGroup _toolGroup = null!;
    private Button _empty = null!;
    private Button _measure = null!;
    private Button _survey = null!;
    private Button _stamp = null!;
    private LineEdit _name = null!;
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
        _toolGroup = new ButtonGroup();

        AddChild(UiKit.Title("Megablock"));

        _stats = UiKit.Body("");
        AddChild(_stats);
        _lattice = UiKit.Body("", muted: true);
        AddChild(_lattice);
        AddChild(new HSeparator());

        _name = new LineEdit { PlaceholderText = "Block name" };
        _name.TextSubmitted += text => _session.RenameEditing(text);
        _name.FocusExited += () => _session.RenameEditing(_name.Text);
        AddChild(_name);

        var blockMeters = SimConstants.BlockCells * SimConstants.CellSizeMeters;
        var sizeRow = new HBoxContainer();
        sizeRow.AddThemeConstantOverride("separation", 6);
        sizeRow.AddChild(new Label { Text = "Block" });
        sizeRow.AddChild(new Label { Text = $"{SimConstants.BlockCells}×{SimConstants.BlockCells} · {blockMeters:0} m" });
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
        _survey = Tool("Surveyor", PaintTool.Survey);
        _survey.TooltipText = "Click a road, a surveyor line, a zone boundary, or a quadrant border, then another. A click on a road snaps to its centerline. A click within one cell of a surveyor line snaps onto that line. The line snaps straight or diagonal and can cross roads and surveyor lines on the way.";
        _empty = Tool("Erase", PaintTool.Empty);
        _empty.TooltipText = "Click a zone to clear it, or a surveyor line or a road to remove the stretch between the nearest intersections. The road around the block stays.";
        tools.AddChild(_measure);
        tools.AddChild(_survey);
        tools.AddChild(_empty);
        AddChild(tools);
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

    private void OnCreate()
    {
        _session.CreateTemplate(_name.Text, SimConstants.BlockCells);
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
        _measure.SetPressedNoSignal(_session.Tool == PaintTool.Measure);
        _survey.SetPressedNoSignal(_session.Tool == PaintTool.Survey);
        _empty.SetPressedNoSignal(_session.Tool == PaintTool.Empty);
        _stamp.SetPressedNoSignal(_session.Tool == PaintTool.Stamp);
        var blockMode = _session.Mode == EditorMode.Block;
        _survey.Disabled = !blockMode;
        _empty.Disabled = !blockMode;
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
            ? $"{_session.City.Width / SimConstants.BlockCells}×{_session.City.Height / SimConstants.BlockCells} blocks · {SimConstants.BlockCells * SimConstants.CellSizeMeters:0} m"
            : _session.Editing == null
                ? "No block"
                : $"{_session.Editing.Width}×{_session.Editing.Height} block · {_session.Editing.Width * SimConstants.CellSizeMeters:0} m";
        _stats.Text =
            $"{grid} · {SimConstants.CellSizeMeters:0} m cells\n" +
            $"Floor area  {stats.FloorAreaM2:N0} m²\n" +
            $"Population  {stats.PopulationCapacity:N1} · {Density(stats.PopulationCapacity)}\n" +
            $"Jobs  {stats.Jobs:N1} · {Density(stats.Jobs)}\n" +
            $"Office  {stats.OfficeJobs:N1} · {Density(stats.OfficeJobs)}\n" +
            $"Commercial  {stats.CommercialJobs:N1} · {Density(stats.CommercialJobs)}\n" +
            $"City services  {stats.ServicesJobs:N1} · {Density(stats.ServicesJobs)}\n" +
            $"Industry  {stats.IndustrialJobs:N1} · {Density(stats.IndustrialJobs)}\n" +
            $"Road capacity  {stats.RoadCapacityPerHour:N0} veh/h";

        var lattice = _session.City.Lattice;
        _lattice.Text = _session.Mode == EditorMode.City
            ? $"Traffic lattice {lattice.CornerWidth}×{lattice.CornerHeight} corners. Flows are idle."
            : $"{_session.City.Placements.Count} blocks placed in the city.";
        _status.Text = _session.Status;
    }

    /// <summary>Count per square kilometre of the block's land. City view uses the placed blocks.</summary>
    private string Density(double population)
    {
        var land = LandAreaM2();
        if (land <= 0)
            return "— /km²";
        return $"{population / land * 1_000_000d:N0} /km²";
    }

    private double LandAreaM2()
    {
        var cell = SimConstants.CellSizeMeters * SimConstants.CellSizeMeters;
        if (_session.Mode != EditorMode.City)
        {
            var editing = _session.Editing;
            return editing == null ? 0 : editing.Width * editing.Height * cell;
        }

        var area = 0.0;
        foreach (var placement in _session.City.Placements)
        {
            var template = _session.Library.Find(placement.TemplateId);
            if (template != null)
                area += template.Width * template.Height * cell;
        }

        return area;
    }
}
