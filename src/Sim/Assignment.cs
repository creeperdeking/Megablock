using System.Diagnostics;

namespace Megablock.Sim;

public sealed record AssignmentResult(
    double[] EdgeFlow,
    double[] EdgeTimeSec,
    double[] OdTimeSec,
    double[] OdDistMeters,
    double RelativeGap,
    int Iterations,
    double TotalMs,
    double AvgAonMs);

public static class TrafficAssignment
{
    /// <summary>
    /// BPR volume-delay function with a small linear term (breaking uniform-grid ties)
    /// and a gentle linear spreading penalty for ZoneConnector edges.
    /// </summary>
    public static double EdgeTime(double freeFlowSec, double flow, double capacity, EdgeLayer layer, NetworkParams p)
    {
        if (flow <= 0 || capacity <= 0) return freeFlowSec;
        double vc = flow / capacity;
        if (layer == EdgeLayer.ZoneConnector)
            return freeFlowSec * (1.0 + 0.45 * vc);

        double lin = layer switch
        {
            EdgeLayer.PorousSurface => 0.18,
            EdgeLayer.MajorArterial => 0.12,
            _ => p.BprLinear,
        };
        double alpha = layer switch
        {
            EdgeLayer.Highway => p.HighwayBprAlpha,
            EdgeLayer.MajorArterial => p.ArterialBprAlpha,
            _ => p.BprAlpha,
        };
        if (vc <= p.MaxVcRatio)
            return freeFlowSec * (1.0 + lin * vc + alpha * Math.Pow(vc, p.BprBeta));

        double baseMult = 1.0 + lin * p.MaxVcRatio + alpha * Math.Pow(p.MaxVcRatio, p.BprBeta);
        double slope = lin + alpha * p.BprBeta * Math.Pow(p.MaxVcRatio, p.BprBeta - 1.0);
        return freeFlowSec * (baseMult + slope * (vc - p.MaxVcRatio));
    }

