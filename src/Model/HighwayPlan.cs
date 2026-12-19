using P = Megablock.EditorDefaults;
namespace Megablock;

/// <summary>Direction identifies the carriageway even at a separated crossing.
/// Coordinates are cells, direction is unsigned and reduced to lowest terms.</summary>
public readonly record struct HighwayExit(double X, double Y, int Dx, int Dy,
    RampPair? Ramps = null)
{
    internal HighwayExit Site => new(X,Y,Dx,Dy);
}

/// <summary>Frozen highway geometry and automatic exits shared by map and simulation.</summary>
internal sealed class HighwayPlan
{
    internal const double SpeedKmh = P.Roads.SpeedKmh;
    internal const double MinimumSpacingMeters = P.Roads.MinimumSpacingMeters;
    internal const int Lanes = P.Roads.Lanes;
    internal const double RampMeters = P.Roads.RampMeters;
    internal const double RampSpeedKmh = P.Roads.RampSpeedKmh;

    private readonly List<RoadGraphNode> _nodes = new();
    private readonly List<(int[] Nodes, HighwayLanes Lanes)> _runs = new();
    private readonly Dictionary<int,HighwayTurn[]> _turns = new();
    private readonly Dictionary<int,HighwayExit> _installed = new();
    private readonly Dictionary<int,HighwayExit> _crossings = new();
    private readonly HashSet<int> _arterials = new();
    internal InfrastructureLink[] SurfaceRoads { get; }
    internal IEnumerable<HighwayExit> Exits => _installed.Values;
    internal IEnumerable<HighwayExit> Crossings => _crossings.Values;
    internal IEnumerable<HighwayExit> ArterialCrossings => _arterials.Select(i => _crossings[i]);

    internal static HighwayPlan Capture(CityDocument city, IReadOnlyList<MapParcel> parcels)
    {
        var links = city.Infrastructure.Links();
        var highways = links.Where(l => l.Kind == InfrastructureKind.Highway &&
            (l.X0 != l.X1 || l.Y0 != l.Y1)).Distinct().ToArray();
        var connected = city.HighwayJunctions.Where(j => j.Kind == HighwayJunctionKind.Connected && j.Turns is { Length: > 0 })
            .ToDictionary(j => (j.X,j.Y), j => j.Turns!);
        return new HighwayPlan(highways, connected, parcels, city,
            links.Where(l=>l.Kind==InfrastructureKind.SurfaceRoad).ToArray());
    }

    // Closed bounds include both parcels at a grid line and all four at
    // corners. The original exact intersection tests still decide eligibility.
    private sealed class CrossingIndex(int size, int count)
    {
        private readonly Dictionary<(int, int), List<int>> _bins = new();
        private readonly int[] _seen = new int[count];
        private int _query;

        public void Add(int i, int x0, int y0, int x1, int y1)
        {
            for (int x = Math.Min(x0, x1) / size; x <= Math.Max(x0, x1) / size; x++)
            for (int y = Math.Min(y0, y1) / size; y <= Math.Max(y0, y1) / size; y++)
            {
                if (!_bins.TryGetValue((x, y), out var list)) _bins[(x, y)] = list = [];
                list.Add(i);
            }
        }

        public IEnumerable<int> Along(InfrastructureLink h)
        {
            _query++;
            int dx = h.X1 - h.X0, dy = h.Y1 - h.Y0;
            int steps = (Math.Max(Math.Abs(dx), Math.Abs(dy)) + size - 1) / size;
            int x = h.X0 / size, y = h.Y0 / size;
            for (int s = 1; s <= steps; s++)
            {
                // Each slice spans at most one bucket per axis.
                int nx = (int)(((long)h.X0 * steps + (long)s * dx) / steps / size);
                int ny = (int)(((long)h.Y0 * steps + (long)s * dy) / steps / size);
                for (int bx = Math.Min(x, nx); bx <= Math.Max(x, nx); bx++)
                for (int by = Math.Min(y, ny); by <= Math.Max(y, ny); by++)
                    if (_bins.TryGetValue((bx, by), out var list))
                        foreach (int i in list)
                            if (_seen[i] != _query)
                            {
                                _seen[i] = _query;
                                yield return i;
                            }
                (x, y) = (nx, ny);
            }
        }
    }

