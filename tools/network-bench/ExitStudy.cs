using Megablock;

namespace NetworkBench;

internal static class ExitStudy
{
    private const int Block = EditorConstants.BlockCells; // 256 cells = 768 m
    private const double CellM = EditorConstants.CellSizeMeters; // 3.0 m
    private const double BlockKm = Block * CellM / 1000.0; // 0.768 km
    private const double BlockAreaKm2 = BlockKm * BlockKm;

    public static void Run()
    {
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText("data/city.json"), warnings);
        if (warnings.Count > 0) Console.WriteLine("Warnings: " + string.Join("; ", warnings));

        var parcels = MapParcels.CaptureParcels(city);
        var plan = HighwayPlan.Capture(city, parcels);
        var e5Exits = plan.Exits.ToArray();
        var allCrossings = plan.Crossings.ToArray();

        Console.WriteLine($"=== LA E5 Highway Exits Anatomy ===");
        Console.WriteLine($"Placements: {city.Placements.Count:N0}, Highways: {city.Infrastructure.Edges.Count(e => e.Kind == InfrastructureKind.Highway):N0}, Junctions: {city.HighwayJunctions.Count:N0}");
        Console.WriteLine($"Total eligible crossings: {allCrossings.Length:N0}, Installed E5 exits: {e5Exits.Length:N0}");

        var capGroups = e5Exits
            .Select(e => e.Ramps ?? RampPair.Standard)
            .GroupBy(r => (r.Entry, r.Exit))
            .OrderByDescending(g => g.Count());
        Console.WriteLine("Ramp capacity breakdown (Entry/Exit veh/h): " +
            string.Join(", ", capGroups.Select(g => $"{g.Key.Entry}/{g.Key.Exit}: {g.Count()}")));

        // Build 256x256 block activity density grid (Residents + Jobs)
        var activity = new double[256, 256];
        foreach (var p in city.Placements)
        {
            int bx = p.X / Block, by = p.Y / Block;
            if ((uint)bx < 256 && (uint)by < 256)
            {
                if (p.Source is { } s)
                    activity[bx, by] = s.Residents + s.Jobs;
            }
        }

        // Gaussian/disk catchment density (activity per km^2) around a cell coordinate
        double CatchmentDensity(double xCells, double yCells, double radiusBlocks)
        {
            double bx = xCells / Block - 0.5, by = yCells / Block - 0.5;
            int r = (int)Math.Ceiling(radiusBlocks * 1.5);
            int cx = (int)Math.Round(bx), cy = (int)Math.Round(by);
            double sigma2 = radiusBlocks * radiusBlocks * 0.5;
            double sum = 0, wSum = 0;
            for (int y = Math.Max(0, cy - r); y <= Math.Min(255, cy + r); y++)
            for (int x = Math.Max(0, cx - r); x <= Math.Min(255, cx + r); x++)
            {
                double dx = x - bx, dy = y - by;
                double d2 = dx * dx + dy * dy;
                if (d2 > r * r) continue;
                double w = Math.Exp(-d2 / (2.0 * sigma2));
                sum += activity[x, y] * w;
                wSum += w;
            }
            return wSum > 0 ? (sum / wSum) / BlockAreaKm2 : 0;
        }

        // Identify highway endpoints, junctions, and arterial crossings
        var hwLinks = city.Infrastructure.Links().Where(l => l.Kind == InfrastructureKind.Highway).ToArray();
        var hwDeg = new Dictionary<(int X, int Y), int>();
        foreach (var l in hwLinks)
        {
            hwDeg[(l.X0, l.Y0)] = hwDeg.GetValueOrDefault((l.X0, l.Y0)) + 1;
            hwDeg[(l.X1, l.Y1)] = hwDeg.GetValueOrDefault((l.X1, l.Y1)) + 1;
        }
        var endpoints = hwDeg.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToHashSet();
        var junctions = hwDeg.Where(kv => kv.Value >= 3).Select(kv => kv.Key).ToHashSet();
        bool NearSet(double x, double y, HashSet<(int X, int Y)> pts, double tolCells)
        {
            double t2 = tolCells * tolCells;
            foreach (var p in pts)
            {
                double dx = p.X - x, dy = p.Y - y;
                if (dx * dx + dy * dy <= t2) return true;
            }
            return false;
        }

