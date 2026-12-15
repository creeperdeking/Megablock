using Godot;

namespace Megablock;

public enum MapLayer
{
    Altitude,
    Rivers,
    Contours,
    Elevations,
    Blocks,
    Infrastructure,
}

public partial class WorldCanvas : Node2D
{
    private readonly Dictionary<string, MeshInstance2D> _meshes = new();
    private Camera2D _camera = null!;
    private Node2D _cityRoot = null!;
    private TrafficParcel[] _mapBlocks = [];
    private readonly Node2D _growthLayer = new() { Name="Growth" };
    private AccessLayer? _growthView;
    private ViewLayer _backdrop = null!;
    private ViewLayer _scaleRuler = null!;
    private ViewLayer _junctions = null!;
    private Node2D _infraRoot = null!;
    private MeshInstance2D _strokes = null!;
    private MeshInstance2D _damWalls = null!;
    private MeshInstance2D _damCrests = null!;
    private MeshInstance2D _hydroLines = null!;
    private ViewLayer _network = null!;
    private List<PerimeterRoad> _streets = [];
    private PerimeterRoad? _hoverStreet;
    private readonly List<(HighwayExit Site, Vector2 Offset, bool Built, bool Available)> _exitMarkers = new();
    private ViewLayer _railwayTies = null!;
    private readonly List<Vector2[]> _railwayPaths = [];
    private List<InfrastructureOffset.Layout>? _strokeLayouts;
    private List<(int X, int Y, HighwayJunctionKind Kind)>? _junctionLayout;
    private readonly List<Vector2> _tiePoints = [];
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
    private readonly Dictionary<int, string> _contourLabelText = [];
    private readonly Dictionary<int, float> _contourLabelWidth = [];
    private readonly List<ContourLabelCandidate> _contourLabelCandidates = [];
    private readonly List<Rect2> _contourLabelOccupied = [];
    private const float ContourLabelSpacingMeters = 250f;

    private readonly record struct ContourLabelCandidate(ContourLabel Label, Vector2 World, float Width, int Rank, int Run, int Index);
    private readonly List<MeshInstance2D> _contourChunks = new();
    private readonly List<Rect2> _contourBounds = new();
    private const float ContourChunkPixels = 131072f;
    private MeshInstance2D _seaLevel = null!;
    private MeshInstance2D _rivers = null!;
    private bool _waterReady;
    private bool _riverFlowWidths;
    private Vector2 _waterSize;
    private static readonly Color SeaLevelColor = new(0.10f, 0.40f, 0.82f, 0.95f);
    private static readonly Color RiverColor = new(0.114f, 0.435f, 0.561f);
    private HalfBlockAltitudes? _terrainSource;
    private HalfBlockAltitudes? _contourSource;
    private bool _showAltitude = true;
    private bool _showRivers = true;
    private bool _showContours = true;
    private bool _showElevations = true;
    private bool _showBlocks = true;
    private bool _showInfrastructure = true;
    private ViewLayer _plate = null!;
    private ViewLayer _guides = null!;
    private ViewLayer _trafficLayer = null!;
    private AccessMap? _access;
    private int _hoverAccess = -1;
    private Rect2 _pressureBounds;
    private bool _showTraffic;
    private ViewLayer _roads = null!;
    private StampOverlay _overlay = null!;
    public HighwayJunctionMenu? JunctionMenu { get; set; }
    public InfrastructureInfo? Info { get; set; }
    public HydroPlantMenu? HydroMenu { get; set; }
    private bool _selectDown;
    private bool _selectMoved;
    private Vector2 _selectArm;
    private (int X, int Y, int Tool, int RoadX, int RoadY, int BuildX, int BuildY, int MeasureX, int MeasureY, int TapeX, int TapeY, int TraceX, int TraceY, int AimX, int AimY, int DamX, int DamY, int Brush, int BrushSize) _ghostKey;
    private readonly List<(int X, int Y)> _brushCells = new();
    private bool _ghostValid;
    private string _hover = "";
    private bool _painting;
    private bool _panning;
    private bool _hasMouse;
    private bool _initialized;
    private bool _framePending = true;
    private bool _autoFrame = true;
    private bool _showCity;
    private bool _blockFramed;
    private bool _coarse;
    private Vector2 _lastViewSize;
    private (Vector2 Position, float Zoom)? _restoreMap;
    private Vector2 _localMouse;
    private Vector2I _lastCell = new(-9999, -9999);
    private GridCell? _buildingStart;
    private bool _revertStationaryClick;
    private readonly MapRulerState _rulers = new();
    private bool _rulerDragging;
    private bool _rulerEditOpen;
    private bool _rulerHorizontal;
    private int _rulerStartOrigin;
    private int _rulerStartCell;
    private EditorMode _seenMode;
    private string _seenEditingId = "";
    public EditorSession Session { get; set; } = null!;
    public TemplateTextureCache Textures { get; set; } = null!;
    public RoadTextureCache RoadTextures { get; set; } = null!;
    public Control? Host { get; set; }
    public event Action<string>? HoverChanged;

