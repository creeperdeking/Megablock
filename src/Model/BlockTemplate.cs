namespace Megablock;

/// <summary>
/// A reusable block. Cells are the painted grid. Children are stamped templates,
/// stored as references so a megablock stays a grid of smaller blocks.
/// </summary>
public sealed class BlockTemplate
{
    private readonly List<Placement> _children = new();
    private readonly List<RoadLine> _roads = new();
    private RoadNetwork _network = RoadNetwork.Empty;
    private readonly List<SurveyLine> _surveys = new();
    private readonly List<ZoneMark> _zones = new();
    private bool[]? _zoning;
    private ZoneLayout? _layout;
    private FilledZone[]? _heldZones;
    private ZoneLayout? _heldLayout;

    public BlockTemplate(string id, string name, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Block id is required.", nameof(id));
        if (width < 1 || height < 1 || width > SimConstants.MaxTemplateSize || height > SimConstants.MaxTemplateSize)
            throw new ArgumentOutOfRangeException(nameof(width), "Block size is out of range.");

        Id = id;
        Name = string.IsNullOrWhiteSpace(name) ? "Block" : name.Trim();
        Width = width;
        Height = height;
        Cells = new Cell[width * height];
        Revision = 1;
        EnsureBorder();
    }

    public string Id { get; }
    public string Name { get; set; }

    /// <summary>How new edits on this block are mirrored. It does not rewrite what is already drawn.</summary>
    public MirrorMode Mirror { get; set; } = MirrorMode.Four;

    /// <summary>48 m. A cell is 3 m, so a new block's marks are 16 cells apart.</summary>
    public const int DefaultRulerSpacing = 16;

    /// <summary>Gap between marks on the top ruler, in cells. Marks stay on cell corners.</summary>
    public int RulerSpacing { get; private set; } = DefaultRulerSpacing;

    /// <summary>Gap between marks on the left ruler, in cells.</summary>
    public int RulerSpacingY { get; private set; } = DefaultRulerSpacing;

    /// <summary>Cell corner where the top ruler's marks start.</summary>
    public int RulerOriginX { get; private set; }

    /// <summary>Cell corner where the left ruler's marks start.</summary>
    public int RulerOriginY { get; private set; }

    public int Width { get; }
    public int Height { get; }
    public Cell[] Cells { get; }
    public IReadOnlyList<Placement> Children => _children;

    /// <summary>
    /// Lines between cell corners. Thickness is metres, independent of the cell size.
    /// </summary>
    public IReadOnlyList<RoadLine> Roads => _roads;

    /// <summary>Nodes and edges of the roads. Outside nodes lie on the block boundary.</summary>
    public RoadNetwork Network => _network;

    public IReadOnlyList<SurveyLine> Surveys => _surveys;

    public IReadOnlyList<ZoneMark> Zones => _zones;

    public ZoneLayout ZoneLayout => _layout ??= ZoneGeometry.Build(Width, Height, _roads, _surveys);

    /// <summary>
    /// Cell corners on the block boundary where a road meets the outside.
    /// </summary>
    public IReadOnlyList<GridCell> Entries
    {
        get
        {
            var entries = new List<GridCell>();
            var seen = new HashSet<GridCell>();
            foreach (var road in _roads)
            {
                Consider(road.X0, road.Y0);
                Consider(road.X1, road.Y1);
            }

            return entries;

            void Consider(int x, int y)
            {
                if ((x == 0 || y == 0 || x == Width || y == Height) && seen.Add(new GridCell(x, y)))
                    entries.Add(new GridCell(x, y));
            }
        }
    }
    public int Revision { get; private set; }
    public TemplateStats Stats { get; private set; } = TemplateStats.Zero;

