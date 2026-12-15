using System.Text.Json.Serialization;

namespace Megablock;

public readonly record struct CityZone(string ZoneId, int X, int Y, int CellsWide, int CellsHigh, BuildingUse Use)
{
    public bool Contains(int x, int y) =>
        x >= X && y >= Y && x < X + CellsWide && y < Y + CellsHigh;

    public bool Overlaps(int x, int y, int cellsWide, int cellsHigh) =>
        x < X + CellsWide && x + cellsWide > X && y < Y + CellsHigh && y + cellsHigh > Y;
}

public enum InfrastructureKind
{
    Railway,
    Aqueduct,
    Highway,
    PowerGrid,
    Dam,
    Conduit,
    SurfaceRoad,
}

/// <summary>One stretch of a line that is still being drawn, before it joins the network.</summary>
public readonly record struct InfrastructureSpan(InfrastructureKind Kind, int X0, int Y0, int X1, int Y1, HighwayLanes? Lanes = null)
{
    public bool SameStretch(InfrastructureSpan other) =>
        Kind == other.Kind
        && ((X0 == other.X0 && Y0 == other.Y0 && X1 == other.X1 && Y1 == other.Y1)
            || (X0 == other.X1 && Y0 == other.Y1 && X1 == other.X0 && Y1 == other.Y0));
}

public readonly record struct InfrastructureNode(int Id, int X, int Y, float AnchorX = 0f, float AnchorY = 0f, bool Anchored = false)
{
    public float PlaceX => Anchored ? AnchorX : X;
    public float PlaceY => Anchored ? AnchorY : Y;
}

public readonly record struct InfrastructureEdge(int From, int To, InfrastructureKind Kind, float? HeightMeters = null, float? VolumeCubicMeters = null, string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HighwayLanes? Lanes = null);

public readonly record struct InfrastructureLink(InfrastructureKind Kind, int X0, int Y0, int X1, int Y1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HighwayLanes? Lanes = null);

public readonly record struct InfrastructureStroke(InfrastructureKind Kind, float X0, float Y0, float X1, float Y1);

/// <summary>
/// Railways, water lines, highways, the power grid, and dams share one network. A node is a clicked point,
/// or the point where two lines cross. An edge is one stretch of one kind between two nodes.
/// </summary>
public sealed class InfrastructureNetwork
{
    private readonly List<InfrastructureNode> _nodes = new();
    private readonly List<InfrastructureEdge> _edges = new();
    private readonly Dictionary<(int X, int Y), int> _at = new();
    private int _nextId;

    public IReadOnlyList<InfrastructureNode> Nodes => _nodes;
    public IReadOnlyList<InfrastructureEdge> Edges => _edges;

    public bool HasStretch(InfrastructureSpan span) => Covered(span.Kind, span.X0, span.Y0, span.X1, span.Y1);

    public bool TryConnect(InfrastructureSpan span) => TryConnect(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Lanes);

    public bool TryConnect(InfrastructureKind kind, int x0, int y0, int x1, int y1, HighwayLanes? lanes = null)
    {
        if (kind == InfrastructureKind.SurfaceRoad)
        {
            lanes ??= SurfaceRoad.Default;
            if (!SurfaceRoad.Valid(lanes.Value) || !SurfaceRoad.Straight(x0,y0,x1,y1)) return false;
            var road = new InfrastructureLink(kind,x0,y0,x1,y1);
            if (Links().Any(r=>SurfaceRoad.Overlaps(road,r))) return false;
        }
        else if (lanes.HasValue && (kind != InfrastructureKind.Highway || !lanes.Value.Valid)) return false;
        if ((x0 == x1 && y0 == y1) || Covered(kind, x0, y0, x1, y1))
            return false;
        AddEdge(kind, x0, y0, x1, y1, kind == InfrastructureKind.SurfaceRoad ? lanes : lanes?.Override);
        SplitCrossings();
        MergeStraightRuns();
        return true;
    }

