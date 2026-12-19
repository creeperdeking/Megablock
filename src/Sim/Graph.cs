using Megablock;

namespace Megablock.Sim;

public enum EdgeLayer : byte
{
    PorousSurface = 0,
    GapRoad = 1,
    Highway = 2,
    Ramp = 3,
    Connector = 4,
    Access = 5,
    ZoneConnector = 6,
    MajorArterial = 7,
}

public sealed record NetworkParams(
    double SurfaceSpeedKmh = 35.0,
    double SurfaceCapacityPerFace = 3600.0,
    double ArterialLaneCapacity = 1200.0,
    double ArterialBprAlpha = 0.25,
    double HighwaySpeedKmh = 110.0,
    double HighwayLaneCapacity = 2100.0,
    double RampPenaltySeconds = 55.0,
    double BprLinear = 0.08,
    double BprAlpha = 0.15,
    double HighwayBprAlpha = 0.40,
    double BprBeta = 4.0,
    double MaxVcRatio = 3.5,
    double ZoneAccessSeconds = 110.0,
    double ArterialSpeedScale = 1.0);

public sealed record BlockInfo(
    int Index,
    int Bx,
    int By,
    int NodeId,
    double XCells,
    double YCells,
    double Residents,
    double Homes,
    double Jobs,
    double Commercial = 0,
    double Services = 0,
    double Office = 0,
    double Industrial = 0);

/// <summary>
/// Flat CSR directed graph uniting a directional-porosity surface block grid,
/// explicit gap-crossing surface links, and the compiled HighwayPlan graph.
/// </summary>
public sealed class UnifiedGraph
{
    public int NodeCount { get; }
    public int RealNodeCount { get; }
    public int EdgeCount { get; }
    public double[] NodeX { get; }
    public double[] NodeY { get; }
    public int[] Head { get; }
    public int[] From { get; }
    public int[] To { get; }
    public double[] LengthMeters { get; }
    public double[] FreeFlowSec { get; }
    public double[] CapacityPerHour { get; }
    public EdgeLayer[] Layer { get; }
    public bool[] Closed { get; }
    public BlockInfo[] Blocks { get; }
    public int[,] GridToBlock { get; }
    public int[]? ZoneNodes { get; }

    public int ZoneEndpoint(Zone zone) => ZoneNodes != null ? ZoneNodes[zone.Id] : zone.CentroidNode;

    public UnifiedGraph(
        double[] nodeX,
        double[] nodeY,
        int[] head,
        int[] from,
        int[] to,
        double[] lengthMeters,
        double[] freeFlowSec,
        double[] capacityPerHour,
        EdgeLayer[] layer,
        BlockInfo[] blocks,
        int[,] gridToBlock,
        int realNodeCount = -1,
        int[]? zoneNodes = null)
    {
        NodeCount = nodeX.Length;
        RealNodeCount = realNodeCount >= 0 ? realNodeCount : nodeX.Length;
        EdgeCount = to.Length;
        NodeX = nodeX;
        NodeY = nodeY;
        Head = head;
        From = from;
        To = to;
        LengthMeters = lengthMeters;
        FreeFlowSec = freeFlowSec;
        CapacityPerHour = capacityPerHour;
        Layer = layer;
        Closed = new bool[EdgeCount];
        Blocks = blocks;
        GridToBlock = gridToBlock;
        ZoneNodes = zoneNodes;
    }

