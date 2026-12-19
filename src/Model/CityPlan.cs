using System.Text.Json.Serialization;

namespace Megablock;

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
public readonly record struct InfrastructureSpan(InfrastructureKind Kind, int X0, int Y0, int X1, int Y1, HighwayLanes? Lanes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RailSpec? Rail = null)
{
    public bool SameStretch(InfrastructureSpan other) =>
        Kind == other.Kind && (Kind != InfrastructureKind.Railway || RailSpec.Normalize(Rail).Mode == RailSpec.Normalize(other.Rail).Mode)
        && ((X0 == other.X0 && Y0 == other.Y0 && X1 == other.X1 && Y1 == other.Y1)
            || (X0 == other.X1 && Y0 == other.Y1 && X1 == other.X0 && Y1 == other.Y0));
}

public readonly record struct InfrastructureNode(int Id, int X, int Y, float AnchorX = 0f, float AnchorY = 0f, bool Anchored = false)
{
    public float PlaceX => Anchored ? AnchorX : X;
    public float PlaceY => Anchored ? AnchorY : Y;
}

public readonly record struct InfrastructureEdge(int From, int To, InfrastructureKind Kind, float? HeightMeters = null, float? VolumeCubicMeters = null, string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HighwayLanes? Lanes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RailSpec? Rail = null);

public readonly record struct InfrastructureLink(InfrastructureKind Kind, int X0, int Y0, int X1, int Y1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HighwayLanes? Lanes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RailSpec? Rail = null);

public readonly record struct InfrastructureStroke(InfrastructureKind Kind, float X0, float Y0, float X1, float Y1);

/// <summary>
/// Railways, water lines, highways, the power grid, and dams share one network. A node is a clicked point,
/// or the point where two lines cross. An edge is one stretch of one kind between two nodes.
/// </summary>
public sealed class InfrastructureNetwork
{
    private readonly int _width, _height;

    public InfrastructureNetwork() : this(EditorConstants.MaxCitySize, EditorConstants.MaxCitySize) { }

    internal InfrastructureNetwork(int width, int height) => (_width, _height) = (width, height);

    private readonly List<InfrastructureNode> _nodes = new();
    private readonly List<InfrastructureEdge> _edges = new();
    private readonly Dictionary<(int X, int Y), int> _at = new();
    private int _nextId;
    private readonly Dictionary<int, InfrastructureNode> _byId = new();
    private readonly Dictionary<(int Node, InfrastructureKind Kind), List<int>> _incident = new();
    private readonly Dictionary<(InfrastructureKind Kind, int X, int Y), HashSet<int>> _buckets = new();
    internal int Revision { get; private set; }
    internal int RoadRevision { get; private set; }

    private void Changed(InfrastructureKind kind)
    {
        Revision++;
        if (kind is InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad) RoadRevision++;
    }

    private static IEnumerable<(InfrastructureKind, int, int)> Buckets(InfrastructureLink link)
    {
        const int size = 4 * EditorConstants.BlockCells;
        for (int x = Math.Min(link.X0, link.X1) / size; x <= Math.Max(link.X0, link.X1) / size; x++)
        for (int y = Math.Min(link.Y0, link.Y1) / size; y <= Math.Max(link.Y0, link.Y1) / size; y++)
            yield return (link.Kind, x, y);
    }

    private InfrastructureLink Link(int index)
    {
        var e = _edges[index];
        var a = _byId[e.From];
        var b = _byId[e.To];
        return new(e.Kind, a.X, a.Y, b.X, b.Y, e.Lanes, e.Rail);
    }

    private HashSet<int> Nearby(InfrastructureLink link)
    {
        var result = new HashSet<int>();
        foreach (var key in Buckets(link))
            if (_buckets.TryGetValue(key, out var bucket)) result.UnionWith(bucket);
        return result;
    }

    internal IEnumerable<InfrastructureLink> AtNode(InfrastructureKind kind, int x, int y)
    {
        if (_at.TryGetValue((x, y), out int id))
            foreach (var i in Incident(id, kind)) yield return Link(i);
    }

    internal bool OverlapsRoad(InfrastructureLink road) =>
        Nearby(road).Any(i => SurfaceRoad.Overlaps(road, Link(i)));

