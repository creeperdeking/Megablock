using Godot;

namespace Megablock;

public partial class InfrastructurePanel : PanelContainer
{
    private const float IconSize = 58f;

    private EditorSession _session = null!;
    private bool _syncing;
    private ToolButton _select = null!;
    private ToolButton _railway = null!;
    private ToolButton _highway = null!;
    private ToolButton _exit = null!;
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

    public void Bind(EditorSession session)
    {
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
        stack.AddChild(row);

        var group = new ButtonGroup();
        _select = Tool("Select", "Drag to pan the map. Click a dam to see its length, maximum height, the water it holds, and the river flow through it.", ToolGlyph.Select, group);
        _select.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            CloseMenus();
            _session.UseSelect();
        };
        _streets = Tool("Streets", "Draw surface roads between blocks or change the lanes on a block edge.", ToolGlyph.Streets, group);
        _streets.Toggled += pressed =>
        {
            if (_syncing || !pressed) return;
            CloseMenus();
            _session.SetTool(PaintTool.Perimeter);
        };
        _railway = KindTool("Railway", InfrastructureKind.Railway, ToolGlyph.Railway, group);
        _highway = KindTool("Highway", InfrastructureKind.Highway, ToolGlyph.Highway, group);
        _highway.TooltipText = "Draw at 110 km/h. Shift-click a section to change lanes. Click a junction to configure connectors.";
        _exit = Tool("Exit", "Click a white crossing to build ramps. Click a green exit to edit or remove it. Exits must be at least 800 m apart along the highway.", ToolGlyph.Exit, group);
        _exit.Toggled += pressed =>
        {
            if (_syncing || !pressed) return;
            CloseMenus();
            _session.SetTool(PaintTool.HighwayExit);
        };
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
        _measure = Tool("Measure", "Click two cell corners. The line snaps straight or diagonal and shows its length.", ToolGlyph.Measure, group);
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
        row.AddChild(_exit);
        row.AddChild(_water);
        row.AddChild(_power);
        row.AddChild(_deleteArea);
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

    internal static Color StreetColor(int lanes) => lanes switch
    {
        1 => new Color("9bffda"),
        3 => new Color("ffbf69"),
        _ => new Color("86caff")
    };