    /// <summary>
    /// Appends one origin/destination-only virtual super-node per zone connected to every
    /// member block (outgoing capacity proportional to residents/homes, incoming to jobs).
    /// Eliminates single-block centroid starbursts while preventing through-traffic shortcuts.
    /// </summary>
    public UnifiedGraph WithZoneConnectors(Zone[] zones, NetworkParams p)
    {
        int z = zones.Length;
        int realN = RealNodeCount;
        int newN = realN + z;
        var zoneNodes = new int[z];

        var newNodeX = new double[newN];
        var newNodeY = new double[newN];
        Array.Copy(NodeX, newNodeX, realN);
        Array.Copy(NodeY, newNodeY, realN);
        for (int i = 0; i < z; i++)
        {
            zoneNodes[i] = realN + i;
            newNodeX[realN + i] = zones[i].CenterXCells;
            newNodeY[realN + i] = zones[i].CenterYCells;
        }

        var rawFrom = new List<int>(EdgeCount + Blocks.Length * 2);
        var rawTo = new List<int>(EdgeCount + Blocks.Length * 2);
        var rawLen = new List<double>(EdgeCount + Blocks.Length * 2);
        var rawSec = new List<double>(EdgeCount + Blocks.Length * 2);
        var rawCap = new List<double>(EdgeCount + Blocks.Length * 2);
        var rawLayer = new List<EdgeLayer>(EdgeCount + Blocks.Length * 2);

        for (int e = 0; e < EdgeCount; e++)
        {
            if (Layer[e] == EdgeLayer.ZoneConnector) continue;
            rawFrom.Add(From[e]);
            rawTo.Add(To[e]);
            rawLen.Add(LengthMeters[e]);
            rawSec.Add(FreeFlowSec[e]);
            rawCap.Add(CapacityPerHour[e]);
            rawLayer.Add(Layer[e]);
        }

        for (int i = 0; i < z; i++)
        {
            var zone = zones[i];
            int zNode = zoneNodes[i];
            var cb = Blocks[zone.CentroidBlock];

            // Connect only to a compact core around the zone centroid (within 1.5 blocks),
            // charging actual Euclidean distance from the centroid so trips cannot shortcut
            // across large zones directly onto freeway ramps or adjacent zone borders.
            var core = new List<(BlockInfo Block, double DistMeters)>(9);
            foreach (int bi in zone.MemberBlocks)
            {
                var b = Blocks[bi];
                int dx = Math.Abs(b.Bx - cb.Bx);
                int dy = Math.Abs(b.By - cb.By);
                if (dx <= 1 && dy <= 1 && dx + dy <= 2)
                {
                    double distM = Math.Sqrt((double)dx * dx + (double)dy * dy) * 768.0;
                    core.Add((b, distM));
                }
            }
            if (core.Count == 0) core.Add((cb, 0.0));

            double zoneOutCap = Math.Max(400.0, (zone.Workers * 0.25 + zone.Residents * 0.05) * 1.1);
            double zoneInCap = Math.Max(400.0, (zone.Jobs * 0.25 + zone.Residents * 0.05) * 1.1);
            double perCoreOut = Math.Max(150.0, zoneOutCap / core.Count);
            double perCoreIn = Math.Max(150.0, zoneInCap / core.Count);

            foreach (var (b, distM) in core)
            {
                double accessSec = p.ZoneAccessSeconds + distM * 3.6 / p.SurfaceSpeedKmh;

                // Outgoing connector: virtual zone node -> core block
                rawFrom.Add(zNode);
                rawTo.Add(b.NodeId);
                rawLen.Add(distM);
                rawSec.Add(accessSec);
                rawCap.Add(perCoreOut);
                rawLayer.Add(EdgeLayer.ZoneConnector);

                // Incoming connector: core block -> virtual zone node
                rawFrom.Add(b.NodeId);
                rawTo.Add(zNode);
                rawLen.Add(distM);
                rawSec.Add(accessSec);
                rawCap.Add(perCoreIn);
                rawLayer.Add(EdgeLayer.ZoneConnector);
            }
        }

        int m = rawTo.Count;
        var head = new int[newN + 1];
        for (int e = 0; e < m; e++) head[rawFrom[e] + 1]++;
        for (int i = 0; i < newN; i++) head[i + 1] += head[i];

        var cursor = (int[])head.Clone();
        var from = new int[m];
        var to = new int[m];
        var len = new double[m];
        var secArr = new double[m];
        var capArr = new double[m];
        var layerArr = new EdgeLayer[m];
        for (int e = 0; e < m; e++)
        {
            int pos = cursor[rawFrom[e]]++;
            from[pos] = rawFrom[e];
            to[pos] = rawTo[e];
            len[pos] = rawLen[e];
            secArr[pos] = rawSec[e];
            capArr[pos] = rawCap[e];
            layerArr[pos] = rawLayer[e];
        }

        return new UnifiedGraph(newNodeX, newNodeY, head, from, to, len, secArr, capArr, layerArr, Blocks, GridToBlock, realN, zoneNodes);
    }