        var arterialSites = plan.ArterialCrossings.ToHashSet();
        bool IsArterialCrossing(HighwayExit site) => arterialSites.Contains(site.Site);

        int atEndpoint = e5Exits.Count(e => NearSet(e.X, e.Y, endpoints, 16));
        int nearEndpoint1k = e5Exits.Count(e => NearSet(e.X, e.Y, endpoints, 333));
        int atJunction = e5Exits.Count(e => NearSet(e.X, e.Y, junctions, 16));
        int nearJunction1k = e5Exits.Count(e => NearSet(e.X, e.Y, junctions, 333));
        int onArterial = e5Exits.Count(e => IsArterialCrossing(e));
        int crossOnArterial = allCrossings.Count(e => IsArterialCrossing(e));
        Console.WriteLine($"E5 exits at endpoint (<=50m / <=1km): {atEndpoint} / {nearEndpoint1k} (total endpoints: {endpoints.Count})");
        Console.WriteLine($"E5 exits at junction (<=50m / <=1km): {atJunction} / {nearJunction1k} (total junctions: {junctions.Count})");
        Console.WriteLine($"E5 exits on arterial crossing: {onArterial}/{e5Exits.Length} ({100.0 * onArterial / e5Exits.Length:F1}%) vs all crossings {crossOnArterial}/{allCrossings.Length} ({100.0 * crossOnArterial / allCrossings.Length:F1}%)");

        // Build highway chains (ordered sequences of crossings along each degree-2 highway corridor)
        var chains = BuildHighwayChains(hwLinks, allCrossings, junctions, endpoints, IsArterialCrossing);
        double totalHwKm = chains.Sum(c => c.TotalKm);
        Console.WriteLine($"Highway chains: {chains.Count}, total length: {totalHwKm:F1} km, mean E5 spacing: {totalHwKm / Math.Max(1, e5Exits.Length):F2} km");

        // Measure empirical spacing between consecutive E5 exits along chains vs catchment density!
        var e5Set = e5Exits.Select(e => e.Site).ToHashSet();
        var e5Spacings = new List<(double DistKm, double Dens1, double Dens2, double Dens3, double Dens4)>();
        foreach (var ch in chains)
        {
            int prev = -1;
            for (int i = 0; i < ch.Sites.Count; i++)
            {
                if (!e5Set.Contains(ch.Sites[i].Site.Site)) continue;
                if (prev >= 0)
                {
                    double dist = ch.Sites[i].Km - ch.Sites[prev].Km;
                    double mx = 0.5 * (ch.Sites[prev].Site.X + ch.Sites[i].Site.X);
                    double my = 0.5 * (ch.Sites[prev].Site.Y + ch.Sites[i].Site.Y);
                    e5Spacings.Add((dist, CatchmentDensity(mx, my, 1.0), CatchmentDensity(mx, my, 2.0), CatchmentDensity(mx, my, 3.0), CatchmentDensity(mx, my, 4.0)));
                }
                prev = i;
            }
        }
        var sortedSp = e5Spacings.Select(s => s.DistKm).OrderBy(v => v).ToArray();
        double Pct(double[] a, double p) => a[Math.Clamp((int)(p * (a.Length - 1)), 0, a.Length - 1)];
        Console.WriteLine($"E5 inter-exit spacing (n={sortedSp.Length}): min={sortedSp[0]:F2} p10={Pct(sortedSp, 0.10):F2} p25={Pct(sortedSp, 0.25):F2} med={Pct(sortedSp, 0.50):F2} p75={Pct(sortedSp, 0.75):F2} p90={Pct(sortedSp, 0.90):F2} max={sortedSp[^1]:F2} km");

