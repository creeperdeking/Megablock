namespace Megablock;

/// <summary>One placed block as a traffic source and sink. Coordinates are cells.</summary>
public readonly record struct TrafficParcel(
    int X,
    int Y,
    int Width,
    int Height,
    double Population,
    double Jobs,
    double CommercialFloorM2)
{
    // Used only by the employment planner. Keep legacy traffic fixtures identical.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public QualificationMix Skills { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? ResidentWorkerShare { get; init; }

    public double Workers(double cityShare)
    {
        double share = ResidentWorkerShare ?? cityShare;
        if (!(share >= 0 && share <= 1)) throw new InvalidOperationException("Invalid worker share.");
        return Math.Max(0, Population) * share;
    }

    public static int Find(TrafficParcel[] parcels, double x, double y)
    {
        for (var i = parcels.Length - 1; i >= 0; i--)
        {
            var p = parcels[i];
            if (x >= p.X && y >= p.Y && x < p.X + p.Width && y < p.Y + p.Height)
                return i;
        }
        return -1;
    }
}

public readonly record struct TrafficNode(double XCells, double YCells);

/// <summary>One permitted direction of a boulevard segment. Connectors are not links.</summary>
public readonly record struct TrafficLink(
    int From,
    int To,
    double LengthMeters,
    double TimeSeconds,
    double CapacityPerHour,
    int RoadId,
    int Opposite);

public readonly record struct ParcelGate(int[] AccessNodes, double ConnectorSeconds, double IntrablockSeconds);

/// <summary>
/// Directed boulevard graph. Block centroids are not nodes: a search starts at a block's
/// own access points, so a route cannot cross another block's interior.
/// </summary>
public sealed class BoulevardGraph
{
    private BoulevardGraph(
        TrafficNode[] nodes,
        TrafficLink[] links,
        int[][] outgoing,
        int[][] incoming,
        ParcelGate[] gates)
    {
        Nodes = nodes;
        Links = links;
        Outgoing = outgoing;
        Incoming = incoming;
        Gates = gates;
    }

    public TrafficNode[] Nodes { get; }
    public TrafficLink[] Links { get; }
    public int[][] Outgoing { get; }
    public int[][] Incoming { get; }
    public ParcelGate[] Gates { get; }

    public RouteSearch Route(int parcel, bool towardOrigin, bool openOnly = false)
    {
        var count = Nodes.Length;
        var distance = new double[count];
        var previous = new int[count];
        Array.Fill(distance, double.PositiveInfinity);
        Array.Fill(previous, -1);
        var queue = new PriorityQueue<int, double>();
        if (parcel >= 0 && parcel < Gates.Length)
        {
            var seed = Gates[parcel].ConnectorSeconds;
            foreach (var access in Gates[parcel].AccessNodes)
            {
                if (access < 0 || access >= count || seed >= distance[access])
                    continue;
                distance[access] = seed;
                queue.Enqueue(access, seed + access * 1e-9);
            }
        }

        var adjacent = towardOrigin ? Incoming : Outgoing;
        while (queue.TryDequeue(out var node, out _))
        {
            var soFar = distance[node];
            if (double.IsPositiveInfinity(soFar))
                continue;
            foreach (var link in adjacent[node])
            {
                var edge = Links[link];
                if (openOnly && !(edge.CapacityPerHour > 0))
                    continue;
                var next = towardOrigin ? edge.From : edge.To;
                var time = soFar + edge.TimeSeconds;
                if (time >= distance[next])
                    continue;
                distance[next] = time;
                previous[next] = link;
                queue.Enqueue(next, time + next * 1e-9);
            }
        }

        return new RouteSearch(parcel, distance, previous);
    }

    public double TimeTo(RouteSearch search, int parcel)
    {
        if (parcel < 0 || parcel >= Gates.Length)
            return double.PositiveInfinity;
        if (parcel == search.Origin)
            return Gates[parcel].IntrablockSeconds;
        var best = double.PositiveInfinity;
        foreach (var access in Gates[parcel].AccessNodes)
        {
            if (access < 0 || access >= search.Distance.Length)
                continue;
            var time = search.Distance[access] + Gates[parcel].ConnectorSeconds;
            if (time < best)
                best = time;
        }

        return best;
    }

