using Godot;

namespace Megablock;

public partial class Main : Control
{
    private EditorSession _session = null!;
    private SidePanel _panel = null!;
    private RoadPalette _roads = null!;
    private WorldCanvas _canvas = null!;
    private Label _coords = null!;
    private Button _mirror = null!;
    private string _dataDirectory = "";
    private bool _editorTab;

    public override void _Ready()
    {
        StartupCheck.Run();
        Theme = UiKit.BuildTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        OffsetLeft = 0;
        OffsetTop = 0;
        OffsetRight = 0;
        OffsetBottom = 0;

        _dataDirectory = ResolveDataDirectory();
        var loaded = ProjectStore.Load(_dataDirectory);
        _session = loaded.Session;
        if (loaded.CreatedDefault || loaded.Warnings.Count > 0)
            Persist();

        var background = new ColorRect
        {
            Color = UiKit.Window,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 10);
        margin.AddThemeConstantOverride("margin_top", 10);
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddThemeConstantOverride("margin_bottom", 10);
        AddChild(margin);

        var tabs = new TabContainer();
        tabs.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        tabs.SizeFlagsVertical = SizeFlags.ExpandFill;
        margin.AddChild(tabs);

        var columns = new HBoxContainer();
        columns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        columns.SizeFlagsVertical = SizeFlags.ExpandFill;
        columns.AddThemeConstantOverride("separation", 10);
        tabs.AddChild(columns);
        tabs.SetTabTitle(0, "Map");

        var roadEditor = new RoadEditor(_dataDirectory);
        tabs.AddChild(roadEditor);
        tabs.SetTabTitle(1, "Road editor");

        var zoneEditor = new ZoneEditor(_dataDirectory);
        tabs.AddChild(zoneEditor);
        tabs.SetTabTitle(2, "Zone editor");

        var panelWrap = new PanelContainer
        {
            CustomMinimumSize = new Vector2(320, 0),
        };
        panelWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        panelWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        columns.AddChild(panelWrap);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        panelWrap.AddChild(scroll);

        _panel = new SidePanel { Session = _session };
        _panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_panel);

        var center = new VBoxContainer();
        center.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        center.SizeFlagsVertical = SizeFlags.ExpandFill;
        center.AddThemeConstantOverride("separation", 6);
        columns.AddChild(center);

        var host = new SubViewportContainer
        {
            Stretch = true,
            MouseFilter = MouseFilterEnum.Stop,
        };
        host.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        host.SizeFlagsVertical = SizeFlags.ExpandFill;

