namespace SurfaceFlow;

// Controlled comparisons for the unit-time, open-turn experiment only.
// The solver itself and the inspector's baseline are unchanged.
internal static class AxisStudy
{
    public static void Run(Surface la, int stride, int[] sinks, (int Cell, double Trips)[] origins, Surface.Result baseline)
    {
        const int n = 102;
        var grid = new Surface(n, n);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            if (x + 1 < n) grid.SetFace(grid.Cell(x, y), Surface.East, 3);
            if (y + 1 < n) grid.SetFace(grid.Cell(x, y), Surface.South, 3);
        }
        grid.Compile();
        int[] centre = [grid.Cell(50, 50), grid.Cell(51, 50), grid.Cell(50, 51), grid.Cell(51, 51)];
        var uniform = Enumerable.Range(0, n * n).Select(c => (c, 1d)).ToArray();
        (int Cell, double Trips)[] one = [(grid.Cell(56, 71), 100)];
        Directory.CreateDirectory("tools/surface-flow/out");
        using var csv = new StreamWriter("tools/surface-flow/out/axes.csv");
        csv.WriteLine("case,x,y,steps,aligned,local,current,equalPaths");
        Compare("single", grid, n, centre, one, grid.Send(centre, one), csv);
        Compare("grid", grid, n, centre, uniform, grid.Send(centre, uniform), csv);
        Compare("LA", la, stride, sinks, origins, baseline, csv);

        // Keep every LA gap and origin, but give exposed and interior faces
        // the same permeability. Copy only east/south as faces are shared.
        var flat = new Surface(stride, stride);
        for (int c = 0; c < stride * stride; c++)
        for (int side = Surface.East; side <= Surface.South; side++)
            if (la.Permeability(c, side) > 0) flat.SetFace(c, side, 3);
        flat.Compile();
        var homogeneous = flat.Send(sinks, origins);
        Check(homogeneous.Arrived, baseline.Arrived);
        for (int c = 0; c < stride * stride; c++)
            if (homogeneous.From(c) != baseline.From(c)) throw new InvalidOperationException("LA distances changed.");
        Compare("LA-flat", flat, stride, sinks, origins, homogeneous, csv);
    }

    private static void Compare(string name, Surface map, int width, int[] sinks, (int Cell, double Trips)[] origins,
        Surface.Result current, TextWriter csv)
    {
        var local = map.Send(sinks, origins, includeDownstream: false);
        int[] step = [-width, 1, width, -1];
        int size = width * width;
        bool Aligned(int c) => sinks.Any(s => s % width == c % width || s / width == c / width);
        var cells = Enumerable.Range(0, size).Where(c => double.IsFinite(current.From(c)))
            .OrderBy(current.From).ToArray();
        var trips = new double[size];
        foreach (var (c, mass) in origins) trips[c] += mass;

        // On this fixture all used faces must reduce the remaining distance by
        // exactly one. Verify this before collapsing the entry states to cells.
        var next = new int[size][];
        var count = new double[size];
        var incoming = new double[size];
        var localIncoming = new double[size];
        foreach (int c in cells)
        {
            next[c] = [];
            for (int side = 0; side < 4; side++)
            {
                int neighbour = c + step[side];
                double a = current.Entering(c, side), b = local.Entering(c, side);
                incoming[c] += a;
                localIncoming[c] += b;
                bool open = map.Permeability(c, side) > 0;
                if ((a > 0 || b > 0) && (!open || current.From(neighbour) != current.From(c) + 1))
                    throw new InvalidOperationException("Found a non-shortest movement.");
                if (open && current.From(neighbour) == current.From(c) - 1)
                    next[c] = [..next[c], neighbour];
            }
            // Count suffixes without enumerating paths. These counts are used
            // as relative weights only and fit in a double for these fixtures.
            count[c] = sinks.Contains(c) ? 1 : next[c].Sum(v => count[v]);
            if (!(count[c] > 0 && double.IsFinite(count[c]))) throw new InvalidOperationException("Invalid route count.");
        }
        var equalPaths = new double[size];
        foreach (int c in cells.Reverse())
            foreach (int v in next[c])
                equalPaths[v] += (trips[c] + equalPaths[c]) * (count[v] / count[c]);

        // Every trip starting farther out must enter each distance ring once.
        // Exclude the trips that start on the ring itself in all three counts.
        Console.WriteLine($"{name}     steps   crossing       local     current  equal paths    forced");
        var forced = new bool[size];
        foreach (int d in new[] { 1, 5, 10, 15, 20, 25, 30, 40 })
        {
            var ring = cells.Where(c => current.From(c) == d).ToArray();
            double total = cells.Where(c => current.From(c) > d).Sum(c => trips[c]);
            if (total == 0) continue;
            // At distance d, can any shortest continuation avoid the axes?
            // Propagate the answer outwards separately for each ring.
            double required = 0;
            foreach (int c in cells)
            {
                if (current.From(c) < d) continue;
                forced[c] = current.From(c) == d ? Aligned(c) : next[c].All(v => forced[v]);
                if (current.From(c) > d && forced[c]) required += trips[c];
            }
            double Share(double[] values)
            {
                Check(ring.Sum(c => values[c]), total);
                double aligned = ring.Where(Aligned).Sum(c => values[c]);
                if (aligned + 1e-7 < required) throw new InvalidOperationException("Below mandatory flow.");
                return 100 * aligned / total;
            }
            Console.WriteLine($"{name,-9} {d,4} {total,10:F2} {Share(localIncoming),10:F3}% {Share(incoming),10:F3}% " +
                $"{Share(equalPaths),10:F3}% {100 * required / total,9:F3}%");
        }
        foreach (double[] values in new[] { localIncoming, incoming, equalPaths })
        {
            Check(sinks.Sum(c => values[c] + trips[c]), current.Arrived);
            Check(values.Sum(), cells.Sum(c => trips[c] * current.From(c)));
        }
        if (name == "single")
        {
            // Five horizontal and twenty vertical steps, in any order.
            Check(count[origins[0].Cell], 53130);
            Check(equalPaths[origins[0].Cell - 1], 20);
            int west = origins[0].Cell - 1;
            Console.WriteLine($"First step left out of 100: {localIncoming[west]:F3}, {incoming[west]:F3}, {equalPaths[west]:F3}");
        }
        foreach (int c in cells)
            csv.WriteLine($"{name},{c % width},{c / width},{current.From(c)},{(Aligned(c) ? 1 : 0)}," +
                $"{localIncoming[c]:F6},{incoming[c]:F6},{equalPaths[c]:F6}");
    }

    private static void Check(double value, double expected)
    {
        if (!double.IsFinite(value) || Math.Abs(value - expected) > 1e-6)
            throw new InvalidOperationException($"Axis study got {value}, expected {expected}.");
    }
}
