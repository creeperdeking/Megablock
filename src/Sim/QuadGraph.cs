using System.Diagnostics;
using Megablock;

namespace Megablock.Sim;

public sealed record QuadLeafMeta(
    int Id,
    int X0,
    int Y0,
    int Size,
    int[] MemberBlocks);

/// <summary>
/// Builds a unified graph where adaptive quadtree leaves ARE the porous surface nodes
/// (1-to-1 with traffic zones), with exact block-border capacity conservation,
/// explicit gap-crossing surface roads, and the full compiled LA HighwayPlan.
/// </summary>
public static partial class QuadGraphBuilder
{
    static partial void LoadBenchmarkArterials(string arterialsCsv,
        Dictionary<(int, int, int, int), (double Lanes, double SpeedKmh)> blockArterials);

    private static void AddPerimeterArterials(IEnumerable<PerimeterRoad> roads, int[,] grid,
        Dictionary<(int, int, int, int), (double Lanes, double SpeedKmh)> result)
    {
        const int size = EditorConstants.BlockCells;
        bool Exists(int x, int y) => (uint)x < grid.GetLength(0) && (uint)y < grid.GetLength(1) && grid[x, y] >= 0;

        // A cut shared by consecutive sections is one crossing, limited by the narrower approach.
        var cuts = new Dictionary<(bool Vertical, int At, int Cut), int>();
        foreach (var r in roads)
        {
            if (r.Lanes < 2) continue;
            for (int cut = (r.Start + size - 1) / size; cut <= r.End / size; cut++)
            {
                var key = (r.Vertical, r.At, cut);
                cuts[key] = Math.Min(r.Lanes, cuts.GetValueOrDefault(key, r.Lanes));
            }
        }

        foreach (var ((vertical, at, cut), lanes) in cuts)
        {
            int side = at / size;
            bool Pair(int i) => vertical ? Exists(i, cut - 1) && Exists(i, cut)
                                        : Exists(cut - 1, i) && Exists(cut, i);
            bool before = at % size == 0 && Pair(side - 1), after = Pair(side);
            double credit = before && after ? lanes * 0.5 : lanes;
            void Add(int i)
            {
                var key = vertical ? (i, cut - 1, i, cut) : (cut - 1, i, cut, i);
                var (old, speed) = result.GetValueOrDefault(key);
                result[key] = (old + credit, (old * speed + credit * PerimeterRoad.SpeedKmh(lanes)) / (old + credit));
            }
            if (before) Add(side - 1);
            if (after) Add(side);
        }
    }

    private sealed class LeafNode
    {
        public int X0, Y0, Size;
        public List<int> Blocks = new();
        public double Weight;
    }

