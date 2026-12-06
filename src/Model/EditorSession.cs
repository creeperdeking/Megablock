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

    public TemplateLibrary Library { get; } = new();
    public CityDocument City { get; }
    public BlockTemplate? Editing { get; private set; }
    public EditorMode Mode { get; private set; } = EditorMode.Block;
    public MirrorMode Mirror { get; private set; } = MirrorMode.Eight;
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
    public byte BuildingFloors { get; set; } = 5;
    public BuildingUse BuildingUse { get; set; } = BuildingUse.Residential;
    public string Status { get; private set; } = "Paint roads and buildings.";
    public bool StrokeMutated { get; private set; }

    public event Action<SessionNotice>? Changed;

    private readonly EditHistory _history = new();
    private bool _rulerDirty;

    public void SetMirror(MirrorMode mirror)
    {
        if (Mirror == mirror && (Editing == null || Editing.Mirror == mirror))
            return;
        NoteEdit();
        Mirror = mirror;
        if (Editing != null)
            Editing.Mirror = mirror;
        CommitEdit();
        Changed?.Invoke(new SessionNotice(false, false, true, true));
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
        Mirror = template.Mirror;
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
            Mirror = template.Mirror;
        }
    }

    public void SelectLoaded(string id)
    {
        var template = Library.Find(id);
        if (template == null)
            return;
        Editing = template;
        Mode = EditorMode.Block;
        Mirror = template.Mirror;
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
        Mirror = template.Mirror;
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
        name = string.IsNullOrWhiteSpace(name) ? Editing.Name : name.Trim();
        if (name == Editing.Name)
            return;
        EndStroke();
        NoteEdit();
        Editing.Name = name;
        CommitEdit();
        Status = $"Renamed to {name}.";
        Changed?.Invoke(new SessionNotice(true, false, true, true));
    }

    public void SetMode(EditorMode mode)
    {
        if (Mode == mode)
            return;
        CancelRoad();
        ClearMeasure();
        EndStroke();
        Mode = mode;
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
        if (same)
            return;
        EndStroke();
        Tool = tool;
        if (tool == PaintTool.Measure)
            Status = "Measure. Click a cell corner.";
        else if (tool == PaintTool.Survey)
            Status = "Surveyor. Click a corner on a road.";
        else if (tool == PaintTool.Road)
            Status = PlacingRoadName == null
                ? "Choose a road on the right."
                : $"Place {PlacingRoadName}. Click a road to start.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    /// <summary>Selects a saved road design and switches to the road tool.</summary>
    public void UseRoad(SavedRoad road)
    {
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
        CancelRoad();
        ClearMeasure();
        if (Tool == PaintTool.Measure)
        {
            Status = "Measure. Click a cell corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, true));
            return;
        }

        EndStroke();
        Tool = PaintTool.Measure;
        Status = "Measure. Click a cell corner.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
    }

    public void CancelMeasure()
    {
        ClearMeasure();
        if (Tool == PaintTool.Measure)
            Status = "Measure. Click a cell corner.";
        Changed?.Invoke(new SessionNotice(false, false, false, false));
    }

    public bool TryPreviewMeasure(int mouseX, int mouseY, out MeasureSegment segment)
    {
        segment = default;
        if (Tool != PaintTool.Measure || MeasureOriginX is not int originX || MeasureOriginY is not int originY)
            return false;
        var (endX, endY) = RoadStroke.Project(originX, originY, mouseX, mouseY);
        if (!OnMeasureCorner(endX, endY) || (endX == originX && endY == originY))
            return false;
        segment = new MeasureSegment(originX, originY, endX, endY);
        return true;
    }

    public bool TryMeasureClick(int x, int y)
    {
        if (Tool != PaintTool.Measure || !OnMeasureCorner(x, y))
            return false;

        if (MeasureOriginX == null)
        {
            MeasureOriginX = x;
            MeasureOriginY = y;
            MeasureLine = null;
            Status = "Click the other corner.";
            Changed?.Invoke(new SessionNotice(false, false, false, false));
            return true;
        }

        var originX = MeasureOriginX ?? x;
        var originY = MeasureOriginY ?? y;
        var (endX, endY) = RoadStroke.Project(originX, originY, x, y);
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

    private bool OnMeasureCorner(int x, int y)
    {
        if (Mode == EditorMode.City)
            return x >= 0 && y >= 0 && x <= City.Width && y <= City.Height;
        return Editing != null && RoadGeometry.OnVertex(x, y, Editing.Width, Editing.Height);
    }

    public void UseStamp(string id)
    {
        CancelRoad();
        EndStroke();
        if (Library.Find(id) == null)
        {
            SetStatus("Select a block to stamp.");
            return;
        }

        StampTemplateId = id;
        Tool = PaintTool.Stamp;
        Status = $"Stamping {Library.Find(id)!.Name}. Click the grid to place it.";
        Changed?.Invoke(new SessionNotice(false, false, false, true));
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
            if (RoadGeometry.TrySnapToCenterline(Editing.Roads, x, y, out var snapX, out var snapY))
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
            SetStatus("Click the other end. On a road, it snaps to the centerline.");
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
            SetStatus(Mirror == MirrorMode.Four
                ? "Keep that edit inside one quadrant. It is mirrored to the other three."
                : WedgeStatus);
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
            return StampOntoCity(x, y);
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
        Editing = memento.EditingId == null ? null : Library.Find(memento.EditingId);
        if (Editing != null)
            Mirror = Editing.Mirror;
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

    private enum RoadFit { Ready, Empty, Wedge }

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
            return RoadFit.Ready;
        }

        if (!BlockSymmetry.TryClipToSector(originX, originY, clipX, clipY, Editing.Width, Mirror, out clipX, out clipY))
            return RoadFit.Wedge;
        line = RoadGeometry.Canonical(new RoadLine(originX, originY, clipX, clipY, thickness, PlacingDesign), Editing.Width, Mirror);
        return InStoredSector(line) ? RoadFit.Ready : RoadFit.Wedge;
    }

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
            Editing.AddZoneMark(x, y, BuildingUse, BuildingFloors);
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
            Editing.AddZoneMark(sample.X, sample.Y, BuildingUse, BuildingFloors);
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
        if (!StampRules.TryPlaceIntoCity(City, Library, StampTemplateId!, x, y, out var error))
        {
            SetStatus(error ?? "Can't stamp there.");
            return false;
        }

        Status = "Placed a block in the city.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }

    private bool TryRemoveCityPlacement(int x, int y)
    {
        if (!StampRules.TryRemoveTop(City.Placements, Library, x, y, out _))
            return false;
        Status = "Removed a city block.";
        Changed?.Invoke(new SessionNotice(false, true, true, false));
        return true;
    }
}
