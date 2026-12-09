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
    private ToolButton _water = null!;
    private ToolButton _power = null!;
    private ToolButton _dam = null!;
    private ToolButton _deleteArea = null!;
    private ToolButton _measure = null!;
    private PanelContainer _powerMenu = null!;
    private Button _powerLine = null!;
    private Button _hydroPlant = null!;
    private InfrastructureKind _powerKind = InfrastructureKind.PowerGrid;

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
        AddChild(row);

        var group = new ButtonGroup();
        _select = Tool("Select", "Drag to pan the map. Click a dam to see its length, maximum height, and the water it holds.", ToolGlyph.Select, group);
        _select.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            ClosePowerMenu();
            _session.UseSelect();
        };
        _railway = KindTool("Railway", InfrastructureKind.Railway, ToolGlyph.Railway, group);
        _highway = KindTool("Highway", InfrastructureKind.Highway, ToolGlyph.Highway, group);
        _water = KindTool("Water", InfrastructureKind.Aqueduct, ToolGlyph.Water, group);
        _power = Tool("Power", "Choose a power line or a hydro plant.", ToolGlyph.Power, null);
        _power.Pressed += OnPowerPressed;
        _dam = KindTool("Dam", InfrastructureKind.Dam, ToolGlyph.Dam, group);
        _deleteArea = Tool("Delete", "Double-click a line to remove it up to the next bend or junction. Double-click a hydro plant, a dam, or a dam's lake to remove it. Or click two opposite points. Double-click the first point to cancel it. Only the part of a line inside the rectangle is removed. A line that only runs along the edge is kept.", ToolGlyph.Delete, group);
        _deleteArea.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            ClosePowerMenu();
            _session.UseAreaDelete();
        };
        _measure = Tool("Measure", "Click two cell corners. The line snaps straight or diagonal and shows its length.", ToolGlyph.Measure, group);
        _measure.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            ClosePowerMenu();
            _session.UseMeasure();
        };
        row.AddChild(_select);
        row.AddChild(_railway);
        row.AddChild(_highway);
        row.AddChild(_water);
        row.AddChild(_power);
        row.AddChild(_dam);
        row.AddChild(_deleteArea);
        row.AddChild(_measure);
        _powerMenu = BuildPowerMenu();
        GetParent().AddChild(_powerMenu);
        SetNotifyTransform(true);
        Resized += () =>
        {
            if (_powerMenu.Visible)
                PlacePowerMenu();
        };
        SyncSelection();
    }

    private void OnPowerPressed()
    {
        if (_syncing)
            return;
        if (PowerToolActive())
            _powerMenu.Visible = true;
        else
            _powerMenu.Visible = !_powerMenu.Visible;
        if (_powerMenu.Visible)
            PlacePowerMenu();
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var power = tracing && (_session.PlacingInfrastructure == InfrastructureKind.PowerGrid || _session.PlacingInfrastructure == InfrastructureKind.Conduit);
        _syncing = true;
        _power.SetPressedNoSignal(power || _powerMenu.Visible);
        _power.QueueRedraw();
        _syncing = false;
    }

    private PanelContainer BuildPowerMenu()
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
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        _powerLine = PowerChoice("Power line", ToolGlyph.Power, InfrastructureKind.PowerGrid, "Trace a power line on the half-block grid.");
        _hydroPlant = PowerChoice("Hydro plant", ToolGlyph.Hydro, InfrastructureKind.Conduit, "Place a half-block plant on a block a river runs through. Click it to run a conduit. Click a conduit to extend it from the nearest end. Select the plant to set its power.");
        box.AddChild(_powerLine);
        box.AddChild(_hydroPlant);
        menu.AddChild(box);
        return menu;
    }

    private Button PowerChoice(string caption, ToolGlyph glyph, InfrastructureKind kind, string tooltip)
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
            _powerKind = kind;
            _power.Glyph = glyph;
            _session.UseInfrastructure(kind);
        };
        button.Toggled += _ => button.QueueRedraw();
        return button;
    }

    private bool PowerToolActive() =>
        _session.Tool == PaintTool.Infrastructure
        && (_session.PlacingInfrastructure == InfrastructureKind.PowerGrid || _session.PlacingInfrastructure == InfrastructureKind.Conduit);

    private void ClosePowerMenu()
    {
        if (_powerMenu != null)
            _powerMenu.Visible = false;
    }

    private void PlacePowerMenu()
    {
        var power = _power.GetGlobalRect();
        var size = _powerMenu.GetCombinedMinimumSize();
        _powerMenu.Size = size;
        _powerMenu.GlobalPosition = new Vector2(
            power.Position.X + (power.Size.X - size.X) * 0.5f,
            power.Position.Y - size.Y - 8f);
    }

    public override void _Input(InputEvent @event)
    {
        if (_powerMenu == null || !_powerMenu.Visible)
            return;
        if (@event is not InputEventMouseButton button || !button.Pressed || button.ButtonIndex != MouseButton.Left)
            return;
        if (PowerToolActive())
            return;
        var at = GetGlobalMousePosition();
        if (_powerMenu.GetGlobalRect().HasPoint(at) || _power.GetGlobalRect().HasPoint(at))
            return;
        _powerMenu.Visible = false;
        SyncSelection();
    }

    private ToolButton KindTool(string caption, InfrastructureKind kind, ToolGlyph glyph, ButtonGroup group)
    {
        var button = Tool(caption, CityPlan.Label(kind), glyph, group);
        button.Toggled += pressed =>
        {
            if (_syncing || !pressed)
                return;
            ClosePowerMenu();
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
        if (_select == null || _railway == null || _highway == null || _water == null || _power == null || _dam == null || _session == null)
            return;
        _syncing = true;
        var tracing = _session.Tool == PaintTool.Infrastructure;
        var powerLine = tracing && _session.PlacingInfrastructure == InfrastructureKind.PowerGrid;
        var hydro = tracing && _session.PlacingInfrastructure == InfrastructureKind.Conduit;
        if (powerLine || hydro)
            _powerKind = _session.PlacingInfrastructure;
        else if (_powerMenu != null)
            _powerMenu.Visible = false;
        _power.Glyph = _powerKind == InfrastructureKind.Conduit ? ToolGlyph.Hydro : ToolGlyph.Power;
        _select.SetPressedNoSignal(_session.Tool == PaintTool.Select);
        _railway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Railway);
        _highway.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Highway);
        _water.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Aqueduct);
        _power.SetPressedNoSignal(powerLine || hydro || _powerMenu.Visible);
        _dam.SetPressedNoSignal(tracing && _session.PlacingInfrastructure == InfrastructureKind.Dam);
        _deleteArea.SetPressedNoSignal(_session.Tool == PaintTool.AreaDelete);
        _measure.SetPressedNoSignal(_session.Tool == PaintTool.Measure);
        if (_powerLine != null)
        {
            _powerLine.SetPressedNoSignal(powerLine);
            _hydroPlant.SetPressedNoSignal(hydro);
            _powerLine.QueueRedraw();
            _hydroPlant.QueueRedraw();
        }
        _syncing = false;
        foreach (var button in new[] { _select, _railway, _highway, _water, _power, _dam, _deleteArea, _measure })
            button.QueueRedraw();
    }

    private enum ToolGlyph
    {
        Select,
        Railway,
        Highway,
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
                if (Glyph == ToolGlyph.Hydro)
                    DrawHydro(icon);
                else
                    DrawPower(icon);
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

    public void Bind(WorldCanvas canvas) => _canvas = canvas;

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
        box.AddChild(Toggle("Altitude", MapLayer.Altitude, "Colour the land by height."));
        box.AddChild(Toggle("Rivers", MapLayer.Rivers, "The larger rivers."));
        box.AddChild(Toggle("Contours", MapLayer.Contours, "Every 10 m. Every 50 m is darker. Sea level is a thicker blue line."));
        box.AddChild(Toggle("Blocks", MapLayer.Blocks, "Blocks placed on the map."));
        box.AddChild(Toggle("Infrastructure", MapLayer.Infrastructure, "Rail, roads, water, power, and dams."));
    }

    private CheckBox Toggle(string text, MapLayer layer, string tooltip)
    {
        var box = new CheckBox
        {
            Text = text,
            TooltipText = tooltip,
            ButtonPressed = true,
            FocusMode = FocusModeEnum.None,
        };
        box.AddThemeFontSizeOverride("font_size", 14);
        box.AddThemeColorOverride("font_color", UiKit.Text);
        box.AddThemeColorOverride("font_hover_color", Colors.White);
        box.AddThemeColorOverride("font_pressed_color", UiKit.Accent);
        box.Toggled += pressed => _canvas.SetMapLayer(layer, pressed);
        return box;
    }
}

public partial class BlockPalette : PanelContainer
{
    private EditorSession _session = null!;
    private readonly TemplateTextureCache _textures;
    private GridContainer _grid = null!;
    private Label _empty = null!;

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
        box.AddChild(UiKit.Body("Blocks"));
        box.AddChild(UiKit.Body("Choose a block, then click the map to place it. Right-click a placed block to remove it.", muted: true));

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
    }
}
