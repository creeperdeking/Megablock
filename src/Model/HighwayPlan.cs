using System.Text.Json.Serialization;
using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>Direction identifies the carriageway even at a separated crossing.
/// Coordinates are cells, direction is unsigned and reduced to lowest terms.</summary>
public readonly record struct HighwayExit(double X, double Y, int Dx, int Dy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RampPair? Ramps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RampPair? Reverse = null)
{
    internal HighwayExit Site => new(X,Y,Dx,Dy);
    internal bool Valid => Ramps is not { Valid:false } && Reverse is not { Valid:false };
}

/// <summary>Frozen highway geometry shared by the exit tool and the planning graph.
/// Only installed exits split the mainline in the traffic estimator.</summary>
internal sealed class HighwayPlan
{
    internal const double SpeedKmh = P.Roads.SpeedKmh;
    internal const double MinimumSpacingMeters = P.Roads.MinimumSpacingMeters;
    internal const int Lanes = P.Roads.Lanes;
    internal const double RampMeters = P.Roads.RampMeters;
    internal const double RampSpeedKmh = P.Roads.RampSpeedKmh;

    private readonly List<TrafficNode> _nodes = new();
    private readonly List<(int[] Nodes, HighwayLanes Lanes)> _runs = new();
    private readonly Dictionary<int,HighwayTurn[]> _turns = new();
    private readonly HashSet<int> _legacy = new();
    private readonly Dictionary<HighwayExit,int> _crossings = new();
    private readonly Dictionary<int,HighwayExit> _installed = new();
    private readonly Dictionary<int,double> _nearby = new();
    internal InfrastructureLink[] SurfaceRoads { get; }
    internal IEnumerable<HighwayExit> Exits => _installed.Values;
    internal IEnumerable<HighwayExit> Crossings => _crossings.GroupBy(c => c.Value)
        .Select(group => _installed.GetValueOrDefault(group.Key,group.First().Key));
    internal bool Installed(HighwayExit site) => _installed.ContainsKey(_crossings[site.Site]);
    internal bool Available(HighwayExit site) => _crossings.TryGetValue(site.Site,out int node)
        && !_nearby.ContainsKey(node) && !_installed.ContainsKey(node);

    internal static HighwayPlan Capture(CityDocument city, IReadOnlyList<TrafficParcel> parcels)
    {
        var links = city.Infrastructure.Links();
        var highways = links.Where(l => l.Kind == InfrastructureKind.Highway &&
            (l.X0 != l.X1 || l.Y0 != l.Y1)).Distinct().ToArray();
        var connected = city.HighwayJunctions.Where(j => j.Kind == HighwayJunctionKind.Connected)
            .ToDictionary(j => (j.X,j.Y), j => j.Turns);
        return new HighwayPlan(highways, connected, parcels, city.HighwayExits,
            links.Where(l=>l.Kind==InfrastructureKind.SurfaceRoad).ToArray());
    }

