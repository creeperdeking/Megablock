namespace Megablock.Sim;

public sealed record RailStation(double XCells, double YCells, RailMode Mode, bool IsHub, int ZoneId);

public sealed record RailNetwork(IReadOnlyList<RailStation> Stations,
    List<RailLink> UrbanLinks, List<RailLink> CommuterLinks,
    bool[] HasUrbanStation, bool[] HasCommuterStation, List<FreightRailLink> FreightLinks)
{
    internal Dictionary<CityGateway, int> DepotZones { get; } = new();
}

public static class RailStations
{
    private const int Size = EditorConstants.BlockCells;
    private const double BlockKm = Size * EditorConstants.CellSizeMeters / 1000.0;

    internal static int Nearest(Zone[] zones, double x, double y)
    {
        int best = -1;
        double distance = double.PositiveInfinity;
        for (int i = 0; i < zones.Length; i++)
        {
            double dx = zones[i].CenterXCells - x, dy = zones[i].CenterYCells - y;
            double d = dx * dx + dy * dy;
            if (d < distance) (best, distance) = (i, d);
        }
        return best;
    }

    public static RailNetwork Build(CityDocument city, UnifiedGraph graph, Zone[] zones, MultiModeParams mp)
    {
        var stations = new List<RailStation>();
        var result = new RailNetwork(stations, [], [], new bool[zones.Length], new bool[zones.Length], []);
        if (zones.Length == 0) return result;
        var nodes = city.Infrastructure.Nodes.ToDictionary(n => n.Id);
        var edges = city.Infrastructure.Edges.Where(e => e.Kind == InfrastructureKind.Railway).ToArray();
        var depots = city.Gateways.Where(g => g.Kind == CityGatewayKind.RailDepot).ToArray();
        var transfers = edges.SelectMany(e => new[] { (e.From, e.Rail), (e.To, e.Rail) })
            .GroupBy(p => p.Item1).Where(g => g.Select(p => RailSpec.Normalize(p.Rail).Mode).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet();
        var blocks = graph.Blocks.ToDictionary(b => (b.Bx, b.By));
        var zoneAt = new Dictionary<(int, int), int>();
        for (int i = 0; i < zones.Length; i++)
            foreach (int b in zones[i].MemberBlocks)
                zoneAt[(graph.Blocks[b].Bx, graph.Blocks[b].By)] = i;

        double Distance(int u, int v)
        {
            double dx = zones[u].CenterXCells - zones[v].CenterXCells;
            double dy = zones[u].CenterYCells - zones[v].CenterYCells;
            return Math.Max(Size, Math.Sqrt(dx * dx + dy * dy)) * EditorConstants.CellSizeMeters;
        }

        foreach (var group in edges.GroupBy(e => RailSpec.Normalize(e.Rail).Mode))
        {
            var mode = group.Key;
            var incident = group.SelectMany(e => new[] { (e.From, e), (e.To, e) })
                .ToLookup(p => p.Item1, p => p.e);
            var anchors = new Dictionary<int, RailStation>();
            var visited = new HashSet<InfrastructureEdge>();

            RailStation Stop(double x, double y, bool hub)
            {
                if (!zoneAt.TryGetValue(((int)(x / Size), (int)(y / Size)), out int zone))
                    zone = Nearest(zones, x, y);
                var stop = new RailStation(x, y, mode, hub, zone);
                stations.Add(stop);
                if (mode == RailMode.CommuterRail) result.HasCommuterStation[zone] = true;
                else if (mode != RailMode.FreightRail) result.HasUrbanStation[zone] = true;
                return stop;
            }

            foreach (var g in incident.OrderBy(g => g.Key))
            {
                bool hub = g.Count() >= 3 || transfers.Contains(g.Key);
                var n = nodes[g.Key];
                if (hub || g.Count() == 1)
                    anchors[g.Key] = Stop(n.PlaceX, n.PlaceY, hub || g.Any(e => RailSpec.Normalize(e.Rail).LineCount > 1));
            }

            // Start at the fixed stops. Any unvisited component afterwards is a closed loop.
            foreach (int start in anchors.Keys.ToArray())
                foreach (var edge in incident[start]) Walk(start, edge);
            foreach (var edge in group)
            {
                if (visited.Contains(edge)) continue;
                var n = nodes[edge.From];
                anchors[edge.From] = Stop(n.PlaceX, n.PlaceY, false);
                Walk(edge.From, edge);
            }

            void Walk(int from, InfrastructureEdge edge)
            {
                var last = anchors[from];
                // Split only the freight path at a yard. Passenger stop spacing is independent.
                int yard = last.ZoneId;
                void FreightTo(int v)
                {
                    if (yard == v || mode is not (RailMode.CommuterRail or RailMode.FreightRail)) return;
                    result.FreightLinks.Add(new(yard, v, Distance(yard, v), mode == RailMode.CommuterRail ? 55 * 0.72 : 55));
                    yard = v;
                }
                double km = 0;
                int lines = 1;
                void Connect(RailStation next)
                {
                    int u = last.ZoneId, v = next.ZoneId;
                    FreightTo(v);
                    if (u != v && mode != RailMode.FreightRail)
                    {
                        // Zone routing uses the same centroid distances as the benchmark.
                        double meters = Distance(u, v);
                        if (mode == RailMode.CommuterRail)
                            result.CommuterLinks.Add(new(u, v, meters, mp.CommuterRailSpeedKmh, true, false, lines));
                        else
                        {
                            bool subway = mode == RailMode.Subway;
                            result.UrbanLinks.Add(new(u, v, meters, subway ? mp.SubwaySpeedKmh : mp.LightRailSpeedKmh,
                                false, subway, lines));
                        }
                    }
                    last = next;
                    km = 0;
                    lines = 1;
                }

                while (visited.Add(edge))
                {
                    int to = edge.From == from ? edge.To : edge.From;
                    var a = nodes[from];
                    var b = nodes[to];
                    double dx = b.PlaceX - a.PlaceX, dy = b.PlaceY - a.PlaceY;
                    double length = Math.Sqrt(dx * dx + dy * dy) / Size * BlockKm;
                    int steps = Math.Max(1, (int)Math.Ceiling(length / 0.1));
                    // Integer gateway coordinates can be up to half a cell off in each axis.
                    List<CityGateway>? onTrack = null;
                    double Along(CityGateway g) => (g.X - a.PlaceX) * dx + (g.Y - a.PlaceY) * dy;
                    if (mode is RailMode.CommuterRail or RailMode.FreightRail)
                        foreach (var g in depots)
                            if (CityGateway.Project(g.X, g.Y, a, b, out _, out _) <= 0.5)
                                (onTrack ??= []).Add(g);
                    if (onTrack is { Count: > 1 }) onTrack.Sort((l, r) => Along(l).CompareTo(Along(r)));
                    int depot = 0;
                    for (int i = 1; i <= steps; i++)
                    {
                        while (onTrack != null && depot < onTrack.Count &&
                            (i == steps || Along(onTrack[depot]) <= (dx * dx + dy * dy) * i / steps))
                        {
                            var g = onTrack[depot++];
                            if (!zoneAt.TryGetValue((g.X / Size, g.Y / Size), out int z)) z = Nearest(zones, g.X, g.Y);
                            FreightTo(z);
                            result.DepotZones[g] = z;
                        }
                        km += length / steps;
                        lines = Math.Max(lines, RailSpec.Normalize(edge.Rail).LineCount);
                        if (anchors.TryGetValue(to, out var end) && i == steps)
                        {
                            Connect(end);
                            return;
                        }
                        double x = a.PlaceX + dx * i / steps, y = a.PlaceY + dy * i / steps;
                        double spacing = SpacingKm(mode, x, y, blocks, city.Gateways);
                        if (km >= spacing && (!anchors.ContainsKey(to) || length * (steps - i) / steps > spacing * 0.4))
                            Connect(Stop(x, y, lines > 1));
                    }
                    from = to;
                    edge = incident[to].First(e => e != edge);
                }
            }
        }
        return result;
    }

    private static double SpacingKm(RailMode mode, double x, double y,
        Dictionary<(int, int), BlockInfo> blocks, List<CityGateway> gateways)
    {
        int bx = (int)(x / Size), by = (int)(y / Size);
        double activity = 0, industry = 0;
        int count = 0;
        for (int j = by - 1; j <= by + 1; j++)
        for (int i = bx - 1; i <= bx + 1; i++)
        {
            if (!blocks.TryGetValue((i, j), out var b)) continue;
            activity += b.Residents + b.Jobs + b.Commercial;
            industry += b.Industrial;
            count++;
        }
        double density = activity / (Math.Max(1, count) * BlockKm * BlockKm);
        // Regional trains serve town centres at lower densities than metros.
        double dense = Math.Clamp(density / (mode == RailMode.CommuterRail ? 5000 : 12000), 0, 1);
        return mode switch
        {
            RailMode.LightRail => 2.2 - 1.3 * dense,
            RailMode.Subway => 2.0 - 1.2 * dense,
            RailMode.CommuterRail => 7.5 - 5 * dense,
            _ => industry >= 3000 || gateways.Any(g => Math.Abs(g.X - x) <= Size && Math.Abs(g.Y - y) <= Size)
                ? 12 : 25
        };
    }
}
