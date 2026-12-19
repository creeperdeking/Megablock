using System.Globalization;

namespace Megablock.Sim;

// Only the benchmark assembly includes the historical CSV inputs and scenario helpers.
public static partial class MultiMode
{
    /// <summary>
    /// Loads LA Metro (subway + light rail) and Metrolink (commuter rail) links mapped onto quadtree zones.
    /// </summary>
    public static (List<RailLink> UrbanLinks, List<RailLink> CommuterLinks, bool[] HasUrbanStation, bool[] HasCommuterStation)
        LoadRailNetwork(string railCsv, UnifiedGraph graph, Zone[] zones, MultiModeParams mp)
    {
        int z = zones.Length;
        var hasUrban = new bool[z];
        var hasCommuter = new bool[z];
        var urbanMap = new Dictionary<(int A, int B), (double BestSpeed, bool IsSubway, int Lines)>();
        var commMap = new Dictionary<(int A, int B), int>();

        if (!File.Exists(railCsv))
            return ([], [], hasUrban, hasCommuter);

        var blockToZone = new Dictionary<(int Bx, int By), int>(graph.Blocks.Length);
        for (int zi = 0; zi < z; zi++)
            foreach (int bi in zones[zi].MemberBlocks)
                blockToZone[(graph.Blocks[bi].Bx, graph.Blocks[bi].By)] = zi;

        int ZoneNear(int bx, int by)
        {
            if (blockToZone.TryGetValue((bx, by), out int exact)) return exact;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (blockToZone.TryGetValue((bx + dx, by + dy), out int near)) return near;
            return -1;
        }

        foreach (var line in File.ReadLines(railCsv).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',');
            string kind = parts[0].Trim();
            int x0 = int.Parse(parts[1]), y0 = int.Parse(parts[2]);
            int x1 = int.Parse(parts[3]), y1 = int.Parse(parts[4]);
            int lines = parts.Length >= 7 && int.TryParse(parts[6].Trim(), out int lc) ? Math.Max(1, lc) : 1;
            int z0 = ZoneNear(x0, y0);
            int z1 = ZoneNear(x1, y1);
            if (z0 < 0 || z1 < 0) continue;

            if (kind == "subway" || kind == "light_rail")
            {
                hasUrban[z0] = true;
                hasUrban[z1] = true;
                if (z0 != z1)
                {
                    var key = z0 < z1 ? (z0, z1) : (z1, z0);
                    bool sub = kind == "subway";
                    double spd = sub ? mp.SubwaySpeedKmh : mp.LightRailSpeedKmh;
                    if (!urbanMap.TryGetValue(key, out var prev))
                        urbanMap[key] = (spd, sub, lines);
                    else
                        urbanMap[key] = (Math.Max(prev.BestSpeed, spd), prev.IsSubway || sub, Math.Max(prev.Lines, lines));
                }
            }
            else if (kind == "commuter")
            {
                hasCommuter[z0] = true;
                hasCommuter[z1] = true;
                if (z0 != z1)
                {
                    var key = z0 < z1 ? (z0, z1) : (z1, z0);
                    commMap[key] = Math.Max(commMap.GetValueOrDefault(key), lines);
                }
            }
        }

        double ZoneDist(int u, int v)
        {
            double dx = zones[u].CenterXCells - zones[v].CenterXCells;
            double dy = zones[u].CenterYCells - zones[v].CenterYCells;
            return Math.Max(768.0, Math.Sqrt(dx * dx + dy * dy) * 3.0);
        }

        var urbanLinks = new List<RailLink>(urbanMap.Count);
        foreach (var ((u, v), (spd, sub, lc)) in urbanMap)
            urbanLinks.Add(new RailLink(u, v, ZoneDist(u, v), spd, IsCommuter: false, IsSubway: sub, LineCount: lc));

        var commLinks = new List<RailLink>(commMap.Count);
        foreach (var ((u, v), lc) in commMap)
            commLinks.Add(new RailLink(u, v, ZoneDist(u, v), mp.CommuterRailSpeedKmh, IsCommuter: true, IsSubway: false, LineCount: lc));

