using Godot;

namespace Megablock;

public partial class InfrastructurePanel : PanelContainer
{
    private const float IconSize = 58f;

    private EditorSession _session = null!;
    private bool _syncing;
    private ToolButton _select = null!;
    private MapCatalog _maps = null!;
    private ToolButton _gateway = null!, _restore = null!;
    private HBoxContainer _railOptions = null!, _gatewayOptions = null!;
    private VBoxContainer _restoreOptions = null!;
    private readonly Label _reference = new() { ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    public event Action<MapSlot>? LoadReference;
    private ToolButton _railway = null!;
    private ToolButton _highway = null!;
    private ToolButton _streets = null!;
    private HBoxContainer _streetOptions = null!;
    private Button _drawStreet = null!;
    private Button _blockEdges = null!;
    private Button _lanes = null!;
    public event Action? ChooseLanes;
    private ToolButton _water = null!;
    private ToolButton _power = null!;
    private ToolButton _deleteArea = null!;
    private ToolButton _measure = null!;
    private PanelContainer _waterMenu = null!;
    private PanelContainer _powerMenu = null!;
    private Button _waterLine = null!;
    private Button _damChoice = null!;
    private Button _powerLine = null!;
    private Button _hydroPlant = null!;

    public void Bind(EditorSession session, MapCatalog maps)
    {
        _maps = maps;
        _session = session;
        _session.Changed += _ => SyncSelection();
    }

    public override void _Ready()
    {
        if (_session == null)
            throw new InvalidOperationException("InfrastructurePanel is missing its session.");

        MouseFilter = MouseFilterEnum.Stop;
        var panel = UiKit.PanelStyle();
        panel.ContentMarginLeft = 8;
        panel.ContentMarginRight = 8;
        panel.ContentMarginTop = 8;
        panel.ContentMarginBottom = 8;
        AddThemeStyleboxOverride("panel", panel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var stack = new VBoxContainer();
        AddChild(stack);
        _streetOptions = StreetOptions();
        stack.AddChild(_streetOptions);
        stack.AddChild(_railOptions = RailOptions());
        stack.AddChild(_gatewayOptions = GatewayOptions());
        stack.AddChild(_restoreOptions = RestoreOptions());
        stack.AddChild(row);

        var group = new ButtonGroup();
        var selectHint = FeatureFlags.ShowWaterAndPowerTools
            ? "Drag to pan the map. Click a dam to see its length, maximum height, the water it holds, and the river flow through it."
            : "Drag to pan the map. Click a road or railway to inspect it.";
        _select = Tool("Select", selectHint, ToolGlyph.Select, group);
        _select.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            CloseMenus();
            _session.UseSelect();
        };
        _streets = Tool("Streets", "Draw surface roads or change the lanes on a block edge.", ToolGlyph.Streets, group);
        _streets.Toggled += pressed =>
        {
            if (_syncing || !pressed) return;
            CloseMenus();
            _session.UseInfrastructure(InfrastructureKind.SurfaceRoad);
        };
        _railway = KindTool("Railway", InfrastructureKind.Railway, ToolGlyph.Railway, group);
        _railway.TooltipText = "Draw rail. Double-click to finish. Shift-click a section to apply the selected mode and capacity.";
        _gateway = Tool("Gateway", "Click to place or update a trade gateway. Right-click to remove.", ToolGlyph.Gateway, group);
        _restore = Tool("Restore", "Click opposite corners to restore selected layers. Right-click to cancel.", ToolGlyph.Restore, group);
        _gateway.Pressed += () => { CloseMenus(); _session.SetTool(PaintTool.Gateway); };
        _restore.Pressed += () => { CloseMenus(); _session.SetTool(PaintTool.RestoreArea); };
        _highway = KindTool("Highway", InfrastructureKind.Highway, ToolGlyph.Highway, group);
        _highway.TooltipText = "Draw at 110 km/h. Exits are automatic. Shift-click a section to change lanes. Click a junction to configure connectors.";
        _water = Tool("Water", "Choose an aqueduct or a dam.", ToolGlyph.Water, null);
        _water.Pressed += OnWaterPressed;
        _power = Tool("Power", "Choose a power line or a hydro plant.", ToolGlyph.Power, null);
        _power.Pressed += OnPowerPressed;
        _deleteArea = Tool("Delete", "Double-click a line to remove it up to the next bend or junction. Double-click a hydro plant, a dam, or a dam's lake to remove it. Or click two opposite points. Double-click the first point to cancel it. Only the part of a line inside the rectangle is removed. A line that only runs along the edge is kept.", ToolGlyph.Delete, group);
        _deleteArea.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            CloseMenus();
            _session.UseAreaDelete();
        };
        _measure = Tool("Measure", "Click two points on the half-block grid to measure distance.", ToolGlyph.Measure, group);
        _measure.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            CloseMenus();
            _session.UseMeasure();
        };
        row.AddChild(_select);
        row.AddChild(_streets);
        row.AddChild(_railway);
        row.AddChild(_highway);
        _lanes = UiKit.MakeButton("");
        _lanes.CustomMinimumSize = new Vector2(68, IconSize);
        _lanes.TooltipText = "Choose lanes for the next highway section. Shift-click an existing highway with the Highway tool to edit it.";
        _lanes.Pressed += () =>
        {
            CloseMenus();
            if (_session.Tool != PaintTool.Infrastructure || _session.PlacingInfrastructure != InfrastructureKind.Highway)
                _session.UseInfrastructure(InfrastructureKind.Highway);
            ChooseLanes?.Invoke();
        };
        row.AddChild(_lanes);
        _water.Visible = _power.Visible = FeatureFlags.ShowWaterAndPowerTools;
        row.AddChild(_water);
        row.AddChild(_power);
        row.AddChild(_gateway);
        row.AddChild(_deleteArea);
        row.AddChild(_restore);
        row.AddChild(_measure);
        _waterMenu = BuildWaterMenu();
        _powerMenu = BuildPowerMenu();
        GetParent().AddChild(_waterMenu);
        GetParent().AddChild(_powerMenu);
        SetNotifyTransform(true);
        Resized += () =>
        {
            if (_waterMenu.Visible)
                PlaceMenu(_waterMenu, _water);
            if (_powerMenu.Visible)
                PlaceMenu(_powerMenu, _power);
        };
        SyncSelection();
    }

    private static void Choices(HBoxContainer bar, string[] labels, int selected, Action<int> choose,
        string tooltip, bool railModes = false)
    {
        var group = new ButtonGroup();
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var button = UiKit.MakeButton(labels[i], true, group);
            button.ClipText = false;
            button.FocusMode = FocusModeEnum.None;
            button.AddThemeFontSizeOverride("font_size", 14);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.TooltipText = tooltip;
            if (railModes)
            {
                var mode = (RailMode)i;
                var symbol = InfrastructureStyle.Rail(mode);
                button.TooltipText = $"{symbol.Label} · {tooltip}";
                button.Draw += () => DrawRailSymbol(button, new Rect2(6, button.Size.Y - 11, button.Size.X - 12, 10), mode);
                button.CustomMinimumSize = new Vector2(0, 46);
                button.Text += "\n";
            }
            button.ButtonPressed = i == selected;
            button.Pressed += () => choose(index);
            bar.AddChild(button);
        }
    }

    private static void DrawRailSymbol(CanvasItem item, Rect2 area, RailMode mode)
    {
        var symbol = InfrastructureStyle.Rail(mode);
        var mid = area.GetCenter();
        var left = new Vector2(area.Position.X, mid.Y);
        var right = new Vector2(area.End.X, mid.Y);
        item.DrawLine(left, right, symbol.Color, symbol.Width, true);
        if (mode == RailMode.FreightRail)
            for (float x = left.X + 4.5f; x < right.X; x += 9)
                item.DrawLine(new Vector2(x, mid.Y - 4), new Vector2(x, mid.Y + 4), symbol.Color, 1.4f, true);
        void Mark(float r, Color color)
        {
            if (symbol.Shape == 1) item.DrawRect(new Rect2(mid - Vector2.One * r, Vector2.One * (2 * r)), color);
            else item.DrawCircle(mid, r, color, true, -1, true);
        }
        Mark(symbol.Radius + 1, InfrastructureStyle.Outline);
        Mark(symbol.Radius, symbol.Color);
    }

    private HBoxContainer RailOptions()
    {
        var row = new HBoxContainer();
        Choices(row, Enum.GetValues<RailMode>().Select(m => InfrastructureStyle.Rail(m).Label).ToArray(), (int)_session.DrawingRail.Mode,
            i =>
            {
                _session.DrawingRail = _session.DrawingRail with { Mode = (RailMode)i };
                _railway.Mode = (RailMode)i;
                _railway.QueueRedraw();
            },
            "Shift-click an existing rail section to update it.", railModes: true);
        row.AddChild(new VSeparator());
        Choices(row, ["1×", "2×", "3×", "4×"], _session.DrawingRail.LineCount - 1,
            i => _session.DrawingRail = _session.DrawingRail with { LineCount = i + 1 },
            "Parallel lines / trunk service frequency");
        return row;
    }

    private HBoxContainer GatewayOptions()
    {
        var row = new HBoxContainer();
        Choices(row, ["Seaport", "Airport", "Border Portal", "Rail Depot"], (int)_session.DrawingGateway,
            i => _session.DrawingGateway = (CityGatewayKind)i, "Click the map to place or update a gateway.");
        row.GetChild<Button>((int)CityGatewayKind.RailDepot).TooltipText =
            "Snaps to commuter or freight rail within 3 blocks. Collects farm goods within 12 km to support agricultural towns and intermodal freight yards.";
        row.AddChild(new VSeparator());
        double[] weights = [0.5, 1, 2, 3];
        Choices(row, ["0.5×", "1×", "2×", "3×"], Array.IndexOf(weights, _session.GatewayCapacity),
            i => _session.GatewayCapacity = weights[i], "Relative trade capacity");
        return row;
    }

    private VBoxContainer RestoreOptions()
    {
        var box = new VBoxContainer();
        var layers = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        foreach (var scope in Enum.GetValues<RestoreScope>())
        {
            if (scope is RestoreScope.None or RestoreScope.All) continue;
            var toggle = new CheckBox { Text = scope.ToString(), ButtonPressed = _session.Scope.HasFlag(scope) };
            toggle.AddThemeFontSizeOverride("font_size", 14);
            toggle.Toggled += on => _session.Scope = on ? _session.Scope | scope : _session.Scope & ~scope;
            layers.AddChild(toggle);
        }
        box.AddChild(layers);
        var source = new HBoxContainer();
        var pin = UiKit.MakeButton("Use current as reference");
        pin.ClipText = false;
        pin.AddThemeFontSizeOverride("font_size", 14);
        pin.Pressed += () => _session.SetReference(new ReferenceCity("Pinned · " + _maps.Current.Name, _session.City));
        source.AddChild(pin);
        var load = new MenuButton { Text = "Load saved ref ▾" };
        load.AddThemeFontSizeOverride("font_size", 14);
        var popup = load.GetPopup();
        load.AboutToPopup += () =>
        {
            popup.Clear();
            foreach (var map in _maps.Maps) popup.AddItem(map.Name);
        };
        popup.IndexPressed += i => LoadReference?.Invoke(_maps.Maps[(int)i]);
        source.AddChild(load);
        _reference.CustomMinimumSize = new Vector2(188, 0);
        _reference.AddThemeFontSizeOverride("font_size", 14);
        _reference.AddThemeColorOverride("font_color", new Color("79f6ff"));
        source.AddChild(_reference);
        box.AddChild(source);
        return box;
    }

    private HBoxContainer StreetOptions()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var group = new ButtonGroup();
        var modes = new ButtonGroup();
        _blockEdges = UiKit.MakeButton("Block edges",true,modes);
        _drawStreet = UiKit.MakeButton("Draw road",true,modes);
        _blockEdges.TooltipText="Click an edge to set its lanes. Right-click to restore the default.";
        _drawStreet.TooltipText="Draw across or along blocks on the half-block grid. Double-click to finish. Shift-click a road to set its lanes.";
        _blockEdges.Pressed += () => _session.SetTool(PaintTool.Perimeter);
        _drawStreet.Pressed += () => _session.UseInfrastructure(InfrastructureKind.SurfaceRoad);
        _drawStreet.CustomMinimumSize = _blockEdges.CustomMinimumSize = new Vector2(122,32);
        var tools = new VBoxContainer();
        tools.AddChild(_drawStreet);
        tools.AddChild(_blockEdges);
        row.AddChild(tools);
        foreach (int lanes in new[] { 1, 2, 3, 4 })
        {
            string name = lanes switch { 1 => "Local", 2 => "Boulevard", 3 => "Major", _ => "Trunk" };
            string count = PerimeterRoad.LaneCount(lanes);
            var option = UiKit.MakeButton($"{name}\n{count}", true, group);
            option.CustomMinimumSize = new Vector2(0, 52);
            option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            option.FocusMode = FocusModeEnum.None;
            option.AddThemeFontSizeOverride("font_size", 15);
            option.ButtonPressed = _session.DrawingStreetLanes == lanes;
            option.Pressed += () => _session.DrawingStreetLanes = lanes;
            row.AddChild(option);
        }
        return row;
    }

    private void OnWaterPressed()
    {
        if (_syncing || !FeatureFlags.ShowWaterAndPowerTools)
            return;
        ClosePowerMenu();
        if (WaterToolActive())
            _waterMenu.Visible = true;
        else
            _waterMenu.Visible = !_waterMenu.Visible;
        if (_waterMenu.Visible)
            PlaceMenu(_waterMenu, _water);
        SyncRiverWidth();
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var water = tracing && (_session.PlacingInfrastructure == InfrastructureKind.Aqueduct || _session.PlacingInfrastructure == InfrastructureKind.Dam);
        _syncing = true;
        _water.SetPressedNoSignal(water || _waterMenu.Visible);
        _water.QueueRedraw();
        _syncing = false;
    }

    private void OnPowerPressed()
    {
        if (_syncing || !FeatureFlags.ShowWaterAndPowerTools)
            return;
        CloseWaterMenu();
        if (PowerToolActive())
            _powerMenu.Visible = true;
        else
            _powerMenu.Visible = !_powerMenu.Visible;
        if (_powerMenu.Visible)
            PlaceMenu(_powerMenu, _power);
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var power = tracing && (_session.PlacingInfrastructure == InfrastructureKind.PowerGrid || _session.PlacingInfrastructure == InfrastructureKind.Conduit);
        _syncing = true;
        _power.SetPressedNoSignal(power || _powerMenu.Visible);
        _power.QueueRedraw();
        _syncing = false;
    }

    private PanelContainer BuildWaterMenu()
    {
        var menu = MenuShell();
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        _waterLine = MenuChoice("Aqueduct", ToolGlyph.Water, InfrastructureKind.Aqueduct, "Trace an aqueduct. It can start and end on a dam.", UseWater);
        _damChoice = MenuChoice("Dam", ToolGlyph.Dam, InfrastructureKind.Dam, "Click a point on the terrain. A lake with no river through the dam is drawn checkered, unless an aqueduct from a higher dam reaches this dam or its lake and an aqueduct carries the water out to a river below the dam.", UseWater);
        box.AddChild(_waterLine);
        box.AddChild(_damChoice);
        menu.AddChild(box);
        return menu;
    }

    private PanelContainer BuildPowerMenu()
    {
        var menu = MenuShell();
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        _powerLine = MenuChoice("Power line", ToolGlyph.Power, InfrastructureKind.PowerGrid, "Trace a power line on the half-block grid.", UsePower);
        _hydroPlant = MenuChoice("Hydro plant", ToolGlyph.Hydro, InfrastructureKind.Conduit, "Place a half-block plant on a block a river runs through. Click it to run a conduit. Click a conduit to extend it from the nearest end. Select the plant to set its power.", UsePower);
        box.AddChild(_powerLine);
        box.AddChild(_hydroPlant);
        menu.AddChild(box);
        return menu;
    }

    private static PanelContainer MenuShell()
    {
        var menu = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = 7,
        };
        var panel = UiKit.PanelStyle();
        panel.ContentMarginLeft = 6;
        panel.ContentMarginRight = 6;
        panel.ContentMarginTop = 6;
        panel.ContentMarginBottom = 6;
        menu.AddThemeStyleboxOverride("panel", panel);
        return menu;
    }

    private void UseWater(InfrastructureKind kind) => _session.UseInfrastructure(kind);

    private void UsePower(InfrastructureKind kind) => _session.UseInfrastructure(kind);

    private Button MenuChoice(string caption, ToolGlyph glyph, InfrastructureKind kind, string tooltip, Action<InfrastructureKind> chosen)
    {
        var button = ToolButton.CreateChoice(caption, glyph);
        button.TooltipText = tooltip;
        var normal = Flat(UiKit.Button, UiKit.PanelEdge);
        var hover = Flat(UiKit.ButtonHover, UiKit.PanelEdge);
        var pressed = Flat(UiKit.ButtonPressed, UiKit.Accent);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.Pressed += () =>
        {
            if (_syncing)
                return;
            chosen(kind);
        };
        button.Toggled += _ => button.QueueRedraw();
        return button;
    }

    private bool WaterToolActive() =>
        _session.Tool == PaintTool.Infrastructure
        && (_session.PlacingInfrastructure == InfrastructureKind.Aqueduct || _session.PlacingInfrastructure == InfrastructureKind.Dam);

    private bool PowerToolActive() =>
        _session.Tool == PaintTool.Infrastructure
        && (_session.PlacingInfrastructure == InfrastructureKind.PowerGrid || _session.PlacingInfrastructure == InfrastructureKind.Conduit);

    private void CloseMenus()
    {
        CloseWaterMenu();
        ClosePowerMenu();
    }

    private void CloseWaterMenu()
    {
        if (_waterMenu != null)
            _waterMenu.Visible = false;
    }

    private void ClosePowerMenu()
    {
        if (_powerMenu != null)
            _powerMenu.Visible = false;
    }

    private static void PlaceMenu(PanelContainer menu, Control anchor)
    {
        var bounds = anchor.GetGlobalRect();
        var size = menu.GetCombinedMinimumSize();
        var host = menu.GetParent<Control>().GetGlobalRect();
        menu.Size = size;
        menu.GlobalPosition = new Vector2(
            Mathf.Clamp(bounds.GetCenter().X - size.X * 0.5f, host.Position.X, Mathf.Max(host.Position.X, host.End.X - size.X)),
            Mathf.Max(host.Position.Y, bounds.Position.Y - size.Y - 8f));
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventMouseButton button || !button.Pressed || button.ButtonIndex != MouseButton.Left)
            return;
        var at = GetGlobalMousePosition();
        var changed = Dismiss(_waterMenu, _water, WaterToolActive(), at);
        changed |= Dismiss(_powerMenu, _power, PowerToolActive(), at);
        if (changed)
            SyncSelection();
    }

    private static bool Dismiss(PanelContainer? menu, Control anchor, bool keepOpen, Vector2 at)
    {
        if (menu == null || !menu.Visible || keepOpen)
            return false;
        if (menu.GetGlobalRect().HasPoint(at) || anchor.GetGlobalRect().HasPoint(at))
            return false;
        menu.Visible = false;
        return true;
    }

    private ToolButton KindTool(string caption, InfrastructureKind kind, ToolGlyph glyph, ButtonGroup group)
    {
        var button = Tool(caption, CityPlan.Label(kind), glyph, group);
        button.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            CloseMenus();
            _session.UseInfrastructure(kind);
        };
        return button;
    }

    private static ToolButton Tool(string caption, string tooltip, ToolGlyph glyph, ButtonGroup? group)
    {
        var button = new ToolButton
        {
            Caption = caption,
            Glyph = glyph,
            TooltipText = tooltip,
            ToggleMode = true,
            ButtonGroup = group,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(IconSize, IconSize),
        };
        var normal = Flat(UiKit.Button, UiKit.PanelEdge);
        var hover = Flat(UiKit.ButtonHover, UiKit.PanelEdge);
        var pressed = Flat(UiKit.ButtonPressed, UiKit.Accent);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.Toggled += _ => button.QueueRedraw();
        return button;
    }

    private static StyleBoxFlat Flat(Color background, Color border)
    {
        var style = new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        return style;
    }

    private void SyncSelection()
    {
        if (_select == null || _railway == null || _highway == null || _water == null || _power == null || _session == null)
            return;
        _syncing = true;
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var waterLine = tracing && _session.PlacingInfrastructure == InfrastructureKind.Aqueduct;
        var dam = tracing && _session.PlacingInfrastructure == InfrastructureKind.Dam;
        var powerLine = tracing && _session.PlacingInfrastructure == InfrastructureKind.PowerGrid;
        var hydro = tracing && _session.PlacingInfrastructure == InfrastructureKind.Conduit;
        if (!waterLine && !dam && _waterMenu != null)
            _waterMenu.Visible = false;
        if (!powerLine && !hydro && _powerMenu != null)
            _powerMenu.Visible = false;
        _select.SetPressedNoSignal(_session.Tool == PaintTool.Select);
        _railway.Mode = _session.DrawingRail.Mode;
        _railway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Railway);
        _railOptions.Visible = tracing && _session.PlacingInfrastructure == InfrastructureKind.Railway;
        _gatewayOptions.Visible = _session.Tool == PaintTool.Gateway;
        _restoreOptions.Visible = _session.Tool == PaintTool.RestoreArea;
        _reference.Text = _reference.TooltipText = $"Ref: {_session.Reference?.Name ?? "None"}";
        _gateway.SetPressedNoSignal(_gatewayOptions.Visible);
        _restore.SetPressedNoSignal(_restoreOptions.Visible);
        _highway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Highway);
        _lanes.Text = $"Lanes\n{_session.DrawingLanes.Forward} / {_session.DrawingLanes.Reverse}";
        var drawing = tracing && _session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad;
        _streetOptions.Visible = _session.Tool == PaintTool.Perimeter || drawing;
        _blockEdges.SetPressedNoSignal(_session.Tool == PaintTool.Perimeter);
        _drawStreet.SetPressedNoSignal(drawing);
        if (_streetOptions.Visible)
        {
            for (int lanes = 1; lanes <= 4; lanes++)
            {
                var option = _streetOptions.GetChild<Button>(lanes);
                var color = drawing && lanes >= 2 ? InfrastructureStyle.Boulevard : InfrastructureStyle.Local;
                option.AddThemeColorOverride("font_color", color);
                option.AddThemeColorOverride("font_pressed_color", color);
                option.TooltipText = $"{(drawing && lanes >= 2 ? "Boulevard" : "Local street")} · {PerimeterRoad.LaneCount(lanes)} each way.";
            }
        }
        _streets.SetPressedNoSignal(_streetOptions.Visible);
        _water.SetPressedNoSignal(waterLine || dam || (_waterMenu != null && _waterMenu.Visible));
        _power.SetPressedNoSignal(powerLine || hydro || (_powerMenu != null && _powerMenu.Visible));
        _deleteArea.SetPressedNoSignal(_session.Tool == PaintTool.AreaDelete);
        _measure.SetPressedNoSignal(_session.Tool == PaintTool.Measure);
        if (_waterLine != null)
        {
            _waterLine.SetPressedNoSignal(waterLine);
            _damChoice.SetPressedNoSignal(dam);
            _waterLine.QueueRedraw();
            _damChoice.QueueRedraw();
        }
        if (_powerLine != null)
        {
            _powerLine.SetPressedNoSignal(powerLine);
            _hydroPlant.SetPressedNoSignal(hydro);
            _powerLine.QueueRedraw();
            _hydroPlant.QueueRedraw();
        }
        _syncing = false;
        SyncRiverWidth();
        foreach (var button in new[] { _select, _streets, _railway, _highway, _water, _power, _gateway, _deleteArea, _restore, _measure })
            button.QueueRedraw();
    }

    private void SyncRiverWidth()
    {
        if (_session == null)
            return;
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var water = tracing && _session.PlacingInfrastructure is InfrastructureKind.Aqueduct or InfrastructureKind.Dam;
        var menu = _waterMenu != null && _waterMenu.Visible;
        _session.SetWidenRivers(water || menu);
    }

    private enum ToolGlyph
    {
        Select,
        Streets,
        Railway,
        Highway,
        Water,
        Power,
        Dam,
        Hydro,
        Delete,
        Gateway,
        Restore,
        Measure,
    }

    private partial class ToolButton : Button
    {
        public string Caption { get; set; } = "";
        public ToolGlyph Glyph { get; set; }
        public RailMode Mode { get; set; } = RailMode.Subway;

        public static Button CreateChoice(string caption, ToolGlyph glyph) =>
            new ChoiceButton
            {
                Caption = caption,
                Glyph = glyph,
                ToggleMode = true,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(176, 42),
            };

        private partial class ChoiceButton : ToolButton
        {
            public override void _Draw()
            {
                var icon = new Rect2(8, (Size.Y - 28f) * 0.5f, 28, 28);
                switch (Glyph)
                {
                    case ToolGlyph.Water:
                        DrawWater(icon);
                        break;
                    case ToolGlyph.Dam:
                        DrawDam(icon);
                        break;
                    case ToolGlyph.Hydro:
                        DrawHydro(icon);
                        break;
                    default:
                        DrawPower(icon);
                        break;
                }
                var color = ButtonPressed ? UiKit.Accent : UiKit.Text;
                DrawString(ThemeDB.FallbackFont, new Vector2(44, Size.Y * 0.5f + 5), Caption, HorizontalAlignment.Left, Size.X - 52, 15, color);
            }
        }

        public override void _Draw()
        {
            var area = new Rect2(6, 5, Size.X - 12, Size.Y - 20);
            var ink = ButtonPressed ? UiKit.Accent : new Color(0.93f, 0.94f, 0.95f);
            switch (Glyph)
            {
                case ToolGlyph.Select:
                    DrawSelect(area, ink);
                    break;
                case ToolGlyph.Streets:
                    foreach (float t in new[] { .27f, .73f })
                    {
                        DrawLine(At(area,t,.08f), At(area,t,.92f), InfrastructureStyle.Local, InfrastructureStyle.LocalWidth, true);
                        DrawLine(At(area,.1f,t), At(area,.9f,t), InfrastructureStyle.Casing, 4.4f, true);
                        DrawLine(At(area,.1f,t), At(area,.9f,t), InfrastructureStyle.Boulevard, InfrastructureStyle.BoulevardWidth, true);
                    }
                    break;
                case ToolGlyph.Railway:
                    DrawRailway(area);
                    break;
                case ToolGlyph.Highway:
                    DrawHighway(area);
                    break;
                case ToolGlyph.Water:
                    DrawWater(area);
                    break;
                case ToolGlyph.Power:
                    DrawPower(area);
                    break;
                case ToolGlyph.Dam:
                    DrawDam(area);
                    break;
                case ToolGlyph.Hydro:
                    DrawHydro(area);
                    break;
                case ToolGlyph.Gateway:
                    DrawCircle(At(area,.5f,.38f), 10, ink, false, 3, true);
                    DrawCircle(At(area,.5f,.38f), 3, ink);
                    DrawLine(At(area,.5f,.65f), At(area,.5f,.95f), ink, 3, true);
                    break;
                case ToolGlyph.Restore:
                    var cyan = new Color("79f6ff");
                    DrawRect(new Rect2(At(area,.13f,.10f), area.Size * new Vector2(.74f,.80f)), cyan, false, 2);
                    DrawLine(At(area,.30f,.50f), At(area,.70f,.50f), cyan, 3);
                    DrawLine(At(area,.50f,.26f), At(area,.50f,.74f), cyan, 3);
                    break;
                case ToolGlyph.Delete:
                    DrawDelete(area);
                    break;
                default:
                    DrawMeasure(area, ink);
                    break;
            }

            var font = ThemeDB.FallbackFont;
            const int fontSize = 11;
            var color = ButtonPressed ? UiKit.Accent : UiKit.Muted;
            DrawString(font, new Vector2(0, Size.Y - 3), Caption, HorizontalAlignment.Center, Size.X, fontSize, color);
        }

        private void DrawSelect(Rect2 area, Color ink)
        {
            var tip = At(area, 0.18f, 0.16f);
            var tail = At(area, 0.62f, 0.78f);
            DrawLine(tip, tail, ink, 2.2f, true);
            DrawLine(tip, At(area, 0.18f, 0.52f), ink, 2.2f, true);
            DrawLine(tip, At(area, 0.54f, 0.16f), ink, 2.2f, true);
        }

        private void DrawRailway(Rect2 area)
        {
            DrawRailSymbol(this, area, Mode);
        }

        private void DrawHighway(Rect2 area)
        {
            var a = At(area, .08f, .5f);
            var b = At(area, .92f, .5f);
            DrawLine(a, b, InfrastructureStyle.Highway, InfrastructureStyle.HighwayWidth(HighwayLanes.Standard), true);
            DrawLine(a, b, InfrastructureStyle.Casing, 1.2f, true);
        }

        private void DrawWater(Rect2 area)
        {
            var water = new Color(0.25f, 0.62f, 0.78f);
            DrawLine(At(area, 0.06f, 0.42f), At(area, 0.94f, 0.42f), water, 2f, true);
            DrawPolyline(new[]
            {
                At(area, 0.08f, 0.66f),
                At(area, 0.28f, 0.52f),
                At(area, 0.48f, 0.66f),
                At(area, 0.68f, 0.52f),
                At(area, 0.88f, 0.66f),
            }, water, 2f, true);
        }

        private void DrawPower(Rect2 area)
        {
            var bolt = new Color(0.95f, 0.84f, 0.22f);
            DrawPolyline(new[]
            {
                At(area, 0.58f, 0.08f),
                At(area, 0.28f, 0.48f),
                At(area, 0.48f, 0.48f),
                At(area, 0.36f, 0.92f),
                At(area, 0.74f, 0.4f),
                At(area, 0.52f, 0.4f),
                At(area, 0.58f, 0.08f),
            }, bolt, 2f, true);
        }

        private void DrawDam(Rect2 area)
        {
            var wall = new Color(0.78f, 0.64f, 0.42f);
            var water = new Color(0.25f, 0.62f, 0.78f, 0.95f);
            DrawColoredPolygon(new[]
            {
                At(area, 0.08f, 0.34f),
                At(area, 0.4f, 0.34f),
                At(area, 0.4f, 0.78f),
                At(area, 0.08f, 0.62f),
            }, water);
            DrawColoredPolygon(new[]
            {
                At(area, 0.36f, 0.16f),
                At(area, 0.58f, 0.16f),
                At(area, 0.78f, 0.86f),
                At(area, 0.28f, 0.86f),
            }, wall);
        }

        private void DrawHydro(Rect2 area)
        {
            var plant = new Color(0.78f, 0.64f, 0.42f);
            var water = new Color(0.35f, 0.78f, 0.95f);
            DrawRect(new Rect2(At(area, 0.1f, 0.34f), At(area, 0.42f, 0.78f) - At(area, 0.1f, 0.34f)), plant, true);
            DrawCircle(At(area, 0.66f, 0.42f), area.Size.Y * 0.16f, water);
            DrawLine(At(area, 0.66f, 0.58f), At(area, 0.66f, 0.86f), water, 2.4f, true);
            DrawLine(At(area, 0.5f, 0.86f), At(area, 0.86f, 0.86f), water, 2.4f, true);
        }

        private void DrawDelete(Rect2 area)
        {
            var mark = new Color(0.86f, 0.32f, 0.28f);
            DrawLine(At(area, 0.16f, 0.22f), At(area, 0.4f, 0.22f), mark, 2f, true);
            DrawLine(At(area, 0.16f, 0.22f), At(area, 0.16f, 0.46f), mark, 2f, true);
            DrawLine(At(area, 0.6f, 0.22f), At(area, 0.84f, 0.22f), mark, 2f, true);
            DrawLine(At(area, 0.84f, 0.22f), At(area, 0.84f, 0.46f), mark, 2f, true);
            DrawLine(At(area, 0.16f, 0.78f), At(area, 0.4f, 0.78f), mark, 2f, true);
            DrawLine(At(area, 0.16f, 0.54f), At(area, 0.16f, 0.78f), mark, 2f, true);
            DrawLine(At(area, 0.6f, 0.78f), At(area, 0.84f, 0.78f), mark, 2f, true);
            DrawLine(At(area, 0.84f, 0.54f), At(area, 0.84f, 0.78f), mark, 2f, true);
        }

        private void DrawMeasure(Rect2 area, Color ink)
        {
            DrawLine(At(area, 0.16f, 0.78f), At(area, 0.84f, 0.22f), ink, 2f, true);
            DrawLine(At(area, 0.16f, 0.56f), At(area, 0.16f, 0.92f), ink, 2f, true);
            DrawLine(At(area, 0.84f, 0.08f), At(area, 0.84f, 0.44f), ink, 2f, true);
        }

        private static Vector2 At(Rect2 area, float x, float y) =>
            area.Position + new Vector2(area.Size.X * x, area.Size.Y * y);
    }
}