    private HBoxContainer StreetOptions()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        var group = new ButtonGroup();
        var modes = new ButtonGroup();
        _blockEdges = UiKit.MakeButton("Block edges",true,modes);
        _drawStreet = UiKit.MakeButton("Draw road",true,modes);
        _blockEdges.TooltipText="Click an edge to set its lanes. Right-click to restore the default.";
        _drawStreet.TooltipText="Draw between blocks on the half-block grid. Double-click to finish. Shift-click a road to set its lanes.";
        _blockEdges.Pressed += () => _session.SetTool(PaintTool.Perimeter);
        _drawStreet.Pressed += () => _session.UseInfrastructure(InfrastructureKind.SurfaceRoad);
        _drawStreet.CustomMinimumSize = _blockEdges.CustomMinimumSize = new Vector2(122,32);
        var tools = new VBoxContainer();
        tools.AddChild(_blockEdges);
        tools.AddChild(_drawStreet);
        row.AddChild(tools);
        foreach (int lanes in new[] { 1, 2, 3 })
        {
            string name = lanes switch { 1 => "Local", 2 => "Standard", _ => "Major" };
            string count = lanes == 1 ? "1 lane" : $"{lanes} lanes";
            double capacity = lanes * IntersectionModel.SaturationFlowPerLane;
            var option = UiKit.MakeButton($"{name}  ·  {count}\n{capacity:N0} veh/h each way", true, group);
            option.TooltipText = $"{PerimeterRoad.Name(lanes)} · {count} each way. Capacity per direction before signal delays.";
            option.CustomMinimumSize = new Vector2(0, 52);
            option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            option.FocusMode = FocusModeEnum.None;
            option.AddThemeFontSizeOverride("font_size", 15);
            option.AddThemeColorOverride("font_color", StreetColor(lanes));
            option.AddThemeColorOverride("font_pressed_color", StreetColor(lanes));
            option.ButtonPressed = _session.DrawingStreetLanes == lanes;
            option.Pressed += () => _session.DrawingStreetLanes = lanes;
            row.AddChild(option);
        }
        return row;
    }

    private void OnWaterPressed()
    {
        if (_syncing)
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
        if (_syncing)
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
        menu.Size = size;
        menu.GlobalPosition = new Vector2(
            bounds.Position.X + (bounds.Size.X - size.X) * 0.5f,
            bounds.Position.Y - size.Y - 8f);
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
        _railway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Railway);
        _highway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Highway);
        _lanes.Text = $"Lanes\n{_session.DrawingLanes.Forward} / {_session.DrawingLanes.Reverse}";
        var drawing = tracing && _session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad;
        _streetOptions.Visible = _session.Tool == PaintTool.Perimeter || drawing;
        _blockEdges.SetPressedNoSignal(_session.Tool == PaintTool.Perimeter);
        _drawStreet.SetPressedNoSignal(drawing);
        _streets.SetPressedNoSignal(_streetOptions.Visible);
        _exit.SetPressedNoSignal(_session.Tool == PaintTool.HighwayExit);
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
        foreach (var button in new[] { _select, _streets, _railway, _highway, _exit, _water, _power, _deleteArea, _measure })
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
        Exit,
        Water,
        Power,
        Dam,
        Hydro,
        Delete,
        Measure,
    }

    private partial class ToolButton : Button
    {
        public string Caption { get; set; } = "";
        public ToolGlyph Glyph { get; set; }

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
                        DrawLine(At(area,t,.08f), At(area,t,.92f), ink, 3, true);
                        DrawLine(At(area,.1f,t), At(area,.9f,t), ink, 3, true);
                    }
                    break;
                case ToolGlyph.Railway:
                    DrawRailway(area);
                    break;
                case ToolGlyph.Highway:
                    DrawHighway(area);
                    break;
                case ToolGlyph.Exit:
                    DrawLine(At(area,.3f,.9f), At(area,.3f,.1f),ink,3,true);
                    var tip = At(area,.82f,.16f);
                    DrawLine(At(area,.3f,.76f),tip,ink,3,true);
                    DrawLine(At(area,.55f,.16f),tip,ink,3,true);
                    DrawLine(At(area,.82f,.47f),tip,ink,3,true);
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
            var rail = new Color(0.86f, 0.87f, 0.9f);
            var tie = new Color(0.62f, 0.5f, 0.34f);
            DrawLine(At(area, 0.08f, 0.36f), At(area, 0.92f, 0.36f), rail, 1.6f, true);
            DrawLine(At(area, 0.08f, 0.64f), At(area, 0.92f, 0.64f), rail, 1.6f, true);
            for (var index = 0; index < 4; index++)
            {
                var x = 0.2f + index * 0.2f;
                DrawLine(At(area, x, 0.24f), At(area, x, 0.76f), tie, 2.6f, true);
            }
        }

        private void DrawHighway(Rect2 area)
        {
            var road = new Color(0.90f, 0.55f, 0.18f);
            DrawLine(At(area, 0.08f, 0.5f), At(area, 0.92f, 0.5f), road, 7f, true);
            var dash = new Color(0.98f, 0.94f, 0.82f);
            DrawLine(At(area, 0.18f, 0.5f), At(area, 0.34f, 0.5f), dash, 1.4f, true);
            DrawLine(At(area, 0.42f, 0.5f), At(area, 0.58f, 0.5f), dash, 1.4f, true);
            DrawLine(At(area, 0.66f, 0.5f), At(area, 0.82f, 0.5f), dash, 1.4f, true);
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
        var title = UiKit.Body("Layers");
        title.AddThemeFontSizeOverride("font_size", 13);
        title.AddThemeColorOverride("font_color", UiKit.Muted);
        box.AddChild(title);
        box.AddChild(Toggle("Altitude", MapLayer.Altitude, "Colour the land by height.", _layers.Altitude));
        box.AddChild(Toggle("Rivers", MapLayer.Rivers, "The larger rivers.", _layers.Rivers));
        box.AddChild(Toggle("Contours", MapLayer.Contours, "Every 10 m. Every 50 m is darker. Every 100 m is darkest. Sea level is a thicker blue line.", _layers.Contours));
        box.AddChild(Toggle("Elevations", MapLayer.Elevations, "The height written on every 100 m contour.", _layers.Elevations));
        box.AddChild(Toggle("Blocks", MapLayer.Blocks, "Blocks placed on the map.", _layers.Blocks));
        box.AddChild(Toggle("Infrastructure", MapLayer.Infrastructure, "Rail, roads, aqueducts, power, and dams.", _layers.Infrastructure));
    }

    private CheckBox Toggle(string text, MapLayer layer, string tooltip, bool visible)
    {
        var box = new CheckBox
        {
            Text = text,
            TooltipText = tooltip,
            ButtonPressed = visible,
            FocusMode = FocusModeEnum.None,
        };
        box.AddThemeFontSizeOverride("font_size", 14);
        box.AddThemeColorOverride("font_color", UiKit.Text);
        box.AddThemeColorOverride("font_hover_color", Colors.White);
        box.AddThemeColorOverride("font_pressed_color", UiKit.Accent);
        box.Toggled += pressed =>
        {
            _canvas.SetMapLayer(layer, pressed);
            Changed?.Invoke();
        };
        _boxes.Add((box, layer));
        return box;
    }

    public void Show(MapLayers layers)
    {
        _layers = layers;
        foreach (var (box, layer) in _boxes)
        {
            var visible = layer switch
            {
                MapLayer.Altitude => layers.Altitude,
                MapLayer.Rivers => layers.Rivers,
                MapLayer.Contours => layers.Contours,
                MapLayer.Elevations => layers.Elevations,
                MapLayer.Blocks => layers.Blocks,
                MapLayer.Infrastructure => layers.Infrastructure,
                _ => true,
            };
            box.SetPressedNoSignal(visible);
        }
    }
}

