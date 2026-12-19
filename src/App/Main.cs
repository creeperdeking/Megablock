using Godot;

namespace Megablock;

public partial class Main : Control
{
    private EditorSession _session = null!;
    private WorldCanvas _canvas = null!;
    private TextureRect _mapHost = null!;
    private SubViewport _mapViewport = null!;
    private PanelContainer _mapHover = null!;
    private Label _mapHoverText = null!;
    private Control _mapView = null!;
    private Label _year = null!;
    private Label _population = null!;
    private Label _homes = null!;
    private Label _jobs = null!;
    private MapSaveMenu _mapsMenu = null!;
    private MapCatalog _maps = null!;
    private MapLayersPanel _layers = null!;
    private SimulationPanel _simulation = null!;
    private SimOverlayKind? _captureLayer;
    private string? _captureTab, _captureMap;
    private bool _waitingForSolve;
    private bool _capturing;
    private int _captureFrame;
    private string? _capturePath;
    private string? _benchPath;
    private int _benchStage;
    private int _benchFrame;
    private readonly List<double> _benchMs = new();
    private readonly List<string> _benchReport = new();
    private long _benchLastTick;
    private static readonly float[] UiScales = [0f, 1f, 1.25f, 1.5f, 1.75f, 2f];
    private readonly OptionButton _scaleMenu = new();
    private float? _commandScale;
    private EditorView _view = EditorView.Default;
    private string _dataDirectory = "";
    private GameSaveSession _saves = null!;
    private Label _saveState = null!;
    private Button _save = null!;
    private ConfirmationDialog _leave = null!;
    private AcceptDialog _saveError = null!;
    private Action? _afterLeave;

