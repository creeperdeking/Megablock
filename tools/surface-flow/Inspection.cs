using System.Text.Json;
using static SurfaceFlow.Surface;

namespace SurfaceFlow;

// Diagnostic for the aligned, single-block LA opening used by RunFootprint.
// Neither the connectivity audit nor the intervention changes the editor map.
internal static class Inspection
{
    public static void Write(string path, JsonElement root, Surface map, int stride, int[] sinks,
        (int Cell, double Trips)[] origins, Result before)
    {
        int[] step = [-stride, 1, stride, -1];
        var network = root.GetProperty("infrastructure");
        var nodes = network.GetProperty("nodes").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetInt32(),
            n => (X: Half(n, "x"), Y: Half(n, "y")));
        var roads = new List<int[]>();
        var highways = new List<int[]>();
        foreach (var e in network.GetProperty("edges").EnumerateArray())
        {
            var a = nodes[e.GetProperty("from").GetInt32()];
            var b = nodes[e.GetProperty("to").GetInt32()];
            switch (e.GetProperty("kind").GetString())
            {
                case "SurfaceRoad": roads.Add([a.X, a.Y, b.X, b.Y]); break;
                case "Highway": highways.Add([a.X, a.Y, b.X, b.Y]); break;
            }
        }

        // A separate undirected connectivity check. Every perimeter owns its
        // corners and midpoints. Drawn roads already split at street junctions.
        int span = 2 * stride - 1;
        var parent = Enumerable.Range(0, span * span).ToArray();
        int Find(int p) => parent[p] == p ? p : parent[p] = Find(parent[p]);
        void Join(int a, int b) => parent[Find(a)] = Find(b);
        int Vertex(int cell) => 2 * (cell % stride + cell / stride * span);
        var frontage = new bool[parent.Length];
        var quarters = new int[stride * stride];
        int[] corner = [0, 1, stride, stride + 1];
        var blocks = root.GetProperty("placements").EnumerateArray().Select(p =>
            (Cell: map.Cell(Half(p, "x") / 2, Half(p, "y") / 2), Source: p.GetProperty("source"))).ToArray();
        foreach (var (c, _) in blocks)
        {
            for (int i = 0; i < 4; i++) quarters[c + corner[i]] |= 8 >> i;
            int v = Vertex(c);
            for (int y = 0; y <= 2; y++)
            for (int x = 0; x <= 2; x++)
            {
                if (x == 1 && y == 1) continue;
                int p = v + x + span * y;
                frontage[p] = true;
                Join(v, p);
            }
        }
        int Groups() => blocks.Select(p => Find(Vertex(p.Cell))).Distinct().Count();
        int initialGroups = Groups();
        foreach (var (c, _) in origins)
            if (double.IsFinite(before.From(c)) != (Find(Vertex(c)) == Find(Vertex(sinks[0]))))
                throw new InvalidDataException("Perimeter reachability disagrees with the initial field.");
        foreach (var road in roads)
        {
            int dx = road[2] - road[0], dy = road[3] - road[1];
            if (dx != 0 && dy != 0 && Math.Abs(dx) != Math.Abs(dy))
                throw new InvalidDataException("Expected grid or diagonal streets.");
            int a = road[0] + span * road[1], b = road[2] + span * road[3];
            if (a == b) throw new InvalidDataException("Zero-length street.");
            Join(a, b);
            int delta = Math.Sign(dx) + span * Math.Sign(dy);
            for (int v = a + delta; v != b; v += delta)
                if (frontage[v]) Join(a, v);
        }
        var groups = blocks.GroupBy(b => Find(Vertex(b.Cell))).ToDictionary(g => g.Key, g => g.Count());
        int main = Find(Vertex(sinks[0]));
        var lost = blocks.Where(b => Find(Vertex(b.Cell)) != main).ToArray();
        Console.WriteLine($"With {roads.Count} saved surface sections: {initialGroups} -> {groups.Count} groups, " +
            $"{groups[main]} blocks connected, {lost.Length} outside with " +
            $"{lost.Sum(b => b.Source.GetProperty("residents").GetDouble()):F0} residents and " +
            $"{lost.Sum(b => b.Source.GetProperty("jobs").GetDouble()):F0} jobs.");