    public static void ComputeEdgeTimes(UnifiedGraph g, double[] flow, double[] edgeTimeSec, NetworkParams p)
    {
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Closed[e])
                edgeTimeSec[e] = double.PositiveInfinity;
            else
                edgeTimeSec[e] = EdgeTime(g.FreeFlowSec[e], flow[e], g.CapacityPerHour[e], g.Layer[e], p);
        }
    }

    /// <summary>
    /// Runs parallel single-source Dijkstra from all zones and loads AON trips onto edges.
    /// If odPeakVeh is null, only computes the Z x Z travel-time and road-distance matrices.
    /// </summary>
    public static double AllOrNothing(
        UnifiedGraph g,
        Zone[] zones,
        double[] edgeTimeSec,
        double[]? odPeakVeh,
        double[]? aonFlow,
        double[] odTimeSec,
        double[] odDistMeters)
    {
        var sw = Stopwatch.StartNew();
        int z = zones.Length;
        int n = g.NodeCount;
        int m = g.EdgeCount;
        if (aonFlow != null) Array.Clear(aonFlow);

        // Fixed origin partitions and reduction order keep successive turns reproducible.
        int batches = Math.Min(16, z);
        var partials = new double[batches][];
        Parallel.For(0, batches, batch =>
        {
            var dist = new double[n];
            var parentEdge = new int[n];
            var heapNodes = new int[n];
            var heapPos = new int[n];
            var localFlow = aonFlow == null ? null : partials[batch] = new double[m];
            for (int o = batch * z / batches; o < (batch + 1) * z / batches; o++)
            {
                int srcNode = g.ZoneEndpoint(zones[o]);
                Dijkstra4Ary(g, edgeTimeSec, srcNode, dist, parentEdge, heapNodes, heapPos);

                int row = o * z;
                for (int d = 0; d < z; d++)
                {
                    int target = g.ZoneEndpoint(zones[d]);
                    double t = dist[target];
                    odTimeSec[row + d] = t;

                    if (o == d || !double.IsFinite(t))
                    {
                        odDistMeters[row + d] = o == d ? zones[o].IntraDistanceMeters : double.PositiveInfinity;
                        continue;
                    }

                    double trips = odPeakVeh != null ? odPeakVeh[row + d] : 0;
                    double meters = 0;
                    int cur = target;
                    while (cur != srcNode)
                    {
                        int pe = parentEdge[cur];
                        if (pe < 0) break;
                        meters += g.LengthMeters[pe];
                        if (localFlow != null && trips > 0)
                            localFlow[pe] += trips;
                        cur = g.From[pe];
                    }
                    odDistMeters[row + d] = meters;
                }
            }
        });
        if (aonFlow != null)
            foreach (var lf in partials)
                for (int e = 0; e < m; e++) aonFlow[e] += lf[e];

        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>
    /// Frank-Wolfe User Equilibrium with exact 1D bisection line search on the Beckmann objective.
    /// </summary>
    public static AssignmentResult SolveFrankWolfe(
        UnifiedGraph g,
        Zone[] zones,
        double[] odPeakVeh,
        NetworkParams p,
        int maxIters = 20,
        double targetRelGap = 0.005,
        double[]? warmEdgeFlow = null)
    {
        var totalSw = Stopwatch.StartNew();
        int z = zones.Length;
        int m = g.EdgeCount;

        var flow = new double[m];
        var aonFlow = new double[m];
        var edgeTime = new double[m];
        var odTime = new double[z * z];
        var odDist = new double[z * z];

        if (warmEdgeFlow != null && warmEdgeFlow.Length == m)
            ComputeEdgeTimes(g, warmEdgeFlow, edgeTime, p);
        else
            ComputeEdgeTimes(g, flow, edgeTime, p);
        double aonSumMs = AllOrNothing(g, zones, edgeTime, odPeakVeh, flow, odTime, odDist);
        int aonCalls = 1;

        double relGap = double.PositiveInfinity;
        int iter = 0;

        for (iter = 1; iter <= maxIters; iter++)
        {
            ComputeEdgeTimes(g, flow, edgeTime, p);
            aonSumMs += AllOrNothing(g, zones, edgeTime, odPeakVeh, aonFlow, odTime, odDist);
            aonCalls++;

            double tstt = 0, sptt = 0;
            for (int e = 0; e < m; e++)
            {
                if (g.Closed[e]) continue;
                double t = edgeTime[e];
                tstt += flow[e] * t;
                sptt += aonFlow[e] * t;
            }
            relGap = tstt > 0 ? Math.Max(0, (tstt - sptt) / tstt) : 0;
            if (relGap <= targetRelGap) break;

            // Exact 1D line search via bisection on Z'(lambda) = sum (y_e - v_e) * t_e(v_e + lambda*(y_e - v_e)).
            double lo = 0.0, hi = 1.0;
            for (int b = 0; b < 20; b++)
            {
                double mid = 0.5 * (lo + hi);
                double deriv = 0;
                for (int e = 0; e < m; e++)
                {
                    if (g.Closed[e]) continue;
                    double diff = aonFlow[e] - flow[e];
                    if (diff == 0) continue;
                    double v = flow[e] + mid * diff;
                    deriv += diff * EdgeTime(g.FreeFlowSec[e], v, g.CapacityPerHour[e], g.Layer[e], p);
                }
                if (deriv < 0) lo = mid;
                else hi = mid;
            }

            double step = 0.5 * (lo + hi);
            for (int e = 0; e < m; e++)
                flow[e] += step * (aonFlow[e] - flow[e]);
        }

        // Refresh final link times and OD travel times at equilibrium flow.
        ComputeEdgeTimes(g, flow, edgeTime, p);
        aonSumMs += AllOrNothing(g, zones, edgeTime, null, null, odTime, odDist);
        aonCalls++;

        totalSw.Stop();
        return new AssignmentResult(flow, edgeTime, odTime, odDist, relGap, iter, totalSw.Elapsed.TotalMilliseconds, aonSumMs / aonCalls);
    }

    /// <summary>
    /// Fast indexed 4-ary min-heap Dijkstra (zero allocations per call).
    /// </summary>
    private static void Dijkstra4Ary(
        UnifiedGraph g,
        double[] edgeCost,
        int source,
        double[] dist,
        int[] parentEdge,
        int[] heapNodes,
        int[] heapPos)
    {
        Array.Fill(dist, double.PositiveInfinity);
        Array.Fill(parentEdge, -1);
        Array.Fill(heapPos, -1);

        int[] head = g.Head;
        int[] to = g.To;

        dist[source] = 0.0;
        int heapSize = 1;
        heapNodes[0] = source;
        heapPos[source] = 0;

        while (heapSize > 0)
        {
            int u = heapNodes[0];
            heapPos[u] = -1;
            heapSize--;
            if (heapSize > 0)
            {
                int last = heapNodes[heapSize];
                double lastDist = dist[last];
                int idx = 0;
                while (true)
                {
                    int c1 = (idx << 2) + 1;
                    if (c1 >= heapSize) break;
                    int best = c1;
                    double bestDist = dist[heapNodes[c1]];
                    int cEnd = Math.Min(c1 + 4, heapSize);
                    for (int c = c1 + 1; c < cEnd; c++)
                    {
                        double cd = dist[heapNodes[c]];
                        if (cd < bestDist) { bestDist = cd; best = c; }
                    }
                    if (bestDist >= lastDist) break;
                    int moved = heapNodes[best];
                    heapNodes[idx] = moved;
                    heapPos[moved] = idx;
                    idx = best;
                }
                heapNodes[idx] = last;
                heapPos[last] = idx;
            }

            // Virtual zone super-nodes are origin/destination-only (never traversed by through-traffic).
            if (u >= g.RealNodeCount && u != source) continue;

            double du = dist[u];
            int start = head[u];
            int end = head[u + 1];
            for (int e = start; e < end; e++)
            {
                double c = edgeCost[e];
                if (!double.IsFinite(c)) continue;
                int v = to[e];
                double nd = du + c;
                if (nd < dist[v])
                {
                    dist[v] = nd;
                    parentEdge[v] = e;
                    int pos = heapPos[v];
                    if (pos < 0)
                    {
                        pos = heapSize++;
                    }
                    while (pos > 0)
                    {
                        int parent = (pos - 1) >> 2;
                        int pNode = heapNodes[parent];
                        if (dist[pNode] <= nd) break;
                        heapNodes[pos] = pNode;
                        heapPos[pNode] = pos;
                        pos = parent;
                    }
                    heapNodes[pos] = v;
                    heapPos[v] = pos;
                }
            }
        }
    }
}