    public static (UnifiedGraph Graph, Zone[] Zones, QuadLeafMeta[] Leaves) Build(
        CityDocument city,
        NetworkParams p,
        int targetZones,
        string? arterialsCsv = null, bool includeFrontier = false,
        IReadOnlyDictionary<int, int>? fixedZones = null)
    {
        const int BlockCells = 256;
        const int GridSize = 256;
        const double BlockMeters = BlockCells * EditorConstants.CellSizeMeters; // 768 m
        const int HalfStep = EditorConstants.InfrastructureCells; // 128 cells = 384 m

        var parcels = MapParcels.CaptureParcels(city);
        var plan = HighwayPlan.Capture(city, parcels);

        // 1. Capture all placed blocks
        var gridToBlock = new int[GridSize, GridSize];
        for (int y = 0; y < GridSize; y++)
        for (int x = 0; x < GridSize; x++)
            gridToBlock[x, y] = -1;

        var rawBlocks = new BlockInfo[city.Placements.Count];
        for (int i = 0; i < city.Placements.Count; i++)
        {
            var pl = city.Placements[i];
            int bx = pl.X / BlockCells;
            int by = pl.Y / BlockCells;
            double cx = pl.X + BlockCells * 0.5;
            double cy = pl.Y + BlockCells * 0.5;
            var src = pl.Source;
            rawBlocks[i] = new BlockInfo(
                i, bx, by, -1, cx, cy,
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

        // First determine mainland mask using fine graph connectivity (fast ~200 ms) so isolated islands stay excluded.
        bool[]? mainland = null;
        if (!includeFrontier && fixedZones == null)
        {
            var fineForMask = UnifiedGraph.Build(city, p);
            int center = Enumerable.Range(0, rawBlocks.Length).MaxBy(i => rawBlocks[i].Jobs);
            mainland = fineForMask.MainlandBlockMask(fineForMask.Blocks[center].NodeId);
        }

        // 2. Adaptive quadtree partitioning of mainland blocks into up to targetZones leaves
        var root = new LeafNode { X0 = 0, Y0 = 0, Size = GridSize };
        // Explorer's observed OD and cross-city cards use a fixed census footprint.
        // Keep its quadtree boundaries even when new exits change road connectivity.
        var ids = fixedZones == null ? null : new int[rawBlocks.Length];
        double totalRes = 0, totalJobs = 0;
        for (int i = 0; i < rawBlocks.Length; i++)
        {
            if (mainland != null && !mainland[i]) continue;
            var b = rawBlocks[i];
            if (fixedZones != null)
            {
                if (!fixedZones.TryGetValue(b.By * GridSize + b.Bx, out ids![i])) continue;
            }
            else if (!includeFrontier && b.Residents <= 0 && b.Jobs <= 0) continue;
            root.Blocks.Add(i);
            root.Weight += b.Residents + b.Jobs + (includeFrontier ? 80 : 0);
            totalRes += b.Residents;
            totalJobs += b.Jobs;
        }

        var pq = new PriorityQueue<LeafNode, double>();
        var finalLeaves = new List<LeafNode>(targetZones);

        void EnqueueOrKeep(LeafNode leaf)
        {
            if (leaf.Blocks.Count == 0) return;
            if (leaf.Size > 1 && leaf.Blocks.Count > 1 &&
                (ids == null || leaf.Blocks.Any(b => ids[b] != ids[leaf.Blocks[0]])))
                pq.Enqueue(leaf, -leaf.Weight);
            else
                finalLeaves.Add(leaf);
        }

        EnqueueOrKeep(root);
        while (pq.Count > 0 && (ids != null || pq.Count + finalLeaves.Count < targetZones))
        {
            var leaf = pq.Dequeue();
            int half = leaf.Size / 2;
            var children = new LeafNode[4];
            for (int q = 0; q < 4; q++)
            {
                children[q] = new LeafNode
                {
                    X0 = leaf.X0 + (q & 1) * half,
                    Y0 = leaf.Y0 + ((q >> 1) & 1) * half,
                    Size = half,
                };
            }

            foreach (int bi in leaf.Blocks)
            {
                var b = rawBlocks[bi];
                int qx = b.Bx >= leaf.X0 + half ? 1 : 0;
                int qy = b.By >= leaf.Y0 + half ? 1 : 0;
                var child = children[qx | (qy << 1)];
                child.Blocks.Add(bi);
                child.Weight += b.Residents + b.Jobs + (includeFrontier ? 80 : 0);
            }

            int nonEmpty = 0;
            for (int q = 0; q < 4; q++)
                if (children[q].Blocks.Count > 0) nonEmpty++;

            // A four-way split can overshoot by two. Try the next leaf
            // instead, since a partially occupied leaf may still fit.
            if (ids == null && pq.Count + finalLeaves.Count + nonEmpty > targetZones)
            {
                finalLeaves.Add(leaf);
                continue;
            }

            for (int q = 0; q < 4; q++)
                EnqueueOrKeep(children[q]);
        }
        while (pq.Count > 0) finalLeaves.Add(pq.Dequeue());
        if (ids == null)
            finalLeaves.Sort((a, b) => a.Y0 != b.Y0 ? a.Y0.CompareTo(b.Y0) : a.X0.CompareTo(b.X0));
        else
        {
            finalLeaves.Sort((a, b) => ids[a.Blocks[0]].CompareTo(ids[b.Blocks[0]]));
            if (root.Blocks.Count != fixedZones!.Count || finalLeaves.Where((l, i) => ids[l.Blocks[0]] != i).Any())
                throw new InvalidDataException("The fixed zone grid does not match the city's quadtree.");
        }

        // 3. Create 1 graph node per quadtree leaf (node IDs 0 .. Z-1)
        int zCount = finalLeaves.Count;
        var nodes = new List<RoadGraphNode>(zCount + 4096);
        var zones = new Zone[zCount];
        var leafMetas = new QuadLeafMeta[zCount];
        var blockToLeaf = new int[rawBlocks.Length];
        Array.Fill(blockToLeaf, -1);

        double workerScale = totalRes > 0 ? totalJobs / totalRes : 0;
        for (int z = 0; z < zCount; z++)
        {
            var leaf = finalLeaves[z];
            double res = 0, jobs = 0, comm = 0, serv = 0, wx = 0, wy = 0, wsum = 0;
            foreach (int bi in leaf.Blocks)
            {
                blockToLeaf[bi] = z;
                var b = rawBlocks[bi];
                double w = b.Residents + b.Jobs + (includeFrontier ? 1 : 0);
                res += b.Residents;
                jobs += b.Jobs;
                comm += b.Commercial;
                serv += b.Services;
                wx += b.XCells * w;
                wy += b.YCells * w;
                wsum += w;
            }
            double cx = wsum > 0 ? wx / wsum : rawBlocks[leaf.Blocks[0]].XCells;
            double cy = wsum > 0 ? wy / wsum : rawBlocks[leaf.Blocks[0]].YCells;

            int bestBlock = leaf.Blocks[0];
            double bestD2 = double.PositiveInfinity;
            double rSum = 0;
            foreach (int bi in leaf.Blocks)
            {
                var b = rawBlocks[bi];
                double dx = b.XCells - cx, dy = b.YCells - cy;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestBlock = bi; }
                rSum += Math.Sqrt(d2) * EditorConstants.CellSizeMeters * (b.Residents + b.Jobs);
            }
            double meanRadius = wsum > 0 ? rSum / wsum : 0;
            double intraMeters = Math.Max(450.0, meanRadius * 1.35);

            nodes.Add(new RoadGraphNode(cx, cy));
            zones[z] = new Zone(z, bestBlock, z, cx, cy, res, res * workerScale, jobs, leaf.Blocks.Count, intraMeters, leaf.Blocks.ToArray(), comm, serv);
            leafMetas[z] = new QuadLeafMeta(z, leaf.X0, leaf.Y0, leaf.Size, leaf.Blocks.ToArray());
        }

        // Update BlockInfo.NodeId to point to each block's quadtree leaf node
        var blocks = new BlockInfo[rawBlocks.Length];
        for (int i = 0; i < rawBlocks.Length; i++)
            blocks[i] = rawBlocks[i] with { NodeId = blockToLeaf[i] };

        var rawFrom = new List<int>(zCount * 8 + 8192);
        var rawTo = new List<int>(zCount * 8 + 8192);
        var rawLen = new List<double>(zCount * 8 + 8192);
        var rawSec = new List<double>(zCount * 8 + 8192);
        var rawCap = new List<double>(zCount * 8 + 8192);
        var rawLayer = new List<EdgeLayer>(zCount * 8 + 8192);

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

        // 4. Porous quadtree edges + parallel MajorArterial edges.
        var blockArterials = new Dictionary<(int Bx0, int By0, int Bx1, int By1), (double Lanes, double SpeedKmh)>();
        if (arterialsCsv != null)
            LoadBenchmarkArterials(arterialsCsv, blockArterials);
        else if (city.PerimeterRoads.Count > 0)
            AddPerimeterArterials(city.PerimeterRoads, gridToBlock, blockArterials);

        var sharedFaces = new Dictionary<(int A, int B), int>();
        var artLanes = new Dictionary<(int A, int B), double>();
        var artSpeedSum = new Dictionary<(int A, int B), double>();

        void CountBorder(int b1, int b2)
        {
            int l1 = blockToLeaf[b1], l2 = blockToLeaf[b2];
            if (l1 < 0 || l2 < 0 || l1 == l2) return;
            var key = l1 < l2 ? (l1, l2) : (l2, l1);
            sharedFaces[key] = sharedFaces.GetValueOrDefault(key) + 1;

            if (blockArterials.Count > 0)
            {
                var p1 = rawBlocks[b1];
                var p2 = rawBlocks[b2];
                var bkey = (p1.Bx, p1.By).CompareTo((p2.Bx, p2.By)) < 0
                    ? (p1.Bx, p1.By, p2.Bx, p2.By)
                    : (p2.Bx, p2.By, p1.Bx, p1.By);
                if (blockArterials.TryGetValue(bkey, out var art))
                {
                    artLanes[key] = artLanes.GetValueOrDefault(key) + art.Lanes;
                    artSpeedSum[key] = artSpeedSum.GetValueOrDefault(key) + art.Lanes * art.SpeedKmh;
                }
            }
        }

        for (int by = 0; by < GridSize; by++)
        for (int bx = 0; bx < GridSize; bx++)
        {
            int a = gridToBlock[bx, by];
            if (a < 0) continue;
            if (bx + 1 < GridSize && gridToBlock[bx + 1, by] is int east and >= 0) CountBorder(a, east);
            if (by + 1 < GridSize && gridToBlock[bx, by + 1] is int south and >= 0) CountBorder(a, south);
        }

        double LeafDistance(int u, int v)
        {
            double dx = nodes[u].XCells - nodes[v].XCells, dy = nodes[u].YCells - nodes[v].YCells;
            // Blend direct travel with orthogonal access inside the two leaves.
            return Math.Max(BlockMeters, .5 * (Math.Sqrt(dx * dx + dy * dy) + Math.Abs(dx) + Math.Abs(dy))
                * EditorConstants.CellSizeMeters);
        }

        foreach (var ((u, v), faces) in sharedFaces)
        {
            double distM = LeafDistance(u, v);
            double cap = faces * p.SurfaceCapacityPerFace;
            double avgDens = 0.5 * (MultiMode.ZoneBuiltDensity(zones[u]) + MultiMode.ZoneBuiltDensity(zones[v]));
            double surfSpd = MultiMode.DensitySurfaceSpeedKmh(p.SurfaceSpeedKmh, avgDens);
            AddPair(u, v, distM, surfSpd, cap, EdgeLayer.PorousSurface);
        }

        // Helper: find unique quadtree leaves touching a coordinate
        List<int> TouchingLeaves(double xCells, double yCells)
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
                if (b < 0 || blockToLeaf[b] < 0) continue;
                double left = bx * BlockCells - 1e-3, right = (bx + 1) * BlockCells + 1e-3;
                double top = by * BlockCells - 1e-3, bottom = (by + 1) * BlockCells + 1e-3;
                if (xCells >= left && xCells <= right && yCells >= top && yCells <= bottom)
                {
                    int lid = blockToLeaf[b];
                    if (!result.Contains(lid)) result.Add(lid);
                }
            }
            return result;
        }

