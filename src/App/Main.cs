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
    private int _trafficTab = -1;
    private TrafficPanel _trafficPanel = null!;
    private TrafficDemandResult? _trafficResult;
    private TrafficStamp? _accessStamp;
    private TrafficReport? _dynamic;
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
    private bool _rememberView;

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
            _tabs.CurrentTab = 1;
        if (_captureFrame < 12)
            return;
        var image = GetViewport().GetTexture().GetImage();
        var path = _capturePath;
        _capturePath = null;
        image.SavePng(path);
        GetTree().Quit();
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
        var loaded = ProjectStore.Load(_dataDirectory);
        _session = loaded.Session;
        _view = loaded.View;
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

        _tabs = new TabContainer();
        _tabs.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _tabs.SizeFlagsVertical = SizeFlags.ExpandFill;
        margin.AddChild(_tabs);

        var mapColumns = new HBoxContainer();
        mapColumns.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapColumns.SizeFlagsVertical = SizeFlags.ExpandFill;
        mapColumns.AddThemeConstantOverride("separation", 10);
        _tabs.AddChild(mapColumns);
        _tabs.SetTabTitle(0, "Map");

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
        _previousTurn.TooltipText = "No earlier city snapshot is available.";
        _previousTurn.Disabled = true;
        trailing.AddChild(_previousTurn);

        _nextTurn = UiKit.MakeButton("Next turn");
        _nextTurn.ClipText = false;
        _nextTurn.CustomMinimumSize = new Vector2(132, 36);
        _nextTurn.TooltipText = "Advance two years and save employment using the hiring option in Job access. Workers too far from every compatible job leave. Ends editor undo history.";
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
        _blocks.Bind(_session);
        mapColumns.AddChild(_blocks);

        var blockPage = new HBoxContainer();
        blockPage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        blockPage.SizeFlagsVertical = SizeFlags.ExpandFill;
        blockPage.AddThemeConstantOverride("separation", 10);
        _tabs.AddChild(blockPage);
        _tabs.SetTabTitle(1, "Block editor");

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

        var roadEditor = new RoadEditor(_dataDirectory);
        _tabs.AddChild(roadEditor);
        _tabs.SetTabTitle(2, "Road editor");

        var zoneEditor = new ZoneEditor(_dataDirectory);
        _tabs.AddChild(zoneEditor);
        _tabs.SetTabTitle(3, "Zone editor");
        var zoneTab = zoneEditor.GetIndex();

        _trafficFrame = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _trafficFrame.AddThemeConstantOverride("separation", 8);
        _tabs.AddChild(_trafficFrame);
        _trafficTab = _trafficFrame.GetIndex();
        _tabs.SetTabTitle(_trafficTab, "Traffic simulation");
        _trafficBody = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _trafficBody.AddThemeConstantOverride("separation", 8);
        _trafficFrame.AddChild(_trafficBody);
        _trafficPanel = new TrafficPanel();
        _trafficPanel.Bind(_session.City.Traffic, Persist);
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
        var junctions = new HighwayJunctionMenu();
        junctions.Chosen += (x, y, kind) => _session.SetHighwayJunction(x, y, kind);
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
        _layers.Changed += Persist;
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
        _tabs.TabChanged += tab =>
        {
            var previous = _tab;
            _tab = (int)tab;
            if (_tab != 0 && _tab != _trafficTab)
                _mapsMenu.Dismiss();
            PlaceCityHeader();
            if (previous == zoneTab && _tab != zoneTab)
                _session.RefreshZonePopulation(ZoneStore.ReadAll(Path.Combine(_dataDirectory, "zones")));
            if (_tab == 0 || _tab == _trafficTab)
                ShowCanvas(true);
            else if (_tab == 1)
                ShowCanvas(false);
            else
                _canvas.SetProcess(false);
            if (_tab != 2)
                _roads.Reload();
            if (_tab == 1)
                _roads.ReloadZones();
            if (_tab == 0)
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
        _trafficPanel.CalculateRequested += CalculateTraffic;
        _trafficPanel.Access.CalculateRequested += CalculateAccess;
        _trafficPanel.Access.FeedbackRequested += () => RunTurn(false);
        _trafficPanel.Access.AveragingRequested += () => RunTurn(false, adaptive:true);
        _trafficPanel.Access.HiringChanged += ClearAccess;
        _trafficPanel.Access.RestoreHiring(_session.City.LastTurn);
        _trafficPanel.Access.StockAt = i => _session.City.Placements[i].Stock;
        _trafficPanel.Access.EditStock += (id,h,o,w,a,skills) =>
        {
            _session.SetStock(id,h,o,w,a,skills);
            ClearAccess();
            CalculateAccess();
        };
        _trafficPanel.Access.FitRequested += _canvas.FitAccess;
        _trafficPanel.Access.Changed += UpdateAccessMap;
        _trafficPanel.AccessChanged += UpdateAccessMap;
        _canvas.AccessHover += _trafficPanel.Access.Hover;
        _canvas.AccessLinkChosen += _trafficPanel.Access.SelectLink;
        _trafficPanel.DynamicRequested += RunWeekday;
        _trafficPanel.OverlayChanged += () =>
        {
            _canvas.SetTrafficView(_trafficPanel.Step, _trafficPanel.Overlay);
            RefreshTrafficStatus();
        };
        _canvas.ParcelChosen += index =>
        {
            if (_trafficPanel.Planning) _trafficPanel.Access.SelectBlock(index);
            else ShowTrafficBlock(index);
        };
        _canvas.HoverChanged += text =>
        {
            if (_tab == _trafficTab)
                _trafficPanel.ShowRoad(text.StartsWith("Assigned demand") || text.StartsWith("Intersection") ? text : "");
        };

        _roads = new RoadPalette(_dataDirectory);
        _roads.Bind(_session);
        _roads.PicturesReady = () => _canvas.RedrawBlock();
        blockPage.AddChild(_roads);

        _session.Changed += OnSessionChanged;
        _panel.Apply(new SessionNotice(true, false, false, true));
        var tab = Math.Clamp(_view.Tab, 0, _tabs.GetTabCount() - 1);
        if ((tab == 0 || tab == _trafficTab) && _view.HasMapCamera)
            _canvas.RestoreMapView(new Vector2(_view.MapX!.Value, _view.MapY!.Value), _view.MapZoom!.Value);
        if (tab == 0)
            ShowCanvas(true);
        else
            _tabs.CurrentTab = tab;
        _rememberView = true;
        GD.Print($"Megablock ready. Templates {_session.Library.Count}, city {_session.City.Width}x{_session.City.Height}, lattice corners {_session.City.Lattice.CornerWidth}x{_session.City.Lattice.CornerHeight}.");
    }

    public override void _Input(InputEvent @event)
    {
        // Wheel presses grab GUI mouse focus. The matching release does not always clear it,
        // so later scrolls go to that control and the map ignores them until the cursor moves.
        if (@event is InputEventMouseButton wheel
            && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown
            && (_tab <= 1 || _tab == _trafficTab)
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
                if (!(_tab == _trafficTab && _trafficPanel.TryRedoCurves()))
                    _session.TryRedo();
            }
            else if (!(_tab == _trafficTab && _trafficPanel.TryUndoCurves()))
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
            if (_tab == 0)
                _session.UseSelect();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && _tab == 0)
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
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        if (_tab > 1 && !(key.Keycode == Key.S && key.CtrlPressed))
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
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && !_capturing && _session != null)
        {
            _session.EndStroke();
            Persist();
        }
    }

    private void ShowCanvas(bool city)
    {
        var traffic = city && _tab == _trafficTab;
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

    private int _dynamicGate;
    private TrafficReport? _pendingDynamic;

    private void UpdateAccessMap() =>
        _canvas.SetAccess(_trafficPanel.Planning, _trafficPanel.Access.Map);

    private void CalculateAccess()
    {
        var city = _session.City;
        _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
        _trafficPanel.Access.Calculate(TrafficDemand.CaptureParcels(city, _session.Library), city.Traffic.Snapshot());
    }

    private void ClearAccess()
    {
        _turnRequest?.Cancel();
        _previewSnapshot = null;
        _accessStamp = null;
        _trafficPanel.Access.InvalidatePlan();
    }

    private void CalculateTraffic()
    {
        if (Volatile.Read(ref _dynamicGate) != 0)
            return;
        _trafficResult = TrafficDemand.Compile(_session.City, _session.Library);
        _dynamic = null;
        _canvas.SetTraffic(_trafficResult);
        _canvas.SetTrafficView(_trafficPanel.Step, _trafficPanel.Overlay);
        _trafficPanel.ShowBlock("Click a block to see where its workers and shoppers go. The brightest road is the free-flow route to its largest workplace in another block.");
        RefreshTrafficStatus();
    }

    private void ShowTrafficBlock(int index)
    {
        if (_trafficResult == null || index < 0 || index >= _trafficResult.Blocks.Length)
            return;
        _trafficPanel.ShowBlock(TrafficText.Block(_trafficResult, index));
        var remote = default((int Destination, double Workers));
        foreach (var trip in _trafficResult.Blocks[index].Workplaces)
        {
            if (trip.Destination == index)
                continue;
            remote = trip;
            break;
        }

        var edges = remote.Workers > 0
            ? _trafficResult.Path(index, remote.Destination, returning: false)
            : Array.Empty<int>();
        _canvas.ShowRoute(index, edges);
    }

    private void RefreshTrafficStatus()
    {
        if (_trafficPanel == null)
            return;
        if (_accessStamp is { } access && access != TrafficStamp.Capture(_session.City, _session.Library, _session.City.Traffic))
            ClearAccess();
        if (_trafficResult == null)
        {
            _trafficPanel.SetStatus("Calculate traffic to assign weekday demand for this city.");
            return;
        }

        var stamp = TrafficStamp.Capture(_session.City, _session.Library, _session.City.Traffic);
        var stale = stamp != _trafficResult.Stamp;
        if (_dynamic != null && (stale || _dynamic.Stamp != _trafficResult.Stamp))
        {
            _dynamic = null;
            _canvas.SetDynamic(null);
        }

        var peak = 0d;
        foreach (var volume in _trafficResult.Volumes)
            peak = Math.Max(peak, volume.VehiclesPerHour(_trafficPanel.Step, _session.City.Traffic));
        var status = TrafficText.Summary(_trafficResult) + $" Peak this interval {peak:N0} veh/h.";
        if (stale)
            status += " Out of date — calculate again.";
        else if (_dynamic?.Activity is { } day)
        {
            var f = day.Total;
            var end = day.End;
            status = $"Weekday from empty roads · {_dynamic.StepSeconds:0.##} s step · {_dynamic.ElapsedSeconds:0.0} s elapsed\n"
                + $"Outbound {f.Offered:N0} · at activities {f.Arrived:N0}\n"
                + $"Returns released {f.Released:N0} · admitted {f.BackAdmitted:N0} · home {f.Home:N0}\n"
                + $"Midnight queues (out/back) {end.OutQueue:N1} / {end.BackQueue:N1} · on roads {end.OutRoad:N1} / {end.BackRoad:N1}\n"
                + $"Parked {end.Parked:N1} · unassigned {end.Unassigned:G2} · unpaid requests {end.Unpaid:N1} · prior day excluded {f.Prior:N1}";
            if (end.Live > 0 && end.Live < 0.05)
                status += $"\nResidual live stock {end.Live:G3} vehicles.";
            if (end.OutRoad + end.BackRoad > 0.005 * f.Offered || end.OutQueue + end.BackQueue > 0.001 * f.Offered)
                status += "\nSignificant traffic remains at midnight.";
        }
        else if (_trafficPanel.Overlay is TrafficOverlay.DynamicFlow or TrafficOverlay.DynamicOccupancy)
            status += " Run the representative weekday to fill this view.";
        _trafficPanel.SetStatus(status);
    }

    private void RunWeekday()
    {
        if (_trafficResult == null)
        {
            _trafficPanel.SetStatus("Calculate traffic before running the representative weekday.");
            return;
        }

        var stamp = TrafficStamp.Capture(_session.City, _session.Library, _session.City.Traffic);
        if (stamp != _trafficResult.Stamp)
        {
            _trafficPanel.SetStatus("This assignment is out of date — calculate again before running the weekday.");
            return;
        }

        if (Interlocked.Exchange(ref _dynamicGate, 1) != 0)
            return;

        var demand = _trafficResult;
        var settings = _session.City.Traffic.Snapshot();
        var progress = new DynamicProgress();
        _trafficPanel.BeginRun(progress);
        _trafficPanel.SetStatus("Running weekday from midnight with empty roads. Returns require activity arrivals.");
        Task.Run(() =>
        {
            TrafficReport report;
            try
            {
                report = TrafficSimulation.Run(demand, settings, progress, mode: TrafficMode.ActivityDay);
            }
            catch (Exception ex)
            {
                report = new TrafficReport { Stamp = stamp, Failed = true, Failure = ex.Message };
            }

            _pendingDynamic = report;
            Callable.From(FinishWeekday).CallDeferred();
        });
    }

    private void FinishWeekday()
    {
        var report = _pendingDynamic;
        _pendingDynamic = null;
        Volatile.Write(ref _dynamicGate, 0);
        _trafficPanel.EndRun();
        if (report == null)
            return;
        if (report.Cancelled || report.Failed)
        {
            _dynamic = null;
            _canvas.SetDynamic(null);
            _trafficPanel.SetStatus(report.Cancelled ? "Weekday cancelled." : report.Failure);
            return;
        }

        var stamp = TrafficStamp.Capture(_session.City, _session.Library, _session.City.Traffic);
        if (stamp != report.Stamp || report.Mode != TrafficMode.ActivityDay || report.CompletedBins != TrafficSettings.Steps)
        {
            _trafficPanel.SetStatus("The weekday finished after the city changed, so it was discarded.");
            return;
        }

        _dynamic = report;
        _canvas.SetDynamic(report);
        RefreshTrafficStatus();
    }

    private void OnSessionChanged(SessionNotice notice)
    {
        if (notice.Persist) _session.City.Reconcile(_session.Library);
        RefreshPopulation();
        _panel.Apply(notice);
        _canvas.Apply(notice);
        RefreshTrafficStatus();
        if (notice.Persist)
            Persist();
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

    public override void _ExitTree() => _turnRequest?.Cancel();

    private async void RunTurn(bool advance, bool adaptive = false)
    {
        if (_turnRequest != null)
        {
            _turnRequest.Cancel();
            return;
        }
        var panel = _trafficPanel.Access;
        var city = _session.City;
        bool fractional = !adaptive && panel.Fractional;
        bool shadowPricing = !adaptive && panel.ShadowPricing;
        using var request = new CancellationTokenSource();
        _turnRequest = request;
        _nextTurn.Text = "Cancel";
        string? failure = null;
        try
        {
            panel.BeginFeedback(advance,adaptive);
            var input = advance && _previewSnapshot?.Current(city, _session.Library) == true
                ? _previewSnapshot : new TurnSnapshot(city, _session.Library);
            _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
            var cache = _turnCache;
            var feedback = input == _previewSnapshot && cache != null &&
                cache.Fractional == fractional && cache.ShadowPricing == shadowPricing ? cache :
                await Task.Run(() => adaptive ? input.TestAveraging(cache,request.Token) :
                    input.Calculate(cache, request.Token, fractional, shadowPricing), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!IsInsideTree()) return;
            if (!input.Current(_session.City, _session.Library))
            {
                failure = "The city changed. Discarded the calculation.";
                return;
            }
            if (advance)
            {
                if (!input.Commit(_session, feedback)) return;
                _accessStamp = TrafficStamp.Capture(city, _session.Library, city.Traffic);
                RefreshTrafficStatus();
                _year.Text = city.Year.ToString();
                RefreshPopulation();
                Persist();
            }
            _turnCache = feedback;
            _previewSnapshot = advance || adaptive ? null : input;
            panel.ShowFeedback(feedback, advance ? city.Year : null);
            if (_trafficPanel.Planning && _tab == _trafficTab) _canvas.FitAccess();
        }
        catch (OperationCanceledException) { failure = "Cancelled. The turn has not advanced."; }
        catch (Exception ex) { failure = ex.Message; GD.PushError(ex.ToString()); }
        finally
        {
            _turnRequest = null;
            if (IsInsideTree())
            {
                _nextTurn.Text = "Next turn";
                panel.EndFeedback(failure);
                if (failure != null && city == _session.City) _census.ShowMessage(failure);
            }
        }
    }

    private void PlaceCityHeader()
    {
        if (_cityHeader == null || _mapFrame == null || _trafficFrame == null)
            return;
        var onTraffic = _tab == _trafficTab;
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

    private void Persist()
    {
        if (_capturing || _dataDirectory.Length == 0)
            return;
        ProjectStore.Save(_session, _dataDirectory);
        if (_rememberView)
        {
            var layers = _canvas.Layers.ToMask();
            var view = _tab == 0 || _tab == _trafficTab
                ? new EditorView(_tab, _canvas.CameraPosition.X, _canvas.CameraPosition.Y, _canvas.CameraZoom, layers)
                : new EditorView(_tab, null, null, null, layers);
            ProjectStore.SaveView(_dataDirectory, view);
        }

        _maps.Store(_dataDirectory);
    }

    private void CreateEmptyMap()
    {
        Persist();
        _maps.CreateEmpty(_dataDirectory, _session.City.Width, _session.City.Height);
        OpenCurrentMap();
    }

    private void OpenSavedMap(string id)
    {
        if (id == _maps.CurrentId)
            return;
        Persist();
        _maps.Activate(_dataDirectory, id);
        OpenCurrentMap();
    }

    private void RenameCurrentMap(string name)
    {
        _maps.Rename(_dataDirectory, _maps.CurrentId, name);
        _mapsMenu.Bind(_maps);
    }

    private void DeleteSavedMap(string id)
    {
        Persist();
        var switched = _maps.Remove(_dataDirectory, id, _session.City.Width, _session.City.Height);
        if (switched)
            OpenCurrentMap();
        else
            _mapsMenu.Bind(_maps);
    }

    private void OpenCurrentMap()
    {
        var (city, view, warnings) = ProjectStore.ReadOpenCity(_dataDirectory, _session.Library);
        ClearAccess();
        _trafficResult = null;
        _dynamic = null;
        _canvas.SetTraffic(null);
        _session.AdoptCity(city);
        _turnCache = null;
        _trafficPanel.Access.RestoreHiring(city.LastTurn);
        _view = view;
        _year.Text = city.Year.ToString();
        RefreshPopulation();
        _trafficPanel.Bind(city.Traffic, Persist);
        _trafficPanel.ShowBlock("Click a block to see where its workers and shoppers go.");
        _trafficPanel.ShowRoad("");
        _canvas.Apply(new SessionNotice(false, true, false, true));
        _canvas.ApplyLayers(view.ShownLayers);
        _layers.Show(view.ShownLayers);
        _canvas.ShowMapView(view);
        _mapsMenu.Bind(_maps);
        RefreshTrafficStatus();
        if (warnings.Count > 0)
            _session.SetStatus(string.Join(" ", warnings));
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