    public bool SetRuler(int spacingX, int spacingY, int originX, int originY)
    {
        spacingX = Math.Clamp(spacingX, 1, 1024);
        spacingY = Math.Clamp(spacingY, 1, 1024);
        originX = Mod(originX, spacingX);
        originY = Mod(originY, spacingY);
        if (spacingX == RulerSpacing && spacingY == RulerSpacingY && originX == RulerOriginX && originY == RulerOriginY)
            return false;
        RulerSpacing = spacingX;
        RulerSpacingY = spacingY;
        RulerOriginX = originX;
        RulerOriginY = originY;
        return true;
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public bool InMargin(int x, int y) =>
        RoadStroke.IsEntryCell(x, y, Width, Height);

    public bool HasEntry(int x, int y) => Entries.Contains(new GridCell(x, y));

    public bool AddRoad(RoadLine line)
    {
        var combined = new List<RoadLine>(_roads.Count + 1);
        combined.AddRange(_roads);
        combined.Add(line.Ordered());
        var next = Prepared(combined);
        if (SameRoads(next, _roads))
            return false;
        HoldZones();
        ApplyPrepared(next);
        _zoning = null;
        _layout = null;
        Revision++;
        return true;
    }

    public bool AddSurvey(SurveyLine line)
    {
        var ordered = line.Ordered();
        if (ordered.X0 == ordered.X1 && ordered.Y0 == ordered.Y1)
            return false;
        if (_surveys.Any(existing => existing.Key == ordered.Key))
            return false;
        HoldZones();
        _surveys.Add(ordered);
        _layout = null;
        Revision++;
        return true;
    }

    public bool RemoveSurvey(SurveyLine line)
    {
        var key = line.Key;
        var index = _surveys.FindIndex(existing => existing.Key == key);
        if (index < 0)
            return false;
        HoldZones();
        _surveys.RemoveAt(index);
        _layout = null;
        Revision++;
        return true;
    }

    public void PruneSurveys()
    {
        var next = SurveyGeometry.SplitByRoads(_surveys, _roads, Width, Height, Mirror);
        if (next.Count == _surveys.Count && next.All(line => _surveys.Any(existing => existing.Key == line.Key)))
            return;
        HoldZones();
        _surveys.Clear();
        _surveys.AddRange(next);
        _layout = null;
        Revision++;
    }

    public bool RemoveRoad(RoadLine line)
    {
        if (RoadGeometry.IsBorder(line, Width, Height))
            return false;
        var key = RoadGeometry.Key(line);
        var index = _roads.FindIndex(road => RoadGeometry.Key(road) == key);
        if (index < 0)
            return false;
        HoldZones();
        var remaining = new List<RoadLine>(_roads.Count - 1);
        for (var i = 0; i < _roads.Count; i++)
        {
            if (i != index)
                remaining.Add(_roads[i]);
        }

        ApplyPrepared(Prepared(remaining));
        Revision++;
        return true;
    }

    public void AddZoneMark(float x, float y, BuildingUse use, byte floors, string? zoneId = null, float peoplePerSquareMeter = 0f, float jobsPerSquareMeter = 0f)
    {
        if (!float.IsFinite(peoplePerSquareMeter) || peoplePerSquareMeter < 0f)
            peoplePerSquareMeter = 0f;
        if (!float.IsFinite(jobsPerSquareMeter) || jobsPerSquareMeter < 0f)
            jobsPerSquareMeter = 0f;
        _zones.Add(new ZoneMark(
            x,
            y,
            use,
            Math.Clamp(floors, (byte)1, (byte)SimConstants.MaxBuildingFloors),
            string.IsNullOrWhiteSpace(zoneId) ? null : zoneId,
            peoplePerSquareMeter,
            jobsPerSquareMeter));
        Revision++;
    }

    /// <summary>
    /// Copies each saved zone's people per square metre onto the fills that use it.
    /// A fill saved before zones carried an id takes the only saved zone with the same use and floor count.
    /// </summary>
    internal bool ApplyZonePopulation(IReadOnlyList<SavedZone> zones)
    {
        var byId = new Dictionary<string, SavedZone>(StringComparer.Ordinal);
        foreach (var zone in zones)
            byId[zone.Id] = zone;

        var changed = false;
        for (var i = 0; i < _zones.Count; i++)
        {
            var mark = _zones[i];
            if (!ZonePopulation.TryDesign(mark, byId, zones, out var id, out var design))
                continue;
            var next = new ZoneMark(
                mark.X,
                mark.Y,
                design.Use,
                (byte)Math.Clamp(design.MaxFloors, 1, SimConstants.MaxBuildingFloors),
                id,
                design.PeoplePerSquareMeter,
                design.JobsPerSquareMeter);
            if (next == mark)
                continue;
            _zones[i] = next;
            changed = true;
        }

        if (changed)
            Revision++;
        return changed;
    }

    public bool RemoveZonesAt(IReadOnlyCollection<int> faceIndexes)
    {
        var layout = ZoneLayout;
        var removed = _zones.RemoveAll(mark => faceIndexes.Contains(layout.HitIndex(mark.X, mark.Y)));
        if (removed == 0)
            return false;
        Revision++;
        return true;
    }

    public bool ZoneCovers(float x, float y) =>
        FilledZones().Any(zone => zone.Face.Contains(x, y));

    public IReadOnlyList<FilledZone> FilledZones()
    {
        var layout = ZoneLayout;
        var byFace = new Dictionary<int, ZoneMark>();
        foreach (var mark in _zones)
        {
            var index = layout.HitIndex(mark.X, mark.Y);
            if (index >= 0)
                byFace[index] = mark;
        }

        return byFace.Select(pair =>
        {
            var face = layout.Faces[pair.Key];
            var surface = ZoneSurface.Measure(face, _network);
            return new FilledZone(
                face,
                pair.Value.Use,
                pair.Value.Floors,
                surface.NodeAreaM2,
                surface.RealAreaM2,
                surface.Roads,
                surface.Intersections,
                pair.Value.ZoneId,
                pair.Value.PeoplePerSquareMeter,
                pair.Value.JobsPerSquareMeter);
        }).ToArray();
    }

    internal void ReflectZones()
    {
        var layout = ZoneGeometry.Build(Width, Height, _roads, _surveys);
        _layout = layout;
        if (_heldZones != null && _heldLayout != null)
        {
            var held = _heldZones;
            var previous = _heldLayout;
            var fresh = _zones.Where(mark => !held.Any(zone => zone.Face.Contains(mark.X, mark.Y))).ToArray();
            _heldZones = null;
            _heldLayout = null;
            _zones.Clear();
            CarrySplitZones(layout, previous, held);
            SnapFresh(layout, fresh);
            return;
        }

        _heldZones = null;
        _heldLayout = null;
        SnapZones(layout);
    }

    /// <summary>
    /// Remember the filled faces before a road or surveyor line changes their outline.
    /// </summary>
    private void HoldZones()
    {
        if (_heldZones != null)
            return;
        _heldLayout = ZoneLayout;
        _heldZones = FilledZones().ToArray();
    }

    /// <summary>
    /// A new face keeps a fill when it stays inside fills of that same zone.
    /// Removing a surveyor line between two of those fills joins them.
    /// Land that was empty, or a different zone, stays empty, so deleting the road between them cannot leave a fragment behind.
    /// </summary>
    private void CarrySplitZones(ZoneLayout layout, ZoneLayout previous, FilledZone[] held)
    {
        if (held.Length == 0)
            return;
        for (var i = 0; i < layout.Faces.Count; i++)
        {
            var face = layout.Faces[i];
            var seed = -1;
            for (var old = 0; old < held.Length; old++)
            {
                if (!held[old].Face.Contains(face.Sample.X, face.Sample.Y))
                    continue;
                seed = old;
                break;
            }

            if (seed < 0 || Spills(face, held, seed, previous))
                continue;
            var kept = held[seed];
            _zones.Add(new ZoneMark(face.Sample.X, face.Sample.Y, kept.Use, kept.Floors, kept.ZoneId, kept.PeoplePerSquareMeter, kept.JobsPerSquareMeter));
        }
    }

    private static bool SameZone(FilledZone a, FilledZone b) =>
        a.Use == b.Use
        && a.Floors == b.Floors
        && string.Equals(a.ZoneId, b.ZoneId, StringComparison.Ordinal);

    private static bool Spills(ZoneFace face, FilledZone[] held, int seed, ZoneLayout previous)
    {
        var outer = face.Outer;
        for (var i = 0; i < outer.Length; i++)
        {
            var next = outer[(i + 1) % outer.Length];
            if (Spills(outer[i].X, outer[i].Y, held, seed, previous))
                return true;
            if (Spills((outer[i].X + next.X) * 0.5f, (outer[i].Y + next.Y) * 0.5f, held, seed, previous))
                return true;
        }

        return false;
    }

    private static bool Spills(float x, float y, FilledZone[] held, int seed, ZoneLayout previous)
    {
        for (var i = 0; i < held.Length; i++)
        {
            if (held[i].Face.Contains(x, y) && (i == seed || SameZone(held[i], held[seed])))
                return false;
        }

        return previous.Hit(x, y) != null;
    }

    private void SnapFresh(ZoneLayout layout, ZoneMark[] fresh)
    {
        var taken = new HashSet<int>();
        foreach (var mark in _zones)
        {
            var index = layout.HitIndex(mark.X, mark.Y);
            if (index >= 0)
                taken.Add(index);
        }

        foreach (var mark in fresh)
        {
            var index = layout.HitIndex(mark.X, mark.Y);
            if (index < 0 || !taken.Add(index))
                continue;
            var sample = layout.Faces[index].Sample;
            _zones.Add(new ZoneMark(sample.X, sample.Y, mark.Use, mark.Floors, mark.ZoneId, mark.PeoplePerSquareMeter, mark.JobsPerSquareMeter));
        }
    }

    private void SnapZones(ZoneLayout layout)
    {
        var kept = new Dictionary<int, ZoneMark>();
        foreach (var mark in _zones)
        {
            var index = layout.HitIndex(mark.X, mark.Y);
            if (index < 0)
                continue;
            var sample = layout.Faces[index].Sample;
            kept[index] = new ZoneMark(sample.X, sample.Y, mark.Use, mark.Floors, mark.ZoneId, mark.PeoplePerSquareMeter, mark.JobsPerSquareMeter);
        }

        _zones.Clear();
        _zones.AddRange(kept.Values);
    }

    public int Index(int x, int y) => y * Width + x;

    public Cell Get(int x, int y) => Cells[Index(x, y)];

    public bool IsZoneable(int x, int y) =>
        InBounds(x, y) && (_zoning ??= ComputeZoning())[Index(x, y)];

    internal void ClearBuildingsWithoutStraightRoadAccess()
    {
        var connected = new bool[Cells.Length];
        RoadGeometry.ConnectBuildings(this, connected);
        for (var i = 0; i < Cells.Length; i++)
        {
            if (Cells[i].Kind == CellKind.Building && !connected[i])
                SetCell(i % Width, i / Width, Cell.Empty);
        }
    }

    private bool[] ComputeZoning()
    {
        var zoning = new bool[Cells.Length];
        RoadGeometry.MarkZoneable(this, zoning);
        return zoning;
    }

    public void SetCell(int x, int y, Cell cell)
    {
        Cells[Index(x, y)] = cell;
        Revision++;
    }

    public void AddChild(Placement placement)
    {
        _children.Add(placement);
        Revision++;
    }

    public void RemoveChildAt(int index)
    {
        _children.RemoveAt(index);
        Revision++;
    }

    public int FindTopChildAt(TemplateLibrary library, int cellX, int cellY)
    {
        for (var i = _children.Count - 1; i >= 0; i--)
        {
            var placement = _children[i];
            var child = library.Find(placement.TemplateId);
            if (child == null)
                continue;
            var (width, height) = BlockSymmetry.OrientedSize(child.Width, child.Height, placement.Symmetry);
            if (cellX >= placement.X && cellY >= placement.Y
                && cellX < placement.X + width
                && cellY < placement.Y + height)
                return i;
        }

        return -1;
    }

    public void ClearCells(int x, int y, int width, int height)
    {
        var changed = false;
        for (var cy = y; cy < y + height; cy++)
        {
            for (var cx = x; cx < x + width; cx++)
            {
                if (!InBounds(cx, cy))
                    continue;
                var index = Index(cx, cy);
                if (Cells[index].Kind == CellKind.Empty)
                    continue;
                Cells[index] = Cell.Empty;
                changed = true;
            }
        }

        if (changed)
            Revision++;
    }

    public void LoadContents(Cell[] cells, IReadOnlyList<Placement> children, IReadOnlyList<RoadLine>? roads = null, IReadOnlyList<ZoneMark>? zones = null, IReadOnlyList<SurveyLine>? surveys = null)
    {
        if (cells.Length != Cells.Length)
            throw new InvalidDataException("Cell count does not match the block size.");

        for (var i = 0; i < cells.Length; i++)
            Cells[i] = cells[i].IsRoad ? Cell.Empty : cells[i];
        _zoning = null;
        _layout = null;
        _heldZones = null;
        _heldLayout = null;
        _children.Clear();
        _children.AddRange(children);
        _roads.Clear();
        if (roads != null)
            _roads.AddRange(roads);
        _network = RoadNetwork.Empty;
        _surveys.Clear();
        if (surveys != null)
            _surveys.AddRange(surveys.Select(line => line.Ordered()));
        _zones.Clear();
        if (zones != null)
            _zones.AddRange(zones);
        EnsureBorder();
        Revision = 1;
    }

    internal bool RestoreContents(string name, Cell[] cells, IReadOnlyList<Placement> children, IReadOnlyList<RoadLine> roads, IReadOnlyList<ZoneMark> zones, IReadOnlyList<SurveyLine> surveys, MirrorMode mirror, int rulerSpacing, int rulerSpacingY, int rulerOriginX, int rulerOriginY)
    {
        if (cells.Length != Cells.Length)
            throw new ArgumentException("Cell count does not match the block size.", nameof(cells));

        var same = Name == name
            && Mirror == mirror
            && RulerSpacing == rulerSpacing
            && RulerSpacingY == rulerSpacingY
            && RulerOriginX == rulerOriginX
            && RulerOriginY == rulerOriginY
            && Cells.AsSpan().SequenceEqual(cells)
            && children.Count == _children.Count
            && roads.Count == _roads.Count
            && zones.Count == _zones.Count
            && surveys.Count == _surveys.Count
            && children.SequenceEqual(_children)
            && roads.SequenceEqual(_roads)
            && zones.SequenceEqual(_zones)
            && surveys.SequenceEqual(_surveys);
        if (same)
            return false;

        Name = name;
        Mirror = mirror;
        RulerSpacing = rulerSpacing < 1 ? DefaultRulerSpacing : rulerSpacing;
        RulerSpacingY = rulerSpacingY < 1 ? DefaultRulerSpacing : rulerSpacingY;
        RulerOriginX = rulerOriginX;
        RulerOriginY = rulerOriginY;
        Array.Copy(cells, Cells, cells.Length);
        _zoning = null;
        _layout = null;
        _heldZones = null;
        _heldLayout = null;
        _children.Clear();
        _children.AddRange(children);
        ApplyPrepared(Prepared(roads));
        _surveys.Clear();
        _surveys.AddRange(surveys);
        _zones.Clear();
        _zones.AddRange(zones);
        Revision++;
        return true;
    }

    internal void ReplaceAll(Cell[] next)
    {
        if (next.Length != Cells.Length)
            throw new ArgumentException("Cell count does not match the block size.", nameof(next));

        var changed = false;
        for (var i = 0; i < Cells.Length; i++)
        {
            if (Cells[i].Equals(next[i]))
                continue;
            Cells[i] = next[i];
            changed = true;
        }

        if (changed)
            Revision++;
    }

    internal void ReplaceRoads(IReadOnlyList<RoadLine> roads)
    {
        var next = Prepared(roads);
        if (SameRoads(next, _roads))
            return;
        HoldZones();
        ApplyPrepared(next);
        Revision++;
    }

    internal void LoadNetwork(RoadNetwork network)
    {
        _network = network;
        _roads.Clear();
        _roads.AddRange(network.ToLines());
        _zoning = null;
        _layout = null;
        EnsureBorder();
        Revision = 1;
    }

    private List<RoadLine> Normalized(IEnumerable<RoadLine> roads)
    {
        if (!BlockSymmetry.Applies(this))
            return RoadGeometry.Coalesce(roads.ToArray()).ToList();

        var live = new List<RoadLine>();
        var frozen = new List<RoadLine>();
        foreach (var road in roads)
        {
            if (!RoadGeometry.IsBorder(road, Width, Height)
                && BlockSymmetry.IsEditableVertex(road.X0, road.Y0, Width)
                && BlockSymmetry.IsEditableVertex(road.X1, road.Y1, Width))
                live.Add(road);
            else
                frozen.Add(road);
        }

        var result = new List<RoadLine>();
        result.AddRange(RoadGeometry.Coalesce(live));
        result.AddRange(RoadGeometry.Coalesce(frozen));
        return result;
    }

    private static int Mod(int value, int spacing)
    {
        var remainder = value % spacing;
        return remainder < 0 ? remainder + spacing : remainder;
    }

    private void EnsureBorder()
    {
        var thickness = SimConstants.TwoLaneThicknessMeters;
        var combined = new List<RoadLine>(_roads.Count + 4);
        combined.AddRange(_roads);
        combined.Add(new RoadLine(0, 0, Width, 0, thickness));
        combined.Add(new RoadLine(0, 0, 0, Height, thickness));
        combined.Add(new RoadLine(Width, 0, Width, Height, thickness));
        combined.Add(new RoadLine(0, Height, Width, Height, thickness));
        var next = Prepared(combined);
        if (NetworkMatches(_roads) && SameRoads(next, _roads))
            return;
        ApplyPrepared(next);
    }

    private List<RoadLine> Prepared(IEnumerable<RoadLine> roads) =>
        RoadGeometry.SplitAtJunctions(Normalized(roads)).ToList();

    private void ApplyPrepared(IReadOnlyList<RoadLine> split)
    {
        _network = RoadNetwork.FromEdges(split, Width, Height);
        _roads.Clear();
        _roads.AddRange(_network.ToLines());
        _zoning = null;
        _layout = null;
    }

    private bool NetworkMatches(IReadOnlyList<RoadLine> roads) =>
        _network.Edges.Count == roads.Count && SameRoads(_network.ToLines(), roads);

    private static bool SameRoads(IReadOnlyList<RoadLine> left, IReadOnlyList<RoadLine> right)
    {
        if (left.Count != right.Count)
            return false;
        var keys = new HashSet<(int, int, int, int, int)>();
        foreach (var road in left)
            keys.Add(RoadGeometry.Key(road));
        foreach (var road in right)
        {
            if (!keys.Contains(RoadGeometry.Key(road)))
                return false;
        }

        return true;
    }

    internal void ApplyStats(TemplateStats stats) => Stats = stats;

    internal void BumpRevision() => Revision++;
}