    /// <summary>
    /// Cut highways at highways and surface roads at surface roads. A crossing between layers requires a ramp.
    /// A highway that crosses a railway, a power line, or an aqueduct is left whole.
    /// A line that only touches another at an endpoint is left as it is.
    /// </summary>
    public void SplitCrossings()
    {
        for (var guard = 0; guard < 100000; guard++)
        {
            var links = Links();
            var split = false;
            for (var i = 0; i < links.Length && !split; i++)
            {
                for (var j = i + 1; j < links.Length; j++)
                {
                    if (links[i].Kind != links[j].Kind || links[i].Kind is not (InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad))
                        continue;
                    if (!TrySplitPoint(links[i], links[j], out var x, out var y))
                        continue;
                    if (!SplitLink(links[i], x, y) && !SplitLink(links[j], x, y))
                        continue;
                    split = true;
                    break;
                }
            }

            if (!split)
                return;
        }
    }

    /// <summary>
    /// Joins a straight run that was drawn as several strokes.
    /// A node stays when that same kind bends or another line of that kind meets it.
    /// A different kind crossing the run does not keep the node.
    /// </summary>
    public void MergeStraightRuns()
    {
        for (var guard = 0; guard < 100000; guard++)
        {
            if (!TryMergeOne())
                return;
        }
    }

    private bool TryMergeOne()
    {
        foreach (var node in _nodes.ToArray())
        {
            if (node.Anchored)
                continue;
            var byKind = new Dictionary<InfrastructureKind, List<int>>();
            for (var index = 0; index < _edges.Count; index++)
            {
                var edge = _edges[index];
                if (edge.From != node.Id && edge.To != node.Id)
                    continue;
                if (!byKind.TryGetValue(edge.Kind, out var list))
                {
                    list = [];
                    byKind[edge.Kind] = list;
                }

                list.Add(index);
            }

            foreach (var incident in byKind.Values)
            {
                if (incident.Count != 2 || !StraightThrough(node.Id, incident[0], incident[1]))
                    continue;
                if (!TryNode(OtherEnd(incident[0], node.Id), out var left) || !TryNode(OtherEnd(incident[1], node.Id), out var right))
                    continue;
                if (left.Anchored || right.Anchored)
                    continue;

                var first = _edges[incident[0]];
                var second = _edges[incident[1]];
                var kind = first.Kind;
                // Compare both profiles in the direction left -> node -> right.
                var lanes = first.From == left.Id ? first.Lanes : first.Lanes?.Reversed();
                if (lanes != (second.To == right.Id ? second.Lanes : second.Lanes?.Reversed()))
                    continue;
                _edges.RemoveAt(Math.Max(incident[0], incident[1]));
                _edges.RemoveAt(Math.Min(incident[0], incident[1]));
                AddEdge(kind, left.X, left.Y, right.X, right.Y, lanes);
                RemoveNodeIfUnused(node.Id);
                return true;
            }
        }

        return false;
    }

    private bool StraightThrough(int nodeId, int edgeA, int edgeB)
    {
        if (!TryNode(nodeId, out var node) || !TryNode(OtherEnd(edgeA, nodeId), out var left) || !TryNode(OtherEnd(edgeB, nodeId), out var right))
            return false;
        long dx1 = left.X - node.X;
        long dy1 = left.Y - node.Y;
        long dx2 = right.X - node.X;
        long dy2 = right.Y - node.Y;
        if (dx1 * dy2 - dy1 * dx2 != 0)
            return false;
        return dx1 * dx2 + dy1 * dy2 < 0;
    }

    private void RemoveNodeIfUnused(int id)
    {
        foreach (var edge in _edges)
        {
            if (edge.From == id || edge.To == id)
                return;
        }

        for (var index = 0; index < _nodes.Count; index++)
        {
            if (_nodes[index].Id != id)
                continue;
            _at.Remove((_nodes[index].X, _nodes[index].Y));
            _nodes.RemoveAt(index);
            return;
        }
    }

