namespace Megablock;

public enum EditorMode
{
    Block,
    City,
}

public enum PaintTool
{
    Empty,
    RoadOne,
    RoadTwo,
    Road,
    Building,
    Stamp,
    Measure,
    Survey,
    ZonePlace,
    Infrastructure,
    AreaDelete,
    Select,
    HighwayExit,
    Perimeter,
}

public readonly record struct MeasureSegment(int X0, int Y0, int X1, int Y1)
{
    public float Meters
    {
        get
        {
            var dx = X1 - X0;
            var dy = Y1 - Y0;
            return MathF.Sqrt(dx * dx + dy * dy) * SimConstants.CellSizeMeters;
        }
    }

    public string Label
    {
        get
        {
            var meters = Meters;
            var whole = MathF.Round(meters);
            if (MathF.Abs(meters - whole) < 0.001f)
                return $"{(int)whole} m";
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{meters:0.0} m");
        }
    }
}

public readonly record struct SessionNotice(bool RefreshLibrary, bool RebuildCity, bool Persist, bool RefreshChrome);

public sealed class EditorSession
{
    private const string WedgeStatus = "Keep that edit inside one wedge. It is mirrored to the others.";
    public EditorSession(CityDocument city)
    {
        City = city;
    }

    public TemplateLibrary Library { get; private set; } = new();

    // Discarding a map must also discard changes to the shared block editor.
    internal void AdoptProject(EditorSession loaded)
    {
        Library = loaded.Library;
        Editing = Library.Find(Editing?.Id) ?? loaded.Editing;
        if (Editing != null) BindMirror(Editing);
        StampTemplateId = null;
        AdoptCity(loaded.City, refreshLibrary: true);
        UseSelect();
    }
    public CityDocument City { get; private set; }
    public bool ZoneNewBlocks { get; set; }

    internal void FinishTurn() => _history.Clear();

    public void SetStock(Guid id, double builtHousing, double occupied, double workplaces, double active,
        QualificationMix? skills = null)
    {
        int i = City.Placements.FindIndex(p => p.Stock?.Id == id);
        if (i < 0) throw new InvalidOperationException("Block no longer present.");
        var p = City.Placements[i];
        var next = p.Stock!.SetShares(builtHousing, occupied, workplaces, active);
        // Existing non-workers stay non-workers. Only newly added residents
        // contribute new workers at the current city participation rate.
        if (p.Stock.Labour is { } local && next.Residents > p.Stock.Residents)
        {
            double percent = City.Traffic.EmployedResidentPercent;
            double cityShare = Math.Clamp(percent,0,100)/100;
            double count = p.Stock.Residents * (percent == local.CityPercent ? local.Share : cityShare)
                + (next.Residents-p.Stock.Residents)*cityShare;
            Levels? remaining = null;
            if (percent == local.CityPercent && local.Remaining is { } kept && count>0)
            {
                var entrants = QualificationPlan.For(next with { Labour=null },City.Year,
                    PopulationStructure.Seed(City.Year),percent);
                remaining = (kept*(p.Stock.Residents*local.Share) +
                    entrants.Workers*((next.Residents-p.Stock.Residents)*cityShare)).Shares();
            }
            next = next with { Labour = new LocalLabour(Math.Clamp(count/next.Residents,0,1),percent,remaining) };
        }
        if (skills is { } mix)
        {
            if (!mix.Valid()) throw new ArgumentOutOfRangeException(nameof(skills));
            if (mix!=next.Skills && next.Labour is { } labour)
                next = next with { Labour = labour with { Remaining=null } };
            next = next with { Skills = mix };
        }
        NoteEdit();
        City.Placements[i] = p with { Stock = next };
        CommitEdit();
        Changed?.Invoke(new SessionNotice(false, true, true, false));
    }

    /// <summary>Swaps the open city. Block templates stay. Undo of the previous city is dropped.</summary>
    public void AdoptCity(CityDocument city, bool refreshLibrary = false)
    {
        City = city;
        StrokeMutated = false;
        ClearTrace();
        ClearArea();
        ClearMeasure();
        RoadOriginX = null;
        RoadOriginY = null;
        SurveyOriginX = null;
        SurveyOriginY = null;
        _history.Clear();
        Changed?.Invoke(new SessionNotice(refreshLibrary, true, false, true));
    }
    public BlockTemplate? Editing { get; private set; }
    public EditorMode Mode { get; private set; } = EditorMode.Block;
    public MirrorMode Mirror { get; private set; } = MirrorMode.Four;
    public PaintTool Tool { get; private set; } = PaintTool.Measure;
    public int? RoadOriginX { get; private set; }
    public int? RoadOriginY { get; private set; }
    public bool HasRoadOrigin => RoadOriginX.HasValue;
    public int? SurveyOriginX { get; private set; }
    public int? SurveyOriginY { get; private set; }
    public bool HasSurveyOrigin => SurveyOriginX.HasValue;
    public int? MeasureOriginX { get; private set; }
    public int? MeasureOriginY { get; private set; }
    public bool HasMeasureOrigin => MeasureOriginX.HasValue;
    public MeasureSegment? MeasureLine { get; private set; }
    public bool HasMeasure => HasMeasureOrigin || MeasureLine != null;
    public bool IsRoadTool => Tool is PaintTool.RoadOne or PaintTool.RoadTwo or PaintTool.Road;
    public bool IsSurveyTool => Tool == PaintTool.Survey;
    public int RoadLanes => Tool == PaintTool.RoadTwo ? 2 : 1;
    public string? PlacingRoadId { get; private set; }
    public string? PlacingRoadName { get; private set; }
    public float PlacingThickness { get; private set; }
    public float RoadThicknessMeters => Tool switch
    {
        PaintTool.RoadTwo => SimConstants.TwoLaneThicknessMeters,
        PaintTool.Road when PlacingThickness > 0f => PlacingThickness,
        _ => SimConstants.LaneThicknessMeters,
    };
    public string? StampTemplateId { get; private set; }
    public StampBrushShape Brush { get; private set; } = StampBrushShape.Square;
    public int BrushSize { get; private set; } = StampBrush.MinSize;
    private readonly List<(int X, int Y)> _brushCells = new();
    public string? PlacingZoneId { get; private set; }
    public string? PlacingZoneName { get; private set; }
    public int PlacingZoneWide { get; private set; }
    public int PlacingZoneHigh { get; private set; }
    public BuildingUse PlacingZoneUse { get; private set; }
    public InfrastructureKind PlacingInfrastructure { get; private set; } = InfrastructureKind.Railway;

    /// <summary>River reaches use their flow for width while the water tool is selected.</summary>
    public bool WidenRivers { get; private set; }

    public void SetWidenRivers(bool widen) => WidenRivers = widen;
    public int? TraceOriginX { get; private set; }
    public float? DamOriginX { get; private set; }
    public float? DamOriginY { get; private set; }
    public bool HasDamOrigin => DamOriginX.HasValue;
    public int? TraceOriginY { get; private set; }
    public bool HasTraceOrigin => TraceOriginX.HasValue;
    public int? HydroOriginX { get; private set; }
    public int? HydroOriginY { get; private set; }
    public bool HasHydroOrigin => HydroOriginX.HasValue;
    public int? AreaOriginX { get; private set; }
    public int? AreaOriginY { get; private set; }
    public bool HasAreaOrigin => AreaOriginX.HasValue;
    public IReadOnlyList<InfrastructureSpan> OpenTrace => _openTrace;
    public IReadOnlyList<InfrastructureStroke> OpenAqueduct => _waterTrace;
    public bool HasOpenAqueduct => _waterArmed || _waterTrace.Count > 0;

    public bool TryWaterTip(out float x, out float y)
    {
        x = _waterX;
        y = _waterY;
        return _waterArmed;
    }
    public byte BuildingFloors { get; set; } = 5;
    public BuildingUse BuildingUse { get; set; } = BuildingUse.Residential;
    public string? PlacingBlockZoneId { get; private set; }
    public string? PlacingBlockZoneName { get; private set; }
    public float PlacingBlockPeoplePerSquareMeter { get; private set; }
    public float PlacingBlockJobsPerSquareMeter { get; private set; }
    public string Status { get; private set; } = "Paint roads and buildings.";
    public bool StrokeMutated { get; private set; }

    public event Action<SessionNotice>? Changed;

    private readonly EditHistory _history = new();
    private readonly List<InfrastructureSpan> _openTrace = new();
    private readonly List<InfrastructureStroke> _waterTrace = new();
    private bool _waterArmed;
    private float _waterX;
    private float _waterY;
    private List<(float X, float Y)>? _conduitPrefix;
    private int _conduitChain;
    private bool _rulerDirty;
    private PaintTool _blockTool = PaintTool.Measure;
    private PaintTool _cityTool = PaintTool.Measure;

    public void SetMirror(MirrorMode mirror)
    {
        if (mirror != MirrorMode.Four)
            mirror = MirrorMode.Four;
        if (Mirror == mirror && (Editing == null || Editing.Mirror == mirror))
            return;
        NoteEdit();
        Mirror = mirror;
        if (Editing != null)
            Editing.Mirror = mirror;
        CommitEdit();
        Changed?.Invoke(new SessionNotice(false, false, true, true));
    }

    /// <summary>Square blocks mirror across the vertical and horizontal axes.</summary>
    private void BindMirror(BlockTemplate template)
    {
        template.Mirror = MirrorMode.Four;
        Mirror = MirrorMode.Four;
    }

    public void SetRuler(int spacingX, int spacingY, int originX, int originY)
    {
        if (Editing == null)
            return;
        NoteEdit();
        if (!Editing.SetRuler(spacingX, spacingY, originX, originY))
        {
            CommitEdit();
            return;
        }

        CommitEdit();
        Changed?.Invoke(new SessionNotice(false, false, true, false));
    }

    public void BeginRulerChange()
    {
        if (Editing == null)
            return;
        _rulerDirty = false;
        NoteEdit();
    }

    public bool WriteRuler(int spacingX, int spacingY, int originX, int originY)
    {
        if (Editing == null || !Editing.SetRuler(spacingX, spacingY, originX, originY))
            return false;
        _rulerDirty = true;
        return true;
    }

    public void EndRulerChange()
    {
        CommitEdit();
        if (!_rulerDirty)
            return;
        _rulerDirty = false;
        Changed?.Invoke(new SessionNotice(false, false, true, false));
    }