        return (urbanLinks, commLinks, hasUrban, hasCommuter);
    }

    /// <summary>
    /// Adds synthetic radial Metro + Commuter Rail spokes radiating from Downtown LA for Chicago-style counterfactual testing.
    /// </summary>
    public static void AddSyntheticRadialRail(
        Zone[] zones,
        List<RailLink> urbanLinks,
        List<RailLink> commuterLinks,
        bool[] hasUrban,
        bool[] hasCommuter,
        MultiModeParams mp)
    {
        int z = zones.Length;
        int dtla = Enumerable.Range(0, z).MaxBy(i => zones[i].Jobs);
        double ox = zones[dtla].CenterXCells, oy = zones[dtla].CenterYCells;

        // 8 radial corridors from DTLA: Metro out to 24 km, Commuter Rail out to 75 km
        double[] angles = [0, 45, 90, 135, 180, 225, 270, 315];
        var urbanSeen = new HashSet<(int, int)>(urbanLinks.Select(l => l.FromZone < l.ToZone ? (l.FromZone, l.ToZone) : (l.ToZone, l.FromZone)));
        var commSeen = new HashSet<(int, int)>(commuterLinks.Select(l => l.FromZone < l.ToZone ? (l.FromZone, l.ToZone) : (l.ToZone, l.FromZone)));

        int Nearest(double x, double y, double maxDistCells)
        {
            int best = -1;
            double best2 = maxDistCells * maxDistCells;
            for (int i = 0; i < z; i++)
            {
                double dx = zones[i].CenterXCells - x, dy = zones[i].CenterYCells - y;
                double d2 = dx * dx + dy * dy;
                if (d2 < best2) { best2 = d2; best = i; }
            }
            return best;
        }

        foreach (double deg in angles)
        {
            double rad = deg * Math.PI / 180.0;
            double ux = Math.Cos(rad), uy = Math.Sin(rad);

            // Metro spoke every ~3 km out to 27 km
            int prevU = dtla;
            hasUrban[dtla] = true;
            for (double km = 3.0; km <= 27.0; km += 3.0)
            {
                double cells = km * 1000.0 / 3.0;
                int cur = Nearest(ox + ux * cells, oy + uy * cells, 1000.0);
                if (cur < 0 || cur == prevU) continue;
                hasUrban[cur] = true;
                var key = prevU < cur ? (prevU, cur) : (cur, prevU);
                if (urbanSeen.Add(key))
                {
                    double distM = Math.Max(768.0, Hypot(zones[prevU].CenterXCells - zones[cur].CenterXCells, zones[prevU].CenterYCells - zones[cur].CenterYCells) * 3.0);
                    urbanLinks.Add(new RailLink(prevU, cur, distM, mp.SubwaySpeedKmh, false, true));
                }
                prevU = cur;
            }

            // Commuter rail spoke every ~8 km out to 72 km
            int prevC = dtla;
            hasCommuter[dtla] = true;
            for (double km = 8.0; km <= 72.0; km += 8.0)
            {
                double cells = km * 1000.0 / 3.0;
                int cur = Nearest(ox + ux * cells, oy + uy * cells, 2000.0);
                if (cur < 0 || cur == prevC) continue;
                hasCommuter[cur] = true;
                var key = prevC < cur ? (prevC, cur) : (cur, prevC);
                if (commSeen.Add(key))
                {
                    double distM = Math.Max(1500.0, Hypot(zones[prevC].CenterXCells - zones[cur].CenterXCells, zones[prevC].CenterYCells - zones[cur].CenterYCells) * 3.0);
                    commuterLinks.Add(new RailLink(prevC, cur, distM, mp.CommuterRailSpeedKmh, true, false));
                }
                prevC = cur;
            }
        }
    }

}

public static partial class HousingMarket
{
    public sealed record PumaTruth(
        string Code,
        string Name,
        double OccUnits,
        double MedRent,
        double MedRentPerRoom,
        double MedValPerRoom,
        double MedWage,
        double RoomsPerPerson,
        double MfShare);