    private HighwayPlan(InfrastructureLink[] highways, Dictionary<(int,int),HighwayTurn[]?> connected,
        IReadOnlyList<TrafficParcel> parcels, List<HighwayExit> requested, InfrastructureLink[] roads)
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
                if (turns == null) _legacy.Add(id);
                else _turns[id] = turns;
                return id;
            }

            var cuts = new SortedDictionary<double,int> { [0]=End(h.X0,h.Y0), [1]=End(h.X1,h.Y1) };
            void Cross(double t, int low, int high, bool vertical)
            {
                if (t < 0 || t > 1) return;
                var site = Site(h.X0+t*dx,h.Y0+t*dy);
                double along = vertical ? site.Y : site.X;
                if (along < low || along > high) return;
                if (!cuts.TryGetValue(t,out int index)) cuts[t] = index = Node(site);
                _crossings[site] = index;
            }
            foreach (var p in parcels)
            {
                if (p.Width<=0 || p.Height<=0) continue;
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

            // Only transverse meetings are eligible. Without an explicit
            // exit the surface and highway nodes remain separate.
            foreach (var road in roads)
            {
                double rx=road.X1-road.X0, ry=road.Y1-road.Y0;
                double cross=dx*ry-dy*rx;
                if (cross==0) continue;
                double ax=road.X0-h.X0, ay=road.Y0-h.Y0;
                double u=(ax*dy-ay*dx)/cross;
                if (u>=0 && u<=1) Cross((ax*ry-ay*rx)/cross,0,int.MaxValue,true);
            }
            var run = cuts.Values.Distinct().ToArray();
            _runs.Add((run, h.Lanes ?? HighwayLanes.Standard));
            for (int i=1;i<run.Length;i++)
            {
                paths[run[i-1]].Add(run[i]);
                paths[run[i]].Add(run[i-1]);
            }
        }

        // Bounded search along the network, including bends, never across an overpass.
        // Recheck stored exits in build order after edits and on load.
        var queue = new PriorityQueue<int,double>();
        foreach (var site in requested)
        {
            if (!site.Valid || !Available(site)) continue;
            int start = _crossings[site.Site];
            _installed[start] = site;
            queue.Enqueue(start,0);
            while (queue.TryDequeue(out int node,out double meters))
            {
                if (_nearby.TryGetValue(node,out double best) && best<=meters) continue;
                _nearby[node] = meters;
                foreach (int next in paths[node])
                {
                    double distance = meters+Meters(node,next);
                    if (distance < MinimumSpacingMeters-1e-8) queue.Enqueue(next,distance);
                }
            }
        }
    }

    private double Meters(int i,int j)
    {
        double x = _nodes[i].XCells-_nodes[j].XCells, y = _nodes[i].YCells-_nodes[j].YCells;
        return Math.Sqrt(x*x+y*y)*SimConstants.CellSizeMeters;
    }

    // A turn leaves an arrival port and ends at a departure port. Separate ports
    // prevent chaining two connectors to bypass a prohibited movement.
    private readonly record struct Port(int In, int Out, double Setback, int InLanes, int OutLanes);

    internal void Append(List<TrafficNode> nodes, List<TrafficLink> links, Func<double,double,int> boulevard)
    {
        const double rate = IntersectionModel.SaturationFlowPerLane;
        var centers = new Dictionary<int,(int Arm,Port Port)>();
        var junctions = new Dictionary<int,SortedDictionary<int,Port>>();
        var rampNodes = new Dictionary<int,(int Forward,int Reverse)>();
        bool directional = _turns.Count > 0 || _installed.Values.Any(e => e.Reverse.HasValue);
        int Node(TrafficNode point)
        {
            nodes.Add(point);
            return nodes.Count - 1;
        }

        // Ordinary bends join each arriving side to the other departing side.
        // On unchanged maps preserve node order and the original shared exits.
        Port Center(int id, int arm)
        {
            if (!centers.TryGetValue(id, out var item))
            {
                int a = Node(_nodes[id]);
                bool shared = !directional || _legacy.Contains(id) ||
                    _installed.TryGetValue(id, out var exit) && exit.Reverse == null;
                int b = shared ? a : Node(_nodes[id]);
                item = (arm, new Port(a,b,0,0,0));
                centers.Add(id,item);
            }
            var p = item.Arm == arm ? item.Port : new Port(item.Port.Out,item.Port.In,0,0,0);
            if (_installed.TryGetValue(id,out var site) && site.Reverse.HasValue)
            {
                // At a bend only the saved axis determines which ramp is forward.
                int heading = HighwayTurn.Arm(site.Dx,site.Dy);
                if (arm == heading) rampNodes[id] = (p.Out,p.In);
                if (arm == HighwayTurn.Opposite(heading)) rampNodes[id] = (p.In,p.Out);
            }
            return p;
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
            var point = new TrafficNode(a.XCells + dx * setback / length, a.YCells + dy * setback / length);
            var port = new Port(Node(point),Node(point),setback,incoming,outgoing);
            if (!junctions.TryGetValue(id,out var arms)) junctions[id] = arms = new();
            // From the junction side, arrivals leave the approach, and
            // departures receive a through or turning movement.
            arms.Add(arm,port with { In=port.Out, Out=port.In });
            return port;
        }

        int road = links.Count / 2;
        void Pair(Port a, Port b, double meters, double speed, double forward, double reverse, RoadKind kind, int side = 0)
        {
            int first = links.Count;
            double seconds = meters * 3.6 / speed;
            if (forward > 0)
                links.Add(new TrafficLink(a.Out,b.In,meters,seconds,forward,road,reverse > 0 ? first+1 : -1)
                    { Kind=kind, RampSide=side });
            if (reverse > 0)
                links.Add(new TrafficLink(b.Out,a.In,meters,seconds,reverse,road,forward > 0 ? first : -1)
                    { Kind=kind, RampSide=side });
            road++;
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
            var forward = site.Ramps ?? RampPair.Standard;
            var p = centers[id].Port;
            if (site.Reverse is not { } reverse)
            {
                Pair(ground,p,RampMeters,RampSpeedKmh,forward.Entry,forward.Exit,RoadKind.Ramp);
                continue;
            }

            var (positive,negative) = rampNodes[id];
            Pair(ground,new Port(positive,positive,0,0,0),RampMeters,RampSpeedKmh,forward.Entry,forward.Exit,RoadKind.Ramp,1);
            Pair(ground,new Port(negative,negative,0,0,0),RampMeters,RampSpeedKmh,reverse.Entry,reverse.Exit,RoadKind.Ramp,-1);
        }
    }
}
