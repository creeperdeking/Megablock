using Godot;

namespace Megablock;

public partial class Main : Control
{
    private EditorSession _session = null!;
    private SidePanel _panel = null!;
    private RoadPalette _roads = null!;
    private BlockPalette _blocks = null!;
    private WorldCanvas _canvas = null!;
    private SubViewport _mapViewport = null!;
    private SubViewport _blockViewport = null!;
    private SubViewportContainer _mapHost = null!;
    private SubViewportContainer _blockHost = null!;
    private SubViewport _trafficViewport = null!;
    private SubViewportContainer _trafficHost = null!;
    private readonly List<int> _tabIds = new();
    private TrafficPanel _trafficPanel = null!;
    private BehaviourPanel? _report;
    private TrafficStamp? _accessStamp;
    private Label _coords = null!;
    private PanelContainer _mapHover = null!;
    private Label _mapHoverText = null!;
    private Control _mapView = null!;
    private Label _year = null!;
    private Button _previousTurn = null!;
    private Button _nextTurn = null!;
    private CancellationTokenSource? _turnRequest;
    private EmploymentFeedback? _turnCache;
    private TurnSnapshot? _previewSnapshot;
    private Label _population = null!;
    private CityCensusPanel _census = null!;
    private MapSaveMenu _mapsMenu = null!;
    private MapCatalog _maps = null!;
    private MapLayersPanel _layers = null!;
    private VBoxContainer _mapFrame = null!;
    private VBoxContainer _trafficFrame = null!;
    private Control _trafficBody = null!;
    private HBoxContainer _cityHeader = null!;
    private bool _capturing;
    private int _captureFrame;
    private string? _capturePath;
    private TabContainer _tabs = null!;
    private EditorView _view = EditorView.Default;
    private string _dataDirectory = "";
    private int _tab;
    private GameSaveSession _saves = null!;
    private Label _saveState = null!;
    private Button _save = null!;
    private ConfirmationDialog _leave = null!;
    private AcceptDialog _saveError = null!;
    private Action? _afterLeave;
    private bool _closeRequested;