    public int[] PathTo(RouteSearch search, int parcel, bool towardOrigin)
    {
        if (parcel == search.Origin || !TryAccess(search, parcel, out var node))
            return Array.Empty<int>();
        var steps = new List<int>();
        var guard = 0;
        while (node >= 0 && node < search.Previous.Length && search.Previous[node] >= 0 && guard++ <= Links.Length)
        {
            var link = search.Previous[node];
            steps.Add(link);
            node = towardOrigin ? Links[link].To : Links[link].From;
        }

        if (!towardOrigin)
            steps.Reverse();
        return steps.ToArray();
    }

    public int HitLink(double cellX, double cellY, double maxDistance)
    {
        var bestRoad = -1;
        var best = maxDistance * maxDistance;
        for (var index = 0; index < Links.Length; index++)
        {
            var link = Links[index];
            if (link.Opposite >= 0 && index > link.Opposite)
                continue;
            var from = Nodes[link.From];
            var to = Nodes[link.To];
            var distance = DistanceSquared(cellX, cellY, from.XCells, from.YCells, to.XCells, to.YCells);
            if (distance >= best)
                continue;
            best = distance;
            bestRoad = link.RoadId;
        }

        if (bestRoad < 0)
            return -1;
        var chosen = -1;
        var side = double.NegativeInfinity;
        for (var index = 0; index < Links.Length; index++)
        {
            if (Links[index].RoadId != bestRoad)
                continue;
            var from = Nodes[Links[index].From];
            var to = Nodes[Links[index].To];
            var dx = to.XCells - from.XCells;
            var dy = to.YCells - from.YCells;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-9)
                continue;
            var right = ((cellY - from.YCells) * dx - (cellX - from.XCells) * dy) / length;
            if (right > side)
            {
                side = right;
                chosen = index;
            }
        }