    /// <summary>
    /// Removes the part of every edge that lies in the interior of the rectangle.
    /// A line that only runs along the border is left whole. Pieces outside stay, split where they enter the interior.
    /// </summary>
    public bool CutRectangle(int x0, int y0, int x1, int y1)
    {
        var left = Math.Min(x0, x1);
        var right = Math.Max(x0, x1);
        var top = Math.Min(y0, y1);
        var bottom = Math.Max(y0, y1);
        if (left == right || top == bottom)
            return false;

        var kept = new List<InfrastructureLink>();
        var precise = new List<(InfrastructureKind Kind, float X0, float Y0, float X1, float Y1, float? Height, float? Volume, string? Name)>();
        var changed = false;
        foreach (var edge in _edges)
        {
            if (!TryEnds(edge, out var from, out var to))
                continue;
            if (from.Anchored || to.Anchored)
            {
                var pieces = OutsideAnchored(from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY, left, top, right, bottom);
                var intact = pieces.Count == 1 && SameAnchored(pieces[0], from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY);
                if (!intact)
                    changed = true;
                precise.AddRange(pieces.Select(piece => (edge.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, intact ? edge.HeightMeters : null, intact ? edge.VolumeCubicMeters : null, intact ? edge.Name : null)));
                continue;
            }

            var link = new InfrastructureLink(edge.Kind, from.X, from.Y, to.X, to.Y, edge.Lanes);
            var outside = Outside(link, left, top, right, bottom);
            if (outside.Count != 1 || !SameStretch(outside[0], link))
                changed = true;
            kept.AddRange(outside);
        }

        if (!changed)
            return false;

        var rebuilt = new InfrastructureNetwork();
        foreach (var piece in kept)
            rebuilt.TryConnect(piece.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, piece.Lanes);
        foreach (var piece in precise)
            rebuilt.TryConnectPrecise(piece.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, piece.Height, piece.Volume, piece.Name);
        Restore(rebuilt.Nodes, rebuilt.Edges);
        return true;
    }

    /// <summary>
    /// Removes the straight run that passes through the point.
    /// The run continues through nodes where the line does not bend, and stops at a bend or a junction.
    /// A point where more than one run meets is left alone.
    /// </summary>
    public bool HasRun(int x, int y) => FindRuns(x, y).Count == 1;

    public bool CutRun(int x, int y)
    {
        var runs = FindRuns(x, y);
        if (runs.Count != 1)
            return false;

        var drop = runs[0];
        var rebuilt = new InfrastructureNetwork();
        for (var index = 0; index < _edges.Count; index++)
        {
            if (drop.Contains(index) || !TryEnds(_edges[index], out var from, out var to))
                continue;
            if (from.Anchored || to.Anchored)
                rebuilt.TryConnectPrecise(_edges[index].Kind, from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY, _edges[index].HeightMeters, _edges[index].VolumeCubicMeters, _edges[index].Name);
            else
                rebuilt.TryConnect(_edges[index].Kind, from.X, from.Y, to.X, to.Y, _edges[index].Lanes);
        }

        Restore(rebuilt.Nodes, rebuilt.Edges);
        return true;
    }

    /// <summary>Removes the one edge that matches the stroke, in either direction.</summary>
    public bool RemoveStroke(InfrastructureStroke stroke)
    {
        var drop = -1;
        for (var index = 0; index < _edges.Count; index++)
        {
            if (_edges[index].Kind != stroke.Kind || !TryEnds(_edges[index], out var from, out var to))
                continue;
            var forward = Near(from.PlaceX, stroke.X0) && Near(from.PlaceY, stroke.Y0) && Near(to.PlaceX, stroke.X1) && Near(to.PlaceY, stroke.Y1);
            var backward = Near(from.PlaceX, stroke.X1) && Near(from.PlaceY, stroke.Y1) && Near(to.PlaceX, stroke.X0) && Near(to.PlaceY, stroke.Y0);
            if (!forward && !backward)
                continue;
            drop = index;
            break;
        }

        if (drop < 0)
            return false;

        var rebuilt = new InfrastructureNetwork();
        for (var index = 0; index < _edges.Count; index++)
        {
            if (index == drop || !TryEnds(_edges[index], out var from, out var to))
                continue;
            if (from.Anchored || to.Anchored)
                rebuilt.TryConnectPrecise(_edges[index].Kind, from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY, _edges[index].HeightMeters, _edges[index].VolumeCubicMeters, _edges[index].Name);
            else
                rebuilt.TryConnect(_edges[index].Kind, from.X, from.Y, to.X, to.Y, _edges[index].Lanes);
        }

        Restore(rebuilt.Nodes, rebuilt.Edges);
        return true;
    }

    private List<HashSet<int>> FindRuns(int x, int y)
    {
        var runs = new List<HashSet<int>>();
        for (var index = 0; index < _edges.Count; index++)
        {
            if (!TryEnds(_edges[index], out var from, out var to) || !OnSegment(x, y, from.X, from.Y, to.X, to.Y))
                continue;
            var run = StraightRun(index);
            if (runs.Exists(existing => existing.SetEquals(run)))
                continue;
            runs.Add(run);
        }

        return runs;
    }