    private void IndexEdge(int index, bool add)
    {
        var edge = _edges[index];
        void Endpoint(int node)
        {
            var key = (node, edge.Kind);
            if (!_incident.TryGetValue(key, out var list)) _incident[key] = list = [];
            if (add) list.Add(index);
            else if (list.Remove(index) && list.Count == 0) _incident.Remove(key);
        }
        Endpoint(edge.From);
        Endpoint(edge.To);
        foreach (var key in Buckets(Link(index)))
        {
            if (!_buckets.TryGetValue(key, out var bucket)) _buckets[key] = bucket = [];
            if (add) bucket.Add(index);
            else if (bucket.Remove(index) && bucket.Count == 0) _buckets.Remove(key);
        }
    }

    private void AppendEdge(InfrastructureEdge edge)
    {
        _edges.Add(edge);
        IndexEdge(_edges.Count - 1, true);
        Changed(edge.Kind);
    }

    // Swap the tail into the hole so only two index entries need updating.
    private void RemoveEdge(int index)
    {
        Changed(_edges[index].Kind);
        IndexEdge(index, false);
        int last = _edges.Count - 1;
        if (index != last)
        {
            IndexEdge(last, false);
            _edges[index] = _edges[last];
            IndexEdge(index, true);
        }
        _edges.RemoveAt(last);
    }


    public IReadOnlyList<InfrastructureNode> Nodes => _nodes;
    public IReadOnlyList<InfrastructureEdge> Edges => _edges;

    public bool HasStretch(InfrastructureSpan span) => Covered(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Rail);

    public bool TryConnect(InfrastructureSpan span) => TryConnect(span.Kind, span.X0, span.Y0, span.X1, span.Y1, span.Lanes, span.Rail);

    public bool TryConnect(InfrastructureKind kind, int x0, int y0, int x1, int y1, HighwayLanes? lanes = null, RailSpec? rail = null)
    {
        if (kind == InfrastructureKind.SurfaceRoad)
        {
            if ((uint)x0 > _width || (uint)y0 > _height || (uint)x1 > _width || (uint)y1 > _height) return false;
            lanes ??= SurfaceRoad.Default;
            if (!SurfaceRoad.Valid(lanes.Value) || !SurfaceRoad.Straight(x0,y0,x1,y1)) return false;
            var road = new InfrastructureLink(kind,x0,y0,x1,y1);
            if (OverlapsRoad(road)) return false;
        }
        else if (lanes.HasValue && (kind != InfrastructureKind.Highway || !lanes.Value.Valid)) return false;
        if ((x0 == x1 && y0 == y1) || Covered(kind, x0, y0, x1, y1, rail))
            return false;
        if (!AddEdge(kind, x0, y0, x1, y1, kind == InfrastructureKind.SurfaceRoad ? lanes : lanes?.Override, rail))
            return false;
        var edge = _edges[^1];
        var touched = new HashSet<(int, InfrastructureKind)> { (edge.From, kind), (edge.To, kind) };
        SplitCrossings(_edges.Count - 1, touched);
        MergeStraightRuns(touched);
        return true;
    }

    public void SplitCrossings() => SplitCrossings(null, null);

