namespace Megablock;

/// <summary>
/// Undo and redo for committed edits. A snapshot is taken before a gesture
/// and stored when that gesture changes the document.
/// </summary>
public sealed class EditHistory
{
    private const int Limit = 64;
    private readonly List<Memento> _undo = new();
    private readonly List<Memento> _redo = new();
    private Memento? _pending;
    internal bool RejectExitConflict(CityDocument city, TemplateLibrary library)
    {
        if (_pending is not { } before || city.HighwayExits.Count == 0) return false;
        var plan = HighwayPlan.Capture(city,TrafficDemand.CaptureParcels(city,library));
        if (plan.Exits.Count() == city.HighwayExits.Count) return false;
        city.Infrastructure.Restore(before.InfrastructureNodes,before.InfrastructureEdges);
        city.HighwayJunctions.Clear();
        city.HighwayJunctions.AddRange(before.Junctions);
        _pending = null;
        return true;
    }

    public readonly record struct Memento(
        TemplateShot[] Templates,
        Placement[] City,
        Displacement Displaced,
        string? EditingId,
        CityZone[] Zones,
        InfrastructureNode[] InfrastructureNodes,
        InfrastructureEdge[] InfrastructureEdges,
        HighwayJunction[] Junctions,
        HighwayExit[] Exits,
        PerimeterRoad[] PerimeterRoads,
        HydroPlant[] HydroPlants,
        HydroVertex[] HydroConduits);

    public readonly record struct TemplateShot(
        string Id,
        string Name,
        int Width,
        int Height,
        Cell[] Cells,
        Placement[] Children,
        RoadLine[] Roads,
        ZoneMark[] Zones,
        SurveyLine[] Surveys,
        MirrorMode Mirror,
        int RulerSpacing,
        int RulerSpacingY,
        int RulerOriginX,
        int RulerOriginY);

    public void NoteBefore(TemplateLibrary library, CityDocument city, string? editingId)
    {
        _pending ??= Capture(library, city, editingId);
    }

    public void Commit(TemplateLibrary library, CityDocument city, string? editingId)
    {
        if (_pending is not { } before)
            return;

        _pending = null;
        var now = Capture(library, city, editingId);
        if (Same(before, now))
            return;

        Push(_undo, before);
        _redo.Clear();
    }

    public bool TryUndo(TemplateLibrary library, CityDocument city, string? editingId, out Memento target)
    {
        if (_pending is { } pending)
        {
            var current = Capture(library, city, editingId);
            _pending = null;
            if (!Same(pending, current))
            {
                Push(_redo, current);
                target = pending;
                return true;
            }
        }

        if (_undo.Count == 0)
        {
            target = default;
            return false;
        }

        target = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Push(_redo, Capture(library, city, editingId));
        return true;
    }

    public bool TryRedo(TemplateLibrary library, CityDocument city, string? editingId, out Memento target)
    {
        if (_pending is { } open)
        {
            var current = Capture(library, city, editingId);
            if (!Same(open, current))
            {
                target = default;
                return false;
            }

            _pending = null;
        }

        if (_redo.Count == 0)
        {
            target = default;
            return false;
        }

        target = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Push(_undo, Capture(library, city, editingId));
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _pending = null;
    }

    private static Memento Capture(TemplateLibrary library, CityDocument city, string? editingId)
    {
        var templates = library.All.Select(template => new TemplateShot(
            template.Id,
            template.Name,
            template.Width,
            template.Height,
            (Cell[])template.Cells.Clone(),
            template.Children.ToArray(),
            template.Roads.ToArray(),
            template.Zones.ToArray(),
            template.Surveys.ToArray(),
            template.Mirror,
            template.RulerSpacing,
            template.RulerSpacingY,
            template.RulerOriginX,
            template.RulerOriginY)).ToArray();
        return new Memento(
            templates,
            city.Placements.ToArray(),
            city.Displaced,
            editingId,
            city.Zones.ToArray(),
            city.Infrastructure.Nodes.ToArray(),
            city.Infrastructure.Edges.ToArray(),
            city.HighwayJunctions.ToArray(),
            city.HighwayExits.ToArray(),
            city.PerimeterRoads.ToArray(),
            city.HydroPlants.ToArray(),
            city.HydroConduits.ToArray());
    }

    private static bool Same(Memento left, Memento right)
    {
        if (left.EditingId != right.EditingId
            || left.Displaced != right.Displaced
            || left.City.Length != right.City.Length
            || left.Zones.Length != right.Zones.Length
            || left.InfrastructureNodes.Length != right.InfrastructureNodes.Length
            || left.InfrastructureEdges.Length != right.InfrastructureEdges.Length
            || left.Junctions.Length != right.Junctions.Length
            || left.HydroPlants.Length != right.HydroPlants.Length
            || left.HydroConduits.Length != right.HydroConduits.Length
            || left.Templates.Length != right.Templates.Length)
            return false;
        for (var i = 0; i < left.City.Length; i++)
        {
            if (left.City[i] != right.City[i])
                return false;
        }

        if (!left.Zones.AsSpan().SequenceEqual(right.Zones)
            || !left.InfrastructureNodes.AsSpan().SequenceEqual(right.InfrastructureNodes)
            || !left.InfrastructureEdges.AsSpan().SequenceEqual(right.InfrastructureEdges)
            || !left.Junctions.AsSpan().SequenceEqual(right.Junctions)
            || !left.PerimeterRoads.AsSpan().SequenceEqual(right.PerimeterRoads)
            || !left.Exits.AsSpan().SequenceEqual(right.Exits)
            || !left.HydroPlants.AsSpan().SequenceEqual(right.HydroPlants)
            || !left.HydroConduits.AsSpan().SequenceEqual(right.HydroConduits))
            return false;

        var byId = new Dictionary<string, TemplateShot>(right.Templates.Length);
        foreach (var template in right.Templates)
            byId[template.Id] = template;
        foreach (var template in left.Templates)
        {
            if (!byId.TryGetValue(template.Id, out var other) || !Same(template, other))
                return false;
        }

        return true;
    }

    private static bool Same(TemplateShot left, TemplateShot right) =>
        left.Name == right.Name
        && left.Width == right.Width
        && left.Height == right.Height
        && left.Cells.AsSpan().SequenceEqual(right.Cells)
        && left.Children.AsSpan().SequenceEqual(right.Children)
        && left.Roads.AsSpan().SequenceEqual(right.Roads)
        && left.Zones.AsSpan().SequenceEqual(right.Zones)
        && left.Surveys.AsSpan().SequenceEqual(right.Surveys)
        && left.Mirror == right.Mirror
        && left.RulerSpacing == right.RulerSpacing
        && left.RulerSpacingY == right.RulerSpacingY
        && left.RulerOriginX == right.RulerOriginX
        && left.RulerOriginY == right.RulerOriginY;

    private static void Push(List<Memento> stack, Memento memento)
    {
        stack.Add(memento);
        if (stack.Count > Limit)
            stack.RemoveAt(0);
    }
}