    public override void _EnterTree()
    {
        var args = OS.GetCmdlineUserArgs();
        int scale = Array.IndexOf(args, "--ui-scale");
        if (scale >= 0 && scale + 1 < args.Length &&
            float.TryParse(args[scale + 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float value) && value is >= 1 and <= 2.25f)
            _commandScale = value;
        string? Argument(string flag)
        {
            int i = Array.IndexOf(args, flag);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        // Accept both --capture-sim file --capture-sim-layer name and --capture file --capture-sim name.
        string? capture = Argument("--capture"), simulation = Argument("--capture-sim");
        _benchPath = Argument("--bench-camera");
        _capturePath = capture ?? simulation;
        if (_capturePath != null || _benchPath != null)
        {
            _capturing = true;
            _captureMap = Argument("--capture-map");
            _captureTab = Argument("--capture-tab");
            if (simulation != null && _benchPath == null)
            {
                string? layer = Argument("--capture-sim-layer") ?? (capture != null ? simulation : null);
                _captureLayer = Enum.TryParse<SimOverlayKind>(layer, true, out var kind) && Enum.IsDefined(kind)
                    ? kind : SimOverlayKind.CarOwnership;
                _waitingForSolve = true;
            }
            if (_benchPath != null) Engine.MaxFps = 0;
            var window = GetWindow();
            window.Unfocusable = true;
            window.Mode = Window.ModeEnum.Windowed;
            window.Position = new Vector2I(-3200, -3200);
            // A scaled capture keeps the physical --resolution supplied to Godot.
            if (!_commandScale.HasValue) window.Size = new Vector2I(1440, 900);
        }
    }

    public override void _Process(double delta)
    {
        if (!_capturing)
            return;
        var window = GetWindow();
        window.Unfocusable = true;
        window.Mode = Window.ModeEnum.Windowed;
        window.Position = new Vector2I(-3200, -3200);
        if (_benchPath != null)
        {
            StepCameraBench();
            return;
        }
        if (_capturePath == null || _waitingForSolve)
            return;
        _captureFrame++;
        if (_captureFrame < 12)
            return;
        var image = GetViewport().GetTexture().GetImage();
        var path = _capturePath;
        _capturePath = null;
        image.SavePng(path);
        GetTree().Quit();
    }

    private void StepCameraBench()
    {
        var noTransport = MapLayers.FromMask(31);
        var stages = new (string Name, MapLayers Layers, int Mode)[]
        {
            ("idle_all", MapLayers.All, 0),
            ("pan_all", MapLayers.All, 1),
            ("zoom_all", MapLayers.All, 2),
            ("pan_farmland", MapLayers.All with { Farmland = true }, 1),
            ("zoom_farmland", MapLayers.All with { Farmland = true }, 2),
            ("pan_no_elevations", MapLayers.All with { Elevations = false }, 1),
            ("pan_no_contours", MapLayers.All with { Contours = false, Elevations = false }, 1),
            ("pan_no_infra", noTransport, 1),
            ("pan_no_blocks", MapLayers.All with { Blocks = false }, 1),
            ("pan_no_altitude", MapLayers.All with { Altitude = false }, 1),
            ("zoom_no_elevations", MapLayers.All with { Elevations = false }, 2),
            ("zoom_no_infra", noTransport, 2),
        };
        if (_benchStage >= stages.Length)
        {
            var path = _benchPath!;
            _benchPath = null;
            File.WriteAllLines(path, _benchReport);
            GetTree().Quit();
            return;
        }

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_benchFrame == 0)
        {
            _canvas.ApplyLayers(stages[_benchStage].Layers);
            _benchMs.Clear();
            _benchLastTick = now;
        }
        else if (_benchFrame > 4)
        {
            // Godot refreshes the process monitor less often than these short stages.
            _benchMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(_benchLastTick, now).TotalMilliseconds);
        }
        _benchLastTick = now;

        var mode = stages[_benchStage].Mode;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (mode == 1)
        {
            // Simulate realistic high-rate mouse-motion panning (multiple motion events per frame)
            for (int m = 0; m < 6; m++)
                _canvas.PanBy(new Vector2((_benchFrame < 15 ? 4f : -4f), (_benchFrame < 15 ? 2f : -2f)));
        }
        else if (mode == 2)
            _canvas.ZoomAt(_mapHost.GetGlobalRect().GetCenter(), _benchFrame % 12 < 6);
        double callMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

        _benchFrame++;
        if (_benchFrame >= 25)
        {
            _benchMs.Sort();
            double avg = _benchMs.Average();
            double p50 = _benchMs[_benchMs.Count / 2];
            double max = _benchMs[^1];
            double draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            double prims = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
            double objs = Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
            double fps = Performance.GetMonitor(Performance.Monitor.TimeFps);
            _benchReport.Add($"{stages[_benchStage].Name,-20} frame_avg={avg,5:F2}ms median={p50,5:F2}ms frame_max={max,5:F2}ms call={callMs,5:F2}ms draws={draws,5:F0} prims={prims,8:F0} objs={objs,4:F0} fps={fps,4:F0}");
            _benchStage++;
            _benchFrame = 0;
        }
    }

    private void ApplyScale()
    {
        float requested = _commandScale ?? (_capturing ? 1f : _view.UiScale);
        GetWindow().ContentScaleFactor = requested > 0 ? requested :
            Math.Clamp(MathF.Max(DisplayServer.ScreenGetDpi() / 96f, DisplayServer.ScreenGetSize().X / 1600f), 1f, 2.25f);
        SyncMapViewport();
        if (_scaleMenu.ItemCount > 0)
        {
            int index = Array.IndexOf(UiScales, requested);
            if (_scaleMenu.ItemCount > UiScales.Length) _scaleMenu.RemoveItem(UiScales.Length);
            if (index < 0) _scaleMenu.AddItem($"UI: {requested * 100:0}%");
            _scaleMenu.Select(index < 0 ? UiScales.Length : index);
        }
    }

    private void SyncMapViewport()
    {
        if (_mapViewport == null || _mapHost == null)
            return;
        var logical = _mapHost.Size;
        if (logical.X < 2f || logical.Y < 2f)
            return;
        float scale = MathF.Max(1f, GetWindow().ContentScaleFactor);
        int logicalW = Math.Max(1, Mathf.RoundToInt(logical.X));
        int logicalH = Math.Max(1, Mathf.RoundToInt(logical.Y));
        int physW = Math.Max(1, Mathf.RoundToInt(logical.X * scale));
        int physH = Math.Max(1, Mathf.RoundToInt(logical.Y * scale));
        _mapViewport.Size = new Vector2I(physW, physH);
        _mapViewport.Size2DOverride = new Vector2I(logicalW, logicalH);
        _mapViewport.Size2DOverrideStretch = true;
    }