    // Collect all integer cuts before changing any index. Collinear partial
    // overlaps can contribute two cuts, while a transverse crossing has one.
    private void SplitCrossings(int? added, HashSet<(int, InfrastructureKind)>? touched)
    {
        var cuts = new Dictionary<int, HashSet<(int X, int Y)>>();
        void Cut(int i, InfrastructureLink line, int x, int y)
        {
            if (!StrictInterior(x, y, line)) return;
            if (!cuts.TryGetValue(i, out var points)) cuts[i] = points = [];
            points.Add((x, y));
        }
        for (int i = added ?? 0; i < _edges.Count; i++)
        {
            var a = Link(i);
            if (a.Kind is not (InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad or InfrastructureKind.Railway))
                continue;
            foreach (int j in Nearby(a))
            {
                if (j >= i) continue;
                var b = Link(j);
                if (TryProperCross(a, b, out int x, out int y))
                {
                    Cut(i, a, x, y);
                    Cut(j, b, x, y);
                }
                else
                {
                    Cut(i, a, b.X0, b.Y0);
                    Cut(i, a, b.X1, b.Y1);
                    Cut(j, b, a.X0, a.Y0);
                    Cut(j, b, a.X1, a.Y1);
                }
            }
        }

        // Descending order keeps all unprocessed indices valid after swaps.
        foreach (int i in cuts.Keys.OrderDescending())
        {
            var line = Link(i);
            RemoveEdge(i);
            var (x, y) = (line.X0, line.Y0);
            foreach (var point in cuts[i].OrderBy(p => Math.Abs(p.X - line.X0) + Math.Abs(p.Y - line.Y0)))
            {
                AddEdge(line.Kind, x, y, point.X, point.Y, line.Lanes, line.Rail);
                (x, y) = point;
                touched?.Add((NodeAt(x, y), line.Kind));
            }
            AddEdge(line.Kind, x, y, line.X1, line.Y1, line.Lanes, line.Rail);
        }
    }

    public void MergeStraightRuns() => MergeStraightRuns(_incident.Keys.ToArray());

    // Joining two arms preserves the degree, direction and profile at the
    // outer endpoints, so a single pass through the candidate nodes suffices.
    private void MergeStraightRuns(IEnumerable<(int Node, InfrastructureKind Kind)> candidates)
    {
        bool removed = false;
        foreach (var (id, kind) in candidates)
        {
            if (!_incident.TryGetValue((id, kind), out var incident) || incident.Count != 2 ||
                _byId[id].Anchored || !StraightThrough(id, incident[0], incident[1])) continue;
            int a = incident[0], b = incident[1];
            var left = _byId[OtherEnd(a, id)];
            var right = _byId[OtherEnd(b, id)];
            if (left.Anchored || right.Anchored) continue;
            var first = _edges[a];
            var second = _edges[b];
            var lanes = first.From == left.Id ? first.Lanes : first.Lanes?.Reversed();
            if (first.Rail != second.Rail || lanes != (second.To == right.Id ? second.Lanes : second.Lanes?.Reversed()))
                continue;
            RemoveEdge(Math.Max(a, b));
            RemoveEdge(Math.Min(a, b));
            AddEdge(kind, left.X, left.Y, right.X, right.Y, lanes, first.Rail);
            if (Kinds.Any(k => _incident.ContainsKey((id, k)))) continue;
            var node = _byId[id];
            _byId.Remove(id);
            _at.Remove((node.X, node.Y));
            removed = true;
        }
        if (removed) _nodes.RemoveAll(n => !_byId.ContainsKey(n.Id));
    }