    private HashSet<int> StraightRun(int start)
    {
        var run = new HashSet<int> { start };
        Extend(start, _edges[start].From);
        Extend(start, _edges[start].To);
        return run;

        void Extend(int edgeIndex, int node)
        {
            var current = edgeIndex;
            while (true)
            {
                var next = NextCollinear(current, node);
                if (next < 0 || !run.Add(next))
                    return;
                var edge = _edges[next];
                node = edge.From == node ? edge.To : edge.From;
                current = next;
            }
        }
    }

    private int NextCollinear(int edgeIndex, int node)
    {
        var kind = _edges[edgeIndex].Kind;
        var next = -1;
        foreach (var index in Incident(node, kind))
        {
            if (index == edgeIndex)
                continue;
            if (next >= 0)
                return -1;
            next = index;
        }

        if (next < 0 || !Collinear(edgeIndex, next, node))
            return -1;
        return next;
    }

    private IEnumerable<int> Incident(int node, InfrastructureKind kind)
    {
        for (var index = 0; index < _edges.Count; index++)
        {
            var edge = _edges[index];
            if (edge.Kind == kind && (edge.From == node || edge.To == node))
                yield return index;
        }
    }

    private bool Collinear(int edgeA, int edgeB, int shared)
    {
        if (!TryNode(shared, out var node) || !TryNode(OtherEnd(edgeA, shared), out var left) || !TryNode(OtherEnd(edgeB, shared), out var right))
            return false;
        long dx1 = left.X - node.X;
        long dy1 = left.Y - node.Y;
        long dx2 = right.X - node.X;
        long dy2 = right.Y - node.Y;
        return dx1 * dy2 - dy1 * dx2 == 0;
    }

    private static int OtherEnd(InfrastructureEdge edge, int shared) => edge.From == shared ? edge.To : edge.From;

    private int OtherEnd(int edgeIndex, int shared) => OtherEnd(_edges[edgeIndex], shared);

    private bool TryEnds(InfrastructureEdge edge, out InfrastructureNode from, out InfrastructureNode to) =>
        TryNode(edge.From, out from) & TryNode(edge.To, out to);

    private bool TryNode(int id, out InfrastructureNode node)
    {
        foreach (var candidate in _nodes)
        {
            if (candidate.Id != id)
                continue;
            node = candidate;
            return true;
        }

        node = default;
        return false;
    }

    private static bool OnSegment(int x, int y, int x0, int y0, int x1, int y1)
    {
        long dx = x1 - x0;
        long dy = y1 - y0;
        long px = x - x0;
        long py = y - y0;
        if (dx * py - dy * px != 0)
            return false;
        var dot = px * dx + py * dy;
        if (dot < 0)
            return false;
        return dot <= dx * dx + dy * dy;
    }

    private static List<InfrastructureLink> Outside(InfrastructureLink link, int left, int top, int right, int bottom)
    {
        var kept = new List<InfrastructureLink>(2);
        var dx = (double)link.X1 - link.X0;
        var dy = (double)link.Y1 - link.Y0;
        var enter = 0d;
        var exit = 1d;
        if (!ClipAxis(link.X0, dx, left, right, ref enter, ref exit) || !ClipAxis(link.Y0, dy, top, bottom, ref enter, ref exit))
        {
            kept.Add(link);
            return kept;
        }

        enter = Math.Clamp(enter, 0d, 1d);
        exit = Math.Clamp(exit, 0d, 1d);
        if (exit - enter <= 1e-9)
        {
            kept.Add(link);
            return kept;
        }

        if (enter > 1e-9)
            AddPiece(kept, link, 0d, enter);
        if (exit < 1d - 1e-9)
            AddPiece(kept, link, exit, 1d);
        return kept;
    }