        // Empirical spacing binned by R=2.5 blocks catchment density
        Console.WriteLine("\n=== Empirical E5 Exit Spacing vs Catchment Density (R=2.5 blocks ~1.9 km) ===");
        double[] bins = [0, 500, 1500, 3500, 6000, 10000, 1e9];
        string[] labels = ["0-500 (rural)", "500-1.5k (exurb)", "1.5k-3.5k (outer)", "3.5k-6k (suburb)", "6k-10k (urban)", "10k+ (dense core)"];
        for (int b = 0; b < labels.Length; b++)
        {
            var inBin = e5Spacings.Where(s =>
            {
                double d = 0.5 * (s.Dens2 + s.Dens3);
                return d >= bins[b] && d < bins[b + 1];
            }).Select(s => s.DistKm).OrderBy(v => v).ToArray();
            if (inBin.Length == 0) continue;
            Console.WriteLine($"  {labels[b],-20} n={inBin.Length,4}  mean={inBin.Average(),5:F2} km  med={Pct(inBin, 0.5),5:F2} km  p25-p75={Pct(inBin, 0.25):F2}-{Pct(inBin, 0.75):F2} km");
        }

        // Also check correlation of log(spacing) vs log(density) for R=1,2,3,4
        double Corr(IEnumerable<(double X, double Y)> pts)
        {
            var arr = pts.ToArray();
            double mx = arr.Average(p => p.X), my = arr.Average(p => p.Y);
            double sxy = 0, sxx = 0, syy = 0;
            foreach (var p in arr) { double dx = p.X - mx, dy = p.Y - my; sxy += dx * dy; sxx += dx * dx; syy += dy * dy; }
            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
        }
        Console.WriteLine("\n=== Log(Spacing) vs Log(Density) Correlation by Catchment Radius ===");
        for (int r = 1; r <= 4; r++)
        {
            double cr = Corr(e5Spacings.Select(s =>
            {
                double d = r switch { 1 => s.Dens1, 2 => s.Dens2, 3 => s.Dens3, _ => s.Dens4 };
                return (Math.Log(Math.Max(50, d)), Math.Log(Math.Max(0.5, s.DistKm)));
            }));
            Console.WriteLine($"  R = {r} blocks ({r * BlockKm:F2} km): r = {cr:F3}");
        }

        // Part 2: Sweep candidate automatic exit algorithms
        Console.WriteLine("\n=== Part 2: Historical candidate locations vs production E5 LA exits ===");
        Console.WriteLine($"{"Algorithm",-48} {"Count",5} {"E5->A med",8} {"E5->A p90",8} {"A->E5 med",8} {"<=1km%",7} {"<=1.5km",8}");