    public static (Dictionary<int, string> ZoneToPuma, Dictionary<string, PumaTruth> Pumas) LoadPumaTruth(string zonePumaCsv, string truthCsv)
    {
        var z2p = new Dictionary<int, string>();
        foreach (var line in File.ReadLines(zonePumaCsv).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',', 3);
            z2p[int.Parse(parts[0])] = parts[1].Trim();
        }

        var pumas = new Dictionary<string, PumaTruth>();
        foreach (var line in File.ReadLines(truthCsv).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            // Parse CSV handling quoted PUMA name
            var cols = ParseCsvLine(line);
            string code = cols[0].Trim();
            pumas[code] = new PumaTruth(
                code,
                cols[1],
                double.Parse(cols[2], CultureInfo.InvariantCulture),
                double.Parse(cols[3], CultureInfo.InvariantCulture),
                double.Parse(cols[4], CultureInfo.InvariantCulture),
                double.Parse(cols[6], CultureInfo.InvariantCulture),
                double.Parse(cols[8], CultureInfo.InvariantCulture),
                double.Parse(cols[11], CultureInfo.InvariantCulture),
                double.Parse(cols[13], CultureInfo.InvariantCulture));
        }
        return (z2p, pumas);
    }

    private static string[] ParseCsvLine(string line)
    {
        var cols = new List<string>();
        bool inQuotes = false;
        var cur = new System.Text.StringBuilder();
        foreach (char c in line)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (c == ',' && !inQuotes) { cols.Add(cur.ToString()); cur.Clear(); continue; }
            cur.Append(c);
        }
        cols.Add(cur.ToString());
        return cols.ToArray();
    }

    public static void ValidateAgainstPumas(
        string label,
        Zone[] zones,
        double[] homesPerZone,
        MarketEquilibrium eq,
        Dictionary<int, string> zoneToPuma,
        Dictionary<string, PumaTruth> truth)
    {
        // Aggregate predicted rent to PUMA (weighted by homes)
        var predNum = new Dictionary<string, double>();
        var predDen = new Dictionary<string, double>();
        for (int i = 0; i < zones.Length; i++)
        {
            if (!zoneToPuma.TryGetValue(i, out string? p)) continue;
            double h = Math.Max(1.0, homesPerZone[i]);
            predNum[p] = predNum.GetValueOrDefault(p) + eq.Rent[i] * h;
            predDen[p] = predDen.GetValueOrDefault(p) + h;
        }

        var items = new List<(PumaTruth Truth, double Pred)>();
        foreach (var (p, num) in predNum)
        {
            if (!truth.TryGetValue(p, out var t) || t.MedRentPerRoom <= 0) continue;
            items.Add((t, num / predDen[p]));
        }

        // Rescale predicted median to match LA median ($415/rm) for level-free spatial comparison
        var rawPreds = items.Select(x => x.Pred).OrderBy(x => x).ToArray();
        var realRents = items.Select(x => x.Truth.MedRentPerRoom).OrderBy(x => x).ToArray();
        double scale = realRents[realRents.Length / 2] / Math.Max(1e-6, rawPreds[rawPreds.Length / 2]);

        var xs = items.Select(x => x.Pred * scale).ToArray();
        var ys = items.Select(x => x.Truth.MedRentPerRoom).ToArray();
        var yVals = items.Select(x => x.Truth.MedValPerRoom).ToArray();

        double rRent = Pearson(xs, ys);
        double rhoRent = Spearman(xs, ys);
        double rLogRent = Pearson(xs.Select(v => Math.Log(v)).ToArray(), ys.Select(v => Math.Log(v)).ToArray());
        double rVal = Pearson(xs.Select(v => Math.Log(v)).ToArray(), yVals.Select(v => Math.Log(Math.Max(1, v))).ToArray());

        var xsSorted = xs.OrderBy(v => v).ToArray();
        double p90p10Pred = xsSorted[(int)(0.9 * xsSorted.Length)] / Math.Max(1, xsSorted[(int)(0.1 * xsSorted.Length)]);
        double p90p10Real = realRents[(int)(0.9 * realRents.Length)] / Math.Max(1, realRents[(int)(0.1 * realRents.Length)]);

        double mae = items.Select((x, idx) => Math.Abs(xs[idx] - ys[idx])).Average();
        double mape = items.Select((x, idx) => Math.Abs(xs[idx] - ys[idx]) / ys[idx]).Average();

        Console.WriteLine($"--- {label} ({eq.Iterations} iters, {eq.ElapsedMs:F1} ms) ---");
        Console.WriteLine($"  Across {items.Count} LA PUMAs vs Real ACS 2019 Rent/Room:");
        Console.WriteLine($"    Pearson r={rRent:F3} (log-r={rLogRent:F3}) | Spearman rho={rhoRent:F3} | log-HomeVal/Room r={rVal:F3}");
        Console.WriteLine($"    Spread p90/p10: Pred={p90p10Pred:F2}x vs Real={p90p10Real:F2}x | MAE=${mae:F0}/rm ({mape:P1})");

        // Show top 5 over-predicted and top 5 under-predicted PUMAs to expose missing factors!
        var residuals = items.Select((x, idx) => (x.Truth, Pred: xs[idx], Diff: xs[idx] - ys[idx])).ToList();
        Console.WriteLine("  Biggest UNDER-predictions (real LA is MORE expensive than model predicts):");
        foreach (var r in residuals.OrderBy(r => r.Diff).Take(5))
            Console.WriteLine($"    {r.Truth.Code}  real=${r.Truth.MedRentPerRoom,4:F0}  pred=${r.Pred,4:F0}  ({r.Diff,+5:F0})  {r.Truth.Name[..Math.Min(54, r.Truth.Name.Length)]}");
        Console.WriteLine("  Biggest OVER-predictions (real LA is CHEAPER than model predicts):");
        foreach (var r in residuals.OrderByDescending(r => r.Diff).Take(5))
            Console.WriteLine($"    {r.Truth.Code}  real=${r.Truth.MedRentPerRoom,4:F0}  pred=${r.Pred,4:F0}  ({r.Diff,+5:F0})  {r.Truth.Name[..Math.Min(54, r.Truth.Name.Length)]}");
        Console.WriteLine();
    }

    private static double Pearson(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average();
        double num = 0, da = 0, db = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double xa = a[i] - ma, xb = b[i] - mb;
            num += xa * xb; da += xa * xa; db += xb * xb;
        }
        return da > 0 && db > 0 ? num / Math.Sqrt(da * db) : 0;
    }

    private static double Spearman(double[] a, double[] b) => Pearson(Ranks(a), Ranks(b));

    private static double[] Ranks(double[] v)
    {
        var order = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray();
        var ranks = new double[v.Length];
        for (int i = 0; i < order.Length; i++) ranks[order[i]] = i;
        return ranks;
    }
}