    public override void _EnterTree()
    {
        var args = OS.GetCmdlineUserArgs();
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index] != "--capture")
                continue;
            _capturing = true;
            _capturePath = args[index + 1];
            var window = GetWindow();
            window.Unfocusable = true;
            window.Mode = Window.ModeEnum.Windowed;
            window.Position = new Vector2I(-3200, -3200);
            window.Size = new Vector2I(1440, 900);
            return;
        }
    }

    public override void _Process(double delta)
    {
        if (!_capturing || _capturePath == null || _tabs == null)
            return;
        var window = GetWindow();
        window.Unfocusable = true;
        window.Mode = Window.ModeEnum.Windowed;
        window.Position = new Vector2I(-3200, -3200);
        _captureFrame++;
        if (_captureFrame == 4)
            _tabs.CurrentTab = _tabIds.IndexOf(EditorTab.Block);
        if (_captureFrame < 12)
            return;
        var image = GetViewport().GetTexture().GetImage();
        var path = _capturePath;
        _capturePath = null;
        image.SavePng(path);
        GetTree().Quit();
    }

    private void AddTab(Control page, int id, string title)
    {
        _tabs.AddChild(page);
        _tabs.SetTabTitle(_tabIds.Count, title);
        _tabIds.Add(id);
    }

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
        _maps = MapCatalog.Open(_dataDirectory);
        _saves = new GameSaveSession(_dataDirectory, _maps);
        var loaded = ProjectStore.Load(_dataDirectory);
        _session = loaded.Session;
        _view = loaded.View;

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

        _tabs = new TabContainer();
        _tabs.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _tabs.SizeFlagsVertical = SizeFlags.ExpandFill;
        margin.AddChild(_tabs);

        var mapColumns = new HBoxContainer();
        mapColumns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapColumns.SizeFlagsVertical = SizeFlags.ExpandFill;
        mapColumns.AddThemeConstantOverride("separation", 10);
        AddTab(mapColumns, EditorTab.Map, "Map");

        _mapFrame = new VBoxContainer();
        _mapFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mapFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
        _mapFrame.AddThemeConstantOverride("separation", 8);
        _census = new CityCensusPanel();
        mapColumns.AddChild(_census);
        _census.Bind(_session);
        mapColumns.AddChild(_mapFrame);

        var mapHeader = new HBoxContainer();
        mapHeader.AddThemeConstantOverride("separation", 12);
        mapHeader.CustomMinimumSize = new Vector2(0, 40);
        _cityHeader = mapHeader;
        _mapFrame.AddChild(mapHeader);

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

        _population = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _population.AddThemeFontSizeOverride("font_size", 22);
        _population.AddThemeColorOverride("font_color", new Color(0.97f, 0.95f, 0.88f));
        mapHeader.AddChild(_population);
        RefreshPopulation();

        var trailing = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        trailing.AddThemeConstantOverride("separation", 12);
        mapHeader.AddChild(trailing);

        _year = new Label
        {
            Text = _session.City.Year.ToString(),
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _year.AddThemeFontSizeOverride("font_size", 22);
        _year.AddThemeColorOverride("font_color", UiKit.Accent);
        trailing.AddChild(_year);

        _previousTurn = UiKit.MakeButton("Previous turn");
        _previousTurn.ClipText = false;
        _previousTurn.CustomMinimumSize = new Vector2(148, 36);
        _previousTurn.Pressed += () => LoadHistory(rewind: true);
        trailing.AddChild(_previousTurn);

        _nextTurn = UiKit.MakeButton("Next turn");
        _nextTurn.ClipText = false;
        _nextTurn.CustomMinimumSize = new Vector2(132, 36);
        _nextTurn.TooltipText = "Advance two years. Use Save game to keep the city and turn history after closing.";
        _nextTurn.Pressed += () => RunTurn(true);
        trailing.AddChild(_nextTurn);

        _mapView = new Control
        {
            MouseFilter = MouseFilterEnum.Stop,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _mapFrame.AddChild(_mapView);
        _mapsMenu.Attach(_mapView);

        _mapHost = new SubViewportContainer
        {
            Stretch = true,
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
        var tools = new InfrastructurePanel();
        tools.Bind(_session);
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
        }
        _mapView.Resized += () =>
        {
            PlaceTools();
            PlaceMapHover();
        };
        _mapHover.Resized += PlaceMapHover;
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

        var roadPictures = new RoadTextureCache(Path.Combine(_dataDirectory, "roads"));
        var blockPictures = new TemplateTextureCache(roadPictures);
        _blocks = new BlockPalette(blockPictures);
        _blocks.FitRequested+=()=>_canvas.FitBlocks();
        _census.LayerChanged+=layer=>_canvas?.ShowGrowth(layer);
        _blocks.Bind(_session);
        mapColumns.AddChild(_blocks);

        _trafficFrame = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _trafficFrame.AddThemeConstantOverride("separation", 8);
        AddTab(_trafficFrame, EditorTab.CitySimulation, "City simulation");

        var blockPage = new HBoxContainer();
        blockPage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        blockPage.SizeFlagsVertical = SizeFlags.ExpandFill;
        blockPage.AddThemeConstantOverride("separation", 10);
        AddTab(blockPage, EditorTab.Block, "Block editor");

        var panelWrap = new PanelContainer
        {
            CustomMinimumSize = new Vector2(380, 0),
        };
        panelWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        panelWrap.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        blockPage.AddChild(panelWrap);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        panelWrap.AddChild(scroll);

        _panel = new SidePanel { Session = _session, Textures = blockPictures };
        _panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_panel);

        var blockColumn = new VBoxContainer();
        blockColumn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        blockColumn.SizeFlagsVertical = SizeFlags.ExpandFill;
        blockColumn.AddThemeConstantOverride("separation", 6);
        blockPage.AddChild(blockColumn);

        var blockFrame = new Control();
        blockFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        blockFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
        blockColumn.AddChild(blockFrame);

        _blockHost = new SubViewportContainer
        {
            Stretch = true,
            MouseFilter = MouseFilterEnum.Stop,
            FocusMode = FocusModeEnum.None,
        };
        _blockHost.SetAnchorsPreset(LayoutPreset.FullRect);
        blockFrame.AddChild(_blockHost);
        _blockViewport = new SubViewport
        {
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible,
        };
        _blockHost.AddChild(_blockViewport);

        _coords = new Label { Text = "—", CustomMinimumSize = new Vector2(120, 0) };
        _coords.AddThemeColorOverride("font_color", UiKit.Accent);
        blockColumn.AddChild(_coords);

        AddTab(new RoadEditor(_dataDirectory), EditorTab.Road, "Road editor");
        AddTab(new ZoneEditor(_dataDirectory), EditorTab.Zone, "Zone editor");

        _trafficBody = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _trafficBody.AddThemeConstantOverride("separation", 8);
        _trafficFrame.AddChild(_trafficBody);
        _trafficPanel = new TrafficPanel();
        _trafficPanel.Bind(_session.City.Traffic, MarkChanged);
        _trafficBody.AddChild(_trafficPanel);
        _trafficHost = new SubViewportContainer
        {
            Stretch = true,
            MouseFilter = MouseFilterEnum.Stop,
            FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _trafficBody.AddChild(_trafficHost);
        _trafficViewport = new SubViewport
        {
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible,
        };
        _trafficHost.AddChild(_trafficViewport);

        _canvas = new WorldCanvas
        {
            Session = _session,
            Textures = blockPictures,
            RoadTextures = roadPictures,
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
        PlaceLayers();
        var compass = new MapCompass { ZIndex = 6 };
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
        _tabs.TabChanged += index =>
        {
            var previous = _tab;
            _tab = _tabIds[(int)index];
            if (!EditorTab.ShowsCity(_tab))
                _mapsMenu.Dismiss();
            PlaceCityHeader();
            if (previous == EditorTab.Zone && _tab != EditorTab.Zone)
                _session.RefreshZonePopulation(_saves.Zones());
            if (previous==EditorTab.Road && _tab!=EditorTab.Road &&
                _session.Library.UpdateRoads(_saves.Roads()))
            {
                TemplateMath.RecomputeAll(_session.Library);
                MarkChanged();
                ClearAccess();
            }
            if (EditorTab.ShowsCity(_tab))
                ShowCanvas(true);
            else if (_tab == EditorTab.Block)
                ShowCanvas(false);
            else
                _canvas.SetProcess(false);
            if (_tab != EditorTab.Road)
                _roads.Reload();
            if (_tab == EditorTab.Block)
                _roads.ReloadZones();
            if (_tab == EditorTab.Map)
                _blocks.Reload();
        };
        void Forward(InputEvent @event)
        {
            _canvas.HandleGuiInput(@event);
            GetViewport().SetInputAsHandled();
        }
        _mapHost.GuiInput += Forward;
        _blockHost.GuiInput += Forward;
        _trafficHost.GuiInput += Forward;
        _canvas.HoverChanged += text =>
        {
            if (_coords != null)
                _coords.Text = text;
            if (_mapHover == null || _mapHoverText == null)
                return;
            var show = _session.Mode == EditorMode.City && text != "—";
            _mapHover.Visible = show;
            if (!show)
                return;
            _mapHoverText.Text = text;
            PlaceMapHover();
        };
        _trafficPanel.Access.FeedbackRequested += () => RunTurn(false);
        _trafficPanel.Access.ReportRequested += (turn,preview) =>
        {
            _report = new BehaviourPanel();
            AddChild(_report);
            _report.Open(turn,preview,CloseReport);
        };
        _trafficPanel.Access.SavedRequested += () => LoadHistory(rewind: false);
        _trafficPanel.Access.HiringChanged += ClearAccess;
        _trafficPanel.Access.ResetHiring();
        _trafficPanel.Access.StockAt = i => _session.City.Placements[i].Stock;
        _trafficPanel.Access.EditStock += (id,h,o,w,a,skills) =>
        {
            _session.SetStock(id,h,o,w,a,skills);
            ClearAccess();
            RunTurn(false);
        };
        _trafficPanel.Access.FitRequested += _canvas.FitAccess;
        _trafficPanel.Access.FocusPressureRequested += _canvas.FocusPressure;
        _trafficPanel.Access.Changed += UpdateAccessMap;
        _trafficPanel.SettingsChanged += ClearAccess;
        _canvas.AccessHover += _trafficPanel.Access.Hover;
        _canvas.AccessLinkChosen += _trafficPanel.Access.SelectLink;
        _canvas.ParcelChosen += _trafficPanel.Access.SelectBlock;

        _roads = new RoadPalette(_dataDirectory);
        _roads.Bind(_session);
        _roads.PicturesReady = () => _canvas.RedrawBlock();
        blockPage.AddChild(_roads);

        BuildSaveControls();
        _session.Changed += OnSessionChanged;
        _panel.Apply(new SessionNotice(true, false, false, true));
        var tabIndex = _tabIds.IndexOf(_view.Tab);
        if (EditorTab.ShowsCity(_view.Tab) && _view.HasMapCamera)
            _canvas.RestoreMapView(new Vector2(_view.MapX!.Value, _view.MapY!.Value), _view.MapZoom!.Value);
        if (tabIndex <= 0)
            ShowCanvas(true);
        else
            _tabs.CurrentTab = tabIndex;
        if (loaded.CreatedDefault || loaded.Warnings.Count > 0) MarkChanged();
        RefreshHistory();
        GD.Print($"Megablock ready. Templates {_session.Library.Count}, city {_session.City.Width}x{_session.City.Height}, lattice corners {_session.City.Lattice.CornerWidth}x{_session.City.Lattice.CornerHeight}.");
    }

    private void CloseReport()
    {
        _report?.QueueFree();
        _report=null;
    }

    public override void _Input(InputEvent @event)
    {
        if (_report!=null)
        {
            if (@event is InputEventKey { Pressed:true, Keycode:Key.Escape })
            {
                CloseReport();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        // Wheel presses grab GUI mouse focus. The matching release does not always clear it,
        // so later scrolls go to that control and the map ignores them until the cursor moves.
        if (@event is InputEventMouseButton wheel
            && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown
            && (EditorTab.ShowsCity(_tab) || _tab == EditorTab.Block)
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
                if (!(_tab == EditorTab.CitySimulation && _trafficPanel.TryRedoCurves()))
                    _session.TryRedo();
            }
            else if (!(_tab == EditorTab.CitySimulation && _trafficPanel.TryUndoCurves()))
            {
                _session.TryUndo();
            }
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && _panel != null && _panel.CancelRename())
        {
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
            if (_tab == EditorTab.Map)
                _session.UseSelect();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && _tab == EditorTab.Map)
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

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }
            && (_session.HasRoadOrigin || _session.HasSurveyOrigin || _canvas.IsPlacingZone || _session.HasMeasure || _session.HasTraceOrigin || _session.HasDamOrigin || _session.HasAreaOrigin))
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
            else if (_session.HasTraceOrigin || _session.HasDamOrigin)
            {
                _session.CancelTrace();
            }
            else if (_session.HasAreaOrigin)
            {
                _session.CancelArea();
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
        if (_report!=null) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        if (_tab is not (EditorTab.Map or EditorTab.Block) && !(key.Keycode == Key.S && key.CtrlPressed))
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
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest || _capturing || _leave == null) return;
        if (_turnRequest != null)
        {
            _closeRequested = true;
            _turnRequest.Cancel();
            return;
        }
        ConfirmLeave(() => GetTree().Quit());
    }

    private void ShowCanvas(bool city)
    {
        var traffic = city && _tab == EditorTab.CitySimulation;
        var viewport = !city ? _blockViewport : traffic ? _trafficViewport : _mapViewport;
        var host = !city ? _blockHost : traffic ? _trafficHost : _mapHost;
        if (_canvas.GetParent() != viewport)
        {
            _canvas.GetParent()?.RemoveChild(_canvas);
            viewport.AddChild(_canvas);
        }

        _canvas.Host = host;
        _canvas.SetProcess(true);
        _canvas.UseView(city);
        _canvas.ShowTraffic = traffic;
    }

    private void UpdateAccessMap() => _canvas.SetAccess(_trafficPanel.Access.Map);

    private void ClearAccess()
    {
        _turnRequest?.Cancel();
        _previewSnapshot = null;
        _accessStamp = null;
        _trafficPanel.Access.InvalidatePlan();
    }

    private void InvalidateChangedPlan()
    {
        if (_accessStamp is { } access && access != TrafficStamp.Capture(_session.City, _session.Library, _session.City.Traffic))
            ClearAccess();
    }

    private void OnSessionChanged(SessionNotice notice)
    {
        if (notice.Persist) _session.City.Reconcile(_session.Library);
        RefreshPopulation();
        _panel.Apply(notice);
        _canvas.Apply(notice);
        InvalidateChangedPlan();
        if (notice.Persist) MarkChanged();
    }

    /// <summary>Three leading figures stay. The rest of the count is rounded.</summary>
    internal static string FormatCount(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0d)
            return "0";
        var magnitude = Math.Abs(value);
        var figures = (int)Math.Floor(Math.Log10(magnitude)) + 1;
        var scale = Math.Pow(10, figures - 3);
        var rounded = Math.Round(value / scale, MidpointRounding.AwayFromZero) * scale;
        magnitude = Math.Abs(rounded);
        if (magnitude == 0d)
            return "0";
        if (magnitude >= 100d)
            return rounded.ToString("N0");
        var decimals = Math.Max(0, 3 - ((int)Math.Floor(Math.Log10(magnitude)) + 1));
        return rounded.ToString("N" + decimals);
    }

    private void RefreshPopulation()
    {
        var population = _session.City.SumPlacements(_session.Library).PopulationCapacity;
        _population.Text = $"pop: {FormatCount(population)}";
        _census?.Refresh();
    }

    public override void _ExitTree()
    {
        _turnRequest?.Cancel();
        _saves?.Dispose();
    }

    private void RefreshHistory()
    {
        var city = _session.City;
        bool available = _saves.History.Available(city);
        _previousTurn.Text = "Previous turn";
        _previousTurn.Disabled = !available || _turnRequest != null;
        _save.Disabled = _turnRequest != null;
        if (_closeRequested && _turnRequest == null)
        {
            _closeRequested = false;
            ConfirmLeave(() => GetTree().Quit());
        }
        _previousTurn.TooltipText = available
            ? $"Restore {city.PreviousTurn!.Year} including the edits made before Next turn. Replaces later edits and clears editor undo."
            : city.PreviousTurn == null ? "Advance a turn to enable rewind." : "This map's turn archive is missing or invalid.";
        _trafficPanel.Access.SavedYear(available ? city.Year : null);
    }

    private void WaitingForSave()
    {
        const string message = "Waiting for access to the save file. Retrying automatically…";
        _census.ShowMessage(message);
        _trafficPanel.Access.HistoryStatus(message);
    }

    private async void LoadHistory(bool rewind)
    {
        if (_turnRequest != null) return;
        var history = _saves.History;
        var city = _session.City;
        var panel = _trafficPanel.Access;
        if (!history.Available(city)) { RefreshHistory(); return; }
        using var request = new CancellationTokenSource();
        _turnRequest = request;
        _save.Disabled = true;
        _nextTurn.Text = "Cancel";
        _previousTurn.Disabled = true;
        string? failure = null;
        bool restored = false;
        try
        {
            _session.EndStroke();
            _previewSnapshot = null;
            _accessStamp = null;
            panel.BeginFeedback(false);
            if (rewind)
            {
                _previousTurn.Text = $"Restoring {city.PreviousTurn!.Year}…";
                panel.HistoryStatus(_previousTurn.Text);
                city = await history.PreviousAsync(_session, request.Token, WaitingForSave);
                restored = true;
                MarkChanged();
                BindCurrentCity(city);
            }
            if (city.PreviousTurn is not { } link)
            {
                panel.InvalidatePlan();
                return;
            }
            panel.HistoryStatus($"Reading {city.Year} results…");
            _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
            var report = await Task.Run(() => history.ReadReport(link, request.Token), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!IsInsideTree() || _session.City != city) return;
            if (!report.ArchivedBlocks!.SequenceEqual(city.Placements.Select(p => p.Stock!.Id)))
            {
                panel.HistoryStatus($"The block layout has changed since {city.Year}. Preview the edited city to see its results.");
                return;
            }
            panel.ShowFeedback(report, city.Year);
            if (_tab == EditorTab.CitySimulation) _canvas.FitAccess();
        }
        catch (OperationCanceledException)
        {
            failure = restored ? $"Restored {city.Year}. Loading the report was cancelled." : "Cancelled.";
        }
        catch (Exception ex)
        {
            failure = (restored ? $"Restored {city.Year}. " : "") + ex.Message;
            GD.PushError(ex.ToString());
        }
        finally
        {
            _turnRequest = null;
            if (IsInsideTree())
            {
                _nextTurn.Text = "Next turn";
                RefreshHistory();
                panel.EndFeedback(failure);
                if (failure != null && city == _session.City) _census.ShowMessage(failure);
            }
        }
    }

    private async void RunTurn(bool advance)
    {
        if (_turnRequest != null)
        {
            _turnRequest.Cancel();
            return;
        }
        var panel = _trafficPanel.Access;
        var city = _session.City;
        var (networkMode, fractional) = panel.HiringChoice;
        using var request = new CancellationTokenSource();
        _turnRequest = request;
        _save.Disabled = true;
        _nextTurn.Text = "Cancel";
        _previousTurn.Disabled = true;
        string? failure = null;
        try
        {
            panel.BeginFeedback(advance);
            var input = advance && _previewSnapshot?.Current(city, _session.Library) == true
                ? _previewSnapshot : new TurnSnapshot(city, _session.Library);
            _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
            var cache = _turnCache;
            bool reuse=input==_previewSnapshot && cache!=null &&
                cache.NetworkMode==networkMode && cache.Fractional==fractional;
            EmploymentFeedback Calculate() => input.CalculateTurn(cache,request.Token,(networkMode,fractional));

            var profile=!reuse && OS.GetCmdlineUserArgs().Contains("--profile-turn") ? new SimulationProfile() : null;
            EmploymentFeedback feedback;
            try
            {
                feedback=reuse ? cache! : await Task.Run(
                    () => profile==null ? Calculate() : profile.Measure(Calculate),request.Token);
            }
            finally
            {
                if (profile!=null) GD.Print(profile.ToString());
            }
            request.Token.ThrowIfCancellationRequested();
            if (!IsInsideTree()) return;
            if (!input.Current(_session.City, _session.Library))
            {
                failure = "The city changed. Discarded the calculation.";
                return;
            }
            if (advance)
            {
                panel.HistoryStatus($"Preparing {city.Year} and the turn results…");
                if (!await _saves.History.AdvanceAsync(_session, input, feedback, request.Token, WaitingForSave))
                {
                    failure = "The city changed. The turn has not advanced.";
                    return;
                }
                MarkChanged();
                _canvas.Apply(new SessionNotice(false,true,false,false));
                _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
                InvalidateChangedPlan();
                _year.Text = city.Year.ToString();
                RefreshPopulation();
            }
            _turnCache = feedback;
            _previewSnapshot = advance ? null : input;
            panel.ShowFeedback(feedback, advance ? city.Year : null);
            if (_tab == EditorTab.CitySimulation) _canvas.FitAccess();
        }
        catch (OperationCanceledException) { failure = "Cancelled. The turn has not advanced."; }
        catch (Exception ex) { failure = ex.Message; GD.PushError(ex.ToString()); }
        finally
        {
            _turnRequest = null;
            if (IsInsideTree())
            {
                _nextTurn.Text = "Next turn";
                RefreshHistory();
                panel.EndFeedback(failure);
                if (failure != null && city == _session.City) _census.ShowMessage(failure);
            }
        }
    }

    private void PlaceCityHeader()
    {
        if (_cityHeader == null || _mapFrame == null || _trafficFrame == null)
            return;
        var onTraffic = _tab == EditorTab.CitySimulation;
        var frame = onTraffic ? _trafficFrame : _mapFrame;
        if (_cityHeader.GetParent() != frame)
        {
            _cityHeader.GetParent()?.RemoveChild(_cityHeader);
            frame.AddChild(_cityHeader);
            frame.MoveChild(_cityHeader, 0);
        }

        var host = onTraffic ? _trafficBody : _mapView;
        if (host != null)
            _mapsMenu.UseHost(host);
    }

    private void BuildSaveControls()
    {
        GetTree().AutoAcceptQuit = false;
        var bar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End, ZIndex = 8 };
        AddChild(bar);
        bar.SetAnchorsPreset(LayoutPreset.TopRight);
        bar.OffsetLeft = -266;
        bar.OffsetRight = -10;
        bar.OffsetTop = 9;
        bar.OffsetBottom = 42;
        bar.AddThemeConstantOverride("separation", 12);
        _saveState = new Label { VerticalAlignment = VerticalAlignment.Center };
        _saveState.AddThemeFontSizeOverride("font_size", 15);
        bar.AddChild(_saveState);
        _save = UiKit.MakeButton("Save game");
        _save.FocusMode = FocusModeEnum.None;
        _save.CustomMinimumSize = new Vector2(114, 32);
        _save.TooltipText = "Save this map, block templates, turn history and view (Ctrl+S).";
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
        if (_capturing || _turnRequest != null) return false;
        try
        {
            _session.EndStroke();
            var layers = _canvas.Layers.ToMask();
            var view = EditorTab.ShowsCity(_tab)
                ? new EditorView(_tab, _canvas.CameraPosition.X, _canvas.CameraPosition.Y, _canvas.CameraZoom, layers)
                : new EditorView(_tab, null, null, null, layers);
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
        if (_leave.Visible) return;
        _session.EndStroke();
        if (!_saves.Dirty)
        {
            action();
            return;
        }
        _afterLeave = action;
        _leave.DialogText = $"Save changes to {_maps.Current.Name} before leaving?\nDiscard also removes unsaved turns and block edits.";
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
        if (_turnRequest != null)
        {
            ShowFileError("Finish or cancel the current calculation before changing maps.");
            return;
        }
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
        ClearAccess();
        bool discard = _saves.Dirty;
        _saves.Dispose();
        _saves = new GameSaveSession(_dataDirectory, _maps);
        _saveState.Text = "";
        IReadOnlyList<string> warnings;
        if (discard)
        {
            var loaded = ProjectStore.Load(_dataDirectory);
            _session.AdoptProject(loaded.Session);
            _view = loaded.View;
            warnings = loaded.Warnings;
        }
        else
        {
            var loaded = ProjectStore.ReadOpenCity(_dataDirectory, _session.Library);
            _session.AdoptCity(loaded.City);
            _view = loaded.View;
            warnings = loaded.Warnings;
        }
        BindCurrentCity(_session.City);
        _canvas.ApplyLayers(_view.ShownLayers);
        _layers.Show(_view.ShownLayers);
        _canvas.ShowMapView(_view);
        if (warnings.Count > 0)
        {
            _session.SetStatus(string.Join(" ", warnings));
            MarkChanged();
        }
    }

    private void BindCurrentCity(CityDocument city)
    {
        _turnCache = null;
        _trafficPanel.Access.ResetHiring();
        _year.Text = city.Year.ToString();
        RefreshPopulation();
        _trafficPanel.Bind(city.Traffic, MarkChanged);
        _canvas.Apply(new SessionNotice(false, true, false, true));
        InvalidateChangedPlan();
        RefreshHistory();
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