        var viewport = new SubViewport
        {
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        host.AddChild(viewport);

        var roadPictures = new RoadTextureCache(Path.Combine(_dataDirectory, "roads"));
        _canvas = new WorldCanvas
        {
            Session = _session,
            Textures = new TemplateTextureCache(roadPictures),
            RoadTextures = roadPictures,
            Host = host,
        };
        viewport.AddChild(_canvas);
        tabs.TabChanged += tab =>
        {
            _editorTab = tab != 0;
            _canvas.SetProcess(!_editorTab);
            if (tab != 1)
                _roads.Reload();
            SyncMirrorButton();
        };
        host.GuiInput += @event =>
        {
            _canvas.HandleGuiInput(@event);
            GetViewport().SetInputAsHandled();
        };
        _canvas.HoverChanged += text =>
        {
            if (_coords != null)
                _coords.Text = text;
        };

        center.AddChild(host);

        _coords = new Label { Text = "—", CustomMinimumSize = new Vector2(120, 0) };
        _coords.AddThemeColorOverride("font_color", UiKit.Accent);
        center.AddChild(_coords);

        _roads = new RoadPalette(_dataDirectory);
        _roads.Bind(_session);
        _roads.PicturesReady = () => _canvas.RedrawBlock();
        columns.AddChild(_roads);

        _mirror = new Button
        {
            Text = "8-way",
            FocusMode = FocusModeEnum.None,
            TooltipText = "New edits mirror across the cross and the diagonals. Switching does not change what is already drawn.",
        };
        _mirror.SetAnchorsPreset(LayoutPreset.TopRight);
        _mirror.OffsetLeft = -148;
        _mirror.OffsetTop = 16;
        _mirror.OffsetRight = -16;
        _mirror.OffsetBottom = 52;
        _mirror.Pressed += ToggleMirror;
        AddChild(_mirror);
        SyncMirrorButton();

        _session.Changed += OnSessionChanged;
        _panel.Apply(new SessionNotice(true, false, false, true));
        _canvas.Apply(new SessionNotice(true, true, false, true));
        GD.Print($"Megablock ready. Templates {_session.Library.Count}, city {_session.City.Width}x{_session.City.Height}, lattice corners {_session.City.Lattice.CornerWidth}x{_session.City.Lattice.CornerHeight}.");
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Middle } middle)
        {
            if (middle.Pressed)
            {
                if (_canvas.ContainsScreenPoint(middle.GlobalPosition))
                    _canvas.SetPanning(true);
            }
            else
            {
                _canvas.SetPanning(false);
            }

            if (_canvas.IsPanning || !middle.Pressed)
                GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventMouseMotion motion && _canvas.IsPanning)
        {
            _canvas.PanBy(motion.Relative);
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, Keycode: Key.Z } undo)
        {
            var focus = GetViewport().GuiGetFocusOwner();
            if (focus is LineEdit or SpinBox)
                return;

            if (undo.ShiftPressed)
                _session.TryRedo();
            else
                _session.TryUndo();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }
            && (_session.HasRoadOrigin || _session.HasSurveyOrigin || _canvas.IsPlacingZone || _session.HasMeasure))
        {
            if (_canvas.IsPlacingZone)
            {
                _canvas.CancelBuildingArea();
                _session.SetStatus("Zone cancelled.");
            }
            else if (_session.HasRoadOrigin || _session.HasSurveyOrigin)
            {
                _session.CancelRoad();
            }
            else
            {
                _session.CancelMeasure();
            }

            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventMouseButton { Pressed: false } released)
            _canvas.ReleaseButton(released.ButtonIndex);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        if (_editorTab && !(key.Keycode == Key.S && key.CtrlPressed))
            return;

        if (key.Keycode == Key.S && key.CtrlPressed)
        {
            _session.EndStroke();
            Persist();
            _session.SetStatus("Saved.");
            GetViewport().SetInputAsHandled();
            return;
        }

        var focus = GetViewport().GuiGetFocusOwner();
        if (focus is LineEdit or SpinBox)
            return;

        switch (key.Keycode)
        {
            case Key.Key1:
                _session.SetTool(PaintTool.Empty);
                break;
            case Key.Key2:
                _session.SetTool(PaintTool.Road);
                break;
            case Key.Key3:
                _session.UseMeasure();
                break;
            case Key.Key4:
                _session.SetTool(PaintTool.Building);
                break;
            case Key.Key7:
                _session.SetTool(PaintTool.Survey);
                break;
            case Key.Key5:
                var stampId = _session.StampTemplateId ?? _session.Editing?.Id;
                if (stampId != null)
                    _session.UseStamp(stampId);
                break;
            case Key.M:
                _session.SetMode(_session.Mode == EditorMode.Block ? EditorMode.City : EditorMode.Block);
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
        {
            _session.EndStroke();
            Persist();
        }
    }

    private void ToggleMirror()
    {
        _session.SetMirror(_session.Mirror == MirrorMode.Eight ? MirrorMode.Four : MirrorMode.Eight);
    }

    private void SyncMirrorButton()
    {
        if (_mirror == null)
            return;
        var square = _session.Mode == EditorMode.Block && _session.Editing != null && _session.Editing.Width == _session.Editing.Height;
        _mirror.Visible = square && !_editorTab;
        var eight = _session.Mirror == MirrorMode.Eight;
        _mirror.Text = eight ? "8-way" : "4-way";
        _mirror.TooltipText = eight
            ? "New edits mirror across the cross and the diagonals. Switching does not change what is already drawn."
            : "New edits mirror across the cross only. Switching does not change what is already drawn.";
    }

    private void OnSessionChanged(SessionNotice notice)
    {
        SyncMirrorButton();
        _panel.Apply(notice);
        _canvas.Apply(notice);
        if (notice.Persist)
            Persist();
    }

    private void Persist()
    {
        if (_dataDirectory.Length == 0)
            return;
        ProjectStore.Save(_session, _dataDirectory);
    }

    private static string ResolveDataDirectory()
    {
        var projectData = ProjectSettings.GlobalizePath("res://data");
        try
        {
            Directory.CreateDirectory(projectData);
            var probe = Path.Combine(projectData, ".write_probe");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return projectData;
        }
        catch (Exception)
        {
            var userData = ProjectSettings.GlobalizePath("user://data");
            Directory.CreateDirectory(userData);
            return userData;
        }
    }
}