public partial class BlockPalette : PanelContainer
{
    public event Action? FitRequested;
    private EditorSession _session = null!;
    private readonly TemplateTextureCache _textures;
    private GridContainer _grid = null!;
    private Label _empty = null!;
    private Button _square = null!;
    private Button _circle = null!;
    private Button _smaller = null!;
    private Button _larger = null!;
    private Label _brushSize = null!;
    private bool _syncing;

    public BlockPalette(TemplateTextureCache textures)
    {
        _textures = textures;
    }

    public void Bind(EditorSession session)
    {
        _session = session;
        _session.Changed += notice =>
        {
            if (notice.RefreshLibrary)
                Reload();
            else
                SyncSelection();
        };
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
        var placing = new OptionButton();
        placing.AddItem("Zone for growth");
        placing.AddItem("Place fully built");
        _session.ZoneNewBlocks = true;
        var help = UiKit.Body("Faded blocks fill as demand grows. Right-click clears the brush.",true);
        placing.ItemSelected += index =>
        {
            _session.ZoneNewBlocks = index==0;
            help.Text = index==0 ? "Faded blocks fill as demand grows. Right-click clears the brush." :
                "Place all homes and jobs immediately. Right-click clears the brush.";
        };
        box.AddChild(placing);
        box.AddChild(help);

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

        _empty = UiKit.Body("No blocks yet. Draw one in the Block editor.", muted: true);
        box.AddChild(_empty);
        Reload();
    }

    public void Reload()
    {
        if (_grid == null || _session == null)
            return;
        foreach (var child in _grid.GetChildren())
            child.Free();
        var blocks = _session.Library.All.OrderBy(block => block.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        _empty.Visible = blocks.Length == 0;
        foreach (var block in blocks)
        {
            var card = new SavedRoadCard(block.Id, block.Name, "");
            var side = Math.Max(block.Width, block.Height);
            var pixels = Math.Clamp(136 / side, 1, 8);
            card.SetTexture(_textures.Get(block, _session.Library, pixels));
            var chosen = block.Id;
            card.Activated += _ => _session.UseStamp(chosen);
            _grid.AddChild(card);
        }

        SyncSelection();
    }

    private void SyncSelection()
    {
        if (_grid == null || _session == null)
            return;
        var armed = _session.Tool == PaintTool.Stamp ? _session.StampTemplateId : null;
        foreach (var child in _grid.GetChildren())
        {
            if (child is SavedRoadCard card)
                card.SetSelected(card.RoadId == armed);
        }

        if (_square == null || _circle == null || _brushSize == null || _smaller == null || _larger == null)
            return;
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

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(120, 120);
        MouseFilter = MouseFilterEnum.Ignore;
        TooltipText = "True north. The map is rotated 49° clockwise from north-up.";
    }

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
