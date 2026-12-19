using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Megablock;

/// <summary>E5 uses residents plus jobs per km² around each eligible highway crossing.</summary>
internal static class AutoHighwayExits
{
    private const int Side = EditorConstants.MapBlocks;
    private const int Block = EditorConstants.BlockCells;
    private const double BlockKm = Block * EditorConstants.CellSizeMeters / 1000.0;
    private const double BlockAreaKm2 = BlockKm * BlockKm;
    private const double MinimumDensity = 20;
    private static readonly double W1 = Math.Exp(-1.0 / 4), W2 = Math.Exp(-4.0 / 4), W3 = Math.Exp(-9.0 / 4);
    private static readonly double[] Scale = Enumerable.Range(0, Side).Select(i =>
    {
        double Weight(int n) => (n >= 1 ? W1 : 0) + (n >= 2 ? W2 : 0) + (n >= 3 ? W3 : 0);
        return 1 / (1 + Weight(i) + Weight(Side - 1 - i));
    }).ToArray();

    // A three-cell zero border supplies missing taps. Both passes process
    // adjacent columns together, including when sampling vertically.
    private const int Stride = Side + 6;
    private const int Origin = 3 * Stride + 3;
    internal const int BufferSize = Stride * Stride;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Blur(double[] src, double[] dst, int step, ReadOnlySpan<int> left, ReadOnlySpan<int> right)
    {
        for (int y = 0; y < Side; y++)
        {
            // Outside the occupied span plus the kernel radius the result is
            // exactly zero. The vertical pass needs the union of seven rows.
            int first = left[y], last = right[y];
            if (step == Stride)
            {
                for (int j = Math.Max(0, y - 3); j <= Math.Min(Side - 1, y + 3); j++)
                {
                    first = Math.Min(first, left[j]);
                    last = Math.Max(last, right[j]);
                }
            }
            int row = Origin + y * Stride;
            int start = Math.Max(0, first - 3) / Vector<double>.Count * Vector<double>.Count;
            int end = Math.Min(Side, last + 4);
            for (int x = start; x < end; x += Vector<double>.Count)
            {
                int i = row + x;
                var sum = new Vector<double>(src, i)
                    + W1 * (new Vector<double>(src, i - step) + new Vector<double>(src, i + step))
                    + W2 * (new Vector<double>(src, i - 2 * step) + new Vector<double>(src, i + 2 * step))
                    + W3 * (new Vector<double>(src, i - 3 * step) + new Vector<double>(src, i + 3 * step));
                var scale = step == 1 ? new Vector<double>(Scale, x) : new Vector<double>(Scale[y] / BlockAreaKm2);
                (sum * scale).CopyTo(dst, i);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void CatchmentDensity(CityDocument city, double[] density, double[] scratch)
    {
        Span<int> left = stackalloc int[Side], right = stackalloc int[Side];
        left.Fill(Side);
        right.Fill(-1);
        Array.Clear(density, 0, BufferSize);
        Array.Clear(scratch, 0, BufferSize);
        foreach (var p in city.Placements)
        {
            int x = p.X / Block, y = p.Y / Block;
            if ((uint)x >= Side || (uint)y >= Side) continue;
            density[Origin + y * Stride + x] = p.Source is { } s ? s.Residents + s.Jobs : 150.0;
            left[y] = Math.Min(left[y], x);
            right[y] = Math.Max(right[y], x);
        }
        Blur(density, scratch, 1, left, right);
        Blur(scratch, density, Stride, left, right);
    }

    private readonly record struct Crossing(int Node, double Meters, double Density, bool Arterial)
    {
        public double Target => (1400 + 5100 / (1 + Density / 450)) * (Arterial ? 0.80 : 1);
    }

    internal static void Generate(CityDocument city, List<List<int>> paths,
        Dictionary<int, HighwayExit> crossings, HashSet<int> arterials, Func<int, int, double> meters,
        Dictionary<int, HighwayExit> exits)
    {
        if (crossings.Count == 0) return;
        var chains = new List<List<Crossing>>();
        var visited = new bool[paths.Count];
        var nearest = new double[paths.Count];
        Array.Fill(nearest, double.PositiveInfinity);
        var queue = new PriorityQueue<int, double>();

        // Mark only the part of the network within 800 m. Separate decks have
        // separate node IDs, while connected arms share the spacing constraint.
        void Install(Crossing c)
        {
            int cap = c.Density >= 5500 ? 3600 : 1800;
            exits.Add(c.Node, crossings[c.Node] with { Ramps = new RampPair(cap, cap) });
            queue.Enqueue(c.Node, 0);
            while (queue.TryDequeue(out int node, out double distance))
            {
                if (nearest[node] <= distance) continue;
                nearest[node] = distance;
                foreach (int next in paths[node])
                {
                    double d = distance + meters(node, next);
                    if (d < HighwayPlan.MinimumSpacingMeters - 1e-8 && d < nearest[next])
                        queue.Enqueue(next, d);
                }
            }
        }

        var density = ArrayPool<double>.Shared.Rent(BufferSize);
        var scratch = ArrayPool<double>.Shared.Rent(BufferSize);
        try
        {
            CatchmentDensity(city, density, scratch);
            // Start at each terminal or junction. Only degree-two nodes belong
            // to a single chain. The second pass covers isolated closed loops.
            for (int i = 0; i < paths.Count; i++)
            {
                if (paths[i].Count == 2) continue;
                foreach (int next in paths[i])
                    if (paths[next].Count == 2 ? !visited[next] : i < next) Trace(i, next);
            }
            for (int i = 0; i < paths.Count; i++)
                if (paths[i].Count == 2 && !visited[i]) Trace(i, paths[i][0]);
        }
        finally
        {
            ArrayPool<double>.Shared.Return(density);
            ArrayPool<double>.Shared.Return(scratch);
        }

        void Trace(int start, int next)
        {
            var sites = new List<Crossing>();
            double distance = 0;
            int node = start;
            while (true)
            {
                if (crossings.TryGetValue(node, out var site))
                {
                    int x = Math.Clamp((int)(site.X / Block), 0, Side - 1);
                    int y = Math.Clamp((int)(site.Y / Block), 0, Side - 1);
                    sites.Add(new(node, distance, density[Origin + y * Stride + x], arterials.Contains(node)));
                }
                if (node != start && paths[node].Count != 2) break;
                if (paths[node].Count == 2) visited[node] = true;
                distance += meters(node, next);
                int previous = node;
                node = next;
                if (node == start) break;
                if (paths[node].Count == 2)
                    next = paths[node][0] == previous ? paths[node][1] : paths[node][0];
            }
            if (sites.Count == 0) return;
            chains.Add(sites);
            // A highway can stop inside a block. Anchor its nearest frontage.
            if (paths[start].Count == 1 && Eligible(sites[0])) Install(sites[0]);
            if (paths[node].Count == 1 && Eligible(sites[^1])) Install(sites[^1]);
        }

        bool Eligible(Crossing c) => c.Density >= MinimumDensity && double.IsPositiveInfinity(nearest[c.Node]);

        foreach (var sites in chains)
        {
            double last = double.NegativeInfinity;
            double end = exits.ContainsKey(sites[^1].Node) ? sites[^1].Meters : double.PositiveInfinity;
            for (int i = 0; i < sites.Count; i++)
            {
                var c = sites[i];
                if (nearest[c.Node] < 150) last = c.Meters;
                if (!Eligible(c)) continue;
                double target = c.Target;
                if (c.Meters < target * 0.5 || c.Meters - last < target || end - c.Meters < 0.45 * target)
                    continue;
                if (!c.Arterial)
                {
                    for (int j = i + 1; j < sites.Count && sites[j].Meters - c.Meters <= 0.35 * target; j++)
                    {
                        var ahead = sites[j];
                        if (!ahead.Arterial || !Eligible(ahead) || end - ahead.Meters < 0.45 * ahead.Target) continue;
                        c = ahead;
                        i = j;
                        break;
                    }
                }
                Install(c);
                last = c.Meters;
            }
        }
    }
}
