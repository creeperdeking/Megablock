using P = Megablock.SimulationParameters;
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
    public BlockParking? Parking { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public QualificationPlan? Qualifications { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? ResidentWorkerShare { get; init; }

    public double Workers(double cityShare)
    {
        double share = ResidentWorkerShare ?? cityShare;
        if (!(share >= 0 && share <= 1)) throw new InvalidOperationException("Invalid worker share.");
        return Math.Max(0, Population) * share;
    }

    // Sparse merged areas have holes. Only member squares count as land.
    [System.Text.Json.Serialization.JsonInclude, System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal (int X,int Y)[]? Footprint { get; init; }
    internal IEnumerable<TrafficParcel> Pieces()
    {
        if (Footprint==null) { yield return this; yield break; }
        foreach (var tile in Footprint)
            yield return this with { X=tile.X,Y=tile.Y,Width=SimConstants.BlockCells,
                Height=SimConstants.BlockCells,Footprint=null };
    }

    public static int Find(TrafficParcel[] parcels, double x, double y)
    {
        for (var i = parcels.Length - 1; i >= 0; i--)
        {
            var p = parcels[i];
            if (x >= p.X && y >= p.Y && x < p.X + p.Width && y < p.Y + p.Height)
            {
                if (p.Footprint==null || p.Pieces().Any(b=>x>=b.X && y>=b.Y && x<b.X+b.Width && y<b.Y+b.Height))
                    return i;
            }
        }
        return -1;
    }
}

public readonly record struct TrafficNode(double XCells, double YCells);

public enum RoadKind { Boulevard, Highway, Ramp, Connector }

/// <summary>One permitted direction of a road segment.</summary>
public readonly record struct TrafficLink(
    int From,
    int To,
    double LengthMeters,
    double TimeSeconds,
    double CapacityPerHour,
    int RoadId,
    int Opposite)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public RoadKind Kind { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RampSide { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int BoulevardLanes { get; init; }

    internal int Lanes => Kind switch
    {
        // A minor ramp meters one physical lane at half rate.
        RoadKind.Highway or RoadKind.Ramp or RoadKind.Connector =>
            Math.Max(1, (int)Math.Ceiling(CapacityPerHour / IntersectionModel.SaturationFlowPerLane)),
        _ => BoulevardLanes == 0 ? RoadFlow.ThroughLanes : BoulevardLanes
    };
}

public readonly record struct ParcelGate(int[] AccessNodes, double ConnectorSeconds, double IntrablockSeconds);

/// <summary>
/// Directed boulevard graph. Block centroids are not nodes: a search starts at a block's
/// own access points, so a route cannot cross another block's interior.
/// </summary>
public sealed class BoulevardGraph
{
    [System.Text.Json.Serialization.JsonConstructor]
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

    internal BoulevardGraph WithGates(ParcelGate[] gates) => new(Nodes,Links,Outgoing,Incoming,gates);

    public RouteSearch Route(int parcel,bool towardOrigin) =>
        Route(parcel,towardOrigin,new double[Nodes.Length],new PriorityQueue<int,double>());

    internal RouteSearch Route(int parcel,bool towardOrigin,double[] distance,PriorityQueue<int,double> queue,
        double limit = double.PositiveInfinity)
    {
        var count=Nodes.Length;
        Array.Fill(distance,double.PositiveInfinity);
        queue.Clear();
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
                if (!(edge.CapacityPerHour > 0))
                    continue;
                var next = towardOrigin ? edge.From : edge.To;
                var time = soFar + edge.TimeSeconds;
                if (time > limit || time >= distance[next])
                    continue;
                distance[next] = time;
                queue.Enqueue(next, time + next * 1e-9);
            }
        }

        return new RouteSearch(parcel, distance);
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

    public static BoulevardGraph FromParcels(IReadOnlyList<TrafficParcel> parcels, TrafficSettings settings) =>
        FromParcels(parcels,settings,null);

    internal static BoulevardGraph FromParcels(IReadOnlyList<TrafficParcel> parcels, TrafficSettings settings,
        HighwayPlan? highways, IReadOnlyList<PerimeterRoad>? perimeterRoads = null)
    {
        using var stage=SimulationProfile.Stage("perimeter segments");
        var speed = settings.BoulevardSpeedKmh > 0 ? settings.BoulevardSpeedKmh / 3.6 : P.Traffic.BoulevardSpeedKmh / 3.6;
        var connector = Math.Max(0d, settings.AccessSeconds);
        var intrablock = settings.IntrablockSeconds > 0 ? settings.IntrablockSeconds : 120d;

        var segments = PerimeterRoad.Edges(parcels, perimeterRoads, checkInteriors: true)
            .ConvertAll(r => r.Vertical ? new Segment(r.At, r.Start, r.At, r.End, r.Lanes)
                : new Segment(r.Start, r.At, r.End, r.At, r.Lanes));
        stage.Next("split access and exit points");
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
        if (highways != null)
            foreach (var exit in highways.Exits)
                Split(segments,exit.X,exit.Y);

        stage.Next("connect surface roads");
        if (highways is { SurfaceRoads.Length: >0 })
            ConnectSurfaceRoads(segments,highways);
        stage.Next("build nodes and links");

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
            double dx=segment.X1-segment.X0, dy=segment.Y1-segment.Y0;
            var meters = Math.Sqrt(dx*dx+dy*dy) * SimConstants.CellSizeMeters;
            var time = meters / speed;
            var first = links.Count;
            var capacity = segment.Lanes * IntersectionModel.SaturationFlowPerLane;
            int width = segment.Lanes == PerimeterRoad.DefaultLanes ? 0 : segment.Lanes;
            links.Add(new TrafficLink(from, to, meters, time, capacity, road, first + 1) { BoulevardLanes = width });
            links.Add(new TrafficLink(to, from, meters, time, capacity, road, first) { BoulevardLanes = width });
            road++;
        }

        highways?.Append(nodes,links,At);
        stage.Next("build parcel gates");

        // Accesses were appended in parcel order, including gaps for
        // invalid parcels. Consume each once.
        int cursor=0;
        var gates = new ParcelGate[parcels.Count];
        for (var index = 0; index < parcels.Count; index++)
        {
            var nodesHere = new List<int>();
            while (cursor<accesses.Count && accesses[cursor].Parcel==index)
            {
                var access=accesses[cursor++];
                var key = ((long)Math.Round(access.X * 1000d), (long)Math.Round(access.Y * 1000d));
                if (indexOf.TryGetValue(key, out var node) && !nodesHere.Contains(node))
                    nodesHere.Add(node);
            }

            gates[index] = parcels[index].Parking!=null
                ? new ParcelGate(nodesHere.ToArray(),ParkingPlan.CirculationSeconds,ParkingPlan.CirculationSeconds)
                : new ParcelGate(nodesHere.ToArray(), connector, intrablock);
        }

        stage.Next("road adjacency");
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

    // The infrastructure network already splits streets at crossings with
    // other drawn streets. Here join their ends to frontages and cut them
    // at block corners, shared edges and explicit ramps.
    private static void ConnectSurfaceRoads(List<Segment> segments,HighwayPlan plan)
    {
        foreach (var r in plan.SurfaceRoads)
        {
            Split(segments,r.X0,r.Y0);
            Split(segments,r.X1,r.Y1);
        }
        int borders=segments.Count;
        var exits=plan.Exits.ToArray();
        foreach (var r in plan.SurfaceRoads)
        {
            double dx=r.X1-r.X0, dy=r.Y1-r.Y0;
            var cuts=new SortedSet<double> {0,1};
            var covered=new List<(double Start,double End)>();
            double Cut(double x,double y)
            {
                double t=dx!=0 ? (x-r.X0)/dx : (y-r.Y0)/dy;
                if (Math.Abs(r.X0+dx*t-x)>1e-5 || Math.Abs(r.Y0+dy*t-y)>1e-5) return double.NaN;
                if (t>0 && t<1) cuts.Add(t);
                return t;
            }
            for (int i=0;i<borders;i++)
            {
                var s=segments[i];
                if (Math.Max(s.X0,s.X1)<Math.Min(r.X0,r.X1) || Math.Min(s.X0,s.X1)>Math.Max(r.X0,r.X1) ||
                    Math.Max(s.Y0,s.Y1)<Math.Min(r.Y0,r.Y1) || Math.Min(s.Y0,s.Y1)>Math.Max(r.Y0,r.Y1)) continue;
                double a=Cut(s.X0,s.Y0), b=Cut(s.X1,s.Y1);
                // A later stamp can supply the same street. Its perimeter
                // takes over that interval without adding parallel capacity.
                if (double.IsFinite(a) && double.IsFinite(b)) covered.Add((Math.Min(a,b),Math.Max(a,b)));
            }
            foreach (var exit in exits) Cut(exit.X,exit.Y);
            double last=0;
            foreach (double t in cuts)
            {
                if (t>last && !covered.Any(c=>c.Start<=last && c.End>=t))
                    segments.Add(new(r.X0+dx*last,r.Y0+dy*last,r.X0+dx*t,r.Y0+dy*t,
                        (r.Lanes ?? SurfaceRoad.Default).Forward));
                last=t;
            }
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
            segments[index] = segment with { X1 = x, Y1 = y };
            segments.Add(segment with { X0 = x, Y0 = y });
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

    private readonly record struct Segment(double X0, double Y0, double X1, double Y1, int Lanes);
}

public readonly record struct RouteSearch(int Origin, double[] Distance);