public partial class MapLayersPanel : PanelContainer
{
    private WorldCanvas _canvas = null!;
    private MapLayers _layers = MapLayers.All;
    private readonly List<(CheckBox Box, MapLayer Layer)> _boxes = new();

    public event Action? Changed;

    public void Bind(WorldCanvas canvas, MapLayers layers)
    {
        _canvas = canvas;
        _layers = layers;
    }

    public override void _Ready()
    {
        if (_canvas == null)
            throw new InvalidOperationException("MapLayersPanel is missing its canvas.");

        MouseFilter = MouseFilterEnum.Stop;
        var panel = UiKit.PanelStyle();
        panel.ContentMarginLeft = 10;
        panel.ContentMarginRight = 12;
        panel.ContentMarginTop = 8;
        panel.ContentMarginBottom = 8;
        AddThemeStyleboxOverride("panel", panel);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        AddChild(box);
        var header = UiKit.MakeButton("Layers ▾");
        header.ClipText = false;
        header.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(header);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 0);
        box.AddChild(body);
        header.Pressed += () =>
        {
            body.Visible = !body.Visible;
            header.Text = body.Visible ? "Layers ▾" : "Layers ▸";
        };
        var presets = new HBoxContainer();
        body.AddChild(presets);
        void Preset(string name, MapLayers preset)
        {
            var button = UiKit.MakeButton(name);
            button.AddThemeFontSizeOverride("font_size", 12);
            button.ClipText = false;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.Pressed += () => Apply(preset);
            presets.AddChild(button);
        }
        Preset("All", MapLayers.All);
        Preset("Minimal", MapLayers.Minimal);

