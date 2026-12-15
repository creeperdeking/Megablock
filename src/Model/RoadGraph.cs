using P = Megablock.EditorDefaults;
namespace Megablock;

public readonly record struct RoadGraphNode(double XCells, double YCells);

public enum RoadKind { Boulevard, Highway, Ramp, Connector }

/// <summary>One permitted direction of a road segment.</summary>
public readonly record struct RoadLink(
    int From,
    int To,
    double LengthMeters,
    double TimeSeconds,
    double CapacityPerHour,
    int Opposite)
{
    public RoadKind Kind { get; init; }

    public int RampSide { get; init; }

    public int BoulevardLanes { get; init; }

    internal int Lanes => Kind switch
    {
        // The narrowest imported ramp tier represents a single lane.
        RoadKind.Highway or RoadKind.Ramp or RoadKind.Connector =>
            Math.Max(1, (int)Math.Ceiling(CapacityPerHour / EditorDefaults.Roads.NominalVehiclesPerLaneHour)),
        _ => BoulevardLanes == 0 ? EditorDefaults.Roads.ThroughLanes : BoulevardLanes
    };
}

/// <summary>Directed roads and the frontage nodes touching each block.</summary>
internal sealed class RoadGraph
{
    private RoadGraph(
        RoadGraphNode[] nodes,
        RoadLink[] links,
        int[][] outgoing,
        int[][] incoming,
        int[][] accessNodes)
    {
        Nodes = nodes;
        Links = links;
        Outgoing = outgoing;
        Incoming = incoming;
        AccessNodes = accessNodes;
    }

    public RoadGraphNode[] Nodes { get; }
    public RoadLink[] Links { get; }
    public int[][] Outgoing { get; }
    public int[][] Incoming { get; }
    public int[][] AccessNodes { get; }

    internal static RoadGraph FromParcels(IReadOnlyList<MapParcel> parcels,
        HighwayPlan? highways = null, IReadOnlyList<PerimeterRoad>? perimeterRoads = null)
    {
        const double speed = P.Roads.BoulevardSpeedKmh / 3.6;
        var segments = PerimeterRoad.Edges(parcels, perimeterRoads, checkInteriors: true)
            .ConvertAll(r => r.Vertical ? new Segment(r.At, r.Start, r.At, r.End, r.Lanes)
                : new Segment(r.Start, r.At, r.End, r.At, r.Lanes));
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

        if (highways is { SurfaceRoads.Length: >0 })
            ConnectSurfaceRoads(segments,highways);

        var nodes = new List<RoadGraphNode>();
        var indexOf = new Dictionary<(long X, long Y), int>();
        int At(double x, double y)
        {
            var key = ((long)Math.Round(x * 1000d), (long)Math.Round(y * 1000d));
            if (indexOf.TryGetValue(key, out var found))
                return found;
            indexOf[key] = nodes.Count;
            nodes.Add(new RoadGraphNode(x, y));
            return nodes.Count - 1;
        }

        var links = new List<RoadLink>();
        foreach (var segment in segments)
        {
            if (Math.Abs(segment.X1 - segment.X0) + Math.Abs(segment.Y1 - segment.Y0) < 1e-4)
                continue;
            var from = At(segment.X0, segment.Y0);
            var to = At(segment.X1, segment.Y1);
            if (from == to)
                continue;
            double dx=segment.X1-segment.X0, dy=segment.Y1-segment.Y0;
            var meters = Math.Sqrt(dx*dx+dy*dy) * EditorConstants.CellSizeMeters;
            var time = meters / speed;
            var first = links.Count;
            var capacity = segment.Lanes * EditorDefaults.Roads.NominalVehiclesPerLaneHour;
            int width = segment.Lanes == PerimeterRoad.DefaultLanes ? 0 : segment.Lanes;
            links.Add(new RoadLink(from, to, meters, time, capacity, first + 1) { BoulevardLanes = width });
            links.Add(new RoadLink(to, from, meters, time, capacity, first) { BoulevardLanes = width });
        }

        highways?.Append(nodes,links,At);

        // Accesses were appended in parcel order, including gaps for
        // invalid parcels. Consume each once.
        int cursor=0;
        var accessNodes = new int[parcels.Count][];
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

            accessNodes[index] = nodesHere.ToArray();
        }

        return Finish(nodes, links, accessNodes);
    }

    private static RoadGraph Finish(List<RoadGraphNode> nodes, List<RoadLink> links, int[][] accessNodes)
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

        return new RoadGraph(nodes.ToArray(), links.ToArray(), outgoing, incoming, accessNodes);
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

    private readonly record struct Segment(double X0, double Y0, double X1, double Y1, int Lanes);
}