public static partial class QuadGraphBuilder
{
    static partial void LoadBenchmarkArterials(string arterialsCsv,
        Dictionary<(int, int, int, int), (double Lanes, double SpeedKmh)> blockArterials)
    {
        if (File.Exists(arterialsCsv))
        {
            foreach (var line in File.ReadLines(arterialsCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                int x0 = int.Parse(parts[0]), y0 = int.Parse(parts[1]), x1 = int.Parse(parts[2]), y1 = int.Parse(parts[3]);
                double lanes = double.Parse(parts[4], CultureInfo.InvariantCulture);
                double spd = double.Parse(parts[5], CultureInfo.InvariantCulture);
                var key = (x0, y0).CompareTo((x1, y1)) < 0 ? (x0, y0, x1, y1) : (x1, y1, x0, y0);
                blockArterials[key] = (lanes, spd);
            }
        }
    }
}

public static partial class ZoneBuilder
{
    public static void ExportBlockZones(string path, UnifiedGraph graph, Zone[] zones)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var w = new StreamWriter(path);
        w.WriteLine("bx,by,zone");
        foreach (var zone in zones)
        {
            foreach (int bi in zone.MemberBlocks)
            {
                var b = graph.Blocks[bi];
                w.WriteLine($"{b.Bx},{b.By},{zone.Id}");
            }
        }
    }
}