        foreach (var layer in Enum.GetValues<MapLayer>().OrderBy(l => l == MapLayer.Farmland ? (int)MapLayer.Rivers : (int)l))
        {
            if (layer is MapLayer.Altitude or MapLayer.Highways)
            {
                var group = new Label { Text = layer == MapLayer.Altitude ? "Map" : "Transport" };
                group.AddThemeFontSizeOverride("font_size", 14);
                group.AddThemeColorOverride("font_color", UiKit.Muted);
                body.AddChild(group);
            }
            var toggle = new CheckBox
            {
                Text = layer switch
                {
                    MapLayer.Reference => "Reference ghost",
                    MapLayer.Arterials => "Boulevards & streets",
                    _ => layer.ToString()
                },
                ButtonPressed = _layers[layer], FocusMode = FocusModeEnum.None,
                TooltipText = layer switch
                {
                    MapLayer.Altitude => "Colour the land by height.",
                    MapLayer.Rivers => "The larger rivers.",
                    MapLayer.Farmland => "Unbuilt farmland within 5 km of a river, with at most 20 m of relief. Fades as homes and jobs fill the block.",
                    MapLayer.Contours => "Every 10 m. Darker at 50 m and 100 m. Blue at sea level.",
                    MapLayer.Elevations => "Heights on every 100 m contour.",
                    MapLayer.Blocks => "Blocks placed on the map.",
                    MapLayer.Highways => "Highways and junctions.",
                    MapLayer.Exits => "Automatic exits. Teal 1,800 veh/h, gold 3,600 veh/h.",
                    MapLayer.Arterials => "Golden boulevards and pale local streets.",
                    MapLayer.Zoning => "Residential density from green to orange. Blue for shops and offices, purple for industry, mint for parks.",
                    MapLayer.Reference => "Cyan for missing, coral for extra, gold for changed blocks. Choose the reference under Restore.",
                    MapLayer.Rail => "Commuter rail, Metro, light rail and freight rail. White circles mark interchanges.",
                    _ => "Seaports, airports and border portals."
                }
            };
            toggle.AddThemeFontSizeOverride("font_size", 14);
            toggle.AddThemeColorOverride("font_color", UiKit.Text);
            toggle.AddThemeColorOverride("font_pressed_color", UiKit.Accent);
            toggle.Toggled += visible => Apply(_layers.With(layer, visible));
            _boxes.Add((toggle, layer));
            body.AddChild(toggle);
        }
        _canvas.Session.Changed += SyncToolLayers;
        SyncToolLayers(default);
    }

    private void SyncToolLayers(SessionNotice notice)
    {
        foreach (var (box, layer) in _boxes)
        {
            bool forced = (layer, _canvas.Session.Tool) is (MapLayer.Reference, PaintTool.RestoreArea)
                or (MapLayer.Zoning, PaintTool.Zoning) or (MapLayer.Gateways, PaintTool.Gateway);
            box.Disabled = forced;
            box.SetPressedNoSignal(forced || _layers[layer]);
        }
    }

    public override void _ExitTree() => _canvas.Session.Changed -= SyncToolLayers;

    private void Apply(MapLayers layers)
    {
        if (layers == _layers) return;
        Show(layers);
        _canvas.ApplyLayers(layers);
        Changed?.Invoke();
    }

    public void Show(MapLayers layers)
    {
        _layers = layers;
        SyncToolLayers(default);
    }
}