    private void LoadReference(MapSlot slot)
    {
        try { _session.SetReference(ProjectStore.ReadReference(_dataDirectory, slot)); }
        catch (Exception ex)
        {
            if (_session.Reference == null)
                _session.SetReference(new ReferenceCity(_maps.Current.Name + " (opened)", _session.City));
            string message = $"Cannot load reference {slot.Name}. {ex.Message}";
            if (_saveError != null && !_capturing) ShowFileError(message);
            else GD.PushWarning(message);
        }
    }

    private void DefaultReference() =>
        LoadReference(_maps.Maps.FirstOrDefault(m => m.Name == "Los Angeles 2019") ?? _maps.Current);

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
        _maps = _captureMap == null ? MapCatalog.Open(_dataDirectory) : MapCatalog.ForCapture(_dataDirectory, _captureMap);
        _saves = new GameSaveSession(_dataDirectory, _maps);
        var loaded = ProjectStore.Load(_captureMap == null ? _dataDirectory : Path.Combine(_dataDirectory, "maps", _maps.CurrentId));
        _session = loaded.Session;
        _session.UseSelect();
        _view = loaded.View;
        ApplyScale();
        DefaultReference();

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

        var mapColumns = new HBoxContainer();
        mapColumns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapColumns.SizeFlagsVertical = SizeFlags.ExpandFill;
        mapColumns.AddThemeConstantOverride("separation", 10);
        margin.AddChild(mapColumns);

        var mapFrame = new VBoxContainer();
        mapFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
        mapFrame.AddThemeConstantOverride("separation", 8);
        mapColumns.AddChild(mapFrame);

        var mapHeader = new HBoxContainer();
        mapHeader.AddThemeConstantOverride("separation", 12);
        mapHeader.CustomMinimumSize = new Vector2(0, 40);
        mapFrame.AddChild(mapHeader);

        _mapsMenu = new MapSaveMenu();
        _mapsMenu.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _mapsMenu.Bind(_maps);
        _mapsMenu.NewMapRequested += CreateEmptyMap;
        _mapsMenu.MapChosen += OpenSavedMap;
        _mapsMenu.RenameCommitted += RenameCurrentMap;
        _mapsMenu.DeleteRequested += DeleteSavedMap;
        mapHeader.AddChild(_mapsMenu);
        mapHeader.AddChild(new Control
        {
            CustomMinimumSize = new Vector2(16, 0),
            MouseFilter = MouseFilterEnum.Ignore,
        });