        // 5. Only gaps need explicit road nodes and connectors to the urban surface.
        var surfaceRoadNodes = new Dictionary<(int X, int Y), int>();
        int GetRoadNode(int x, int y)
        {
            if (surfaceRoadNodes.TryGetValue((x, y), out int id)) return id;
            id = nodes.Count;
            nodes.Add(new RoadGraphNode(x, y));
            surfaceRoadNodes[(x, y)] = id;
            foreach (int lid in TouchingLeaves(x, y))
            {
                double dx = x - nodes[lid].XCells, dy = y - nodes[lid].YCells;
                double distM = Math.Max(200.0, Math.Sqrt(dx * dx + dy * dy) * EditorConstants.CellSizeMeters);
                AddPair(id, lid, distM, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace * 2.0, EdgeLayer.Access);
            }
            return id;
        }

        foreach (var sr in plan.SurfaceRoads)
        {
            int dx = sr.X1 - sr.X0, dy = sr.Y1 - sr.Y0;
            int length = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int sx = Math.Sign(dx), sy = Math.Sign(dy);
            int lanes = (sr.Lanes ?? SurfaceRoad.Default).Forward;
            double cap = lanes * (lanes >= 2 ? p.ArterialLaneCapacity : EditorDefaults.Roads.NominalVehiclesPerLaneHour);
            double speed = PerimeterRoad.SpeedKmh(lanes);
            var seen = new HashSet<(int, int)>();

            // Use a consistent side at grid lines in either travel direction.
            // At a diagonal corner choose a block on the line, never a third
            // block touched only at the corner.
            int Leaf(int x, int y)
            {
                int bx = x / BlockCells, by = y / BlockCells;
                if (sx * sy < 0 && y % BlockCells == 0) by--;
                if ((uint)bx < GridSize && (uint)by < GridSize && gridToBlock[bx, by] is int b and >= 0)
                    return blockToLeaf[b];
                return TouchingLeaves(x, y).FirstOrDefault(-1);
            }

            int x = sr.X0, y = sr.Y0, u = Leaf(x, y);
            for (int d = 0; d < length; d += HalfStep)
            {
                int step = Math.Min(HalfStep, length - d);
                int nx = x + sx * step, ny = y + sy * step;
                int v = Leaf(nx, ny);
                if (u < 0 || v < 0 || TouchingLeaves((x + nx) * .5, (y + ny) * .5).Count == 0)
                {
                    double meters = step * Math.Sqrt(sx * sx + sy * sy) * EditorConstants.CellSizeMeters;
                    AddPair(GetRoadNode(x, y), GetRoadNode(nx, ny), meters, speed * p.ArterialSpeedScale, cap,
                        lanes >= 2 ? EdgeLayer.MajorArterial : EdgeLayer.GapRoad);
                }
                else if (arterialsCsv == null && lanes >= 2 && u != v)
                {
                    var pair = u < v ? (u, v) : (v, u);
                    if (seen.Add(pair))
                    {
                        artLanes[pair] = artLanes.GetValueOrDefault(pair) + lanes;
                        artSpeedSum[pair] = artSpeedSum.GetValueOrDefault(pair) + lanes * speed;
                    }
                }
                (x, y, u) = (nx, ny, v);
            }
        }