        List<HighwayExit> GenerateExits(
            double radiusBlocks, double minKm, double maxKm, double refDens, double power,
            bool placeAtEndpoints, bool placeAtJunctions, double arterialBonus, double minBuiltDens)
        {
            var chosen = new List<HighwayExit>();
            var chosenPts = new List<(double X, double Y)>();

            bool TooClose(double x, double y, double minMeters)
            {
                double m2 = (minMeters / CellM) * (minMeters / CellM);
                foreach (var p in chosenPts)
                {
                    double dx = p.X - x, dy = p.Y - y;
                    if (dx * dx + dy * dy < m2) return true;
                }
                return false;
            }

            void AddExit(HighwayExit site)
            {
                chosen.Add(site.Site);
                chosenPts.Add((site.X, site.Y));
            }

            double TargetSpacingKm(double dens)
            {
                // Smooth power-law / Hill curve between minKm (dense) and maxKm (sparse)
                double ratio = Math.Pow(Math.Max(1.0, dens) / refDens, power);
                return minKm + (maxKm - minKm) / (1.0 + ratio);
            }

            // First pass: optional anchors at endpoints / junctions (when on built land)
            foreach (var ch in chains)
            {
                if (ch.Sites.Count == 0) continue;
                if (placeAtEndpoints && ch.StartsAtEndpoint)
                {
                    var s = ch.Sites[0].Site;
                    if (CatchmentDensity(s.X, s.Y, radiusBlocks) >= minBuiltDens && !TooClose(s.X, s.Y, 800))
                        AddExit(s);
                }
                if (placeAtEndpoints && ch.EndsAtEndpoint)
                {
                    var s = ch.Sites[^1].Site;
                    if (CatchmentDensity(s.X, s.Y, radiusBlocks) >= minBuiltDens && !TooClose(s.X, s.Y, 800))
                        AddExit(s);
                }
                if (placeAtJunctions && ch.StartsAtJunction)
                {
                    var s = ch.Sites[0].Site;
                    if (CatchmentDensity(s.X, s.Y, radiusBlocks) >= minBuiltDens && !TooClose(s.X, s.Y, 800))
                        AddExit(s);
                }
                if (placeAtJunctions && ch.EndsAtJunction)
                {
                    var s = ch.Sites[^1].Site;
                    if (CatchmentDensity(s.X, s.Y, radiusBlocks) >= minBuiltDens && !TooClose(s.X, s.Y, 800))
                        AddExit(s);
                }
            }

            // Second pass: walk each chain with density-scaled spacing (and optional arterial preference)
            foreach (var ch in chains)
            {
                if (ch.Sites.Count == 0) continue;
                // Find already-placed anchors on this chain (or start before chain start)
                double lastKm = -999;
                for (int i = 0; i < ch.Sites.Count; i++)
                {
                    var cand = ch.Sites[i];
                    if (TooClose(cand.Site.X, cand.Site.Y, 800))
                    {
                        // Check if this exact site (or very nearby) is already an exit on this chain
                        if (TooClose(cand.Site.X, cand.Site.Y, 150)) lastKm = cand.Km;
                        continue;
                    }
                    double dens = CatchmentDensity(cand.Site.X, cand.Site.Y, radiusBlocks);
                    if (dens < minBuiltDens) continue;
                    double target = TargetSpacingKm(dens);
                    if (cand.IsArterial) target *= (1.0 - arterialBonus);

                    double sinceLast = lastKm < -100 ? (cand.Km + 0.5 * target) : (cand.Km - lastKm);
                    // Also check remaining distance to next existing anchor on this chain
                    double distToEnd = ch.TotalKm - cand.Km;
                    bool endHasAnchor = (ch.EndsAtEndpoint && placeAtEndpoints) || (ch.EndsAtJunction && placeAtJunctions);
                    if (endHasAnchor && distToEnd < 0.45 * target) continue;

                    if (sinceLast >= target)
                    {
                        // Look ahead slightly to snap to an arterial crossing if one is very close
                        int pick = i;
                        if (arterialBonus > 0 && !cand.IsArterial)
                        {
                            for (int j = i + 1; j < ch.Sites.Count && ch.Sites[j].Km - cand.Km <= 0.35 * target; j++)
                            {
                                if (ch.Sites[j].IsArterial && !TooClose(ch.Sites[j].Site.X, ch.Sites[j].Site.Y, 800))
                                {
                                    pick = j;
                                    break;
                                }
                            }
                        }
                        AddExit(ch.Sites[pick].Site);
                        lastKm = ch.Sites[pick].Km;
                        i = pick;
                    }
                }
            }

            return chosen;
        }