    public static UnifiedGraph Build(CityDocument city, NetworkParams p)
    {
        var parcels = MapParcels.CaptureParcels(city);
        var plan = HighwayPlan.Capture(city, parcels);

        var nodes = new List<RoadGraphNode>(city.Placements.Count + 4096);
        var rawFrom = new List<int>(city.Placements.Count * 6);
        var rawTo = new List<int>(city.Placements.Count * 6);
        var rawLen = new List<double>(city.Placements.Count * 6);
        var rawSec = new List<double>(city.Placements.Count * 6);
        var rawCap = new List<double>(city.Placements.Count * 6);
        var rawLayer = new List<EdgeLayer>(city.Placements.Count * 6);

        void AddEdge(int u, int v, double meters, double speedKmh, double cap, EdgeLayer layer)
        {
            if (u == v || cap <= 0) return;
            rawFrom.Add(u);
            rawTo.Add(v);
            rawLen.Add(meters);
            rawSec.Add(meters * 3.6 / speedKmh);
            rawCap.Add(cap);
            rawLayer.Add(layer);
        }

        void AddPair(int u, int v, double meters, double speedKmh, double cap, EdgeLayer layer)
        {
            AddEdge(u, v, meters, speedKmh, cap, layer);
            AddEdge(v, u, meters, speedKmh, cap, layer);
        }

        const int BlockCells = 256;
        const int GridSize = 256;
        var gridToBlock = new int[GridSize, GridSize];
        for (int y = 0; y < GridSize; y++)
        for (int x = 0; x < GridSize; x++)
            gridToBlock[x, y] = -1;

        var blocks = new BlockInfo[city.Placements.Count];
        for (int i = 0; i < city.Placements.Count; i++)
        {
            var pl = city.Placements[i];
            int bx = pl.X / BlockCells;
            int by = pl.Y / BlockCells;
            double cx = pl.X + BlockCells * 0.5;
            double cy = pl.Y + BlockCells * 0.5;
            int nid = nodes.Count;
            nodes.Add(new RoadGraphNode(cx, cy));
            var src = pl.Source;
            blocks[i] = new BlockInfo(
                i, bx, by, nid, cx, cy,
                src?.Residents ?? 0,
                src?.Homes ?? 0,
                src?.Jobs ?? 0,
                src?.Commercial ?? 0,
                src?.Services ?? 0,
                src?.Office ?? 0,
                src?.Industrial ?? 0);
            if ((uint)bx < GridSize && (uint)by < GridSize)
                gridToBlock[bx, by] = i;
        }

        // 1. Directional-porosity surface edges between orthogonally adjacent placed blocks.
        const double BlockMeters = BlockCells * EditorConstants.CellSizeMeters; // 768 m
        for (int by = 0; by < GridSize; by++)
        for (int bx = 0; bx < GridSize; bx++)
        {
            int a = gridToBlock[bx, by];
            if (a < 0) continue;
            if (bx + 1 < GridSize && gridToBlock[bx + 1, by] is int east and >= 0)
                AddPair(blocks[a].NodeId, blocks[east].NodeId, BlockMeters, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace, EdgeLayer.PorousSurface);
            if (by + 1 < GridSize && gridToBlock[bx, by + 1] is int south and >= 0)
                AddPair(blocks[a].NodeId, blocks[south].NodeId, BlockMeters, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace, EdgeLayer.PorousSurface);
        }

        // Helper: find all placed blocks touching a coordinate (within its perimeter).
        List<int> TouchingBlocks(double xCells, double yCells)
        {
            var result = new List<int>(4);
            int minBx = Math.Clamp((int)Math.Floor((xCells - 1e-4) / BlockCells), 0, GridSize - 1);
            int maxBx = Math.Clamp((int)Math.Floor((xCells + 1e-4) / BlockCells), 0, GridSize - 1);
            int minBy = Math.Clamp((int)Math.Floor((yCells - 1e-4) / BlockCells), 0, GridSize - 1);
            int maxBy = Math.Clamp((int)Math.Floor((yCells + 1e-4) / BlockCells), 0, GridSize - 1);
            for (int by = minBy; by <= maxBy; by++)
            for (int bx = minBx; bx <= maxBx; bx++)
            {
                int b = gridToBlock[bx, by];
                if (b < 0) continue;
                double left = bx * BlockCells - 1e-3;
                double right = (bx + 1) * BlockCells + 1e-3;
                double top = by * BlockCells - 1e-3;
                double bottom = (by + 1) * BlockCells + 1e-3;
                if (xCells >= left && xCells <= right && yCells >= top && yCells <= bottom)
                    result.Add(b);
            }
            return result;
        }

        // 2. Explicit gap-crossing surface roads from the map (358 links in LA 2019).
        const int HalfStep = EditorConstants.InfrastructureCells; // 128 cells = 384 m
        var surfaceRoadNodes = new Dictionary<(int X, int Y), int>();
        int GetRoadNode(int x, int y)
        {
            if (surfaceRoadNodes.TryGetValue((x, y), out int id)) return id;
            id = nodes.Count;
            nodes.Add(new RoadGraphNode(x, y));
            surfaceRoadNodes[(x, y)] = id;

            // Connect this surface-road vertex to every placed block it touches.
            foreach (int b in TouchingBlocks(x, y))
            {
                double dx = x - blocks[b].XCells;
                double dy = y - blocks[b].YCells;
                double distMeters = Math.Max(100.0, Math.Sqrt(dx * dx + dy * dy) * EditorConstants.CellSizeMeters);
                AddPair(id, blocks[b].NodeId, distMeters, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace, EdgeLayer.Access);
            }
            return id;
        }

        foreach (var sr in plan.SurfaceRoads)
        {
            int dx = sr.X1 - sr.X0;
            int dy = sr.Y1 - sr.Y0;
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy)) / HalfStep;
            if (steps <= 0) continue;
            int sx = dx / steps;
            int sy = dy / steps;
            double segMeters = Math.Sqrt((double)sx * sx + (double)sy * sy) * EditorConstants.CellSizeMeters;
            int lanes = (sr.Lanes ?? SurfaceRoad.Default).Forward;
            double cap = lanes * (lanes >= 2 ? p.ArterialLaneCapacity : EditorDefaults.Roads.NominalVehiclesPerLaneHour);
            int prev = GetRoadNode(sr.X0, sr.Y0);
            for (int s = 1; s <= steps; s++)
            {
                int curr = GetRoadNode(sr.X0 + sx * s, sr.Y0 + sy * s);
                AddPair(prev, curr, segMeters, PerimeterRoad.SpeedKmh(lanes), cap, lanes >= 2 ? EdgeLayer.MajorArterial : EdgeLayer.GapRoad);
                prev = curr;
            }
        }

        // 3. Explicit highway graph (mainlines, junctions, directional connectors, ramps).
        var exitLandings = new Dictionary<(long X, long Y), int>();
        int SurfaceNodeForExit(double xCells, double yCells)
        {
            int rx = (int)Math.Round(xCells);
            int ry = (int)Math.Round(yCells);
            if (Math.Abs(rx - xCells) < 1e-3 && Math.Abs(ry - yCells) < 1e-3
                && surfaceRoadNodes.TryGetValue((rx, ry), out int existingRoad))
                return existingRoad;

            var key = ((long)Math.Round(xCells * 100), (long)Math.Round(yCells * 100));
            if (exitLandings.TryGetValue(key, out int cached)) return cached;

            var touching = TouchingBlocks(xCells, yCells);
            if (touching.Count == 1)
            {
                exitLandings[key] = blocks[touching[0]].NodeId;
                return blocks[touching[0]].NodeId;
            }

            int landing = nodes.Count;
            nodes.Add(new RoadGraphNode(xCells, yCells));
            exitLandings[key] = landing;

            if (touching.Count > 1)
            {
                foreach (int b in touching)
                {
                    double dx = xCells - blocks[b].XCells;
                    double dy = yCells - blocks[b].YCells;
                    double distMeters = Math.Max(100.0, Math.Sqrt(dx * dx + dy * dy) * EditorConstants.CellSizeMeters);
                    AddPair(landing, blocks[b].NodeId, distMeters, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace, EdgeLayer.Access);
                }
                return landing;
            }

            // Fallback: bind to nearest surface road node or placed block.
            int bestNode = -1;
            double bestDist2 = double.PositiveInfinity;
            foreach (var (coord, id) in surfaceRoadNodes)
            {
                double dx = coord.X - xCells, dy = coord.Y - yCells;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestDist2) { bestDist2 = d2; bestNode = id; }
            }
            for (int i = 0; i < blocks.Length; i++)
            {
                double dx = blocks[i].XCells - xCells, dy = blocks[i].YCells - yCells;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestDist2) { bestDist2 = d2; bestNode = blocks[i].NodeId; }
            }
            double fallbackMeters = Math.Max(100.0, Math.Sqrt(bestDist2) * EditorConstants.CellSizeMeters);
            AddPair(landing, bestNode, fallbackMeters, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace, EdgeLayer.Access);
            return landing;
        }

        var hwLinks = new List<RoadLink>(4096);
        plan.Append(nodes, hwLinks, SurfaceNodeForExit);
        double hwScale = EditorDefaults.Roads.SpeedKmh / p.HighwaySpeedKmh;
        double hwCapScale = p.HighwayLaneCapacity / EditorDefaults.Roads.NominalVehiclesPerLaneHour;
        foreach (var link in hwLinks)
        {
            EdgeLayer layer = link.Kind switch
            {
                RoadKind.Highway => EdgeLayer.Highway,
                RoadKind.Ramp => EdgeLayer.Ramp,
                RoadKind.Connector => EdgeLayer.Connector,
                _ => EdgeLayer.GapRoad,
            };
            double sec = link.Kind switch
            {
                RoadKind.Highway => link.TimeSeconds * hwScale,
                RoadKind.Ramp => link.TimeSeconds + p.RampPenaltySeconds,
                _ => link.TimeSeconds,
            };
            double cap = link.Kind == RoadKind.Highway ? link.CapacityPerHour * hwCapScale : link.CapacityPerHour;
            rawFrom.Add(link.From);
            rawTo.Add(link.To);
            rawLen.Add(link.LengthMeters);
            rawSec.Add(sec);
            rawCap.Add(cap);
            rawLayer.Add(layer);
        }

        // Build compact CSR arrays.
        int n = nodes.Count;
        int m = rawTo.Count;
        var head = new int[n + 1];
        for (int e = 0; e < m; e++) head[rawFrom[e] + 1]++;
        for (int i = 0; i < n; i++) head[i + 1] += head[i];

        var cursor = (int[])head.Clone();
        var from = new int[m];
        var to = new int[m];
        var len = new double[m];
        var secArr = new double[m];
        var capArr = new double[m];
        var layerArr = new EdgeLayer[m];
        for (int e = 0; e < m; e++)
        {
            int pos = cursor[rawFrom[e]]++;
            from[pos] = rawFrom[e];
            to[pos] = rawTo[e];
            len[pos] = rawLen[e];
            secArr[pos] = rawSec[e];
            capArr[pos] = rawCap[e];
            layerArr[pos] = rawLayer[e];
        }

        var nodeX = new double[n];
        var nodeY = new double[n];
        for (int i = 0; i < n; i++)
        {
            nodeX[i] = nodes[i].XCells;
            nodeY[i] = nodes[i].YCells;
        }

        return new UnifiedGraph(nodeX, nodeY, head, from, to, len, secArr, capArr, layerArr, blocks, gridToBlock);
    }

    /// <summary>
    /// Computes the set of blocks mutually reachable (forward and backward) from the seed block.
    /// </summary>
    public bool[] MainlandBlockMask(int seedNode)
    {
        var fwd = ReachableFrom(seedNode, forward: true);
        var bwd = ReachableFrom(seedNode, forward: false);
        var mask = new bool[Blocks.Length];
        for (int i = 0; i < Blocks.Length; i++)
        {
            int nid = Blocks[i].NodeId;
            mask[i] = fwd[nid] && bwd[nid];
        }
        return mask;
    }

    private bool[] ReachableFrom(int start, bool forward)
    {
        var visited = new bool[NodeCount];
        int[][]? rev = null;
        if (!forward)
        {
            var lists = new List<int>[NodeCount];
            for (int i = 0; i < NodeCount; i++) lists[i] = new List<int>(4);
            for (int e = 0; e < EdgeCount; e++)
                if (!Closed[e]) lists[To[e]].Add(From[e]);
            rev = new int[NodeCount][];
            for (int i = 0; i < NodeCount; i++) rev[i] = lists[i].ToArray();
        }

        var q = new Queue<int>();
        visited[start] = true;
        q.Enqueue(start);
        while (q.Count > 0)
        {
            int u = q.Dequeue();
            if (forward)
            {
                for (int e = Head[u]; e < Head[u + 1]; e++)
                {
                    if (Closed[e]) continue;
                    int v = To[e];
                    if (!visited[v]) { visited[v] = true; q.Enqueue(v); }
                }
            }
            else
            {
                foreach (int v in rev![u])
                    if (!visited[v]) { visited[v] = true; q.Enqueue(v); }
            }
        }
        return visited;
    }
}