    private static List<(float X0, float Y0, float X1, float Y1)> OutsideAnchored(float x0, float y0, float x1, float y1, int left, int top, int right, int bottom)
    {
        var kept = new List<(float X0, float Y0, float X1, float Y1)>(2);
        var dx = (double)x1 - x0;
        var dy = (double)y1 - y0;
        var enter = 0d;
        var exit = 1d;
        if (!ClipAxis(x0, dx, left, right, ref enter, ref exit) || !ClipAxis(y0, dy, top, bottom, ref enter, ref exit))
        {
            kept.Add((x0, y0, x1, y1));
            return kept;
        }

        enter = Math.Clamp(enter, 0d, 1d);
        exit = Math.Clamp(exit, 0d, 1d);
        if (exit - enter <= 1e-9)
        {
            kept.Add((x0, y0, x1, y1));
            return kept;
        }

        if (enter > 1e-9)
            kept.Add(AnchoredPiece(x0, y0, x1, y1, 0d, enter));
        if (exit < 1d - 1e-9)
            kept.Add(AnchoredPiece(x0, y0, x1, y1, exit, 1d));
        return kept;
    }

    private static (float X0, float Y0, float X1, float Y1) AnchoredPiece(float x0, float y0, float x1, float y1, double from, double to) =>
        ((float)(x0 + (x1 - x0) * from), (float)(y0 + (y1 - y0) * from), (float)(x0 + (x1 - x0) * to), (float)(y0 + (y1 - y0) * to));

    private static bool SameAnchored((float X0, float Y0, float X1, float Y1) piece, float x0, float y0, float x1, float y1) =>
        (Near(piece.X0, x0) && Near(piece.Y0, y0) && Near(piece.X1, x1) && Near(piece.Y1, y1))
        || (Near(piece.X0, x1) && Near(piece.Y0, y1) && Near(piece.X1, x0) && Near(piece.Y1, y0));

    private static bool Near(float left, float right) => MathF.Abs(left - right) < 0.001f;

    private static bool ClipAxis(double start, double delta, int min, int max, ref double enter, ref double exit)
    {
        if (Math.Abs(delta) <= 1e-12)
            return start > min && start < max;
        var low = (min - start) / delta;
        var high = (max - start) / delta;
        if (low > high)
            (low, high) = (high, low);
        enter = Math.Max(enter, low);
        exit = Math.Min(exit, high);
        return enter <= exit;
    }

    private static void AddPiece(List<InfrastructureLink> kept, InfrastructureLink link, double from, double to)
    {
        var x0 = (int)Math.Round(link.X0 + (link.X1 - link.X0) * from);
        var y0 = (int)Math.Round(link.Y0 + (link.Y1 - link.Y0) * from);
        var x1 = (int)Math.Round(link.X0 + (link.X1 - link.X0) * to);
        var y1 = (int)Math.Round(link.Y0 + (link.Y1 - link.Y0) * to);
        if (x0 == x1 && y0 == y1)
            return;
        kept.Add(new InfrastructureLink(link.Kind, x0, y0, x1, y1, link.Lanes));
    }

    private static bool SameStretch(InfrastructureLink left, InfrastructureLink right) =>
        left.Kind == right.Kind
        && ((left.X0 == right.X0 && left.Y0 == right.Y0 && left.X1 == right.X1 && left.Y1 == right.Y1)
            || (left.X0 == right.X1 && left.Y0 == right.Y1 && left.X1 == right.X0 && left.Y1 == right.Y0));

    public void Restore(IReadOnlyList<InfrastructureNode> nodes, IReadOnlyList<InfrastructureEdge> edges)
    {
        _nodes.Clear();
        _edges.Clear();
        _at.Clear();
        _nextId = 0;
        foreach (var node in nodes)
        {
            _nodes.Add(node);
            if (!node.Anchored)
                _at[(node.X, node.Y)] = node.Id;
            if (node.Id >= _nextId)
                _nextId = node.Id + 1;
        }

        _edges.AddRange(edges);
    }

    public InfrastructureLink[] Links()
    {
        var byId = new Dictionary<int, InfrastructureNode>(_nodes.Count);
        foreach (var node in _nodes)
            byId[node.Id] = node;
        var links = new List<InfrastructureLink>(_edges.Count);
        foreach (var edge in _edges)
        {
            if (!byId.TryGetValue(edge.From, out var from) || !byId.TryGetValue(edge.To, out var to))
                continue;
            links.Add(new InfrastructureLink(edge.Kind, from.X, from.Y, to.X, to.Y, edge.Lanes));
        }

        return links.ToArray();
    }

