namespace Megablock;

public enum PaintTool
{
    Stamp,
    Measure,
    Infrastructure,
    AreaDelete,
    Select,
    Perimeter,
    Gateway,
    Zoning,
    RestoreArea,
}

public readonly record struct MeasureSegment(int X0, int Y0, int X1, int Y1)
{
    public float Meters
    {
        get
        {
            var dx = X1 - X0;
            var dy = Y1 - Y0;
            return MathF.Sqrt(dx * dx + dy * dy) * EditorConstants.CellSizeMeters;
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

public readonly record struct SessionNotice(bool RebuildCity, bool Persist);

public sealed class EditorSession
{
    public EditorSession(CityDocument city)
    {
        City = city;
    }

    public CityDocument City { get; private set; }

    /// <summary>Swaps the open city. Undo of the previous city is dropped.</summary>
    public void AdoptCity(CityDocument city)
    {
        City = city;
        Reference = null;
        _zoningStroke = false;
        ClearTrace();
        ClearArea();
        ClearMeasure();
        _history.Clear();
        Changed?.Invoke(new SessionNotice(true, false));
    }

    public PaintTool Tool { get; private set; } = PaintTool.Select;
    public int? MeasureOriginX { get; private set; }
    public int? MeasureOriginY { get; private set; }
    public bool HasMeasureOrigin => MeasureOriginX.HasValue;
    public MeasureSegment? MeasureLine { get; private set; }
    public bool HasMeasure => HasMeasureOrigin || MeasureLine != null;
    public StampBrushShape Brush { get; private set; } = StampBrushShape.Square;
    public int BrushSize { get; private set; } = StampBrush.MinSize;
    private readonly List<(int X, int Y)> _brushCells = new();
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
    public string Status { get; private set; } = "Select. Drag to pan the map.";

    public event Action<SessionNotice>? Changed;

    private readonly EditHistory _history = new();
    private readonly List<InfrastructureSpan> _openTrace = new();
    private readonly List<InfrastructureStroke> _waterTrace = new();
    private bool _waterArmed;
    private float _waterX;
    private float _waterY;
    private List<(float X, float Y)>? _conduitPrefix;
    private int _conduitChain;

    public void SetStatus(string status)
    {
        if (Status == status)
            return;
        Status = status;
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public void SetTool(PaintTool tool)
    {
        EndZoningStroke();
        var same = Tool == tool;
        ClearMeasure();
        ClearTrace();
        ClearArea();
        if (same)
            return;
        Tool = tool;
        if (tool == PaintTool.Measure)
            Status = MeasurePrompt();
        else if (tool == PaintTool.Stamp)
            Status = "Click to place blocks. Right-click to remove them.";
        else if (tool == PaintTool.Gateway)
            Status = "Click to place or update a gateway. Right-click to remove.";
        else if (tool == PaintTool.Zoning)
            Status = "Drag to zone blocks or empty land. Right-drag to clear zoning.";
        else if (tool == PaintTool.RestoreArea)
            Status = "Click two opposite corners to restore from the reference.";
        else if (tool == PaintTool.Perimeter)
            Status = "Streets • Click a block edge to set both directions. Right-click to restore the default.";
        else if (tool == PaintTool.Infrastructure)
            Status = InfrastructurePrompt();
        else if (tool == PaintTool.AreaDelete)
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
        else if (tool == PaintTool.Select)
            Status = FeatureFlags.ShowWaterAndPowerTools
                ? "Select. Drag to pan the map. Click a dam to see what it holds."
                : "Select. Drag to pan the map.";
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public void UseSelect() => SetTool(PaintTool.Select);

    public void UseAreaDelete()
    {
        if (Tool == PaintTool.AreaDelete)
        {
            ClearArea();
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
            Changed?.Invoke(new SessionNotice(false, false));
            return;
        }

        SetTool(PaintTool.AreaDelete);
    }

    public void CancelArea()
    {
        if (!HasAreaOrigin)
            return;
        ClearArea();
        if (Tool == PaintTool.RestoreArea)
            Status = "Click two opposite corners to restore from the reference.";
        if (Tool == PaintTool.AreaDelete)
            Status = "Delete area. Double-click a line to remove it up to the next bend, or click two points to clear a rectangle.";
        Changed?.Invoke(new SessionNotice(false, false));
    }

    /// <summary>Drops the rectangle corner when a double-click lands on it again.</summary>
    public bool TryCancelAreaAt(int x, int y)
    {
        if (Tool is not (PaintTool.AreaDelete or PaintTool.RestoreArea) || !HasAreaOrigin || !SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        if (AreaOriginX != cornerX || AreaOriginY != cornerY)
            return false;
        CancelArea();
        return true;
    }

    public bool TryPreviewArea(int x, int y, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        if (Tool is not (PaintTool.AreaDelete or PaintTool.RestoreArea) || AreaOriginX is not int originX || AreaOriginY is not int originY)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;
        left = Math.Min(originX, cornerX);
        right = Math.Max(originX, cornerX);
        top = Math.Min(originY, cornerY);
        bottom = Math.Max(originY, cornerY);
        return right > left && bottom > top;
    }

    public ReferenceCity? Reference { get; private set; }
    public RestoreScope Scope { get; set; } = RestoreScope.All;

    public void SetReference(ReferenceCity reference)
    {
        ClearArea();
        Reference = reference;
        Status = $"Reference: {reference.Name}";
        Changed?.Invoke(new(false, false));
    }

    public bool TryDeleteArea(int x, int y) => Tool == PaintTool.AreaDelete && AreaClick(x, y);
    public bool TryRestoreArea(int x, int y) => Tool == PaintTool.RestoreArea && Reference != null && AreaClick(x, y);

    private bool AreaClick(int x, int y)
    {
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (AreaOriginX == null)
        {
            AreaOriginX = cornerX;
            AreaOriginY = cornerY;
            Status = "Click the opposite point. Double-click it to cancel.";
            Changed?.Invoke(new SessionNotice(false, false));
            return true;
        }

        var originX = AreaOriginX ?? cornerX;
        var originY = AreaOriginY ?? cornerY;
        if (originX == cornerX || originY == cornerY)
        {
            Status = "Click a different point so the area has a width and a height.";
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        ClearArea();

        NoteEdit();
        if (Tool == PaintTool.RestoreArea)
        {
            Reference!.RestoreArea(City, originX, originY, cornerX, cornerY, Scope);
            bool restored = CommitEdit();
            Status = restored ? $"Restored from {Reference.Name}." : "No changes in the selected layers.";
            Changed?.Invoke(new(restored, restored));
            return restored;
        }
        var cut = City.Infrastructure.CutRectangle(originX, originY, cornerX, cornerY);
        cut |= HydroCut.CutRectangle(City.HydroPlants, City.HydroConduits, originX, originY, cornerX, cornerY);
        cut |= City.Gateways.RemoveAll(g => g.X >= Math.Min(originX, cornerX) && g.X <= Math.Max(originX, cornerX)
            && g.Y >= Math.Min(originY, cornerY) && g.Y <= Math.Max(originY, cornerY)) > 0;
        if (cut) City.PruneHighways();
        CommitEdit();
        Status = cut ? "Deleted the infrastructure inside the area." : "Nothing in that area.";
        Changed?.Invoke(new SessionNotice(false, cut));
        return cut;
    }

    /// <summary>Removes the hydro plant under the point, and the conduits that leave it.</summary>
    public bool TryDeleteHydro(float x, float y)
    {
        if (Tool != PaintTool.AreaDelete || !TryHydroAt(x, y, out var plant))
            return false;

        ClearArea();
        NoteEdit();
        City.HydroPlants.RemoveAll(candidate => candidate.X == plant.X && candidate.Y == plant.Y);
        City.HydroConduits.RemoveAll(vertex => vertex.PlantX == plant.X && vertex.PlantY == plant.Y);
        CommitEdit();
        Status = "Deleted the hydro plant.";
        Changed?.Invoke(new SessionNotice(false, true));
        return true;
    }

    /// <summary>Removes the dam. The lake and the wall both identify it.</summary>
    public bool TryDeleteDam(InfrastructureStroke stroke)
    {
        if (Tool != PaintTool.AreaDelete || stroke.Kind != InfrastructureKind.Dam)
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
        Changed?.Invoke(new SessionNotice(false, true));
        return true;
    }

    /// <summary>Removes the straight infrastructure run under the point. A single click only starts a rectangle.</summary>
    public bool TryDeleteRun(int x, int y)
    {
        if (Tool != PaintTool.AreaDelete || !SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (City.Infrastructure.HasRun(cornerX, cornerY))
        {
            ClearArea();
            NoteEdit();
            City.Infrastructure.CutRun(cornerX, cornerY);
            City.PruneHighways();
            CommitEdit();
            Status = "Deleted the line up to the next bend.";
            Changed?.Invoke(new SessionNotice(false, true));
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
        Changed?.Invoke(new SessionNotice(false, true));
        return true;
    }

    internal HighwayPlan ExitPlan() => HighwayPlan.Capture(City, MapParcels.CaptureParcels(City));

    public RailSpec DrawingRail { get; set; } = new(RailMode.Subway, 1);
    public CityGatewayKind DrawingGateway { get; set; } = CityGatewayKind.Seaport;
    public double GatewayCapacity { get; set; } = 1;
    public BlockZoning DrawingZoning { get; set; } = new(ResidentialDensityTier.Detached15, BlockUses.Residential);

    public bool SetRail(InfrastructureLink link)
    {
        NoteEdit();
        City.Infrastructure.SetRail(link, DrawingRail);
        if (!CommitEdit()) return false;
        Status = $"Rail updated · {DrawingRail.Mode} · {DrawingRail.LineCount}×";
        Changed?.Invoke(new(false, true));
        return true;
    }

    public void ApplyGrowthStep(CityDocument next)
    {
        if (ReferenceEquals(City, next)) return;
        EndZoningStroke();
        NoteEdit();
        City.Year = next.Year;
        City.Placements.Clear();
        City.Placements.AddRange(next.Placements);
        City.LandZoning.Clear();
        foreach (var (key, value) in next.LandZoning) City.LandZoning.Add(key, value);
        CommitEdit();
        Changed?.Invoke(new(true, true));
    }

    public bool SetPolicy(CityPolicy policy)
    {
        if (City.Policy == policy) return false;
        EndZoningStroke();
        NoteEdit();
        City.Policy = policy;
        CommitEdit();
        Status = "Metropolitan policy updated.";
        Changed?.Invoke(new(false, true));
        return true;
    }

    public bool TryGateway(float x, float y, bool remove = false, float reach = EditorConstants.InfrastructureCells / 2)
    {
        if (Tool != PaintTool.Gateway && !(remove && Tool == PaintTool.AreaDelete)) return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height || !float.IsFinite(x) || !float.IsFinite(y)) return false;
        if (!SnapBlockCorner((int)MathF.Round(x), (int)MathF.Round(y), out int gx, out int gy)) return false;
        bool depot = !remove && DrawingGateway == CityGatewayKind.RailDepot;
        if (depot && !CityGateway.TrySnapDepot(City, x, y, out gx, out gy))
        {
            SetStatus("Place a Rail Depot on a commuter or freight railway.");
            return false;
        }
        int index = -1;
        float best = reach * reach;
        for (int i = 0; i < City.Gateways.Count; i++)
        {
            var g = City.Gateways[i];
            if (!remove && g.X == gx && g.Y == gy) { index = i; break; }
            float distance = DistanceSquared(x, y, g.X, g.Y);
            if (distance > best) continue;
            best = distance;
            index = i;
        }
        if (remove && index < 0) return false;
        NoteEdit();
        if (remove) City.Gateways.RemoveAt(index);
        else if (index >= 0)
        {
            var old = City.Gateways[index];
            if (depot) old = old with { X = gx, Y = gy };
            City.Gateways[index] = old with { Kind = DrawingGateway, CapacityWeight = GatewayCapacity,
                Name = old.Name == old.Kind.ToString() ? DrawingGateway.ToString() : old.Name };
        }
        else City.Gateways.Add(new(DrawingGateway.ToString(), DrawingGateway, gx, gy, GatewayCapacity));
        if (!CommitEdit()) return false;
        Status = remove ? "Removed gateway." : $"Gateway · {DrawingGateway} · {GatewayCapacity:0.##}×";
        Changed?.Invoke(new(false, true));
        return true;
    }

    private bool _zoningStroke;
    public void BeginZoningStroke() => _zoningStroke = Tool == PaintTool.Zoning;
    public void EndZoningStroke()
    {
        if (!_zoningStroke) return;
        _zoningStroke = false;
        CommitEdit();
    }

    public bool TryPaintZoning(int x, int y, bool clear = false)
    {
        if (Tool != PaintTool.Zoning || !TryCityBlockOrigin(x, y, out int ox, out int oy)) return false;
        BlockZoning? zoning = clear ? null : DrawingZoning;
        const int size = EditorConstants.BlockCells;
        bool changed = false;
        var occupied = new HashSet<(int, int)>();
        for (int i = 0; i < City.Placements.Count; i++)
        {
            var p = City.Placements[i];
            if (!StampBrush.Contains(p.X / size - ox / size, p.Y / size - oy / size, Brush, BrushSize)) continue;
            occupied.Add((p.X / size, p.Y / size));
            if (p.Zoning == zoning) continue;
            if (!changed) NoteEdit();
            City.Placements[i] = p with { Zoning = zoning };
            changed = true;
        }
        StampBrush.Collect(ox, oy, City.Width, City.Height, Brush, BrushSize, _brushCells);
        foreach (var cell in _brushCells)
        {
            var key = (cell.X / size, cell.Y / size);
            if (occupied.Contains(key) || !City.IsLand(key.Item1, key.Item2)) continue;
            if (City.LandZoning.TryGetValue(key, out var old) ? old == zoning : clear) continue;
            if (!changed) NoteEdit();
            if (clear) City.LandZoning.Remove(key);
            else City.LandZoning[key] = DrawingZoning;
            changed = true;
        }
        if (!changed) return false;
        if (!_zoningStroke) CommitEdit();
        Status = clear ? "Cleared zoning." : "Updated zoning.";
        Changed?.Invoke(new(false, true));
        return true;
    }

    public int DrawingStreetLanes { get; set; } = PerimeterRoad.DefaultLanes;

    internal bool SetPerimeterLanes(PerimeterRoad edge, int lanes)
    {
        if (lanes is < 1 or > 4 || edge.Lanes == lanes) return false;
        var edges = PerimeterRoad.Edges(MapParcels.CaptureParcels(City), City.PerimeterRoads);
        int i = edges.IndexOf(edge);
        if (i < 0) return false;
        NoteEdit();
        edges[i] = edge with { Lanes = lanes };
        PerimeterRoad.Store(City.PerimeterRoads, edges);
        CommitEdit();
        Status = $"{PerimeterRoad.Name(lanes)} · {PerimeterRoad.LaneCount(lanes)} each way.";
        Changed?.Invoke(new SessionNotice(false, true));
        return true;
    }

    internal bool SetSurfaceLanes(InfrastructureLink link)
    {
        if (link.Kind!=InfrastructureKind.SurfaceRoad) return false;
        NoteEdit();
        bool changed=City.Infrastructure.SetLanes(link,new(DrawingStreetLanes,DrawingStreetLanes));
        CommitEdit();
        if (changed)
        {
            Status = $"Surface road · {PerimeterRoad.LaneCount(DrawingStreetLanes)} each way.";
            Changed?.Invoke(new SessionNotice(false, true));
        }
        return changed;
    }

    public HighwayLanes DrawingLanes { get; private set; } = HighwayLanes.Standard;

    public void SetDrawingLanes(HighwayLanes lanes)
    {
        if (!lanes.Valid) return;
        DrawingLanes = lanes;
        Status = $"Next highway section • {lanes.Forward} lanes along trace, {lanes.Reverse} returning.";
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public bool SetHighwayLanes(InfrastructureLink link, HighwayLanes lanes)
    {
        if (!lanes.Valid || link.Kind != InfrastructureKind.Highway) return false;
        NoteEdit();
        bool changed = City.Infrastructure.SetLanes(link, lanes);
        CommitEdit();
        if (changed) HighwayNotice($"Highway updated. {lanes.Forward} / {lanes.Reverse} lanes.");
        return changed;
    }

    private void HighwayNotice(string message)
    {
        Status = message;
        Changed?.Invoke(new SessionNotice(false, true));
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
        CommitEdit();
        HighwayNotice(turns.Length == 0 ? "Grade-separated highways." : $"Interchange saved with {turns.Length} connectors.");
        return true;
    }

    public void UseInfrastructure(InfrastructureKind kind)
    {
        PlacingInfrastructure = kind;
        if (Tool == PaintTool.Infrastructure)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false));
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
        Changed?.Invoke(new SessionNotice(false, false));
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
            Changed?.Invoke(new SessionNotice(false, false));
            return;
        }

        if (_waterArmed)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false));
            return;
        }

        if (_openTrace.Count > 0)
        {
            var last = _openTrace[^1];
            _openTrace.RemoveAt(_openTrace.Count - 1);
            TraceOriginX = last.X0;
            TraceOriginY = last.Y0;
            Status = "Removed the last corner.";
            Changed?.Invoke(new SessionNotice(false, false));
            return;
        }

        if (HasHydroOrigin && !HasTraceOrigin && !HasDamOrigin)
        {
            ClearTrace();
            Status = InfrastructurePrompt();
            Changed?.Invoke(new SessionNotice(false, false));
            return;
        }

        if (!HasTraceOrigin && !HasDamOrigin)
            return;
        ClearTrace();
        Status = InfrastructurePrompt();
        Changed?.Invoke(new SessionNotice(false, false));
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
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        NoteEdit();
        foreach (var span in _openTrace)
            City.Infrastructure.TryConnect(span);
        foreach (var stroke in _waterTrace)
            City.Infrastructure.TryConnectWater(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1);
        ClearTrace();
        CommitEdit();
        Status = $"Finished the {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}.";
        Changed?.Invoke(new SessionNotice(false, true));
        return true;
    }

    public bool TryHydroFootprint(float x, float y, out int originX, out int originY)
    {
        var step = EditorConstants.InfrastructureCells;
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
        if (City.Width != EditorConstants.DefaultCitySize || City.Height != EditorConstants.DefaultCitySize)
            return true;
        return RiverCourse.CrossesBlock(
            originX / EditorConstants.BlockCells,
            originY / EditorConstants.BlockCells,
            EditorConstants.MapBlocks);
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
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Conduit)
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
            Changed?.Invoke(new SessionNotice(false, false));
            return true;
        }

        if (TryExtendConduit(x, y, conduitReach))
            return true;

        if (!TryHydroFootprint(x, y, out var originX, out var originY))
        {
            var step = EditorConstants.InfrastructureCells;
            var cellX = (int)MathF.Floor(x / step) * step;
            var cellY = (int)MathF.Floor(y / step) * step;
            var onMap = cellX >= 0 && cellY >= 0 && cellX + step <= City.Width && cellY + step <= City.Height;
            Status = onMap && !City.HydroPlants.Exists(plant => plant.X == cellX && plant.Y == cellY)
                ? "A hydro plant has to sit on a block a river runs through."
                : "That powerplant does not fit on the map.";
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        NoteEdit();
        City.HydroPlants.Add(new HydroPlant(originX, originY, 0f));
        CommitEdit();
        Status = "Placed a hydro powerplant. Click it to run a conduit to a dam.";
        Changed?.Invoke(new SessionNotice(false, true));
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
        Changed?.Invoke(new SessionNotice(false, true));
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
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        _openTrace.Add(span);
        TraceOriginX = span.X1;
        TraceOriginY = span.Y1;
        Status = "Conduit. Click the next point, or double-click to finish.";
        Changed?.Invoke(new SessionNotice(false, false));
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
        Changed?.Invoke(new SessionNotice(false, false));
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
        Changed?.Invoke(new SessionNotice(false, true));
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
        Changed?.Invoke(new SessionNotice(false, true));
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
        Changed?.Invoke(new SessionNotice(false, true));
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

            lines = [$"Length {FormatLength(length * EditorConstants.CellSizeMeters)}"];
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

    public bool TryInspectStroke(InfrastructureStroke stroke, out string title, out string[] lines, out int damFrom, out int damTo, out string? damName,
        bool rememberMeasurements = true)
    {
        title = CityPlan.Label(stroke.Kind);
        damFrom = -1;
        damTo = -1;
        damName = null;
        var meters = MathF.Sqrt(MathF.Pow(stroke.X1 - stroke.X0, 2) + MathF.Pow(stroke.Y1 - stroke.Y0, 2)) * EditorConstants.CellSizeMeters;
        if (stroke.Kind == InfrastructureKind.Railway && TryEdge(stroke, out var track))
        {
            var rail = RailSpec.Normalize(track.Rail);
            title = rail.Mode switch
            {
                RailMode.LightRail => "Light rail", RailMode.CommuterRail => "Commuter rail",
                RailMode.FreightRail => "Freight rail", _ => "Subway"
            };
            lines = [$"Length {FormatLength(meters)}", $"Service capacity {rail.LineCount}×"];
            return true;
        }
        if (stroke.Kind == InfrastructureKind.SurfaceRoad && TryEdge(stroke, out var street))
        {
            int lanes=(street.Lanes ?? SurfaceRoad.Default).Forward;
            lines=[$"{FormatLength(meters)}  ·  {EditorDefaults.Roads.BoulevardSpeedKmh} km/h",
                $"{PerimeterRoad.LaneCount(lanes)} each way"];
            return true;
        }
        if (stroke.Kind == InfrastructureKind.Highway && TryEdge(stroke, out var highway))
        {
            var profile = highway.Lanes ?? HighwayLanes.Standard;
            int arm = HighwayTurn.Arm(stroke.X1-stroke.X0,stroke.Y1-stroke.Y0);
            string Capacity(int heading,int n) =>
                $"{HighwayTurn.Arrow(heading)}  {n} lanes";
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
            var measured = Reservoir.Facts(altitudes, stroke);
            height = measured.HeightMeters;
            volume = measured.VolumeCubicMeters;
            if (rememberMeasurements)
            {
                NoteEdit();
                var stored = City.Infrastructure.RememberDam(edge.From, edge.To, height.Value, volume.Value);
                CommitEdit();
                if (stored)
                    Changed?.Invoke(new SessionNotice(false, true));
            }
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
        City.Width == EditorConstants.DefaultCitySize && City.Height == EditorConstants.DefaultCitySize;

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
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Dam)
            return false;
        if (x < 0 || y < 0 || x > City.Width || y > City.Height)
            return false;

        var grid = City.HalfBlockAltitudes;
        if (DamOriginX is not float originX || DamOriginY is not float originY)
        {
            if (grid == null || !grid.TrySample(x, y, out var meters))
            {
                Status = "No terrain altitude here.";
                Changed?.Invoke(new SessionNotice(false, false));
                return false;
            }

            if (meters <= 0f)
            {
                Status = "That point is underwater.";
                Changed?.Invoke(new SessionNotice(false, false));
                return false;
            }

            DamOriginX = x;
            DamOriginY = y;
            Status = "Aim toward the other side. The far end is the nearest return to this altitude, within 4 km.";
            Changed?.Invoke(new SessionNotice(false, false));
            return true;
        }

        if (!TryPreviewDam(x, y, out var endX, out var endY))
        {
            Status = "No point at the same altitude within 4 km.";
            Changed?.Invoke(new SessionNotice(false, false));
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
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        ClearTrace();
        CommitEdit();
        Status = "Placed a dam.";
        Changed?.Invoke(new SessionNotice(false, true));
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
            TraceLanes, PlacingInfrastructure == InfrastructureKind.Railway ? DrawingRail : null);
        return true;
    }

    public bool TryTraceInfrastructure(int x, int y)
    {
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure == InfrastructureKind.Dam)
            return false;
        if (!SnapBlockCorner(x, y, out var cornerX, out var cornerY))
            return false;

        if (TraceOriginX == null)
        {
            TraceOriginX = cornerX;
            TraceOriginY = cornerY;
            Status = $"Click the next point for the {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}.";
            Changed?.Invoke(new SessionNotice(false, false));
            return true;
        }

        var originX = TraceOriginX ?? cornerX;
        var originY = TraceOriginY ?? cornerY;
        var (endX, endY) = ProjectBlocks(originX, originY, cornerX, cornerY);
        if (endX == originX && endY == originY)
        {
            Status = "Click a different point.";
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        var span = new InfrastructureSpan(PlacingInfrastructure, originX, originY, endX, endY,
            TraceLanes, PlacingInfrastructure == InfrastructureKind.Railway ? DrawingRail : null);
        if (PlacingInfrastructure==InfrastructureKind.SurfaceRoad)
        {
            var road=new InfrastructureLink(span.Kind,originX,originY,endX,endY,span.Lanes);
            var error=SurfaceRoad.Check(road,City);
            if (error!=null) { SetStatus(error); return false; }
            if (_openTrace.Any(t=>SurfaceRoad.Overlaps(road,new(t.Kind,t.X0,t.Y0,t.X1,t.Y1))))
            {
                SetStatus("A road already covers part of that stretch.");
                return false;
            }
        }
        if (City.Infrastructure.HasStretch(span) || _openTrace.Any(existing => existing.SameStretch(span)))
        {
            Status = "That stretch is already there.";
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        _openTrace.Add(span);
        TraceOriginX = endX;
        TraceOriginY = endY;
        Status = $"Traced {CityPlan.Label(PlacingInfrastructure).ToLowerInvariant()}. Double-click to finish.";
        Changed?.Invoke(new SessionNotice(false, false));
        return true;
    }

    /// <summary>
    /// Adds an aqueduct corner. <paramref name="onDam"/> is a point already on a dam, and it can start or end the line.
    /// Ending on a dam commits the line.
    /// </summary>
    public bool TryTraceAqueduct(float x, float y, bool onDam)
    {
        if (Tool != PaintTool.Infrastructure || PlacingInfrastructure != InfrastructureKind.Aqueduct)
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
            Changed?.Invoke(new SessionNotice(false, false));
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
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        var stroke = new InfrastructureStroke(InfrastructureKind.Aqueduct, _waterX, _waterY, endX, endY);
        if (_waterTrace.Exists(existing => SameWater(existing, stroke))
            || City.Infrastructure.Strokes(InfrastructureKind.Aqueduct).Any(existing => SameWater(existing, stroke)))
        {
            Status = "That stretch is already there.";
            Changed?.Invoke(new SessionNotice(false, false));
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
        Changed?.Invoke(new SessionNotice(false, false));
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
        if (City.Width < EditorConstants.InfrastructureCells || City.Height < EditorConstants.InfrastructureCells)
            return false;
        var step = EditorConstants.InfrastructureCells;
        var blockX = Math.Clamp((int)Math.Round(x / (double)step), 0, City.Width / step);
        var blockY = Math.Clamp((int)Math.Round(y / (double)step), 0, City.Height / step);
        cornerX = blockX * step;
        cornerY = blockY * step;
        return true;
    }

    private static (int X, int Y) ProjectBlocks(int originX, int originY, int targetX, int targetY)
    {
        var step = EditorConstants.InfrastructureCells;
        var projected = RoadStroke.Project(originX / step, originY / step, targetX / step, targetY / step);
        return (projected.X * step, projected.Y * step);
    }

    public void UseMeasure()
    {
        var already = Tool == PaintTool.Measure;
        SetTool(PaintTool.Measure);
        if (!already)
            return;
        Status = MeasurePrompt();
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public void CancelMeasure()
    {
        ClearMeasure();
        if (Tool == PaintTool.Measure)
            Status = MeasurePrompt();
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public bool TryPreviewMeasure(int mouseX, int mouseY, out MeasureSegment segment)
    {
        segment = default;
        if (Tool != PaintTool.Measure || MeasureOriginX is not int originX || MeasureOriginY is not int originY)
            return false;
        if (!SnapBlockCorner(mouseX, mouseY, out var endX, out var endY))
            return false;
        if (endX == originX && endY == originY)
            return false;
        segment = new MeasureSegment(originX, originY, endX, endY);
        return true;
    }

    public bool TryMeasureClick(int x, int y)
    {
        if (Tool != PaintTool.Measure || !SnapBlockCorner(x, y, out var pointX, out var pointY))
            return false;

        if (MeasureOriginX == null)
        {
            MeasureOriginX = pointX;
            MeasureOriginY = pointY;
            MeasureLine = null;
            Status = "Click the other point.";
            Changed?.Invoke(new SessionNotice(false, false));
            return true;
        }

        var originX = MeasureOriginX ?? pointX;
        var originY = MeasureOriginY ?? pointY;
        var endX = pointX;
        var endY = pointY;
        MeasureOriginX = null;
        MeasureOriginY = null;
        if (endX == originX && endY == originY)
        {
            Status = "Click a different corner.";
            Changed?.Invoke(new SessionNotice(false, false));
            return false;
        }

        MeasureLine = new MeasureSegment(originX, originY, endX, endY);
        Status = MeasureLine.Value.Label;
        Changed?.Invoke(new SessionNotice(false, false));
        return true;
    }

    private void ClearMeasure()
    {
        MeasureOriginX = null;
        MeasureOriginY = null;
        MeasureLine = null;
    }

    private static string MeasurePrompt() => "Measure. Click a point on the half-block grid.";

    public void UseStamp() => SetTool(PaintTool.Stamp);

    public void SetBrush(StampBrushShape shape, int size)
    {
        size = StampBrush.ClampSize(size);
        if (Brush == shape && BrushSize == size)
            return;
        Brush = shape;
        BrushSize = size;
        Changed?.Invoke(new SessionNotice(false, false));
    }

    public bool TryCityBlockOrigin(int x, int y, out int originX, out int originY)
    {
        originX = 0;
        originY = 0;
        var step = EditorConstants.BlockCells;
        if (City.Width < step || City.Height < step)
            return false;
        if (x < 0 || y < 0 || x >= City.Width || y >= City.Height)
            return false;
        originX = Math.Min(x / step, City.Width / step - 1) * step;
        originY = Math.Min(y / step, City.Height / step - 1) * step;
        return true;
    }

    public bool TryUndo()
    {
        EndZoningStroke();
        if (!_history.TryUndo(City, out var memento))
        {
            SetStatus("Nothing to undo.");
            return false;
        }

        ApplyMemento(memento);
        Status = "Undone.";
        Changed?.Invoke(new SessionNotice(true, true));
        return true;
    }

    public bool TryRedo()
    {
        EndZoningStroke();
        if (!_history.TryRedo(City, out var memento))
        {
            SetStatus("Nothing to redo.");
            return false;
        }

        ApplyMemento(memento);
        Status = "Redone.";
        Changed?.Invoke(new SessionNotice(true, true));
        return true;
    }

    private void NoteEdit() => _history.NoteBefore(City);

    private bool CommitEdit() => _history.Commit(City);

    private void ApplyMemento(EditHistory.Memento memento)
    {
        City.Placements.Clear();
        City.Placements.AddRange(memento.City);
        City.Year = memento.Year;
        City.LandZoning.Clear();
        foreach (var (key, value) in memento.LandZoning) City.LandZoning.Add(key, value);
        City.Policy = memento.Policy;
        City.Gateways.Clear();
        City.Gateways.AddRange(memento.Gateways);
        City.Infrastructure.Restore(memento.InfrastructureNodes, memento.InfrastructureEdges);
        City.HighwayJunctions.Clear();
        City.HighwayJunctions.AddRange(memento.Junctions);
        City.PerimeterRoads.Clear();
        City.PerimeterRoads.AddRange(memento.PerimeterRoads);
        City.HydroPlants.Clear();
        City.HydroPlants.AddRange(memento.HydroPlants);
        City.HydroConduits.Clear();
        City.HydroConduits.AddRange(memento.HydroConduits);
    }

    public bool TryStamp(int x, int y)
    {
        if (Tool != PaintTool.Stamp || !TryCityBlockOrigin(x, y, out var originX, out var originY))
            return false;
        NoteEdit();
        StampBrush.Collect(originX, originY, City.Width, City.Height, Brush, BrushSize, _brushCells);
        var placed = 0;
        string? error = null;
        foreach (var cell in _brushCells)
        {
            if (StampRules.TryPlaceIntoCity(City, cell.X, cell.Y, out error))
                placed++;
        }

        bool changed = CommitEdit();
        if (placed == 0)
        {
            SetStatus(error ?? "Can't place that block there.");
            return false;
        }

        if (!changed)
        {
            SetStatus("The blocks are already in place.");
            return true;
        }

        Status = placed == 1 ? "Placed a block on the map." : $"Placed {placed} blocks on the map.";
        Changed?.Invoke(new SessionNotice(true, true));
        return true;
    }

    public bool TryRemoveCityBlock(int x, int y)
    {
        if (Tool != PaintTool.Stamp)
            return false;
        NoteEdit();
        var removed = 0;
        var deleted = new List<Placement>();
        if (TryCityBlockOrigin(x, y, out var originX, out var originY))
        {
            StampBrush.Collect(originX, originY, City.Width, City.Height, Brush, BrushSize, _brushCells);
            foreach (var cell in _brushCells)
            {
                if (City.RemoveAt(cell.X, cell.Y, deleted))
                    removed++;
            }
        }
        else if (City.RemoveAt(x, y, deleted))
        {
            removed = 1;
        }

        if (removed > 0) City.PrunePerimeterRoads(deleted);
        CommitEdit();
        Status = removed switch
        {
            0 => "No block there.",
            1 => "Removed a block from the map.",
            _ => $"Removed {removed} blocks from the map.",
        };
        if (removed > 0)
            Changed?.Invoke(new SessionNotice(true, true));
        return removed > 0;
    }
}
