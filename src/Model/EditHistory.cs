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

    public readonly record struct Memento(
        Placement[] City,
        InfrastructureNode[] InfrastructureNodes,
        InfrastructureEdge[] InfrastructureEdges,
        HighwayJunction[] Junctions,
        PerimeterRoad[] PerimeterRoads,
        HydroPlant[] HydroPlants,
        HydroVertex[] HydroConduits,
        CityGateway[] Gateways,
        CityPolicy Policy, int Year, KeyValuePair<(int, int), BlockZoning>[] LandZoning);

    public void NoteBefore(CityDocument city)
    {
        _pending ??= Capture(city);
    }

    public bool Commit(CityDocument city)
    {
        if (_pending is not { } before)
            return false;

        _pending = null;
        var now = Capture(city);
        if (Same(before, now))
            return false;

        Push(_undo, before);
        _redo.Clear();
        return true;
    }

    public bool TryUndo(CityDocument city, out Memento target)
    {
        if (_pending is { } pending)
        {
            var current = Capture(city);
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
        Push(_redo, Capture(city));
        return true;
    }

    public bool TryRedo(CityDocument city, out Memento target)
    {
        if (_pending is { } open)
        {
            var current = Capture(city);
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
        Push(_undo, Capture(city));
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _pending = null;
    }

    private static Memento Capture(CityDocument city)
    {
        return new Memento(
            city.Placements.ToArray(),
            city.Infrastructure.Nodes.ToArray(),
            city.Infrastructure.Edges.ToArray(),
            city.HighwayJunctions.ToArray(),
            city.PerimeterRoads.ToArray(),
            city.HydroPlants.ToArray(),
            city.HydroConduits.ToArray(),
            city.Gateways.ToArray(), city.Policy, city.Year, city.LandZoning.ToArray());
    }

    private static bool Same(Memento left, Memento right) =>
        left.City.AsSpan().SequenceEqual(right.City)
        && left.InfrastructureNodes.AsSpan().SequenceEqual(right.InfrastructureNodes)
        && left.InfrastructureEdges.AsSpan().SequenceEqual(right.InfrastructureEdges)
        && left.Junctions.AsSpan().SequenceEqual(right.Junctions)
        && left.PerimeterRoads.AsSpan().SequenceEqual(right.PerimeterRoads)
        && left.HydroPlants.AsSpan().SequenceEqual(right.HydroPlants)
        && left.Year == right.Year && left.LandZoning.AsSpan().SequenceEqual(right.LandZoning)
        && left.Policy == right.Policy
        && left.Gateways.AsSpan().SequenceEqual(right.Gateways)
        && left.HydroConduits.AsSpan().SequenceEqual(right.HydroConduits);

    private static void Push(List<Memento> stack, Memento memento)
    {
        stack.Add(memento);
        if (stack.Count > Limit)
            stack.RemoveAt(0);
    }
}