public partial class BlockPalette : PanelContainer
{
    public event Action? FitRequested;
    private EditorSession _session = null!;
    private Button _place = null!;
    private Button _zone = null!;
    private Button _square = null!;
    private Button _circle = null!;
    private Button _smaller = null!;
    private Button _larger = null!;
    private Label _brushSize = null!;
    private bool _syncing;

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
        var title = new HBoxContainer();
        var caption = UiKit.Body("Blocks");
        caption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.AddChild(caption);
        var fit = UiKit.MakeButton("Fit blocks");
        fit.ClipText = false;
        fit.Pressed += () => FitRequested?.Invoke();
        title.AddChild(fit);
        box.AddChild(title);
        box.AddChild(UiKit.Body("New blocks start undeveloped. Esc stops placing blocks. Right-click removes a block.", true));

        var brushRow = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        brushRow.AddThemeConstantOverride("separation", 8);
        var brushGroup = new ButtonGroup();
        _square = UiKit.MakeButton("Square", toggle: true, brushGroup);
        _circle = UiKit.MakeButton("Circle", toggle: true, brushGroup);
        _square.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _circle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _square.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _circle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _square.CustomMinimumSize = new Vector2(0, 36);
        _circle.CustomMinimumSize = new Vector2(0, 36);
        _square.TooltipText = "Place every city block inside a square.";
        _circle.TooltipText = "Place every city block inside a circle.";
        _square.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            _session.SetBrush(StampBrushShape.Square, _session.BrushSize);
        };
        _circle.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            _session.SetBrush(StampBrushShape.Circle, _session.BrushSize);
        };
        brushRow.AddChild(_square);
        brushRow.AddChild(_circle);
        box.AddChild(brushRow);

        var sizeRow = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = "Brush width, in city blocks. 1 places a single block.",
        };
        sizeRow.AddThemeConstantOverride("separation", 8);
        _smaller = UiKit.MakeButton("−");
        _larger = UiKit.MakeButton("+");
        _smaller.CustomMinimumSize = new Vector2(40, 36);
        _larger.CustomMinimumSize = new Vector2(40, 36);
        _smaller.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _larger.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _smaller.TooltipText = "Smaller brush.";
        _larger.TooltipText = "Larger brush.";
        _brushSize = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.Off,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        _brushSize.AddThemeFontSizeOverride("font_size", 16);
        _brushSize.AddThemeColorOverride("font_color", UiKit.Text);
        _smaller.Pressed += () => StepBrush(-1);
        _larger.Pressed += () => StepBrush(1);
        sizeRow.AddChild(_smaller);
        sizeRow.AddChild(_brushSize);
        sizeRow.AddChild(_larger);
        box.AddChild(sizeRow);

        _place = UiKit.MakeButton("Place blocks", toggle: true);
        _place.Toggled += pressed =>
        {
            if (pressed) _session.UseStamp();
            else _session.UseSelect();
        };
        box.AddChild(_place);
        _zone = UiKit.MakeButton("Paint zoning", toggle: true);
        _zone.Toggled += pressed => _session.SetTool(pressed ? PaintTool.Zoning : PaintTool.Select);
        box.AddChild(_zone);
        box.AddChild(UiKit.Body("Residential limit · DU/ha"));
        var density = new OptionButton();
        foreach (string tier in new[] { "None", "Detached 15", "Duplex 26", "Townhouse 42", "Low-Rise 90", "Mid-Rise 180", "High-Rise 360" })
            density.AddItem(tier);
        density.Select((int)_session.DrawingZoning.MaxResidential);
        density.ItemSelected += i => _session.DrawingZoning = _session.DrawingZoning with { MaxResidential = (ResidentialDensityTier)i };
        box.AddChild(density);
        box.AddChild(UiKit.Body("Allowed uses"));
        var uses = new GridContainer { Columns = 3 };
        foreach (var use in Enum.GetValues<BlockUses>())
        {
            if (use == BlockUses.None) continue;
            string label = use switch
            {
                BlockUses.Residential => "Res", BlockUses.Commercial => "Comm",
                BlockUses.Industrial => "Ind", _ => use.ToString()
            };
            var button = UiKit.MakeButton(label, true);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.ButtonPressed = _session.DrawingZoning.AllowedUses.HasFlag(use);
            button.TooltipText = use.ToString();
            button.Toggled += enabled =>
            {
                var old = _session.DrawingZoning;
                _session.DrawingZoning = old with { AllowedUses = enabled ? old.AllowedUses | use : old.AllowedUses & ~use };
            };
            uses.AddChild(button);
        }
        box.AddChild(uses);
        box.AddChild(UiKit.Body("Drag to zone blocks or empty land. Right-drag clears zoning. The zoning layer appears while painting.", true));
        SyncSelection();
    }

    private void SyncSelection()
    {
        if (_place == null || _session == null)
            return;
        _zone.SetPressedNoSignal(_session.Tool == PaintTool.Zoning);
        _place.SetPressedNoSignal(_session.Tool == PaintTool.Stamp);
        _syncing = true;
        if (_session.Brush == StampBrushShape.Circle)
            _circle.ButtonPressed = true;
        else
            _square.ButtonPressed = true;
        var size = _session.BrushSize;
        _brushSize.Text = size == 1 ? "1 block" : $"{size} blocks";
        _smaller.Disabled = size <= StampBrush.MinSize;
        _larger.Disabled = size >= StampBrush.MaxSize;
        _syncing = false;
    }

    private void StepBrush(int delta)
    {
        if (_syncing)
            return;
        var shape = _circle.ButtonPressed ? StampBrushShape.Circle : StampBrushShape.Square;
        _session.SetBrush(shape, _session.BrushSize + delta);
    }
}