        (double R2AMed, double R2AP90, double A2RMed, double Rec1k, double Rec15k) EvalGeo(List<HighwayExit> autoExits)
        {
            double NearestKm(HighwayExit a, IReadOnlyList<HighwayExit> list)
            {
                double best = double.PositiveInfinity;
                foreach (var b in list)
                {
                    double dx = a.X - b.X, dy = a.Y - b.Y;
                    double d = dx * dx + dy * dy;
                    if (d < best) best = d;
                }
                return Math.Sqrt(best) * CellM / 1000.0;
            }
            var r2a = e5Exits.Select(r => NearestKm(r, autoExits)).OrderBy(v => v).ToArray();
            var a2r = autoExits.Select(a => NearestKm(a, e5Exits)).OrderBy(v => v).ToArray();
            return (Pct(r2a, 0.5), Pct(r2a, 0.9), Pct(a2r, 0.5),
                100.0 * r2a.Count(d => d <= 1.0) / r2a.Length,
                100.0 * r2a.Count(d => d <= 1.5) / r2a.Length);
        }

        List<HighwayExit> ScaleRampCapacity(List<HighwayExit> exits, double radiusBlocks)
        {
            var result = new List<HighwayExit>(exits.Count);
            foreach (var e in exits)
            {
                double d = CatchmentDensity(e.X, e.Y, radiusBlocks);
                int cap = d >= 5500 ? 3600 : d >= 1200 ? 1800 : 900;
                result.Add(e with { Ramps = new RampPair(cap, cap) });
            }
            return result;
        }

        var candidates = new (string Name, List<HighwayExit> Exits)[]
        {
            // Calibrated to LA's empirical spacing curve (R = 2 blocks = 1.54 km):
            // 1.4 km urban/core floor -> ~1.6 km suburb -> ~2.0 km outer -> ~2.6 km exurb -> ~6.5 km rural
            ("E1: Empirical curve (1.05-6.5km, ref=700, 1800)", GenerateExits(2.0, 1.05, 6.5, 700, 0.90, true, false, 0.0, 20)),
            ("E2: Empirical + dens cap (900/1800/3600)", ScaleRampCapacity(GenerateExits(2.0, 1.05, 6.5, 700, 0.90, true, false, 0.0, 20), 2.0)),
            ("E3: Floor 1.25-6.5km (ref=500) + dens cap", ScaleRampCapacity(GenerateExits(2.0, 1.25, 6.5, 500, 0.95, true, false, 0.0, 20), 2.0)),
            ("E4: Floor 1.40-6.5km (ref=450) + dens cap", ScaleRampCapacity(GenerateExits(2.0, 1.40, 6.5, 450, 1.00, true, false, 0.0, 20), 2.0)),
            ("E5: Floor 1.40-6.5km (ref=450) + art + cap", ScaleRampCapacity(GenerateExits(2.0, 1.40, 6.5, 450, 1.00, true, false, 0.20, 20), 2.0)),
            ("E6: Clean 1.80-6.5km (ref=450) + dens cap", ScaleRampCapacity(GenerateExits(2.0, 1.80, 6.5, 450, 1.00, true, false, 0.15, 20), 2.0)),
        };

        foreach (var (name, exits) in candidates)
        {
            var g = EvalGeo(exits);
            Console.WriteLine($"{name,-48} {exits.Count,5} {g.R2AMed,7:F2}k {g.R2AP90,7:F2}k {g.A2RMed,7:F2}k {g.Rec1k,6:F1}% {g.Rec15k,7:F1}%");
        }