    public InfrastructureStroke[] Strokes(InfrastructureKind kind)
    {
        var strokes = new List<InfrastructureStroke>();
        foreach (var edge in _edges)
        {
            if (edge.Kind != kind || !TryEnds(edge, out var from, out var to))
                continue;
            strokes.Add(new InfrastructureStroke(kind, from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY));
        }

        return strokes.ToArray();
    }

    /// <summary>A dam endpoint keeps the clicked position instead of a grid corner.</summary>
    public bool TryConnectPrecise(InfrastructureKind kind, float x0, float y0, float x1, float y1, float? heightMeters = null, float? volumeCubicMeters = null, string? name = null)
    {
        if (Near(x0, x1) && Near(y0, y1))
            return false;
        var from = NodeAtAnchored(x0, y0);
        var to = NodeAtAnchored(x1, y1);
        if (from == to || HasExactIds(kind, from, to))
            return false;
        _edges.Add(new InfrastructureEdge(from, to, kind, heightMeters, volumeCubicMeters, name));
        return true;
    }

    /// <summary>
    /// An aqueduct stretch. An end that is not a grid corner keeps its position, so the line can meet a dam.
    /// A grid corner uses the existing corner node.
    /// </summary>
    public bool TryConnectWater(float x0, float y0, float x1, float y1)
    {
        if (Near(x0, x1) && Near(y0, y1))
            return false;
        var fromGrid = Whole(x0) && Whole(y0);
        var toGrid = Whole(x1) && Whole(y1);
        if (fromGrid && toGrid)
            return TryConnect(InfrastructureKind.Aqueduct, (int)MathF.Round(x0), (int)MathF.Round(y0), (int)MathF.Round(x1), (int)MathF.Round(y1));
        var from = fromGrid ? NodeAt((int)MathF.Round(x0), (int)MathF.Round(y0)) : NodeAtAnchored(x0, y0);
        var to = toGrid ? NodeAt((int)MathF.Round(x1), (int)MathF.Round(y1)) : NodeAtAnchored(x1, y1);
        if (from == to || HasExactIds(InfrastructureKind.Aqueduct, from, to))
            return false;
        _edges.Add(new InfrastructureEdge(from, to, InfrastructureKind.Aqueduct));
        return true;
    }

    private static bool Whole(float value) => MathF.Abs(value - MathF.Round(value)) <= 0.001f;

    public bool RenameDam(int from, int to, string? name)
    {
        for (var index = 0; index < _edges.Count; index++)
        {
            var edge = _edges[index];
            if (edge.Kind != InfrastructureKind.Dam)
                continue;
            var same = (edge.From == from && edge.To == to) || (edge.From == to && edge.To == from);
            if (!same || edge.Name == name)
                continue;
            _edges[index] = edge with { Name = name };
            return true;
        }

        return false;
    }

    public string? DamName(float x0, float y0, float x1, float y1)
    {
        foreach (var edge in _edges)
        {
            if (edge.Kind != InfrastructureKind.Dam || edge.Name == null || !TryEnds(edge, out var from, out var to))
                continue;
            var forward = Near(from.PlaceX, x0) && Near(from.PlaceY, y0) && Near(to.PlaceX, x1) && Near(to.PlaceY, y1);
            var backward = Near(from.PlaceX, x1) && Near(from.PlaceY, y1) && Near(to.PlaceX, x0) && Near(to.PlaceY, y0);
            if (forward || backward)
                return edge.Name;
        }

        return null;
    }

    public bool RememberDam(int from, int to, float heightMeters, float volumeCubicMeters)
    {
        for (var index = 0; index < _edges.Count; index++)
        {
            var edge = _edges[index];
            if (edge.Kind != InfrastructureKind.Dam)
                continue;
            var same = (edge.From == from && edge.To == to) || (edge.From == to && edge.To == from);
            if (!same || edge.HeightMeters != null)
                continue;
            _edges[index] = edge with { HeightMeters = heightMeters, VolumeCubicMeters = volumeCubicMeters };
            return true;
        }

        return false;
    }

    public bool DamVolumeMatches(int from, int to, float volumeCubicMeters)
    {
        foreach (var edge in _edges)
        {
            if (edge.Kind != InfrastructureKind.Dam)
                continue;
            var same = (edge.From == from && edge.To == to) || (edge.From == to && edge.To == from);
            if (!same)
                continue;
            return edge.VolumeCubicMeters is float stored && VolumesMatch(stored, volumeCubicMeters);
        }

        return true;
    }

