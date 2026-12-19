using Godot;
using Megablock.Sim;
using Pattern = Megablock.ScreenLineMesh.Pattern;

namespace Megablock;

public partial class WorldCanvas : Node2D
{
    private Camera2D _camera = null!;
    private MeshInstance2D _cityBlocks = null!;
    private MapParcel[] _mapBlocks = [];
    private readonly MapParcelIndex _blockIndex = new();
    private ViewLayer _backdrop = null!;
    private ViewLayer _scaleRuler = null!;
    private MeshInstance2D _junctionMesh = null!;
    private MeshInstance2D _exitMesh = null!;
    private Node2D _infraRoot = null!;
    private MeshInstance2D _arterials = null!;
    private MeshInstance2D _strokes = null!;
    private MeshInstance2D _highways = null!;
    private MeshInstance2D _utilities = null!;
    private MeshInstance2D _perimeter = null!;
    private PerimeterRoad[] _drawnPerimeter = [];
    private SimLegend? _legend;
    private int _selectedZone = -1;
    private MeshInstance2D _gatewayMesh = null!;
    private MeshInstance2D _stationMesh = null!;
    private MeshInstance2D _simFlowMesh = null!;
    private MeshInstance2D _selection = null!;
    private Sprite2D _farmland = null!;
    private bool _farmlandDirty = true;
    private Sprite2D _zoning = null!, _referenceBlocks = null!;
    private MeshInstance2D _referenceLines = null!, _referenceGateways = null!;
    private ReferenceCity? _drawnReference;
    private bool _referenceDirty = true, _zoningDirty = true;
    private MouseButton? _zoningButton;
    private (int X, int Y)? _lastPaint;
    private Sprite2D _heatmap = null!;
    private SimulationOverlay? _simulation;
    private SimOverlayKind _simKind;
    private SimulationOverlay? _baseline;
    private CityGateway[] _gateways = [];
    public event Action<int, int, int>? ZoneSelected;
    private CityDocument? _drawnCity;
    private int _revision = -1, _roadRevision = -1;
    private (PaintTool Tool, InfrastructureKind Kind)? _drawnTool;
    private HighwayJunction[] _savedJunctions = [];
    private InfrastructureLink[] _links = [];
    private IReadOnlyList<InfrastructureLink> _offsetLinks = [];
    private readonly Dictionary<InfrastructureKind, HashSet<(int X, int Y)>> _kindNodes = new();
    private readonly Dictionary<(int X, int Y), int> _highwayLegs = new();
    private InfrastructureStroke[] _dams = [];
    private HydroVertex[] _conduits = [];
    private (Vector2 Position, Vector2 Size, float Zoom)? _lastCamera;
    private bool _cameraDirty = true;
    private Vector2 _labelCenter, _gridCenter, _networkCenter;
    private float _labelZoom;
    private const float GridPanPixels = 256f;
    private const float GridMinGap = 4.6f;
    private MeshInstance2D _damWalls = null!;
    private MeshInstance2D _damCrests = null!;
    private MeshInstance2D _hydroLines = null!;
    private ViewLayer _network = null!;
    private List<PerimeterRoad> _streets = [];
    private PerimeterRoad? _hoverStreet;
    private HighwayExit[] _exitMarkers = [];
    private MeshInstance2D _tracePreview = null!;
    private InfrastructureSpan[] _previewSpans = [];
    private InfrastructureSpan? _previewAim;
    private bool _previewDirty;
    private List<(int X, int Y, HighwayJunctionKind Kind)> _junctionLayout = [];
    private MeshInstance2D _terrain = null!;
    private MeshInstance2D _reservoir = null!;
    private MeshInstance2D _dryReservoir = null!;
    private string _reservoirStamp = "";
    private InfrastructureStroke? _fillDam;
    private (float X, float Y)[][] _fillLakes = [];
    private float _fillLevel;
    private readonly Dictionary<(int X0, int Y0, int X1, int Y1), (float X, float Y)> _damBend = new();
    private readonly List<DamWater> _damWater = new();
    private Node2D _contours = null!;
    private ViewLayer _contourLabels = null!;
    private readonly List<ContourLabel[]> _contourLabelRuns = [];
    private readonly List<Rect2> _contourLabelBounds = [];
    private readonly Dictionary<int, (string Text, float Width)> _contourText = [];
    private readonly List<Rect2> _contourLabelOccupied = [];
    private const float ContourLabelSpacingMeters = 250f;

    private readonly List<MeshInstance2D> _contourChunks = new();
    private readonly List<Rect2> _contourBounds = new();
    // Include samples exactly on the far boundary in the fourth chunk.
    private const float ContourChunkPixels = EditorConstants.MaxCitySize * ViewScale.CellPixels / 4f + 1f;
    private MeshInstance2D _seaLevel = null!;
    private MeshInstance2D _rivers = null!;
    private bool _waterReady;
    private bool _riverFlowWidths;
    private Vector2 _waterSize;
    private static readonly Color SeaLevelColor = new(0.10f, 0.40f, 0.82f, 0.95f);
    private static readonly Color RiverColor = new(0.114f, 0.435f, 0.561f);
    private HalfBlockAltitudes? _terrainSource;
    private HalfBlockAltitudes? _contourSource;
    public MapLayers Layers { get; private set; } = MapLayers.All;
    private StampOverlay _overlay = null!;
    public HighwayJunctionMenu? JunctionMenu { get; set; }
    public InfrastructureInfo? Info { get; set; }
    public HydroPlantMenu? HydroMenu { get; set; }
    private bool _selectDown;
    private bool _selectMoved;
    private Vector2 _selectArm;
    private (int X, int Y, int Tool, int MeasureX, int MeasureY, int TapeX, int TapeY, int TraceX, int TraceY, int AimX, int AimY, int DamX, int DamY, int Brush, int BrushSize) _ghostKey;
    private readonly List<(int X, int Y)> _brushCells = new();
    private bool _ghostValid;
    private string _hover = "";
    private bool _panning;
    private bool _hasMouse;
    private bool _framePending = true;
    private bool _autoFrame = true;
    private Vector2 _lastViewSize;
    private (Vector2 Position, float Zoom)? _restoreMap;
    private Vector2 _localMouse;
    private readonly MapRulerState _rulers = new();
    private bool _rulerDragging;
    private bool _rulerHorizontal;
    private int _rulerStartOrigin;
    private int _rulerStartCell;
    public EditorSession Session { get; set; } = null!;
    public Control? Host { get; set; }
    public event Action<string>? HoverChanged;

    public float CameraZoom => _camera == null ? 1f : _camera.Zoom.X;

    public event Action<float>? ZoomChanged;

    private float _reportedZoom = float.NaN;

    public Vector2 CameraPosition => _camera == null ? Vector2.Zero : _camera.Position;

    public void RestoreMapView(Vector2 position, float zoom)
    {
        _restoreMap = (position, zoom);
    }

    /// <summary>Shows a saved map camera, or frames the city when the save has none.</summary>
    public void ShowMapView(EditorView view)
    {
        if (view.HasMapCamera)
        {
            _restoreMap = (new Vector2(view.MapX!.Value, view.MapY!.Value), view.MapZoom!.Value);
            _framePending = false;
            _autoFrame = false;
            return;
        }

        _restoreMap = null;
        _autoFrame = true;
        _framePending = true;
    }

    public Vector2 CameraViewSize => ViewSize();