        var place = new Label
        {
            Text = "Los Angeles, California",
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        place.AddThemeFontSizeOverride("font_size", 22);
        place.AddThemeColorOverride("font_color", new Color(0.97f, 0.95f, 0.88f));
        place.Resized += () => place.Text = place.Size.X switch
        {
            >= 248 => "Los Angeles, California",
            >= 133 => "Los Angeles",
            _ => ""
        };
        mapHeader.AddChild(place);

        Label AddCount(string caption)
        {
            var group = new VBoxContainer { CustomMinimumSize = new Vector2(108, 0) };
            group.AddThemeConstantOverride("separation", 0);
            var title = new Label { Text = caption, HorizontalAlignment = HorizontalAlignment.Center };
            title.AddThemeFontSizeOverride("font_size", 13);
            title.AddThemeColorOverride("font_color", UiKit.Muted);
            group.AddChild(title);
            var count = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            count.AddThemeFontSizeOverride("font_size", 18);
            group.AddChild(count);
            mapHeader.AddChild(group);
            return count;
        }
        _population = AddCount("Residents");
        _homes = AddCount("Homes");
        _jobs = AddCount("Jobs");
        RefreshCounts();

        _year = new Label
        {
            Text = _session.City.Year.ToString(),
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _year.AddThemeFontSizeOverride("font_size", 22);
        _year.AddThemeColorOverride("font_color", UiKit.Accent);
        mapHeader.AddChild(_year);
        foreach (float factor in UiScales)
            _scaleMenu.AddItem(factor == 0 ? "UI: Auto" : $"UI: {factor * 100:0}%");
        _scaleMenu.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _scaleMenu.AddThemeFontSizeOverride("font_size", 14);
        _scaleMenu.ItemSelected += index =>
        {
            if (index >= UiScales.Length) return;
            _commandScale = null;
            _view = _view with { UiScale = UiScales[index] };
            ApplyScale();
            MarkChanged();
        };
        mapHeader.AddChild(_scaleMenu);
        ApplyScale();
        // Keep the scale selector reachable even in a small, manually enlarged window.
        void FitHeader()
        {
            float width = Size.X;
            foreach (var count in new[] { _population, _homes, _jobs })
                count.GetParent<Control>().Visible = width >= 1150;
            _mapsMenu.CustomMinimumSize = new Vector2(width < 900 ? 126 : 220, 36);
            _year.Visible = width >= 790;
        }
        Resized += FitHeader;
        FitHeader();

        _mapView = new Control
        {
            MouseFilter = MouseFilterEnum.Stop,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        mapFrame.AddChild(_mapView);
        _mapsMenu.Attach(_mapView);

        _mapHost = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Stop,
            FocusMode = FocusModeEnum.None,
        };
        _mapHost.SetAnchorsPreset(LayoutPreset.FullRect);
        _mapView.AddChild(_mapHost);

        _mapHover = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false, ZIndex = 5 };
        _mapHover.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        _mapHoverText = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _mapHoverText.AddThemeFontSizeOverride("font_size", 16);
        _mapHoverText.AddThemeColorOverride("font_color", new Color(0.97f, 0.95f, 0.88f));
        _mapHover.AddChild(_mapHoverText);
        _mapView.AddChild(_mapHover);
        var legend = new SimLegendPanel { ZIndex = 5, Visible = false };
        _mapView.AddChild(legend);
        var tools = new InfrastructurePanel();
        tools.Bind(_session, _maps);
        tools.LoadReference += LoadReference;
        tools.ZIndex = 6;
        _mapView.AddChild(tools);
        void PlaceTools()
        {
            var size = tools.GetCombinedMinimumSize();
            var available = Math.Max(160f, _mapView.Size.X - 24f);
            var scale = size.X > available ? available / size.X : 1f;
            tools.Scale = new Vector2(scale, scale);
            tools.Size = size;
            tools.Position = new Vector2(
                (_mapView.Size.X - size.X * scale) * 0.5f,
                _mapView.Size.Y - size.Y * scale - 14f);
        }
        void PlaceMapHover()
        {
            var y = _mapView.Size.Y - _mapHover.Size.Y - tools.Size.Y * tools.Scale.Y - 26f;
            _mapHover.Position = new Vector2(12, Mathf.Max(12, y));
            if (!legend.Visible) return;
            legend.Size = legend.GetCombinedMinimumSize();
            float bottom = _mapView.Size.Y - tools.Size.Y * tools.Scale.Y - 26f;
            if (_mapHover.Visible) bottom = Math.Min(bottom, y - 8);
            legend.Position = new Vector2(12, Mathf.Max(12, bottom - legend.Size.Y));
        }
        _mapView.Resized += () =>
        {
            PlaceTools();
            PlaceMapHover();
        };
        _mapHover.Resized += PlaceMapHover;
        _mapHover.VisibilityChanged += PlaceMapHover;
        legend.MinimumSizeChanged += PlaceMapHover;
        legend.VisibilityChanged += PlaceMapHover;
        tools.MinimumSizeChanged += PlaceTools;
        tools.Resized += () =>
        {
            PlaceTools();
            PlaceMapHover();
        };
        PlaceTools();
        _mapViewport = new SubViewport
        {
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible,
        };
        _mapHost.AddChild(_mapViewport);
        _mapHost.Texture = _mapViewport.GetTexture();
        _mapHost.Resized += SyncMapViewport;
        SyncMapViewport();

        var sidebar = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        sidebar.AddThemeConstantOverride("separation", 8);
        mapColumns.AddChild(sidebar);
        BuildSaveControls(sidebar);
        var blocks = new BlockPalette();
        blocks.FitRequested += () => _canvas.FitBlocks();
        blocks.Bind(_session);
        var tabs = new TabContainer
        {
            CustomMinimumSize = new Vector2(310, 0), SizeFlagsVertical = SizeFlags.ExpandFill
        };
        sidebar.AddChild(tabs);
        tabs.GetTabBar().AddThemeFontSizeOverride("font_size", 14);

        _canvas = new WorldCanvas
        {
            Session = _session,
            Host = _mapHost,
        };
        var junctions = new HighwayJunctionMenu { Session = _session };
        tools.ChooseLanes += () => junctions.OpenLanes(null, _mapHost.Size * 0.5f, _mapHost.Size);
        _mapHost.AddChild(junctions);
        _canvas.JunctionMenu = junctions;
        var info = new InfrastructureInfo();
        _mapHost.AddChild(info);
        _canvas.Info = info;
        var hydro = new HydroPlantMenu();
        hydro.PowerChanged += (x, y, megawatts) => _session.SetHydroPower(x, y, megawatts);
        _mapHost.AddChild(hydro);
        _canvas.HydroMenu = hydro;
        _mapViewport.AddChild(_canvas);
        _canvas.ApplyLayers(_view.ShownLayers);
        _simulation = new SimulationPanel { Name = "Simulation", Session = _session, Canvas = _canvas };
        _simulation.LegendChanged += legend.Display;
        tabs.AddChild(_simulation);
        tabs.AddChild(new PolicyPanel { Name = "Policy", Session = _session });
        tabs.AddChild(new EraCurvesPanel { Name = "Eras", Session = _session });
        blocks.Name = "Blocks";
        tabs.AddChild(blocks);
        if (_captureTab != null)
            for (int i = 0; i < tabs.GetTabCount(); i++)
                if (string.Equals(tabs.GetTabTitle(i), _captureTab, StringComparison.OrdinalIgnoreCase))
                    tabs.CurrentTab = i;
        _canvas.ZoneSelected += (id, x, y) =>
        {
            tabs.CurrentTab = 0;
            _simulation.SelectZone(id, x, y);
        };
        _layers = new MapLayersPanel();
        _layers.Bind(_canvas, _view.ShownLayers);
        _layers.Changed += MarkChanged;
        _layers.ZIndex = 6;
        _mapView.AddChild(_layers);
        void PlaceLayers()
        {
            var size = _layers.GetCombinedMinimumSize();
            _layers.Size = size;
            _layers.Position = new Vector2(Mathf.Max(12f, _mapView.Size.X - size.X - 12f), 12f);
        }
        _mapView.Resized += PlaceLayers;
        _layers.Resized += PlaceLayers;
        _layers.MinimumSizeChanged += PlaceLayers;
        PlaceLayers();
        var compass = new MapCompass { ZIndex = 6, Session = _session };
        _mapView.AddChild(compass);
        void PlaceCompass()
        {
            var compassSize = compass.GetCombinedMinimumSize();
            compass.Size = compassSize;
            compass.Position = new Vector2(12f, 12f);
        }
        _mapView.Resized += PlaceCompass;
        compass.Resized += PlaceCompass;
        PlaceCompass();
        var zoomLabel = new MapZoomLabel { ZIndex = 6 };
        _mapView.AddChild(zoomLabel);
        void PlaceZoom()
        {
            var zoomSize = zoomLabel.GetCombinedMinimumSize();
            zoomLabel.Size = zoomSize;
            zoomLabel.Position = new Vector2(12f, Mathf.Max(12f, _mapView.Size.Y - zoomSize.Y - 12f));
        }
        _mapView.Resized += PlaceZoom;
        zoomLabel.Resized += PlaceZoom;
        PlaceZoom();
        zoomLabel.SetZoom(_canvas.CameraZoom);
        _canvas.ZoomChanged += zoomLabel.SetZoom;
        var fpsLabel = new MapFpsLabel { ZIndex = 6 };
        _mapView.AddChild(fpsLabel);
        void PlaceFps()
        {
            var fpsSize = fpsLabel.GetCombinedMinimumSize();
            fpsLabel.Size = fpsSize;
            fpsLabel.Position = new Vector2(
                Mathf.Max(12f, _mapView.Size.X - fpsSize.X - 12f),
                Mathf.Max(12f, _mapView.Size.Y - fpsSize.Y - 12f));
        }
        _mapView.Resized += PlaceFps;
        fpsLabel.Resized += PlaceFps;
        PlaceFps();
        _mapHost.GuiInput += @event =>
        {
            _canvas.HandleGuiInput(@event);
            GetViewport().SetInputAsHandled();
        };
        _canvas.HoverChanged += text =>
        {
            var show = text != "—";
            _mapHover.Visible = show;
            if (!show)
                return;
            _mapHoverText.Text = text;
            PlaceMapHover();
        };

        _session.Changed += OnSessionChanged;
        _canvas.ShowMapView(_view);
        _canvas.Apply(new SessionNotice(true, false));
        if (loaded.CreatedDefault || loaded.Warnings.Count > 0) MarkChanged();
        if (_captureLayer is { } layer)
        {
            _simulation.RunCapture(layer, success =>
            {
                if (!success) GetTree().Quit(1);
                else _waitingForSolve = false;
            });
        }
        GD.Print($"Megablock ready. Blocks {_session.City.Placements.Count}, city {_session.City.Width}x{_session.City.Height}.");
    }