        // Hold streets and demand fixed. Do the heavy bands move with the target?
        int[] shiftedSinks = sinks.Select(c => c + 4).ToArray();
        if (sinks[0] != map.Cell(101, 126) || !blocks.Any(b => b.Cell == shiftedSinks[0]))
            throw new InvalidDataException("The inspection scenarios need the original LA destination and its comparison site.");
        var shifted = map.Send(shiftedSinks, origins);
        if (shifted.Unreachable != before.Unreachable) throw new InvalidDataException("Target in another component.");
        double Volume(Result r, int c) => r.Entering(c, North) + r.Entering(c, East) + r.Entering(c, South) + r.Entering(c, West);
        void ReportBands(Result r, int[] targets)
        {
            var busy = origins.Select(o => o.Cell).Where(c => !targets.Contains(c) && Volume(r, c) >= 500).ToArray();
            int Aligned(int[] sites) => busy.Count(c => sites.Any(t => c % stride == t % stride));
            Console.WriteLine($"Target x={targets[0] % stride}: {busy.Length} busy cells, " +
                $"{Aligned(sinks)} in original columns, {Aligned(shiftedSinks)} in shifted columns.");
        }
        ReportBands(before, sinks);
        ReportBands(shifted, shiftedSinks);

        // Choose a busy shared crossing with a genuine alternative, away from
        // the destination. Remove only its boulevard. Keep both local halves.
        double Out(Result r, int c, int side) => map.Permeability(c, side) == 0
            ? 0 : r.Entering(c + step[side], side ^ 2);
        var (start, side) = (from o in origins
                             let c = o.Cell
                             where before.From(c) >= 12 && double.IsFinite(before.From(c))
                             where Enumerable.Range(0, 4).Count(s => Out(before, c, s) > 0) > 1
                             from s in Enumerable.Range(0, 4)
                             where map.Permeability(c, s) == 3
                             orderby Out(before, c, s) descending, c, s
                             select (c, s)).First();
        int end = start + step[side];
        map.SetFace(Math.Min(start, end), Math.Abs(start - end) == 1 ? East : South, 0, 2);
        map.Compile();
        var after = map.Send(sinks, origins);
        Console.WriteLine($"Removed boulevard from ({start % stride},{start / stride}) to " +
            $"({end % stride},{end / stride}): {Out(before, start, side):F3} -> {Out(after, start, side):F3} units.");

        // Save incoming volumes once. The opposing cell reads the same value as
        // its outgoing volume. Validate conservation before display rounding.
        double[] Row(int c, double trips)
        {
            int group = Find(Vertex(c));
            double[] row = [c, quarters[c], double.IsFinite(before.From(c)) ? before.From(c) : -1,
                group == main ? groups[group] : -groups[group], 0, 0, 0, 0, 0, 0, 0, 0,
                Math.Round(Volume(shifted, c), 2), double.IsFinite(shifted.From(c)) ? shifted.From(c) : -1];
            if (after.From(c) != before.From(c)) throw new InvalidDataException("Crossing time changed.");
            void Read(Result r, int index)
            {
                double balance = double.IsFinite(r.From(c)) ? trips : 0;
                for (int s = 0; s < 4; s++)
                {
                    balance += r.Entering(c, s) - Out(r, c, s);
                    row[index + s] = Math.Round(r.Entering(c, s), 3);
                }
                if (!sinks.Contains(c) && Math.Abs(balance) > 1e-7)
                    throw new InvalidDataException($"Flow imbalance at cell {c}.");
            }
            Read(before, 4);
            Read(after, 8);
            return row;
        }
        if (Math.Abs(after.Arrived - before.Arrived) > 1e-7 || after.Unreachable != before.Unreachable)
            throw new InvalidDataException("Lost demand after edit.");
        var data = new { stride, sinks, shiftedSinks, start, end, roads, highways, supplied = blocks.Length,
            arrived = (int)Math.Round(before.Arrived), connected = groups[main],
            cells = origins.Select(o => Row(o.Cell, o.Trips)) };
        using var template = new StreamReader(typeof(Inspection).Assembly.GetManifestResourceStream("SurfaceFlow.Inspection.html")!);
        string html = template.ReadToEnd().Replace("%%DATA%%", JsonSerializer.Serialize(data));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, html);
        Console.WriteLine($"Inspection map: {Path.GetFullPath(path)}");
    }

    private static int Half(JsonElement p, string key)
    {
        int v = p.GetProperty(key).GetInt32();
        if (v % 128 != 0) throw new InvalidDataException("Expected half-block coordinates.");
        return v / 128;
    }
}