    public override void _Ready()
    {
        if (Session == null)
            throw new InvalidOperationException("WorldCanvas is missing its session.");

        TextureFilter = TextureFilterEnum.Nearest;
        _camera = new Camera2D
        {
            Name = "Camera",
            Enabled = true,
            AnchorMode = Camera2D.AnchorModeEnum.DragCenter,
        };
        AddChild(_camera);
        _camera.MakeCurrent();

        using var white = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        white.SetPixel(0, 0, Colors.White);
        var plain = ImageTexture.CreateFromImage(white);
        _terrain = new MeshInstance2D { Name = "Terrain", TextureFilter = TextureFilterEnum.Linear };
        AddChild(_terrain);
        _dryReservoir = new MeshInstance2D
        {
            Name = "DryReservoir",
            Texture = plain,
            Material = ReservoirMesh.CheckerMaterial(),
        };
        AddChild(_dryReservoir);
        _reservoir = new MeshInstance2D
        {
            Name = "Reservoir",
            Texture = plain,
            Material = new CanvasItemMaterial(),
        };
        AddChild(_reservoir);

        _backdrop = new ViewLayer { Name = "Backdrop", Host = this, Kind = ViewLayer.LayerKind.Backdrop };
        _backdrop.TextureFilter = TextureFilterEnum.Nearest;
        AddChild(_backdrop);

        _contours = new Node2D { Name = "Contours" };
        AddChild(_contours);
        _contourLabels = new ViewLayer { Name = "ContourLabels", Host = this, Kind = ViewLayer.LayerKind.ContourLabels, ZIndex = 2 };
        AddChild(_contourLabels);
        _seaLevel = new MeshInstance2D
        {
            Name = "SeaLevel",
            Material = ScreenLineMesh.Material(3.4f, SeaLevelColor),
        };
        AddChild(_seaLevel);

        _cityBlocks = new MeshInstance2D { Name = "CityBlocks", Texture = plain, Material = CityMeshBuilder.CreateMaterial() };
        AddChild(_cityBlocks);
        _farmland = BlockLayer("Farmland");
        _farmland.Material = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            void fragment() {
                COLOR = vec4(0.62, 0.69, 0.32, 0.52 * texture(TEXTURE, UV).r);
            }
            """ } };
        AddChild(_farmland);
        _heatmap = new Sprite2D
        {
            Name = "ZoneData", Centered = false, Visible = false,
            Scale = Vector2.One * (ViewScale.CellPixels * EditorConstants.BlockCells),
            TextureFilter = TextureFilterEnum.Nearest,
            Material = new ShaderMaterial { Shader = new Shader { Code = """
                shader_type canvas_item;
                render_mode unshaded;
                uniform vec4 palette[7];
                void fragment() {
                    int i = int(round(texture(TEXTURE, UV).r * 255.0));
                    COLOR = palette[clamp(i, 0, 6)];
                }
                """ } }
        };
        AddChild(_heatmap);
        _zoning = BlockLayer("Zoning");
        _referenceBlocks = BlockLayer("ReferenceBlocks");
        AddChild(_zoning);
        AddChild(_referenceBlocks);

        _rivers = new MeshInstance2D
        {
            Name = "Rivers",
            ZIndex = 1,
            Material = ScreenLineMesh.Material(2.6f, RiverColor),
        };
        AddChild(_rivers);

        _junctionMesh = new MeshInstance2D { Name = "Junctions", Material = MarkerMesh.JunctionMaterial(), ZIndex = 2 };
        AddChild(_junctionMesh);
        _infraRoot = new Node2D { Name = "InfrastructureMeshes", ZIndex = 1 };
        AddChild(_infraRoot);
        var strokeMaterial = ScreenLineMesh.Material(1f, Colors.White);
        strokeMaterial.SetShaderParameter("vertex_colors", 1f);
        var transport = ScreenLineMesh.TransportMaterial();
        // Relative Z of -1 puts streets at block level, after the blocks
        // in tree order. Rivers precede this root at Z 1.
        _arterials = new MeshInstance2D { Name = "SurfaceRoads", Material = transport, ZIndex = -1 };
        _infraRoot.AddChild(_arterials);
        _perimeter = new MeshInstance2D { Name = "PerimeterRoads", Material = transport, ZIndex = -1 };
        _infraRoot.AddChild(_perimeter);
        _strokes = new MeshInstance2D { Name = "InfrastructureStrokes", Material = transport };
        _infraRoot.AddChild(_strokes);
        _utilities = new MeshInstance2D { Name = "Utilities", Material = strokeMaterial };
        _infraRoot.AddChild(_utilities);
        _highways = new MeshInstance2D { Name = "Highways", Material = transport };
        _infraRoot.AddChild(_highways);
        _damWalls = new MeshInstance2D { Name = "DamWalls" };
        _infraRoot.AddChild(_damWalls);
        var crestMaterial = ScreenLineMesh.Material(2.4f, Colors.White);
        crestMaterial.SetShaderParameter("vertex_colors", 1f);
        _damCrests = new MeshInstance2D { Name = "DamCrests", Material = crestMaterial };
        _infraRoot.AddChild(_damCrests);
        _hydroLines = new MeshInstance2D
        {
            Name = "HydroLines",
            Material = ScreenLineMesh.Material(InfrastructureWidth(InfrastructureKind.Conduit), InfrastructureColor(InfrastructureKind.Conduit)),
        };
        _infraRoot.AddChild(_hydroLines);
        _network = new ViewLayer { Name = "Network", Host = this, Kind = ViewLayer.LayerKind.Network, ZIndex = 2 };
        AddChild(_network);
        _simFlowMesh = new MeshInstance2D { Name = "Traffic", Material = strokeMaterial, ZIndex = 2 };
        AddChild(_simFlowMesh);
        _exitMesh = new MeshInstance2D { Name = "Exits", Material = MarkerMesh.ExitMaterial(), ZIndex = 2 };
        AddChild(_exitMesh);
        var symbols = MarkerMesh.SymbolMaterial();
        _stationMesh = new MeshInstance2D { Name = "Stations", Material = MarkerMesh.SymbolMaterial(stations: true), ZIndex = 3 };
        AddChild(_stationMesh);
        _gatewayMesh = new MeshInstance2D { Name = "Gateways", Material = symbols, ZIndex = 4 };
        AddChild(_gatewayMesh);
        _referenceLines = new MeshInstance2D { Name = "ReferenceLines", Material = strokeMaterial, ZIndex = 5, Visible = false };
        _referenceGateways = new MeshInstance2D { Name = "ReferenceGateways", Material = symbols, ZIndex = 5, Visible = false };
        AddChild(_referenceLines);
        AddChild(_referenceGateways);
        _selection = new MeshInstance2D { Name = "SelectedZone", Material = strokeMaterial, ZIndex = 5 };
        AddChild(_selection);

        _scaleRuler = new ViewLayer { Name = "ScaleRuler", Host = this, Kind = ViewLayer.LayerKind.ScaleRuler, ZIndex = 8 };
        AddChild(_scaleRuler);

        _tracePreview = new MeshInstance2D
        {
            Name = "TracePreview", Material = transport, ZIndex = 9,
            Modulate = new Color(1, 1, 1, InfrastructureStyle.PreviewAlpha)
        };
        AddChild(_tracePreview);
        _overlay = new StampOverlay { Name = "StampGhost", Canvas = this, ZIndex = 10 };
        _overlay.TextureFilter = TextureFilterEnum.Nearest;
        AddChild(_overlay);
        _ = TerrainBackdrop.Texture;
        _rulers.Changed += () => _scaleRuler.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (Host == null)
            return;

        EnsureWater();
        var local = Host.GetLocalMousePosition();
        var size = Host.Size;
        if (size.X > 10 && size.Y > 10 && _restoreMap is { } restore)
        {
            _restoreMap = null;
            _framePending = false;
            _autoFrame = false;
            _camera.Position = restore.Position;
            var zoom = Mathf.Clamp(restore.Zoom, ViewScale.MinZoom, ViewScale.MaxZoom);
            _camera.Zoom = new Vector2(zoom, zoom);
            ClampCamera();
            _cameraDirty = true;
        }
        else if (size.X > 10 && size.Y > 10 && (_framePending || (_autoFrame && size != _lastViewSize)))
        {
            _framePending = false;
            FrameCurrent(size);
        }
        if (size != _lastViewSize) _cameraDirty = true;
        _lastViewSize = size;

        var inside = local.X >= 0 && local.Y >= 0 && local.X < size.X && local.Y < size.Y;

        PanWithKeys(delta);
        bool movingCamera = _cameraDirty || _panning;
        if (_cameraDirty)
        {
            _cameraDirty = false;
            RefreshCameraLayers();
        }
        if (inside)
        {
            _hasMouse = true;
            _localMouse = local;
            if (!_panning && !(_selectDown && _selectMoved))
                UpdateHover(local);
        }
        else if (_hasMouse)
        {
            _hasMouse = false;
            HoverStreet(null);
            SetHover("—");
        }

        if (_rulerDragging && !Input.IsMouseButtonPressed(MouseButton.Left))
            EndRulerDrag();
        else if (_rulerDragging)
            SlideRuler();

        RefreshGhost();
        // Keep the last snapped endpoint while the camera moves. Re-evaluate
        // once it settles, even if the pointer has not moved on screen.
        if (!movingCamera && _previewDirty)
        {
            _previewDirty = false;
            RefreshTransportPreview();
        }
    }

    public void Apply(SessionNotice notice)
    {
        if (Session.Tool != PaintTool.Select)
        {
            CloseInfo();
            CloseHydroMenu();
        }
        var city = Session.City;
        var net = city.Infrastructure;
        bool swapped = city != _drawnCity;
        bool networkChanged = swapped || net.Revision != _revision;
        bool blocksChanged = swapped || notice.RebuildCity;
        bool changed = blocksChanged || networkChanged || notice.Persist;
        var tool = (Session.Tool, Session.PlacingInfrastructure);
        bool toolChanged = _drawnTool != tool;
        if (blocksChanged) RebuildBlocks();
        _referenceDirty |= changed || Session.Reference != _drawnReference;
        _farmlandDirty |= blocksChanged || (notice.Persist && Session.Tool == PaintTool.Zoning);
        _zoningDirty |= blocksChanged || (notice.Persist && Session.Tool == PaintTool.Zoning);
        if (toolChanged || Session.Reference != _drawnReference)
        {
            _drawnReference = Session.Reference;
            if (Session.Tool != PaintTool.Zoning) _zoningButton = null;
            if (!changed) Present();
        }
        bool exitsChanged = changed && (blocksChanged || net.RoadRevision != _roadRevision ||
            !_savedJunctions.SequenceEqual(city.HighwayJunctions));
        if (changed)
        {
            string previousWater = _reservoirStamp;
            EnsureTerrain();
            EnsureReservoir();
            EnsureContours();
            EnsureWater();
            Present();
            if (swapped) _backdrop.QueueRedraw();
            if (!_gateways.SequenceEqual(city.Gateways))
            {
                _gateways = city.Gateways.ToArray();
                ReplaceMesh(_gatewayMesh, MarkerMesh.Gateways(_gateways));
            }
            if (exitsChanged)
            {
                var markers = HighwayPlan.Capture(city, _mapBlocks).Exits.ToArray();
                if (!_exitMarkers.AsSpan().SequenceEqual(markers))
                {
                    _exitMarkers = markers;
                    ReplaceMesh(_exitMesh, MarkerMesh.Exits(markers));
                }
                _savedJunctions = city.HighwayJunctions.ToArray();
            }
            if (networkChanged)
            {
                _links = net.Links();
                _dams = net.Strokes(InfrastructureKind.Dam);
                RebuildStrokeMeshes();
            }
            if (exitsChanged)
            {
                var layout = CollectHighwayJunctions();
                if (!_junctionLayout.SequenceEqual(layout))
                {
                    _junctionLayout = layout;
                    ReplaceMesh(_junctionMesh, MarkerMesh.Junctions(layout));
                }
            }
            if (swapped || previousWater != _reservoirStamp || !_conduits.SequenceEqual(city.HydroConduits))
            {
                _conduits = city.HydroConduits.ToArray();
                RebuildStaticInfrastructure();
            }
            _drawnCity = city;
            _revision = net.Revision;
            _roadRevision = net.RoadRevision;
        }
        if (Session.Tool != PaintTool.Infrastructure || Session.PlacingInfrastructure != InfrastructureKind.Highway)
            CloseJunctionMenu();
        if (changed || toolChanged)
        {
            _hoverStreet = null;
            _streets = Session.Tool == PaintTool.Perimeter
                ? PerimeterRoad.Edges(_mapBlocks, city.PerimeterRoads) : [];
            var roads = Session.Tool == PaintTool.Perimeter ? _streets : city.PerimeterRoads;
            if (!_drawnPerimeter.SequenceEqual(roads))
            {
                _drawnPerimeter = roads.ToArray();
                var batch = new StrokeBatch();
                foreach (var road in _drawnPerimeter)
                {
                    Vector2 At(int along) => new Vector2(road.Vertical ? road.At : along,
                        road.Vertical ? along : road.At) * ViewScale.CellPixels;
                    batch.Add([At(road.Start), At(road.End)], null, InfrastructureStyle.LocalWidth,
                        InfrastructureStyle.Local, Pattern.Solid);
                }
                ReplaceMesh(_perimeter, batch.Build());
            }
            _network.QueueRedraw();
            _drawnTool = tool;
        }
        _ghostValid = false;
        _overlay.QueueRedraw();
    }

    public void ApplyLayers(MapLayers layers)
    {
        if (layers.Altitude != Layers.Altitude) _backdrop.QueueRedraw();
        if (layers.Contours != Layers.Contours || layers.Elevations != Layers.Elevations)
            _contourLabels.QueueRedraw();
        if (layers.Arterials != Layers.Arterials || Session.Tool == PaintTool.Infrastructure)
            _network.QueueRedraw();
        Layers = layers;
        Present();
    }

    private static Sprite2D BlockLayer(string name) => new()
    {
        Name = name, Visible = false, Centered = false, TextureFilter = TextureFilterEnum.Nearest,
        Scale = Vector2.One * (ViewScale.CellPixels * EditorConstants.BlockCells)
    };

    private static void UploadBlocks(Sprite2D sprite, IEnumerable<(Placement Block, Color Tint)> cells)
    {
        const int n = EditorConstants.MapBlocks, step = EditorConstants.BlockCells;
        var pixels = new byte[n * n * 4];
        foreach (var (block, tint) in cells)
        {
            int offset = 4 * (block.Y / step * n + block.X / step);
            pixels[offset] = (byte)tint.R8;
            pixels[offset + 1] = (byte)tint.G8;
            pixels[offset + 2] = (byte)tint.B8;
            pixels[offset + 3] = (byte)tint.A8;
        }
        using var image = Image.CreateFromData(n, n, false, Image.Format.Rgba8, pixels);
        if (sprite.Texture is ImageTexture texture) texture.Update(image);
        else sprite.Texture = ImageTexture.CreateFromImage(image);
    }

    private void RefreshFarmland()
    {
        const int n = EditorConstants.MapBlocks;
        var mask = FarmlandMap.ComputeFertileMask(Session.City.HalfBlockAltitudes, RiverCourse.Graph);
        var area = FarmlandMap.RemainingKm2(Session.City, RiverCourse.Graph);
        var pixels = new byte[n * n];
        for (int i = 0; i < pixels.Length; i++)
            if (mask[i]) pixels[i] = (byte)Math.Round(255 * area[i] / (FarmlandMap.BlockKm * FarmlandMap.BlockKm));
        using var image = Image.CreateFromData(n, n, false, Image.Format.R8, pixels);
        if (_farmland.Texture is ImageTexture texture) texture.Update(image);
        else _farmland.Texture = ImageTexture.CreateFromImage(image);
        _farmlandDirty = false;
    }

    private static Color ZoneColor(BlockZoning z)
    {
        var uses = z.AllowedUses;
        if (uses.HasFlag(BlockUses.Park)) return new Color("4de7b7");
        if ((uses & BlockUses.Residential) != 0 && z.MaxResidential != ResidentialDensityTier.None)
            return new Color(z.MaxResidential switch
            {
                ResidentialDensityTier.Detached15 => "a9e581", ResidentialDensityTier.Duplex26 => "62c96e",
                ResidentialDensityTier.Townhouse42 => "29a657", ResidentialDensityTier.LowRise90 => "f0db55",
                ResidentialDensityTier.MidRise180 => "ffa13b", _ => "e35b26"
            });
        if ((uses & BlockUses.Industrial) != 0) return new Color("ad75ce");
        if ((uses & BlockUses.Office) != 0) return new Color("3968cb");
        if ((uses & BlockUses.Commercial) != 0) return new Color("53bffe");
        return new Color("9ba0a7");
    }

    private void PresentEditingLayers()
    {
        // Tool previews never change the persisted layer mask.
        bool zoning = Layers.Zoning || Session.Tool == PaintTool.Zoning;
        bool ghost = (Layers.Reference || Session.Tool == PaintTool.RestoreArea) && Session.Reference != null;
        SetVisible(_zoning, zoning);
        SetVisible(_referenceBlocks, ghost);
        SetVisible(_referenceLines, ghost);
        SetVisible(_referenceGateways, ghost);
        if (zoning && _zoningDirty)
        {
            UploadBlocks(_zoning, Session.City.Placements.Where(p => p.Zoning.HasValue)
                .Select(p => (p, ZoneColor(p.Zoning!.Value)))
                .Concat(Session.City.LandZoning.Select(z => (new Placement(z.Key.Bx * EditorConstants.BlockCells,
                    z.Key.By * EditorConstants.BlockCells), ZoneColor(z.Value)))));
            _zoningDirty = false;
        }
        if (!ghost || !_referenceDirty) return;
        var diff = Session.Reference!.BuildDiff(Session.City);
        var extras = diff.ExtraBlocks.Select(p => (p.X, p.Y)).ToHashSet();
        UploadBlocks(_referenceBlocks, diff.ExtraBlocks.Select(p => (p, new Color("ff736e88")))
            .Concat(diff.MissingBlocks.Select(p => (p, new Color(extras.Contains((p.X, p.Y)) ? "ffce6c99" : "31faff88")))));
        var batch = new StrokeBatch();
        void Line(InfrastructureLink s, Color color, float width)
        {
            var a = new Vector2(s.X0, s.Y0) * ViewScale.CellPixels;
            var b = new Vector2(s.X1, s.Y1) * ViewScale.CellPixels;
            batch.Add([a, b], null, width, color);
        }
        foreach (var s in diff.ExtraEdges) Line(s, new Color("ff736eb0"), 3f);
        foreach (var s in diff.MissingEdges)
            Line(s, new Color(s.Kind == InfrastructureKind.Railway ? "e6ffffdf" : "32f5ffd8"),
                s.Kind == InfrastructureKind.Highway ? 4f : 2f);
        ReplaceMesh(_referenceLines, batch.Build());
        ReplaceMesh(_referenceGateways, MarkerMesh.GatewayDiff(diff));
        _referenceDirty = false;
    }

    private bool ShowingFlow => _simKind is SimOverlayKind.TrafficVc or SimOverlayKind.FlowDiff;

    private bool KindVisible(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.SurfaceRoad => Layers.Arterials,
        InfrastructureKind.Highway => Layers.Highways,
        InfrastructureKind.Railway => Layers.Rail,
        _ => true
    };

    private void Present()
    {
        SetVisible(_farmland, Layers.Farmland);
        if (Layers.Farmland && _farmlandDirty) RefreshFarmland();
        SetVisible(_terrain, Layers.Altitude);
        SetVisible(_contours, Layers.Contours);
        SetVisible(_contourLabels, Layers.Contours && Layers.Elevations);
        SetVisible(_seaLevel, Layers.Contours);
        SetVisible(_rivers, Layers.Rivers);
        SetVisible(_cityBlocks, Layers.Blocks);
        SetVisible(_junctionMesh, Layers.Highways);
        SetVisible(_highways, Layers.Highways && !ShowingFlow);
        SetVisible(_arterials, Layers.Arterials && !ShowingFlow);
        SetVisible(_perimeter, Layers.Arterials && !ShowingFlow);
        SetVisible(_exitMesh, Layers.Exits);
        SetVisible(_strokes, Layers.Rail);
        SetVisible(_tracePreview, Session.Tool == PaintTool.Infrastructure && IsTransport(Session.PlacingInfrastructure)
            && KindVisible(Session.PlacingInfrastructure));
        SetVisible(_stationMesh, Layers.Rail);
        SetVisible(_gatewayMesh, Layers.Gateways || Session.Tool == PaintTool.Gateway);
        PresentEditingLayers();
        SetVisible(_simFlowMesh, ShowingFlow);
        SetVisible(_heatmap, _simKind != SimOverlayKind.None && !ShowingFlow);
    }

    private static Color Ink(System.Drawing.Color c) => Color.Color8(c.R, c.G, c.B, c.A);

    public SimLegend? ShowSimulation(SimulationOverlay? data, SimOverlayKind kind, int zone,
        SimulationOverlay? baseline)
    {
        bool changed = data != _simulation;
        bool selectionChanged = changed || zone != _selectedZone;
        bool redraw = changed || kind != _simKind || (selectionChanged && SimulationOverlay.NeedsZone(kind))
            || (baseline != _baseline && SimulationOverlay.NeedsBaseline(kind));
        if (changed)
            ReplaceMesh(_stationMesh, data == null ? null : MarkerMesh.Stations(data.Result.Stations));
        if (selectionChanged)
            ReplaceMesh(_selection, data == null || zone < 0 ? null : Outline(data, zone));
        _simulation = data;
        _selectedZone = zone;
        _baseline = baseline;
        if (!redraw) return _legend;
        _simKind = kind;
        _legend = null;
        if (data != null && ShowingFlow)
        {
            var (lines, legend) = data.Flows(kind == SimOverlayKind.FlowDiff ? baseline : null);
            var batch = new StrokeBatch();
            foreach (var (e, color, width) in lines)
            {
                var a = new Vector2((float)e.X0, (float)e.Y0) * ViewScale.CellPixels;
                var b = new Vector2((float)e.X1, (float)e.Y1) * ViewScale.CellPixels;
                batch.Add([a, b], null, width, Ink(color));
            }
            ReplaceMesh(_simFlowMesh, batch.Build());
            _legend = legend;
        }
        else if (data != null && kind != SimOverlayKind.None)
        {
            var raster = data.Raster(kind, zone, baseline);
            const int size = SimulationOverlay.Size;
            using var image = Image.CreateFromData(size, size, false, Image.Format.R8, raster.Indices);
            if (_heatmap.Texture is ImageTexture texture) texture.Update(image);
            else _heatmap.Texture = ImageTexture.CreateFromImage(image);
            var palette = new Color[7];
            for (int i = 0; i < raster.Legend.Swatches.Length; i++)
                palette[i+1] = Ink(raster.Legend.Swatches[i].Color);
            ((ShaderMaterial)_heatmap.Material).SetShaderParameter("palette", palette);
            _legend = raster.Legend;
        }
        if (Session.Tool == PaintTool.Perimeter) _network.QueueRedraw();
        Present();
        return _legend;
    }

    private static ArrayMesh? Outline(SimulationOverlay data, int zone)
    {
        var lines = new StrokeBatch();
        const float side = ViewScale.CellPixels * EditorConstants.BlockCells;
        void Border(int x, int y, Vector2 a, Vector2 b)
        {
            if (data.ZoneAt(x, y) == zone) return;
            Vector2[] edge = [a * side, b * side];
            lines.Add(edge, null, 3.6f, new Color("122438"));
            lines.Add(edge, null, 1.8f, new Color("fff175"));
        }
        foreach (int i in data.Result.Zones[zone].MemberBlocks)
        {
            var b = data.Result.Graph.Blocks[i];
            int x = b.Bx, y = b.By;
            var p = new Vector2(x, y);
            Border(x - 1, y, p, p + Vector2.Down);
            Border(x + 1, y, p + Vector2.Right, p + Vector2.One);
            Border(x, y - 1, p, p + Vector2.Right);
            Border(x, y + 1, p + Vector2.Down, p + Vector2.One);
        }
        return lines.Build();
    }

    public void FitBlocks() => Fit(_mapBlocks);
    private void Fit(MapParcel[] sites)
    {
        if (sites.Length == 0 || Host==null) return;
        var start = new Vector2(sites.Min(p => p.X), sites.Min(p => p.Y)) * ViewScale.CellPixels;
        var end = new Vector2(sites.Max(p => p.X + p.Width), sites.Max(p => p.Y + p.Height)) * ViewScale.CellPixels;
        var fit = Host.Size / (end - start);
        RestoreMapView((start + end) / 2, Math.Min(fit.X, fit.Y) * 0.9f);
    }

    private static void SetVisible(CanvasItem item, bool visible)
    {
        if (item.Visible != visible)
            item.Visible = visible;
    }

    private void EnsureTerrain()
    {
        var grid = Session.City.HalfBlockAltitudes;
        if (ReferenceEquals(grid, _terrainSource))
            return;
        _terrainSource = grid;
        _farmlandDirty = true;
        var previous = _terrain.Texture;
        var (mesh, texture) = TerrainMesh.Build(grid, ViewScale.CellPixels);
        _terrain.Texture = texture;
        ReplaceMesh(_terrain, mesh);
        previous?.Dispose();
        _backdrop.QueueRedraw();
    }

    private void EnsureReservoir()
    {
        var grid = Session.City.HalfBlockAltitudes;
        var dams = Session.City.Infrastructure.Strokes(InfrastructureKind.Dam);
        var aqueducts = Session.City.Infrastructure.Strokes(InfrastructureKind.Aqueduct);
        var stamp = ReservoirStamp(grid, dams, aqueducts);
        if (_fillDam is InfrastructureStroke shown)
            stamp += System.FormattableString.Invariant($"|fill:{shown.X0:0.###},{shown.Y0:0.###},{shown.X1:0.###},{shown.Y1:0.###}:{_fillLevel:0.###}");
        if (stamp == _reservoirStamp)
            return;
        _reservoirStamp = stamp;
        var fed = new List<(float X, float Y)[]>();
        var dry = new List<(float X, float Y)[]>();
        _damBend.Clear();
        _damWater.Clear();
        if (grid != null)
        {
            var waters = new (InfrastructureStroke Dam, (float X, float Y)[][] Lakes)[dams.Length];
            for (var index = 0; index < dams.Length; index++)
                waters[index] = (dams[index], Reservoir.Water(grid, dams[index]));
            foreach (var water in waters)
            {
                var dam = water.Dam;
                _damBend[BendKey(dam)] = DamArch.TowardWater(grid, dam, water.Lakes);
                var surface = _fillDam is InfrastructureStroke preview && SameDam(dam, preview) ? _fillLakes : water.Lakes;
                if (surface.Length > 0)
                    _damWater.Add(new DamWater(dam, surface));
                var unfed = Session.MapShowsRivers
                    && !Session.TryDamRiverFlow(dam.X0, dam.Y0, dam.X1, dam.Y1, out _, out _)
                    && !Reservoir.FedFromHigherDam(grid, dam, waters, aqueducts, RiverCells(Session.City.Width, Session.City.Height));
                (unfed ? dry : fed).AddRange(surface);
            }
        }

        ReplaceMesh(_reservoir, ReservoirMesh.Build(fed, ViewScale.CellPixels));
        ReplaceMesh(_dryReservoir, ReservoirMesh.Build(dry, ViewScale.CellPixels));
    }

    private static bool SameDam(InfrastructureStroke dam, InfrastructureStroke other) =>
        NearDam(dam.X0, other.X0) && NearDam(dam.Y0, other.Y0) && NearDam(dam.X1, other.X1) && NearDam(dam.Y1, other.Y1)
        || NearDam(dam.X0, other.X1) && NearDam(dam.Y0, other.Y1) && NearDam(dam.X1, other.X0) && NearDam(dam.Y1, other.Y0);

    private static bool NearDam(float a, float b) => MathF.Abs(a - b) <= 0.001f;

    private static (int X0, int Y0, int X1, int Y1) BendKey(InfrastructureStroke dam) =>
        (
            (int)MathF.Round(dam.X0 * 10f),
            (int)MathF.Round(dam.Y0 * 10f),
            (int)MathF.Round(dam.X1 * 10f),
            (int)MathF.Round(dam.Y1 * 10f));

    /// <summary>River courses in cell positions. The stored graph uses fractions of the map.</summary>
    private static (float X, float Y)[][] RiverCells(float width, float height)
    {
        var edges = RiverCourse.Graph.Edges;
        var lines = new (float X, float Y)[edges.Count][];
        for (var index = 0; index < edges.Count; index++)
        {
            var course = edges[index].Course;
            var line = new (float X, float Y)[course.Length];
            for (var point = 0; point < course.Length; point++)
                line[point] = (course[point].X * width, course[point].Y * height);
            lines[index] = line;
        }

        return lines;
    }

    private static string ReservoirStamp(HalfBlockAltitudes? grid, InfrastructureStroke[] dams, InfrastructureStroke[] aqueducts)
    {
        var text = new System.Text.StringBuilder();
        text.Append(grid == null ? "none" : grid.Columns).Append('x').Append(grid?.Rows ?? 0).Append('|');
        foreach (var dam in dams)
            text.Append(System.FormattableString.Invariant($"{dam.X0:0.###},{dam.Y0:0.###},{dam.X1:0.###},{dam.Y1:0.###};"));
        text.Append('|');
        foreach (var span in aqueducts)
            text.Append(System.FormattableString.Invariant($"{span.X0:0.###},{span.Y0:0.###},{span.X1:0.###},{span.Y1:0.###};"));
        return text.ToString();
    }

    private void EnsureContours()
    {
        var grid = Session.City.HalfBlockAltitudes;
        if (ReferenceEquals(grid, _contourSource))
            return;
        _contourSource = grid;
        var lines = grid == null ? [] : ContourLines.Build(grid);
        BuildContourLabels(lines, grid);
        _contourLabels.QueueRedraw();
        var pixels = ViewScale.CellPixels;
        var shore = new List<(Vector2 A, Vector2 B)>();
        foreach (var line in lines)
        {
            if (line.SeaLevel)
                shore.Add((new Vector2(line.X0, line.Y0) * pixels, new Vector2(line.X1, line.Y1) * pixels));
        }

        ReplaceMesh(_seaLevel, ScreenLineMesh.FromSegments(shore));
        ClearContourChunks();
        if (grid == null)
            return;
        foreach (var chunk in ContourMesh.BuildChunks(lines, pixels, ContourChunkPixels))
        {
            var node = new MeshInstance2D { Name = "ContourChunk", Mesh = chunk.Mesh };
            _contours.AddChild(node);
            _contourChunks.Add(node);
            _contourBounds.Add(chunk.Bounds);
        }

        UpdateContourWindow();
    }

    private void ClearContourChunks()
    {
        foreach (var node in _contourChunks)
        {
            var mesh = node.Mesh;
            node.Mesh = null;
            mesh?.Dispose();
            node.QueueFree();
        }

        _contourChunks.Clear();
        _contourBounds.Clear();
    }

    private void UpdateContourWindow()
    {
        if (_contourChunks.Count == 0 || _camera == null)
            return;
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var half = ViewSize() * 0.5f / zoom;
        var margin = new Vector2(256f, 256f);
        var view = new Rect2(_camera.Position - half - margin, half * 2f + margin * 2f);
        for (var index = 0; index < _contourChunks.Count; index++)
            SetVisible(_contourChunks[index], view.Intersects(_contourBounds[index]));
    }

    private void EnsureWater()
    {
        var pixels = ViewScale.CellPixels;
        var size = new Vector2(Session.City.Width * pixels, Session.City.Height * pixels);
        var flowWidths = Session.WidenRivers;
        if (_waterReady && _waterSize == size && _riverFlowWidths == flowWidths)
            return;
        if (TerrainBackdrop.Texture == null)
            return;

        _waterReady = true;
        _waterSize = size;
        _riverFlowWidths = flowWidths;
        var lines = RiverLines(size, flowWidths, out var scales);
        ReplaceMesh(_rivers, ScreenLineMesh.FromPolylines(lines, flowWidths ? scales : null));
    }

    private static void ReplaceMesh(MeshInstance2D node, ArrayMesh? mesh)
    {
        var previous = node.Mesh;
        node.Mesh = mesh;
        previous?.Dispose();
    }

    private void PaintZoning(Vector2 local)
    {
        if (!TryCell(local, out int x, out int y)) { _lastPaint = null; return; }
        const int size = EditorConstants.BlockCells;
        var end = (X: x / size, Y: y / size);
        if (_lastPaint == end) return;
        var start = _lastPaint ?? end;
        int dx = end.X - start.X, dy = end.Y - start.Y;
        int steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)));
        for (int i = 1; i <= steps; i++)
            Session.TryPaintZoning((start.X + (int)Math.Round((double)i * dx / steps)) * size,
                (start.Y + (int)Math.Round((double)i * dy / steps)) * size, _zoningButton == MouseButton.Right);
        _lastPaint = end;
    }

    private bool EditGateway(bool remove)
    {
        if (!TryMapPoint(_localMouse, out float x, out float y)) return false;
        return Session.TryGateway(x, y, remove, 11f / (_camera.Zoom.X * ViewScale.CellPixels));
    }

    public void HandleGuiInput(InputEvent @event)
    {
        if (Host != null)
            _localMouse = Host.GetLocalMousePosition();

        if (@event is InputEventMouseButton && (Info?.ContainsLocal(_localMouse) == true || HydroMenu?.ContainsLocal(_localMouse) == true))
            return;

        if (Session.Tool == PaintTool.Zoning)
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } brush)
            {
                _zoningButton = brush.ButtonIndex;
                _lastPaint = null;
                Session.BeginZoningStroke();
                PaintZoning(_localMouse);
                return;
            }
            if (@event is InputEventMouseMotion && _zoningButton != null)
            {
                PaintZoning(_localMouse);
                return;
            }
        }
        if (@event is InputEventMouseMotion motion && _selectDown)
        {
            if (!_selectMoved && _localMouse.DistanceTo(_selectArm) >= 5f)
                _selectMoved = true;
            if (_selectMoved)
                PanBy(motion.Relative);
            return;
        }

        if (@event is not InputEventMouseButton button)
            return;

        if (button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.Middle)
            return;

        if (button.ButtonIndex == MouseButton.Right && button.Pressed)
        {
            if (CloseJunctionMenu())
                return;
            if (Session.Tool == PaintTool.Perimeter)
                EditStreet(_localMouse, PerimeterRoad.DefaultLanes);
            else if (Session.Tool == PaintTool.Infrastructure)
                Session.UndoTraceNode();
            else if (Session.Tool is PaintTool.AreaDelete or PaintTool.RestoreArea)
                Session.CancelArea();
            else if (Session.Tool == PaintTool.Gateway)
                EditGateway(true);
            else if (Session.Tool == PaintTool.Stamp && TryCell(_localMouse, out var blockX, out var blockY))
                Session.TryRemoveCityBlock(blockX, blockY);
            else if (Session.Tool == PaintTool.Measure)
                Session.CancelMeasure();
            return;
        }

        if (button.ButtonIndex == MouseButton.Left)
        {
            if (button.Pressed)
            {
                if (TryRuler(_localMouse, out var horizontal))
                {
                    BeginRulerDrag(horizontal, _localMouse);
                    return;
                }

                if (Session.Tool == PaintTool.Select)
                {
                    if (Info?.ContainsLocal(_localMouse) == true || HydroMenu?.ContainsLocal(_localMouse) == true)
                        return;
                    _selectDown = true;
                    _selectMoved = false;
                    _selectArm = _localMouse;
                    return;
                }

                if (button.ShiftPressed && Session.Tool == PaintTool.Infrastructure
                    && Session.PlacingInfrastructure is (InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad or InfrastructureKind.Railway) && !Session.HasTraceOrigin)
                {
                    EditSection(_localMouse);
                    return;
                }

                if (button.DoubleClick && Session.Tool == PaintTool.Infrastructure
                    && Session.PlacingInfrastructure != InfrastructureKind.Dam)
                {
                    CloseJunctionMenu();
                    if (Session.HasTraceOrigin || Session.OpenTrace.Count > 0 || Session.HasOpenAqueduct)
                        Session.FinishTrace();
                    return;
                }

                if (Session.Tool == PaintTool.Gateway)
                {
                    EditGateway(false);
                    return;
                }
                if (Session.Tool == PaintTool.RestoreArea)
                {
                    if (TryMeasureVertex(_localMouse, out int rx, out int ry))
                    {
                        if (button.DoubleClick) Session.TryCancelAreaAt(rx, ry);
                        else Session.TryRestoreArea(rx, ry);
                    }
                    return;
                }
                if (Session.Tool == PaintTool.AreaDelete && !Session.HasAreaOrigin && Layers.Gateways &&
                    !button.DoubleClick && EditGateway(true)) return;
                if (button.DoubleClick && Session.Tool == PaintTool.AreaDelete)
                {
                    if (!Session.HasAreaOrigin) return; // First click already removed a gateway.
                    if (TryMapPoint(_localMouse, out var hydroX, out var hydroY) && Session.TryDeleteHydro(hydroX, hydroY))
                    {
                        CloseHydroMenu();
                        return;
                    }

                    if (TryMapPoint(_localMouse, out var damX, out var damY) && TryDamTarget(damX, damY, out var dam) && Session.TryDeleteDam(dam))
                    {
                        CloseInfo();
                        return;
                    }

                    if (TryMeasureVertex(_localMouse, out var deleteX, out var deleteY))
                    {
                        if (!Session.TryDeleteRun(deleteX, deleteY))
                            Session.TryCancelAreaAt(deleteX, deleteY);
                        return;
                    }
                }

                if (Session.Tool == PaintTool.Perimeter)
                {
                    EditStreet(_localMouse, Session.DrawingStreetLanes);
                    return;
                }

                if (Host != null)
                    ApplyPrimary(Host.GetLocalMousePosition());
            }
            else
            {
                EndRulerDrag();
            }
        }
    }

    public bool IsPanning => _panning;

    // Root mouse events and the stretched host use logical viewport units.
    // Apply the host transform once, independently of the physical window scale.
    private static Vector2 HostPoint(Control host, Vector2 global) => host.GetGlobalTransformWithCanvas().AffineInverse() * global;

    public bool ContainsScreenPoint(Vector2 screenPoint) =>
        Host != null && new Rect2(Vector2.Zero, Host.Size).HasPoint(HostPoint(Host, screenPoint));

    public void SetPanning(bool panning)
    {
        _panning = panning;
        if (panning)
            _autoFrame = false;
    }

    public void PanBy(Vector2 screenDelta)
    {
        if (screenDelta == Vector2.Zero)
            return;
        _autoFrame = false;
        CloseJunctionMenu();
        CloseInfo();
        CloseHydroMenu();
        _camera.Position -= screenDelta / _camera.Zoom;
        ClampCamera();
        _cameraDirty = true;
    }

    public void ReleaseButton(MouseButton button)
    {
        if (_zoningButton == button)
        {
            Session.EndZoningStroke();
            _zoningButton = null;
            _lastPaint = null;
        }
        if (button == MouseButton.Left)
        {
            if (_selectDown)
            {
                var moved = _selectMoved;
                _selectDown = false;
                _selectMoved = false;
                if (!moved)
                    InspectHere();
            }
        }
        else if (button == MouseButton.Middle)
            _panning = false;
    }

    private void DrawBackdrop(CanvasItem item)
    {
        _gridCenter = _camera.Position;
        var pixels = ViewScale.CellPixels;
        var bounds = new Rect2(0, 0, Session.City.Width * pixels, Session.City.Height * pixels);
        var meshVisible = Layers.Altitude && _terrain.Mesh != null;
        if (!meshVisible)
        {
            var terrain = Layers.Altitude ? TerrainBackdrop.Texture : null;
            if (terrain == null)
                item.DrawRect(bounds, new Color("1c1e24"), true);
            else
                item.DrawTextureRect(terrain, bounds, false);
        }

        DrawCityGrid(item, Session.City.Width, Session.City.Height);
    }

    private void DrawScaleRuler(CanvasItem item)
    {
        if (_camera == null)
            return;
        var view = ViewSize();
        MapRulerState.DrawPinned(item, _rulers, Session.City.Width, Session.City.Height, view, _camera.Position, _camera.Zoom.X);
    }

    private void BuildContourLabels(IReadOnlyList<ContourSegment> lines, HalfBlockAltitudes? grid)
    {
        _contourLabelRuns.Clear();
        _contourLabelBounds.Clear();
        _contourText.Clear();
        if (lines.Count == 0)
            return;
        var placed = new List<ContourLabel>();
        var spacing = ContourLabelSpacingMeters / EditorConstants.CellSizeMeters;
        var pixels = ViewScale.CellPixels;
        // Priority is independent of the camera. Sort once so a redraw can stop at the cap.
        foreach (var run in ContourLines.Runs(lines).OrderBy(r => ContourLabelRank(r.Meters)).ThenBy(r => r.Meters))
        {
            placed.Clear();
            ContourLines.Place(run, spacing, placed, grid);
            if (placed.Count == 0)
                continue;
            var minX = placed[0].X;
            var minY = placed[0].Y;
            var maxX = minX;
            var maxY = minY;
            foreach (var label in placed)
            {
                minX = MathF.Min(minX, label.X);
                minY = MathF.Min(minY, label.Y);
                maxX = MathF.Max(maxX, label.X);
                maxY = MathF.Max(maxY, label.Y);
            }

            _contourLabelRuns.Add(placed.ToArray());
            _contourLabelBounds.Add(new Rect2(minX * pixels, minY * pixels, MathF.Max((maxX - minX) * pixels, 1f), MathF.Max((maxY - minY) * pixels, 1f)));
        }
    }

    private void DrawContourLabels(CanvasItem item)
    {
        if (!Layers.Contours || !Layers.Elevations || _contourLabelRuns.Count == 0 || _camera == null)
            return;
        var zoom = MathF.Max(_camera.Zoom.X, 0.0001f);
        var pixels = ViewScale.CellPixels;
        _labelCenter = _camera.Position;
        _labelZoom = zoom;
        var metersPerPixel = EditorConstants.CellSizeMeters / (pixels * zoom);
        var spacingMeters = 320f * metersPerPixel;
        var step = Math.Max(1, (int)MathF.Round(spacingMeters / ContourLabelSpacingMeters));
        // Cache 0.6 view widths/heights beyond each edge for pans and small zooms.
        var half = ViewSize() * (0.5f + 0.6f) / zoom;
        var view = new Rect2(_labelCenter - half, half * 2f);
        var font = ThemeDB.FallbackFont;
        const int fontSize = 21;
        var scale = new Vector2(1f / zoom, 1f / zoom);
        var ink = new Color(0.16f, 0.11f, 0.07f, 0.95f);
        var fullAscent = font.GetAscent(fontSize);
        var ascent = fullAscent * 0.35f;
        var top = ascent - fullAscent;
        var bottom = ascent + font.GetDescent(fontSize);
        const int limit = 90;
        _contourLabelOccupied.Clear();
        for (int run = 0; run < _contourLabelRuns.Count && _contourLabelOccupied.Count < limit; run++)
        {
            if (!view.Intersects(_contourLabelBounds[run]))
                continue;
            var labels = _contourLabelRuns[run];
            int first = Math.Min(labels.Length, step) / 2;
            for (int i = first; i < labels.Length && _contourLabelOccupied.Count < limit; i += step)
            {
                var label = labels[i];
                var world = new Vector2(label.X, label.Y) * pixels;
                if (!view.HasPoint(world))
                    continue;

                if (!_contourText.TryGetValue(label.Meters, out var glyphs))
                {
                    var text = label.Meters.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    glyphs = (text, font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X);
                    _contourText[label.Meters] = glyphs;
                }

                var angle = MathF.Atan2(label.DirectionY, label.DirectionX);
                var bounds = ContourLabelBounds(world, angle, glyphs.Width, top, bottom, zoom);
                if (ContourLabelBlocked(bounds))
                    continue;
                _contourLabelOccupied.Add(bounds);
                item.DrawSetTransform(world, angle, scale);
                var at = new Vector2(-glyphs.Width * 0.5f, ascent);
                item.DrawStringOutline(font, at, glyphs.Text, HorizontalAlignment.Left, -1, fontSize, 3, ink);
                item.DrawString(font, at, glyphs.Text, HorizontalAlignment.Left, -1, fontSize, Colors.White);
            }
        }
        item.DrawSetTransform(Vector2.Zero);
    }

    /// <summary>Thousand-meter contours keep their number first, then five-hundred, then the rest.</summary>
    private static int ContourLabelRank(int meters)
    {
        var thousand = meters % 1000;
        if (thousand < 0)
            thousand += 1000;
        if (thousand == 0)
            return 0;
        var fiveHundred = meters % 500;
        if (fiveHundred < 0)
            fiveHundred += 500;
        return fiveHundred == 0 ? 1 : 2;
    }

    private static Rect2 ContourLabelBounds(Vector2 world, float angle, float width, float top, float bottom, float zoom)
    {
        var scale = 1f / zoom;
        var left = -width * 0.5f;
        var right = width * 0.5f;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        var minX = float.PositiveInfinity;
        var minY = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var maxY = float.NegativeInfinity;
        Place(left, top);
        Place(right, top);
        Place(left, bottom);
        Place(right, bottom);
        var pad = 6f * scale;
        return new Rect2(minX - pad, minY - pad, MathF.Max(maxX - minX, 0f) + pad * 2f, MathF.Max(maxY - minY, 0f) + pad * 2f);

        void Place(float localX, float localY)
        {
            var x = world.X + (localX * cos - localY * sin) * scale;
            var y = world.Y + (localX * sin + localY * cos) * scale;
            minX = MathF.Min(minX, x);
            minY = MathF.Min(minY, y);
            maxX = MathF.Max(maxX, x);
            maxY = MathF.Max(maxY, y);
        }
    }

    private bool ContourLabelBlocked(Rect2 bounds)
    {
        foreach (var kept in _contourLabelOccupied)
        {
            if (kept.Intersects(bounds))
                return true;
        }

        return false;
    }

    private HighwayExit? FindExit(Vector2 local)
    {
        float zoom = _camera.Zoom.X;
        var point = ScreenToWorld(local, zoom) / ViewScale.CellPixels;
        float pixels = zoom * ViewScale.CellPixels;
        float best = 121f / (pixels * pixels); // largest marker including its outline
        HighwayExit? nearest = null;
        foreach (ref readonly var site in _exitMarkers.AsSpan())
        {
            float distance = point.DistanceSquaredTo(new Vector2((float)site.X, (float)site.Y));
            if (distance >= best) continue;
            float radius = MarkerMesh.ExitRadius(site, zoom) + 2;
            if (distance * pixels * pixels > radius * radius) continue;
            nearest = site;
            best = distance;
        }
        return nearest;
    }

    private void EditSection(Vector2 local)
    {
        if (!KindVisible(Session.PlacingInfrastructure)) { Session.SetStatus("Show the corresponding layer to edit this section."); return; }
        InfrastructureLink? closest = null;
        float best = 14 * 14;
        foreach (var link in _links)
        {
            if (link.Kind != Session.PlacingInfrastructure) continue;
            var point = Geometry2D.GetClosestPointToSegment(local, WorldToScreen(link.X0,link.Y0), WorldToScreen(link.X1,link.Y1));
            float d = point.DistanceSquaredTo(local);
            if (d > best || (d == best && link.Rail?.Mode != Session.DrawingRail.Mode)) continue;
            best = d;
            closest = link;
        }
        if (Session.PlacingInfrastructure == InfrastructureKind.Railway)
        {
            if (closest is { } rail) Session.SetRail(rail);
            return;
        }
        if (Session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad)
        {
            if (closest is { } road) Session.SetSurfaceLanes(road);
            else Session.SetStatus("Shift-click a surface road to apply the selected width.");
            return;
        }
        if (closest != null) JunctionMenu?.OpenLanes(closest, local, ViewSize());
        else Session.SetStatus("Shift-click a highway section to change its lanes.");
    }

    private PerimeterRoad? FindStreet(Vector2 local)
    {
        if (!Layers.Arterials) return null;
        var point = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        float best = 11 / (_camera.Zoom.X * ViewScale.CellPixels);
        best *= best;
        PerimeterRoad? nearest = null;
        foreach (var r in _streets)
        {
            float across = (r.Vertical ? point.X : point.Y) - r.At;
            float along = r.Vertical ? point.Y : point.X;
            float extra = along - Math.Clamp(along, r.Start, r.End);
            float distance = across * across + extra * extra;
            if (distance >= best) continue;
            best = distance;
            nearest = r;
        }
        return nearest;
    }

    private void EditStreet(Vector2 local, int lanes)
    {
        if (FindStreet(local) is { } road) Session.SetPerimeterLanes(road, lanes);
    }

    private void HoverStreet(PerimeterRoad? road)
    {
        if (_hoverStreet == road) return;
        _hoverStreet = road;
        _network.QueueRedraw();
    }

    private InfrastructureView CameraBounds(float zoom)
    {
        var center = _camera.Position / ViewScale.CellPixels;
        var size = ViewSize();
        return InfrastructureView.Camera(center.X, center.Y, size.X, size.Y, zoom * ViewScale.CellPixels);
    }

    private void DrawStreetHover(CanvasItem item, float pixels, float zoom)
    {
        if (_hoverStreet is not { } r) return;
        Vector2 Point(int along) => new Vector2(r.Vertical ? r.At : along, r.Vertical ? along : r.At) * pixels;
        var start = Point(r.Start);
        var end = Point(r.End);
        float width = InfrastructureStyle.LocalWidth;
        item.DrawLine(start, end, InfrastructureStyle.Outline, (width + 4) / zoom, true);
        item.DrawLine(start, end, InfrastructureStyle.Local, width / zoom, true);
    }

    private void DrawNetwork(CanvasItem item)
    {
        _networkCenter = _camera.Position;
        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var view = CameraBounds(zoom);
        foreach (var stroke in _dams)
        {
            if (!view.Intersects(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1)) continue;
            var side = _damBend.TryGetValue(BendKey(stroke), out var known)
                ? known
                : DamArch.Guess(Session.City.HalfBlockAltitudes, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1);
            DrawDamLabel(item, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, side, pixels, zoom, Session.City.Infrastructure.DamName(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1));
        }

        foreach (var plant in Session.City.HydroPlants)
            if (view.Contains(plant.X, plant.Y, EditorConstants.InfrastructureCells))
                DrawHydroMark(item, plant.X, plant.Y, pixels, zoom, 1f);
        if (Session.Tool == PaintTool.Infrastructure && KindVisible(Session.PlacingInfrastructure))
            DrawKindNodes(item, Session.PlacingInfrastructure, pixels, zoom);
        if (Layers.Arterials && !ShowingFlow && Session.Tool == PaintTool.Perimeter)
            DrawStreetHover(item, pixels, zoom);
    }

    private List<InfrastructureLink> DrawnLinks()
    {
        var links = new List<InfrastructureLink>(_links);
        links.RemoveAll(link => link.Kind == InfrastructureKind.Dam);
        var precise = PreciseAqueducts();
        links.RemoveAll(link => precise.Exists(stroke => RoundsTo(stroke, link)));
        return links;
    }

    private sealed class StrokeBatch
    {
        private readonly List<Vector2[]> _lines = [];
        private readonly List<Vector2[]?> _offsets = [];
        private readonly List<float> _widths = [];
        private readonly List<Color> _colors = [];

        private List<Pattern>? _patterns;

        public void Add(Vector2[] points, Vector2[]? offsets, float width, Color color, Pattern? pattern = null)
        {
            // The material is shared across a whole batch.
            if (_lines.Count == 0 && pattern.HasValue) _patterns = [];
            _patterns?.Add(pattern ?? Pattern.Solid);
            _lines.Add(points);
            _offsets.Add(offsets);
            _widths.Add(width);
            _colors.Add(color);
        }

        public ArrayMesh? Build() => ScreenLineMesh.FromPolylines(_lines, _widths, _colors, _offsets, _patterns);

        public void AddLink(InfrastructureLink link, InfrastructureOffset.Layout? layout = null)
        {
            const float pixels = ViewScale.CellPixels;
            Vector2[] points;
            Vector2[]? shifts = null;
            if (layout != null && layout.Pieces.Any(piece => piece.Lane != 0))
            {
                var offsets = new List<OffsetVertex>();
                var path = InfrastructureOffset.Stroke(layout, 11, EditorConstants.InfrastructureCells, offsets);
                points = path.Select(p => new Vector2(p.X, p.Y) * pixels).ToArray();
                shifts = offsets.Select(p => new Vector2(p.X, p.Y)).ToArray();
            }
            else points = [new Vector2(link.X0, link.Y0) * pixels, new Vector2(link.X1, link.Y1) * pixels];

            switch (link.Kind)
            {
                case InfrastructureKind.SurfaceRoad:
                    if (link.Lanes?.Forward >= 2)
                        Add(points, shifts, InfrastructureStyle.BoulevardWidth, InfrastructureStyle.Boulevard, Pattern.Boulevard);
                    else
                        Add(points, shifts, InfrastructureStyle.LocalWidth, InfrastructureStyle.Local, Pattern.Solid);
                    break;
                case InfrastructureKind.Highway:
                    Add(points, shifts, InfrastructureStyle.HighwayWidth(link.Lanes ?? HighwayLanes.Standard),
                        InfrastructureStyle.Highway, Pattern.Highway);
                    break;
                case InfrastructureKind.Railway:
                    var rail = RailSpec.Normalize(link.Rail);
                    Add(points, shifts, InfrastructureStyle.RailWidth(rail), InfrastructureStyle.Rail(rail.Mode).Color,
                        rail.Mode == RailMode.FreightRail ? Pattern.Freight : Pattern.Solid);
                    break;
                default:
                    Add(points, shifts, InfrastructureWidth(link.Kind), InfrastructureColor(link.Kind));
                    break;
            }
        }
    }

    private void RebuildStrokeMeshes()
    {
        _previewAim = null;
        _previewSpans = [];
        ReplaceMesh(_tracePreview, null);
        _kindNodes.Clear();
        _highwayLegs.Clear();
        var streets = new StrokeBatch();
        var lines = new StrokeBatch();
        var utilities = new StrokeBatch();
        var highways = new StrokeBatch();
        const float pixels = ViewScale.CellPixels;
        var links = DrawnLinks();
        foreach (var link in links)
        {
            var a = (link.X0, link.Y0);
            var b = (link.X1, link.Y1);
            if (!_kindNodes.TryGetValue(link.Kind, out var nodes)) _kindNodes[link.Kind] = nodes = [];
            nodes.Add(a);
            nodes.Add(b);
            if (link.Kind == InfrastructureKind.SurfaceRoad)
                streets.AddLink(link);
            else if (link.Kind == InfrastructureKind.Highway)
            {
                _highwayLegs[a] = _highwayLegs.GetValueOrDefault(a) + 1;
                _highwayLegs[b] = _highwayLegs.GetValueOrDefault(b) + 1;
            }
        }

        // Arterials stay on the centerline underneath the wider strokes.
        links.RemoveAll(link => link.Kind == InfrastructureKind.SurfaceRoad);
        _offsetLinks = links;
        foreach (var layout in InfrastructureOffset.PrepareAll(_offsetLinks))
        {
            var link = layout.Link;
            var batch = link.Kind switch
            {
                InfrastructureKind.Highway => highways,
                InfrastructureKind.Railway => lines,
                _ => utilities
            };
            batch.AddLink(link, layout);
        }
        foreach (var stroke in PreciseAqueducts())
            utilities.Add([new Vector2(stroke.X0, stroke.Y0) * pixels, new Vector2(stroke.X1, stroke.Y1) * pixels],
                null, InfrastructureWidth(InfrastructureKind.Aqueduct), InfrastructureColor(InfrastructureKind.Aqueduct));

        ReplaceMesh(_utilities, utilities.Build());
        ReplaceMesh(_arterials, streets.Build());
        ReplaceMesh(_strokes, lines.Build());
        ReplaceMesh(_highways, highways.Build());
    }

    private void RebuildStaticInfrastructure()
    {
        if (_camera == null)
        {
            ReplaceMesh(_damWalls, null);
            ReplaceMesh(_damCrests, null);
            ReplaceMesh(_hydroLines, null);
            return;
        }

        var pixels = ViewScale.CellPixels;
        var grid = Session.City.HalfBlockAltitudes;
        var wallPoints = new List<Vector2>();
        var wallColors = new List<Color>();
        var crestLines = new List<Vector2[]>();
        var crestColors = new List<Color>();
        foreach (var stroke in _dams)
        {
            var side = _damBend.TryGetValue(BendKey(stroke), out var known)
                ? known
                : DamArch.Guess(grid, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1);
            var crest = 0f;
            var thalweg = 0f;
            var knownElevation = grid != null && Reservoir.TryElevations(grid, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, out crest, out thalweg);
            if (grid != null && knownElevation && crest > thalweg)
            {
                foreach (var face in DamFace.Polygons(grid, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, side.X, side.Y))
                {
                    for (var corner = 0; corner < 3; corner++)
                    {
                        wallPoints.Add(new Vector2(face[corner].X, face[corner].Y) * pixels);
                        wallColors.Add(DamShade(face[corner].Altitude, thalweg, crest, 1f));
                    }
                }
            }

            var crestColor = DamShade(crest, thalweg, MathF.Max(crest, thalweg + 1f), 1f);
            foreach (var run in CrestRuns(grid, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, side, crest, pixels))
            {
                crestLines.Add(run);
                crestColors.Add(crestColor);
            }
        }

        ReplaceMesh(_damWalls, ColoredTriangles(wallPoints, wallColors));
        ReplaceMesh(_damCrests, ScreenLineMesh.FromPolylines(crestLines, null, crestColors));

        var hydro = new List<Vector2[]>();
        foreach (var chain in HydroCut.Chains(Session.City.HydroConduits))
        {
            if (chain.Length < 2)
                continue;
            var points = new Vector2[chain.Length];
            for (var index = 0; index < chain.Length; index++)
                points[index] = new Vector2(chain[index].X, chain[index].Y) * pixels;
            hydro.Add(points);
        }

        ReplaceMesh(_hydroLines, ScreenLineMesh.FromPolylines(hydro));
    }

    private static ArrayMesh? ColoredTriangles(List<Vector2> points, List<Color> colors)
    {
        if (points.Count < 3)
            return null;
        var indices = new int[points.Count];
        for (var index = 0; index < indices.Length; index++)
            indices[index] = index;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private List<(int X, int Y, HighwayJunctionKind Kind)> CollectHighwayJunctions()
    {
        var result = new List<(int, int, HighwayJunctionKind)>();
        foreach (var j in Session.City.HighwayJunctions)
            if (HighwayJunctions.IsIntersection(_highwayLegs.GetValueOrDefault((j.X, j.Y))))
                result.Add((j.X, j.Y, j.Kind));
        return result;
    }

    private void DrawKindNodes(CanvasItem item, InfrastructureKind kind, float pixels, float zoom)
    {
        if (kind == InfrastructureKind.Dam)
        {
            DrawDamNodes(item, pixels, zoom);
            return;
        }

        // Keep regional views readable. Active waypoints live on the overlay.
        if (zoom < .004f && kind is InfrastructureKind.SurfaceRoad or InfrastructureKind.Highway or InfrastructureKind.Railway)
            return;
        var visible = VisibleCellRange(Session.City.Width, Session.City.Height, pixels, zoom);
        if (_kindNodes.TryGetValue(kind, out var points))
        {
            item.DrawSetTransform(Vector2.Zero, 0, Vector2.One / zoom);
            foreach (var (x, y) in points)
                DrawTraceNode(item, x, y, visible, pixels * zoom, 1);
            item.DrawSetTransform(Vector2.Zero);
        }

        if (kind == InfrastructureKind.Conduit)
            foreach (var vertex in Session.City.HydroConduits)
                DrawTraceNode(item, vertex.X, vertex.Y, visible, pixels, zoom);
    }

    private void DrawOpenTrace(CanvasItem item)
    {
        if (Session.Tool != PaintTool.Infrastructure || !KindVisible(Session.PlacingInfrastructure)) return;
        float zoom = _camera.Zoom.X;
        const float pixels = ViewScale.CellPixels;
        var visible = VisibleCellRange(Session.City.Width, Session.City.Height, pixels, zoom);
        foreach (var span in Session.OpenTrace)
        {
            if (!IsTransport(span.Kind))
                DrawPlain(item, span.X0, span.Y0, span.X1, span.Y1, PreviewColor(span.Kind), InfrastructureWidth(span.Kind), pixels, zoom);
            DrawTraceNode(item, span.X0, span.Y0, visible, pixels, zoom);
        }
        if (Session.TraceOriginX is int x && Session.TraceOriginY is int y && !Session.HasOpenAqueduct)
            DrawTraceNode(item, x, y, visible, pixels, zoom);
        foreach (var stroke in Session.OpenAqueduct)
        {
            DrawPlain(item, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, PreviewColor(stroke.Kind),
                InfrastructureWidth(stroke.Kind), pixels, zoom);
            DrawTraceNode(item, stroke.X0, stroke.Y0, visible, pixels, zoom);
        }
        if (Session.PlacingInfrastructure == InfrastructureKind.Aqueduct && Session.TryWaterTip(out var tipX, out var tipY))
            DrawTraceNode(item, tipX, tipY, visible, pixels, zoom);
        if (Session.DamOriginX is float damX && Session.DamOriginY is float damY)
            DrawTraceNode(item, damX, damY, visible, pixels, zoom);
    }

    private static void DrawTraceNode(CanvasItem item, float x, float y, (int X0, int Y0, int X1, int Y1) visible, float pixels, float zoom)
    {
        if (x < visible.X0 || y < visible.Y0 || x > visible.X1 || y > visible.Y1)
            return;
        var radius = 5.5f / zoom;
        var at = new Vector2(x, y) * pixels;
        item.DrawCircle(at, radius + 1.6f / zoom, new Color(0.15f, 0.12f, 0.05f, 0.95f));
        item.DrawCircle(at, radius, new Color(1f, 0.86f, 0.18f, 1f));
    }

    private void DrawDamNodes(CanvasItem item, float pixels, float zoom)
    {
        var points = new List<Vector2>();
        foreach (var stroke in Session.City.Infrastructure.Strokes(InfrastructureKind.Dam))
        {
            points.Add(new Vector2(stroke.X0, stroke.Y0));
            points.Add(new Vector2(stroke.X1, stroke.Y1));
        }


        var visible = VisibleCellRange(Session.City.Width, Session.City.Height, pixels, zoom);
        var radius = 5.5f / zoom;
        var ring = radius + 1.6f / zoom;
        foreach (var point in points)
        {
            if (point.X < visible.X0 || point.Y < visible.Y0 || point.X > visible.X1 || point.Y > visible.Y1)
                continue;
            var at = point * pixels;
            item.DrawCircle(at, ring, new Color(0.15f, 0.12f, 0.05f, 0.95f));
            item.DrawCircle(at, radius, new Color(1f, 0.86f, 0.18f, 1f));
        }
    }

    private static Vector2[] OffsetPoints(InfrastructureOffset.Layout layout, float pixels, float zoom)
    {
        var link = layout.Link;
        var pitch = 11f / (pixels * zoom);
        const float returning = EditorConstants.InfrastructureCells;
        var stroke = InfrastructureOffset.Stroke(layout, pitch, returning);
        if (stroke.Count < 2)
            return [new Vector2(link.X0, link.Y0) * pixels, new Vector2(link.X1, link.Y1) * pixels];

        var points = new Vector2[stroke.Count];
        for (var index = 0; index < stroke.Count; index++)
            points[index] = new Vector2(stroke[index].X, stroke[index].Y) * pixels;
        return points;
    }

    private static bool IsTransport(InfrastructureKind kind) =>
        kind is InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad or InfrastructureKind.Railway;

    // Camera motion alone never invalidates the screen-space preview mesh.
    private void RefreshTransportPreview()
    {
        bool active = Session.Tool == PaintTool.Infrastructure && IsTransport(Session.PlacingInfrastructure);
        if (!active || (!Session.HasTraceOrigin && _previewAim == null && _previewSpans.Length == 0)) return;

        InfrastructureSpan? aim = _hasMouse && TryMeasureVertex(_localMouse, out int x, out int y)
            && Session.TryPreviewTrace(x, y, out var span) ? span : null;
        if (_previewAim == aim && _previewSpans.SequenceEqual(Session.OpenTrace)) return;
        _previewAim = aim;
        _previewSpans = Session.OpenTrace.ToArray();
        var batch = new StrokeBatch();
        void Add(InfrastructureSpan s)
        {
            var link = new InfrastructureLink(s.Kind, s.X0, s.Y0, s.X1, s.Y1, s.Lanes, s.Rail);
            batch.AddLink(link, s.Kind == InfrastructureKind.SurfaceRoad ? null : InfrastructureOffset.Prepare(link, _offsetLinks));
        }
        foreach (var open in _previewSpans) Add(open);
        if (aim.HasValue) Add(aim.Value);
        ReplaceMesh(_tracePreview, batch.Build());
    }

    private static Color PreviewColor(InfrastructureKind kind) =>
        new(InfrastructureColor(kind), InfrastructureStyle.PreviewAlpha);

    private void DrawUtilityPreview(CanvasItem item, InfrastructureLink link, float pixels, float zoom)
    {
        var points = OffsetPoints(InfrastructureOffset.Prepare(link, _offsetLinks), pixels, zoom);
        if (points.Length >= 2)
            item.DrawPolyline(points, PreviewColor(link.Kind), InfrastructureWidth(link.Kind) / zoom);
    }

    private static float InfrastructureWidth(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.Dam => 6f,
        InfrastructureKind.Conduit => 5f,
        _ => 4f,
    };

    private static Color InfrastructureColor(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.Aqueduct => new Color(0.25f, 0.62f, 0.78f, 0.95f),
        InfrastructureKind.PowerGrid => new Color(0.95f, 0.84f, 0.22f, 0.95f),
        InfrastructureKind.Dam => new Color(0.78f, 0.64f, 0.42f, 0.95f),
        InfrastructureKind.Conduit => new Color(0.35f, 0.78f, 0.95f, 0.95f),
        _ => new Color(0.72f, 0.74f, 0.78f, 0.95f),
    };

    /// <summary>
    /// River strokes in view pixels. With <paramref name="byFlow"/>, thin reaches are drawn first and each
    /// reach is scaled by the square root of its flow divided by 1,000 L/s. Otherwise every reach is the same width.
    /// </summary>
    private static Vector2[][] RiverLines(Vector2 size, bool byFlow, out float[] scales)
    {
        _ = TerrainBackdrop.Rivers;
        var edges = RiverCourse.Graph.Edges;
        var order = new int[edges.Count];
        for (var index = 0; index < order.Length; index++)
            order[index] = index;
        if (byFlow)
            Array.Sort(order, (left, right) => edges[left].LitersPerSecond.CompareTo(edges[right].LitersPerSecond));
        var lines = new Vector2[edges.Count][];
        scales = new float[edges.Count];
        const float referenceLitersPerSecond = 1000f;
        for (var index = 0; index < order.Length; index++)
        {
            var edge = edges[order[index]];
            var course = edge.Course;
            var points = new Vector2[course.Length];
            for (var point = 0; point < course.Length; point++)
                points[point] = new Vector2(course[point].X * size.X, course[point].Y * size.Y);
            lines[index] = points;
            scales[index] = byFlow
                ? MathF.Sqrt(MathF.Max(edge.LitersPerSecond, 0f) / referenceLitersPerSecond)
                : 1f;
        }

        return lines;
    }

    private void ReportZoom()
    {
        if (_camera == null)
            return;
        var zoom = _camera.Zoom.X;
        if (Mathf.IsEqualApprox(zoom, _reportedZoom))
            return;
        _reportedZoom = zoom;
        ZoomChanged?.Invoke(zoom);
    }

    public void DrawGhost(Node2D overlay)
    {
        DrawOpenTrace(overlay);
        DrawCityPlanGhost(overlay);
        DrawMeasure(overlay);

        if (!_hasMouse || Session.Tool is not (PaintTool.Stamp or PaintTool.Zoning))
            return;
        if (!TryCell(_localMouse, out var x, out var y))
            return;

        if (Session.TryCityBlockOrigin(x, y, out var originX, out var originY))
            DrawCityBrush(overlay, originX, originY);
    }

    private void DrawCityBrush(Node2D overlay, int originX, int originY)
    {
        StampBrush.Collect(originX, originY, Session.City.Width, Session.City.Height, Session.Brush, Session.BrushSize, _brushCells);
        if (_brushCells.Count <= 256)
        {
            foreach (var cell in _brushCells)
            {
                var legal = StampRules.CanPlaceIntoCity(Session.City, cell.X, cell.Y, out _);
                var tint = legal ? new Color(1, 1, 1, 0.55f) : new Color(1f, 0.4f, 0.35f, 0.55f);
                const float side = EditorConstants.BlockCells * ViewScale.CellPixels;
                overlay.DrawRect(new Rect2(cell.X * ViewScale.CellPixels, cell.Y * ViewScale.CellPixels, side, side), tint);
            }
        }

        var step = EditorConstants.BlockCells;
        var pixels = ViewScale.CellPixels;
        var (offset, radius) = StampBrush.Center(Session.BrushSize);
        var center = new Vector2(
            (float)(originX + (offset + 0.5) * step) * pixels,
            (float)(originY + (offset + 0.5) * step) * pixels);
        var color = new Color(1f, 1f, 1f, 0.9f);
        var width = ScreenLineWidth(2f);
        if (Session.Brush == StampBrushShape.Circle)
        {
            var reach = (float)(radius * step * pixels);
            if (_brushCells.Count > 256)
                overlay.DrawCircle(center, reach, new Color(1f, 1f, 1f, 0.16f));
            overlay.DrawArc(center, reach, 0f, Mathf.Tau, 96, color, width, true);
            return;
        }

        var low = (Session.BrushSize - 1) / 2;
        var span = Session.BrushSize * step * pixels;
        var rect = new Rect2((originX - low * step) * pixels, (originY - low * step) * pixels, span, span);
        if (_brushCells.Count > 256)
            overlay.DrawRect(rect, new Color(1f, 1f, 1f, 0.16f), true);
        overlay.DrawRect(rect, color, false, width);
    }

    private bool TryClipToView(Vector2 from, Vector2 to, out Vector2 clippedFrom, out Vector2 clippedTo, float padding = 32f)
    {
        var zoom = Mathf.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var half = ViewSize() * 0.5f / zoom;
        var margin = padding / zoom;
        var min = _camera.Position - half - new Vector2(margin, margin);
        var max = _camera.Position + half + new Vector2(margin, margin);
        return ClipSegment(from, to, min, max, out clippedFrom, out clippedTo);
    }

    private static bool ClipSegment(Vector2 from, Vector2 to, Vector2 min, Vector2 max, out Vector2 clippedFrom, out Vector2 clippedTo)
    {
        clippedFrom = from;
        clippedTo = to;
        var delta = to - from;
        var t0 = 0f;
        var t1 = 1f;
        if (!ClipAxis(-delta.X, from.X - min.X, ref t0, ref t1)
            || !ClipAxis(delta.X, max.X - from.X, ref t0, ref t1)
            || !ClipAxis(-delta.Y, from.Y - min.Y, ref t0, ref t1)
            || !ClipAxis(delta.Y, max.Y - from.Y, ref t0, ref t1))
            return false;

        clippedFrom = from + delta * t0;
        clippedTo = from + delta * t1;
        return true;
    }

    private static bool ClipAxis(float direction, float distance, ref float t0, ref float t1)
    {
        if (Mathf.IsZeroApprox(direction))
            return distance >= 0f;
        var t = distance / direction;
        if (direction < 0f)
        {
            if (t > t1)
                return false;
            if (t > t0)
                t0 = t;
        }
        else
        {
            if (t < t0)
                return false;
            if (t < t1)
                t1 = t;
        }

        return true;
    }

    private void DrawCityGrid(CanvasItem item, int cellsWide, int cellsHigh)
    {
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var pixels = ViewScale.CellPixels;
        var step = EditorConstants.BlockCells;
        var gap = step * pixels * zoom;
        var alpha = Mathf.Clamp((gap - 4f) / 18f, 0f, 1f) * 0.82f;
        if (gap <= GridMinGap)
            return;

        var ink = new Color("464c5a5a");
        var color = new Color(ink.R, ink.G, ink.B, alpha);
        var width = 1.15f / zoom;
        var visible = VisibleCellRange(cellsWide, cellsHigh, pixels, zoom, GridPanPixels);
        DrawBlockLines(item, visible.X0, visible.X1, step, cellsWide, cellsHigh, pixels, vertical: true, color, width);
        DrawBlockLines(item, visible.Y0, visible.Y1, step, cellsWide, cellsHigh, pixels, vertical: false, color, width);
    }

    private (int X0, int Y0, int X1, int Y1) VisibleCellRange(int cellsWide, int cellsHigh, float pixels, float zoom, float padding = 8f)
    {
        var half = ViewSize() * 0.5f / zoom;
        var margin = padding / zoom;
        var min = _camera.Position - half - new Vector2(margin, margin);
        var max = _camera.Position + half + new Vector2(margin, margin);
        return (
            Mathf.Clamp(Mathf.FloorToInt(min.X / pixels), 0, cellsWide),
            Mathf.Clamp(Mathf.FloorToInt(min.Y / pixels), 0, cellsHigh),
            Mathf.Clamp(Mathf.CeilToInt(max.X / pixels), 0, cellsWide),
            Mathf.Clamp(Mathf.CeilToInt(max.Y / pixels), 0, cellsHigh));
    }

    private void DrawBlockLines(
        CanvasItem item,
        int firstCell,
        int lastCell,
        int step,
        int cellsWide,
        int cellsHigh,
        float pixels,
        bool vertical,
        Color color,
        float width)
    {
        var start = firstCell - firstCell % step;
        var length = (vertical ? cellsHigh : cellsWide) * pixels;
        for (var cell = start; cell <= lastCell; cell += step)
        {
            var at = cell * pixels;
            var from = vertical ? new Vector2(at, 0) : new Vector2(0, at);
            var to = vertical ? new Vector2(at, length) : new Vector2(length, at);
            if (!TryClipToView(from, to, out var clippedFrom, out var clippedTo, GridPanPixels))
                continue;
            item.DrawLine(clippedFrom, clippedTo, color, width);
        }
    }

    private float ScreenLineWidth(float screenPixels) =>
        Mathf.Min(screenPixels / _camera.Zoom.X, 2f);

    private void RebuildBlocks()
    {
        _mapBlocks = MapParcels.CaptureParcels(Session.City);
        _blockIndex.Rebuild(_mapBlocks);
        _cityBlocks.Mesh = CityMeshBuilder.Build(Session.City.Placements, ViewScale.CellPixels);
    }

    private void FrameCurrent(Vector2 view)
    {
        var world = new Vector2(Session.City.Width, Session.City.Height) * ViewScale.CellPixels;
        _camera.Position = world * 0.5f;
        var outside = (MapRulerState.OffsetCells + MapRulerState.ThicknessCells) * 2f * ViewScale.CellPixels;
        var framed = world + Vector2.One * outside;
        const float pad = 1.22f;
        var zoomX = view.X / (framed.X * pad);
        var zoomY = view.Y / (framed.Y * pad);
        var zoom = Mathf.Clamp(Mathf.Min(zoomX, zoomY), ViewScale.MinZoom, ViewScale.MaxZoom);
        _camera.Zoom = new Vector2(zoom, zoom);
        _cameraDirty = true;
    }

    public bool PointerOverValue(Vector2 globalPosition) =>
        OverValue(Info, globalPosition) || OverValue(HydroMenu, globalPosition);

    private static bool OverValue(Control? control, Vector2 globalPosition)
    {
        if (control is not { Visible: true })
            return false;
        if (control is Slider or SpinBox or LineEdit)
            return control.GetGlobalRect().HasPoint(globalPosition);
        foreach (var child in control.GetChildren())
        {
            if (child is Control nested && OverValue(nested, globalPosition))
                return true;
        }

        return false;
    }

    public void ZoomAt(Vector2 globalPosition, bool zoomIn)
    {
        if (Host == null)
            return;
        _localMouse = HostPoint(Host, globalPosition);
        if (TryRuler(_localMouse, out var horizontal))
        {
            AdjustRulerSpacing(horizontal, zoomIn ? -1 : 1);
            return;
        }

        const float step = 1.1992f;
        ZoomBy(zoomIn ? step : 1f / step);
    }

    private void ZoomBy(float factor)
    {
        var oldZoom = _camera.Zoom.X;
        var newZoom = Mathf.Clamp(oldZoom * factor, ViewScale.MinZoom, ViewScale.MaxZoom);
        if (Mathf.IsEqualApprox(oldZoom, newZoom))
            return;

        _autoFrame = false;
        CloseJunctionMenu();
        var before = ScreenToWorld(_localMouse, oldZoom);
        _camera.Zoom = new Vector2(newZoom, newZoom);
        var after = ScreenToWorld(_localMouse, newZoom);
        _camera.Position += before - after;
        ClampCamera();
        _cameraDirty = true;
    }

    public bool CloseJunctionMenu()
    {
        if (JunctionMenu is not { Visible: true })
            return false;
        JunctionMenu.Close();
        return true;
    }

    public bool CloseInfo()
    {
        ClearFillPreview();
        if (Info is not { Visible: true })
            return false;
        Info.Close();
        return true;
    }

    public bool CloseHydroMenu()
    {
        if (HydroMenu is not { Visible: true })
            return false;
        HydroMenu.Close();
        return true;
    }

    private bool TryAqueductDam(float x, float y, out float nearX, out float nearY)
    {
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var reach = 12f / (zoom * ViewScale.CellPixels);
        var grid = Session.City.HalfBlockAltitudes;
        var best = reach;
        var found = false;
        nearX = x;
        nearY = y;
        foreach (var candidate in Session.City.Infrastructure.Strokes(InfrastructureKind.Dam))
        {
            var side = _damBend.TryGetValue(BendKey(candidate), out var known)
                ? known
                : DamArch.Guess(grid, candidate.X0, candidate.Y0, candidate.X1, candidate.Y1);
            if (!DamFace.TryAttach(grid, candidate.X0, candidate.Y0, candidate.X1, candidate.Y1, side.X, side.Y, x, y, best, out var attachX, out var attachY, out var distance) || distance >= best && found)
                continue;
            best = distance;
            nearX = attachX;
            nearY = attachY;
            found = true;
        }

        return found;
    }

    private List<InfrastructureStroke> PreciseAqueducts()
    {
        var strokes = new List<InfrastructureStroke>();
        foreach (var stroke in Session.City.Infrastructure.Strokes(InfrastructureKind.Aqueduct))
        {
            if (!OnGrid(stroke))
                strokes.Add(stroke);
        }

        return strokes;
    }

    private static bool OnGrid(InfrastructureStroke stroke) =>
        WholeCell(stroke.X0) && WholeCell(stroke.Y0) && WholeCell(stroke.X1) && WholeCell(stroke.Y1);

    private static bool WholeCell(float value) => MathF.Abs(value - MathF.Round(value)) <= 0.001f;

    private static bool RoundsTo(InfrastructureStroke stroke, InfrastructureLink link)
    {
        if (link.Kind != stroke.Kind)
            return false;
        var x0 = (int)MathF.Round(stroke.X0);
        var y0 = (int)MathF.Round(stroke.Y0);
        var x1 = (int)MathF.Round(stroke.X1);
        var y1 = (int)MathF.Round(stroke.Y1);
        return x0 == link.X0 && y0 == link.Y0 && x1 == link.X1 && y1 == link.Y1
            || x0 == link.X1 && y0 == link.Y1 && x1 == link.X0 && y1 == link.Y0;
    }

    private static void DrawPlain(CanvasItem item, float x0, float y0, float x1, float y1, Color color, float width, float pixels, float zoom)
    {
        item.DrawLine(new Vector2(x0, y0) * pixels, new Vector2(x1, y1) * pixels, color, width / zoom);
    }

    private bool TryDamTarget(float x, float y, out InfrastructureStroke dam, bool includeLake = true)
    {
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var reach = 12f / (zoom * ViewScale.CellPixels);
        var grid = Session.City.HalfBlockAltitudes;
        var best = reach;
        var found = false;
        dam = default;
        foreach (var candidate in _dams)
        {
            var side = _damBend.TryGetValue(BendKey(candidate), out var known)
                ? known
                : DamArch.Guess(grid, candidate.X0, candidate.Y0, candidate.X1, candidate.Y1);
            if (!DamFace.TryHit(grid, candidate.X0, candidate.Y0, candidate.X1, candidate.Y1, side.X, side.Y, x, y, best, out var distance) || distance >= best && found)
                continue;
            best = distance;
            dam = candidate;
            found = true;
        }

        if (found)
            return true;
        return includeLake && Reservoir.TryOwner(_damWater, x, y, out dam);
    }

    private void InspectHere()
    {
        if (!TryMapPoint(_localMouse, out var cellX, out var cellY))
        {
            CloseInfo();
            CloseHydroMenu();
            return;
        }

        if ((FeatureFlags.ShowWaterAndPowerTools || _simulation != null) && Session.TryHydroAt(cellX, cellY, out var plant))
        {
            CloseInfo();
            var report = Session.HydroReport(plant);
            if (FeatureFlags.ShowWaterAndPowerTools || _simulation == null)
                HydroMenu?.Open(plant, report, _localMouse, ViewSize());
            else
                Info?.Open("Hydro plant", [$"Power {report.PowerMegawatts:N1} MW",
                    report.Note ?? $"Head {report.DifferenceMeters:N1} m · Flow {report.FlowCubicMetersPerSecond:N1} m³/s"],
                    _localMouse, ViewSize());
            return;
        }

        CloseHydroMenu();
        if (_simulation != null)
        {
            // Give the dam face priority without writing measured capacity into the city.
            if (TryDamTarget(cellX, cellY, out var dam, includeLake: false) &&
                Session.TryInspectStroke(dam, out var name, out var facts, out _, out _, out _, rememberMeasurements: false))
            {
                Info?.Open(name, facts, _localMouse, ViewSize());
                return;
            }
            int bx = (int)cellX / EditorConstants.BlockCells, by = (int)cellY / EditorConstants.BlockCells;
            int zone = _simulation.ZoneAt(bx, by);
            if (zone >= 0)
            {
                CloseInfo();
                ZoneSelected?.Invoke(zone, bx, by);
                return;
            }
        }
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var reach = 12f / (zoom * ViewScale.CellPixels);
        var inspected = Session.TryInspect(cellX, cellY, reach, out var title, out var lines, out var damFrom, out var damTo, out var damName);
        if (!inspected && Reservoir.TryOwner(_damWater, cellX, cellY, out var lakeDam))
            inspected = Session.TryInspectStroke(lakeDam, out title, out lines, out damFrom, out damTo, out damName);
        if (!inspected || (!FeatureFlags.ShowWaterAndPowerTools && damFrom >= 0))
        {
            CloseInfo();
            return;
        }

        ClearFillPreview();
        if (damFrom >= 0)
        {
            FillSlice[] slices = [];
            var stroke = default(InfrastructureStroke);
            if (Session.TryDamStroke(damFrom, damTo, out stroke) && Session.City.HalfBlockAltitudes is { } grid)
            {
                slices = Reservoir.Slices(grid, stroke);
                Session.ApplyDamCapacity(damFrom, damTo, Reservoir.VolumeBelow(slices, 0), lines);
            }
            var shown = stroke;
            Info?.Open(title, lines, _localMouse, ViewSize(), damName, name => Session.SetDamName(damFrom, damTo, name), slices, index => ShowFill(shown, slices, index));
        }
        else
            Info?.Open(title, lines, _localMouse, ViewSize());
    }

    private void ShowFill(InfrastructureStroke dam, FillSlice[] slices, int index)
    {
        if ((uint)index >= (uint)slices.Length)
            return;
        _fillDam = dam;
        _fillLakes = slices[index].Lakes;
        _fillLevel = slices[index].LevelMeters;
        _reservoirStamp = "";
        EnsureReservoir();
    }

    private void ClearFillPreview()
    {
        if (_fillDam == null)
            return;
        _fillDam = null;
        _fillLakes = [];
        _fillLevel = 0f;
        _reservoirStamp = "";
        EnsureReservoir();
    }

    private bool TryHitHighwayJunction(Vector2 local, out int x, out int y, out int legs)
    {
        x = 0;
        y = 0;
        legs = 0;
        var best = 12f * 12f;
        var hit = false;
        foreach (var (node, count) in _highwayLegs)
        {
            if (count < 3) continue;
            var delta = WorldToScreen(node.X, node.Y) - local;
            if (delta.LengthSquared() > best)
                continue;
            best = delta.LengthSquared();
            x = node.X;
            y = node.Y;
            legs = count;
            hit = true;
        }

        return hit;
    }

    private Vector2 WorldToScreen(int cellX, int cellY)
    {
        var world = new Vector2(cellX, cellY) * ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        return (world - _camera.Position) * zoom + ViewSize() * 0.5f;
    }

    private Vector2 ScreenToWorld(Vector2 localPixel, float zoom)
    {
        var size = ViewSize();
        return _camera.Position + (localPixel - size * 0.5f) / zoom;
    }

    private Vector2 ViewSize()
    {
        if (Host != null && Host.Size.X > 10)
            return Host.Size;
        var size = GetViewportRect().Size;
        return size.X > 10 ? size : new Vector2(1100, 800);
    }

    private void DrawCityPlanGhost(Node2D overlay)
    {
        if (!_hasMouse)
            return;

        if (Session.Tool == PaintTool.Gateway && TryMeasureVertex(_localMouse, out int gx, out int gy))
        {
            const int step = EditorConstants.InfrastructureCells;
            Vector2 point = new Vector2(Mathf.Round((float)gx / step), Mathf.Round((float)gy / step)) * (step * ViewScale.CellPixels);
            if (Session.DrawingGateway == CityGatewayKind.RailDepot)
            {
                if (!TryMapPoint(_localMouse, out float x, out float y) ||
                    !CityGateway.TrySnapDepot(Session.City, x, y, out gx, out gy)) return;
                point = new Vector2(gx, gy) * ViewScale.CellPixels;
            }
            overlay.DrawCircle(point, ScreenLineWidth(9), new Color("5bfcffd0"), false, ScreenLineWidth(2));
            return;
        }
        if (Session.Tool is PaintTool.AreaDelete or PaintTool.RestoreArea && TryMeasureVertex(_localMouse, out var areaX, out var areaY)
            && Session.TryPreviewArea(areaX, areaY, out var left, out var top, out var right, out var bottom))
        {
            var pixels = ViewScale.CellPixels;
            var rect = new Rect2(left * pixels, top * pixels, (right - left) * pixels, (bottom - top) * pixels);
            bool restore = Session.Tool == PaintTool.RestoreArea;
            overlay.DrawRect(rect, restore ? new Color("27f5ff40") : new Color(0.86f, 0.32f, 0.28f, 0.28f), true);
            overlay.DrawRect(rect, restore ? new Color("66ffff") : new Color(0.92f, 0.45f, 0.4f, 0.95f), false, 2f / Math.Max(_camera.Zoom.X, ViewScale.MinZoom));
            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.Dam)
        {
            if (TryMapPoint(_localMouse, out var aimX, out var aimY))
                DrawDamGhost(overlay, aimX, aimY);
            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.Conduit)
        {
            DrawHydroGhost(overlay);
            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.Aqueduct
            && TryMapPoint(_localMouse, out var aqueductX, out var aqueductY))
        {
            var onDam = TryAqueductDam(aqueductX, aqueductY, out var damX, out var damY);
            if (Session.TryPreviewAqueduct(onDam ? damX : aqueductX, onDam ? damY : aqueductY, onDam, out var water))
            {
                var pixels = ViewScale.CellPixels;
                var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
                if (OnGrid(water))
                {
                    var preview = new InfrastructureLink(water.Kind, (int)MathF.Round(water.X0), (int)MathF.Round(water.Y0), (int)MathF.Round(water.X1), (int)MathF.Round(water.Y1));
                    DrawUtilityPreview(overlay, preview, pixels, zoom);
                }
                else
                    DrawPlain(overlay, water.X0, water.Y0, water.X1, water.Y1, PreviewColor(water.Kind), InfrastructureWidth(water.Kind), pixels, zoom);
            }

            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && TryMeasureVertex(_localMouse, out var cornerX, out var cornerY)
            && Session.TryPreviewTrace(cornerX, cornerY, out var span))
        {
            var pixels = ViewScale.CellPixels;
            if (!IsTransport(span.Kind))
            {
                var preview = new InfrastructureLink(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Lanes, span.Rail);
                DrawUtilityPreview(overlay, preview, pixels, Math.Max(_camera.Zoom.X, ViewScale.MinZoom));
            }
            if (TryStretchChange(span.X0, span.Y0, span.X1, span.Y1, out var change))
                DrawElevationTip(overlay, change);
        }
    }

    private void DrawHydroGhost(Node2D overlay)
    {
        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        if (!Session.HasHydroOrigin && !Session.HasTraceOrigin && TryMapPoint(_localMouse, out var mapX, out var mapY)
            && Session.TryHydroFootprint(mapX, mapY, out var originX, out var originY))
            DrawHydroMark(overlay, originX, originY, pixels, zoom, 0.45f);

        if (!TryMeasureVertex(_localMouse, out var cornerX, out var cornerY)
            || !Session.TryPreviewConduit(cornerX, cornerY, out var span))
            return;

        var endX = (float)span.X1;
        var endY = (float)span.Y1;
        if (HydroRoute.TryClip([span], Session.City.Infrastructure.Strokes(InfrastructureKind.Dam), out var clipped))
        {
            endX = clipped[^1].X;
            endY = clipped[^1].Y;
        }

        overlay.DrawLine(
            new Vector2(span.X0, span.Y0) * pixels,
            new Vector2(endX, endY) * pixels,
            PreviewColor(InfrastructureKind.Conduit),
            InfrastructureWidth(InfrastructureKind.Conduit) / zoom,
            true);
        if (TryStretchChange(span.X0, span.Y0, span.X1, span.Y1, out var change))
            DrawElevationTip(overlay, change);
    }

    private static void DrawHydroMark(CanvasItem item, int originX, int originY, float pixels, float zoom, float alpha)
    {
        var size = EditorConstants.InfrastructureCells * pixels;
        var rect = new Rect2(originX * pixels, originY * pixels, size, size);
        var fill = new Color(0.10f, 0.32f, 0.42f, 0.92f * alpha);
        var edge = new Color(0.45f, 0.86f, 0.95f, 0.95f * alpha);
        var turbine = new Color(0.72f, 0.93f, 0.96f, alpha);
        var bolt = new Color(0.95f, 0.84f, 0.22f, alpha);
        item.DrawRect(rect, fill, true);
        item.DrawRect(rect, edge, false, Math.Max(1f, 2f / zoom));

        var center = new Vector2(rect.Position.X + size * 0.40f, rect.Position.Y + size * 0.54f);
        var radius = size * 0.22f;
        var line = Math.Max(1f, 2f / zoom);
        item.DrawArc(center, radius, 0f, MathF.Tau, 28, turbine, line, true);
        item.DrawCircle(center, radius * 0.18f, turbine);
        for (var blade = 0; blade < 6; blade++)
        {
            var angle = blade * MathF.Tau / 6f - 0.4f;
            var inner = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius * 0.28f;
            var outer = center + new Vector2(MathF.Cos(angle + 0.55f), MathF.Sin(angle + 0.55f)) * radius * 0.92f;
            item.DrawLine(inner, outer, turbine, line, true);
        }

        var boltCenter = new Vector2(rect.Position.X + size * 0.74f, rect.Position.Y + size * 0.42f);
        var boltScale = size * 0.16f;
        Vector2[] shape =
        [
            new(0.05f, -1f),
            new(-0.55f, 0.05f),
            new(-0.08f, 0.05f),
            new(-0.28f, 1f),
            new(0.55f, -0.08f),
            new(0.08f, -0.08f),
        ];
        var polygon = new Vector2[shape.Length];
        for (var index = 0; index < shape.Length; index++)
            polygon[index] = boltCenter + shape[index] * boltScale;
        var colors = new Color[polygon.Length];
        Array.Fill(colors, bolt);
        item.DrawPolygon(polygon, colors);
    }

    private void DrawDamGhost(Node2D overlay, float aimX, float aimY)
    {
        if (Session.DamOriginX is not float originX || Session.DamOriginY is not float originY)
            return;

        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        var origin = new Vector2(originX, originY) * pixels;
        var color = InfrastructureColor(InfrastructureKind.Dam);
        overlay.DrawArc(origin, 8f / zoom, 0f, MathF.Tau, 24, new Color(color.R, color.G, color.B, 0.8f), 2f / zoom, true);
        if (!Session.TryPreviewDam(aimX, aimY, out var endX, out var endY))
            return;

        var side = DamArch.Guess(Session.City.HalfBlockAltitudes, originX, originY, endX, endY);
        DrawDamArc(overlay, Session.City.HalfBlockAltitudes, originX, originY, endX, endY, side, pixels, zoom, InfrastructureStyle.PreviewAlpha, null);
        var cells = MathF.Sqrt((endX - originX) * (endX - originX) + (endY - originY) * (endY - originY));
        var note = DamLength(cells * EditorConstants.CellSizeMeters);
        if (Session.City.HalfBlockAltitudes is { } altitudes)
            note = $"{note} · {DamLength(Reservoir.MaximumHeight(altitudes, originX, originY, endX, endY))} high";
        var river = Session.DamRiverNote(originX, originY, endX, endY);
        if (river.Length > 0)
            note = $"{note} · {river}";
        DrawCursorNote(overlay, note);
    }

    private static void DrawDamArc(CanvasItem item, HalfBlockAltitudes? grid, float x0, float y0, float x1, float y1, (float X, float Y) side, float pixels, float zoom, float alpha, string? name)
    {
        var crest = 0f;
        var thalweg = 0f;
        var known = grid != null && Reservoir.TryElevations(grid, x0, y0, x1, y1, out crest, out thalweg);

        if (grid != null && known && crest > thalweg)
            DrawDamFaces(item, DamFace.Polygons(grid, x0, y0, x1, y1, side.X, side.Y), pixels, thalweg, crest, alpha);

        var crestColor = DamShade(crest, thalweg, MathF.Max(crest, thalweg + 1f), alpha);
        var width = 2.4f / Math.Max(zoom, 0.001f);
        foreach (var run in CrestRuns(grid, x0, y0, x1, y1, side, crest, pixels))
            item.DrawPolyline(run, crestColor, width, true);
        DrawDamLabel(item, x0, y0, x1, y1, side, pixels, zoom, name);
    }

    private static List<Vector2[]> CrestRuns(HalfBlockAltitudes? grid, float x0, float y0, float x1, float y1, (float X, float Y) side, float crest, float pixels)
    {
        var runs = new List<Vector2[]>();
        var run = new List<Vector2>();
        void Flush()
        {
            if (run.Count >= 2)
                runs.Add(run.ToArray());
            run.Clear();
        }

        const int steps = 48;
        for (var step = 0; step <= steps; step++)
        {
            var t = step / (float)steps;
            var point = DamArch.At(x0, y0, x1, y1, side.X, side.Y, t);
            var buried = grid != null && grid.TrySample(point.X, point.Y, out var ground) && crest <= ground;
            if (buried)
            {
                Flush();
                continue;
            }

            run.Add(new Vector2(point.X, point.Y) * pixels);
        }

        Flush();
        return runs;
    }

    private static void DrawDamLabel(CanvasItem item, float x0, float y0, float x1, float y1, (float X, float Y) side, float pixels, float zoom, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;
        var font = ThemeDB.FallbackFont;
        const int fontSize = 18;
        var textWidth = font.GetStringSize(name, HorizontalAlignment.Left, -1, fontSize).X;
        var label = DamArch.At(x0, y0, x1, y1, side.X, side.Y, 0.5f);
        var scale = 1f / Math.Max(zoom, 0.001f);
        item.DrawSetTransform(new Vector2(label.X, label.Y) * pixels, 0, new Vector2(scale, scale));
        item.DrawString(font, new Vector2(-textWidth * 0.5f, -14f), name, HorizontalAlignment.Left, -1, fontSize, new Color(0.97f, 0.94f, 0.84f, 0.95f));
        item.DrawSetTransform(Vector2.Zero);
    }

    private static void DrawDamFaces(CanvasItem item, List<DamFace.Vertex[]> faces, float pixels, float thalweg, float crest, float alpha)
    {
        if (faces.Count == 0)
            return;

        var points = new Vector2[faces.Count * 3];
        var colors = new Color[faces.Count * 3];
        var indices = new int[faces.Count * 3];
        var vertex = 0;
        foreach (var face in faces)
        {
            for (var corner = 0; corner < 3; corner++)
            {
                points[vertex] = new Vector2(face[corner].X, face[corner].Y) * pixels;
                colors[vertex] = DamShade(face[corner].Altitude, thalweg, crest, alpha);
                indices[vertex] = vertex;
                vertex++;
            }
        }

        // DrawPolygon triangulates again from absolute coordinates and rejects these thin triangles.
        RenderingServer.CanvasItemAddTriangleArray(
            item.GetCanvasItem(),
            indices,
            points,
            colors,
            Array.Empty<Vector2>(),
            Array.Empty<int>(),
            Array.Empty<float>(),
            default,
            -1);
    }

    private static Color DamShade(float altitude, float thalweg, float crest, float alpha)
    {
        var span = MathF.Max(crest - thalweg, 0.001f);
        var lift = Math.Clamp((altitude - thalweg) / span, 0f, 1f);
        var low = new Color(0.32f, 0.21f, 0.12f, alpha);
        var high = new Color(0.90f, 0.74f, 0.44f, alpha);
        return low.Lerp(high, lift);
    }

    private static string DamLength(float meters)
    {
        var whole = (int)MathF.Round(meters);
        return whole >= 1000
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{whole / 1000f:0.0} km")
            : $"{whole} m";
    }

    private void DrawCursorNote(CanvasItem overlay, string text)
    {
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        const int fontSize = 22;
        const float pad = 10f;
        var font = ThemeDB.FallbackFont;
        var textWidth = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
        var lineHeight = font.GetHeight(fontSize);
        var cursor = ScreenToWorld(_localMouse, zoom);
        overlay.DrawSetTransform(cursor, 0, new Vector2(1f / zoom, 1f / zoom));
        var origin = new Vector2(18f, 22f);
        var box = new Rect2(origin, new Vector2(textWidth + pad * 2f, lineHeight + pad * 2f));
        overlay.DrawRect(box, new Color(0.08f, 0.09f, 0.11f, 0.92f), true);
        overlay.DrawRect(box, new Color(0.86f, 0.87f, 0.84f, 0.85f), false, 1.5f);
        overlay.DrawString(
            font,
            origin + new Vector2(pad, pad + font.GetAscent(fontSize)),
            text,
            HorizontalAlignment.Left,
            -1,
            fontSize,
            new Color(0.97f, 0.96f, 0.9f));
        overlay.DrawSetTransform(Vector2.Zero);
    }

    private bool TryStretchChange(int x0, int y0, int x1, int y1, out ElevationChange change)
    {
        var grid = Session.City.HalfBlockAltitudes;
        if (grid != null && TerrainElevation.TryAlongGrid(grid, x0, y0, x1, y1, out change))
            return true;
        return TerrainBackdrop.TryStretchChange(x0, y0, x1, y1, out change);
    }

    private void DrawElevationTip(CanvasItem overlay, ElevationChange change)
    {
        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        const int fontSize = 22;
        const float pad = 10f;
        var font = ThemeDB.FallbackFont;
        var lines = new[] { change.TotalText, change.NetText };
        var width = 0f;
        foreach (var line in lines)
            width = Math.Max(width, font.GetStringSize(line, HorizontalAlignment.Left, -1, fontSize).X);
        var lineHeight = font.GetHeight(fontSize);
        var cursor = ScreenToWorld(_localMouse, _camera.Zoom.X);
        overlay.DrawSetTransform(cursor, 0, new Vector2(1f / zoom, 1f / zoom));
        var origin = new Vector2(18f, 22f);
        var box = new Rect2(origin, new Vector2(width + pad * 2f, lineHeight * lines.Length + pad * 2f));
        overlay.DrawRect(box, new Color(0.08f, 0.09f, 0.11f, 0.92f), true);
        overlay.DrawRect(box, new Color(0.86f, 0.87f, 0.84f, 0.85f), false, 1.5f);
        var color = new Color(0.97f, 0.96f, 0.9f);
        for (var index = 0; index < lines.Length; index++)
        {
            overlay.DrawString(
                font,
                origin + new Vector2(pad, pad + font.GetAscent(fontSize) + lineHeight * index),
                lines[index],
                HorizontalAlignment.Left,
                -1,
                fontSize,
                color);
        }

        overlay.DrawSetTransform(Vector2.Zero);
    }

    private void DrawMeasure(Node2D overlay)
    {
        if (Session.Tool != PaintTool.Measure)
            return;

        MeasureSegment? shown = Session.MeasureLine;
        if (_hasMouse && TryMeasureVertex(_localMouse, out var mouseX, out var mouseY)
            && Session.TryPreviewMeasure(mouseX, mouseY, out var preview))
            shown = preview;
        if (shown is not { } segment)
            return;

        var color = new Color(0.96f, 0.86f, 0.42f, 0.95f);
        var start = new Vector2(segment.X0, segment.Y0) * ViewScale.CellPixels;
        var end = new Vector2(segment.X1, segment.Y1) * ViewScale.CellPixels;
        var width = 1.75f / Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        overlay.DrawLine(start, end, color, width);
        var mark = 4f / Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        overlay.DrawCircle(start, mark, color);
        overlay.DrawCircle(end, mark, color);

        var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
        const int fontSize = 22;
        const float pad = 8f;
        var font = ThemeDB.FallbackFont;
        var textWidth = font.GetStringSize(segment.Label, HorizontalAlignment.Left, -1, fontSize).X;
        var lineHeight = font.GetHeight(fontSize);
        var box = new Vector2(textWidth + pad * 2f, lineHeight + pad * 2f);
        overlay.DrawSetTransform((start + end) * 0.5f, 0, new Vector2(1f / zoom, 1f / zoom));
        var origin = new Vector2(-box.X * 0.5f, -box.Y - 12f);
        overlay.DrawRect(new Rect2(origin, box), new Color(0.08f, 0.09f, 0.11f, 0.92f), true);
        overlay.DrawString(
            font,
            origin + new Vector2(pad, pad + font.GetAscent(fontSize)),
            segment.Label,
            HorizontalAlignment.Left,
            -1,
            fontSize,
            color);
        overlay.DrawSetTransform(Vector2.Zero);
    }

    private bool TryMapPoint(Vector2 local, out float x, out float y)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        x = world.X;
        y = world.Y;
        return x >= 0 && y >= 0 && x <= Session.City.Width && y <= Session.City.Height;
    }

    private bool TryMeasureVertex(Vector2 local, out int x, out int y)
    {
        (x, y) = WorldVertex(local);
        return x >= 0 && y >= 0 && x <= Session.City.Width && y <= Session.City.Height;
    }

    private void ApplyPrimary(Vector2 local)
    {
        if (Session.Tool == PaintTool.Measure)
        {
            if (TryMeasureVertex(local, out var measureX, out var measureY))
                Session.TryMeasureClick(measureX, measureY);
            return;
        }

        if (Session.Tool == PaintTool.Infrastructure)
        {
            if (Session.PlacingInfrastructure == InfrastructureKind.Dam)
            {
                if (JunctionMenu is { Visible: true })
                    JunctionMenu.Close();
                if (TryMapPoint(local, out var damX, out var damY))
                    Session.TryPlaceDam(damX, damY);
                return;
            }

            if (Session.PlacingInfrastructure == InfrastructureKind.Conduit)
            {
                if (TryMapPoint(local, out var hydroX, out var hydroY))
                {
                    var zoom = Math.Max(_camera.Zoom.X, ViewScale.MinZoom);
                    var reach = (InfrastructureWidth(InfrastructureKind.Conduit) * 0.5f + 12f) / zoom / ViewScale.CellPixels;
                    Session.TryHydroClick(hydroX, hydroY, reach);
                }
                return;
            }

            if (JunctionMenu != null && JunctionMenu.ContainsLocal(local))
                return;

            if (Session.PlacingInfrastructure == InfrastructureKind.Highway && !Session.HasTraceOrigin
                && TryHitHighwayJunction(local, out var junctionX, out var junctionY, out _))
            {
                if (JunctionMenu is { Visible: true } open && open.NodeX == junctionX && open.NodeY == junctionY)
                {
                    open.Close();
                    return;
                }

                if (JunctionMenu is { Visible: true })
                    JunctionMenu.Close();
                JunctionMenu?.Open(junctionX, junctionY, WorldToScreen(junctionX, junctionY), ViewSize());
                return;
            }

            if (JunctionMenu is { Visible: true })
            {
                JunctionMenu.Close();
                return;
            }

            if (Session.PlacingInfrastructure == InfrastructureKind.Aqueduct && TryMapPoint(local, out var aqueductX, out var aqueductY))
            {
                var onDam = TryAqueductDam(aqueductX, aqueductY, out var damX, out var damY);
                Session.TryTraceAqueduct(onDam ? damX : aqueductX, onDam ? damY : aqueductY, onDam);
                return;
            }

            if (TryMeasureVertex(local, out var traceX, out var traceY))
                Session.TryTraceInfrastructure(traceX, traceY);
            return;
        }

        if (Session.Tool == PaintTool.AreaDelete)
        {
            if (TryMeasureVertex(local, out var areaX, out var areaY))
                Session.TryDeleteArea(areaX, areaY);
            return;
        }

        if (!TryCell(local, out var x, out var y))
            return;
        if (Session.Tool == PaintTool.Stamp)
            Session.TryStamp(x, y);
    }

    private void UpdateHover(Vector2 local)
    {
        if (Session.Tool == PaintTool.RestoreArea)
        {
            SetHover(Session.Scope == RestoreScope.None ? "Select at least one layer to restore." :
                Session.HasAreaOrigin ? "Choose opposite corner · Right-click to cancel" :
                "Choose first corner · Cyan missing · Coral added · Gold changed blocks");
            return;
        }
        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.Railway)
        {
            SetHover(Session.HasTraceOrigin ? "Click to extend · Double-click to finish · Right-click to undo a point" :
                "Click to start rail · Shift-click a section to change mode and capacity");
            return;
        }
        if (Session.Tool == PaintTool.Select && Layers.Exits && FindExit(local) is { } exit)
        {
            SetHover(exit.Ramps is { Entry: 3600 } ? "Highway exit · 3,600 veh/h" : "Highway exit · 1,800 veh/h");
            return;
        }
        if ((Layers.Gateways && Session.Tool == PaintTool.Select || Session.Tool == PaintTool.Gateway) && _gateways.Length > 0)
        {
            var point = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
            float best = 12f / (_camera.Zoom.X * ViewScale.CellPixels);
            best *= best;
            CityGateway? hit = null;
            foreach (var gateway in _gateways)
            {
                float distance = point.DistanceSquaredTo(new Vector2(gateway.X, gateway.Y));
                if (distance >= best) continue;
                best = distance;
                hit = gateway;
            }
            if (hit != null)
            {
                SetHover($"{hit.Name}  ·  {hit.Kind}  ·  Capacity weight {hit.CapacityWeight:0.##}");
                return;
            }
        }
        if (Session.Tool == PaintTool.Gateway)
        {
            SetHover("Click to place or update a gateway · Right-click to remove");
            return;
        }
        if (Session.Tool == PaintTool.Perimeter)
        {
            HoverStreet(FindStreet(local));
            SetHover(!Layers.Arterials ? "Show Boulevards & streets to edit streets." :
                _hoverStreet is { } r
                    ? $"Local street  ·  {PerimeterRoad.LaneCount(r.Lanes)} each way"
                    : "Click an edge to set both directions. Right-click to reset.");
            return;
        }
        if (TryRuler(local, out _))
        {
            SetHover("Ruler — scroll changes the gap, drag slides the marks by one cell");
            return;
        }

        if (!TryCell(local, out var x, out var y))
        {
            SetHover("—");
            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad)
        {
            SetHover(Session.HasTraceOrigin ? "Click to extend · Double-click to finish · Right-click to undo a point" :
                "Click to start a road · Shift-click to set lanes");
            return;
        }
        string text = MapCursor.Describe(x,y,Session.City.Width,Session.City.Height,Session.City.HalfBlockAltitudes);
        if ((Layers.Blocks || Layers.Zoning || Session.Tool == PaintTool.Zoning) && _mapBlocks.Length==Session.City.Placements.Count)
        {
            int i = _blockIndex.Find(x, y);
            if (i >= 0)
            {
                var placement = Session.City.Placements[i];
                text += placement.Source is { } source
                    ? $"\nBlock {i}   ·   Source counts   ·   {source.Residents:N0} residents   ·   {source.Homes:N0} homes   ·   {source.Jobs:N0} jobs"
                    : $"\nBlock {i}   ·   Undeveloped";
            }
            if (Layers.Zoning || Session.Tool == PaintTool.Zoning)
            {
                var key = (x / EditorConstants.BlockCells, y / EditorConstants.BlockCells);
                BlockZoning? zoning = i >= 0 ? Session.City.Placements[i].Zoning :
                    Session.City.LandZoning.TryGetValue(key, out var land) ? land : null;
                if (zoning is { } z)
                    text += $"\n{z.AllowedUses} · Residential limit {z.MaxResidential.MaxDuPerHa()} DU/ha";
                else if (i >= 0 || Session.City.IsLand(key.Item1, key.Item2))
                    text += "\nMetropolitan zoning rules apply";
            }
        }
        SetHover(text);
    }

    private void SetHover(string text)
    {
        if (text == _hover)
            return;
        _hover = text;
        HoverChanged?.Invoke(text);
    }

    private void RefreshGhost()
    {
        var cell = !_hasMouse
            ? new GridCell(int.MinValue, int.MinValue)
            : Session.Tool is PaintTool.Measure or PaintTool.Infrastructure
                ? WorldVertex(_localMouse)
                : WorldCell(_localMouse);
        var tape = Session.MeasureLine;
        var key = (
            cell.X,
            cell.Y,
            (int)Session.Tool,
            Session.MeasureOriginX ?? int.MinValue,
            Session.MeasureOriginY ?? int.MinValue,
            tape?.X1 ?? int.MinValue,
            tape?.Y1 ?? int.MinValue,
            Session.TraceOriginX ?? int.MinValue,
            Session.TraceOriginY ?? int.MinValue,
            DamAim(_localMouse).X,
            DamAim(_localMouse).Y,
            Session.DamOriginX is float damX ? Mathf.RoundToInt(damX * 32f) : int.MinValue,
            Session.DamOriginY is float damY ? Mathf.RoundToInt(damY * 32f) : int.MinValue,
            (int)Session.Brush,
            Session.BrushSize);
        if (_ghostValid && key == _ghostKey)
            return;
        _ghostValid = true;
        _ghostKey = key;
        _previewDirty = true;
        _overlay.QueueRedraw();
    }

    private Vector2I DamAim(Vector2 local)
    {
        if (!_hasMouse || Session.Tool != PaintTool.Infrastructure || Session.PlacingInfrastructure != InfrastructureKind.Dam || _camera == null)
            return new Vector2I(int.MinValue, int.MinValue);
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new Vector2I(Mathf.RoundToInt(world.X * 32f), Mathf.RoundToInt(world.Y * 32f));
    }

    private bool TryCell(Vector2 local, out int x, out int y)
    {
        (x, y) = WorldCell(local);
        return x >= 0 && y >= 0 && x < Session.City.Width && y < Session.City.Height;
    }

    private GridCell WorldCell(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new GridCell(Mathf.FloorToInt(world.X), Mathf.FloorToInt(world.Y));
    }

    private GridCell WorldVertex(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new GridCell(Mathf.RoundToInt(world.X), Mathf.RoundToInt(world.Y));
    }

    private void AdjustRulerSpacing(bool horizontal, int delta)
    {
        var spacing = (horizontal ? _rulers.SpacingX : _rulers.SpacingY) + delta;
        _rulers.SetSpacing(horizontal, spacing);
    }

    private void BeginRulerDrag(bool horizontal, Vector2 local)
    {
        _rulerDragging = true;
        _rulerHorizontal = horizontal;
        var cell = WorldCell(local);
        _rulerStartCell = horizontal ? cell.X : cell.Y;
        _rulerStartOrigin = horizontal ? _rulers.OriginX : _rulers.OriginY;
    }

    private void SlideRuler()
    {
        var cell = WorldCell(_localMouse);
        var along = _rulerHorizontal ? cell.X : cell.Y;
        var origin = _rulerStartOrigin + along - _rulerStartCell;
        _rulers.SetOrigin(_rulerHorizontal, origin);
    }

    private void EndRulerDrag() => _rulerDragging = false;

    private bool TryRuler(Vector2 local, out bool horizontal)
    {
        horizontal = false;
        if (_camera == null)
            return false;

        var view = ViewSize();
        var thick = MapRulerState.ScreenThickness;
        var top = local.Y >= 0f && local.Y < thick && local.X >= 0f && local.X <= view.X;
        if (top)
        {
            horizontal = true;
            return true;
        }

        return local.X >= 0f && local.X < thick && local.Y >= 0f && local.Y <= view.Y;
    }

    private void PanWithKeys(double delta)
    {
        var focus = GetWindow()?.GuiGetFocusOwner();
        if (focus is LineEdit or SpinBox)
            return;
        if (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Alt) || Input.IsKeyPressed(Key.Meta))
            return;

        var direction = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A))
            direction.X -= 1;
        if (Input.IsKeyPressed(Key.D))
            direction.X += 1;
        if (Input.IsKeyPressed(Key.W))
            direction.Y -= 1;
        if (Input.IsKeyPressed(Key.S))
            direction.Y += 1;
        if (direction == Vector2.Zero)
            return;

        _autoFrame = false;
        const float pixelsPerSecond = 2025f;
        _camera.Position += direction.Normalized() * pixelsPerSecond * (float)delta / _camera.Zoom;
        ClampCamera();
        _cameraDirty = true;
    }

    private void RefreshCameraLayers()
    {
        var zoom = _camera.Zoom.X;
        var camera = (_camera.Position, Size: ViewSize(), zoom);
        if (_lastCamera == camera) return;
        bool zoomChanged = _lastCamera?.Zoom != zoom;
        bool resized = _lastCamera?.Size != camera.Size;
        bool gridWasVisible = GridVisible(_lastCamera?.Zoom ?? 0f);
        _lastCamera = camera;
        if (zoomChanged) ReportZoom();
        _scaleRuler.QueueRedraw();
        // These layers draw beyond the viewport. Let the camera translate
        // their cached commands until the guard band is nearly exhausted.
        bool Moved(Vector2 from, float pixels) =>
            (_camera.Position - from).LengthSquared() * zoom * zoom >= pixels * pixels;
        static bool GridVisible(float z) => z * ViewScale.CellPixels * EditorConstants.BlockCells > GridMinGap;
        // Clear cached grid lines once when zooming out through the visibility threshold.
        if (resized || _terrain.Mesh == null || (zoomChanged && gridWasVisible) ||
            (GridVisible(zoom) && (zoomChanged || Moved(_gridCenter, GridPanPixels))))
            _backdrop.QueueRedraw();
        var labelDelta = (_camera.Position - _labelCenter).Abs() * _labelZoom;
        if (Layers.Contours && Layers.Elevations && _contourLabelRuns.Count != 0 &&
            (resized || MathF.Abs(zoom - _labelZoom) > 0.15f * _labelZoom ||
             labelDelta.X >= camera.Size.X * 0.45f || labelDelta.Y >= camera.Size.Y * 0.45f))
            _contourLabels.QueueRedraw();
        bool active = Session.Tool is PaintTool.Infrastructure or PaintTool.Perimeter;
        bool hasNetwork = active || _dams.Length != 0 || Session.City.HydroPlants.Count != 0;
        if (hasNetwork && (zoomChanged || resized || active || Moved(_networkCenter, 20)))
            _network.QueueRedraw();
        _ghostValid = false;
        UpdateContourWindow();
    }

    private void ClampCamera()
    {
        var width = Session.City.Width;
        var height = Session.City.Height;
        var margin = ViewScale.CellPixels * 8f;
        var maxX = Math.Max(-margin, width * ViewScale.CellPixels + margin);
        var maxY = Math.Max(-margin, height * ViewScale.CellPixels + margin);
        _camera.Position = new Vector2(
            Mathf.Clamp(_camera.Position.X, -margin, maxX),
            Mathf.Clamp(_camera.Position.Y, -margin, maxY));
    }

    private sealed partial class ViewLayer : Node2D
    {
        public enum LayerKind
        {
            Backdrop,
            ScaleRuler,
            ContourLabels,
            Network,
        }

        public WorldCanvas Host = null!;
        public LayerKind Kind;

        public override void _Draw()
        {
            switch (Kind)
            {
                case LayerKind.Backdrop:
                    Host.DrawBackdrop(this);
                    break;
                case LayerKind.ScaleRuler:
                    Host.DrawScaleRuler(this);
                    break;
                case LayerKind.ContourLabels:
                    Host.DrawContourLabels(this);
                    break;
                case LayerKind.Network:
                    Host.DrawNetwork(this);
                    break;
            }
        }
    }
}
