namespace Megablock.Sim;

public sealed record Zone(
    int Id,
    int CentroidBlock,
    int CentroidNode,
    double CenterXCells,
    double CenterYCells,
    double Residents,
    double Workers,
    double Jobs,
    int BlockCount,
    double IntraDistanceMeters,
    int[] MemberBlocks,
    double Commercial = 0,
    double Services = 0);

public static partial class ZoneBuilder
{
    private sealed class QuadLeaf
    {
        public int X0, Y0, Size;
        public List<int> Blocks = new();
        public double Weight;
    }

    /// <summary>
    /// Adaptive quadtree clustering of connected mainland blocks into up to targetZones zones.
    /// Dense areas split down to fine blocks; sparse outer areas aggregate naturally.
    /// </summary>
    public static Zone[] BuildAdaptive(UnifiedGraph graph, bool[] mainlandMask, int targetZones)
    {
        var root = new QuadLeaf { X0 = 0, Y0 = 0, Size = 256 };
        double totalRes = 0, totalJobs = 0;
        for (int i = 0; i < graph.Blocks.Length; i++)
        {
            if (!mainlandMask[i]) continue;
            var b = graph.Blocks[i];
            if (b.Residents <= 0 && b.Jobs <= 0) continue;
            root.Blocks.Add(i);
            root.Weight += b.Residents + b.Jobs;
            totalRes += b.Residents;
            totalJobs += b.Jobs;
        }

        var pq = new PriorityQueue<QuadLeaf, double>();
        var finalLeaves = new List<QuadLeaf>(targetZones);

        void EnqueueOrKeep(QuadLeaf leaf)
        {
            if (leaf.Blocks.Count == 0) return;
            if (leaf.Size > 1 && leaf.Blocks.Count > 1)
                pq.Enqueue(leaf, -leaf.Weight);
            else
                finalLeaves.Add(leaf);
        }

        EnqueueOrKeep(root);

        while (pq.Count > 0 && pq.Count + finalLeaves.Count < targetZones)
        {
            var leaf = pq.Dequeue();
            int half = leaf.Size / 2;
            var children = new QuadLeaf[4];
            for (int q = 0; q < 4; q++)
            {
                children[q] = new QuadLeaf
                {
                    X0 = leaf.X0 + (q & 1) * half,
                    Y0 = leaf.Y0 + ((q >> 1) & 1) * half,
                    Size = half,
                };
            }

            foreach (int bi in leaf.Blocks)
            {
                var b = graph.Blocks[bi];
                int qx = b.Bx >= leaf.X0 + half ? 1 : 0;
                int qy = b.By >= leaf.Y0 + half ? 1 : 0;
                var child = children[qx | (qy << 1)];
                child.Blocks.Add(bi);
                child.Weight += b.Residents + b.Jobs;
            }

            int nonEmpty = 0;
            for (int q = 0; q < 4; q++)
                if (children[q].Blocks.Count > 0) nonEmpty++;

            // Avoid overshooting targetZones significantly on the final split.
            if (pq.Count + finalLeaves.Count + nonEmpty > targetZones && pq.Count + finalLeaves.Count >= targetZones - 2)
            {
                finalLeaves.Add(leaf);
                break;
            }

            for (int q = 0; q < 4; q++)
                EnqueueOrKeep(children[q]);
        }

        while (pq.Count > 0) finalLeaves.Add(pq.Dequeue());

        // Sort deterministically by (Y0, X0) for reproducible zone indices.
        finalLeaves.Sort((a, b) => a.Y0 != b.Y0 ? a.Y0.CompareTo(b.Y0) : a.X0.CompareTo(b.X0));

        double workerScale = totalRes > 0 ? totalJobs / totalRes : 0;
        var zones = new Zone[finalLeaves.Count];
        for (int z = 0; z < finalLeaves.Count; z++)
        {
            var leaf = finalLeaves[z];
            double res = 0, jobs = 0, comm = 0, serv = 0, wx = 0, wy = 0, wsum = 0;
            foreach (int bi in leaf.Blocks)
            {
                var b = graph.Blocks[bi];
                double w = b.Residents + b.Jobs;
                res += b.Residents;
                jobs += b.Jobs;
                comm += b.Commercial;
                serv += b.Services;
                wx += b.XCells * w;
                wy += b.YCells * w;
                wsum += w;
            }
            double cx = wsum > 0 ? wx / wsum : graph.Blocks[leaf.Blocks[0]].XCells;
            double cy = wsum > 0 ? wy / wsum : graph.Blocks[leaf.Blocks[0]].YCells;

            int bestBlock = leaf.Blocks[0];
            double bestD2 = double.PositiveInfinity;
            foreach (int bi in leaf.Blocks)
            {
                var b = graph.Blocks[bi];
                double dx = b.XCells - cx, dy = b.YCells - cy;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestBlock = bi; }
            }

            // Estimate average intra-zone trip distance (~1.35 * weighted mean radius to centroid, min 500 m).
            double rSum = 0;
            foreach (int bi in leaf.Blocks)
            {
                var b = graph.Blocks[bi];
                double w = b.Residents + b.Jobs;
                double dx = b.XCells - cx, dy = b.YCells - cy;
                rSum += Math.Sqrt(dx * dx + dy * dy) * 3.0 * w; // CellSizeMeters = 3.0
            }
            double meanRadius = wsum > 0 ? rSum / wsum : 0;
            double intraMeters = Math.Max(500.0, meanRadius * 1.35);

            var cb = graph.Blocks[bestBlock];
            zones[z] = new Zone(
                z, bestBlock, cb.NodeId, cx, cy,
                res, res * workerScale, jobs, leaf.Blocks.Count, intraMeters, leaf.Blocks.ToArray(), comm, serv);
        }
        return zones;
    }

    /// <summary>
    /// Doubly-constrained gravity model (IPF / Sinkhorn) matching zone worker totals and job totals.
    /// Returns Z x Z commuter trips matrix (flat row-major: o * Z + d).
    /// </summary>
    public static double[] SolveGravityOd(Zone[] zones, double[] odTimeSec, double tauMinutes, double surfaceSpeedKmh, int maxIters = 80)
    {
        int z = zones.Length;
        var w = new double[z * z];
        double invTauSec = 1.0 / (tauMinutes * 60.0);

        for (int o = 0; o < z; o++)
        {
            double intraSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh;
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double t = o == d ? intraSec : odTimeSec[row + d];
                w[row + d] = double.IsFinite(t) ? Math.Exp(-t * invTauSec) : 0.0;
            }
        }

        var a = new double[z];
        var b = new double[z];
        Array.Fill(a, 1.0);
        Array.Fill(b, 1.0);

        for (int iter = 0; iter < maxIters; iter++)
        {
            double maxRelErr = 0;
            for (int o = 0; o < z; o++)
            {
                double target = zones[o].Workers;
                if (target <= 0) { a[o] = 0; continue; }
                double sum = 0;
                int row = o * z;
                for (int d = 0; d < z; d++) sum += w[row + d] * b[d];
                double next = sum > 0 ? target / sum : 0;
                a[o] = next;
            }

            for (int d = 0; d < z; d++)
            {
                double target = zones[d].Jobs;
                if (target <= 0) { b[d] = 0; continue; }
                double sum = 0;
                for (int o = 0; o < z; o++) sum += a[o] * w[o * z + d];
                double next = sum > 0 ? target / sum : 0;
                if (b[d] > 0)
                {
                    double rel = Math.Abs(next - b[d]) / Math.Max(1e-12, next);
                    if (rel > maxRelErr) maxRelErr = rel;
                }
                b[d] = next;
            }
            if (maxRelErr < 1e-7) break;
        }

        var od = new double[z * z];
        for (int o = 0; o < z; o++)
        {
            double ao = a[o];
            int row = o * z;
            for (int d = 0; d < z; d++)
                od[row + d] = ao * w[row + d] * b[d];
        }
        return od;
    }
}