        // Candidate layouts are geographic comparisons only. Simulation always
        // compiles the production E5 layout directly from the map.
        NativeLosAngeles.Score(city, 400);
        NativeLosAngeles.Score(city, 1199);
    }

    private sealed record ChainSite(HighwayExit Site, double Km, bool IsArterial);
    private sealed record HighwayChain(List<ChainSite> Sites, double TotalKm, bool StartsAtEndpoint, bool EndsAtEndpoint, bool StartsAtJunction, bool EndsAtJunction);

    private static List<HighwayChain> BuildHighwayChains(
        InfrastructureLink[] hwLinks,
        HighwayExit[] allCrossings,
        HashSet<(int X, int Y)> junctions,
        HashSet<(int X, int Y)> endpoints,
        Func<HighwayExit, bool> isArterial)
    {
        // Group links into degree-2 chains between junctions/endpoints
        var adj = new Dictionary<(int X, int Y), List<int>>();
        for (int i = 0; i < hwLinks.Length; i++)
        {
            var l = hwLinks[i];
            if (!adj.TryGetValue((l.X0, l.Y0), out var a0)) adj[(l.X0, l.Y0)] = a0 = [];
            a0.Add(i);
            if (!adj.TryGetValue((l.X1, l.Y1), out var a1)) adj[(l.X1, l.Y1)] = a1 = [];
            a1.Add(i);
        }

        // Map crossings onto their owning highway segment(s)
        var segCross = new List<(HighwayExit Site, double T)>[hwLinks.Length];
        for (int i = 0; i < hwLinks.Length; i++) segCross[i] = [];
        foreach (var c in allCrossings)
        {
            for (int i = 0; i < hwLinks.Length; i++)
            {
                var l = hwLinks[i];
                double dx = l.X1 - l.X0, dy = l.Y1 - l.Y0;
                double len2 = dx * dx + dy * dy;
                if (len2 < 1e-6) continue;
                double t = ((c.X - l.X0) * dx + (c.Y - l.Y0) * dy) / len2;
                if (t < -1e-4 || t > 1 + 1e-4) continue;
                double px = l.X0 + t * dx - c.X, py = l.Y0 + t * dy - c.Y;
                if (px * px + py * py > 1.0) continue;
                // Check direction matches
                double cross = Math.Abs(dx * c.Dy - dy * c.Dx);
                if (cross > 1e-3 * Math.Sqrt(len2)) continue;
                segCross[i].Add((c, Math.Clamp(t, 0, 1)));
            }
        }

        var visited = new bool[hwLinks.Length];
        var chains = new List<HighwayChain>();

        void TraceChain((int X, int Y) startNode, int firstEdge)
        {
            var sites = new List<ChainSite>();
            var cur = startNode;
            int edgeIdx = firstEdge;
            double km = 0;
            bool startEp = endpoints.Contains(startNode);
            bool startJn = junctions.Contains(startNode);

            while (edgeIdx >= 0 && !visited[edgeIdx])
            {
                visited[edgeIdx] = true;
                var l = hwLinks[edgeIdx];
                bool forward = l.X0 == cur.X && l.Y0 == cur.Y;
                (int X, int Y) next = forward ? (l.X1, l.Y1) : (l.X0, l.Y0);
                double segKm = Math.Sqrt(Math.Pow(next.X - cur.X, 2) + Math.Pow(next.Y - cur.Y, 2)) * CellM / 1000.0;

                var ordered = segCross[edgeIdx]
                    .Select(s => (s.Site, U: forward ? s.T : 1.0 - s.T))
                    .OrderBy(s => s.U);
                foreach (var (site, u) in ordered)
                {
                    double posKm = km + u * segKm;
                    if (sites.Count > 0 && Math.Abs(posKm - sites[^1].Km) < 1e-3 && sites[^1].Site.Site == site.Site)
                        continue;
                    sites.Add(new(site, posKm, isArterial(site)));
                }
                km += segKm;
                cur = next;
                if (endpoints.Contains(cur) || junctions.Contains(cur)) break;
                var nextEdges = adj[cur].Where(e => !visited[e]).ToArray();
                edgeIdx = nextEdges.Length == 1 ? nextEdges[0] : -1;
            }

            chains.Add(new(sites, km, startEp, endpoints.Contains(cur), startJn, junctions.Contains(cur)));
        }

        foreach (var node in adj.Keys.Where(n => endpoints.Contains(n) || junctions.Contains(n)))
            foreach (int e in adj[node])
                if (!visited[e]) TraceChain(node, e);
        for (int i = 0; i < hwLinks.Length; i++)
            if (!visited[i]) TraceChain((hwLinks[i].X0, hwLinks[i].Y0), i);

        return chains;
    }
}