    private HighwayPlan(InfrastructureLink[] highways, Dictionary<(int,int),HighwayTurn[]> connected,
        IReadOnlyList<MapParcel> parcels, CityDocument city, InfrastructureLink[] roads)
    {
        SurfaceRoads=roads;
        // InfrastructureNetwork already cuts highways at highway intersections.
        // At an overpass only opposite arms share a node. Two arms can bend.
        var degree = highways.SelectMany(l => new[] { (l.X0,l.Y0), (l.X1,l.Y1) })
            .GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
        var ids = new Dictionary<HighwayExit,int>();
        var paths = new List<List<int>>();
        int Node(HighwayExit key)
        {
            if (ids.TryGetValue(key,out int id)) return id;
            ids[key] = id = _nodes.Count;
            _nodes.Add(new(key.X,key.Y));
            paths.Add(new());
            return id;
        }

        if (highways.Length == 0) return;
        const int block = EditorConstants.BlockCells, side = EditorConstants.MapBlocks;
        var occupied = new bool[side, side];
        CrossingIndex? blocks = null;
        for (int i = 0; i < parcels.Count; i++)
        {
            var p = parcels[i];
            if (p.Width <= 0 || p.Height <= 0) continue;
            if (p.Width == block && p.Height == block && p.X % block == 0 && p.Y % block == 0 &&
                (uint)(p.X / block) < side && (uint)(p.Y / block) < side)
                occupied[p.X / block, p.Y / block] = true;
            else
                (blocks ??= new(block, parcels.Count)).Add(i, p.X, p.Y, p.X + p.Width, p.Y + p.Height);
        }
        var streets = new CrossingIndex(4 * EditorConstants.BlockCells, roads.Length);
        for (int i = 0; i < roads.Length; i++)
        {
            var r = roads[i];
            streets.Add(i, r.X0, r.Y0, r.X1, r.Y1);
        }

        foreach (var h in highways)
        {
            int dx = h.X1-h.X0, dy = h.Y1-h.Y0;
            int a = Math.Abs(dx), b = Math.Abs(dy);
            while (b != 0) (a,b) = (b,a%b);
            if (dx < 0 || (dx == 0 && dy < 0)) a = -a;
            HighwayExit Site(double x,double y) => new(Math.Round(x,6),Math.Round(y,6),dx/a,dy/a);
            int End(int x,int y)
            {
                if (degree[(x,y)] <= 2) return Node(new(x,y,0,0));
                if (!connected.TryGetValue((x,y), out var turns)) return Node(Site(x,y));
                int id = Node(new(x,y,0,0));
                _turns[id] = turns;
                return id;
            }

            var cuts = new SortedDictionary<double,int> { [0]=End(h.X0,h.Y0), [1]=End(h.X1,h.Y1) };
            void Cross(double t, int low, int high, bool vertical, bool arterial = false)
            {
                if (t < 0 || t > 1) return;
                var site = Site(h.X0+t*dx,h.Y0+t*dy);
                double along = vertical ? site.Y : site.X;
                if (along < low || along > high) return;
                if (!cuts.TryGetValue(t,out int index)) cuts[t] = index = Node(site);
                _crossings.TryAdd(index, site);
                if (arterial) _arterials.Add(index);
            }
            // Visit each transverse grid line once. At exact corners either
            // of the two incident frontages can supply the crossing.
            void GridCuts(int start, int end, bool vertical)
            {
                bool Built(int x, int y) => (uint)x < side && (uint)y < side &&
                    (vertical ? occupied[x, y] : occupied[y, x]);
                if (start == end) return;
                int first = Math.Max(0, (Math.Min(start, end) + block - 1) / block);
                int last = Math.Min(side, Math.Max(start, end) / block);
                for (int i = first; i <= last; i++)
                {
                    double t = (i * block - start) / (double)(end - start);
                    double along = Math.Round(vertical ? h.Y0 + t * dy : h.X0 + t * dx, 6);
                    int j = (int)Math.Floor(along / block);
                    if (Built(i, j) || Built(i - 1, j) ||
                        (along == j * block && (Built(i, j - 1) || Built(i - 1, j - 1))))
                        Cross(t, 0, side * block, vertical);
                }
            }
            GridCuts(h.X0, h.X1, true);
            GridCuts(h.Y0, h.Y1, false);
            foreach (int index in blocks?.Along(h) ?? [])
            {
                var p = parcels[index];
                if (dx!=0)
                {
                    Cross((p.X-h.X0)/(double)dx,p.Y,p.Y+p.Height,true);
                    Cross((p.X+p.Width-h.X0)/(double)dx,p.Y,p.Y+p.Height,true);
                }
                if (dy!=0)
                {
                    Cross((p.Y-h.Y0)/(double)dy,p.X,p.X+p.Width,false);
                    Cross((p.Y+p.Height-h.Y0)/(double)dy,p.X,p.X+p.Width,false);
                }
            }

            // Only transverse meetings are eligible. Without an
            // exit the surface and highway nodes remain separate.
            foreach (int index in streets.Along(h))
            {
                var road = roads[index];
                double rx=road.X1-road.X0, ry=road.Y1-road.Y0;
                double cross=dx*ry-dy*rx;
                if (cross==0) continue;
                double ax=road.X0-h.X0, ay=road.Y0-h.Y0;
                double u=(ax*dy-ay*dx)/cross;
                if (u>=0 && u<=1) Cross((ax*ry-ay*rx)/cross,0,int.MaxValue,true,
                    (road.Lanes ?? SurfaceRoad.Default).Forward >= 2);
            }
            var run = cuts.Values.Distinct().ToArray();
            _runs.Add((run, h.Lanes ?? HighwayLanes.Standard));
            for (int i=1;i<run.Length;i++)
            {
                paths[run[i-1]].Add(run[i]);
                paths[run[i]].Add(run[i-1]);
            }
        }

        AutoHighwayExits.Generate(city, paths, _crossings, _arterials, Meters, _installed);
    }