    public void SetStatus(string status)
    {
        if (Status == status)
            return;
        Status = status;
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public BlockTemplate CreateTemplate(string name, int size)
    {
        if (size < SimConstants.MinTemplateSize || size > SimConstants.MaxTemplateSize
            || !System.Numerics.BitOperations.IsPow2(size))
            throw new ArgumentOutOfRangeException(nameof(size), "Block size must be a supported power of two.");

        CancelRoad();
        EndStroke();
        if (string.IsNullOrWhiteSpace(name))
            name = "Block";

        NoteEdit();
        var template = new BlockTemplate(Guid.NewGuid().ToString("N"), name.Trim(), size, size);
        Library.Add(template);
        Editing = template;
        Mode = EditorMode.Block;
        BindMirror(template);
        TemplateMath.Recompute(template, Library);
        CommitEdit();
        Status = $"Editing {template.Name}.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        return template;
    }

    public void AdoptLoaded(BlockTemplate template, bool select)
    {
        Library.Add(template);
        if (select)
        {
            Editing = template;
            BindMirror(template);
        }
    }

    public void SelectLoaded(string id)
    {
        var template = Library.Find(id);
        if (template == null)
            return;
        Editing = template;
        Mode = EditorMode.Block;
        BindMirror(template);
        Status = $"Editing {template.Name}.";
    }

    public bool TryEdit(string id, out string? error)
    {
        CancelRoad();
        EndStroke();
        var template = Library.Find(id);
        if (template == null)
        {
            error = "No such block.";
            SetStatus(error);
            return false;
        }

        Editing = template;
        Mode = EditorMode.Block;
        BindMirror(template);
        Status = $"Editing {template.Name}.";
        Changed?.Invoke(new SessionNotice(true, false, false, true));
        error = null;
        return true;
    }

    public bool TryDelete(string id, out string? error)
    {
        CancelRoad();
        EndStroke();
        var template = Library.Find(id);
        if (template == null)
        {
            error = "No such block.";
            SetStatus(error);
            return false;
        }

        if (StampRules.IsReferenced(Library, City, id))
        {
            error = "That block is stamped somewhere. Remove those stamps first.";
            SetStatus(error);
            return false;
        }

        NoteEdit();
        Library.Remove(id);
        if (Editing?.Id == id)
            Editing = Library.All.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (StampTemplateId == id)
        {
            StampTemplateId = null;
            if (Tool == PaintTool.Stamp)
                Tool = PaintTool.RoadOne;
        }

        CommitEdit();
        Status = "Deleted block.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        error = null;
        return true;
    }

    public void RenameEditing(string name)
    {
        if (Editing == null)
            return;
        RenameTemplate(Editing.Id, name);
    }

    public void RenameTemplate(string id, string name)
    {
        var template = Library.Find(id);
        if (template == null)
            return;
        name = string.IsNullOrWhiteSpace(name) ? template.Name : name.Trim();
        if (name == template.Name)
            return;
        EndStroke();
        NoteEdit();
        template.Name = name;
        CommitEdit();
        Status = $"Renamed to {name}.";
        Changed?.Invoke(new SessionNotice(true, false, true, true));
    }

    public void SetMode(EditorMode mode)
    {
        if (Mode == mode)
            return;
        if (Mode == EditorMode.Block)
            _blockTool = Tool;
        else
            _cityTool = Tool;
        CancelRoad();
        ClearMeasure();
        ClearTrace();
        ClearArea();
        EndStroke();
        Mode = mode;
        Tool = mode == EditorMode.Block ? _blockTool : _cityTool;
        Status = mode == EditorMode.City
            ? "Stamp blocks onto the city grid."
            : Editing == null ? "Create a block to edit." : $"Editing {Editing.Name}.";
        Changed?.Invoke(new SessionNotice(false, true, false, true));
    }

    public void SetTool(PaintTool tool)
    {
        var same = Tool == tool;
        CancelRoad();
        ClearMeasure();
        ClearTrace();
        ClearArea();
        if (same)
            return;
        EndStroke();
        Tool = tool;
        if (tool == PaintTool.Measure)
            Status = MeasurePrompt();
        else if (tool == PaintTool.Survey)
            Status = "Surveyor. Click a corner on a road.";
        else if (tool == PaintTool.Road)
            Status = PlacingRoadName == null
                ? "Choose a road on the right."
                : $"Place {PlacingRoadName}. Click a road to start.";
        else if (tool == PaintTool.Building)
            Status = PlacingBlockZoneName == null
                ? "Choose a zone on the right."
                : $"Place {PlacingBlockZoneName}. Click inside the area a road can zone.";
        else if (tool == PaintTool.ZonePlace)
            Status = PlacingZoneName == null
                ? "Choose a zone on the right."
                : $"Place {PlacingZoneName}. Click the map.";
        else if (tool == PaintTool.Perimeter)
            Status = "Streets • Click a block edge to set both directions. Right-click to restore a boulevard.";
        else if (tool == PaintTool.HighwayExit)
            Status = "Highway exits • Click white to build or green to edit. Grey crossings are within 800 m.";
        else if (tool == PaintTool.Infrastructure)
            Status = InfrastructurePrompt();
        else if (tool == PaintTool.AreaDelete)
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
        else if (tool == PaintTool.Select)
            Status = "Select. Drag to pan the map. Click a dam to see what it holds.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public void UseSelect() => SetTool(PaintTool.Select);

    public void UseAreaDelete()
    {
        if (Tool == PaintTool.AreaDelete)
        {
            ClearArea();
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        SetTool(PaintTool.AreaDelete);
    }

    public void CancelArea()
    {
        if (!HasAreaOrigin)
            return;
        ClearArea();
        if (Tool == PaintTool.AreaDelete)
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    /// <summary>Drops the rectangle corner when a double-click lands on it again.</summary>
    public bool TryCancelAreaAt(int x, int y)
    {
        if (Tool != PaintTool.AreaDelete || !HasAreaOrigin || !SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        if (AreaOriginX != cornerX || AreaOriginY != cornerY)
            return false;
        CancelArea();
        return true;
    }

    public bool TryPreviewArea(int x, int y, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        if (Tool != PaintTool.AreaDelete || AreaOriginX is not int originX || AreaOriginY is not int originY)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        left = Math.Min(originX, cornerX);
        right = Math.Max(originX, cornerX);
        top = Math.Min(originY, cornerY);
        bottom = Math.Max(originY, cornerY);
        return right > left && bottom > top;
    }

    public bool TryDeleteArea(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.AreaDelete || !SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (AreaOriginX == null)
        {
            NoteEdit();
            CommitEdit();

            AreaOriginX = cornerX;
            AreaOriginY = cornerY;
            Status = "Click the opposite point. Double-click it to cancel.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        var originX = AreaOriginX ?? cornerX;
        var originY = AreaOriginY ?? cornerY;
        if (originX == cornerX || originY == cornerY)
        {
            Status = "Click a different point so the area has a width and a height.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        ClearArea();

        NoteEdit();
        var cut = City.Infrastructure.CutRectangle(originX, originY, cornerX, cornerY);
        cut |= HydroCut.CutRectangle(City.HydroPlants, City.HydroConduits, originX, originY, cornerX, cornerY);
        if (cut) City.PruneHighways(Library);
        CommitEdit();
        Status = cut ? "Deleted the infrastructure inside the area." : "Nothing in that area.";
        Changed?.Invoke(new SessionNotice(false, false, cut, true));
        return cut;
    }

    /// <summary>Removes the hydro plant under the point, and the conduits that leave it.</summary>
    public bool TryDeleteHydro(float x, float y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.AreaDelete || !TryHydroAt(x, y, out var plant))
            return false;

        ClearArea();
        NoteEdit();
        City.HydroPlants.RemoveAll(candidate => candidate.X == plant.X && candidate.Y == plant.Y);
        City.HydroConduits.RemoveAll(vertex => vertex.PlantX == plant.X && vertex.PlantY == plant.Y);
        CommitEdit();
        Status = "Deleted the hydro plant.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    /// <summary>Removes the dam. The lake and the wall both identify it.</summary>
    public bool TryDeleteDam(InfrastructureStroke stroke)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.AreaDelete || stroke.Kind != InfrastructureKind.Dam)
            return false;

        NoteEdit();
        if (!City.Infrastructure.RemoveStroke(stroke))
        {
            CommitEdit();
            return false;
        }

        ClearArea();
        CommitEdit();
        Status = "Deleted the dam.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    /// <summary>Removes the straight infrastructure run under the point. A single click only starts a rectangle.</summary>
    public bool TryDeleteRun(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.AreaDelete || !SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (City.Infrastructure.HasRun(cornerX, cornerY))
        {
            ClearArea();
            NoteEdit();
            City.Infrastructure.CutRun(cornerX, cornerY);
            City.PruneHighways(Library);
            CommitEdit();
            Status = "Deleted the line up to the next bend.";
            Changed?.Invoke(new SessionNotice(false, false, true, true));
            return true;
        }

        NoteEdit();
        if (!HydroCut.CutRun(City.HydroConduits, cornerX, cornerY))
        {
            CommitEdit();
            return false;
        }

        ClearArea();
        CommitEdit();
        Status = "Deleted the conduit up to the next bend.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    public void UseZone(SavedZone zone)
    {
        var (wide, high) = CityPlan.CellsFor(zone.Design);
        PlacingZoneId = zone.Id;
        PlacingZoneName = zone.Name;
        PlacingZoneWide = wide;
        PlacingZoneHigh = high;
        PlacingZoneUse = zone.Design.Use;
        if (Tool == PaintTool.ZonePlace)
        {
            Status = $"Place {zone.Name}. Click the map.";
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        SetTool(PaintTool.ZonePlace);
    }

    internal HighwayPlan ExitPlan() => HighwayPlan.Capture(City, TrafficDemand.CaptureParcels(City, Library));

    public int DrawingStreetLanes { get; set; } = PerimeterRoad.DefaultLanes;

    internal bool SetPerimeterLanes(PerimeterRoad edge, int lanes)
    {
        if (Mode != EditorMode.City || lanes is < 1 or > 3 || edge.Lanes == lanes) return false;
        var edges = PerimeterRoad.Edges(TrafficDemand.CaptureParcels(City, Library), City.PerimeterRoads);
        int i = edges.IndexOf(edge);
        if (i < 0) return false;
        NoteEdit();
        edges[i] = edge with { Lanes = lanes };
        PerimeterRoad.Store(City.PerimeterRoads, edges);
        CommitEdit();
        Status = $"{PerimeterRoad.Name(lanes)} • {lanes * IntersectionModel.SaturationFlowPerLane:N0} veh/h each way before signals.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    internal bool SetSurfaceLanes(InfrastructureLink link)
    {
        if (Mode!=EditorMode.City || link.Kind!=InfrastructureKind.SurfaceRoad) return false;
        NoteEdit();
        bool changed=City.Infrastructure.SetLanes(link,new(DrawingStreetLanes,DrawingStreetLanes));
        CommitEdit();
        if (changed)
        {
            Status=$"Surface road · {DrawingStreetLanes*IntersectionModel.SaturationFlowPerLane:N0} veh/h each way before signals.";
            Changed?.Invoke(new SessionNotice(false,false,true,true));
        }
        return changed;
    }

    public HighwayLanes DrawingLanes { get; private set; } = HighwayLanes.Standard;

    public void SetDrawingLanes(HighwayLanes lanes)
    {
        if (!lanes.Valid) return;
        DrawingLanes = lanes;
        Status = $"Next highway section • {lanes.Forward} lanes along trace, {lanes.Reverse} returning.";
        Changed?.Invoke(new SessionNotice(false,false,false,false));
    }

    public bool SetHighwayLanes(InfrastructureLink link, HighwayLanes lanes)
    {
        if (Mode != EditorMode.City || !lanes.Valid || link.Kind != InfrastructureKind.Highway) return false;
        NoteEdit();
        bool changed = City.Infrastructure.SetLanes(link, lanes);
        CommitEdit();
        if (changed) HighwayNotice($"Highway updated. {lanes.Forward} / {lanes.Reverse} lanes.");
        return changed;
    }

    private void HighwayNotice(string message)
    {
        Status = message;
        Changed?.Invoke(new SessionNotice(false, false, true, true));
    }

    public bool ToggleHighwayExit(HighwayExit site) =>
        SetHighwayExit(site, City.HighwayExits.Any(e => e.Site == site.Site));

    public bool SetHighwayExit(HighwayExit site, bool remove = false)
    {
        if (Mode != EditorMode.City || !site.Valid) return false;
        if (!remove && site.Reverse.HasValue && City.HighwayJunctions.Any(j =>
            j.X == site.X && j.Y == site.Y && j.Kind == HighwayJunctionKind.Connected && j.Turns == null))
        {
            SetStatus("Choose turn lanes on this saved interchange before separating its boulevard ramps.");
            return false;
        }
        int index = City.HighwayExits.FindIndex(e => e.Site == site.Site);
        if (index < 0 && (remove || !ExitPlan().Available(site)))
        {
            SetStatus("Choose a highway crossing with a block boulevard at least 800 m from other exits.");
            return false;
        }
        NoteEdit();
        if (remove) City.HighwayExits.RemoveAt(index);
        else if (index >= 0) City.HighwayExits[index] = site;
        else City.HighwayExits.Add(site);
        CommitEdit();
        HighwayNotice(remove ? "Highway exit removed." : "Highway ramps saved. Click the exit to edit or remove.");
        return true;
    }

    public bool TryJunction(int x, int y, out HighwayJunctionKind kind)
    {
        foreach (var junction in City.HighwayJunctions)
        {
            if (junction.X != x || junction.Y != y)
                continue;
            kind = junction.Kind;
            return true;
        }

        kind = HighwayJunctionKind.GradeSeparated;
        return false;
    }

    public bool SetHighwayJunction(int x, int y, HighwayJunctionKind kind)
    {
        var arms = HighwayTurn.Arms(City.Infrastructure, x, y);
        return SetHighwayTurns(x, y, kind == HighwayJunctionKind.Connected
            ? (from a in arms from b in arms where HighwayTurn.IsTurn(a,b) select new HighwayTurn(a,b,1)).ToArray()
            : []);
    }

    public bool SetHighwayTurns(int x, int y, HighwayTurn[] turns)
    {
        var arms = HighwayTurn.Arms(City.Infrastructure, x, y);
        if (arms.Length < 3 || turns.Any(t => !t.Valid || !arms.Contains(t.From) || !arms.Contains(t.To))
            || turns.DistinctBy(t => (t.From,t.To)).Count() != turns.Length) return false;
        var kind = turns.Length == 0 ? HighwayJunctionKind.GradeSeparated : HighwayJunctionKind.Connected;
        var current = City.HighwayJunctions.FindIndex(j => j.X == x && j.Y == y);
        if (current >= 0 && City.HighwayJunctions[current] is var old && old.Kind == kind &&
            (old.Turns ?? []).SequenceEqual(turns)) return true;

        NoteEdit();
        var junction = new HighwayJunction(x, y, kind, turns.Length == 0 ? null : turns.ToArray());
        if (current < 0) City.HighwayJunctions.Add(junction);
        else City.HighwayJunctions[current] = junction;
        if (RejectExitConflict()) return false;
        CommitEdit();
        HighwayNotice(turns.Length == 0 ? "Grade-separated highways." : $"Interchange saved with {turns.Length} connectors.");
        return true;
    }

    private bool RejectExitConflict()
    {
        if (!_history.RejectExitConflict(City,Library)) return false;
        SetStatus("This connection would put exits less than 800 m apart. Remove an exit first.");
        return true;
    }

    public void UseInfrastructure(InfrastructureKind kind)
    {
        PlacingInfrastructure = kind;
        if (Tool == PaintTool.Infrastructure)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        SetTool(PaintTool.Infrastructure);
    }

    private string InfrastructurePrompt() =>
        PlacingInfrastructure switch
        {
            InfrastructureKind.SurfaceRoad => "Surface road · Click half-block points. Double-click to finish. Shift-click a road to change lanes.",
            InfrastructureKind.Highway => "Highway • Double-click to finish. Click a junction to configure turns. Shift-click a highway to edit lanes.",
            InfrastructureKind.Dam => "Dam. Click a point on the terrain.",
            InfrastructureKind.Aqueduct => "Aqueduct. Click a dam or a point on the half-block grid. The line can run from one dam to another.",
            InfrastructureKind.Conduit => "Hydro powerplant. Click a block a river runs through. Click a plant to run a conduit. Click a conduit to extend it.",
            _ => $"Trace {CityPlan.Label(PlacingInfrastructure)}. Click a point on the half-block grid.",
        };

    public void CancelTrace()
    {
        if (!HasTraceOrigin && !HasDamOrigin && !HasHydroOrigin && _openTrace.Count == 0 && !HasOpenAqueduct)
            return;
        ClearTrace();
        if (Tool == PaintTool.Infrastructure)
            Status = InfrastructurePrompt();
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public void UndoTraceNode()
    {
        if (_waterTrace.Count > 0)
        {
            var last = _waterTrace[^1];
            _waterTrace.RemoveAt(_waterTrace.Count - 1);
            _waterArmed = true;
            _waterX = last.X0;
            _waterY = last.Y0;
            TraceOriginX = (int)MathF.Round(last.X0);
            TraceOriginY = (int)MathF.Round(last.Y0);
            Status = "Removed the last corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return;
        }

        if (_waterArmed)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return;
        }

        if (_openTrace.Count > 0)
        {
            var last = _openTrace[^1];
            _openTrace.RemoveAt(_openTrace.Count - 1);
            TraceOriginX = last.X0;
            TraceOriginY = last.Y0;
            Status = "Removed the last corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return;
        }

        if (HasHydroOrigin && !HasTraceOrigin && !HasDamOrigin)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return;
        }

        if (!HasTraceOrigin && !HasDamOrigin)
            return;
        ClearTrace();
        Status = InfrastructurePrompt();
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public bool FinishTrace()
    {
        if (Tool != PaintTool.Infrastructure)
            return false;
        if (PlacingInfrastructure == InfrastructureKind.Conduit)
            return FinishConduit();
        if (_openTrace.Count == 0 && _waterTrace.Count == 0)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        NoteEdit();
        foreach (var span in _openTrace)
            City.Infrastructure.TryConnect(span);
        foreach (var stroke in _waterTrace)
            City.Infrastructure.TryConnectWater(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1);
        ClearTrace();
        if (PlacingInfrastructure == InfrastructureKind.Highway && RejectExitConflict()) return false;
        CommitEdit();
        Status = $"Finished the {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    public bool TryHydroFootprint(float x, float y, out int originX, out int originY)
    {
        var step = SimConstants.InfrastructureCells;
        originX = (int)MathF.Floor(x / step) * step;
        originY = (int)MathF.Floor(y / step) * step;
        if (originX < 0 || originY < 0 || originX + step > City.Width || originY + step > City.Height)
            return false;
        foreach (var plant in City.HydroPlants)
        {
            if (plant.X == originX && plant.Y == originY)
                return false;
        }

        return BlockHasRiver(originX, originY);
    }

    private bool BlockHasRiver(int originX, int originY)
    {
        if (City.Width != SimConstants.DefaultCitySize || City.Height != SimConstants.DefaultCitySize)
            return true;
        return RiverCourse.CrossesBlock(
            originX / SimConstants.BlockCells,
            originY / SimConstants.BlockCells,
            SimConstants.MapBlocks);
    }

    public bool TryHydroAt(float x, float y, out HydroPlant plant)
    {
        foreach (var candidate in City.HydroPlants)
        {
            if (!candidate.Contains(x, y))
                continue;
            plant = candidate;
            return true;
        }

        plant = default;
        return false;
    }

    public bool TryHydroClick(float x, float y, float conduitReach = 0f)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Conduit)
            return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height)
            return false;

        if (HasHydroOrigin)
        {
            if (!SnapBlockCorner((int)MathF.Round(x), (int)MathF.Round(y), out var cornerX, out var cornerY))
                return false;
            var added = TraceOriginX == null
                ? TryFirstConduitSpan(cornerX, cornerY)
                : TryTraceInfrastructure(cornerX, cornerY);
            if (added)
                TryCommitConduit();
            return added;
        }

        if (TryHydroAt(x, y, out var plant))
        {
            HydroOriginX = plant.X;
            HydroOriginY = plant.Y;
            Status = "Conduit. Click the next point. Double-click to finish.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        if (TryExtendConduit(x, y, conduitReach))
            return true;

        if (!TryHydroFootprint(x, y, out var originX, out var originY))
        {
            var step = SimConstants.InfrastructureCells;
            var cellX = (int)MathF.Floor(x / step) * step;
            var cellY = (int)MathF.Floor(y / step) * step;
            var onMap = cellX >= 0 && cellY >= 0 && cellX + step <= City.Width && cellY + step <= City.Height;
            Status = onMap && !City.HydroPlants.Exists(plant => plant.X == cellX && plant.Y == cellY)
                ? "A hydro plant has to sit on a block a river runs through."
                : "That powerplant does not fit on the map.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        NoteEdit();
        City.HydroPlants.Add(new HydroPlant(originX, originY, 0f));
        CommitEdit();
        Status = "Placed a hydro powerplant. Click it to run a conduit to a dam.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    public bool TryPreviewConduit(int x, int y, out InfrastructureSpan span)
    {
        span = default;
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Conduit)
            return false;
        if (HasTraceOrigin)
            return TryPreviewTrace(x, y, out span);
        if (HydroOriginX is not int plantX || HydroOriginY is not int plantY)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        return HydroRoute.TryFirstSpan(plantX, plantY, cornerX, cornerY, out span);
    }

    public void SetHydroPower(int x, int y, float megawatts)
    {
        var index = -1;
        for (var i = 0; i < City.HydroPlants.Count; i++)
        {
            if (City.HydroPlants[i].X != x || City.HydroPlants[i].Y != y)
                continue;
            index = i;
            break;
        }

        if (index < 0)
            return;
        var watts = Math.Clamp(megawatts, 0f, 5000f) * 1_000_000f;
        if (MathF.Abs(City.HydroPlants[index].PowerWatts - watts) < 1f)
            return;
        NoteEdit();
        City.HydroPlants[index] = City.HydroPlants[index] with { PowerWatts = watts };
        CommitEdit();
        Status = $"Hydro powerplant set to {MathF.Round(watts / 1_000_000f):0} MW.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
    }

    public HydroReport HydroReport(HydroPlant plant)
    {
        float? difference = null;
        string? note = null;
        var dams = ConnectedDams(plant);
        if (dams.Count != 1)
            note = dams.Count == 0 ? "Connect it to one dam" : "More than one dam";
        else if (DamFeedsAnother(plant, dams[0]))
            note = "Dam already used";
        else if (City.HalfBlockAltitudes is { } grid
            && HydroPower.TryDifference(grid, plant.CenterX, plant.CenterY, dams[0].Stroke, dams[0].Height, out var head))
            difference = head;
        float? flow = difference is float held && held > 0f
            ? HydroPower.Flow(plant.PowerWatts, held)
            : null;
        return new HydroReport(plant.PowerWatts / 1_000_000f, difference, flow, note);
    }

    private bool TryFirstConduitSpan(int cornerX, int cornerY)
    {
        if (HydroOriginX is not int plantX || HydroOriginY is not int plantY)
            return false;
        if (!HydroRoute.TryFirstSpan(plantX, plantY, cornerX, cornerY, out var span))
        {
            Status = "Click a point away from the plant.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        _openTrace.Add(span);
        TraceOriginX = span.X1;
        TraceOriginY = span.Y1;
        Status = "Conduit. Click the next point, or double-click to finish.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
        return true;
    }

    private bool FinishConduit()
    {
        if (_openTrace.Count == 0 || HydroOriginX is not int plantX || HydroOriginY is not int plantY)
            return false;
        var metDam = HydroRoute.TryClip(_openTrace, City.Infrastructure.Strokes(InfrastructureKind.Dam), out var points);
        if (!metDam)
            points = TracePoints(_openTrace);
        return StoreConduit(plantX, plantY, points, metDam);
    }

    private bool TryCommitConduit()
    {
        if (HydroOriginX is not int plantX || HydroOriginY is not int plantY)
            return false;
        if (!HydroRoute.TryClip(_openTrace, City.Infrastructure.Strokes(InfrastructureKind.Dam), out var points))
            return false;
        return StoreConduit(plantX, plantY, points, true);
    }

    private bool TryExtendConduit(float x, float y, float reach)
    {
        HydroVertex[]? hit = null;
        var best = reach;
        foreach (var chain in HydroCut.Chains(City.HydroConduits))
        {
            for (var index = 1; index < chain.Length; index++)
            {
                var distance = DistanceToSegment(x, y, chain[index - 1].X, chain[index - 1].Y, chain[index].X, chain[index].Y);
                if (distance > best)
                    continue;
                best = distance;
                hit = chain;
            }
        }

        if (hit == null || hit.Length < 2)
            return false;
        var head = hit[0];
        var tail = hit[^1];
        var fromTail = DistanceSquared(tail.X, tail.Y, x, y) <= DistanceSquared(head.X, head.Y, x, y);
        var end = fromTail ? tail : head;
        if (!SnapBlockCorner((int)MathF.Round(end.X), (int)MathF.Round(end.Y), out var originX, out var originY))
            return false;

        _conduitPrefix = new List<(float X, float Y)>(hit.Length);
        if (fromTail)
        {
            foreach (var vertex in hit)
                _conduitPrefix.Add((vertex.X, vertex.Y));
        }
        else
        {
            for (var index = hit.Length - 1; index >= 0; index--)
                _conduitPrefix.Add((hit[index].X, hit[index].Y));
        }
        _conduitChain = hit[0].Chain;
        HydroOriginX = hit[0].PlantX;
        HydroOriginY = hit[0].PlantY;
        TraceOriginX = originX;
        TraceOriginY = originY;
        Status = "Conduit. Click the next point. Double-click to finish.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    private bool StoreConduit(int plantX, int plantY, List<(float X, float Y)> points, bool metDam)
    {
        var stored = new List<(float X, float Y)>();
        if (_conduitPrefix != null)
            stored.AddRange(_conduitPrefix);
        foreach (var point in points)
        {
            if (stored.Count > 0 && NearPoint(stored[^1].X, point.X) && NearPoint(stored[^1].Y, point.Y))
                continue;
            stored.Add(point);
        }

        if (stored.Count < 2)
            return false;
        var extending = _conduitPrefix != null;
        var chain = extending ? _conduitChain : 0;
        NoteEdit();
        City.HydroConduits.RemoveAll(vertex =>
            vertex.PlantX == plantX && vertex.PlantY == plantY && (!extending || vertex.Chain == chain));
        foreach (var point in stored)
            City.HydroConduits.Add(new HydroVertex(plantX, plantY, point.X, point.Y, chain));
        ClearTrace();
        CommitEdit();
        Status = metDam ? "Connected the conduit to the dam." : "Laid the conduit.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    private static List<(float X, float Y)> TracePoints(List<InfrastructureSpan> spans)
    {
        var points = new List<(float X, float Y)> { (spans[0].X0, spans[0].Y0) };
        foreach (var span in spans)
            points.Add((span.X1, span.Y1));
        return points;
    }

    private readonly record struct DamLink(int From, int To, InfrastructureStroke Stroke, float? Height);

    private List<DamLink> ConnectedDams(HydroPlant plant)
    {
        var hits = new List<DamLink>();
        foreach (var chain in HydroCut.Chains(City.HydroConduits))
        {
            if (chain.Length == 0 || chain[0].PlantX != plant.X || chain[0].PlantY != plant.Y)
                continue;
            var outlet = chain[^1];
            if (StartsAtPlant(plant, chain[^1].X, chain[^1].Y))
                outlet = chain[0];
            else if (!StartsAtPlant(plant, chain[0].X, chain[0].Y))
                continue;
            var end = outlet;
            foreach (var edge in City.Infrastructure.Edges)
            {
                if (edge.Kind != InfrastructureKind.Dam || !TryDamStroke(edge, out var dam))
                    continue;
                if (DistanceToSegment(end.X, end.Y, dam.X0, dam.Y0, dam.X1, dam.Y1) > 1.5f)
                    continue;
                var from = Math.Min(edge.From, edge.To);
                var to = Math.Max(edge.From, edge.To);
                if (hits.Exists(hit => hit.From == from && hit.To == to))
                    continue;
                hits.Add(new DamLink(from, to, dam, edge.HeightMeters));
            }
        }

        return hits;
    }

    private bool DamFeedsAnother(HydroPlant plant, DamLink dam)
    {
        foreach (var other in City.HydroPlants)
        {
            if (other.X == plant.X && other.Y == plant.Y)
                continue;
            if (ConnectedDams(other).Exists(hit => hit.From == dam.From && hit.To == dam.To))
                return true;
        }

        return false;
    }

    private static bool StartsAtPlant(HydroPlant plant, float x, float y)
    {
        var farX = plant.X + plant.Size;
        var farY = plant.Y + plant.Size;
        var alongTop = y >= plant.Y - 1.5f && y <= farY + 1.5f && (MathF.Abs(x - plant.X) <= 1.5f || MathF.Abs(x - farX) <= 1.5f);
        var alongSide = x >= plant.X - 1.5f && x <= farX + 1.5f && (MathF.Abs(y - plant.Y) <= 1.5f || MathF.Abs(y - farY) <= 1.5f);
        return alongTop || alongSide;
    }

    private bool TryDamStroke(InfrastructureEdge edge, out InfrastructureStroke stroke)
    {
        stroke = default;
        InfrastructureNode? from = null;
        InfrastructureNode? to = null;
        foreach (var node in City.Infrastructure.Nodes)
        {
            if (node.Id == edge.From)
                from = node;
            if (node.Id == edge.To)
                to = node;
        }

        if (from is not InfrastructureNode start || to is not InfrastructureNode end)
            return false;
        stroke = new InfrastructureStroke(InfrastructureKind.Dam, start.PlaceX, start.PlaceY, end.PlaceX, end.PlaceY);
        return true;
    }

    public bool TryPreviewDam(float aimX, float aimY, out float endX, out float endY)
    {
        endX = 0;
        endY = 0;
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Dam)
            return false;
        if (DamOriginX is not float originX || DamOriginY is not float originY)
            return false;
        var grid = City.HalfBlockAltitudes;
        if (grid == null || !DamSite.TryFind(grid, originX, originY, aimX, aimY, out endX, out endY))
            return false;
        return endX >= 0 && endY >= 0 && endX <= City.Width && endY <= City.Height;
    }

    public void SetDamName(int from, int to, string? name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (trimmed != null && trimmed.Length > 80)
            trimmed = trimmed[..80];
        NoteEdit();
        if (!City.Infrastructure.RenameDam(from, to, trimmed))
        {
            CommitEdit();
            return;
        }

        CommitEdit();
        Status = trimmed == null ? "Cleared the dam name." : $"Named the dam {trimmed}.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
    }

    public void ApplyDamCapacity(int from, int to, float volumeCubicMeters, string[] lines)
    {
        var text = $"Volume {FormatVolume(volumeCubicMeters)}";
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].StartsWith("Volume ", StringComparison.Ordinal))
                lines[index] = text;
        }

        if (City.Infrastructure.DamVolumeMatches(from, to, volumeCubicMeters))
            return;

        NoteEdit();
        if (!City.Infrastructure.ReviseDamVolume(from, to, volumeCubicMeters))
        {
            CommitEdit();
            return;
        }

        CommitEdit();
        Changed?.Invoke(new SessionNotice(false, false, true, true));
    }

    public bool TryInspect(float cellX, float cellY, float reachCells, out string title, out string[] lines, out int damFrom, out int damTo, out string? damName)
    {
        title = "";
        lines = [];
        damFrom = -1;
        damTo = -1;
        damName = null;
        var best = float.MaxValue;
        var found = false;
        var stroke = default(InfrastructureStroke);
        (int X, int Y)? conduit = null;
        foreach (InfrastructureKind kind in Enum.GetValues<InfrastructureKind>())
        {
            foreach (var candidate in City.Infrastructure.Strokes(kind))
                Consider(candidate);
        }

        HydroVertex[]? hitChain = null;
        foreach (var chain in HydroCut.Chains(City.HydroConduits))
        {
            for (var index = 1; index < chain.Length; index++)
            {
                var distance = DistanceToSegment(cellX, cellY, chain[index - 1].X, chain[index - 1].Y, chain[index].X, chain[index].Y);
                if (distance >= best)
                    continue;
                best = distance;
                found = true;
                conduit = (chain[0].PlantX, chain[0].PlantY);
                hitChain = chain;
            }
        }

        if (!found || best > reachCells)
            return false;

        if (conduit != null)
        {
            title = "Conduit";
            var length = 0f;
            if (hitChain != null)
            {
                for (var index = 1; index < hitChain.Length; index++)
                    length += MathF.Sqrt(MathF.Pow(hitChain[index].X - hitChain[index - 1].X, 2) + MathF.Pow(hitChain[index].Y - hitChain[index - 1].Y, 2));
            }

            lines = [$"Length {FormatLength(length * SimConstants.CellSizeMeters)}"];
            return true;
        }

        return TryInspectStroke(stroke, out title, out lines, out damFrom, out damTo, out damName);

        void Consider(InfrastructureStroke candidate)
        {
            var distance = DistanceToSegment(cellX, cellY, candidate.X0, candidate.Y0, candidate.X1, candidate.Y1);
            if (distance >= best)
                return;
            best = distance;
            stroke = candidate;
            found = true;
            conduit = null;
        }
    }

    public bool TryInspectStroke(InfrastructureStroke stroke, out string title, out string[] lines, out int damFrom, out int damTo, out string? damName)
    {
        title = CityPlan.Label(stroke.Kind);
        damFrom = -1;
        damTo = -1;
        damName = null;
        var meters = MathF.Sqrt(MathF.Pow(stroke.X1 - stroke.X0, 2) + MathF.Pow(stroke.Y1 - stroke.Y0, 2)) * SimConstants.CellSizeMeters;
        if (stroke.Kind == InfrastructureKind.SurfaceRoad && TryEdge(stroke, out var street))
        {
            int lanes=(street.Lanes ?? SurfaceRoad.Default).Forward;
            lines=[$"{FormatLength(meters)}  ·  {City.Traffic.BoulevardSpeedKmh} km/h",
                $"{lanes} lanes each way  ·  {lanes*IntersectionModel.SaturationFlowPerLane:N0} veh/h before signals"];
            return true;
        }
        if (stroke.Kind == InfrastructureKind.Highway && TryEdge(stroke, out var highway))
        {
            var profile = highway.Lanes ?? HighwayLanes.Standard;
            int arm = HighwayTurn.Arm(stroke.X1-stroke.X0,stroke.Y1-stroke.Y0);
            string Capacity(int heading,int n) =>
                $"{HighwayTurn.Arrow(heading)}  {n} lanes  ·  {n*IntersectionModel.SaturationFlowPerLane:N0} veh/h";
            lines = [$"{FormatLength(meters)}  ·  {HighwayPlan.SpeedKmh} km/h",
                Capacity(arm,profile.Forward),Capacity(HighwayTurn.Opposite(arm),profile.Reverse)];
            return true;
        }

        if (stroke.Kind == InfrastructureKind.Dam && TryEdge(stroke, out var named))
        {
            damFrom = named.From;
            damTo = named.To;
            damName = named.Name;
            if (!string.IsNullOrWhiteSpace(named.Name))
                title = named.Name;
        }

        if (stroke.Kind != InfrastructureKind.Dam || !TryEdge(stroke, out var edge))
        {
            lines = [$"Length {FormatLength(meters)}"];
            return true;
        }

        var height = edge.HeightMeters;
        var volume = edge.VolumeCubicMeters;
        if ((height == null || volume == null) && City.HalfBlockAltitudes is { } altitudes)
        {
            NoteEdit();
            var measured = Reservoir.Facts(altitudes, stroke);
            height = measured.HeightMeters;
            volume = measured.VolumeCubicMeters;
            var stored = City.Infrastructure.RememberDam(edge.From, edge.To, height.Value, volume.Value);
            CommitEdit();
            if (stored)
                Changed?.Invoke(new SessionNotice(false, false, true, true));
        }

        var lengthLine = $"Length {FormatLength(meters)}";
        var heightLine = height is float held ? $"Maximum height {FormatLength(held)}" : "Maximum height —";
        var volumeLine = volume is float retained ? $"Volume {FormatVolume(retained)}" : "Volume —";
        if (!MapShowsRivers)
        {
            lines = [lengthLine, heightLine, volumeLine];
            return true;
        }

        var flowLine = TryDamRiverFlow(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, out var litersPerSecond, out var rivers)
            ? FormatRiverFlow(rivers, litersPerSecond)
            : "River flow —";
        lines = [lengthLine, heightLine, volumeLine, flowLine];
        return true;
    }

    /// <summary>The regional map is the city that carries the river graph.</summary>
    public bool MapShowsRivers =>
        City.Width == SimConstants.DefaultCitySize && City.Height == SimConstants.DefaultCitySize;

    /// <summary>Mean annual flow of the rivers the dam line crosses. Coordinates are cells.</summary>
    public bool TryDamRiverFlow(float x0, float y0, float x1, float y1, out float litersPerSecond, out int rivers)
    {
        litersPerSecond = 0f;
        rivers = 0;
        if (City.Width < 1 || City.Height < 1)
            return false;
        return RiverCourse.TryFlowAcross(x0 / City.Width, y0 / City.Height, x1 / City.Width, y1 / City.Height, out litersPerSecond, out rivers);
    }

    /// <summary>Text for the proposed-dam note and the dam info. Empty when this city has no river map.</summary>
    public string DamRiverNote(float x0, float y0, float x1, float y1)
    {
        if (!MapShowsRivers)
            return "";
        return TryDamRiverFlow(x0, y0, x1, y1, out var litersPerSecond, out var rivers)
            ? FormatRiverFlow(rivers, litersPerSecond)
            : "crosses no river";
    }

    public static string FormatRiverFlow(int rivers, float litersPerSecond)
    {
        var cubic = litersPerSecond / 1000f;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var amount = cubic >= 100f
            ? string.Create(culture, $"{cubic:0,0} m³/s")
            : string.Create(culture, $"{cubic:0.0} m³/s");
        return rivers == 1
            ? $"River flow {amount}"
            : string.Create(culture, $"{rivers} rivers, {amount}");
    }

    public bool TryDamStroke(int from, int to, out InfrastructureStroke stroke)
    {
        stroke = default;
        InfrastructureNode? start = null;
        InfrastructureNode? end = null;
        foreach (var node in City.Infrastructure.Nodes)
        {
            if (node.Id == from)
                start = node;
            if (node.Id == to)
                end = node;
        }

        if (start is not InfrastructureNode fromNode || end is not InfrastructureNode toNode)
            return false;
        stroke = new InfrastructureStroke(InfrastructureKind.Dam, fromNode.PlaceX, fromNode.PlaceY, toNode.PlaceX, toNode.PlaceY);
        return true;
    }

    private bool TryEdge(InfrastructureStroke stroke, out InfrastructureEdge edge)
    {
        foreach (var candidate in City.Infrastructure.Edges)
        {
            if (candidate.Kind != stroke.Kind)
                continue;
            InfrastructureNode? from = null;
            InfrastructureNode? to = null;
            foreach (var node in City.Infrastructure.Nodes)
            {
                if (node.Id == candidate.From)
                    from = node;
                if (node.Id == candidate.To)
                    to = node;
            }

            if (from is not InfrastructureNode start || to is not InfrastructureNode end)
                continue;
            var forward = NearPoint(start.PlaceX, stroke.X0) && NearPoint(start.PlaceY, stroke.Y0) && NearPoint(end.PlaceX, stroke.X1) && NearPoint(end.PlaceY, stroke.Y1);
            var backward = NearPoint(start.PlaceX, stroke.X1) && NearPoint(start.PlaceY, stroke.Y1) && NearPoint(end.PlaceX, stroke.X0) && NearPoint(end.PlaceY, stroke.Y0);
            if (!forward && !backward)
                continue;
            edge = forward ? candidate : candidate with { Lanes = candidate.Lanes?.Reversed() };
            return true;
        }

        edge = default;
        return false;
    }

    private static bool NearPoint(float a, float b) => MathF.Abs(a - b) <= 0.001f;

    private static float DistanceSquared(float x0, float y0, float x1, float y1)
    {
        var dx = x0 - x1;
        var dy = y0 - y1;
        return dx * dx + dy * dy;
    }

    private static float DistanceToSegment(float x, float y, float x0, float y0, float x1, float y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = dx * dx + dy * dy;
        var t = length <= 1e-6f ? 0f : Math.Clamp(((x - x0) * dx + (y - y0) * dy) / length, 0f, 1f);
        var px = x0 + dx * t - x;
        var py = y0 + dy * t - y;
        return MathF.Sqrt(px * px + py * py);
    }

    private static string FormatLength(float meters)
    {
        var whole = (int)MathF.Round(MathF.Abs(meters));
        return whole >= 1000
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{whole / 1000f:0.0} km")
            : $"{whole} m";
    }

    private static string FormatVolume(float cubicMeters)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (cubicMeters >= 1_000_000_000f)
            return string.Create(culture, $"{cubicMeters / 1_000_000_000f:0.00} km³");
        if (cubicMeters >= 1_000_000f)
            return string.Create(culture, $"{cubicMeters / 1_000_000f:0.00} million m³");
        if (cubicMeters >= 1000f)
            return string.Create(culture, $"{cubicMeters:0,0} m³");
        return string.Create(culture, $"{MathF.Round(cubicMeters):0} m³");
    }

    public bool TryPlaceDam(float x, float y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Dam)
            return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height)
            return false;

        var grid = City.HalfBlockAltitudes;
        if (DamOriginX is not float originX || DamOriginY is not float originY)
        {
            if (grid == null || !grid.TrySample(x, y, out var meters))
            {
                Status = "No terrain altitude here.";
                Changed?.Invoke(new SessionNotice(false, false, false, false));
                return false;
            }

            if (meters <= 0f)
            {
                Status = "That point is underwater.";
                Changed?.Invoke(new SessionNotice(false, false, false, false));
                return false;
            }

            DamOriginX = x;
            DamOriginY = y;
            Status = "Aim toward the other side. The far end is the nearest return to this altitude, within 4 km.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        if (!TryPreviewDam(x, y, out var endX, out var endY))
        {
            Status = "No point at the same altitude within 4 km.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        NoteEdit();
        var facts = grid == null
            ? new DamFacts(0f, 0f)
            : Reservoir.Facts(grid, new InfrastructureStroke(InfrastructureKind.Dam, originX, originY, endX, endY));
        if (!City.Infrastructure.TryConnectPrecise(InfrastructureKind.Dam, originX, originY, endX, endY, facts.HeightMeters, facts.VolumeCubicMeters))
        {
            CommitEdit();
            Status = "That dam is already there.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        ClearTrace();
        CommitEdit();
        Status = "Placed a dam.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    private HighwayLanes? TraceLanes => PlacingInfrastructure switch
    {
        InfrastructureKind.SurfaceRoad => new(DrawingStreetLanes,DrawingStreetLanes),
        InfrastructureKind.Highway => DrawingLanes.Override,
        _ => null
    };

    public bool TryPreviewTrace(int x, int y, out InfrastructureSpan span)
    {
        span = default;
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure == InfrastructureKind.Dam)
            return false;
        if (TraceOriginX is not int originX || TraceOriginY is not int originY)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        var (endX, endY) = ProjectBlocks(originX, originY, cornerX, cornerY);
        if (endX == originX && endY == originY)
            return false;
        span = new InfrastructureSpan(PlacingInfrastructure, originX, originY, endX, endY,
            TraceLanes);
        return true;
    }

    public bool TryTraceInfrastructure(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.Infrastructure || PlacingInfrastructure == InfrastructureKind.Dam)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (TraceOriginX == null)
        {
            TraceOriginX = cornerX;
            TraceOriginY = cornerY;
            Status = $"Click the next point for the {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        var originX = TraceOriginX ?? cornerX;
        var originY = TraceOriginY ?? cornerY;
        var (endX, endY) = ProjectBlocks(originX, originY, cornerX, cornerY);
        if (endX == originX && endY == originY)
        {
            Status = "Click a different point.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        var span = new InfrastructureSpan(PlacingInfrastructure, originX, originY, endX, endY,
            TraceLanes);
        if (PlacingInfrastructure==InfrastructureKind.SurfaceRoad)
        {
            var road=new InfrastructureLink(span.Kind,originX,originY,endX,endY);
            var error=SurfaceRoad.Check(road,City,Library);
            if (error!=null) { SetStatus(error); return false; }
            if (City.Infrastructure.Links().Any(r=>SurfaceRoad.Overlaps(road,r)) ||
                _openTrace.Any(t=>SurfaceRoad.Overlaps(road,new(t.Kind,t.X0,t.Y0,t.X1,t.Y1))))
            {
                SetStatus("A road already covers part of that stretch.");
                return false;
            }
        }
        if (City.Infrastructure.HasStretch(span) || _openTrace.Any(existing => existing.SameStretch(span)))
        {
            Status = "That stretch is already there.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        _openTrace.Add(span);
        TraceOriginX = endX;
        TraceOriginY = endY;
        Status = $"Traced {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}. Double-click to finish.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
        return true;
    }

    /// <summary>
    /// Adds an aqueduct corner. <paramref name="onDam"/> is a point already on a dam, and it can start or end the line.
    /// Ending on a dam commits the line.
    /// </summary>
    public bool TryTraceAqueduct(float x, float y, bool onDam)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Aqueduct)
            return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height)
            return false;

        float pointX;
        float pointY;
        if (onDam)
        {
            pointX = x;
            pointY = y;
        }
        else if (!SnapBlockCorner((int)MathF.Round(x), (int)MathF.Round(y), out var cornerX, out var cornerY))
        {
            return false;
        }
        else
        {
            pointX = cornerX;
            pointY = cornerY;
        }

        if (!_waterArmed && !HasTraceOrigin)
        {
            _waterArmed = true;
            _waterX = pointX;
            _waterY = pointY;
            TraceOriginX = (int)MathF.Round(pointX);
            TraceOriginY = (int)MathF.Round(pointY);
            Status = onDam
                ? "Aqueduct from the dam. Click the next point, or another dam."
                : "Click the next point for the aqueduct. Click a dam to end there.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        var endX = pointX;
        var endY = pointY;
        var tipOnGrid = WholePoint(_waterX) && WholePoint(_waterY);
        var endOnGrid = !onDam;
        if (tipOnGrid && endOnGrid)
        {
            var projected = ProjectBlocks((int)MathF.Round(_waterX), (int)MathF.Round(_waterY), (int)endX, (int)endY);
            endX = projected.X;
            endY = projected.Y;
        }

        if (NearPoint(_waterX, endX) && NearPoint(_waterY, endY))
        {
            Status = "Click a different point.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        var stroke = new InfrastructureStroke(InfrastructureKind.Aqueduct, _waterX, _waterY, endX, endY);
        if (_waterTrace.Exists(existing => SameWater(existing, stroke))
            || City.Infrastructure.Strokes(InfrastructureKind.Aqueduct).Any(existing => SameWater(existing, stroke)))
        {
            Status = "That stretch is already there.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        _waterTrace.Add(stroke);
        _waterX = endX;
        _waterY = endY;
        TraceOriginX = (int)MathF.Round(endX);
        TraceOriginY = (int)MathF.Round(endY);
        if (onDam)
            return FinishTrace();

        Status = "Traced aqueduct. Double-click to finish, or click a dam.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
        return true;
    }

    public bool TryPreviewAqueduct(float x, float y, bool onDam, out InfrastructureStroke stroke)
    {
        stroke = default;
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Aqueduct || !_waterArmed)
            return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height)
            return false;

        float endX;
        float endY;
        if (onDam)
        {
            endX = x;
            endY = y;
        }
        else if (!SnapBlockCorner((int)MathF.Round(x), (int)MathF.Round(y), out var cornerX, out var cornerY))
        {
            return false;
        }
        else if (WholePoint(_waterX) && WholePoint(_waterY))
        {
            var projected = ProjectBlocks((int)MathF.Round(_waterX), (int)MathF.Round(_waterY), cornerX, cornerY);
            endX = projected.X;
            endY = projected.Y;
        }
        else
        {
            endX = cornerX;
            endY = cornerY;
        }

        if (NearPoint(_waterX, endX) && NearPoint(_waterY, endY))
            return false;
        stroke = new InfrastructureStroke(InfrastructureKind.Aqueduct, _waterX, _waterY, endX, endY);
        return true;
    }

    private static bool WholePoint(float value) => MathF.Abs(value - MathF.Round(value)) <= 0.001f;

    private static bool SameWater(InfrastructureStroke left, InfrastructureStroke right) =>
        NearPoint(left.X0, right.X0) && NearPoint(left.Y0, right.Y0) && NearPoint(left.X1, right.X1) && NearPoint(left.Y1, right.Y1)
        || NearPoint(left.X0, right.X1) && NearPoint(left.Y0, right.Y1) && NearPoint(left.X1, right.X0) && NearPoint(left.Y1, right.Y0);

    public bool TryPlaceZone(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.ZonePlace || PlacingZoneId == null)
            return false;
        if (!ZoneFits(x, y, out var error))
        {
            SetStatus(error ?? "Can't place that zone there.");
            return false;
        }

        NoteEdit();
        City.Zones.Add(new CityZone(PlacingZoneId, x, y, PlacingZoneWide, PlacingZoneHigh, PlacingZoneUse));
        CommitEdit();
        Status = $"Placed {PlacingZoneName}.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    public bool ZoneFits(int x, int y, out string? error)
    {
        error = null;
        if (PlacingZoneWide < 1 || PlacingZoneHigh < 1)
        {
            error = "Choose a zone on the right.";
            return false;
        }

        if (x < 0 || y < 0 || x + PlacingZoneWide > City.Width || y + PlacingZoneHigh > City.Height)
        {
            error = "That zone does not fit on the map.";
            return false;
        }

        foreach (var zone in City.Zones)
        {
            if (zone.Overlaps(x, y, PlacingZoneWide, PlacingZoneHigh))
            {
                error = "That overlaps another zone.";
                return false;
            }
        }

        return true;
    }

    public bool TryRemoveCityZone(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.ZonePlace)
            return false;
        var index = -1;
        for (var i = City.Zones.Count - 1; i >= 0; i--)
        {
            if (City.Zones[i].Contains(x, y))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return false;
        NoteEdit();
        City.Zones.RemoveAt(index);
        CommitEdit();
        Status = "Removed a zone.";
        Changed?.Invoke(new SessionNotice(false, false, true, true));
        return true;
    }

    private void ClearTrace()
    {
        TraceOriginX = null;
        TraceOriginY = null;
        DamOriginX = null;
        DamOriginY = null;
        HydroOriginX = null;
        HydroOriginY = null;
        _conduitPrefix = null;
        _openTrace.Clear();
        _waterTrace.Clear();
        _waterArmed = false;
    }

    private void ClearArea()
    {
        AreaOriginX = null;
        AreaOriginY = null;
    }

    private bool SnapBlockCorner(int x, int y, out int cornerX, out int cornerY)
    {
        cornerX = 0;
        cornerY = 0;
        if (City.Width < SimConstants.InfrastructureCells || City.Height < SimConstants.InfrastructureCells)
            return false;
        var step = SimConstants.InfrastructureCells;
        var blockX = Math.Clamp((int)Math.Round(x / (double)step), 0, City.Width / step);
        var blockY = Math.Clamp((int)Math.Round(y / (double)step), 0, City.Height / step);
        cornerX = blockX * step;
        cornerY = blockY * step;
        return true;
    }

    private static (int X, int Y) ProjectBlocks(int originX, int originY, int targetX, int targetY)
    {
        var step = SimConstants.InfrastructureCells;
        var projected = RoadStroke.Project(originX / step, originY / step, targetX / step, targetY / step);
        return (projected.X * step, projected.Y * step);
    }

    /// <summary>Selects a saved zone and switches to filling regions on the block with it.</summary>
    public void UseBlockZone(SavedZone zone)
    {
        Library.ZoneDesigns[zone.Id] = zone.Design;
        PlacingBlockZoneId = zone.Id;
        PlacingBlockZoneName = zone.Name;
        PlacingBlockPeoplePerSquareMeter = zone.Design.PeoplePerSquareMeter;
        PlacingBlockJobsPerSquareMeter = zone.Design.JobsPerSquareMeter;
        BuildingUse = zone.Design.Use;
        BuildingFloors = (byte)Math.Clamp(zone.Design.MaxFloors, 1, SimConstants.MaxBuildingFloors);
        if (Tool == PaintTool.Building)
        {
            Status = $"Place {zone.Name}. Click inside the area a road can zone.";
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        SetTool(PaintTool.Building);
    }

    /// <summary>Rewrites placed zones from the saved designs, then recounts block population.</summary>
    public void RefreshZonePopulation(IReadOnlyList<SavedZone> zones)
    {
        if (!ZonePopulation.Apply(Library, zones))
            return;
        TemplateMath.RecomputeAll(Library);
        Changed?.Invoke(new SessionNotice(false, false, true, false));
    }

    /// <summary>Selects a saved road design and switches to the road tool.</summary>
    public void UseRoad(SavedRoad road)
    {
        Library.RoadDesigns[road.Id]=road;
        PlacingRoadId = road.Id;
        PlacingRoadName = road.Name;
        PlacingThickness = road.Lanes.Sum(lane => lane.WidthMeters);
        if (Tool == PaintTool.Road)
        {
            CancelRoad();
            Status = $"Place {road.Name}. Click a road to start.";
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        SetTool(PaintTool.Road);
    }

    public void UseMeasure()
    {
        var already = Tool == PaintTool.Measure;
        SetTool(PaintTool.Measure);
        if (!already)
            return;
        Status = MeasurePrompt();
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public void CancelMeasure()
    {
        ClearMeasure();
        if (Tool == PaintTool.Measure)
            Status = MeasurePrompt();
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public bool TryPreviewMeasure(int mouseX, int mouseY, out MeasureSegment segment)
    {
        segment = default;
        if (Tool != PaintTool.Measure || MeasureOriginX is not int originX || MeasureOriginY is not int originY)
            return false;
        if (!TryMeasurePoint(mouseX, mouseY, out var endX, out var endY))
            return false;
        if (Mode != EditorMode.City)
            (endX, endY) = RoadStroke.Project(originX, originY, endX, endY);
        if (!OnMeasureCorner(endX, endY) || (endX == originX && endY == originY))
            return false;
        segment = new MeasureSegment(originX, originY, endX, endY);
        return true;
    }

    public bool TryMeasureClick(int x, int y)
    {
        if (Tool != PaintTool.Measure || !TryMeasurePoint(x, y, out var pointX, out var pointY))
            return false;

        if (MeasureOriginX == null)
        {
            MeasureOriginX = pointX;
            MeasureOriginY = pointY;
            MeasureLine = null;
            Status = Mode == EditorMode.City ? "Click the other point." : "Click the other corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        var originX = MeasureOriginX ?? pointX;
        var originY = MeasureOriginY ?? pointY;
        var endX = pointX;
        var endY = pointY;
        if (Mode != EditorMode.City)
            (endX, endY) = RoadStroke.Project(originX, originY, pointX, pointY);
        MeasureOriginX = null;
        MeasureOriginY = null;
        if (!OnMeasureCorner(endX, endY) || (endX == originX && endY == originY))
        {
            Status = "Click a different corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return false;
        }

        MeasureLine = new MeasureSegment(originX, originY, endX, endY);
        Status = MeasureLine.Value.Label;
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    private void ClearMeasure()
    {
        MeasureOriginX = null;
        MeasureOriginY = null;
        MeasureLine = null;
    }

    private string MeasurePrompt() =>
        Mode == EditorMode.City
            ? "Measure. Click a point on the half-block grid."
            : "Measure. Click a cell corner.";

    private bool TryMeasurePoint(int x, int y, out int pointX, out int pointY)
    {
        if (Mode == EditorMode.City)
            return SnapBlockCorner(x, y, out pointX, out pointY);
        pointX = x;
        pointY = y;
        return OnMeasureCorner(x, y);
    }

    private bool OnMeasureCorner(int x, int y)
    {
        if (Mode == EditorMode.City)
            return x >= 0 && y >= 0 && x <= City.Width && y <= City.Height;
        return Editing != null && RoadGeometry.OnVertex(x, y, Editing.Width, Editing.Height);
    }

    public void UseStamp(string id)
    {
        var block = Library.Find(id);
        if (block == null)
        {
            SetStatus("Select a block to place.");
            return;
        }

        CancelRoad();
        EndStroke();
        StampTemplateId = id;
        var already = Tool == PaintTool.Stamp;
        Status = Mode == EditorMode.City
            ? $"Place {block.Name}. Click a block on the map. Right-click a placed block to remove it."
            : $"Stamping {block.Name}. Click the grid to place it.";
        SetTool(PaintTool.Stamp);
        if (already)
            Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public void SetBrush(StampBrushShape shape, int size)
    {
        size = StampBrush.ClampSize(size);
        if (Brush == shape && BrushSize == size)
            return;
        Brush = shape;
        BrushSize = size;
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public bool TryCityBlockOrigin(int x, int y, out int originX, out int originY)
    {
        originX = 0;
        originY = 0;
        var step = SimConstants.BlockCells;
        if (Mode != EditorMode.City || step <= 0 || City.Width < step || City.Height < step)
            return false;
        if (x < 0 || y < 0 || x >= City.Width || y >= City.Height)
            return false;
        originX = Math.Min(x / step, City.Width / step - 1) * step;
        originY = Math.Min(y / step, City.Height / step - 1) * step;
        return true;
    }

    public bool TryUndo()
    {
        RoadOriginX = null;
        RoadOriginY = null;
        if (!_history.TryUndo(Library, City, Editing?.Id, out var memento))
        {
            SetStatus("Nothing to undo.");
            return false;
        }

        ApplyMemento(memento);
        Status = "Undone.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        return true;
    }

    public bool TryRedo()
    {
        RoadOriginX = null;
        RoadOriginY = null;
        if (!_history.TryRedo(Library, City, Editing?.Id, out var memento))
        {
            SetStatus("Nothing to redo.");
            return false;
        }

        ApplyMemento(memento);
        Status = "Redone.";
        Changed?.Invoke(new SessionNotice(true, true, true, true));
        return true;
    }

    public bool TryPaint(int x, int y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing == null)
        {
            SetStatus("Switch to Block to paint cells.");
            return false;
        }

        if (Tool == PaintTool.Stamp)
            return TryStamp(x, y);
        if (IsRoadTool)
            return TryRoadClick(x, y);
        if (Tool == PaintTool.Building)
            return TryFillZone(x + 0.5f, y + 0.5f);

        if (Editing.InMargin(x, y))
            return TryErase(x, y);
        if (!Editing.InBounds(x, y))
            return false;
        if (!CanEdit(x, y))
        {
            SetStatus(WedgeStatus);
            return false;
        }
        if (StampRules.CellCovered(Editing, Library, x, y))
        {
            SetStatus("That cell is covered by a stamped block.");
            return false;
        }

        if (BlockSymmetry.Applies(Editing))
        {
            var canonical = BlockSymmetry.Canonical(x, y, Editing.Width);
            x = canonical.X;
            y = canonical.Y;
        }

        if (Editing.Get(x, y) == Cell.Empty)
            return true;

        Editing.SetCell(x, y, Cell.Empty);
        CommitMirror();
        if (Status.Length > 0)
        {
            Status = "";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
        }
        else
        {
            Changed?.Invoke(new SessionNotice(false, false, false, false));
        }

        return true;
    }

    public ZoneFace? PreviewZone(float x, float y)
    {
        if (Editing == null || Mode != EditorMode.Block || Tool is not (PaintTool.Building or PaintTool.Empty))
            return null;
        var face = Editing.ZoneLayout.Hit(x, y);
        if (face == null || Tool != PaintTool.Empty)
            return face;
        if (RoadGeometry.Hit(Editing.Roads, x, y) >= 0 || SurveyGeometry.Hit(Editing.Surveys, x, y) >= 0)
            return null;
        return Editing.ZoneCovers(x, y) ? face : null;
    }

    /// <summary>The road stretches a delete click would remove. Empty when the click would not remove a road.</summary>
    public IReadOnlyList<RoadLine> PreviewEraseRoad(float x, float y)
    {
        if (Editing == null || Mode != EditorMode.Block || Tool != PaintTool.Empty)
            return Array.Empty<RoadLine>();
        var hit = RoadGeometry.Hit(Editing.Roads, x, y);
        if (hit < 0)
            return Array.Empty<RoadLine>();
        var road = Editing.Roads[hit];
        if (RoadGeometry.IsBorder(road, Editing.Width, Editing.Height))
            return Array.Empty<RoadLine>();
        var section = RoadGeometry.SectionAt(Editing.Roads, road, x, y);
        if (!BlockSymmetry.Applies(Editing))
            return new[] { section };
        return RoadGeometry.Mirrors(RoadGeometry.Canonical(section, Editing.Width, Mirror), Editing.Width, Mirror).ToArray();
    }

    /// <summary>The surveyor stretches a delete click would remove. Empty when the click would remove a road instead.</summary>
    public IReadOnlyList<SurveyLine> PreviewEraseSurvey(float x, float y)
    {
        if (Editing == null || Mode != EditorMode.Block || Tool != PaintTool.Empty)
            return Array.Empty<SurveyLine>();
        if (RoadGeometry.Hit(Editing.Roads, x, y) >= 0)
            return Array.Empty<SurveyLine>();
        var hit = SurveyGeometry.Hit(Editing.Surveys, x, y);
        if (hit < 0)
            return Array.Empty<SurveyLine>();
        var section = SurveyGeometry.SectionAt(Editing.Surveys[hit], Editing.Roads, Editing.Surveys, x, y);
        if (!BlockSymmetry.Applies(Editing))
            return new[] { section };
        return SurveyGeometry.Mirrors(SurveyGeometry.Canonical(section, Editing.Width, Mirror), Editing.Width, Mirror).ToArray();
    }

    public bool TryFillZone(float x, float y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing == null)
        {
            SetStatus("Switch to Block to fill a zone.");
            return false;
        }

        if (Tool != PaintTool.Building)
            return false;
        var face = Editing.ZoneLayout.Hit(x, y);
        if (face == null)
        {
            SetStatus("Click inside the area a road can zone.");
            return false;
        }

        var cellX = (int)MathF.Floor(x);
        var cellY = (int)MathF.Floor(y);
        if (Editing.InBounds(cellX, cellY) && StampRules.CellCovered(Editing, Library, cellX, cellY))
        {
            SetStatus("That area is covered by a stamped block.");
            return false;
        }

        AddZoneOrbit(face.Sample.X, face.Sample.Y);
        CommitMirror();
        var filled = Editing.FilledZones().FirstOrDefault(zone => zone.Face != null && zone.Face.Contains(x, y));
        Status = filled.Face == null
            ? ""
            : $"Node area {filled.NodeAreaM2:0} m², real area {filled.RealAreaM2:0} m².";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryClearZone(float x, float y)
    {
        NoteEdit();
        if (Editing == null || Mode != EditorMode.Block || !Editing.ZoneCovers(x, y))
            return false;
        var layout = Editing.ZoneLayout;
        var index = layout.HitIndex(x, y);
        if (index < 0 || !Editing.RemoveZonesAt(ZoneOrbit(layout, index)))
            return false;
        CommitMirror();
        Status = "Cleared the zone.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryErasePoint(float x, float y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing == null || Tool != PaintTool.Empty)
            return false;
        if (TryRemoveRoadAt(x, y))
            return true;
        if (TryRemoveSurveyAt(x, y))
            return true;
        return TryClearZone(x, y);
    }

    private List<int> ZoneOrbit(ZoneLayout layout, int index)
    {
        var indexes = new List<int> { index };
        if (Editing == null || !BlockSymmetry.Applies(Editing))
            return indexes;
        var sample = layout.Faces[index].Sample;
        foreach (var symmetry in BlockSymmetry.Symmetries(Mirror))
        {
            var point = BlockSymmetry.Map(symmetry, sample.X, sample.Y, Editing.Width);
            var hit = layout.HitIndex(point.X, point.Y);
            if (hit >= 0 && !indexes.Contains(hit))
                indexes.Add(hit);
        }

        return indexes;
    }

    private bool TryRemoveRoadAt(float x, float y)
    {
        if (Editing == null)
            return false;
        var hit = RoadGeometry.Hit(Editing.Roads, x, y);
        if (hit < 0)
            return false;
        var road = Editing.Roads[hit];
        if (RoadGeometry.IsBorder(road, Editing.Width, Editing.Height))
        {
            SetStatus("The road around the block stays.");
            return true;
        }

        var section = RoadGeometry.SectionAt(Editing.Roads, road, x, y);
        var copies = BlockSymmetry.Applies(Editing)
            ? RoadGeometry.Mirrors(RoadGeometry.Canonical(section, Editing.Width, Mirror), Editing.Width, Mirror)
            : new[] { section };
        var removed = false;
        foreach (var copy in copies)
        {
            var host = Editing.Roads.FirstOrDefault(candidate => RoadGeometry.LiesOn(candidate, copy));
            if (!RoadGeometry.LiesOn(host, copy))
                continue;
            var kept = RoadGeometry.Without(host, copy);
            if (!Editing.RemoveRoad(host))
                continue;
            foreach (var piece in kept)
                Editing.AddRoad(piece);
            removed = true;
        }

        if (!removed)
            return false;
        CommitMirror();
        Status = "Removed road.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryStartBuildingArea(GridCell start) =>
        TryStartZone(start, PaintTool.Building, "Click inside the area a road can zone.");

    public bool TryStartEraseArea(GridCell start) =>
        TryStartZone(start, PaintTool.Empty, "Start the erase on a road or a zoned cell.");

    public IReadOnlyList<GridCell> PreviewBuildingArea(GridCell start, GridCell end)
    {
        if (Editing == null || !CanPreviewZone(start))
            return Array.Empty<GridCell>();

        if (!InOneWedge(start, end, out start, out end))
            return Array.Empty<GridCell>();

        var area = FindBuildingArea(Editing, start, end);
        if (!BlockSymmetry.Applies(Editing))
            return area.ToArray();

        var shown = new List<GridCell>();
        var seen = new HashSet<GridCell>();
        foreach (var cell in area)
        {
            if (!BlockSymmetry.IsEditable(cell.X, cell.Y, Editing.Width))
                continue;
            foreach (var image in BlockSymmetry.Images(cell.X, cell.Y, Editing.Width))
            {
                if (Editing.InBounds(image.X, image.Y) && seen.Add(image))
                    shown.Add(image);
            }
        }

        return shown;
    }

    public IReadOnlyList<(float X, float Y)[]> PreviewZoneQuads(GridCell start, GridCell end)
    {
        if (Editing == null || !CanPreviewZone(start))
            return Array.Empty<(float, float)[]>();
        if (!InOneWedge(start, end, out start, out end))
            return Array.Empty<(float, float)[]>();
        if (!RoadGeometry.TryDragBand(Editing.Roads, start.X + 0.5f, start.Y + 0.5f, end.X + 0.5f, end.Y + 0.5f, out var band))
            return Array.Empty<(float, float)[]>();

        var quad = band.Corners();
        if (!BlockSymmetry.Applies(Editing))
            return new[] { quad };

        var size = Editing.Width;
        var shown = new List<(float X, float Y)[]>();
        var seen = new HashSet<string>();
        for (var symmetry = 0; symmetry < 8; symmetry++)
        {
            var mapped = new (float X, float Y)[quad.Length];
            for (var i = 0; i < quad.Length; i++)
                mapped[i] = BlockSymmetry.Map(symmetry, quad[i].X, quad[i].Y, size);
            var key = string.Join(";", mapped.Select(point => $"{point.X:0.00},{point.Y:0.00}"));
            if (seen.Add(key))
                shown.Add(mapped);
        }

        return shown;
    }

    private bool CanStartBuildingArea(GridCell start) =>
        Tool == PaintTool.Building && CanAnchorZone(start);

    private bool CanPreviewZone(GridCell start) =>
        Tool is PaintTool.Building or PaintTool.Empty && CanAnchorZone(start);

    private bool CanAnchorZone(GridCell start)
    {
        var (x, y) = start;
        return Mode == EditorMode.Block && Editing is { } block
            && block.InBounds(x, y) && CanEdit(x, y) && !StampRules.CellCovered(block, Library, x, y)
            && (block.IsZoneable(x, y) || RoadGeometry.Hit(block.Roads, x + 0.5f, y + 0.5f) >= 0);
    }

    private bool TryStartZone(GridCell start, PaintTool tool, string hint)
    {
        if (Tool == tool && CanAnchorZone(start))
            return true;

        if (Editing is { } host && host.InBounds(start.X, start.Y) && !CanEdit(start.X, start.Y))
        {
            SetStatus(WedgeStatus);
            return false;
        }

        SetStatus(hint);
        return false;
    }

    public bool TryBuildArea(GridCell start, GridCell end)
    {
        NoteEdit();
        if (!TryStartBuildingArea(start) || Editing is not { } block)
            return false;

        if (!InOneWedge(start, end, out start, out end))
        {
            SetStatus(WedgeStatus);
            return false;
        }

        return TryFillZone(start.X + 0.5f, start.Y + 0.5f) || TryFillZone(end.X + 0.5f, end.Y + 0.5f);
    }

    public IReadOnlyList<RoadLine> PreviewEraseRoads(GridCell start, GridCell end)
    {
        if (Editing == null || !CanPreviewZone(start) || Tool != PaintTool.Empty)
            return Array.Empty<RoadLine>();
        if (!InOneWedge(start, end, out start, out end))
            return Array.Empty<RoadLine>();
        return RoadsTouched(Editing, start, end);
    }

    public bool TryEraseArea(GridCell start, GridCell end)
    {
        NoteEdit();
        if (Tool != PaintTool.Empty || !CanAnchorZone(start) || Editing is not { } block)
        {
            SetStatus("Start the erase on a road or a zoned cell.");
            return false;
        }

        if (!InOneWedge(start, end, out start, out end))
        {
            SetStatus(WedgeStatus);
            return false;
        }

        var area = FindBuildingArea(block, start, end);
        if (BlockSymmetry.Applies(block))
            area.RemoveWhere(cell => !BlockSymmetry.IsEditable(cell.X, cell.Y, block.Width));

        var changed = false;
        foreach (var (x, y) in area)
        {
            if (block.Get(x, y).Kind == CellKind.Empty)
                continue;
            block.SetCell(x, y, Cell.Empty);
            changed = true;
        }

        if (RoadGeometry.TryDragBand(block.Roads, start.X + 0.5f, start.Y + 0.5f, end.X + 0.5f, end.Y + 0.5f, out var band)
            && CutRoads(block, band.Corners()))
            changed = true;

        if (!changed)
        {
            SetStatus("Nothing to erase there.");
            return false;
        }

        CommitMirror();
        Status = "";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    private List<RoadLine> RoadsTouched(BlockTemplate block, GridCell start, GridCell end)
    {
        var removed = new List<RoadLine>();
        if (!RoadGeometry.TryDragBand(block.Roads, start.X + 0.5f, start.Y + 0.5f, end.X + 0.5f, end.Y + 0.5f, out var band))
            return removed;

        var symmetry = BlockSymmetry.Applies(block);
        var seen = new HashSet<(int, int, int, int, int)>();
        foreach (var road in block.Roads)
        {
            if (RoadGeometry.IsBorder(road, block.Width, block.Height))
                continue;
            var source = symmetry ? RoadGeometry.Canonical(road, block.Width) : road;
            if (!seen.Add(RoadGeometry.Key(source)))
                continue;
            foreach (var piece in RoadGeometry.Clip(source, band.Corners()).Removed)
            {
                if (!symmetry)
                    removed.Add(piece);
                else
                    removed.AddRange(RoadGeometry.Mirrors(piece, block.Width));
            }
        }

        return removed;
    }

    private static bool CutRoads(BlockTemplate block, (float X, float Y)[] polygon)
    {
        var symmetry = BlockSymmetry.Applies(block);
        var seen = new HashSet<(int, int, int, int, int)>();
        var changed = false;
        foreach (var road in block.Roads.ToArray())
        {
            if (RoadGeometry.IsBorder(road, block.Width, block.Height))
                continue;
            var source = symmetry ? RoadGeometry.Canonical(road, block.Width) : road;
            if (!seen.Add(RoadGeometry.Key(source)))
                continue;
            var clip = RoadGeometry.Clip(source, polygon);
            if (clip.Removed.Length == 0)
                continue;
            block.RemoveRoad(source);
            foreach (var piece in clip.Kept)
                block.AddRoad(piece);
            changed = true;
        }

        return changed;
    }

    private HashSet<GridCell> FindBuildingArea(BlockTemplate block, GridCell start, GridCell end)
    {
        var area = new HashSet<GridCell>();
        if (!RoadGeometry.TryDragBand(block.Roads, start.X + 0.5f, start.Y + 0.5f, end.X + 0.5f, end.Y + 0.5f, out var band))
            return area;

        var corners = band.Corners();
        var minX = Math.Max(0, (int)MathF.Floor(corners.Min(point => point.X)) - 1);
        var maxX = Math.Min(block.Width - 1, (int)MathF.Ceiling(corners.Max(point => point.X)) + 1);
        var minY = Math.Max(0, (int)MathF.Floor(corners.Min(point => point.Y)) - 1);
        var maxY = Math.Min(block.Height - 1, (int)MathF.Ceiling(corners.Max(point => point.Y)) + 1);
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (!band.ContainsCenter(x + 0.5f, y + 0.5f) || !block.IsZoneable(x, y) || StampRules.CellCovered(block, Library, x, y))
                    continue;
                area.Add(new GridCell(x, y));
            }
        }

        if (area.Count < 2)
            area.Clear();
        return area;
    }

    public void CancelRoad()
    {
        var road = RoadOriginX != null;
        var survey = SurveyOriginX != null;
        if (!road && !survey)
            return;
        RoadOriginX = null;
        RoadOriginY = null;
        SurveyOriginX = null;
        SurveyOriginY = null;
        SetStatus(road ? "Road cancelled." : "Surveyor line cancelled.");
    }

    public IReadOnlyList<RoadLine> PreviewRoad(int mouseX, int mouseY)
    {
        if (RoadOriginX is not int originX || RoadOriginY is not int originY || Editing == null || !IsRoadTool)
            return Array.Empty<RoadLine>();
        (mouseX, mouseY) = AimOnRoad(mouseX, mouseY);
        if (FitRoad(originX, originY, mouseX, mouseY, RoadThicknessMeters, out var line) != RoadFit.Ready)
            return Array.Empty<RoadLine>();
        var copies = BlockSymmetry.Applies(Editing)
            ? RoadGeometry.Mirrors(line, Editing.Width, Mirror).ToArray()
            : new[] { line };
        if (copies.Any(copy => !RoadGeometry.AllowsOutsideContact(copy, Editing.Width, Editing.Height)))
            return Array.Empty<RoadLine>();
        if (!RoadGeometry.WithinFourWays(Editing.Roads, copies, Editing.Width, Editing.Height))
            return Array.Empty<RoadLine>();

        var pieces = RoadGeometry.TrimAgainstThicker(line, Editing.Roads);
        if (!BlockSymmetry.Applies(Editing))
            return pieces;
        return pieces.SelectMany(piece => RoadGeometry.Mirrors(piece, Editing.Width, Mirror)).ToArray();
    }

    public bool TryRoadClick(int x, int y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing == null)
        {
            SetStatus("Switch to Block to place a road.");
            return false;
        }

        if (!IsRoadTool)
            return false;
        if (Tool == PaintTool.Road && PlacingThickness <= 0f)
        {
            SetStatus("Choose a road on the right.");
            return false;
        }
        if (RoadOriginX == null)
        {
            if (RoadGeometry.TrySnapExternalConnection(x, y, Editing.Width, Editing.Height, out var gateX, out var gateY))
            {
                x = gateX;
                y = gateY;
            }
            else if (RoadGeometry.TrySnapToCenterline(Editing.Roads, x, y, out var snapX, out var snapY))
            {
                x = snapX;
                y = snapY;
            }
            else if (!RoadGeometry.OnVertex(x, y, Editing.Width, Editing.Height)
                && !RoadGeometry.TryNearestBorder(x, y, Editing.Width, Editing.Height, out x, out y))
            {
                SetStatus("Start the road on an existing road.");
                return false;
            }

            if (!RoadGeometry.OnCenterline(Editing.Roads, x, y))
            {
                SetStatus("Start the road on an existing road.");
                return false;
            }

            RoadOriginX = x;
            RoadOriginY = y;
            SetStatus("Click the other end. On a road, it snaps to the centerline. Near the outside, the start snaps to a connection point.");
            return true;
        }

        var originX = RoadOriginX ?? x;
        var originY = RoadOriginY ?? y;
        RoadOriginX = null;
        RoadOriginY = null;
        (x, y) = AimOnRoad(x, y);
        var fit = FitRoad(originX, originY, x, y, RoadThicknessMeters, out var line);
        if (fit == RoadFit.Empty)
        {
            SetStatus("Click a different corner.");
            return false;
        }

        if (fit == RoadFit.Wedge)
        {
            SetStatus("Keep that edit inside one quadrant. It is mirrored to the other three.");
            return false;
        }

        if (fit == RoadFit.Outside)
        {
            SetStatus("Roads meet the outside only at a connection point.");
            return false;
        }

        if (RoadGeometry.CrossesStamp(Editing, Library, line))
        {
            SetStatus("That road crosses a stamped block.");
            return false;
        }

        var copies = BlockSymmetry.Applies(Editing)
            ? RoadGeometry.Mirrors(line, Editing.Width, Mirror).ToArray()
            : new[] { line };
        if (copies.Any(copy => !RoadGeometry.AllowsOutsideContact(copy, Editing.Width, Editing.Height)))
        {
            SetStatus("Roads meet the outside only at a connection point.");
            return false;
        }

        if (!RoadGeometry.WithinFourWays(Editing.Roads, copies, Editing.Width, Editing.Height))
        {
            SetStatus("An intersection can have at most four ways.");
            return false;
        }

        if (copies.Any(copy => RoadGeometry.CrossesStamp(Editing, Library, copy)))
        {
            SetStatus("That road crosses a stamped block.");
            return false;
        }

        var added = false;
        foreach (var copy in copies)
            added |= Editing.AddRoad(copy);
        if (!added)
        {
            SetStatus(RoadGeometry.TrimAgainstThicker(line, Editing.Roads).Length == 0
                ? "That stretch is already a wider road."
                : "That road is already there.");
            return false;
        }

        CommitMirror();
        Status = "";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryErase(int x, int y)
    {
        NoteEdit();
        if (Mode == EditorMode.City)
            return TryRemoveCityPlacement(x, y);
        if (Editing == null)
            return false;
        if ((Editing.InBounds(x, y) || Editing.InMargin(x, y)) && !CanEdit(x, y))
        {
            SetStatus(WedgeStatus);
            return false;
        }

        if (TryRemoveRoadAt(x + 0.5f, y + 0.5f))
            return true;
        if (TryRemoveSurveyAt(x + 0.5f, y + 0.5f, 0.6f))
            return true;
        if (TryClearZone(x + 0.5f, y + 0.5f))
            return true;

        if (!Editing.InBounds(x, y))
            return false;

        var childIndex = Editing.FindTopChildAt(Library, x, y);
        if (childIndex >= 0)
        {
            var placement = Editing.Children[childIndex];
            var stamped = Library.Find(placement.TemplateId);
            if (stamped != null && BlockSymmetry.Applies(Editing))
                RemoveMirrorStamps(placement, stamped.Width, stamped.Height);
            else
                Editing.RemoveChildAt(childIndex);
            CommitMirror();
            Status = "Removed stamped block.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        if (BlockSymmetry.Applies(Editing))
        {
            var canonical = BlockSymmetry.Canonical(x, y, Editing.Width);
            x = canonical.X;
            y = canonical.Y;
        }

        if (!Editing.InBounds(x, y) || Editing.Get(x, y).Kind == CellKind.Empty)
        {
            SetStatus("Nothing to erase there.");
            return false;
        }

        Editing.SetCell(x, y, Cell.Empty);
        CommitMirror();
        Status = "";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    public bool TryRemoveAt(int x, int y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing is not { } block || !block.InBounds(x, y))
        {
            SetStatus("Double-click a zone or a road in the block.");
            return false;
        }

        if (TryRemoveRoadAt(x + 0.5f, y + 0.5f))
            return true;
        if (TryRemoveSurveyAt(x + 0.5f, y + 0.5f, 0.6f))
            return true;
        if (TryClearZone(x + 0.5f, y + 0.5f))
            return true;

        var originX = x;
        var originY = y;
        if (BlockSymmetry.Applies(block) && !BlockSymmetry.IsEditable(x, y, block.Width))
        {
            var canonical = BlockSymmetry.Canonical(x, y, block.Width);
            originX = canonical.X;
            originY = canonical.Y;
        }

        var origin = block.Get(originX, originY);
        if (origin.Kind != CellKind.Building)
        {
            SetStatus("Nothing to remove there.");
            return false;
        }

        var use = origin.Use;
        var queue = new Queue<GridCell>();
        var seen = new HashSet<GridCell>();
        var start = new GridCell(originX, originY);
        queue.Enqueue(start);
        seen.Add(start);
        var cleared = 0;
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            if (!block.InBounds(cell.X, cell.Y))
                continue;
            if (BlockSymmetry.Applies(block) && !BlockSymmetry.IsEditable(cell.X, cell.Y, block.Width))
                continue;
            var here = block.Get(cell.X, cell.Y);
            if (here.Kind != CellKind.Building || here.Use != use)
                continue;

            block.SetCell(cell.X, cell.Y, Cell.Empty);
            cleared++;
            TryEnqueue(cell.X + 1, cell.Y);
            TryEnqueue(cell.X - 1, cell.Y);
            TryEnqueue(cell.X, cell.Y + 1);
            TryEnqueue(cell.X, cell.Y - 1);
        }

        if (cleared == 0)
        {
            SetStatus("Nothing to remove there.");
            return false;
        }

        CommitMirror();
        Status = "Removed zone.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;

        void TryEnqueue(int nx, int ny)
        {
            var next = new GridCell(nx, ny);
            if (seen.Add(next))
                queue.Enqueue(next);
        }
    }

    public bool TryStamp(int x, int y)
    {
        if (StampTemplateId == null || Library.Find(StampTemplateId) == null)
        {
            SetStatus("Select a saved block, then Stamp.");
            return false;
        }

        if (Mode == EditorMode.City)
        {
            if (TryCityBlockOrigin(x, y, out var originX, out var originY))
                return StampBrushOntoCity(originX, originY);
            return StampOntoCity(x, y);
        }
        if (Editing == null)
            return false;

        if (!StampRules.TryPlaceIntoTemplate(Editing, Library, StampTemplateId, x, y, Mirror, out var error))
        {
            SetStatus(error ?? "Can't stamp there.");
            return false;
        }

        BlockSymmetry.Reflect(Editing);
        Editing.ClearBuildingsWithoutStraightRoadAccess();
        TemplateMath.RecomputeAll(Library);
        TemplateMath.BumpAncestors(Library, Editing.Id);
        Status = "Stamped a block.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    public void EndStroke()
    {
        var mutated = StrokeMutated;
        StrokeMutated = false;
        CommitEdit();
        if (!mutated)
            return;
        if (Editing != null)
            TemplateMath.BumpAncestors(Library, Editing.Id);
        TemplateMath.RecomputeAll(Library);
        Status = "Block updated.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
    }

    private void NoteEdit() => _history.NoteBefore(Library, City, Editing?.Id);

    private void CommitEdit() => _history.Commit(Library, City, Editing?.Id);

    private void ApplyMemento(EditHistory.Memento memento)
    {
        StrokeMutated = false;
        var wanted = memento.Templates.ToDictionary(template => template.Id);
        foreach (var existing in Library.All.ToList())
        {
            if (!wanted.ContainsKey(existing.Id))
                Library.Remove(existing.Id);
        }

        var changed = new List<string>();
        foreach (var template in memento.Templates)
        {
            var live = Library.Find(template.Id);
            if (live == null || live.Width != template.Width || live.Height != template.Height)
            {
                if (live != null)
                    Library.Remove(live.Id);
                live = new BlockTemplate(template.Id, template.Name, template.Width, template.Height);
                Library.Add(live);
            }

            if (live.RestoreContents(template.Name, template.Cells, template.Children, template.Roads, template.Zones, template.Surveys, template.Mirror, template.RulerSpacing, template.RulerSpacingY, template.RulerOriginX, template.RulerOriginY))
                changed.Add(live.Id);
        }

        City.Placements.Clear();
        City.Placements.AddRange(memento.City);
        City.Displaced = memento.Displaced;
        City.Zones.Clear();
        City.Zones.AddRange(memento.Zones);
        City.Infrastructure.Restore(memento.InfrastructureNodes, memento.InfrastructureEdges);
        City.HighwayJunctions.Clear();
        City.HighwayJunctions.AddRange(memento.Junctions);
        City.HighwayExits.Clear();
        City.HighwayExits.AddRange(memento.Exits);
        City.PerimeterRoads.Clear();
        City.PerimeterRoads.AddRange(memento.PerimeterRoads);
        City.HydroPlants.Clear();
        City.HydroPlants.AddRange(memento.HydroPlants);
        City.HydroConduits.Clear();
        City.HydroConduits.AddRange(memento.HydroConduits);
        Editing = memento.EditingId == null ? null : Library.Find(memento.EditingId);
        if (Editing != null)
            BindMirror(Editing);
        foreach (var id in changed)
            TemplateMath.BumpAncestors(Library, id);
        TemplateMath.RecomputeAll(Library);
    }

    private bool CanEdit(int x, int y) =>
        Editing != null && (Editing.InBounds(x, y) || Editing.InMargin(x, y));

    private (int X, int Y) AimOnRoad(int x, int y)
    {
        if (Editing != null && RoadGeometry.TrySnapToCenterline(Editing.Roads, x, y, out var snapX, out var snapY))
            return (snapX, snapY);
        return (x, y);
    }

    private enum RoadFit { Ready, Empty, Wedge, Outside }

    private RoadFit FitRoad(int originX, int originY, int endX, int endY, float thickness, out RoadLine line)
    {
        line = default;
        if (Editing == null || !RoadGeometry.OnVertex(originX, originY, Editing.Width, Editing.Height))
            return RoadFit.Empty;

        var projected = RoadStroke.Project(originX, originY, endX, endY);
        if (projected.X == originX && projected.Y == originY)
            return RoadFit.Empty;
        if (!RoadGeometry.TryClipToBlock(originX, originY, projected.X, projected.Y, Editing.Width, Editing.Height, out var clipX, out var clipY))
            return RoadFit.Empty;
        if (!BlockSymmetry.Applies(Editing))
        {
            line = new RoadLine(originX, originY, clipX, clipY, thickness, PlacingDesign).Ordered();
            return Contact(line);
        }

        if (!BlockSymmetry.TryClipToSector(originX, originY, clipX, clipY, Editing.Width, Mirror, out clipX, out clipY))
            return RoadFit.Wedge;
        line = RoadGeometry.Canonical(new RoadLine(originX, originY, clipX, clipY, thickness, PlacingDesign), Editing.Width, Mirror);
        return InStoredSector(line) ? Contact(line) : RoadFit.Wedge;
    }

    private RoadFit Contact(RoadLine line) =>
        Editing != null && RoadGeometry.AllowsOutsideContact(line, Editing.Width, Editing.Height)
            ? RoadFit.Ready
            : RoadFit.Outside;

    private string? PlacingDesign => Tool == PaintTool.Road ? PlacingRoadId : null;

    private bool InStoredSector(RoadLine line) =>
        Editing != null
        && BlockSymmetry.InSectorVertex(line.X0, line.Y0, Editing.Width, Mirror)
        && BlockSymmetry.InSectorVertex(line.X1, line.Y1, Editing.Width, Mirror);

    private void AddZoneOrbit(float x, float y)
    {
        if (Editing == null)
            return;
        if (!BlockSymmetry.Applies(Editing))
        {
            Editing.AddZoneMark(x, y, BuildingUse, BuildingFloors, PlacingBlockZoneId, PlacingBlockPeoplePerSquareMeter, PlacingBlockJobsPerSquareMeter);
            return;
        }

        var layout = Editing.ZoneLayout;
        var seen = new HashSet<int>();
        foreach (var symmetry in BlockSymmetry.Symmetries(Mirror))
        {
            var point = BlockSymmetry.Map(symmetry, x, y, Editing.Width);
            var index = layout.HitIndex(point.X, point.Y);
            if (index < 0 || !seen.Add(index))
                continue;
            var sample = layout.Faces[index].Sample;
            Editing.AddZoneMark(sample.X, sample.Y, BuildingUse, BuildingFloors, PlacingBlockZoneId, PlacingBlockPeoplePerSquareMeter, PlacingBlockJobsPerSquareMeter);
        }
    }

    /// <summary>
    /// Carries a drag into the stored wedge with the symmetry of its start cell.
    /// A drag that leaves that wedge stays unmapped.
    /// </summary>
    private bool InOneWedge(GridCell start, GridCell end, out GridCell wedgeStart, out GridCell wedgeEnd)
    {
        wedgeStart = start;
        wedgeEnd = end;
        if (Editing == null || !BlockSymmetry.Applies(Editing))
            return true;

        var size = Editing.Width;
        var symmetry = BlockSymmetry.SymmetryOf(start.X, start.Y, size);
        wedgeStart = BlockSymmetry.Apply(symmetry, start.X, start.Y, size);
        wedgeEnd = BlockSymmetry.Apply(symmetry, end.X, end.Y, size);
        return BlockSymmetry.IsEditable(wedgeStart.X, wedgeStart.Y, size)
            && BlockSymmetry.IsEditable(wedgeEnd.X, wedgeEnd.Y, size);
    }

    public IReadOnlyList<SurveyLine> PreviewSurvey(int mouseX, int mouseY)
    {
        if (SurveyOriginX is not int originX || SurveyOriginY is not int originY || Editing == null || !IsSurveyTool)
            return Array.Empty<SurveyLine>();
        (mouseX, mouseY) = SnapSurvey(mouseX, mouseY);
        var fit = FitSurvey(originX, originY, mouseX, mouseY, out var line);
        if (fit == SurveyFit.Empty)
            return Array.Empty<SurveyLine>();
        if (fit == SurveyFit.Open || Editing == null || !BlockSymmetry.Applies(Editing))
            return new[] { line };
        return SurveyGeometry.Mirrors(line, Editing.Width, Mirror).ToArray();
    }

    public bool TrySurveyClick(int x, int y)
    {
        NoteEdit();
        if (Mode != EditorMode.Block || Editing == null)
        {
            SetStatus("Switch to Block to draw a surveyor line.");
            return false;
        }

        if (!IsSurveyTool)
            return false;
        if (SurveyOriginX == null)
            (x, y) = SnapSurveyStart(x, y);
        else
            (x, y) = SnapSurvey(x, y);
        if (SurveyOriginX == null)
        {
            if (!RoadGeometry.OnVertex(x, y, Editing.Width, Editing.Height) || !Lands(x, y))
            {
                SetStatus("Start the surveyor line on a road, a surveyor line, a zone boundary, or a quadrant border. Within one cell of a surveyor line, the click snaps onto it.");
                return false;
            }

            SurveyOriginX = x;
            SurveyOriginY = y;
            SetStatus("Click a road, a surveyor line, a zone boundary, or a quadrant border. The line can cross the ones in between.");
            return true;
        }

        var originX = SurveyOriginX ?? x;
        var originY = SurveyOriginY ?? y;
        var fit = FitSurvey(originX, originY, x, y, out var line);
        if (fit == SurveyFit.Empty)
        {
            SetStatus("Click a different corner.");
            return false;
        }

        if (fit == SurveyFit.Open)
        {
            SetStatus("End the surveyor line on a road, a surveyor line, a zone boundary, or a quadrant border.");
            return false;
        }

        SurveyOriginX = null;
        SurveyOriginY = null;
        var copies = BlockSymmetry.Applies(Editing)
            ? SurveyGeometry.Mirrors(line, Editing.Width, Mirror).ToArray()
            : new[] { line };
        var added = false;
        foreach (var copy in copies)
        {
            if (!Lands(copy.X0, copy.Y0) || !Lands(copy.X1, copy.Y1))
                continue;
            added |= Editing.AddSurvey(copy);
        }

        if (!added)
        {
            SetStatus("That surveyor line is already there.");
            return false;
        }

        CommitMirror();
        Status = "";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    private bool TryRemoveSurveyAt(float x, float y, float slop = 0.45f)
    {
        if (Editing == null)
            return false;
        var hit = SurveyGeometry.Hit(Editing.Surveys, x, y, slop);
        if (hit < 0)
            return false;
        var line = Editing.Surveys[hit];
        var section = SurveyGeometry.SectionAt(line, Editing.Roads, Editing.Surveys, x, y);
        var copies = BlockSymmetry.Applies(Editing)
            ? SurveyGeometry.Mirrors(SurveyGeometry.Canonical(section, Editing.Width, Mirror), Editing.Width, Mirror)
            : new[] { section };
        var removed = false;
        foreach (var copy in copies)
        {
            var host = Editing.Surveys.FirstOrDefault(candidate => SurveyGeometry.LiesOn(candidate, copy));
            if (!SurveyGeometry.LiesOn(host, copy))
                continue;
            var kept = SurveyGeometry.Without(host, copy);
            if (!Editing.RemoveSurvey(host))
                continue;
            foreach (var piece in kept)
                Editing.AddSurvey(piece);
            removed = true;
        }

        if (!removed)
            return false;
        CommitMirror();
        Status = "Removed surveyor line.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
        return true;
    }

    private enum SurveyFit { Ready, Open, Empty }

    private SurveyFit FitSurvey(int originX, int originY, int endX, int endY, out SurveyLine line)
    {
        line = default;
        if (Editing == null || !RoadGeometry.OnVertex(originX, originY, Editing.Width, Editing.Height))
            return SurveyFit.Empty;
        if (!Lands(originX, originY))
            return SurveyFit.Empty;

        var projected = RoadStroke.Project(originX, originY, endX, endY);
        if (projected.X == originX && projected.Y == originY)
            return SurveyFit.Empty;
        if (!RoadGeometry.TryClipToBlock(originX, originY, projected.X, projected.Y, Editing.Width, Editing.Height, out var clipX, out var clipY))
            return SurveyFit.Empty;
        if (BlockSymmetry.Applies(Editing)
            && !BlockSymmetry.TryClipToSector(originX, originY, clipX, clipY, Editing.Width, Mirror, out clipX, out clipY))
            return SurveyFit.Empty;

        if (clipX == originX && clipY == originY)
            return SurveyFit.Empty;
        var meetX = (float)clipX;
        var meetY = (float)clipY;
        if (!Lands(meetX, meetY)
            && !SurveyGeometry.TryMeetDiagonal(originX, originY, clipX, clipY, Editing.Roads, Editing.Surveys, Editing.ZoneLayout, out meetX, out meetY))
        {
            line = new SurveyLine(originX, originY, clipX, clipY).Ordered();
            return SurveyFit.Open;
        }

        line = new SurveyLine(originX, originY, meetX, meetY).Ordered();
        if (!BlockSymmetry.Applies(Editing))
            return SurveyFit.Ready;
        line = SurveyGeometry.Canonical(line, Editing.Width, Mirror);
        return BlockSymmetry.InSectorVertex(line.X0, line.Y0, Editing.Width, Mirror)
            && BlockSymmetry.InSectorVertex(line.X1, line.Y1, Editing.Width, Mirror)
            ? SurveyFit.Ready
            : SurveyFit.Empty;
    }

    private (int X, int Y) SnapSurvey(int x, int y)
    {
        if (Editing != null && RoadGeometry.TrySnapToCenterline(Editing.Roads, x, y, out var snapX, out var snapY))
            return (snapX, snapY);
        return (x, y);
    }

    private (int X, int Y) SnapSurveyStart(int x, int y)
    {
        if (Editing != null && RoadGeometry.TrySnapToCenterline(Editing.Roads, x, y, out var roadX, out var roadY))
            return (roadX, roadY);
        if (Editing != null && SurveyGeometry.TrySnapToLine(Editing.Surveys, x, y, out var snapX, out var snapY))
            return (snapX, snapY);
        return (x, y);
    }

    private bool Lands(float x, float y) =>
        Editing != null && (SurveyGeometry.OnLanding(Editing.Roads, Editing.Surveys, x, y, Editing.Width, Editing.Height, Mirror)
            || SurveyGeometry.OnZoneBoundary(Editing.ZoneLayout, x, y));

    private void CommitMirror()
    {
        if (Editing == null)
            return;
        Editing.PruneSurveys();
        BlockSymmetry.Reflect(Editing);
        Editing.ClearBuildingsWithoutStraightRoadAccess();
        TemplateMath.Recompute(Editing, Library);
        StrokeMutated = true;
    }

    private void RemoveMirrorStamps(Placement placement, int width, int height)
    {
        if (Editing == null)
            return;
        var copies = BlockSymmetry.StampCopies(placement.X, placement.Y, width, height, Editing.Width, Mirror);
        var doomed = new HashSet<(int X, int Y)>(copies.Select(copy => (copy.X, copy.Y)));
        for (var i = Editing.Children.Count - 1; i >= 0; i--)
        {
            var child = Editing.Children[i];
            if (child.TemplateId == placement.TemplateId && doomed.Contains((child.X, child.Y)))
                Editing.RemoveChildAt(i);
        }
    }

    private bool StampOntoCity(int x, int y)
    {
        NoteEdit();
        if (!StampRules.TryPlaceIntoCity(City, Library, StampTemplateId!, x, y, out var error,ZoneNewBlocks))
        {
            CommitEdit();
            SetStatus(error ?? "Can't place that block there.");
            return false;
        }

        CommitEdit();
        Status = "Placed a block on the map.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    private bool StampBrushOntoCity(int originX, int originY)
    {
        NoteEdit();
        StampBrush.Collect(originX, originY, City.Width, City.Height, Brush, BrushSize, _brushCells);
        var placed = 0;
        string? error = null;
        foreach (var cell in _brushCells)
        {
            if (StampRules.TryPlaceIntoCity(City, Library, StampTemplateId!, cell.X, cell.Y, out error,ZoneNewBlocks))
                placed++;
        }

        CommitEdit();
        if (placed == 0)
        {
            SetStatus(error ?? "Can't place that block there.");
            return false;
        }

        Status = placed == 1 ? "Placed a block on the map." : $"Placed {placed} blocks on the map.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    public bool TryRemoveCityBlock(int x, int y)
    {
        if (Mode != EditorMode.City || Tool != PaintTool.Stamp)
            return false;
        NoteEdit();
        var removed = 0;
        if (TryCityBlockOrigin(x, y, out var originX, out var originY))
        {
            StampBrush.Collect(originX, originY, City.Width, City.Height, Brush, BrushSize, _brushCells);
            foreach (var cell in _brushCells)
            {
                if (City.RemoveAt(Library, cell.X, cell.Y))
                    removed++;
            }
        }
        else if (City.RemoveAt(Library, x, y))
        {
            removed = 1;
        }

        if (removed > 0)
        {
            City.PruneHighwayExits(Library);
            City.PrunePerimeterRoads(Library);
        }
        CommitEdit();
        Status = removed switch
        {
            0 => "No block there.",
            1 => "Removed a block from the map.",
            _ => $"Removed {removed} blocks from the map.",
        };
        if (removed > 0)
            Changed?.Invoke(new SessionNotice(false, true, true, false));
        return removed > 0;
    }

    private bool TryRemoveCityPlacement(int x, int y)
    {
        var removed = City.RemoveAt(Library, x, y);
        if (removed)
        {
            City.PruneHighwayExits(Library);
            City.PrunePerimeterRoads(Library);
        }
        CommitEdit();
        if (!removed)
            return false;
        Status = "Removed a city block.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }
}