        // A diagonal boulevard can connect two leaves with no shared face.
        foreach (var ((u, v), lanes) in artLanes)
        {
            double meters = LeafDistance(u, v);
            double density = .5 * (MultiMode.ZoneBuiltDensity(zones[u]) + MultiMode.ZoneBuiltDensity(zones[v]));
            double speed = MultiMode.DensityArterialSpeedKmh(artSpeedSum[(u, v)] / lanes, density) * p.ArterialSpeedScale;
            AddPair(u, v, meters, speed, lanes * p.ArterialLaneCapacity, EdgeLayer.MajorArterial);
        }

        // 6. Explicit LA HighwayPlan connected to the porous quadtree leaves
        var exitLandings = new Dictionary<(long X, long Y), int>();
        int SurfaceNodeForExit(double xCells, double yCells)
        {
            int rx = (int)Math.Round(xCells), ry = (int)Math.Round(yCells);
            if (Math.Abs(rx - xCells) < 1e-3 && Math.Abs(ry - yCells) < 1e-3
                && surfaceRoadNodes.TryGetValue((rx, ry), out int existingRoad))
                return existingRoad;

            var key = ((long)Math.Round(xCells * 100), (long)Math.Round(yCells * 100));
            if (exitLandings.TryGetValue(key, out int cached)) return cached;

            int landing = nodes.Count;
            nodes.Add(new RoadGraphNode(xCells, yCells));
            exitLandings[key] = landing;

            var touching = TouchingLeaves(xCells, yCells);
            if (touching.Count > 0)
            {
                foreach (int lid in touching)
                {
                    double dx = xCells - nodes[lid].XCells, dy = yCells - nodes[lid].YCells;
                    double distM = Math.Max(200.0, Math.Sqrt(dx * dx + dy * dy) * EditorConstants.CellSizeMeters);
                    // High local feeder capacity proportional to leaf perimeter so ramps remain the real bottleneck
                    double feederCap = Math.Max(p.SurfaceCapacityPerFace, leafMetas[lid].Size * p.SurfaceCapacityPerFace);
                    AddPair(landing, lid, distM, p.SurfaceSpeedKmh, feederCap, EdgeLayer.Access);
                }
                return landing;
            }

            // Fallback to nearest surface road node or quadtree leaf
            int bestNode = 0;
            double bestD2 = double.PositiveInfinity;
            foreach (var (coord, id) in surfaceRoadNodes)
            {
                double dx = coord.X - xCells, dy = coord.Y - yCells;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestNode = id; }
            }
            for (int lid = 0; lid < zCount; lid++)
            {
                double dx = nodes[lid].XCells - xCells, dy = nodes[lid].YCells - yCells;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestNode = lid; }
            }
            double fbDist = Math.Max(200.0, Math.Sqrt(bestD2) * EditorConstants.CellSizeMeters);
            AddPair(landing, bestNode, fbDist, p.SurfaceSpeedKmh, p.SurfaceCapacityPerFace * 2.0, EdgeLayer.Access);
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

        // Build compact CSR arrays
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

        var graph = new UnifiedGraph(nodeX, nodeY, head, from, to, len, secArr, capArr, layerArr, blocks, gridToBlock);
        SmoothHighwayChainLengths(graph, iters: 2);
        return (graph, zones, leafMetas);
    }

    /// <summary>
    /// Reconstructs smooth interpolated road lengths purely from an 8-direction grid highway graph.
    /// Applies a pinned 1-2-1 binomial (B-spline) filter along maximal degree-2 highway chains between junctions,
    /// leaving straight (0°/90°) and pure 45° corridors unchanged while removing octilinear zigzag length inflation.
    /// </summary>
    public static (double RawKm, double SmoothKm) SmoothHighwayChainLengths(UnifiedGraph graph, int iters = 2)
    {
        var undirMap = new Dictionary<(int A, int B), List<int>>();
        for (int e = 0; e < graph.EdgeCount; e++)
        {
            if (graph.Layer[e] != EdgeLayer.Highway) continue;
            int u = graph.From[e], v = graph.To[e];
            if (u == v) continue;
            var key = u < v ? (u, v) : (v, u);
            if (!undirMap.TryGetValue(key, out var list)) undirMap[key] = list = new List<int>(2);
            list.Add(e);
        }
        if (undirMap.Count == 0) return (0, 0);

        var segs = new List<(int U, int V, List<int> Edges)>(undirMap.Count);
        var adj = new Dictionary<int, List<(int Nbr, int SegId)>>();
        foreach (var ((u, v), edges) in undirMap)
        {
            int sid = segs.Count;
            segs.Add((u, v, edges));
            if (!adj.TryGetValue(u, out var lu)) adj[u] = lu = new List<(int, int)>(2);
            if (!adj.TryGetValue(v, out var lv)) adj[v] = lv = new List<(int, int)>(2);
            lu.Add((v, sid));
            lv.Add((u, sid));
        }

        var vis = new bool[segs.Count];
        double rawTotKm = 0, smoothTotKm = 0;

        void ProcessChain(List<int> chainNodes, List<int> chainSegs, bool isClosedLoop)
        {
            int k = chainNodes.Count;
            var px = new double[k];
            var py = new double[k];
            for (int i = 0; i < k; i++)
            {
                px[i] = graph.NodeX[chainNodes[i]];
                py[i] = graph.NodeY[chainNodes[i]];
            }

            double rawChord = 0;
            for (int i = 0; i < k - 1; i++)
                rawChord += Math.Sqrt((px[i + 1] - px[i]) * (px[i + 1] - px[i]) + (py[i + 1] - py[i]) * (py[i + 1] - py[i]));

            if (k >= 3 && rawChord > 1e-6)
            {
                var nx = new double[k];
                var ny = new double[k];
                for (int it = 0; it < iters; it++)
                {
                    if (isClosedLoop && k >= 4)
                    {
                        int m = k - 1; // last node equals first node
                        for (int i = 0; i < m; i++)
                        {
                            int prv = (i - 1 + m) % m;
                            int nxt = (i + 1) % m;
                            nx[i] = 0.25 * px[prv] + 0.5 * px[i] + 0.25 * px[nxt];
                            ny[i] = 0.25 * py[prv] + 0.5 * py[i] + 0.25 * py[nxt];
                        }
                        nx[m] = nx[0];
                        ny[m] = ny[0];
                    }
                    else
                    {
                        nx[0] = px[0]; ny[0] = py[0];
                        nx[k - 1] = px[k - 1]; ny[k - 1] = py[k - 1];
                        for (int i = 1; i < k - 1; i++)
                        {
                            nx[i] = 0.25 * px[i - 1] + 0.5 * px[i] + 0.25 * px[i + 1];
                            ny[i] = 0.25 * py[i - 1] + 0.5 * py[i] + 0.25 * py[i + 1];
                        }
                    }
                    (px, nx) = (nx, px);
                    (py, ny) = (ny, py);
                }

                double smoothChord = 0;
                for (int i = 0; i < k - 1; i++)
                    smoothChord += Math.Sqrt((px[i + 1] - px[i]) * (px[i + 1] - px[i]) + (py[i + 1] - py[i]) * (py[i + 1] - py[i]));

                double ratio = Math.Clamp(smoothChord / rawChord, 0.78, 1.0);
                foreach (int sid in chainSegs)
                {
                    foreach (int e in segs[sid].Edges)
                    {
                        rawTotKm += graph.LengthMeters[e] / 1000.0;
                        graph.LengthMeters[e] *= ratio;
                        graph.FreeFlowSec[e] *= ratio;
                        smoothTotKm += graph.LengthMeters[e] / 1000.0;
                    }
                }
            }
            else
            {
                foreach (int sid in chainSegs)
                    foreach (int e in segs[sid].Edges)
                    {
                        double km = graph.LengthMeters[e] / 1000.0;
                        rawTotKm += km;
                        smoothTotKm += km;
                    }
            }
        }

        void TraceFrom(int start, int firstNbr, int firstSid)
        {
            var cNodes = new List<int> { start, firstNbr };
            var cSegs = new List<int> { firstSid };
            vis[firstSid] = true;
            int cur = firstNbr;
            while (adj[cur].Count == 2)
            {
                int nextNbr = -1, nextSid = -1;
                foreach (var (nb, sid) in adj[cur])
                {
                    if (!vis[sid]) { nextNbr = nb; nextSid = sid; break; }
                }
                if (nextSid < 0) break;
                vis[nextSid] = true;
                cSegs.Add(nextSid);
                cNodes.Add(nextNbr);
                cur = nextNbr;
                if (cur == start) break;
            }
            ProcessChain(cNodes, cSegs, cur == start && cNodes.Count >= 4);
        }

        foreach (var (u, nbrs) in adj)
        {
            if (nbrs.Count == 2) continue;
            foreach (var (nb, sid) in nbrs)
                if (!vis[sid]) TraceFrom(u, nb, sid);
        }
        for (int sid = 0; sid < segs.Count; sid++)
            if (!vis[sid]) TraceFrom(segs[sid].U, segs[sid].V, sid);

        return (rawTotKm, smoothTotKm);
    }
}