    private double Meters(int i,int j)
    {
        double x = _nodes[i].XCells-_nodes[j].XCells, y = _nodes[i].YCells-_nodes[j].YCells;
        return Math.Sqrt(x*x+y*y)*EditorConstants.CellSizeMeters;
    }

    // A turn leaves an arrival port and ends at a departure port. Separate ports
    // prevent chaining two connectors to bypass a prohibited movement.
    private readonly record struct Port(int In, int Out, double Setback, int InLanes, int OutLanes);

    internal void Append(List<RoadGraphNode> nodes, List<RoadLink> links, Func<double,double,int> boulevard)
    {
        const double rate = EditorDefaults.Roads.NominalVehiclesPerLaneHour;
        var centers = new Dictionary<int,(int Arm,Port Port)>();
        var junctions = new Dictionary<int,SortedDictionary<int,Port>>();
        int Node(RoadGraphNode point)
        {
            nodes.Add(point);
            return nodes.Count - 1;
        }

        // Ordinary bends join each arriving side to the other departing side.
        Port Center(int id, int arm)
        {
            if (!centers.TryGetValue(id, out var item))
            {
                int a = Node(_nodes[id]);
                bool shared = _turns.Count == 0 || _installed.ContainsKey(id);
                int b = shared ? a : Node(_nodes[id]);
                item = (arm, new Port(a,b,0,0,0));
                centers.Add(id,item);
            }
            return item.Arm == arm ? item.Port : new Port(item.Port.Out,item.Port.In,0,0,0);
        }

        Port End(int id, int other, int incoming, int outgoing, double length)
        {
            var a = _nodes[id];
            var b = _nodes[other];
            double dx = b.XCells - a.XCells, dy = b.YCells - a.YCells;
            int arm = HighwayTurn.Arm(dx,dy);
            if (!_turns.ContainsKey(id)) return Center(id,arm);

            // Take the through distance out of the adjoining mainlines, even
            // when a short stretch lies between two closely spaced junctions.
            double setback = Math.Min(RampMeters / 2, length / 4);
            var point = new RoadGraphNode(a.XCells + dx * setback / length, a.YCells + dy * setback / length);
            var port = new Port(Node(point),Node(point),setback,incoming,outgoing);
            if (!junctions.TryGetValue(id,out var arms)) junctions[id] = arms = new();
            // From the junction side, arrivals leave the approach, and
            // departures receive a through or turning movement.
            arms.Add(arm,port with { In=port.Out, Out=port.In });
            return port;
        }

        void Pair(Port a, Port b, double meters, double speed, double forward, double reverse, RoadKind kind)
        {
            int first = links.Count;
            double seconds = meters * 3.6 / speed;
            if (forward > 0)
                links.Add(new RoadLink(a.Out,b.In,meters,seconds,forward,reverse > 0 ? first+1 : -1)
                    { Kind=kind });
            if (reverse > 0)
                links.Add(new RoadLink(b.Out,a.In,meters,seconds,reverse,forward > 0 ? first : -1)
                    { Kind=kind });
        }

        foreach (var (run,lanes) in _runs)
        {
            int last = run[0];
            foreach (int next in run.AsSpan(1))
            {
                if (next != run[^1] && !_installed.ContainsKey(next)) continue;
                double length = Meters(last,next);
                var a = End(last,next,lanes.Reverse,lanes.Forward,length);
                var b = End(next,last,lanes.Forward,lanes.Reverse,length);
                Pair(a,b,length-a.Setback-b.Setback,SpeedKmh,rate*lanes.Forward,rate*lanes.Reverse,RoadKind.Highway);
                last = next;
            }
        }

        foreach (var (id,arms) in junctions)
        {
            var turns = _turns[id];
            bool exit = _installed.TryGetValue(id,out var site);
            int axis = HighwayTurn.Arm(site.Dx,site.Dy) % 4;
            foreach (var (from,a) in arms)
            {
                if (exit && from % 4 == axis)
                {
                    // A coincident boulevard exit serves its own axis only.
                    var center = Center(id,from);
                    Pair(a,center,a.Setback,SpeedKmh,rate*a.InLanes,rate*a.OutLanes,RoadKind.Highway);
                }
                foreach (var (to,b) in arms)
                {
                    if (to <= from) continue;
                    if (HighwayTurn.Opposite(from) == to)
                    {
                        if (exit && from % 4 == axis) continue;
                        Pair(a,b,a.Setback+b.Setback,SpeedKmh,rate*Math.Min(a.InLanes,b.OutLanes),
                            rate*Math.Min(b.InLanes,a.OutLanes),RoadKind.Highway);
                    }
                    else
                    {
                        int f = Array.Find(turns,t => t.From == from && t.To == to).Lanes;
                        int r = Array.Find(turns,t => t.From == to && t.To == from).Lanes;
                        if (f+r > 0) Pair(a,b,RampMeters,RampSpeedKmh,rate*f,rate*r,RoadKind.Connector);
                    }
                }
            }
        }

        foreach (var (id,site) in _installed)
        {
            int street = boulevard(site.X,site.Y);
            var ground = new Port(street,street,0,0,0);
            var ramps = site.Ramps!.Value;
            Pair(ground, centers[id].Port, RampMeters, RampSpeedKmh, ramps.Entry, ramps.Exit, RoadKind.Ramp);
        }
    }
}