/// <summary>Camera zoom on the regional map. 100% draws one cell as 16 pixels.</summary>
public partial class MapZoomLabel : PanelContainer
{
    private Label _label = null!;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        TooltipText = "Camera zoom. 100% draws one cell as 16 pixels.";
        var panel = UiKit.PanelStyle();
        panel.ContentMarginLeft = 10;
        panel.ContentMarginRight = 10;
        panel.ContentMarginTop = 6;
        panel.ContentMarginBottom = 6;
        AddThemeStyleboxOverride("panel", panel);
        _label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _label.AddThemeFontSizeOverride("font_size", 14);
        _label.AddThemeColorOverride("font_color", UiKit.Text);
        AddChild(_label);
        SetZoom(1f);
    }

    public void SetZoom(float zoom)
    {
        if (_label == null)
            return;
        var percent = Math.Max(zoom, 0f) * 100f;
        var text = percent >= 10f
            ? percent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
            : percent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        _label.Text = $"Zoom {text}%";
    }
}

/// <summary>Frames drawn per second, shown on the regional map.</summary>
public partial class MapFpsLabel : PanelContainer
{
    private Label _label = null!;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        TooltipText = "Frames drawn per second.";
        var panel = UiKit.PanelStyle();
        panel.ContentMarginLeft = 10;
        panel.ContentMarginRight = 10;
        panel.ContentMarginTop = 6;
        panel.ContentMarginBottom = 6;
        AddThemeStyleboxOverride("panel", panel);
        _label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _label.AddThemeFontSizeOverride("font_size", 14);
        _label.AddThemeColorOverride("font_color", UiKit.Text);
        AddChild(_label);
        ShowFps((int)Engine.GetFramesPerSecond());
    }

    public override void _Process(double delta) => ShowFps((int)Engine.GetFramesPerSecond());

    private void ShowFps(int fps)
    {
        var text = $"{Math.Max(fps, 0)} fps";
        if (_label.Text == text)
            return;
        _label.Text = text;
    }
}