    public bool ReviseDamVolume(int from, int to, float volumeCubicMeters)
    {
        for (var index = 0; index < _edges.Count; index++)
        {
            var edge = _edges[index];
            if (edge.Kind != InfrastructureKind.Dam)
                continue;
            var same = (edge.From == from && edge.To == to) || (edge.From == to && edge.To == from);
            if (!same || edge.VolumeCubicMeters is float stored && VolumesMatch(stored, volumeCubicMeters))
                continue;
            _edges[index] = edge with { VolumeCubicMeters = volumeCubicMeters };
            return true;
        }

        return false;
    }

    private static bool VolumesMatch(float stored, float volume) =>
        MathF.Abs(stored - volume) <= MathF.Max(1f, MathF.Abs(volume) * 1e-5f);

    internal bool SetLanes(InfrastructureLink link, HighwayLanes lanes)
    {
        bool surface = link.Kind == InfrastructureKind.SurfaceRoad;
        if (surface ? !SurfaceRoad.Valid(lanes) : link.Kind != InfrastructureKind.Highway || !lanes.Valid) return false;
        var profile = surface ? lanes : lanes.Override;
        int i = Array.IndexOf(Links(), link);
        if (i < 0 || _edges[i].Lanes == profile) return false;
        _edges[i] = _edges[i] with { Lanes = profile };
        MergeStraightRuns();
        return true;
    }

    private bool AddEdge(InfrastructureKind kind, int x0, int y0, int x1, int y1, HighwayLanes? lanes = null)
    {
        if ((x0 == x1 && y0 == y1) || HasExact(kind, x0, y0, x1, y1))
            return false;
        _edges.Add(new InfrastructureEdge(NodeAt(x0, y0), NodeAt(x1, y1), kind, Lanes: lanes));
        return true;
    }

