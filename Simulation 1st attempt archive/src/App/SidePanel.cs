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
    private LineEdit _name = null!;
    private VBoxContainer _cards = null!;
    private Label _stats = null!;
    private Label _lattice = null!;
    private Label _status = null!;
    private ConfirmationDialog _confirm = null!;

    public EditorSession Session
    {
        get => _session;
        set => _session = value;
    }

    public TemplateTextureCache Textures { get; set; } = null!;

    public bool CancelRename()
    {
        if (_cards == null)
            return false;
        foreach (var child in _cards.GetChildren())
        {
            if (child is SavedRoadCard card && card.CancelRename())
                return true;
        }

        return false;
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
        _cards = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cards.AddThemeConstantOverride("separation", 8);
        AddChild(_cards);

        _status = UiKit.Body("");
        _status.CustomMinimumSize = new Vector2(280, 36);
        AddChild(_status);

        _confirm = new ConfirmationDialog
        {
            Title = "Delete block",
            OkButtonText = "Delete",
            DialogText = "This block will be deleted forever (a long time).",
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

    private void AskDelete(string id)
    {
        var template = _session.Library.Find(id);
        if (template == null)
            return;
        _pendingDelete = id;
        _confirm.DialogText = $"{template.Name} will be deleted forever (a long time). This only works if nothing still stamps it.";
        _confirm.PopupCentered();
    }

    private void OnDeleteConfirmed()
    {
        if (_pendingDelete == null)
            return;
        _session.TryDelete(_pendingDelete, out _);
        _pendingDelete = null;
    }

    private void SyncChrome()
    {
        _syncing = true;
        _measure.SetPressedNoSignal(_session.Tool == PaintTool.Measure);
        _survey.SetPressedNoSignal(_session.Tool == PaintTool.Survey);
        _empty.SetPressedNoSignal(_session.Tool == PaintTool.Empty);
        var blockMode = _session.Mode == EditorMode.Block;
        _survey.Disabled = !blockMode;
        _empty.Disabled = !blockMode;
        _syncing = false;
    }

    private void RebuildList()
    {
        var templates = _session.Library.All.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (CardsMatch(templates))
        {
            RefreshCards(templates);
            return;
        }

        foreach (var child in _cards.GetChildren())
            child.Free();
        foreach (var template in templates)
            _cards.AddChild(MakeCard(template));
    }

    private bool CardsMatch(BlockTemplate[] templates)
    {
        var index = 0;
        foreach (var child in _cards.GetChildren())
        {
            if (child is not SavedRoadCard card || index >= templates.Length || card.RoadId != templates[index].Id)
                return false;
            index++;
        }

        return index == templates.Length;
    }

    private void RefreshCards(BlockTemplate[] templates)
    {
        var index = 0;
        foreach (var child in _cards.GetChildren())
        {
            if (child is not SavedRoadCard card)
                continue;
            var template = templates[index++];
            card.SetCaption(template.Name);
            card.SetSelected(template.Id == _session.Editing?.Id);
            ShowTexture(card, template);
        }
    }

    private SavedRoadCard MakeCard(BlockTemplate template)
    {
        var card = new SavedRoadCard(template.Id, template.Name, "");
        ShowTexture(card, template);
        card.EnableBin();
        card.SetSelected(template.Id == _session.Editing?.Id);
        var id = template.Id;
        card.Activated += doubleClick =>
        {
            if (doubleClick)
            {
                card.BeginRename();
                return;
            }

            _session.TryEdit(id, out _);
        };
        card.RenameCommitted += name => _session.RenameTemplate(id, name);
        card.BinPressed += () => AskDelete(id);
        return card;
    }

    private void ShowTexture(SavedRoadCard card, BlockTemplate template)
    {
        if (Textures == null)
            return;
        var side = Math.Max(template.Width, template.Height);
        var pixels = Math.Clamp(136 / side, 1, 8);
        card.SetTexture(Textures.Get(template, _session.Library, pixels));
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
            (_session.Mode!=EditorMode.City && stats.Dwellings is double homes
                ? $"Dwellings  {homes:N1} · {Density(homes)}\n"
                : $"Population  {stats.PopulationCapacity:N1} · {Density(stats.PopulationCapacity)}\n") +
            $"Jobs  {stats.Jobs:N1} · {Density(stats.Jobs)}\n" +
            $"Office  {stats.OfficeJobs:N1} · {Density(stats.OfficeJobs)}\n" +
            $"Commercial  {stats.CommercialJobs:N1} · {Density(stats.CommercialJobs)}\n" +
            $"City services  {stats.ServicesJobs:N1} · {Density(stats.ServicesJobs)}\n" +
            $"Industry  {stats.IndustrialJobs:N1} · {Density(stats.IndustrialJobs)}\n" +
            $"Road capacity  {stats.RoadCapacityPerHour:N0} veh/h\n" +
            $"Parking  {stats.Parking.Total:N0} spaces {(_session.Mode==EditorMode.City ? "built" : "at full build")}\n" +
            $"{stats.Parking.Street:N0} curbside  ·  {stats.Parking.Homes:N0} homes\n" +
            $"{stats.Parking.Jobs.Total:N0} from jobs  ·  {stats.Parking.CommercialFloor:N0} from retail floor";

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