/// <summary>
/// True north on the regional map. The frame is rotated −49°, and rows increase down the screen, so north is 49° clockwise from straight up.
/// </summary>
public partial class MapCompass : Control
{
    private const float NorthClockwiseDegrees = 49f;
    public EditorSession Session { get; set; } = null!;
    private PrevailingWind _wind;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(120, 120);
        MouseFilter = MouseFilterEnum.Pass;
        Session.Changed += SyncWind;
        SyncWind(new(true, false));
    }

    public override void _ExitTree() => Session.Changed -= SyncWind;

    private void SyncWind(SessionNotice notice)
    {
        if (_wind == Session.City.Wind && TooltipText.Length > 0) return;
        _wind = Session.City.Wind;
        TooltipText = "True north. The map is rotated 49° clockwise from north-up.\n" +
            $"Prevailing wind: {_wind.CompassLabel(NorthClockwiseDegrees)}";
        QueueRedraw();
    }

    public override bool _HasPoint(Vector2 point) => point.DistanceSquaredTo(Size * 0.5f) <= 36 * 36;

    public override void _Draw()
    {
        var center = Size * 0.5f;
        var northAngle = Mathf.DegToRad(NorthClockwiseDegrees);
        var north = new Vector2(Mathf.Sin(northAngle), -Mathf.Cos(northAngle));
        var east = new Vector2(-north.Y, north.X);

        DrawCircle(center, 36f, new Color(UiKit.Panel.R, UiKit.Panel.G, UiKit.Panel.B, 0.94f));
        DrawArc(center, 36f, 0f, Mathf.Tau, 64, UiKit.PanelEdge, 1.5f, true);
        DrawLine(center, center - north * 24f, UiKit.Muted, 2f, true);
        DrawLine(center, center + east * 24f, UiKit.Muted, 2f, true);
        DrawLine(center, center - east * 24f, UiKit.Muted, 2f, true);

        var tip = center + north * 30f;
        var left = center - north * 8f + east * 6f;
        var right = center - north * 8f - east * 6f;
        DrawColoredPolygon(new[] { tip, left, center - north * 2f, right }, UiKit.Accent);
        var wind = new Vector2((float)_wind.Dx, (float)_wind.Dy).Normalized();
        if (wind != Vector2.Zero)
        {
            var ink = new Color("61d9d4");
            var end = center + wind * 31;
            var wing = wind.Orthogonal() * 4;
            DrawLine(center - wind * 30, end - wind * 4, ink, 2, true);
            DrawColoredPolygon([end, end - wind * 9 + wing, end - wind * 9 - wing], ink);
        }
        DrawCircle(center, 3.5f, UiKit.Text);

        DrawLetter("N", center + north * 48f, UiKit.Accent);
        DrawLetter("E", center + east * 48f, UiKit.Muted);
        DrawLetter("S", center - north * 48f, UiKit.Muted);
        DrawLetter("W", center - east * 48f, UiKit.Muted);
    }

    private void DrawLetter(string letter, Vector2 point, Color color)
    {
        var font = ThemeDB.FallbackFont;
        const int fontSize = 15;
        var text = font.GetStringSize(letter, HorizontalAlignment.Left, -1, fontSize);
        DrawString(font, point - new Vector2(text.X * 0.5f, -text.Y * 0.32f), letter, HorizontalAlignment.Left, -1, fontSize, color);
    }
}