    public override void _Input(InputEvent @event)
    {
        // Wheel presses grab GUI mouse focus. The matching release does not always clear it,
        // so later scrolls go to that control and the map ignores them until the cursor moves.
        if (@event is InputEventMouseButton wheel
            && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown
            && _canvas.ContainsScreenPoint(wheel.GlobalPosition)
            && !_canvas.PointerOverValue(wheel.GlobalPosition)
            && !_mapsMenu.IsOpen)
        {
            if (wheel.Pressed)
                _canvas.ZoomAt(wheel.GlobalPosition, wheel.ButtonIndex == MouseButton.WheelUp);
            GetViewport().SetInputAsHandled();
            return;
        }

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
            {
                _session.TryRedo();
            }
            else
            {
                _session.TryUndo();
            }
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && _mapsMenu.CancelRename())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && _canvas.CloseJunctionMenu())
        {
            _session.UseSelect();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            if (_session.Tool == PaintTool.Select && (_canvas.CloseHydroMenu() || _canvas.CloseInfo()))
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            _session.UseSelect();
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

        if (key.Keycode == Key.S && key.CtrlPressed)
        {
            SaveGame();
            GetViewport().SetInputAsHandled();
            return;
        }

        var focus = GetViewport().GuiGetFocusOwner();
        if (focus is LineEdit or SpinBox)
            return;

        switch (key.Keycode)
        {
            case Key.Key1:
                _session.UseSelect();
                break;
            case Key.Key3:
                _session.UseMeasure();
                break;
            case Key.Key5:
                _session.UseStamp();
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest || _capturing || _leave == null) return;
        ConfirmLeave(() => GetTree().Quit());
    }

    private void OnSessionChanged(SessionNotice notice)
    {
        if (notice.RebuildCity)
        {
            _year.Text = _session.City.Year.ToString();
            RefreshCounts();
        }
        _canvas.Apply(notice);
        if (notice.Persist)
        {
            _simulation.CityEdited();
            MarkChanged();
        }
    }

    private void RefreshCounts()
    {
        var totals = _session.City.SourceTotals();
        _population.Text = totals.Residents.ToString("N0");
        _homes.Text = totals.Homes.ToString("N0");
        _jobs.Text = totals.Jobs.ToString("N0");
    }

    public override void _ExitTree()
    {
        _saves?.Dispose();
    }

    private void BuildSaveControls(VBoxContainer sidebar)
    {
        GetTree().AutoAcceptQuit = false;
        var bar = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End,
            CustomMinimumSize = new Vector2(0, 40),
        };
        sidebar.AddChild(bar);
        bar.AddThemeConstantOverride("separation", 12);
        _saveState = new Label { VerticalAlignment = VerticalAlignment.Center };
        _saveState.AddThemeFontSizeOverride("font_size", 15);
        bar.AddChild(_saveState);
        _save = UiKit.MakeButton("Save game");
        _save.FocusMode = FocusModeEnum.None;
        _save.CustomMinimumSize = new Vector2(114, 32);
        _save.TooltipText = "Save this map and view (Ctrl+S).";
        _save.Pressed += () => SaveGame();
        bar.AddChild(_save);

        _leave = new ConfirmationDialog { Title = "Unsaved changes", OkButtonText = "Save" };
        AddChild(_leave);
        _leave.AddButton("Discard", true, "discard");
        _leave.Confirmed += () => FinishLeaving(true);
        _leave.CustomAction += action =>
        {
            if (action != "discard") return;
            _leave.Hide();
            FinishLeaving(false);
        };
        _leave.Canceled += () => _afterLeave = null;
        _saveError = new AcceptDialog { Title = "Game files" };
        AddChild(_saveError);
    }

    private void MarkChanged()
    {
        _saves.MarkChanged();
        _saveState.Text = "Unsaved changes";
        _saveState.AddThemeColorOverride("font_color", UiKit.Accent);
    }

    private void ShowFileError(string message)
    {
        _saveError.DialogText = message;
        _saveError.PopupCentered();
    }

    private bool SaveGame()
    {
        if (_capturing) return false;
        try
        {
            var layers = _canvas.Layers.ToMask();
            var view = new EditorView(_canvas.CameraPosition.X, _canvas.CameraPosition.Y, _canvas.CameraZoom, layers, _view.UiScale);
            _saves.Save(_session, view);
            _saveState.Text = "Saved";
            _saveState.AddThemeColorOverride("font_color", UiKit.Muted);
            _session.SetStatus("Game saved.");
            return true;
        }
        catch (Exception ex)
        {
            ShowFileError("Could not save the game.\n" + ex.Message);
            return false;
        }
    }

    private void ConfirmLeave(Action action)
    {
        _simulation.PauseGrowth();
        if (_leave.Visible) return;
        if (!_saves.Dirty)
        {
            action();
            return;
        }
        _afterLeave = action;
        _leave.DialogText = $"Save changes to {_maps.Current.Name} before leaving?\nDiscard loses your unsaved changes.";
        _leave.PopupCentered();
    }

    private void FinishLeaving(bool save)
    {
        var next = _afterLeave;
        _afterLeave = null;
        if (next != null && (!save || SaveGame())) next();
    }

    private void ChangeMaps(Action action, bool leaving)
    {
        void Apply()
        {
            try
            {
                _saves.CheckUnchanged();
                action();
                if (leaving) OpenCurrentMap();
                else _saves.CatalogChanged();
            }
            catch (Exception ex) { ShowFileError(ex.Message); }
            _mapsMenu.Bind(_maps);
        }
        if (leaving) ConfirmLeave(Apply);
        else Apply();
    }

    private void CreateEmptyMap() => ChangeMaps(() =>
        _maps.CreateEmpty(_dataDirectory, _session.City.Width, _session.City.Height), true);

    private void OpenSavedMap(string id)
    {
        if (id != _maps.CurrentId)
            ChangeMaps(() => _maps.Activate(_dataDirectory, id), true);
    }

    private void RenameCurrentMap(string name) =>
        ChangeMaps(() => _maps.Rename(_dataDirectory, _maps.CurrentId, name), false);

    private void DeleteSavedMap(string id) => ChangeMaps(() =>
        _maps.Remove(_dataDirectory, id, _session.City.Width, _session.City.Height), id == _maps.CurrentId);

    private void OpenCurrentMap()
    {
        bool discard = _saves.Dirty;
        _saves.Dispose();
        _saves = new GameSaveSession(_dataDirectory, _maps);
        _saveState.Text = "";
        var (city, view, warnings) = ProjectStore.ReadOpenCity(_dataDirectory);
        _session.AdoptCity(city);
        _simulation.ResetMap();
        if (discard) _session.UseSelect();
        _year.Text = city.Year.ToString();
        _view = view;
        ApplyScale();
        DefaultReference();
        _canvas.ApplyLayers(_view.ShownLayers);
        _layers.Show(_view.ShownLayers);
        _canvas.ShowMapView(_view);
        if (warnings.Count > 0)
        {
            _session.SetStatus(string.Join(" ", warnings));
            MarkChanged();
        }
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