    private bool SplitLink(InfrastructureLink link, int x, int y)
    {
        if ((x == link.X0 && y == link.Y0) || (x == link.X1 && y == link.Y1))
            return false;
        if (!OnSegment(x, y, link.X0, link.Y0, link.X1, link.Y1))
            return false;
        if (!_at.TryGetValue((link.X0, link.Y0), out var from) || !_at.TryGetValue((link.X1, link.Y1), out var to))
            return false;
        var index = -1;
        for (var i = 0; i < _edges.Count; i++)
        {
            var edge = _edges[i];
            if (edge.Kind == link.Kind && ((edge.From == from && edge.To == to) || (edge.From == to && edge.To == from)))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return false;
        _edges.RemoveAt(index);
        AddEdge(link.Kind, link.X0, link.Y0, x, y, link.Lanes);
        AddEdge(link.Kind, x, y, link.X1, link.Y1, link.Lanes);
        return true;
    }

    private static bool TrySplitPoint(InfrastructureLink left, InfrastructureLink right, out int x, out int y)
    {
        if (TryProperCross(left, right, out x, out y))
            return true;
        if (StrictInterior(right.X0, right.Y0, left))
        {
            x = right.X0;
            y = right.Y0;
            return true;
        }

        if (StrictInterior(right.X1, right.Y1, left))
        {
            x = right.X1;
            y = right.Y1;
            return true;
        }

        if (StrictInterior(left.X0, left.Y0, right))
        {
            x = left.X0;
            y = left.Y0;
            return true;
        }

        if (StrictInterior(left.X1, left.Y1, right))
        {
            x = left.X1;
            y = left.Y1;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    private static bool TryProperCross(InfrastructureLink left, InfrastructureLink right, out int x, out int y)
    {
        x = 0;
        y = 0;
        long ax = left.X1 - left.X0;
        long ay = left.Y1 - left.Y0;
        long bx = right.X1 - right.X0;
        long by = right.Y1 - right.Y0;
        var den = ax * by - ay * bx;
        if (den == 0)
            return false;
        long dx = right.X0 - left.X0;
        long dy = right.Y0 - left.Y0;
        var tNum = dx * by - dy * bx;
        var uNum = dx * ay - dy * ax;
        if (!StrictFraction(tNum, den) || !StrictFraction(uNum, den))
            return false;
        return TryDivide(left.X0, ax, tNum, den, out x) && TryDivide(left.Y0, ay, tNum, den, out y);
    }

    private static bool StrictFraction(long numerator, long denominator)
    {
        if (denominator < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        return numerator > 0 && numerator < denominator;
    }

    private static bool TryDivide(int origin, long delta, long numerator, long denominator, out int value)
    {
        var product = delta * numerator;
        var divisor = denominator;
        if (divisor < 0)
        {
            product = -product;
            divisor = -divisor;
        }

        if (divisor == 0 || product % divisor != 0)
        {
            value = 0;
            return false;
        }

        var next = origin + product / divisor;
        if (next < int.MinValue || next > int.MaxValue)
        {
            value = 0;
            return false;
        }

        value = (int)next;
        return true;
    }

    private static bool StrictInterior(int x, int y, InfrastructureLink link) =>
        (x != link.X0 || y != link.Y0)
        && (x != link.X1 || y != link.Y1)
        && OnSegment(x, y, link.X0, link.Y0, link.X1, link.Y1);

    private bool Covered(InfrastructureKind kind, int x0, int y0, int x1, int y1)
    {
        long dx = x1 - x0;
        long dy = y1 - y0;
        var length = dx * dx + dy * dy;
        if (length == 0)
            return true;
        var spans = new List<(long Start, long End)>();
        foreach (var link in Links())
        {
            if (link.Kind != kind)
                continue;
            if ((link.X0 - x0) * dy - (link.Y0 - y0) * dx != 0 || (link.X1 - x0) * dy - (link.Y1 - y0) * dx != 0)
                continue;
            var start = (link.X0 - x0) * dx + (link.Y0 - y0) * dy;
            var end = (link.X1 - x0) * dx + (link.Y1 - y0) * dy;
            if (start > end)
                (start, end) = (end, start);
            if (end <= 0 || start >= length)
                continue;
            spans.Add((Math.Max(0, start), Math.Min(length, end)));
        }

        spans.Sort((left, right) => left.Start.CompareTo(right.Start));
        var cursor = 0L;
        foreach (var span in spans)
        {
            if (span.Start > cursor)
                return false;
            if (span.End > cursor)
                cursor = span.End;
        }

        return cursor >= length;
    }

    private bool HasExact(InfrastructureKind kind, int x0, int y0, int x1, int y1)
    {
        if (!_at.TryGetValue((x0, y0), out var from) || !_at.TryGetValue((x1, y1), out var to))
            return false;
        foreach (var edge in _edges)
        {
            if (edge.Kind == kind && ((edge.From == from && edge.To == to) || (edge.From == to && edge.To == from)))
                return true;
        }

        return false;
    }

    private bool HasExactIds(InfrastructureKind kind, int from, int to)
    {
        foreach (var edge in _edges)
        {
            if (edge.Kind == kind && ((edge.From == from && edge.To == to) || (edge.From == to && edge.To == from)))
                return true;
        }

        return false;
    }

    private int NodeAtAnchored(float x, float y)
    {
        foreach (var node in _nodes)
        {
            if (node.Anchored && Near(node.AnchorX, x) && Near(node.AnchorY, y))
                return node.Id;
        }

        var id = _nextId++;
        _nodes.Add(new InfrastructureNode(id, (int)MathF.Round(x), (int)MathF.Round(y), x, y, true));
        return id;
    }

    private int NodeAt(int x, int y)
    {
        if (_at.TryGetValue((x, y), out var id))
            return id;
        id = _nextId++;
        _nodes.Add(new InfrastructureNode(id, x, y));
        _at[(x, y)] = id;
        return id;
    }
}

public static class CityPlan
{
    public static (int Wide, int High) CellsFor(ZoneDesign design)
    {
        var wide = Math.Max(1, (int)MathF.Round(design.LotWidthMeters / EditorConstants.CellSizeMeters));
        var high = Math.Max(1, (int)MathF.Round(design.DepthMeters / EditorConstants.CellSizeMeters));
        return (wide, high);
    }

    public static string Label(InfrastructureKind kind) => kind switch
    {
        InfrastructureKind.Aqueduct => "Aqueduct",
        InfrastructureKind.Highway => "Highway",
        InfrastructureKind.SurfaceRoad => "Surface road",
        InfrastructureKind.PowerGrid => "Power grid",
        InfrastructureKind.Dam => "Dam",
        InfrastructureKind.Conduit => "Conduit",
        _ => "Railway",
    };
}