    private static readonly InfrastructureKind[] Kinds = Enum.GetValues<InfrastructureKind>();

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
        var precise = new List<(InfrastructureKind Kind, float X0, float Y0, float X1, float Y1, float? Height, float? Volume, string? Name, RailSpec? Rail)>();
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
                precise.AddRange(pieces.Select(piece => (edge.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, intact ? edge.HeightMeters : null, intact ? edge.VolumeCubicMeters : null, intact ? edge.Name : null, edge.Rail)));
                continue;
            }

            var link = new InfrastructureLink(edge.Kind, from.X, from.Y, to.X, to.Y, edge.Lanes, edge.Rail);
            var outside = Outside(link, left, top, right, bottom);
            if (outside.Count != 1 || !SameStretch(outside[0], link))
                changed = true;
            kept.AddRange(outside);
        }

        if (!changed)
            return false;

        var rebuilt = new InfrastructureNetwork();
        foreach (var piece in kept)
            rebuilt.AddEdge(piece.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, piece.Lanes, piece.Rail);
        foreach (var piece in precise)
            rebuilt.TryConnectPrecise(piece.Kind, piece.X0, piece.Y0, piece.X1, piece.Y1, piece.Height, piece.Volume, piece.Name, piece.Rail);
        rebuilt.MergeStraightRuns();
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
                rebuilt.TryConnectPrecise(_edges[index].Kind, from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY, _edges[index].HeightMeters, _edges[index].VolumeCubicMeters, _edges[index].Name, _edges[index].Rail);
            else
                rebuilt.AddEdge(_edges[index].Kind, from.X, from.Y, to.X, to.Y, _edges[index].Lanes, _edges[index].Rail);
        }

        rebuilt.MergeStraightRuns();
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
                rebuilt.TryConnectPrecise(_edges[index].Kind, from.PlaceX, from.PlaceY, to.PlaceX, to.PlaceY, _edges[index].HeightMeters, _edges[index].VolumeCubicMeters, _edges[index].Name, _edges[index].Rail);
            else
                rebuilt.AddEdge(_edges[index].Kind, from.X, from.Y, to.X, to.Y, _edges[index].Lanes, _edges[index].Rail);
        }

        rebuilt.MergeStraightRuns();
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

        if (next < 0 || _edges[next].Rail?.Mode != _edges[edgeIndex].Rail?.Mode || !Collinear(edgeIndex, next, node))
            return -1;
        return next;
    }

    private IEnumerable<int> Incident(int node, InfrastructureKind kind) =>
        _incident.TryGetValue((node, kind), out var edges) ? edges : [];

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

    internal bool TryEnds(InfrastructureEdge edge, out InfrastructureNode from, out InfrastructureNode to) =>
        TryNode(edge.From, out from) & TryNode(edge.To, out to);

    private bool TryNode(int id, out InfrastructureNode node) => _byId.TryGetValue(id, out node);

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

    internal static bool ClipAxis(double start, double delta, int min, int max, ref double enter, ref double exit, bool inclusive = false)
    {
        if (Math.Abs(delta) <= 1e-12)
            return inclusive ? start >= min && start <= max : start > min && start < max;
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
        kept.Add(new InfrastructureLink(link.Kind, x0, y0, x1, y1, link.Lanes, link.Rail));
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
        _incident.Clear();
        _buckets.Clear();
        _byId.Clear();
        Revision++;
        RoadRevision++;
        _nextId = 0;
        foreach (var node in nodes)
        {
            _nodes.Add(node);
            _byId[node.Id] = node;
            if (!node.Anchored)
                _at[(node.X, node.Y)] = node.Id;
            if (node.Id >= _nextId)
                _nextId = node.Id + 1;
        }

        foreach (var edge in edges)
            AppendEdge(edge.Kind == InfrastructureKind.Railway ? edge with { Rail = RailSpec.Normalize(edge.Rail) } : edge);
    }

    public InfrastructureLink[] Links()
    {
        var links = new InfrastructureLink[_edges.Count];
        for (int i = 0; i < links.Length; i++) links[i] = Link(i);
        return links;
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
    public bool TryConnectPrecise(InfrastructureKind kind, float x0, float y0, float x1, float y1, float? heightMeters = null, float? volumeCubicMeters = null, string? name = null, RailSpec? rail = null)
    {
        if (Near(x0, x1) && Near(y0, y1))
            return false;
        var from = NodeAtAnchored(x0, y0);
        var to = NodeAtAnchored(x1, y1);
        if (from == to || HasExactIds(kind, from, to, rail))
            return false;
        AppendEdge(new InfrastructureEdge(from, to, kind, heightMeters, volumeCubicMeters, name, Rail: kind == InfrastructureKind.Railway ? RailSpec.Normalize(rail) : null));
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
        AppendEdge(new InfrastructureEdge(from, to, InfrastructureKind.Aqueduct));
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

    internal bool SetRail(InfrastructureLink link, RailSpec rail)
    {
        if (link.Kind != InfrastructureKind.Railway || !rail.Valid || !Enum.IsDefined(rail.Mode)) return false;
        int i = Array.IndexOf(Links(), link);
        if (i < 0 || _edges[i].Rail == rail) return false;
        var edge = _edges[i];
        if (edge.Rail?.Mode != rail.Mode && HasExactIds(edge.Kind, edge.From, edge.To, rail)) return false;
        _edges[i] = edge with { Rail = rail };
        Changed(edge.Kind);
        MergeStraightRuns([(edge.From, edge.Kind), (edge.To, edge.Kind)]);
        return true;
    }

    internal void ReplaceSections(List<int> removed, IEnumerable<InfrastructureLink> sections)
    {
        // Only new sections need crossing checks. Preserve unrelated nodes and profiles.
        var touched = new HashSet<(int Node, InfrastructureKind Kind)>();
        void Touch(InfrastructureEdge e)
        {
            touched.Add((e.From, e.Kind));
            touched.Add((e.To, e.Kind));
        }
        foreach (int i in removed.OrderDescending())
        {
            Touch(_edges[i]);
            RemoveEdge(i);
        }
        int first = _edges.Count;
        foreach (var s in sections)
            if (AddEdge(s.Kind, s.X0, s.Y0, s.X1, s.Y1, s.Lanes, s.Rail)) Touch(_edges[^1]);
        SplitCrossings(first, touched);
        MergeStraightRuns(touched);
        var unused = touched.Select(k => k.Node).ToHashSet();
        unused.ExceptWith(_incident.Keys.Select(k => k.Node));
        _nodes.RemoveAll(n =>
        {
            if (!unused.Contains(n.Id)) return false;
            _byId.Remove(n.Id);
            if (!n.Anchored) _at.Remove((n.X, n.Y));
            return true;
        });
    }

    internal bool SetLanes(InfrastructureLink link, HighwayLanes lanes)
    {
        bool surface = link.Kind == InfrastructureKind.SurfaceRoad;
        if (surface ? !SurfaceRoad.Valid(lanes) : link.Kind != InfrastructureKind.Highway || !lanes.Valid) return false;
        var profile = surface ? lanes : lanes.Override;
        int i = Array.IndexOf(Links(), link);
        if (i < 0 || _edges[i].Lanes == profile) return false;
        _edges[i] = _edges[i] with { Lanes = profile };
        Changed(link.Kind);
        MergeStraightRuns();
        return true;
    }

    internal bool AddEdge(InfrastructureKind kind, int x0, int y0, int x1, int y1, HighwayLanes? lanes = null, RailSpec? rail = null)
    {
        if ((x0 == x1 && y0 == y1) || HasExact(kind, x0, y0, x1, y1, rail))
            return false;
        AppendEdge(new InfrastructureEdge(NodeAt(x0, y0), NodeAt(x1, y1), kind, Lanes: lanes, Rail: kind == InfrastructureKind.Railway ? RailSpec.Normalize(rail) : null));
        return true;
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

    private bool Covered(InfrastructureKind kind, int x0, int y0, int x1, int y1, RailSpec? rail)
    {
        long dx = x1 - x0;
        long dy = y1 - y0;
        var length = dx * dx + dy * dy;
        if (length == 0)
            return true;
        var spans = new List<(long Start, long End)>();
        foreach (int index in Nearby(new(kind, x0, y0, x1, y1)))
        {
            var link = Link(index);
            if (link.Kind != kind || (kind == InfrastructureKind.Railway && link.Rail?.Mode != RailSpec.Normalize(rail).Mode))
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

    private bool HasExact(InfrastructureKind kind, int x0, int y0, int x1, int y1, RailSpec? rail)
    {
        if (!_at.TryGetValue((x0, y0), out var from) || !_at.TryGetValue((x1, y1), out var to))
            return false;
        return HasExactIds(kind, from, to, rail);
    }

    private bool HasExactIds(InfrastructureKind kind, int from, int to, RailSpec? rail = null)
    {
        foreach (int index in Incident(from, kind))
        {
            var edge = _edges[index];
            if (edge.Kind == kind && (kind != InfrastructureKind.Railway || edge.Rail?.Mode == RailSpec.Normalize(rail).Mode)
                && ((edge.From == from && edge.To == to) || (edge.From == to && edge.To == from)))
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
        _nodes.Add(_byId[id] = new InfrastructureNode(id, (int)MathF.Round(x), (int)MathF.Round(y), x, y, true));
        return id;
    }

    private int NodeAt(int x, int y)
    {
        if (_at.TryGetValue((x, y), out var id))
            return id;
        id = _nextId++;
        _nodes.Add(_byId[id] = new InfrastructureNode(id, x, y));
        _at[(x, y)] = id;
        return id;
    }
}

public static class CityPlan
{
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