    public void RedrawBlock()
    {
        _plate?.QueueRedraw();
        _guides?.QueueRedraw();
        _roads?.QueueRedraw();
        _overlay?.QueueRedraw();
    }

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
        if (Session.Mode == EditorMode.City)
        {
            _autoFrame = true;
            _framePending = true;
        }
    }

    public Vector2 CameraViewSize => ViewSize();

    public override void _Ready()
    {
        if (Session == null || Textures == null || RoadTextures == null)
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

        var white = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        white.SetPixel(0, 0, Colors.White);
        _terrain = new MeshInstance2D { Name = "Terrain", Texture = ImageTexture.CreateFromImage(white) };
        AddChild(_terrain);
        _dryReservoir = new MeshInstance2D
        {
            Name = "DryReservoir",
            Texture = _terrain.Texture,
            Material = ReservoirMesh.CheckerMaterial(),
        };
        AddChild(_dryReservoir);
        _reservoir = new MeshInstance2D
        {
            Name = "Reservoir",
            Texture = _terrain.Texture,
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

        _cityRoot = new Node2D { Name = "CityMeshes" };
        AddChild(_cityRoot);
        _growthLayer.Draw+=DrawGrowth;
        AddChild(_growthLayer);

        _rivers = new MeshInstance2D
        {
            Name = "Rivers",
            ZIndex = 1,
            Material = ScreenLineMesh.Material(2.6f, RiverColor),
        };
        AddChild(_rivers);

        _junctions = new ViewLayer { Name = "Junctions", Host = this, Kind = ViewLayer.LayerKind.Junctions, ZIndex = 1 };
        AddChild(_junctions);
        _infraRoot = new Node2D { Name = "InfrastructureMeshes", ZIndex = 1 };
        AddChild(_infraRoot);
        var strokeMaterial = ScreenLineMesh.Material(1f, Colors.White);
        strokeMaterial.SetShaderParameter("vertex_colors", 1f);
        _strokes = new MeshInstance2D { Name = "InfrastructureStrokes", Material = strokeMaterial };
        _infraRoot.AddChild(_strokes);
        _railwayTies = new ViewLayer { Name = "RailwayTies", Host = this, Kind = ViewLayer.LayerKind.RailwayTies };
        _infraRoot.AddChild(_railwayTies);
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
        _network = new ViewLayer { Name = "Network", Host = this, Kind = ViewLayer.LayerKind.Network, ZIndex = 1 };
        AddChild(_network);

        _plate = new ViewLayer { Name = "Plate", Host = this, Kind = ViewLayer.LayerKind.Plate };
        AddChild(_plate);

        _guides = new ViewLayer { Name = "Guides", Host = this, Kind = ViewLayer.LayerKind.Guides, ZIndex = 2 };
        AddChild(_guides);

        _roads = new ViewLayer
        {
            Name = "Roads",
            Host = this,
            Kind = ViewLayer.LayerKind.Roads,
            ZIndex = 3,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
        };
        AddChild(_roads);

        _trafficLayer = new ViewLayer { Name = "Traffic", Host = this, Kind = ViewLayer.LayerKind.Traffic, ZIndex = 4 };
        _trafficLayer.Visible = false;
        AddChild(_trafficLayer);

        _scaleRuler = new ViewLayer { Name = "ScaleRuler", Host = this, Kind = ViewLayer.LayerKind.ScaleRuler, ZIndex = 8 };
        AddChild(_scaleRuler);

        _overlay = new StampOverlay { Name = "StampGhost", Canvas = this, ZIndex = 10 };
        _overlay.TextureFilter = TextureFilterEnum.Nearest;
        AddChild(_overlay);
        _ = TerrainBackdrop.Texture;
        _rulers.Changed += () =>
        {
            _guides.QueueRedraw();
            _scaleRuler?.QueueRedraw();
        };
    }

    public override void _Process(double delta)
    {
        if (Host == null)
            return;

        Present();
        EnsureWater();
        var local = Host.GetLocalMousePosition();
        var size = Host.Size;
        if (size.X > 10 && size.Y > 10 && _restoreMap is { } restore && Session.Mode == EditorMode.City)
        {
            _restoreMap = null;
            _framePending = false;
            _autoFrame = false;
            _camera.Position = restore.Position;
            var zoom = Mathf.Clamp(restore.Zoom, ViewScale.MinZoom, ViewScale.MaxZoom);
            _camera.Zoom = new Vector2(zoom, zoom);
            ClampCamera();
            RefreshZoomLayers();
        }
        else if (size.X > 10 && size.Y > 10 && (_framePending || (_autoFrame && size != _lastViewSize)))
        {
            _framePending = false;
            FrameCurrent(size);
        }
        if (size!=_lastViewSize && _showTraffic && _access?.Layer==AccessLayer.Pressure)
            _trafficLayer.QueueRedraw();
        _lastViewSize = size;

        var inside = local.X >= 0 && local.Y >= 0 && local.X < size.X && local.Y < size.Y;

        PanWithKeys(delta);
        if (inside)
        {
            _hasMouse = true;
            _localMouse = local;
            UpdateHover(local);
        }
        else if (_hasMouse)
        {
            _hasMouse = false;
            HoverStreet(null);
            if (_hoverAccess>=0 && _access?.Roads==true)
            {
                _hoverAccess=-1;
                AccessHover?.Invoke("");
            }
            SetHover("—");
        }

        if (_rulerDragging && !Input.IsMouseButtonPressed(MouseButton.Left))
            EndRulerDrag();
        else if (_rulerDragging)
            SlideRuler();

        RefreshGhost();
        UpdateContourWindow();
        UpdateLod();
    }

    public void Apply(SessionNotice notice)
    {
        var editingId = Session.Editing?.Id ?? "";
        var contextChanged = !_initialized || _seenMode != Session.Mode || _seenEditingId != editingId;
        if (_initialized && _seenMode == EditorMode.City && Session.Mode != EditorMode.City && _camera != null)
            _restoreMap = (_camera.Position, _camera.Zoom.X);
        var keepMap = contextChanged && Session.Mode == EditorMode.City && _restoreMap != null;
        _initialized = true;
        _seenMode = Session.Mode;
        _seenEditingId = editingId;
        if (keepMap)
        {
            _autoFrame = false;
            _framePending = false;
        }
        else if (contextChanged)
        {
            _autoFrame = true;
            _framePending = true;
        }
        if (contextChanged || Session.Tool is not (PaintTool.Building or PaintTool.Empty))
            _buildingStart = null;
        if (Session.Mode != EditorMode.City || Session.Tool != PaintTool.Select)
        {
            CloseInfo();
            CloseHydroMenu();
        }
        if (notice.RebuildCity || contextChanged)
            RebuildMeshes();
        EnsureTerrain();
        EnsureReservoir();
        EnsureContours();
        EnsureWater();
        Present();
        if (Session.Mode != EditorMode.City || (Session.Tool != PaintTool.HighwayExit &&
            (Session.Tool != PaintTool.Infrastructure || Session.PlacingInfrastructure != InfrastructureKind.Highway)))
            CloseJunctionMenu();
        RefreshExitMarkers();
        _hoverStreet = null;
        _streets = Session.Mode == EditorMode.City && Session.Tool == PaintTool.Perimeter
            ? PerimeterRoad.Edges(_mapBlocks, Session.City.PerimeterRoads) : [];
        _plate.QueueRedraw();
        _roads.QueueRedraw();
        _backdrop.QueueRedraw();
        RefreshInfrastructure();
        RefreshZoomLayers();
        _ghostValid = false;
        _overlay.QueueRedraw();
    }

    public MapLayers Layers => new(_showAltitude, _showRivers, _showContours, _showElevations, _showBlocks, _showInfrastructure);

    public void ApplyLayers(MapLayers layers)
    {
        _showAltitude = layers.Altitude;
        _showRivers = layers.Rivers;
        _showContours = layers.Contours;
        _showElevations = layers.Elevations;
        _showBlocks = layers.Blocks;
        _showInfrastructure = layers.Infrastructure;
        _backdrop.QueueRedraw();
        RefreshInfrastructure();
        Present();
    }

    public void SetMapLayer(MapLayer layer, bool visible)
    {
        switch (layer)
        {
            case MapLayer.Altitude:
                _showAltitude = visible;
                _backdrop.QueueRedraw();
                break;
            case MapLayer.Rivers:
                _showRivers = visible;
                break;
            case MapLayer.Contours:
                _showContours = visible;
                break;
            case MapLayer.Elevations:
                _showElevations = visible;
                break;
            case MapLayer.Blocks:
                _showBlocks = visible;
                break;
            case MapLayer.Infrastructure:
                _showInfrastructure = visible;
                RefreshInfrastructure();
                break;
        }

        Present();
    }

    public void UseView(bool city)
    {
        // Map and City simulation share this camera. Their sidebars leave
        // different viewport sizes, so a tab change must not refit the city.
        if (city && _showCity && !_framePending)
            _autoFrame = false;
        var frameBlock = !city && (_showCity || !_blockFramed || BlockCameraIsLost());
        _showCity = city;
        var mode = city ? EditorMode.City : EditorMode.Block;
        if (Session.Mode != mode)
            Session.SetMode(mode);
        Present();
        _scaleRuler?.QueueRedraw();
        if (!frameBlock)
            return;
        _autoFrame = true;
        _framePending = true;
    }

    private bool BlockCameraIsLost()
    {
        if (_camera == null || Session.Editing == null)
            return true;
        var view = Host?.Size ?? Vector2.Zero;
        if (view.X < 10 || view.Y < 10)
            return !_blockFramed;
        var blockPixels = Math.Max(Session.Editing.Width, Session.Editing.Height) * ViewScale.CellPixels;
        var shown = Math.Min(view.X, view.Y) / Math.Max(_camera.Zoom.X, 0.0001f);
        return shown > blockPixels * 2.5f;
    }

    private void Present()
    {
        var city = _showCity;
        SetVisible(_terrain, city && _showAltitude);
        SetVisible(_reservoir, city);
        SetVisible(_dryReservoir, city);
        SetVisible(_backdrop, city);
        SetVisible(_scaleRuler, city || Session.Editing != null);
        SetVisible(_contours, city && _showContours);
        SetVisible(_contourLabels, city && _showContours && _showElevations);
        SetVisible(_seaLevel, city && _showContours);
        SetVisible(_rivers, city && _showRivers);
        SetVisible(_cityRoot, city && _showBlocks);
        SetVisible(_growthLayer,city && _showBlocks && !_showTraffic && _growthView.HasValue);
        SetVisible(_junctions, city && _showInfrastructure);
        SetVisible(_infraRoot, city && _showInfrastructure);
        SetVisible(_network, city);
        SetVisible(_railwayTies, city && _showInfrastructure);
        var block = !city;
        SetVisible(_plate, block);
        SetVisible(_guides, block && Session.Editing != null);
        SetVisible(_roads, block && Session.Editing != null);
        if (_trafficLayer != null)
            SetVisible(_trafficLayer, city && _showTraffic);
    }

    public bool ShowTraffic
    {
        get => _showTraffic;
        set
        {
            _showTraffic = value;
            _growthLayer.Visible=_showCity && _showBlocks && !value && _growthView.HasValue;
            if (_trafficLayer == null)
                return;
            _trafficLayer.Visible = value && _showCity;
            _trafficLayer.QueueRedraw();
        }
    }

    public event Action<int,int>? ParcelChosen;
    public event Action<string>? AccessHover;
    public event Action<int>? AccessLinkChosen;

    private int HitAccess(AccessMap map, Vector2 world)
    {
        if (!map.Roads) return TrafficParcel.Find(map.Plan.Parcels, world.X, world.Y);
        if (map.Layer==AccessLayer.Pressure)
            return PressureOverlay.Hit(map,world,_camera.Zoom.X*ViewScale.CellPixels);
        var reach = Math.Min(0.18 * SimConstants.BlockCells, 10 / (_camera.Zoom.X * ViewScale.CellPixels));
        return map.Plan.Congestion!.Graph.HitLink(world.X, world.Y, reach);
    }

    public void SetAccess(AccessMap? map)
    {
        _access = map;
        _hoverAccess = -1;
        _trafficLayer?.QueueRedraw();
    }

    public void FocusPressure()
    {
        if (_access is not { Layer:AccessLayer.Pressure,SelectedLink:>=0 } map) return;
        var graph=map.Plan.Congestion!.Graph;
        var edge=graph.Links[map.SelectedLink];
        var a=graph.Nodes[edge.From];
        var b=graph.Nodes[edge.To];
        var start=new Vector2((float)a.XCells,(float)a.YCells)*ViewScale.CellPixels;
        var end=new Vector2((float)b.XCells,(float)b.YCells)*ViewScale.CellPixels;
        float zoom=Math.Max(_camera.Zoom.X,108/Math.Max(1,edge.Kind==RoadKind.Ramp
            ? SimConstants.InfrastructureCells*ViewScale.CellPixels : start.DistanceTo(end)));
        RestoreMapView(map.SelectedGate==map.SelectedLink ? (start+end)/2 : end,zoom);
    }

    public void FitAccess()
    {
        if (_access == null || !_showTraffic || Host == null) return;
        Fit(_access.Plan.Parcels);
    }

    public void ShowGrowth(AccessLayer? view)
    {
        _growthView=view;
        _growthLayer.Visible=_showCity && _showBlocks && !_showTraffic && view.HasValue;
        _growthLayer.QueueRedraw();
    }

    private void DrawGrowth()
    {
        if (_growthView is not { } view || _mapBlocks.Length!=Session.City.Placements.Count) return;
        float scale=ViewScale.CellPixels;
        for (int i=0;i<_mapBlocks.Length;i++)
        {
            var p=_mapBlocks[i];
            if (Session.City.Placements[i].Stock is not { } s) continue;
            var g=s.Last?.Growth;
            var share=DevelopmentPlan.Completion(s,s.BuiltResidents,s.BuiltJobs);
            var tint=MapScale.GrowthColor(view,share,g);
            var area=new Rect2(p.X*scale,p.Y*scale,p.Width*scale,p.Height*scale);
            _growthLayer.DrawRect(area.Grow(-.012f*Math.Min(area.Size.X,area.Size.Y)),new Color(tint,.94f));
        }
    }

    public void FitBlocks() => Fit(_mapBlocks);
    private void Fit(TrafficParcel[] sites)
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
        var grid = _showCity && Session.Mode == EditorMode.City ? Session.City.HalfBlockAltitudes : null;
        if (ReferenceEquals(grid, _terrainSource))
        {
            if (grid == null && _terrain.Mesh != null)
            {
                var leftover = _terrain.Mesh;
                _terrain.Mesh = null;
                leftover.Dispose();
            }
            return;
        }
        _terrainSource = grid;
        var previous = _terrain.Mesh;
        _terrain.Mesh = grid == null ? null : TerrainMesh.Build(grid, ViewScale.CellPixels);
        previous?.Dispose();
    }

    private void EnsureReservoir()
    {
        if (Session.Mode != EditorMode.City)
            return;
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
        var grid = Session.Mode == EditorMode.City ? Session.City.HalfBlockAltitudes : null;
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
        if (_contourChunks.Count == 0 || _camera == null || Session.Mode != EditorMode.City)
            return;
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var half = ViewSize() * 0.5f / zoom;
        var margin = new Vector2(256f, 256f);
        var view = new Rect2(_camera.Position - half - margin, half * 2f + margin * 2f);
        for (var index = 0; index < _contourChunks.Count; index++)
            _contourChunks[index].Visible = view.Intersects(_contourBounds[index]);
    }

    private void EnsureWater()
    {
        if (Session.Mode != EditorMode.City)
            return;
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

    public void HandleGuiInput(InputEvent @event)
    {
        if (Host != null)
            _localMouse = Host.GetLocalMousePosition();

        if (@event is InputEventMouseButton && (Info?.ContainsLocal(_localMouse) == true || HydroMenu?.ContainsLocal(_localMouse) == true))
            return;

        if (_showTraffic && @event is InputEventMouseButton trafficButton && trafficButton.ButtonIndex == MouseButton.Left)
        {
            var sites = _access?.Plan.Parcels;
            if (trafficButton.Pressed && sites != null && _camera != null)
            {
                var world = ScreenToWorld(_localMouse, _camera.Zoom.X) / ViewScale.CellPixels;
                if (_access is { Roads: true } roads)
                {
                    AccessLinkChosen?.Invoke(HitAccess(roads, world));
                    return;
                }
                var parcel = TrafficParcel.Find(sites, world.X, world.Y);
                if (parcel >= 0)
                {
                    int block=parcel;
                    if (_access?.Areas is { } areas)
                    {
                        block=-1;
                        foreach (int i in areas[parcel].Members)
                        {
                            var p=Session.City.Placements[i];
                            if (world.X>=p.X && world.X<p.X+SimConstants.BlockCells &&
                                world.Y>=p.Y && world.Y<p.Y+SimConstants.BlockCells)
                            { block=i; break; }
                        }
                        if (areas[parcel].Members.Length==1) block=areas[parcel].Members[0];
                    }
                    ParcelChosen?.Invoke(parcel,block);
                }
            }

            return;
        }

        if (_showTraffic && @event is InputEventMouseButton { ButtonIndex: MouseButton.Right })
            return;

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

        if (button.ButtonIndex == MouseButton.Right && button.Pressed && Session.Mode == EditorMode.City)
        {
            if (CloseJunctionMenu())
                return;
            if (Session.Tool == PaintTool.Perimeter)
                EditStreet(_localMouse, PerimeterRoad.DefaultLanes);
            else if (Session.Tool == PaintTool.ZonePlace && TryCell(_localMouse, out var zoneX, out var zoneY))
                Session.TryRemoveCityZone(zoneX, zoneY);
            else if (Session.Tool == PaintTool.Infrastructure)
                Session.UndoTraceNode();
            else if (Session.Tool == PaintTool.AreaDelete)
                Session.CancelArea();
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

                if (Session.Mode == EditorMode.City && Session.Tool == PaintTool.Select)
                {
                    if (Info?.ContainsLocal(_localMouse) == true || HydroMenu?.ContainsLocal(_localMouse) == true)
                        return;
                    _selectDown = true;
                    _selectMoved = false;
                    _selectArm = _localMouse;
                    return;
                }

                if (button.ShiftPressed && Session.Tool == PaintTool.Infrastructure && Session.Mode == EditorMode.City
                    && Session.PlacingInfrastructure is (InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad) && !Session.HasTraceOrigin)
                {
                    EditRoadLanes(_localMouse);
                    return;
                }

                if (button.DoubleClick && Session.Tool == PaintTool.Infrastructure && Session.Mode == EditorMode.City
                    && Session.PlacingInfrastructure != InfrastructureKind.Dam)
                {
                    CloseJunctionMenu();
                    if (Session.HasTraceOrigin || Session.OpenTrace.Count > 0 || Session.HasOpenAqueduct)
                        Session.FinishTrace();
                    return;
                }

                if (button.DoubleClick && Session.Tool == PaintTool.AreaDelete && Session.Mode == EditorMode.City)
                {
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

                if (Session.Tool == PaintTool.Perimeter && Session.Mode == EditorMode.City)
                {
                    EditStreet(_localMouse, Session.DrawingStreetLanes);
                    return;
                }

                if (Session.Tool == PaintTool.HighwayExit && Session.Mode == EditorMode.City)
                {
                    if (!button.DoubleClick) EditExit(_localMouse);
                    return;
                }

                if (button.DoubleClick && Session.Tool == PaintTool.Empty)
                {
                    HandleDoubleClick(Host != null ? Host.GetLocalMousePosition() : _localMouse);
                    return;
                }

                _painting = true;
                _lastCell = new Vector2I(-9999, -9999);
                if (Host != null)
                    ApplyPrimary(Host.GetLocalMousePosition());
            }
            else
            {
                EndRulerDrag();
                ReleasePaint();
            }

            return;
        }

        if (button.ButtonIndex == MouseButton.Right && button.Pressed)
        {
            if (Session.HasRoadOrigin || Session.HasSurveyOrigin)
            {
                Session.CancelRoad();
                return;
            }

            CancelBuildingArea();
            _painting = false;
            Session.UseMeasure();
        }
    }

    public bool IsPlacingZone => _buildingStart.HasValue;

    public bool IsPanning => _panning;

    public bool ContainsScreenPoint(Vector2 screenPoint) =>
        Host != null && Host.GetGlobalRect().HasPoint(screenPoint);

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
        RefreshPanLayers();
    }

    public void CancelBuildingArea()
    {
        if (_buildingStart == null)
            return;
        _buildingStart = null;
        _painting = false;
        _overlay.QueueRedraw();
    }

    public void ReleaseButton(MouseButton button)
    {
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

            ReleasePaint();
        }
        else if (button == MouseButton.Right)
            _painting = false;
        else if (button == MouseButton.Middle)
            _panning = false;
    }

    private void DrawBackdrop(CanvasItem item)
    {
        if (!_showCity)
            return;
        var pixels = ViewScale.CellPixels;
        var bounds = new Rect2(0, 0, Session.City.Width * pixels, Session.City.Height * pixels);
        var meshVisible = _showAltitude && _terrain.Mesh != null;
        if (!meshVisible)
        {
            var terrain = _showAltitude ? TerrainBackdrop.Texture : null;
            if (terrain == null)
                item.DrawRect(bounds, ToColor(CellPalette.Background), true);
            else
                item.DrawTextureRect(terrain, bounds, false);
        }

        DrawCityGrid(item, Session.City.Width, Session.City.Height);
        DrawCityZones(item);
    }

    private void DrawScaleRuler(CanvasItem item)
    {
        if (_camera == null)
            return;
        var view = ViewSize();
        if (_showCity)
        {
            MapRulerState.DrawPinned(item, _rulers, Session.City.Width, Session.City.Height, view, _camera.Position, _camera.Zoom.X);
            return;
        }

        if (Session.Editing is not { } block)
            return;
        MapRulerState.DrawPinned(item, block.RulerSpacing, block.RulerSpacingY, block.RulerOriginX, block.RulerOriginY, block.Width, block.Height, view, _camera.Position, _camera.Zoom.X);
    }

    private void BuildContourLabels(IReadOnlyList<ContourSegment> lines, HalfBlockAltitudes? grid)
    {
        _contourLabelRuns.Clear();
        _contourLabelBounds.Clear();
        _contourLabelText.Clear();
        _contourLabelWidth.Clear();
        if (lines.Count == 0)
            return;
        var placed = new List<ContourLabel>();
        var spacing = ContourLabelSpacingMeters / SimConstants.CellSizeMeters;
        var pixels = ViewScale.CellPixels;
        foreach (var run in ContourLines.Runs(lines))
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
        if (!_showCity)
            return;
        if (!_showContours || !_showElevations || _contourLabelRuns.Count == 0 || _camera == null)
            return;
        var zoom = MathF.Max(_camera.Zoom.X, 0.0001f);
        var pixels = ViewScale.CellPixels;
        var metersPerPixel = SimConstants.CellSizeMeters / (pixels * zoom);
        var spacingMeters = Math.Clamp(252f * metersPerPixel, ContourLabelSpacingMeters, 12000f);
        var step = Math.Max(1, (int)MathF.Round(spacingMeters / ContourLabelSpacingMeters));
        var half = ViewSize() * 0.5f / zoom;
        var pad = 80f / zoom;
        var view = new Rect2(_camera.Position - half - new Vector2(pad, pad), half * 2f + new Vector2(pad, pad) * 2f);
        var font = ThemeDB.FallbackFont;
        const int fontSize = 21;
        var scale = new Vector2(1f / zoom, 1f / zoom);
        var ink = new Color(0.16f, 0.11f, 0.07f, 0.95f);
        var fullAscent = font.GetAscent(fontSize);
        var ascent = fullAscent * 0.35f;
        var top = ascent - fullAscent;
        var bottom = ascent + font.GetDescent(fontSize);
        _contourLabelCandidates.Clear();
        for (var runIndex = 0; runIndex < _contourLabelRuns.Count; runIndex++)
        {
            if (!view.Intersects(_contourLabelBounds[runIndex]))
                continue;
            var labels = _contourLabelRuns[runIndex];
            if (labels.Length <= step)
                ConsiderContourLabel(labels, labels.Length / 2, runIndex, pixels, view, font, fontSize);
            else
            {
                for (var index = step / 2; index < labels.Length; index += step)
                    ConsiderContourLabel(labels, index, runIndex, pixels, view, font, fontSize);
            }
        }

        _contourLabelCandidates.Sort(static (a, b) =>
        {
            var rank = a.Rank.CompareTo(b.Rank);
            if (rank != 0)
                return rank;
            var meters = a.Label.Meters.CompareTo(b.Label.Meters);
            if (meters != 0)
                return meters;
            var run = a.Run.CompareTo(b.Run);
            return run != 0 ? run : a.Index.CompareTo(b.Index);
        });
        _contourLabelOccupied.Clear();
        foreach (var candidate in _contourLabelCandidates)
        {
            var angle = MathF.Atan2(candidate.Label.DirectionY, candidate.Label.DirectionX);
            var bounds = ContourLabelBounds(candidate.World, angle, candidate.Width, top, bottom, zoom);
            if (ContourLabelBlocked(bounds))
                continue;
            _contourLabelOccupied.Add(bounds);
            DrawContourLabel(item, font, fontSize, candidate.Label, candidate.World, scale, ascent, ink);
        }

        item.DrawSetTransform(Vector2.Zero);
    }

    private void ConsiderContourLabel(ContourLabel[] labels, int index, int runIndex, float pixels, Rect2 view, Font font, int fontSize)
    {
        var label = labels[index];
        var world = new Vector2(label.X, label.Y) * pixels;
        if (!view.HasPoint(world))
            return;
        if (!_contourLabelText.TryGetValue(label.Meters, out var text))
        {
            text = label.Meters.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _contourLabelText[label.Meters] = text;
        }

        if (!_contourLabelWidth.TryGetValue(label.Meters, out var width))
        {
            width = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
            _contourLabelWidth[label.Meters] = width;
        }

        _contourLabelCandidates.Add(new ContourLabelCandidate(label, world, width, ContourLabelRank(label.Meters), runIndex, index));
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

    private void DrawContourLabel(CanvasItem item, Font font, int fontSize, ContourLabel label, Vector2 world, Vector2 scale, float ascent, Color ink)
    {
        if (!_contourLabelText.TryGetValue(label.Meters, out var text))
        {
            text = label.Meters.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _contourLabelText[label.Meters] = text;
        }

        if (!_contourLabelWidth.TryGetValue(label.Meters, out var width))
        {
            width = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
            _contourLabelWidth[label.Meters] = width;
        }

        var angle = MathF.Atan2(label.DirectionY, label.DirectionX);
        item.DrawSetTransform(world, angle, scale);
        var at = new Vector2(-width * 0.5f, ascent);
        item.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, fontSize, 3, ink);
        item.DrawString(font, at, text, HorizontalAlignment.Left, -1, fontSize, Colors.White);
    }

    private void RefreshExitMarkers()
    {
        _exitMarkers.Clear();
        if (Session.Mode != EditorMode.City) return;
        if (Session.Tool != PaintTool.HighwayExit)
        {
            foreach (var site in Session.City.HighwayExits) _exitMarkers.Add((site,Vector2.Zero,true,false));
            return;
        }
        var plan = Session.ExitPlan();
        foreach (var group in plan.Crossings.GroupBy(s => (s.X,s.Y)))
        foreach (var site in group)
        {
            // At a separated highway crossing, put each handle along its own road.
            var offset = group.Count() == 1 ? Vector2.Zero : new Vector2(site.Dx,site.Dy).Normalized()*19;
            _exitMarkers.Add((site,offset,plan.Installed(site),plan.Available(site)));
        }
    }

    private HighwayExit? FindExit(Vector2 local, out string hint)
    {
        hint = "Click a white crossing to build an exit. Click green to edit an exit.";
        if (!_showInfrastructure)
        {
            hint = "Show the infrastructure layer to edit exits.";
            return null;
        }
        var point = ScreenToWorld(local,_camera.Zoom.X);
        HighwayExit? nearest = null;
        float best = 12*12;
        foreach (var (site,offset,built,available) in _exitMarkers)
        {
            var position = new Vector2((float)site.X,(float)site.Y)*ViewScale.CellPixels;
            float distance = ((position-point)*_camera.Zoom.X+offset).LengthSquared();
            if (distance >= best) continue;
            best = distance;
            nearest = site;
            hint = built ? "Click to edit ramp capacity or remove this exit." :
                available ? "Click to add an entrance and exit in both directions." :
                "Too close. Exits must be at least 800 m apart along the highway.";
        }
        return nearest;
    }

    private void EditExit(Vector2 local)
    {
        if (JunctionMenu?.ContainsLocal(local) == true) return;
        if (FindExit(local,out var hint) is { } hit)
        {
            bool built = Session.City.HighwayExits.Contains(hit);
            if (built || Session.ExitPlan().Available(hit))
            {
                JunctionMenu?.OpenExit(hit, built, local, ViewSize());
                return;
            }
        }
        CloseJunctionMenu();
        Session.SetStatus(hint);
    }

    private void EditRoadLanes(Vector2 local)
    {
        if (!_showInfrastructure) { Session.SetStatus("Show infrastructure to edit roads."); return; }
        InfrastructureLink? closest = null;
        float best = 14 * 14;
        foreach (var link in Session.City.Infrastructure.Links())
        {
            if (link.Kind != Session.PlacingInfrastructure) continue;
            var point = Geometry2D.GetClosestPointToSegment(local, WorldToScreen(link.X0,link.Y0), WorldToScreen(link.X1,link.Y1));
            float d = point.DistanceSquaredTo(local);
            if (d >= best) continue;
            best = d;
            closest = link;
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
        if (!_showInfrastructure || _showTraffic) return null;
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

    private void DrawStreets(CanvasItem item, float pixels, float zoom)
    {
        void Draw(PerimeterRoad r, bool highlight)
        {
            Vector2 Point(int along) => new Vector2(r.Vertical ? r.At : along, r.Vertical ? along : r.At) * pixels;
            var start = Point(r.Start);
            var end = Point(r.End);
            float width = 1 + r.Lanes * 1.5f;
            item.DrawLine(start, end, highlight ? Colors.White : new Color("132332"), (width + (highlight ? 6 : 2))/zoom, true);
            item.DrawLine(start, end, InfrastructurePanel.StreetColor(r.Lanes), width/zoom, true);
        }
        foreach (var road in _streets) Draw(road, false);
        if (_hoverStreet is { } hovered) Draw(hovered, true);
    }

    private void DrawNetwork(CanvasItem item)
    {
        if (!_showCity || !_showInfrastructure)
            return;
        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        foreach (var stroke in Session.City.Infrastructure.Strokes(InfrastructureKind.Dam))
        {
            var side = _damBend.TryGetValue(BendKey(stroke), out var known)
                ? known
                : DamArch.Guess(Session.City.HalfBlockAltitudes, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1);
            DrawDamLabel(item, stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, side, pixels, zoom, Session.City.Infrastructure.DamName(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1));
        }

        foreach (var plant in Session.City.HydroPlants)
            DrawHydroMark(item, plant.X, plant.Y, pixels, zoom, 1f);
        if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad && !_showTraffic)
        {
            // The density mask can hide most of a placement, including the
            // street the player needs to meet. Show the real frontage.
            var guide = new Color("c4e7fdac");
            foreach (var p in _mapBlocks)
                item.DrawRect(new Rect2(p.X*pixels,p.Y*pixels,p.Width*pixels,p.Height*pixels),guide,false,1.5f/zoom);
        }
        if (Session.Tool == PaintTool.Infrastructure)
            DrawKindNodes(item, Session.PlacingInfrastructure, pixels, zoom);
        if (_showTraffic) return;
        if (Session.Tool == PaintTool.Perimeter) DrawStreets(item, pixels, zoom);
        foreach (var (site,offset,built,available) in _exitMarkers)
        {
            var center = new Vector2((float)site.X,(float)site.Y)*pixels;
            var at = center+offset/zoom;
            var ink = new Color("11242c");
            var color = built ? new Color("62edbc") : available ? Colors.White : new Color("89919f");
            float radius = built ? 7 : available ? 5 : 4;
            if (offset != Vector2.Zero) item.DrawLine(center,at,ink,2/zoom,true);
            item.DrawCircle(at,(radius+2)/zoom,ink,true,-1,true);
            item.DrawCircle(at,radius/zoom,color,true,-1,true);
            if (built) item.DrawCircle(at,3/zoom,ink,true,-1,true);
        }
    }

    private void DrawJunctions(CanvasItem item)
    {
        if (!_showCity || !_showInfrastructure)
            return;
        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        _junctionLayout ??= CollectHighwayJunctions();
        foreach (var (x, y, kind) in _junctionLayout)
            DrawJunctionAt(item, x, y, kind, pixels, zoom);
    }

    private void DrawCityZones(CanvasItem item)
    {
        var pixels = ViewScale.CellPixels;
        foreach (var zone in Session.City.Zones)
        {
            var fill = ToColor(CellPalette.For(Cell.Building(1, zone.Use)));
            fill.A = 0.55f;
            var rect = new Rect2(zone.X * pixels, zone.Y * pixels, zone.CellsWide * pixels, zone.CellsHigh * pixels);
            item.DrawRect(rect, fill, true);
            var edge = fill;
            edge.A = 0.95f;
            item.DrawRect(rect, edge, false, 2f / Math.Max(_camera.Zoom.X, 0.001f));
        }
    }

    private List<InfrastructureLink> DrawnLinks()
    {
        var links = VisibleInfrastructure();
        links.RemoveAll(link => link.Kind == InfrastructureKind.Dam);
        var precise = PreciseAqueducts();
        links.RemoveAll(link => precise.Exists(stroke => RoundsTo(stroke, link)));
        return links;
    }

    /// <summary>
    /// Lane offsets are a fixed number of screen pixels, so the stroke mesh is rebuilt when the zoom changes.
    /// Dam walls, crests, and conduit centerlines keep their world shape; only their screen width changes, and the shader does that.
    /// </summary>
    private void RebuildStrokeMeshes()
    {
        _railwayPaths.Clear();
        if (!_showCity || !_showInfrastructure || _camera == null)
        {
            ReplaceMesh(_strokes, null);
            _railwayTies?.QueueRedraw();
            return;
        }

        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        if (_strokeLayouts == null)
        {
            var links = DrawnLinks();
            _strokeLayouts = links.ConvertAll(link => InfrastructureOffset.Prepare(link, links));
        }
        var lines = new List<Vector2[]>(_strokeLayouts.Count);
        var scales = new List<float>(_strokeLayouts.Count);
        var colors = new List<Color>(_strokeLayouts.Count);
        foreach (var layout in _strokeLayouts)
        {
            var link = layout.Link;
            var points = OffsetPoints(layout, pixels, zoom);
            if (link.Kind == InfrastructureKind.Railway)
                _railwayPaths.Add(points);
            lines.Add(points);
            scales.Add(link.Kind == InfrastructureKind.Railway ? 1.6f : InfrastructureWidth(link));
            colors.Add(InfrastructureColor(link));
        }

        foreach (var stroke in PreciseAqueducts())
        {
            lines.Add([new Vector2(stroke.X0, stroke.Y0) * pixels, new Vector2(stroke.X1, stroke.Y1) * pixels]);
            scales.Add(InfrastructureWidth(InfrastructureKind.Aqueduct));
            colors.Add(InfrastructureColor(InfrastructureKind.Aqueduct));
        }

        ReplaceMesh(_strokes, ScreenLineMesh.FromPolylines(lines, scales, colors));
        _railwayTies?.QueueRedraw();
    }

    private void RebuildStaticInfrastructure()
    {
        if (!_showCity || !_showInfrastructure || _camera == null)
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
        foreach (var stroke in Session.City.Infrastructure.Strokes(InfrastructureKind.Dam))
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
        var links = Session.City.Infrastructure.Links();
        var result = new List<(int, int, HighwayJunctionKind)>();
        var seen = new HashSet<(int X, int Y)>();
        foreach (var node in Session.City.Infrastructure.Nodes)
        {
            if (seen.Add((node.X, node.Y)) && Session.TryJunction(node.X, node.Y, out var kind)
                && HighwayJunctions.IsIntersection(HighwayJunctions.Legs(links, node.X, node.Y)))
                result.Add((node.X, node.Y, kind));
        }
        return result;
    }

    private static void DrawJunctionAt(CanvasItem item, int x, int y, HighwayJunctionKind kind, float pixels, float zoom)
    {
        var side = HighwayJunctions.FootprintCells(kind);
        var rect = new Rect2((x - side * 0.5f) * pixels, (y - side * 0.5f) * pixels, side * pixels, side * pixels);
        var (fill, edge) = JunctionColors(kind);
        item.DrawRect(rect, fill, true);
        item.DrawRect(rect, edge, false, 2f / zoom);
    }

    private static (Color Fill, Color Edge) JunctionColors(HighwayJunctionKind kind) => kind switch
    {
        HighwayJunctionKind.Connected => (new Color(0.90f, 0.72f, 0.28f, 0.30f), new Color(0.95f, 0.80f, 0.38f, 0.95f)),
        _ => (new Color(0.82f, 0.80f, 0.72f, 0.34f), new Color(0.94f, 0.92f, 0.84f, 0.95f)),
    };

    private void DrawKindNodes(CanvasItem item, InfrastructureKind kind, float pixels, float zoom)
    {
        if (kind == InfrastructureKind.Dam)
        {
            DrawDamNodes(item, pixels, zoom);
            return;
        }

        var points = new HashSet<(int X, int Y)>();
        foreach (var link in Session.City.Infrastructure.Links())
        {
            if (link.Kind != kind)
                continue;
            points.Add((link.X0, link.Y0));
            points.Add((link.X1, link.Y1));
        }

        foreach (var span in Session.OpenTrace)
        {
            points.Add((span.X0, span.Y0));
            points.Add((span.X1, span.Y1));
        }

        if (Session.TraceOriginX is int originX && Session.TraceOriginY is int originY && !Session.HasOpenAqueduct)
            points.Add((originX, originY));
        if (kind == InfrastructureKind.Conduit)
        {
            foreach (var vertex in Session.City.HydroConduits)
                points.Add(((int)MathF.Round(vertex.X), (int)MathF.Round(vertex.Y)));
        }

        var visible = VisibleCellRange(Session.City.Width, Session.City.Height, pixels, zoom);
        var radius = 5.5f / zoom;
        var ring = radius + 1.6f / zoom;
        foreach (var (x, y) in points)
        {
            if (x < visible.X0 || y < visible.Y0 || x > visible.X1 || y > visible.Y1)
                continue;
            var at = new Vector2(x, y) * pixels;
            item.DrawCircle(at, ring, new Color(0.15f, 0.12f, 0.05f, 0.95f));
            item.DrawCircle(at, radius, new Color(1f, 0.86f, 0.18f, 1f));
        }

        if (kind != InfrastructureKind.Aqueduct)
            return;
        foreach (var stroke in Session.OpenAqueduct)
        {
            DrawTraceNode(item, stroke.X0, stroke.Y0, visible, pixels, zoom);
            DrawTraceNode(item, stroke.X1, stroke.Y1, visible, pixels, zoom);
        }

        if (Session.TryWaterTip(out var tipX, out var tipY))
            DrawTraceNode(item, tipX, tipY, visible, pixels, zoom);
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

        if (Session.DamOriginX is float originX && Session.DamOriginY is float originY)
            points.Add(new Vector2(originX, originY));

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

    private List<InfrastructureLink> VisibleInfrastructure(InfrastructureLink? extra = null)
    {
        var links = new List<InfrastructureLink>(Session.City.Infrastructure.Links());
        foreach (var span in Session.OpenTrace)
            links.Add(new InfrastructureLink(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Lanes));
        foreach (var stroke in Session.OpenAqueduct)
        {
            if (OnGrid(stroke))
                links.Add(new InfrastructureLink(stroke.Kind, (int)MathF.Round(stroke.X0), (int)MathF.Round(stroke.Y0), (int)MathF.Round(stroke.X1), (int)MathF.Round(stroke.Y1)));
        }
        if (extra is { } more)
            links.Add(more);
        return links;
    }

    private static Vector2[] OffsetPoints(InfrastructureOffset.Layout layout, float pixels, float zoom)
    {
        var link = layout.Link;
        var pitch = 11f / (pixels * zoom);
        var returning = 28f / (pixels * zoom);
        var stroke = InfrastructureOffset.Stroke(layout, pitch, returning);
        if (stroke.Count < 2)
            return [new Vector2(link.X0, link.Y0) * pixels, new Vector2(link.X1, link.Y1) * pixels];

        var points = new Vector2[stroke.Count];
        for (var index = 0; index < stroke.Count; index++)
            points[index] = new Vector2(stroke[index].X, stroke[index].Y) * pixels;
        return points;
    }

    private void DrawOffset(CanvasItem item, InfrastructureLink link, IReadOnlyList<InfrastructureLink> all, float pixels, float zoom)
    {
        var points = OffsetPoints(InfrastructureOffset.Prepare(link, all), pixels, zoom);
        if (link.Kind == InfrastructureKind.Railway)
        {
            DrawRailway(item, points, zoom);
            return;
        }

        var color = InfrastructureColor(link);
        var width = InfrastructureWidth(link) / zoom;
        if (points.Length < 2)
            return;
        if (points.Length == 2)
            item.DrawLine(points[0], points[1], color, width);
        else
            item.DrawPolyline(points, color, width);
    }

    private void DrawRailway(CanvasItem item, Vector2[] points, float zoom)
    {
        if (points.Length < 2)
            return;

        _tiePoints.Clear();
        CollectTies(points, zoom);
        PaintTies(item, zoom);
        item.DrawPolyline(points, new Color(0.04f, 0.04f, 0.04f, 0.95f), 1.6f / zoom, true);
    }

    private void DrawRailwayTies(CanvasItem item)
    {
        if (!_showCity || !_showInfrastructure || _camera == null || _railwayPaths.Count == 0)
            return;
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        _tiePoints.Clear();
        foreach (var points in _railwayPaths)
            CollectTies(points, zoom);
        PaintTies(item, zoom);
    }

    private void CollectTies(Vector2[] points, float zoom)
    {
        var tieHalf = 5f / zoom;
        var spacing = 9f / zoom;
        var cursor = spacing * 0.5f;
        for (var index = 0; index < points.Length - 1; index++)
        {
            var start = points[index];
            var delta = points[index + 1] - start;
            var length = delta.Length();
            if (length < 0.001f)
                continue;
            var direction = delta / length;
            var perpendicular = new Vector2(-direction.Y, direction.X) * tieHalf;
            if (TryClipToView(start, points[index + 1], out var clippedFrom, out var clippedTo))
            {
                var enter = (clippedFrom - start).Dot(direction);
                var exit = (clippedTo - start).Dot(direction);
                if (cursor < enter)
                    cursor += Mathf.Ceil((enter - cursor) / spacing) * spacing;
                while (cursor <= exit)
                {
                    var at = start + direction * cursor;
                    _tiePoints.Add(at - perpendicular);
                    _tiePoints.Add(at + perpendicular);
                    cursor += spacing;
                }
            }

            cursor -= length;
        }
    }

    private void PaintTies(CanvasItem item, float zoom)
    {
        if (_tiePoints.Count >= 2)
            item.DrawMultiline(_tiePoints.ToArray(), new Color(0.04f, 0.04f, 0.04f, 0.95f), 2.8f / zoom, true);
    }

    private static float InfrastructureWidth(InfrastructureLink link) =>
        link.Kind == InfrastructureKind.SurfaceRoad ? 1f + 1.5f * (link.Lanes ?? SurfaceRoad.Default).Forward :
        link.Kind == InfrastructureKind.Highway && link.Lanes is { } lanes
            ? 4f + (lanes.Forward + lanes.Reverse) * .5f
            : InfrastructureWidth(link.Kind);

    private static float InfrastructureWidth(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.Highway => 7f,
        InfrastructureKind.Dam => 6f,
        InfrastructureKind.Conduit => 5f,
        _ => 4f,
    };

    private static Color InfrastructureColor(InfrastructureLink link) =>
        link.Kind == InfrastructureKind.SurfaceRoad ? InfrastructurePanel.StreetColor((link.Lanes ?? SurfaceRoad.Default).Forward)
            : InfrastructureColor(link.Kind);

    private static Color InfrastructureColor(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.Aqueduct => new Color(0.25f, 0.62f, 0.78f, 0.95f),
        InfrastructureKind.Highway => new Color(0.90f, 0.55f, 0.18f, 0.95f),
        InfrastructureKind.PowerGrid => new Color(0.95f, 0.84f, 0.22f, 0.95f),
        InfrastructureKind.Dam => new Color(0.78f, 0.64f, 0.42f, 0.95f),
        InfrastructureKind.Conduit => new Color(0.35f, 0.78f, 0.95f, 0.95f),
        InfrastructureKind.Railway => new Color(0.04f, 0.04f, 0.04f, 0.95f),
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

    private void DrawPlate(CanvasItem item)
    {
        if (_showCity)
            return;
        if (Session.Editing == null)
        {
            item.DrawString(ThemeDB.FallbackFont, new Vector2(24, 48), "Create a block to start.", HorizontalAlignment.Left, -1, 20, Colors.White);
            return;
        }

        DrawBlock(item, Session.Editing);
    }

    private void DrawGuides(CanvasItem item)
    {
        var template = Session.Editing;
        if (template == null)
            return;
        DrawSymmetryLines(item, template);
        DrawGrid(item, template.Width, template.Height, 1);
        if (Session.IsRoadTool || Session.Tool == PaintTool.Empty || Session.Tool == PaintTool.Measure || Session.Tool == PaintTool.Survey)
            DrawMargin(item, template);
    }

    /// <summary>
    /// Road ribbons keep a constant size in the world, so the camera scales them and zoom does not redraw them.
    /// </summary>
    private void DrawRoadLayer(CanvasItem item)
    {
        var template = Session.Editing;
        if (template == null)
            return;
        DrawRoads(item, template.Roads, ToColor(CellPalette.Road));
    }

    private void RefreshZoomLayers()
    {
        if (Session.Mode == EditorMode.City)
        {
            _backdrop.QueueRedraw();
            RebuildStrokeMeshes();
            _junctions?.QueueRedraw();
            _network?.QueueRedraw();
            _contourLabels?.QueueRedraw();
            _scaleRuler?.QueueRedraw();
            _trafficLayer?.QueueRedraw();
        }
        else
        {
            _guides.QueueRedraw();
            _scaleRuler?.QueueRedraw();
            _overlay?.QueueRedraw();
        }
        ReportZoom();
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
        if (Session.Mode == EditorMode.Block && Session.Editing is { } connections)
            DrawOutsideConnections(overlay, connections);

        if (Session.Mode == EditorMode.City)
            DrawCityPlanGhost(overlay);

        if (_hasMouse && Session.Editing != null && Session.Tool is PaintTool.Building or PaintTool.Empty)
        {
            var point = WorldPoint(_localMouse);
            if (Session.Tool == PaintTool.Empty)
            {
                var marked = new Color(0.86f, 0.32f, 0.28f, 0.72f);
                foreach (var line in Session.PreviewEraseRoad(point.X, point.Y))
                {
                    DrawPolygonOn(overlay, RoadGeometry.Corners(line), marked);
                    var radius = line.HalfWidthCells * ViewScale.CellPixels;
                    overlay.DrawCircle(new Vector2(line.X0, line.Y0) * ViewScale.CellPixels, radius, marked);
                    overlay.DrawCircle(new Vector2(line.X1, line.Y1) * ViewScale.CellPixels, radius, marked);
                }

                var surveyWidth = 3f / Math.Max(_camera.Zoom.X, 0.001f);
                foreach (var line in Session.PreviewEraseSurvey(point.X, point.Y))
                {
                    overlay.DrawLine(
                        new Vector2(line.X0, line.Y0) * ViewScale.CellPixels,
                        new Vector2(line.X1, line.Y1) * ViewScale.CellPixels,
                        marked,
                        surveyWidth);
                }
            }

            var face = Session.PreviewZone(point.X, point.Y);
            if (face != null)
            {
                var erasing = Session.Tool == PaintTool.Empty;
                var zone = ToColor(CellPalette.For(Cell.Building(1, Session.BuildingUse)));
                var fill = erasing ? new Color(0.86f, 0.32f, 0.28f, 0.28f) : new Color(zone.R, zone.G, zone.B, 0.38f);
                DrawTriangles(overlay, face.Triangles, fill);
            }
        }

        if (_hasMouse && _buildingStart is { } start && Session.Editing is { } editing)
        {
            var end = BuildingEnd(_localMouse, editing);
            var erasing = Session.Tool == PaintTool.Empty;
            var zone = ToColor(CellPalette.For(Cell.Building(1, Session.BuildingUse)));
            var fill = erasing ? new Color(0.86f, 0.32f, 0.28f, 0.28f) : new Color(zone.R, zone.G, zone.B, 0.38f);
            var edge = erasing ? new Color(0.92f, 0.45f, 0.40f, 0.9f) : new Color(zone.R, zone.G, zone.B, 0.9f);
            var quads = Session.PreviewZoneQuads(start, end);
            if (quads.Count > 0)
            {
                foreach (var quad in quads)
                {
                    DrawPolygonOn(overlay, quad, fill);
                    DrawPolygonOn(overlay, quad, edge, filled: false);
                }
            }
            else
            {
                foreach (var cell in Session.PreviewBuildingArea(start, end))
                {
                    var rect = CellRect(cell.X, cell.Y);
                    overlay.DrawRect(rect, fill, true);
                    overlay.DrawRect(rect, edge, false, 1f);
                }
            }

            if (erasing)
            {
                foreach (var line in Session.PreviewEraseRoads(start, end))
                    DrawPolygonOn(overlay, RoadGeometry.Corners(line), edge);
            }
        }

        if (_hasMouse && Session.HasSurveyOrigin && Session.Editing != null)
        {
            var aim = RoadAim(_localMouse);
            var color = new Color(0.95f, 0.62f, 0.28f, 0.9f);
            var width = 2f / Math.Max(_camera.Zoom.X, 0.001f);
            foreach (var line in Session.PreviewSurvey(aim.X, aim.Y))
            {
                if (!SurveyGeometry.TryVisible(line, Session.Editing.Roads, out var x0, out var y0, out var x1, out var y1))
                    continue;
                overlay.DrawLine(
                    new Vector2(x0, y0) * ViewScale.CellPixels,
                    new Vector2(x1, y1) * ViewScale.CellPixels,
                    color,
                    width);
            }
        }

        if (_hasMouse && Session.IsRoadTool && !Session.HasRoadOrigin && Session.Editing is { } snapping && _camera != null)
        {
            var world = ScreenToWorld(_localMouse, _camera.Zoom.X) / ViewScale.CellPixels;
            if (RoadGeometry.TrySnapExternalConnection(world.X, world.Y, snapping.Width, snapping.Height, out var snapX, out var snapY))
            {
                var at = new Vector2(snapX, snapY) * ViewScale.CellPixels;
                var mark = ToColor(CellPalette.BorderLink);
                var ring = Mathf.Max(9f, ViewScale.CellPixels * 0.85f);
                overlay.DrawArc(at, ring, 0f, Mathf.Tau, 28, mark, 2.25f / Math.Max(_camera.Zoom.X, 0.001f), true);
            }
        }

        if (_hasMouse && Session.HasRoadOrigin && Session.Editing != null)
        {
            var aim = RoadAim(_localMouse);
            var preview = Session.PreviewRoad(aim.X, aim.Y).ToArray();
            var joined = new List<RoadLine>(Session.Editing.Roads);
            joined.AddRange(preview);
            DrawRoads(overlay, preview, ToColor(CellPalette.Road), 0.55f, joined);
        }

        DrawMeasure(overlay);

        if (!_hasMouse || Session.Tool != PaintTool.Stamp || Session.StampTemplateId == null)
            return;
        var stamp = Session.Library.Find(Session.StampTemplateId);
        if (stamp == null || !TryCell(_localMouse, out var x, out var y))
            return;

        if (Session.Mode == EditorMode.City && Session.TryCityBlockOrigin(x, y, out var originX, out var originY))
        {
            DrawCityBrush(overlay, stamp, originX, originY);
            return;
        }

        var legal = Session.Mode == EditorMode.City
            ? StampRules.CanPlaceIntoCity(Session.City, Session.Library, stamp.Id, x, y, out _)
            : Session.Editing != null && StampRules.CanPlaceIntoTemplate(Session.Editing, Session.Library, stamp.Id, x, y, Session.Mirror, out _);
        var texture = Textures.Get(stamp, Session.Library, ViewScale.FinePixelsPerCell);
        var tint = legal ? new Color(1, 1, 1, 0.55f) : new Color(1f, 0.4f, 0.35f, 0.55f);
        var copies = Session.Mode == EditorMode.Block && Session.Editing is { } host && host.Width == host.Height && legal
            ? BlockSymmetry.StampCopies(x, y, stamp.Width, stamp.Height, host.Width, Session.Mirror)
            : new List<StampCopy> { new(x, y, stamp.Width, stamp.Height, 0) };
        foreach (var copy in copies)
            DrawStamp(overlay, texture, copy.X, copy.Y, stamp.Width, stamp.Height, copy.Symmetry, tint);
    }

    private void DrawCityBrush(Node2D overlay, BlockTemplate stamp, int originX, int originY)
    {
        StampBrush.Collect(originX, originY, Session.City.Width, Session.City.Height, Session.Brush, Session.BrushSize, _brushCells);
        var texture = Textures.Get(stamp, Session.Library, ViewScale.FinePixelsPerCell);
        if (_brushCells.Count <= 256)
        {
            foreach (var cell in _brushCells)
            {
                var legal = StampRules.CanPlaceIntoCity(Session.City, Session.Library, stamp.Id, cell.X, cell.Y, out _);
                var tint = legal ? new Color(1, 1, 1, 0.55f) : new Color(1f, 0.4f, 0.35f, 0.55f);
                DrawStamp(overlay, texture, cell.X, cell.Y, stamp.Width, stamp.Height, 0, tint);
            }
        }

        var step = SimConstants.BlockCells;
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

    private void DrawBlock(CanvasItem item, BlockTemplate template)
    {
        var pixels = ViewScale.CellPixels;
        item.DrawRect(new Rect2(0, 0, template.Width * pixels, template.Height * pixels), ToColor(CellPalette.Empty), true);
        var zoning = ToColor(CellPalette.Zoning);
        zoning.A = 0.16f;
        foreach (var face in template.ZoneLayout.Faces)
            DrawTriangles(item, face.Triangles, zoning);
        foreach (var filled in template.FilledZones())
            DrawTriangles(item, filled.Face.Triangles, ToColor(CellPalette.For(Cell.Building(filled.Floors, filled.Use))));
        foreach (var (cell, polygon) in RoadGeometry.Pieces(template))
            DrawPolygonOn(item, polygon, ToColor(CellPalette.For(cell)));

        var survey = new Color(0.95f, 0.62f, 0.28f, 0.95f);
        var surveyWidth = ScreenLineWidth(2f);
        foreach (var line in template.Surveys)
        {
            if (!SurveyGeometry.TryVisible(line, template.Roads, out var x0, out var y0, out var x1, out var y1))
                continue;
            item.DrawLine(new Vector2(x0, y0) * pixels, new Vector2(x1, y1) * pixels, survey, surveyWidth);
        }

        foreach (var child in template.Children)
        {
            var stamped = Session.Library.Find(child.TemplateId);
            if (stamped == null)
                continue;
            var texture = Textures.Get(stamped, Session.Library, ViewScale.FinePixelsPerCell);
            DrawStamp(item, texture, child.X, child.Y, stamped.Width, stamped.Height, child.Symmetry, Colors.White);
            var (width, height) = BlockSymmetry.OrientedSize(stamped.Width, stamped.Height, child.Symmetry);
            item.DrawRect(new Rect2(child.X * pixels, child.Y * pixels, width * pixels, height * pixels), new Color(1, 1, 1, 0.4f), false, 2);
        }

    }

    private void DrawMargin(CanvasItem item, BlockTemplate template)
    {
        var outline = ToColor(CellPalette.Grid);
        var width = ScreenLineWidth(1f);
        for (var x = 0; x < template.Width; x++)
        {
            item.DrawRect(CellRect(x, -1), outline, false, width);
            item.DrawRect(CellRect(x, template.Height), outline, false, width);
        }

        for (var y = 0; y < template.Height; y++)
        {
            item.DrawRect(CellRect(-1, y), outline, false, width);
            item.DrawRect(CellRect(template.Width, y), outline, false, width);
        }
    }

    private static void DrawTriangles(CanvasItem item, (float X, float Y)[][] triangles, Color color)
    {
        foreach (var triangle in triangles)
            DrawPolygonOn(item, triangle, color);
    }

    private Vector2 WorldPoint(Vector2 local)
    {
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return world;
    }

    private void DrawRoads(CanvasItem item, IReadOnlyList<RoadLine> roads, Color color, float alpha = 1f, IReadOnlyList<RoadLine>? joined = null)
    {
        var flat = color;
        flat.A *= alpha;
        var tint = new Color(1f, 1f, 1f, flat.A);
        var asphalt = ToColor(CellPalette.Road);
        asphalt.A = flat.A;
        var sidewalk = ToColor(CellPalette.Sidewalk);
        sidewalk.A = flat.A;
        var filter = item.TextureFilter;
        item.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        var world = joined ?? roads;
        var drawn = new bool[world.Count];
        for (var i = 0; i < world.Count; i++)
            drawn[i] = joined == null || RoadsMatch(roads, world[i]);
        IntersectionLayout.Plan(world, Sidewalks(world), out var slices, out var openings, out var corners);

        foreach (var joint in RoadGeometry.Joints(roads, joined))
        {
            RoadLine? widest = null;
            foreach (var road in roads)
            {
                if (!RoadPattern.OnCenterline(road, (int)MathF.Round(joint.X), (int)MathF.Round(joint.Y)))
                    continue;
                if (widest == null || road.HalfWidthCells > widest.Value.HalfWidthCells)
                    widest = road;
            }

            if (widest is { } source && RoadTextures.Texture(source.DesignId) is { } texture)
                DrawCap(item, source, joint.X, joint.Y, joint.RadiusCells, texture, tint);
            else
                item.DrawCircle(new Vector2(joint.X, joint.Y) * ViewScale.CellPixels, joint.RadiusCells * ViewScale.CellPixels, flat);
        }

        foreach (var opening in openings)
        {
            if (opening.Cover)
                continue;
            if (!ShowsRoad(drawn, opening.Road) && !ShowsRoad(drawn, opening.Also))
                continue;
            DrawPolygonOn(item, opening.Polygon, asphalt);
        }

        foreach (var slice in slices)
        {
            if (!ShowsRoad(drawn, slice.Road))
                continue;
            var line = world[slice.Road];
            if (slice.IsShoulder)
            {
                if (RoadTextures.Texture(line.DesignId) is { } shoulder)
                    DrawShoulder(item, line, shoulder, tint, slice);
                else
                    DrawPolygonOn(item, ShoulderCorners(line, slice), flat);
                continue;
            }

            if (RoadTextures.Texture(line.DesignId) is { } texture)
                DrawRibbon(item, line, texture, tint, slice.Pos0, slice.Neg0, slice.Pos1, slice.Neg1);
            else
                DrawPolygonOn(item, RibbonCorners(line, slice.Pos0, slice.Neg0, slice.Pos1, slice.Neg1), flat);
        }

        foreach (var corner in corners)
        {
            var showA = corner.RoadA >= 0 && corner.RoadA < drawn.Length && drawn[corner.RoadA];
            var showB = corner.RoadB >= 0 && corner.RoadB < drawn.Length && drawn[corner.RoadB];
            if (showA || showB)
                DrawPolygonOn(item, corner.Polygon, sidewalk);
        }

        foreach (var opening in openings)
        {
            if (!ShowsRoad(drawn, opening.Road) && !ShowsRoad(drawn, opening.Also))
                continue;
            DrawPolygonOn(item, opening.Polygon, asphalt);
        }

        item.TextureFilter = filter;
    }

    private SidewalkDepth[] Sidewalks(IReadOnlyList<RoadLine> roads)
    {
        var dress = new SidewalkDepth[roads.Count];
        for (var i = 0; i < roads.Count; i++)
            dress[i] = RoadTextures.SidewalkOf(roads[i].DesignId);
        return dress;
    }

    private static bool ShowsRoad(bool[] drawn, int road) =>
        road >= 0 && road < drawn.Length && drawn[road];

    private static bool RoadsMatch(IReadOnlyList<RoadLine> roads, RoadLine line)
    {
        foreach (var road in roads)
        {
            if (road.X0 == line.X0 && road.Y0 == line.Y0 && road.X1 == line.X1 && road.Y1 == line.Y1
                && road.DesignId == line.DesignId
                && Math.Abs(road.ThicknessMeters - line.ThicknessMeters) < 0.01f)
                return true;
        }

        return false;
    }

    private static (float X, float Y)[] RibbonCorners(RoadLine line, float pos0, float neg0, float pos1, float neg1)
    {
        if (!RoadPattern.TryAxes(line, out _, out var ax, out var ay, out var px, out var py))
            return Array.Empty<(float, float)>();
        var half = line.HalfWidthCells;
        (float X, float Y) At(float along, float side) => (
            line.X0 + ax * along + px * side,
            line.Y0 + ay * along + py * side);
        return new[] { At(pos0, half), At(pos1, half), At(neg1, -half), At(neg0, -half) };
    }

    private static (float X, float Y)[] ShoulderCorners(RoadLine line, RoadSlice slice)
    {
        if (!RoadPattern.TryAxes(line, out _, out var ax, out var ay, out var px, out var py))
            return Array.Empty<(float, float)>();
        (float X, float Y) At(float along, float side) => (
            line.X0 + ax * along + px * side,
            line.Y0 + ay * along + py * side);
        return new[]
        {
            At(slice.Along0, slice.NearAcross),
            At(slice.Along1, slice.NearAcross),
            At(slice.Along1, slice.FarAcross),
        };
    }

    /// <summary>
    /// The shoulder between the two curb corners. Vertex texture coordinates follow the
    /// road's along and across, so a slanted edge does not stretch the picture.
    /// </summary>
    private static void DrawShoulder(CanvasItem item, RoadLine line, Texture2D texture, Color tint, RoadSlice slice)
    {
        if (!RoadPattern.TryAxes(line, out _, out var ax, out var ay, out var px, out var py))
            return;
        var half = Math.Max(line.HalfWidthCells, 1e-4f);
        var periodCells = texture.GetHeight() / RoadPattern.PixelsPerMeter / SimConstants.CellSizeMeters;
        if (periodCells < 1e-3f)
            periodCells = 1f;
        var pixels = ViewScale.CellPixels;
        var poly = new List<(float Along, float Across)>
        {
            (slice.Along0, slice.NearAcross),
            (slice.Along1, slice.NearAcross),
            (slice.Along1, slice.FarAcross),
        };
        var lo = Math.Min(slice.Along0, slice.Along1);
        var hi = Math.Max(slice.Along0, slice.Along1);
        var cursor = lo;
        while (cursor < hi - 1e-4f)
        {
            var periodIndex = Math.Floor(cursor / periodCells);
            var boundary = (float)Math.Min(hi, (periodIndex + 1d) * periodCells);
            if (boundary - cursor < 1e-4f)
                break;
            var piece = ClipAcrossSlab(poly, cursor, boundary);
            if (piece.Count >= 3)
            {
                var points = new Vector2[piece.Count];
                var uvs = new Vector2[piece.Count];
                var colors = new Color[piece.Count];
                for (var i = 0; i < piece.Count; i++)
                {
                    var along = piece[i].Along;
                    var across = piece[i].Across;
                    points[i] = new Vector2(
                        (line.X0 + ax * along + px * across) * pixels,
                        (line.Y0 + ay * along + py * across) * pixels);
                    uvs[i] = new Vector2(0.5f - across / (2f * half), (float)(along / periodCells - periodIndex));
                    colors[i] = tint;
                }

                item.DrawPolygon(points, colors, uvs, texture);
            }

            cursor = boundary;
        }
    }

    private static List<(float Along, float Across)> ClipAcrossSlab(
        List<(float Along, float Across)> poly,
        float lo,
        float hi)
    {
        var above = ClipAlong(poly, lo, keepGreater: true);
        return ClipAlong(above, hi, keepGreater: false);
    }

    private static List<(float Along, float Across)> ClipAlong(
        List<(float Along, float Across)> poly,
        float limit,
        bool keepGreater)
    {
        var next = new List<(float Along, float Across)>();
        if (poly.Count == 0)
            return next;
        bool Inside(float along) => keepGreater ? along >= limit - 1e-5f : along <= limit + 1e-5f;
        var previous = poly[^1];
        var previousIn = Inside(previous.Along);
        foreach (var current in poly)
        {
            var currentIn = Inside(current.Along);
            if (currentIn)
            {
                if (!previousIn)
                    next.Add(Split(previous, current));
                next.Add(current);
            }
            else if (previousIn)
                next.Add(Split(previous, current));
            previous = current;
            previousIn = currentIn;
        }

        return next;

        (float Along, float Across) Split((float Along, float Across) a, (float Along, float Across) b)
        {
            var da = a.Along - limit;
            var db = b.Along - limit;
            var t = Math.Abs(da - db) < 1e-8f ? 0f : da / (da - db);
            return (limit, a.Across + (b.Across - a.Across) * t);
        }
    }

    private static void DrawRibbon(CanvasItem item, RoadLine line, Texture2D texture, Color tint, float pos0, float neg0, float pos1, float neg1)
    {
        if (!RoadPattern.TryAxes(line, out _, out var ax, out var ay, out var px, out var py))
            return;
        if (pos1 - pos0 < 1e-4f || neg1 - neg0 < 1e-4f)
            return;
        var center0 = (pos0 + neg0) * 0.5f;
        var center1 = (pos1 + neg1) * 0.5f;
        if (center1 - center0 < 1e-4f)
            return;
        var half = line.HalfWidthCells;
        var pixels = ViewScale.CellPixels;
        var periodCells = texture.GetHeight() / RoadPattern.PixelsPerMeter / SimConstants.CellSizeMeters;
        if (periodCells < 1e-3f)
            periodCells = center1 - center0;
        var span = center1 - center0;
        Vector2 At(float along, float side) => new(
            (line.X0 + ax * along + px * side) * pixels,
            (line.Y0 + ay * along + py * side) * pixels);
        float Mix(float from, float to, float t) => from + (to - from) * t;
        var along = center0;
        while (along < center1 - 1e-4f)
        {
            var periodIndex = Math.Floor(along / periodCells);
            var boundary = (float)Math.Min(center1, (periodIndex + 1d) * periodCells);
            if (boundary - along < 1e-4f)
                break;
            var t0 = (along - center0) / span;
            var t1 = (boundary - center0) / span;
            var v0 = (float)(along / periodCells - periodIndex);
            var v1 = v0 + (boundary - along) / periodCells;
            var points = new[]
            {
                At(Mix(pos0, pos1, t0), half),
                At(Mix(pos0, pos1, t1), half),
                At(Mix(neg0, neg1, t1), -half),
                At(Mix(neg0, neg1, t0), -half),
            };
            var uvs = new[] { new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, v0) };
            var colors = new[] { tint, tint, tint, tint };
            item.DrawPolygon(points, colors, uvs, texture);
            along = boundary;
        }
    }

    private static void DrawCap(CanvasItem item, RoadLine line, float cx, float cy, float radiusCells, Texture2D texture, Color tint)
    {
        if (!RoadPattern.TryAxes(line, out var length, out var ax, out var ay, out var px, out var py))
            return;
        const int steps = 20;
        var points = new Vector2[steps + 1];
        var uvs = new Vector2[steps + 1];
        var colors = new Color[steps + 1];
        var pixels = ViewScale.CellPixels;
        var period = texture.GetHeight() / RoadPattern.PixelsPerMeter;
        if (period < 1e-3f)
            period = 1f;
        RoadPattern.Map(line, cx, cy, period, length, ax, ay, px, py, out _, out var along);
        var v = along - MathF.Floor(along);
        void Put(int index, float x, float y)
        {
            points[index] = new Vector2(x, y) * pixels;
            RoadPattern.Map(line, x, y, period, length, ax, ay, px, py, out var u, out _);
            uvs[index] = new Vector2(Mathf.Clamp(u, 0f, 1f), v);
            colors[index] = tint;
        }

        Put(0, cx, cy);
        for (var i = 0; i < steps; i++)
        {
            var angle = i / (float)(steps - 1) * Mathf.Tau;
            Put(i + 1, cx + MathF.Cos(angle) * radiusCells, cy + MathF.Sin(angle) * radiusCells);
        }

        item.DrawPolygon(points, colors, uvs, texture);
    }

    private static void DrawPolygonOn(CanvasItem item, (float X, float Y)[] polygon, Color color, bool filled = true)
    {
        if (polygon.Length < 3)
            return;
        var points = new Vector2[polygon.Length];
        for (var i = 0; i < polygon.Length; i++)
            points[i] = new Vector2(polygon[i].X * ViewScale.CellPixels, polygon[i].Y * ViewScale.CellPixels);
        if (!filled)
        {
            var loop = new Vector2[polygon.Length + 1];
            for (var i = 0; i < polygon.Length; i++)
                loop[i] = points[i];
            loop[^1] = points[0];
            item.DrawPolyline(loop, color, 1f);
            return;
        }

        var colors = new Color[polygon.Length];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = color;
        item.DrawPolygon(points, colors);
    }

    private void DrawOutsideConnections(CanvasItem item, BlockTemplate template)
    {
        if (_camera == null)
            return;
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var radius = Mathf.Min(6f / zoom, ViewScale.CellPixels * 3f);
        var color = ToColor(CellPalette.BorderLink);
        var seen = new HashSet<(int X, int Y)>();
        foreach (var (x, y) in RoadGeometry.ExternalConnections(template.Width, template.Height))
            seen.Add((x, y));
        foreach (var (x, y) in RoadGeometry.BorderConnections(template.Roads, template.Width, template.Height))
            seen.Add(((int)MathF.Round(x), (int)MathF.Round(y)));
        var pixels = ViewScale.CellPixels;
        foreach (var (x, y) in seen)
            item.DrawCircle(new Vector2(x, y) * pixels, radius, color);
    }

    private void DrawCityGrid(CanvasItem item, int cellsWide, int cellsHigh)
    {
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var pixels = ViewScale.CellPixels;
        var step = SimConstants.BlockCells;
        var gap = step * pixels * zoom;
        var alpha = Mathf.Clamp((gap - 4f) / 18f, 0f, 1f) * 0.82f;
        if (alpha < 0.03f)
            return;

        var ink = ToColor(CellPalette.Grid);
        var color = new Color(ink.R, ink.G, ink.B, alpha);
        var width = 1.15f / zoom;
        var visible = VisibleCellRange(cellsWide, cellsHigh, pixels, zoom);
        DrawBlockLines(item, visible.X0, visible.X1, step, cellsWide, cellsHigh, pixels, vertical: true, color, width);
        DrawBlockLines(item, visible.Y0, visible.Y1, step, cellsWide, cellsHigh, pixels, vertical: false, color, width);
    }

    private (int X0, int Y0, int X1, int Y1) VisibleCellRange(int cellsWide, int cellsHigh, float pixels, float zoom)
    {
        var half = ViewSize() * 0.5f / zoom;
        var margin = 8f / zoom;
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
            if (!TryClipToView(from, to, out var clippedFrom, out var clippedTo))
                continue;
            item.DrawLine(clippedFrom, clippedTo, color, width);
        }
    }

    private void DrawGrid(CanvasItem item, int cellsWide, int cellsHigh, int step, Color? color = null)
    {
        var pixels = ViewScale.CellPixels;
        var line = color ?? ToColor(CellPalette.Grid);
        var width = ScreenLineWidth(1f);
        for (var x = 0; x <= cellsWide; x += step)
            item.DrawLine(new Vector2(x * pixels, 0), new Vector2(x * pixels, cellsHigh * pixels), line, width);
        for (var y = 0; y <= cellsHigh; y += step)
            item.DrawLine(new Vector2(0, y * pixels), new Vector2(cellsWide * pixels, y * pixels), line, width);

        if (step != 1 || color != null || _camera == null)
            return;
        var majorStep = RoadGeometry.ExternalConnectionCells;
        if (majorStep <= step)
            return;
        var zoom = Mathf.Max(_camera.Zoom.X, 0.0001f);
        var majorWidth = Mathf.Min(2.5f / zoom, pixels);
        var major = new Color(line.R, line.G, line.B, Mathf.Clamp(line.A * 2.1f, line.A, 0.82f));
        var across = cellsHigh * pixels;
        var along = cellsWide * pixels;
        for (var x = 0; x <= cellsWide; x += majorStep)
            DrawVisibleLine(item, new Vector2(x * pixels, 0), new Vector2(x * pixels, across), major, majorWidth);
        for (var y = 0; y <= cellsHigh; y += majorStep)
            DrawVisibleLine(item, new Vector2(0, y * pixels), new Vector2(along, y * pixels), major, majorWidth);
    }

    private float ScreenLineWidth(float screenPixels) =>
        Mathf.Min(screenPixels / _camera.Zoom.X, 2f);

    private void RebuildMeshes()
    {
        _mapBlocks = TrafficDemand.CaptureParcels(Session.City,Session.Library);
        _growthLayer.QueueRedraw();
        Textures.Trim(Session.Library);
        foreach (var node in _meshes.Values)
        {
            _cityRoot.RemoveChild(node);
            node.Free();
        }

        _meshes.Clear();
        foreach (var group in Session.City.Placements.GroupBy(placement => placement.TemplateId))
        {
            var template = Session.Library.Find(group.Key);
            if (template == null)
                continue;
            var placements = group.ToList();
            if (placements.Count == 0)
                continue;

            var instance = new MeshInstance2D
            {
                Name = template.Id,
                Mesh = CityMeshBuilder.Build(placements, template, ViewScale.CellPixels),
                TextureFilter = TextureFilterEnum.Nearest,
            };
            _cityRoot.AddChild(instance);
            _meshes[template.Id] = instance;
        }

        ApplyTextures();
    }

    private void ApplyTextures()
    {
        var pixelsPerCell = _coarse ? ViewScale.CoarsePixelsPerCell : ViewScale.FinePixelsPerCell;
        foreach (var pair in _meshes)
        {
            var template = Session.Library.Find(pair.Key);
            if (template == null)
                continue;
            pair.Value.Texture = Textures.Get(template, Session.Library, pixelsPerCell);
        }
    }

    private void UpdateLod()
    {
        if (Session.Mode != EditorMode.City)
            return;
        var coarse = _camera.Zoom.X < ViewScale.CoarseZoomThreshold;
        if (coarse == _coarse)
            return;
        _coarse = coarse;
        ApplyTextures();
    }

    private void FrameCurrent(Vector2 view)
    {
        if (!TryHostSize(out var cellsWide, out var cellsHigh))
            return;

        var world = new Vector2(cellsWide, cellsHigh) * ViewScale.CellPixels;
        _camera.Position = world * 0.5f;
        var outside = (MapRulerState.OffsetCells + MapRulerState.ThicknessCells) * 2f * ViewScale.CellPixels;
        var framed = world + Vector2.One * outside;
        var pad = Session.Mode == EditorMode.City ? 1.22f : 1.12f;
        var zoomX = view.X / (framed.X * pad);
        var zoomY = view.Y / (framed.Y * pad);
        var zoom = Mathf.Clamp(Mathf.Min(zoomX, zoomY), ViewScale.MinZoom, ViewScale.MaxZoom);
        _camera.Zoom = new Vector2(zoom, zoom);
        if (!_showCity)
            _blockFramed = true;
        RefreshZoomLayers();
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
        _localMouse = Host.GetGlobalTransformWithCanvas().AffineInverse() * globalPosition;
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
        RefreshZoomLayers();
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
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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

        foreach (var stroke in Session.OpenAqueduct)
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

    private bool TryDamTarget(float x, float y, out InfrastructureStroke dam)
    {
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        var reach = 12f / (zoom * ViewScale.CellPixels);
        var grid = Session.City.HalfBlockAltitudes;
        var best = reach;
        var found = false;
        dam = default;
        foreach (var candidate in Session.City.Infrastructure.Strokes(InfrastructureKind.Dam))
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
        return Reservoir.TryOwner(_damWater, x, y, out dam);
    }

    private void InspectHere()
    {
        if (!TryMapPoint(_localMouse, out var cellX, out var cellY))
        {
            CloseInfo();
            CloseHydroMenu();
            return;
        }

        if (Session.TryHydroAt(cellX, cellY, out var plant))
        {
            CloseInfo();
            HydroMenu?.Open(plant, Session.HydroReport(plant), _localMouse, ViewSize());
            return;
        }

        CloseHydroMenu();
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        var reach = 12f / (zoom * ViewScale.CellPixels);
        var inspected = Session.TryInspect(cellX, cellY, reach, out var title, out var lines, out var damFrom, out var damTo, out var damName);
        if (!inspected && Reservoir.TryOwner(_damWater, cellX, cellY, out var lakeDam))
            inspected = Session.TryInspectStroke(lakeDam, out title, out lines, out damFrom, out damTo, out damName);
        if (!inspected)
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
        var links = Session.City.Infrastructure.Links();
        var best = 12f * 12f;
        var hit = false;
        foreach (var node in Session.City.Infrastructure.Nodes)
        {
            var count = HighwayJunctions.Legs(links, node.X, node.Y);
            if (count < 3)
                continue;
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
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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

        if (Session.Tool == PaintTool.ZonePlace && Session.PlacingZoneId != null && TryCell(_localMouse, out var x, out var y))
        {
            var legal = Session.ZoneFits(x, y, out _);
            var fill = ToColor(CellPalette.For(Cell.Building(1, Session.PlacingZoneUse)));
            fill.A = legal ? 0.4f : 0.28f;
            if (!legal)
                fill = new Color(0.86f, 0.32f, 0.28f, 0.35f);
            var pixels = ViewScale.CellPixels;
            var rect = new Rect2(x * pixels, y * pixels, Session.PlacingZoneWide * pixels, Session.PlacingZoneHigh * pixels);
            overlay.DrawRect(rect, fill, true);
            overlay.DrawRect(rect, legal ? new Color(fill.R, fill.G, fill.B, 0.9f) : new Color(0.92f, 0.45f, 0.4f, 0.9f), false, 2f / Math.Max(_camera.Zoom.X, 0.001f));
            return;
        }

        if (Session.Tool == PaintTool.AreaDelete && TryMeasureVertex(_localMouse, out var areaX, out var areaY)
            && Session.TryPreviewArea(areaX, areaY, out var left, out var top, out var right, out var bottom))
        {
            var pixels = ViewScale.CellPixels;
            var rect = new Rect2(left * pixels, top * pixels, (right - left) * pixels, (bottom - top) * pixels);
            overlay.DrawRect(rect, new Color(0.86f, 0.32f, 0.28f, 0.28f), true);
            overlay.DrawRect(rect, new Color(0.92f, 0.45f, 0.4f, 0.95f), false, 2f / Math.Max(_camera.Zoom.X, 0.001f));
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
                var zoom = Math.Max(_camera.Zoom.X, 0.001f);
                if (OnGrid(water))
                {
                    var preview = new InfrastructureLink(water.Kind, (int)MathF.Round(water.X0), (int)MathF.Round(water.Y0), (int)MathF.Round(water.X1), (int)MathF.Round(water.Y1));
                    DrawOffset(overlay, preview, VisibleInfrastructure(preview), pixels, zoom);
                }
                else
                    DrawPlain(overlay, water.X0, water.Y0, water.X1, water.Y1, InfrastructureColor(water.Kind), InfrastructureWidth(water.Kind), pixels, zoom);
            }

            return;
        }

        if (Session.Tool == PaintTool.Infrastructure && TryMeasureVertex(_localMouse, out var cornerX, out var cornerY)
            && Session.TryPreviewTrace(cornerX, cornerY, out var span))
        {
            var pixels = ViewScale.CellPixels;
            var preview = new InfrastructureLink(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Lanes);
            DrawOffset(overlay, preview, VisibleInfrastructure(preview), pixels, Math.Max(_camera.Zoom.X, 0.001f));
            if (TryStretchChange(span.X0, span.Y0, span.X1, span.Y1, out var change))
                DrawElevationTip(overlay, change);
        }
    }

    private void DrawHydroGhost(Node2D overlay)
    {
        var pixels = ViewScale.CellPixels;
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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

        var color = InfrastructureColor(InfrastructureKind.Conduit);
        overlay.DrawLine(
            new Vector2(span.X0, span.Y0) * pixels,
            new Vector2(endX, endY) * pixels,
            new Color(color.R, color.G, color.B, 0.55f),
            InfrastructureWidth(InfrastructureKind.Conduit) / zoom,
            true);
        if (TryStretchChange(span.X0, span.Y0, span.X1, span.Y1, out var change))
            DrawElevationTip(overlay, change);
    }

    private static void DrawHydroMark(CanvasItem item, int originX, int originY, float pixels, float zoom, float alpha)
    {
        var size = SimConstants.InfrastructureCells * pixels;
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
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
        var origin = new Vector2(originX, originY) * pixels;
        var color = InfrastructureColor(InfrastructureKind.Dam);
        overlay.DrawArc(origin, 8f / zoom, 0f, MathF.Tau, 24, new Color(color.R, color.G, color.B, 0.8f), 2f / zoom, true);
        if (!Session.TryPreviewDam(aimX, aimY, out var endX, out var endY))
            return;

        var side = DamArch.Guess(Session.City.HalfBlockAltitudes, originX, originY, endX, endY);
        DrawDamArc(overlay, Session.City.HalfBlockAltitudes, originX, originY, endX, endY, side, pixels, zoom, 0.72f, null);
        var cells = MathF.Sqrt((endX - originX) * (endX - originX) + (endY - originY) * (endY - originY));
        var note = DamLength(cells * SimConstants.CellSizeMeters);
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
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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
        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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
        var width = 1.75f / Math.Max(_camera.Zoom.X, 0.001f);
        overlay.DrawLine(start, end, color, width);
        var mark = 4f / Math.Max(_camera.Zoom.X, 0.001f);
        overlay.DrawCircle(start, mark, color);
        overlay.DrawCircle(end, mark, color);

        var zoom = Math.Max(_camera.Zoom.X, 0.001f);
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
        return Session.Mode == EditorMode.City && x >= 0 && y >= 0 && x <= Session.City.Width && y <= Session.City.Height;
    }

    private bool TryMeasureVertex(Vector2 local, out int x, out int y)
    {
        (x, y) = WorldVertex(local);
        if (Session.Mode == EditorMode.City)
            return x >= 0 && y >= 0 && x <= Session.City.Width && y <= Session.City.Height;
        return Session.Editing != null && RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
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
                if (Session.Mode == EditorMode.City && TryMapPoint(local, out var damX, out var damY))
                    Session.TryPlaceDam(damX, damY);
                return;
            }

            if (Session.PlacingInfrastructure == InfrastructureKind.Conduit)
            {
                if (Session.Mode == EditorMode.City && TryMapPoint(local, out var hydroX, out var hydroY))
                {
                    var zoom = Math.Max(_camera.Zoom.X, 0.001f);
                    var reach = (InfrastructureWidth(InfrastructureKind.Conduit) * 0.5f + 12f) / zoom / ViewScale.CellPixels;
                    Session.TryHydroClick(hydroX, hydroY, reach);
                }
                return;
            }

            if (JunctionMenu != null && JunctionMenu.ContainsLocal(local))
                return;

            if (Session.Mode == EditorMode.City && Session.PlacingInfrastructure == InfrastructureKind.Highway && !Session.HasTraceOrigin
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

            if (Session.Mode == EditorMode.City && Session.PlacingInfrastructure == InfrastructureKind.Aqueduct && TryMapPoint(local, out var aqueductX, out var aqueductY))
            {
                var onDam = TryAqueductDam(aqueductX, aqueductY, out var damX, out var damY);
                Session.TryTraceAqueduct(onDam ? damX : aqueductX, onDam ? damY : aqueductY, onDam);
                return;
            }

            if (Session.Mode == EditorMode.City && TryMeasureVertex(local, out var traceX, out var traceY))
                Session.TryTraceInfrastructure(traceX, traceY);
            return;
        }

        if (Session.Tool == PaintTool.AreaDelete)
        {
            if (Session.Mode == EditorMode.City && TryMeasureVertex(local, out var areaX, out var areaY))
                Session.TryDeleteArea(areaX, areaY);
            return;
        }

        if (Session.Tool == PaintTool.ZonePlace)
        {
            if (Session.Mode == EditorMode.City && TryCell(local, out var zoneX, out var zoneY))
                Session.TryPlaceZone(zoneX, zoneY);
            return;
        }

        if (Session.IsRoadTool)
        {
            if (Session.HasRoadOrigin)
            {
                var aim = RoadAim(local);
                Session.TryRoadClick(aim.X, aim.Y);
            }
            else if (TryRoadStart(local, out var startX, out var startY))
            {
                Session.TryRoadClick(startX, startY);
            }

            return;
        }

        if (Session.Tool == PaintTool.Survey)
        {
            if (Session.HasSurveyOrigin)
            {
                var aim = RoadAim(local);
                Session.TrySurveyClick(aim.X, aim.Y);
            }
            else if (TrySurveyStart(local, out var startX, out var startY))
            {
                Session.TrySurveyClick(startX, startY);
            }

            return;
        }

        if (Session.Tool == PaintTool.Building)
        {
            var point = WorldPoint(local);
            Session.TryFillZone(point.X, point.Y);
            return;
        }

        if (Session.Tool == PaintTool.Empty)
        {
            var point = WorldPoint(local);
            if (!Session.TryErasePoint(point.X, point.Y) && TryCell(local, out var eraseX, out var eraseY, allowMargin: true))
                Session.TryErase(eraseX, eraseY);
            return;
        }

        if (!TryCell(local, out var x, out var y))
            return;

        if (Session.Tool != PaintTool.Stamp && _lastCell.X == x && _lastCell.Y == y)
            return;
        _lastCell = new Vector2I(x, y);
        if (Session.Tool == PaintTool.Stamp)
            Session.TryStamp(x, y);
        else
            Session.TryPaint(x, y);
    }

    private void UpdateHover(Vector2 local)
    {
        if (Session.Mode == EditorMode.City && !_showTraffic && Session.Tool == PaintTool.Perimeter)
        {
            HoverStreet(FindStreet(local));
            SetHover(!_showInfrastructure ? "Show infrastructure to edit streets." :
                _hoverStreet is { } r
                    ? $"{PerimeterRoad.Name(r.Lanes)}  ·  {r.Lanes * IntersectionModel.SaturationFlowPerLane:N0} veh/h each way"
                    : "Click an edge to set both directions. Right-click to reset.");
            return;
        }
        if (TryRuler(local, out _))
        {
            SetHover("Ruler — scroll changes the gap, drag slides the marks by one cell");
            return;
        }

        if (!TryCell(local, out var x, out var y, allowMargin: true))
        {
            SetHover("—");
            return;
        }

        if (Session.Mode == EditorMode.City)
        {
            if (_showTraffic)
            {
                if (_access != null)
                {
                    var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
                    int i = HitAccess(_access, world);
                    if (i != _hoverAccess)
                    {
                        _hoverAccess = i;
                        AccessHover?.Invoke(_access.Roads ? _access.DescribeRoad(i) : _access.Describe(i));
                    }
                }
                return;
            }
            if (Session.Tool == PaintTool.HighwayExit)
            {
                FindExit(local,out var hint);
                SetHover(hint);
                return;
            }
            if (Session.Tool == PaintTool.Infrastructure && Session.PlacingInfrastructure == InfrastructureKind.SurfaceRoad)
            {
                SetHover(Session.HasTraceOrigin ? "Click to extend · Double-click to finish · Right-click to undo a point" :
                    "Click to start a road · Shift-click to set lanes");
                return;
            }
            string text = MapCursor.Describe(x,y,Session.City.Width,Session.City.Height,Session.City.HalfBlockAltitudes);
            if (_showBlocks && _mapBlocks.Length==Session.City.Placements.Count)
            {
                int i=TrafficParcel.Find(_mapBlocks,x,y);
                if (i>=0 && Session.City.Placements[i].Stock is { } stock)
                {
                    var blockDesign=Session.Library.Find(Session.City.Placements[i].TemplateId);
                    var (built,allowed)=stock.DevelopmentBands(blockDesign?.Stats ?? TemplateStats.Zero);
                    text+=$"\nBlock {i}   ·   {built:P0} built   ·   {stock.Residents:N0} residents   ·   {stock.ActiveJobs.Total:N0} jobs";
                    if (allowed<1)
                        text+=$"\n{allowed-built:P1} available   ·   {1-allowed:P1} excluded by density cap";
                    if (stock.Last is { Growth: { } g } last)
                        text+=$"\n{last.Year}   ·   {g.Net:+#,0;-#,0;0} residents   ·   {GrowthText.Homes(g)}   ·   {g.NetJobs:+#,0.0;-#,0.0;0} jobs" +
                            GrowthText.Risk(g.HomesAtRisk);
                    if (stock.ZonedResidents>0 && stock.ZonedBySize==null) text+="\nGrowth needs a saved residential zone design.";
                }
            }
            SetHover(text);
            return;
        }

        var template = Session.Editing;
        if (Session.IsRoadTool && !Session.HasRoadOrigin && template != null && _camera != null)
        {
            var world = ScreenToWorld(_localMouse, _camera.Zoom.X) / ViewScale.CellPixels;
            if (RoadGeometry.TrySnapExternalConnection(world.X, world.Y, template.Width, template.Height, out _, out _))
            {
                SetHover("Outside connection");
                return;
            }
        }

        if (template?.InMargin(x, y) == true)
        {
            SetHover(template.HasEntry(x, y) ? "Entry point" : "Block margin");
            return;
        }

        SetHover($"{x}, {y}");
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
            : Session.IsRoadTool || Session.Tool == PaintTool.Measure || Session.Tool == PaintTool.Survey
                || Session.Tool == PaintTool.Infrastructure
                ? WorldVertex(_localMouse)
                : WorldCell(_localMouse);
        var tape = Session.MeasureLine;
        var originX = Session.Tool == PaintTool.Survey ? Session.SurveyOriginX : Session.RoadOriginX;
        var originY = Session.Tool == PaintTool.Survey ? Session.SurveyOriginY : Session.RoadOriginY;
        var key = (
            cell.X,
            cell.Y,
            (int)Session.Tool,
            originX ?? int.MinValue,
            originY ?? int.MinValue,
            _buildingStart?.X ?? int.MinValue,
            _buildingStart?.Y ?? int.MinValue,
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
        _overlay.QueueRedraw();
    }

    private Vector2I DamAim(Vector2 local)
    {
        if (!_hasMouse || Session.Tool != PaintTool.Infrastructure || Session.PlacingInfrastructure != InfrastructureKind.Dam || _camera == null)
            return new Vector2I(int.MinValue, int.MinValue);
        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        return new Vector2I(Mathf.RoundToInt(world.X * 32f), Mathf.RoundToInt(world.Y * 32f));
    }

    private bool TryCell(Vector2 local, out int x, out int y, bool allowMargin = false)
    {
        if (!TryHostSize(out var hostWidth, out var hostHeight))
        {
            x = 0;
            y = 0;
            return false;
        }

        (x, y) = WorldCell(local);
        return (x >= 0 && y >= 0 && x < hostWidth && y < hostHeight)
            || (allowMargin && Session.Mode == EditorMode.Block && Session.Editing!.InMargin(x, y));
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

    private GridCell RoadAim(Vector2 local)
    {
        if (Session.Editing != null && _camera != null)
        {
            var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
            if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out var x, out var y))
                return new GridCell(x, y);
        }

        return WorldVertex(local);
    }

    private bool TrySurveyStart(Vector2 local, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (Session.Editing == null || _camera == null)
            return false;

        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out x, out y))
            return true;
        if (SurveyGeometry.TrySnapToLine(Session.Editing.Surveys, world.X, world.Y, out x, out y))
            return true;

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private bool TryRoadStart(Vector2 local, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (Session.Editing == null || _camera == null)
            return false;

        var world = ScreenToWorld(local, _camera.Zoom.X) / ViewScale.CellPixels;
        if (RoadGeometry.TrySnapExternalConnection(world.X, world.Y, Session.Editing.Width, Session.Editing.Height, out x, out y))
            return true;
        if (RoadGeometry.TrySnapToCenterline(Session.Editing.Roads, world.X, world.Y, out x, out y))
            return true;
        if (RoadGeometry.TryNearestBorder(world.X, world.Y, Session.Editing.Width, Session.Editing.Height, out x, out y))
            return true;

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private bool TryVertex(Vector2 local, out int x, out int y)
    {
        if (Session.Editing == null)
        {
            x = 0;
            y = 0;
            return false;
        }

        (x, y) = WorldVertex(local);
        return RoadGeometry.OnVertex(x, y, Session.Editing.Width, Session.Editing.Height);
    }

    private GridCell BuildingEnd(Vector2 local, BlockTemplate block)
    {
        var (x, y) = WorldCell(local);
        return new GridCell(Math.Clamp(x, 0, block.Width - 1), Math.Clamp(y, 0, block.Height - 1));
    }

    private void DrawSymmetryLines(CanvasItem item, BlockTemplate template)
    {
        if (!TrySymmetryRing(template, out var center, out var ring))
            return;
        var line = new Color(0.78f, 0.84f, 0.8f, 0.85f);
        var width = ScreenLineWidth(1.5f);
        foreach (var point in ring)
            DrawVisibleLine(item, center, point, line, width);
    }

    /// <summary>
    /// A line across a 256 block is several thousand pixels. Godot drops the whole stroke
    /// when one end is far outside the view, so only the visible part is drawn, in short pieces.
    /// </summary>
    private void DrawVisibleLine(CanvasItem item, Vector2 from, Vector2 to, Color color, float width)
    {
        if (!TryClipToView(from, to, out var start, out var end))
            return;
        const float piece = 512f;
        var span = end - start;
        var length = span.Length();
        if (length <= piece)
        {
            item.DrawLine(start, end, color, width);
            return;
        }

        var steps = Mathf.CeilToInt(length / piece);
        var previous = start;
        for (var step = 1; step <= steps; step++)
        {
            var next = start + span * (step / (float)steps);
            item.DrawLine(previous, next, color, width);
            previous = next;
        }
    }

    private bool TryClipToView(Vector2 from, Vector2 to, out Vector2 clippedFrom, out Vector2 clippedTo)
    {
        var zoom = Mathf.Max(_camera.Zoom.X, 0.001f);
        var half = ViewSize() * 0.5f / zoom;
        var margin = 32f / zoom;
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

    private static bool TrySymmetryRing(BlockTemplate template, out Vector2 center, out Vector2[] ring)
    {
        center = Vector2.Zero;
        ring = Array.Empty<Vector2>();
        if (!BlockSymmetry.Applies(template))
            return false;
        var size = template.Width * ViewScale.CellPixels;
        center = new Vector2(size, size) * 0.5f;
        ring = new[]
        {
            new Vector2(0, center.Y),
            new Vector2(center.X, 0),
            new Vector2(size, center.Y),
            new Vector2(center.X, size),
        };
        return true;
    }

    private static void DrawStamp(CanvasItem item, Texture2D texture, int cellX, int cellY, int cellsWide, int cellsHigh, int symmetry, Color tint)
    {
        var pixels = ViewScale.CellPixels;
        item.DrawSetTransformMatrix(StampTransform(symmetry, cellsWide * pixels, cellsHigh * pixels, cellX * pixels, cellY * pixels));
        item.DrawTextureRect(texture, new Rect2(0, 0, cellsWide * pixels, cellsHigh * pixels), false, tint);
        item.DrawSetTransformMatrix(Transform2D.Identity);
    }

    private static Transform2D StampTransform(int symmetry, float width, float height, float destX, float destY) => symmetry switch
    {
        1 => new Transform2D(new Vector2(-1, 0), new Vector2(0, 1), new Vector2(destX + width, destY)),
        2 => new Transform2D(new Vector2(1, 0), new Vector2(0, -1), new Vector2(destX, destY + height)),
        3 => new Transform2D(new Vector2(-1, 0), new Vector2(0, -1), new Vector2(destX + width, destY + height)),
        4 => new Transform2D(new Vector2(0, 1), new Vector2(-1, 0), new Vector2(destX + height, destY)),
        5 => new Transform2D(new Vector2(0, -1), new Vector2(1, 0), new Vector2(destX, destY + width)),
        6 => new Transform2D(new Vector2(0, 1), new Vector2(1, 0), new Vector2(destX, destY)),
        7 => new Transform2D(new Vector2(0, -1), new Vector2(-1, 0), new Vector2(destX + height, destY + width)),
        _ => new Transform2D(new Vector2(1, 0), new Vector2(0, 1), new Vector2(destX, destY)),
    };

    private static Rect2 CellRect(int x, int y)
    {
        var pixels = ViewScale.CellPixels;
        return new Rect2(x * pixels, y * pixels, pixels, pixels);
    }

    private void AdjustRulerSpacing(bool horizontal, int delta)
    {
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            var spacingX = block.RulerSpacing + (horizontal ? delta : 0);
            var spacingY = block.RulerSpacingY + (horizontal ? 0 : delta);
            Session.SetRuler(spacingX, spacingY, block.RulerOriginX, block.RulerOriginY);
            return;
        }

        var spacing = (horizontal ? _rulers.SpacingX : _rulers.SpacingY) + delta;
        _rulers.SetSpacing(horizontal, spacing);
    }

    private void BeginRulerDrag(bool horizontal, Vector2 local)
    {
        _rulerDragging = true;
        _rulerHorizontal = horizontal;
        _painting = false;
        var cell = WorldCell(local);
        _rulerStartCell = horizontal ? cell.X : cell.Y;
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            Session.BeginRulerChange();
            _rulerEditOpen = true;
            _rulerStartOrigin = horizontal ? block.RulerOriginX : block.RulerOriginY;
            return;
        }

        _rulerStartOrigin = horizontal ? _rulers.OriginX : _rulers.OriginY;
    }

    private void SlideRuler()
    {
        var cell = WorldCell(_localMouse);
        var along = _rulerHorizontal ? cell.X : cell.Y;
        var origin = _rulerStartOrigin + along - _rulerStartCell;
        if (Session.Mode == EditorMode.Block && Session.Editing is { } block)
        {
            if (_rulerHorizontal)
                Session.WriteRuler(block.RulerSpacing, block.RulerSpacingY, origin, block.RulerOriginY);
            else
                Session.WriteRuler(block.RulerSpacing, block.RulerSpacingY, block.RulerOriginX, origin);
            _scaleRuler?.QueueRedraw();
            return;
        }

        _rulers.SetOrigin(_rulerHorizontal, origin);
    }

    private void EndRulerDrag()
    {
        if (!_rulerDragging && !_rulerEditOpen)
            return;
        _rulerDragging = false;
        if (!_rulerEditOpen)
            return;
        _rulerEditOpen = false;
        Session.EndRulerChange();
    }

    private bool TryRuler(Vector2 local, out bool horizontal)
    {
        horizontal = false;
        if (_camera == null)
            return false;
        if (Session.Mode == EditorMode.Block && Session.Editing == null)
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

    private bool TryHostSize(out int width, out int height)
    {
        if (Session.Mode == EditorMode.City)
        {
            width = Session.City.Width;
            height = Session.City.Height;
            return true;
        }

        if (Session.Editing != null)
        {
            width = Session.Editing.Width;
            height = Session.Editing.Height;
            return true;
        }

        width = 0;
        height = 0;
        return false;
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
        RefreshPanLayers();
    }

    private void RefreshPanLayers()
    {
        _guides?.QueueRedraw();
        _scaleRuler?.QueueRedraw();
        if (Session.Mode != EditorMode.City)
            return;
        _backdrop.QueueRedraw();
        _contourLabels?.QueueRedraw();
        _railwayTies?.QueueRedraw();
        if (_showTraffic && _access?.Layer==AccessLayer.Pressure &&
            !_pressureBounds.Encloses(PressureView())) _trafficLayer.QueueRedraw();
    }

    private Rect2 PressureView()
    {
        var size=ViewSize()/_camera.Zoom.X;
        return new Rect2(_camera.Position-size/2,size);
    }

    private void RefreshInfrastructure()
    {
        _strokeLayouts = null;
        _junctionLayout = null;
        RebuildStaticInfrastructure();
        RebuildStrokeMeshes();
        _junctions?.QueueRedraw();
        _network?.QueueRedraw();
    }

    private void ClampCamera()
    {
        if (!TryHostSize(out var width, out var height))
            return;
        var margin = ViewScale.CellPixels * 8f;
        var maxX = Math.Max(-margin, width * ViewScale.CellPixels + margin);
        var maxY = Math.Max(-margin, height * ViewScale.CellPixels + margin);
        _camera.Position = new Vector2(
            Mathf.Clamp(_camera.Position.X, -margin, maxX),
            Mathf.Clamp(_camera.Position.Y, -margin, maxY));
    }

    private void ReleasePaint()
    {
        if (!_painting)
            return;
        _painting = false;
        var stationary = false;
        if (_buildingStart is { } start && Session.Editing is { } block && Host != null)
        {
            var end = BuildingEnd(Host.GetLocalMousePosition(), block);
            stationary = end.X == start.X && end.Y == start.Y;
            var erase = Session.Tool == PaintTool.Empty;
            CancelBuildingArea();
            if (erase)
                Session.TryEraseArea(start, end);
            else
                Session.TryBuildArea(start, end);
        }

        _revertStationaryClick = stationary && Session.StrokeMutated;
        Session.EndStroke();
    }

    private void HandleDoubleClick(Vector2 local)
    {
        _painting = false;
        _buildingStart = null;
        _overlay.QueueRedraw();
        if (_revertStationaryClick)
        {
            _revertStationaryClick = false;
            Session.TryUndo();
        }

        Session.CancelRoad();
        if (TryCell(local, out var x, out var y))
            Session.TryRemoveAt(x, y);
        Session.EndStroke();
    }

    private static Color ToColor(Rgba color) => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private void DrawAccess(CanvasItem item, AccessMap map)
    {
        var plan = map.Plan;
        float unit = 1 / _camera.Zoom.X;
        for (int i = 0; i < plan.Parcels.Length; i++)
        {
            var site=plan.Parcels[i];
            if (site.Footprint==null) DrawSite(i,site);
            else foreach (var p in site.Pieces()) DrawSite(i,p);
        }

        void DrawSite(int i,TrafficParcel p)
        {
            var rect = new Rect2(p.X, p.Y, p.Width, p.Height);
            rect = new Rect2(rect.Position * ViewScale.CellPixels, rect.Size * ViewScale.CellPixels);
            var side = Math.Min(rect.Size.X, rect.Size.Y);
            if (map.Roads)
            {
                item.DrawRect(rect, new Color(UiKit.Window, .85f));
                return;
            }
            // A neutral seam keeps zoning colours from showing through adjacent bands.
            item.DrawRect(rect, UiKit.Window);
            rect = rect.Grow(-Math.Min(side * .04f, unit * .55f));
            item.DrawRect(rect, map.Fill(i));
            if (map.Marker(i))
            {
                var radius = Math.Min(side * .12f, unit * 4);
                item.DrawCircle(rect.GetCenter(), radius * 1.4f, UiKit.Window);
                item.DrawCircle(rect.GetCenter(), radius, Colors.White);
            }
            if (i == map.Selected)
            {
                var border = Math.Min(side * .12f, unit * 3);
                item.DrawRect(rect.Grow(-border), UiKit.Window, false, border * 1.75f);
                item.DrawRect(rect.Grow(-border), UiKit.Accent, false, border);
            }
        }
        if (map.Delays.Length > 0) DrawCommuteArrows(item, map, unit);
        if (!map.Roads || plan.Congestion is not { } c) return;
        if (map.Layer==AccessLayer.Pressure)
        {
            // Retain a margin so ordinary pans can reuse the draw commands.
            _pressureBounds=PressureView().Grow(180*unit);
            PressureOverlay.Draw(item,map,unit,_pressureBounds);
            return;
        }
        float width = Math.Min(3.2f * unit, SimConstants.BlockCells * ViewScale.CellPixels * .085f);
        float offset = .72f * width;
        for (int l = 0; l < c.Critical.Length; l++)
        {
            double ratio = map.RoadRatio(l);
            DrawTrafficLink(item, c.Graph, l, map.RoadColor(ratio),
                width * (ratio > 1 ? 1 : .65f), offset, ViewScale.CellPixels, arrow: ratio >= .8 && width > unit * 2);
        }
        if (map.SelectedLink >= 0)
        {
            int l = map.SelectedLink;
            DrawTrafficLink(item, c.Graph, l, Colors.White, width * 1.15f, offset, ViewScale.CellPixels, arrow: true);
            var link = c.Graph.Links[l];
            var a = c.Graph.Nodes[link.From];
            var b = c.Graph.Nodes[link.To];
            var center = new Vector2((float)(a.XCells + b.XCells), (float)(a.YCells + b.YCells)) * (.5f * ViewScale.CellPixels);
            item.DrawArc(center, 14 * unit, 0, Mathf.Tau, 40, UiKit.Window, 5 * unit, true);
            item.DrawArc(center, 14 * unit, 0, Mathf.Tau, 40, UiKit.Accent, 2 * unit, true);
        }
    }

    private static void DrawCommuteArrows(CanvasItem item, AccessMap map, float unit)
    {
        Vector2 Center(int index)
        {
            var p = map.Plan.Parcels[index];
            if (p.Footprint!=null) p=p.Pieces().First();
            return new Vector2(p.X + p.Width * .5f, p.Y + p.Height * .5f) * ViewScale.CellPixels;
        }

        // Draw in pixels relative to the selection. Fan out similar bearings
        // so that even three blocks in the same column have distinct arrows.
        var center = Center(map.Selected);
        var ends = map.Delays.Select(d =>
            (Center(d.Home == map.Selected ? d.Job : d.Home) - center) / unit).ToArray();
        item.DrawSetTransform(center, 0, Vector2.One * unit);
        var ink = UiKit.Window;
        var gold = UiKit.Accent;
        for (int i = map.Delays.Length - 1; i >= 0; i--)
        {
            var delta = ends[i];
            float length = delta.Length();
            if (length < 1) continue;
            float spread = 0;
            for (int j = 0; j < ends.Length; j++)
            {
                if (i == j) continue;
                float angle = ends[j].AngleTo(delta);
                int side = angle == 0 ? i.CompareTo(j) : Math.Sign(angle);
                spread += side * Math.Max(0, .6f - Math.Abs(angle));
            }
            var bend = new Vector2(-delta.Y, delta.X) * spread;
            Vector2 Point(float t) => delta * t + bend * (t * (1 - t));
            var path = new Vector2[25];
            for (int k = 0; k < path.Length; k++) path[k] = Point(k / 24f);
            float scale = Math.Min(1, length / 44);
            item.DrawPolyline(path, ink, 6 * scale, true);
            item.DrawPolyline(path, gold, 3 * scale, true);
            bool outward = map.Delays[i].Home == map.Selected;
            var tip = Point(outward ? .7f : .35f);
            var dir = (tip - Point(outward ? .6f : .45f)).Normalized() * scale;
            var wing = new Vector2(-dir.Y, dir.X);
            void Head(float front, float back, float width, Color color)
            {
                var tail = tip - dir * back;
                item.DrawColoredPolygon([tip + dir * front, tail + wing * width, tail - wing * width], color);
            }
            Head(3, 13, 9, ink);
            Head(0, 11, 6, gold);
        }
        item.DrawCircle(Vector2.Zero, 6, ink, true, -1, true);
        item.DrawCircle(Vector2.Zero, 4, gold, true, -1, true);
        var font = ThemeDB.FallbackFont;
        for (int i = 0; i < map.Delays.Length; i++)
        {
            var at = ends[i];
            var radius = Math.Min(11, at.Length() * .31f);
            for (int j = 0; j < ends.Length; j++)
                if (j != i) radius = Math.Min(radius, Math.Max(2, at.DistanceTo(ends[j]) * .5f - 1));
            item.DrawCircle(at, radius + 1.5f, ink, true, -1, true);
            item.DrawCircle(at, radius, gold, true, -1, true);
            if (radius < 4.5f) continue;
            int size = Math.Clamp((int)(radius * 1.7f), 9, 15);
            item.DrawString(font, at + new Vector2(-radius, size * .36f), (i + 1).ToString(),
                HorizontalAlignment.Center, radius * 2, size, ink);
        }
        item.DrawSetTransform(Vector2.Zero);
    }

    private static void DrawTrafficLink(
        CanvasItem item,
        BoulevardGraph graph,
        int index,
        Color color,
        float width,
        float shift,
        float pixels,
        bool arrow)
    {
        var link = graph.Links[index];
        var from = graph.Nodes[link.From];
        var to = graph.Nodes[link.To];
        var start = new Vector2((float)from.XCells, (float)from.YCells) * pixels;
        var end = new Vector2((float)to.XCells, (float)to.YCells) * pixels;
        var delta = end - start;
        if (delta.LengthSquared() < 1f)
            return;
        var dir = delta.Normalized();
        var right = new Vector2(-dir.Y, dir.X);
        start += right * shift;
        end += right * shift;
        var half = right * (width * 0.5f);
        item.DrawPolygon(
            new[] { start - half, start + half, end + half, end - half },
            new[] { color, color, color, color });
        if (!arrow || delta.Length() < width * 2.5f)
            return;
        var tip = start.Lerp(end, 0.62f) + dir * width * 0.9f;
        var back = tip - dir * width * 1.7f;
        var wing = right * width * 0.95f;
        item.DrawPolygon(new[] { tip, back + wing, back - wing }, new[] { color, color, color });
    }

    private sealed partial class ViewLayer : Node2D
    {
        public enum LayerKind
        {
            Backdrop,
            ScaleRuler,
            ContourLabels,
            Junctions,
            Network,
            RailwayTies,
            Plate,
            Guides,
            Roads,
            Traffic,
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
                case LayerKind.Junctions:
                    Host.DrawJunctions(this);
                    break;
                case LayerKind.Network:
                    Host.DrawNetwork(this);
                    break;
                case LayerKind.RailwayTies:
                    Host.DrawRailwayTies(this);
                    break;
                case LayerKind.Plate:
                    Host.DrawPlate(this);
                    break;
                case LayerKind.Roads:
                    Host.DrawRoadLayer(this);
                    break;
                case LayerKind.Traffic:
                    if (Host._access != null) Host.DrawAccess(this, Host._access);
                    break;
                default:
                    Host.DrawGuides(this);
                    break;
            }
        }
    }
}