        return chosen;
    }

    public static BoulevardGraph FromParcels(IReadOnlyList<TrafficParcel> parcels, TrafficSettings settings)
    {
        var speed = settings.BoulevardSpeedKmh > 0 ? settings.BoulevardSpeedKmh / 3.6 : 50d / 3.6;
        var capacity = IntersectionModel.RunningCapacityPerHour;
        var connector = Math.Max(0d, settings.AccessSeconds);
        var intrablock = settings.IntrablockSeconds > 0 ? settings.IntrablockSeconds : 120d;

        var segments = Boundaries(parcels);
        var accesses = new List<(int Parcel, double X, double Y)>();
        for (var index = 0; index < parcels.Count; index++)
        {
            var parcel = parcels[index];
            if (parcel.Width <= 0 || parcel.Height <= 0)
                continue;
            const double share = 0.5;
            accesses.Add((index, parcel.X, parcel.Y + share * parcel.Height));
            accesses.Add((index, parcel.X + parcel.Width, parcel.Y + share * parcel.Height));
            accesses.Add((index, parcel.X + share * parcel.Width, parcel.Y));
            accesses.Add((index, parcel.X + share * parcel.Width, parcel.Y + parcel.Height));
        }

        foreach (var access in accesses)
            Split(segments, access.X, access.Y);

        var nodes = new List<TrafficNode>();
        var indexOf = new Dictionary<(long X, long Y), int>();
        int At(double x, double y)
        {
            var key = ((long)Math.Round(x * 1000d), (long)Math.Round(y * 1000d));
            if (indexOf.TryGetValue(key, out var found))
                return found;
            indexOf[key] = nodes.Count;
            nodes.Add(new TrafficNode(x, y));
            return nodes.Count - 1;
        }

        var links = new List<TrafficLink>();
        var road = 0;
        foreach (var segment in segments)
        {
            if (Math.Abs(segment.X1 - segment.X0) + Math.Abs(segment.Y1 - segment.Y0) < 1e-4)
                continue;
            var from = At(segment.X0, segment.Y0);
            var to = At(segment.X1, segment.Y1);
            if (from == to)
                continue;
            var meters = (Math.Abs(segment.X1 - segment.X0) + Math.Abs(segment.Y1 - segment.Y0)) * SimConstants.CellSizeMeters;
            var time = meters / speed;
            var first = links.Count;
            links.Add(new TrafficLink(from, to, meters, time, capacity, road, first + 1));
            links.Add(new TrafficLink(to, from, meters, time, capacity, road, first));
            road++;
        }

        var gates = new ParcelGate[parcels.Count];
        for (var index = 0; index < parcels.Count; index++)
        {
            var nodesHere = new List<int>();
            foreach (var access in accesses)
            {
                if (access.Parcel != index)
                    continue;
                var key = ((long)Math.Round(access.X * 1000d), (long)Math.Round(access.Y * 1000d));
                if (indexOf.TryGetValue(key, out var node) && !nodesHere.Contains(node))
                    nodesHere.Add(node);
            }

            gates[index] = new ParcelGate(nodesHere.ToArray(), connector, intrablock);
        }

        return Finish(nodes, links, gates);
    }

    public static BoulevardGraph FromDirected(
        (double X, double Y)[] nodes,
        (int From, int To, double LengthMeters, double SpeedMps, double CapacityPerHour)[] edges,
        (int Parcel, int Access)[] accesses,
        int parcelCount,
        double connectorSeconds,
        double intrablockSeconds)
    {
        var built = new List<TrafficNode>(nodes.Length);
        foreach (var node in nodes)
            built.Add(new TrafficNode(node.X, node.Y));
        var links = new List<TrafficLink>(edges.Length);
        for (var index = 0; index < edges.Length; index++)
        {
            var edge = edges[index];
            var speed = edge.SpeedMps > 0 ? edge.SpeedMps : 1d;
            var opposite = -1;
            for (var other = 0; other < edges.Length; other++)
            {
                if (edges[other].From == edge.To && edges[other].To == edge.From)
                {
                    opposite = other;
                    break;
                }
            }

            links.Add(new TrafficLink(
                edge.From,
                edge.To,
                Math.Max(0d, edge.LengthMeters),
                Math.Max(0d, edge.LengthMeters) / speed,
                edge.CapacityPerHour,
                index,
                opposite));
        }

        var gates = new ParcelGate[parcelCount];
        var byParcel = new List<int>[parcelCount];
        for (var index = 0; index < parcelCount; index++)
            byParcel[index] = new List<int>();
        foreach (var access in accesses)
        {
            if (access.Parcel >= 0 && access.Parcel < parcelCount)
                byParcel[access.Parcel].Add(access.Access);
        }

        for (var index = 0; index < parcelCount; index++)
            gates[index] = new ParcelGate(byParcel[index].Distinct().ToArray(), connectorSeconds, intrablockSeconds);
        return Finish(built, links, gates);
    }

    private bool TryAccess(RouteSearch search, int parcel, out int node)
    {
        node = -1;
        var best = double.PositiveInfinity;
        foreach (var access in Gates[parcel].AccessNodes)
        {
            if (access < 0 || access >= search.Distance.Length || search.Distance[access] >= best)
                continue;
            best = search.Distance[access];
            node = access;
        }

        return node >= 0 && !double.IsPositiveInfinity(best);
    }

    private static BoulevardGraph Finish(List<TrafficNode> nodes, List<TrafficLink> links, ParcelGate[] gates)
    {
        var outgoing = new int[nodes.Count][];
        var incoming = new int[nodes.Count][];
        var outLists = new List<int>[nodes.Count];
        var inLists = new List<int>[nodes.Count];
        for (var index = 0; index < nodes.Count; index++)
        {
            outLists[index] = new List<int>();
            inLists[index] = new List<int>();
        }

        for (var index = 0; index < links.Count; index++)
        {
            outLists[links[index].From].Add(index);
            inLists[links[index].To].Add(index);
        }

        for (var index = 0; index < nodes.Count; index++)
        {
            outLists[index].Sort();
            inLists[index].Sort();
            outgoing[index] = outLists[index].ToArray();
            incoming[index] = inLists[index].ToArray();
        }

        return new BoulevardGraph(nodes.ToArray(), links.ToArray(), outgoing, incoming, gates);
    }

    private static List<Segment> Boundaries(IReadOnlyList<TrafficParcel> parcels)
    {
        var vertical = new List<(double X, double Y0, double Y1)>();
        var horizontal = new List<(double Y, double X0, double X1)>();
        foreach (var parcel in parcels)
        {
            if (parcel.Width <= 0 || parcel.Height <= 0)
                continue;
            vertical.Add((parcel.X, parcel.Y, parcel.Y + parcel.Height));
            vertical.Add((parcel.X + parcel.Width, parcel.Y, parcel.Y + parcel.Height));
            horizontal.Add((parcel.Y, parcel.X, parcel.X + parcel.Width));
            horizontal.Add((parcel.Y + parcel.Height, parcel.X, parcel.X + parcel.Width));
        }

        var segments = new List<Segment>();
        foreach (var group in vertical.GroupBy(edge => Math.Round(edge.X, 3)))
            Cover(group.Key, group.Select(edge => (edge.Y0, edge.Y1)), parcels, vertical: true, segments);
        foreach (var group in horizontal.GroupBy(edge => Math.Round(edge.Y, 3)))
            Cover(group.Key, group.Select(edge => (edge.X0, edge.X1)), parcels, vertical: false, segments);
        return segments;
    }

    private static void Cover(
        double fixedAt,
        IEnumerable<(double From, double To)> spans,
        IReadOnlyList<TrafficParcel> parcels,
        bool vertical,
        List<Segment> segments)
    {
        var cuts = new SortedSet<long>();
        var intervals = new List<(double From, double To)>();
        foreach (var span in spans)
        {
            var from = Math.Min(span.From, span.To);
            var to = Math.Max(span.From, span.To);
            if (to - from < 1e-6)
                continue;
            intervals.Add((from, to));
            cuts.Add((long)Math.Round(from * 1000d));
            cuts.Add((long)Math.Round(to * 1000d));
        }

        var points = cuts.ToArray();
        for (var index = 0; index < points.Length - 1; index++)
        {
            var from = points[index] / 1000d;
            var to = points[index + 1] / 1000d;
            if (to - from < 1e-4)
                continue;
            var mid = (from + to) * 0.5;
            var covered = false;
            foreach (var interval in intervals)
            {
                if (interval.From - 1e-6 <= mid && mid <= interval.To + 1e-6)
                {
                    covered = true;
                    break;
                }
            }

            if (!covered)
                continue;
            var x = vertical ? fixedAt : mid;
            var y = vertical ? mid : fixedAt;
            if (parcels.Any(parcel => StrictlyInside(parcel, x, y)))
                continue;
            segments.Add(vertical
                ? new Segment(fixedAt, from, fixedAt, to)
                : new Segment(from, fixedAt, to, fixedAt));
        }
    }

    private static void Split(List<Segment> segments, double x, double y)
    {
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            if (!OnSegment(segment, x, y, out var atEnd))
                continue;
            if (atEnd)
                return;
            segments[index] = new Segment(segment.X0, segment.Y0, x, y);
            segments.Add(new Segment(x, y, segment.X1, segment.Y1));
            return;
        }
    }

    private static bool OnSegment(Segment segment, double x, double y, out bool atEnd)
    {
        atEnd = false;
        var vertical = Math.Abs(segment.X0 - segment.X1) <= 1e-4;
        if (vertical)
        {
            if (Math.Abs(x - segment.X0) > 1e-3)
                return false;
            var low = Math.Min(segment.Y0, segment.Y1);
            var high = Math.Max(segment.Y0, segment.Y1);
            if (y < low - 1e-4 || y > high + 1e-4)
                return false;
            atEnd = Math.Abs(y - low) <= 1e-3 || Math.Abs(y - high) <= 1e-3;
            return true;
        }

        if (Math.Abs(y - segment.Y0) > 1e-3 || Math.Abs(segment.Y0 - segment.Y1) > 1e-3)
            return false;
        var left = Math.Min(segment.X0, segment.X1);
        var right = Math.Max(segment.X0, segment.X1);
        if (x < left - 1e-4 || x > right + 1e-4)
            return false;
        atEnd = Math.Abs(x - left) <= 1e-3 || Math.Abs(x - right) <= 1e-3;
        return true;
    }

    private static bool StrictlyInside(TrafficParcel parcel, double x, double y) =>
        parcel.Width > 0 && parcel.Height > 0
        && x > parcel.X + 1e-6 && x < parcel.X + parcel.Width - 1e-6
        && y > parcel.Y + 1e-6 && y < parcel.Y + parcel.Height - 1e-6;

    private static double DistanceSquared(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var length = dx * dx + dy * dy;
        var t = length <= 1e-12 ? 0d : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / length, 0d, 1d);
        var qx = ax + t * dx - px;
        var qy = ay + t * dy - py;
        return qx * qx + qy * qy;
    }

    private readonly record struct Segment(double X0, double Y0, double X1, double Y1);
}

public sealed class RouteSearch
{
    public RouteSearch(int origin, double[] distance, int[] previous)
    {
        Origin = origin;
        Distance = distance;
        Previous = previous;
    }

    public int Origin { get; }
    public double[] Distance { get; }
    public int[] Previous { get; }
}
