using System.Diagnostics;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

internal static class NuisanceStudy
{
    private const int Side = 256;
    private const double BlockKm = 0.768;
    private const double BlockAreaKm2 = BlockKm * BlockKm;

    internal sealed record NuisanceSpec(
        string Name,
        double IndMaxPenalty,
        double IndScaleJobsPerKm2,
        double IndPlumeWeight,      // fraction of industrial signal from wide plume (sigma=2.8 blk) vs local (sigma=1.2 blk)
        double HwyMaxPenalty,
        double HwyScalePcePerHr,
        double HwySigmaBlocks,
        double ParkMaxBonus = 0.0);

    public static void Run(bool shareOnly = false, bool windOnly = false, bool hillsOnly = false)
    {
        var sw = Stopwatch.StartNew();
        Console.WriteLine("===================================================================================");
        Console.WriteLine(hillsOnly
            ? "  HILLS / TOPOGRAPHIC PROMINENCE AMENITY TEST ON LA 2019 (ON TOP OF FULL NUISANCE MODEL)"
            : windOnly
                ? "  NUISANCE WIND TEST: ISOTROPIC vs. TRUE PREVAILING WIND vs. REVERSE PLACEBO (LA & LONDON)"
                : shareOnly
                    ? "  NUISANCE STUDY FOLLOW-UP: INDUSTRIAL-DOMINANCE WEIGHTING ACROSS ALL 4 CITIES"
                    : "  NUISANCE & DESIRABILITY STUDY: 4-CITY 2019 EMPIRICAL + 1860->2020 CONTROLLED TEST");
        Console.WriteLine("===================================================================================\n");

        var laCity = ProjectStore.ParseCity(File.ReadAllText("data/city.json"), []);
        if (hillsOnly)
        {
            RunLaHillsTest(laCity);
            Console.WriteLine($"\nElapsed: {sw.Elapsed.TotalSeconds:F1}s");
            return;
        }
        if (windOnly)
        {
            Console.WriteLine("Solving LA (400z) and London (450z) baselines...");
            var la = SolveLaSnapshot(laCity, 400, "LA (400z · 2019)");
            var london = NycBench.LoadSingleExternalCityForNuisance("london");
            RunWindTest(laCity, la, london);
            Console.WriteLine($"\nElapsed: {sw.Elapsed.TotalSeconds:F1}s");
            return;
        }

        Console.WriteLine(shareOnly ? "Solving LA 2019 baseline (400z)..." : "Solving LA 2019 baseline (400z & 1,199z)...");
        var laMain = SolveLaSnapshot(laCity, shareOnly ? 400 : 1200, shareOnly ? "LA (400z · 2019)" : "LA (1,199z · 2019)");

        Console.WriteLine("Solving DFW (400z), London (450z), NYC (450z) baselines...");
        var ext = NycBench.LoadExternalCitiesForNuisance();

        var cities = new[] { laMain, ext[0], ext[1], ext[2] };

        if (shareOnly)
        {
            RunShareWeightedComparison(cities);
            Console.WriteLine($"\nElapsed: {sw.Elapsed.TotalSeconds:F1}s");
            return;
        }

        // Print signal distributions across all 4 cities so scales are grounded in data
        Console.WriteLine("\n--- Raw Signal Distributions Across Built Blocks (p50 / p90 / p95 / p99 / max) ---");
        foreach (var c in cities)
        {
            var (indLocal, indPlume, hwyField) = ComputeRawFields(c.Graph, c.EdgeFlow, hwySigma: 0.65);
            var indSamples = new List<double>();
            var hwySamples = new List<double>();
            foreach (var b in c.Graph.Blocks)
            {
                int idx = b.By * Side + b.Bx;
                if (b.Homes > 10)
                {
                    indSamples.Add(0.65 * indLocal[idx] + 0.35 * indPlume[idx]);
                    hwySamples.Add(hwyField[idx]);
                }
            }
            indSamples.Sort();
            hwySamples.Sort();
            static double Q(List<double> a, double q) => a.Count == 0 ? 0 : a[Math.Clamp((int)(q * (a.Count - 1)), 0, a.Count - 1)];
            Console.WriteLine($"  {c.Title,-22} Ind(j/km2): {Q(indSamples, 0.50),5:F0} / {Q(indSamples, 0.90),5:F0} / {Q(indSamples, 0.95),5:F0} / {Q(indSamples, 0.99),5:F0} / {Q(indSamples, 1.0),6:F0}" +
                              $"  |  Hwy(PCE/h): {Q(hwySamples, 0.50),5:F0} / {Q(hwySamples, 0.90),5:F0} / {Q(hwySamples, 0.95),5:F0} / {Q(hwySamples, 0.99),5:F0} / {Q(hwySamples, 1.0),6:F0}");
        }

        // Candidate specs to compare side-by-side
        var specs = new NuisanceSpec[]
        {
            new("Base (current)",      0.00, 2500, 0.35, 0.00, 12000, 0.65),
            new("Ind-14 (2-scale)",    0.14, 2200, 0.35, 0.00, 12000, 0.65),
            new("Ind-20 (2-scale)",    0.20, 2200, 0.35, 0.00, 12000, 0.65),
            new("Ind-26 (2-scale)",    0.26, 2200, 0.35, 0.00, 12000, 0.65),
            new("Ind-20 (local only)", 0.20, 2200, 0.00, 0.00, 12000, 0.65),
            new("Hwy-08 (s=0.65)",     0.00, 2200, 0.35, 0.08, 12000, 0.65),
            new("Hwy-12 (s=0.65)",     0.00, 2200, 0.35, 0.12, 12000, 0.65),
            new("Hwy-16 (s=0.65)",     0.00, 2200, 0.35, 0.16, 12000, 0.65),
            new("Hwy-12 (s=1.00)",     0.00, 2200, 0.35, 0.12, 12000, 1.00),
            new("Combo-Light (14/08)", 0.14, 2200, 0.35, 0.08, 12000, 0.65),
            new("Combo-Mod   (20/10)", 0.20, 2200, 0.35, 0.10, 12000, 0.65),
            new("Combo-Mod2  (20/12)", 0.20, 2200, 0.35, 0.12, 12000, 0.65),
            new("Combo-Strong(26/14)", 0.26, 2200, 0.35, 0.14, 12000, 0.65),
        };

        Console.WriteLine("\n--- Part 1: 4-City 2019 Rent & Home-Value Validation (PUMA/Council Log-r & Local Rent Discounts) ---");
        foreach (var c in cities)
        {
            Console.WriteLine($"\n[{c.Title}]");
            Console.WriteLine($"  {"Spec",-22} {"Rent r",7} {"dRent",7} {"Val r",7} {"dVal",7} | {"Hi-Ind dR%",10} {"Hi-Hwy dR%",10} {"MaxPen%",8}");
            double baseRentR = 0, baseValR = 0;
            double[] baseRents = null!;
            var (indLoc0, indPlume0, hwy065) = ComputeRawFields(c.Graph, c.EdgeFlow, 0.65);
            var (_, _, hwy100) = ComputeRawFields(c.Graph, c.EdgeFlow, 1.00);

            foreach (var spSpec in specs)
            {
                var hwyF = spSpec.HwySigmaBlocks > 0.8 ? hwy100 : hwy065;
                var (eq, indPenZ, hwyPenZ, indSigZ, hwySigZ) = EvaluateSpec(c, spSpec, indLoc0, indPlume0, hwyF);
                var (rentR, valR) = PumaCorrs(c, eq.Rent);
                if (baseRents == null)
                {
                    baseRentR = rentR;
                    baseValR = valR;
                    baseRents = eq.Rent;
                }
                double hiIndDr = MeanPctDiff(baseRents, eq.Rent, c.Homes, i => indSigZ[i] >= 1200.0);
                double hiHwyDr = MeanPctDiff(baseRents, eq.Rent, c.Homes, i => hwySigZ[i] >= 5000.0);
                double maxPen = Enumerable.Range(0, c.Zones.Length)
                    .Where(i => c.Homes[i] > 50)
                    .Select(i => 100.0 * (1.0 - (1.0 - indPenZ[i]) * (1.0 - hwyPenZ[i])))
                    .DefaultIfEmpty(0).Max();

                Console.WriteLine($"  {spSpec.Name,-22} {rentR,7:F4} {rentR - baseRentR,+7:F4} {valR,7:F4} {valR - baseValR,+7:F4} | {hiIndDr,+9:F1}% {hiHwyDr,+9:F1}% {maxPen,7:F1}%");
            }
        }

        // Also check Open-Space / Natural Greenery halo on LA where we have terrain altitudes!
        Console.WriteLine("\n--- Part 1b: LA 2019 Natural Greenery / Park Halo Check ---");
        TestLaOpenSpaceBonus(laCity, laMain);

        // Part 2: Controlled 1860->2020 Experiment on LA (350z)
        Console.WriteLine("\n--- Part 2: Controlled 1860->2020 Growth Experiment (LA 350z) ---");
        RunControlledGrowthExperiment(laCity);

        Console.WriteLine($"\nTotal NuisanceStudy elapsed: {sw.Elapsed.TotalSeconds:F1}s");
    }

    private static NycBench.NuisanceCitySnapshot SolveLaSnapshot(CityDocument city, int targetZones, string title)
    {
        var res = CitySimulation.Solve(city, new CitySimOptions(targetZones));
        int z = res.Zones.Length;
        var homes = res.Zones.Select(zn => zn.MemberBlocks.Sum(b => res.Graph.Blocks[b].Homes)).ToArray();
        var jobs = res.Zones.Select(zn => zn.Jobs).ToArray();
        var coastAmenity = HousingMarket.ComputeCoastDistanceKm(res.Zones, city)
            .Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();

        // Map quadtree zones to LA's 115 PUMAs via block_zones.csv + zone_pumas.csv
        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");
        var blockToPuma = new Dictionary<(int Bx, int By), string>();
        foreach (var line in File.ReadLines("tools/network-bench/out/block_zones.csv").Skip(1))
        {
            var p = line.Split(',');
            if (p.Length < 3) continue;
            int bx = int.Parse(p[0]), by = int.Parse(p[1]), oz = int.Parse(p[2]);
            if (oldZ2P.TryGetValue(oz, out string? puma))
                blockToPuma[(bx, by)] = puma;
        }
        var z2p = new Dictionary<int, string>();
        for (int i = 0; i < z; i++)
        {
            var cb = res.Graph.Blocks[res.Zones[i].CentroidBlock];
            if (blockToPuma.TryGetValue((cb.Bx, cb.By), out string? puma))
                z2p[i] = puma;
        }
        var simpleTruth = pumaTruth.ToDictionary(kv => kv.Key, kv => (kv.Value.MedRentPerRoom, kv.Value.MedValPerRoom));
        return new NycBench.NuisanceCitySnapshot(
            title, res.Graph, res.Zones, homes, jobs, coastAmenity,
            res.Shopping.ShopAccess, res.MultiMode.CompositeImpedance, res.Assignment.EdgeFlow,
            z2p, simpleTruth);
    }

    private static void RunLaHillsTest(CityDocument laCity)
    {
        Console.WriteLine("Solving LA 2019 (400z) with full live NuisanceModel (Coast + OpenSpace + Wind Ind/Hwy)...");
        var res = CitySimulation.Solve(laCity, new CitySimOptions(400));
        int z = res.Zones.Length;
        var homes = res.Zones.Select(zn => zn.MemberBlocks.Sum(b => res.Graph.Blocks[b].Homes)).ToArray();
        var jobs = res.Zones.Select(zn => zn.Jobs).ToArray();

        // Map to LA's 115 PUMAs
        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");
        var blockToPuma = new Dictionary<(int Bx, int By), string>();
        foreach (var line in File.ReadLines("tools/network-bench/out/block_zones.csv").Skip(1))
        {
            var p = line.Split(',');
            if (p.Length < 3) continue;
            if (oldZ2P.TryGetValue(int.Parse(p[2]), out string? puma))
                blockToPuma[(int.Parse(p[0]), int.Parse(p[1]))] = puma;
        }
        var z2p = new Dictionary<int, string>();
        for (int i = 0; i < z; i++)
        {
            var cb = res.Graph.Blocks[res.Zones[i].CentroidBlock];
            if (blockToPuma.TryGetValue((cb.Bx, cb.By), out string? puma)) z2p[i] = puma;
        }
        var simpleTruth = pumaTruth.ToDictionary(kv => kv.Key, kv => (kv.Value.MedRentPerRoom, kv.Value.MedValPerRoom));
        var snap = new NycBench.NuisanceCitySnapshot(
            "LA (400z · 2019)", res.Graph, res.Zones, homes, jobs,
            res.Nuisance.ZoneDesirability, res.Shopping.ShopAccess,
            res.MultiMode.CompositeImpedance, res.Assignment.EdgeFlow, z2p, simpleTruth);

        // Build 256x256 elevation, local slope (max neighbor delta), and local prominence (h - Gaussian(h, sigma=4 blk ~3km))
        var elev = new double[Side * Side];
        var alt = laCity.HalfBlockAltitudes!;
        for (int by = 0; by < Side; by++)
        for (int bx = 0; bx < Side; bx++)
        {
            int sx = Math.Clamp(bx * 2 + 1, 0, alt.Columns - 1);
            int sy = Math.Clamp(by * 2 + 1, 0, alt.Rows - 1);
            elev[by * Side + bx] = Math.Max(0.0, alt.Meters[sy * alt.Columns + sx]);
        }
        var smoothElev3 = GaussianBlur(elev, 3.5, 10);
        var smoothElev6 = GaussianBlur(elev, 6.0, 16);
        var slope = new double[Side * Side];
        var prom3 = new double[Side * Side];
        var prom6 = new double[Side * Side];
        for (int by = 0; by < Side; by++)
        for (int bx = 0; bx < Side; bx++)
        {
            int idx = by * Side + bx;
            double h = elev[idx];
            prom3[idx] = Math.Max(0.0, h - smoothElev3[idx]);
            prom6[idx] = Math.Max(0.0, h - smoothElev6[idx]);
            double maxDiff = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = bx + dx, ny = by + dy;
                if ((uint)nx >= Side || (uint)ny >= Side) continue;
                double d = Math.Abs(h - elev[ny * Side + nx]) / Math.Sqrt(dx * dx + dy * dy);
                if (d > maxDiff) maxDiff = d;
            }
            slope[idx] = maxDiff; // meters drop per block (768m)
        }

        // Print distributions on built blocks
        var sList = new List<double>(); var p3List = new List<double>(); var eList = new List<double>();
        foreach (var b in res.Graph.Blocks)
        {
            if (b.Homes <= 10) continue;
            int idx = b.By * Side + b.Bx;
            sList.Add(slope[idx]); p3List.Add(prom3[idx]); eList.Add(elev[idx]);
        }
        sList.Sort(); p3List.Sort(); eList.Sort();
        static double Q(List<double> a, double q) => a[Math.Clamp((int)(q * (a.Count - 1)), 0, a.Count - 1)];
        Console.WriteLine($"  Built-block slope (m/blk):   p50={Q(sList, 0.50):F1} p80={Q(sList, 0.80):F1} p90={Q(sList, 0.90):F1} p95={Q(sList, 0.95):F1} max={Q(sList, 1.0):F0}");
        Console.WriteLine($"  Built-block prom3 (m above): p50={Q(p3List, 0.50):F1} p80={Q(p3List, 0.80):F1} p90={Q(p3List, 0.90):F1} p95={Q(p3List, 0.95):F1} max={Q(p3List, 1.0):F0}");
        Console.WriteLine($"  Built-block raw elev (m):    p50={Q(eList, 0.50):F1} p80={Q(eList, 0.80):F1} p90={Q(eList, 0.90):F1} p95={Q(eList, 0.95):F1} max={Q(eList, 1.0):F0}\n");

        var sp = new ShoppingParams();
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        double baseR = 0, baseV = 0;
        double[] baseRents = null!;

        Console.WriteLine($"  {"Variant",-34} {"Rent r",7} {"dRent",7} {"Val r",7} {"dVal",7} | {"Hill dR%",9}");
        void Eval(string label, double[]? field, double scale, double maxBonus)
        {
            var am = new double[z];
            var hillZ = new double[z];
            for (int i = 0; i < z; i++)
            {
                double bonus = 0;
                if (field != null && maxBonus > 0)
                {
                    double wSum = 0, bSum = 0;
                    bool hasH = homes[i] > 1;
                    foreach (int bi in res.Zones[i].MemberBlocks)
                    {
                        var b = res.Graph.Blocks[bi];
                        double w = hasH ? Math.Max(0.1, b.Homes) : 1.0;
                        double v = field[b.By * Side + b.Bx];
                        bSum += w * maxBonus * (1.0 - Math.Exp(-v / scale));
                        wSum += w;
                    }
                    bonus = wSum > 0 ? bSum / wSum : 0;
                }
                hillZ[i] = bonus;
                // Add hill bonus into the positive amenity factor (same slot as coast & greenery)
                double env = res.Nuisance.ZoneDesirability[i];
                double retained = (1.0 - res.Nuisance.ZoneIndPenalty[i]) * (1.0 - res.Nuisance.ZoneHwyPenalty[i]);
                double pos = 1.0 + res.Nuisance.ZoneCoastBonus[i] + res.Nuisance.ZoneGreeneryBonus[i] + bonus;
                am[i] = Math.Clamp(pos * retained, 0.55, 1.70);
            }
            var eq = HousingMarket.SolveWithImpedance(res.Zones, homes, jobs, res.MultiMode.CompositeImpedance,
                ShoppingModel.CombineAmenity(am, res.Shopping.ShopAccess, sp.ShopUtilityWeight), hp);
            var (rr, vr) = PumaCorrs(snap, eq.Rent);
            if (baseRents == null) { baseR = rr; baseV = vr; baseRents = eq.Rent; }
            double hillDr = MeanPctDiff(baseRents, eq.Rent, homes, i => hillZ[i] >= maxBonus * 0.45 && maxBonus > 0);
            Console.WriteLine($"  {label,-34} {rr,7:F4} {rr - baseR,+7:F4} {vr,7:F4} {vr - baseV,+7:F4} | {hillDr,+8:F1}%");
        }

        Eval("0. Live NuisanceModel (no hills)", null, 1, 0);
        Eval("1. Raw altitude +8% (s=250m)", elev, 250, 0.08);
        Eval("2. Local Slope +6% (s=45m/blk)", slope, 45, 0.06);
        Eval("3. Local Slope +10% (s=45m/blk)", slope, 45, 0.10);
        Eval("4. Local Slope +14% (s=45m/blk)", slope, 45, 0.14);
        Eval("5. Prominence(3km) +6% (s=40m)", prom3, 40, 0.06);
        Eval("6. Prominence(3km) +10% (s=40m)", prom3, 40, 0.10);
        Eval("7. Prominence(3km) +14% (s=40m)", prom3, 40, 0.14);
        Eval("8. Prominence(5km) +10% (s=60m)", prom6, 60, 0.10);
        // Combined hilliness (slope + prominence): captures both ridge tops AND hillside slopes!
        var hillView = new double[Side * Side];
        for (int i = 0; i < Side * Side; i++) hillView[i] = 0.6 * slope[i] + 0.4 * prom3[i];
        Eval("9. HillView(slope+prom) +8%", hillView, 40, 0.08);
        Eval("10. HillView(slope+prom) +12%", hillView, 40, 0.12);
    }

    private static void RunWindTest(CityDocument laCity, NycBench.NuisanceCitySnapshot la, NycBench.NuisanceCitySnapshot london)
    {
        // Advected anisotropic plume: noise stays isotropic, air pollution/exhaust drifts downwind along (wx, wy)
        // with tight upwind decay (sigmaUp) and longer downwind tail (sigmaDown), plus crosswind spread (sigmaCross).
        static double[] WindPlume(double[] src, double wx, double wy, double sigmaUp, double sigmaDown, double sigmaCross, int radius, double[]? elevationM = null)
        {
            double len = Math.Sqrt(wx * wx + wy * wy);
            bool hasWind = len > 1e-6;
            if (hasWind) { wx /= len; wy /= len; }
            var dst = new double[Side * Side];

            // Precompute normalized 2D kernel offsets (ox, oy) where source at (x - ox, y - oy) blows to (x, y)
            var offsets = new List<(int Ox, int Oy, double W)>();
            double wTot = 0;
            for (int oy = -radius; oy <= radius; oy++)
            for (int ox = -radius; ox <= radius; ox++)
            {
                double w;
                if (!hasWind)
                {
                    double r2 = ox * ox + oy * oy;
                    if (r2 > radius * radius) continue;
                    w = Math.Exp(-r2 / (2.0 * sigmaUp * sigmaUp));
                }
                else
                {
                    // Projection along wind direction (positive = receiver is downwind of source)
                    double along = ox * wx + oy * wy;
                    double cross = -ox * wy + oy * wx;
                    double sAlong = along >= 0 ? sigmaDown : sigmaUp;
                    double d2 = (along * along) / (2.0 * sAlong * sAlong) + (cross * cross) / (2.0 * sigmaCross * sigmaCross);
                    if (d2 > 6.5) continue;
                    w = Math.Exp(-d2);
                }
                offsets.Add((ox, oy, w));
                wTot += w;
            }
            for (int k = 0; k < offsets.Count; k++) offsets[k] = (offsets[k].Ox, offsets[k].Oy, offsets[k].W / wTot);

            // Scatter from non-zero source cells (very fast!)
            for (int sy = 0; sy < Side; sy++)
            for (int sx = 0; sx < Side; sx++)
            {
                double val = src[sy * Side + sx];
                if (val <= 1e-6) continue;
                foreach (var (ox, oy, w) in offsets)
                {
                    int tx = sx + ox, ty = sy + oy;
                    if ((uint)tx >= Side || (uint)ty >= Side) continue;
                    // Optional mountain barrier attenuation: if terrain between source and target rises > 450m, damp plume crossing ridge
                    double mult = 1.0;
                    if (elevationM != null && ox * ox + oy * oy > 2)
                    {
                        int mx = sx + ox / 2, my = sy + oy / 2;
                        double midH = elevationM[my * Side + mx];
                        if (midH > 450.0) mult = 0.35;
                    }
                    dst[ty * Side + tx] += val * w * mult;
                }
            }
            return dst;
        }

        double[] BuildElevGrid(CityDocument city)
        {
            var elev = new double[Side * Side];
            var alt = city.HalfBlockAltitudes;
            if (alt == null) return elev;
            for (int by = 0; by < Side; by++)
            for (int bx = 0; bx < Side; bx++)
            {
                int sx = Math.Clamp(bx * 2 + 1, 0, alt.Columns - 1);
                int sy = Math.Clamp(by * 2 + 1, 0, alt.Rows - 1);
                elev[by * Side + bx] = alt.Meters[sy * alt.Columns + sx];
            }
            return elev;
        }

        void TestCity(NycBench.NuisanceCitySnapshot c, string windDesc, double wx, double wy, double[]? elev = null)
        {
            Console.WriteLine($"\n[{c.Title} — Real prevailing wind: {windDesc} ({wx:+0.00;-0.00}, {wy:+0.00;-0.00})]");
            Console.WriteLine($"  {"Variant",-32} {"Rent r",7} {"dBase",7} {"dIso",7} {"Val r",7} {"dBaseV",7} {"dIsoV",7}");

            // Build industrial-dominance raw source & raw highway traffic load
            var indRaw = new double[Side * Side];
            foreach (var b in c.Graph.Blocks)
            {
                if ((uint)b.Bx >= Side || (uint)b.By >= Side) continue;
                double dom = Math.Clamp((b.Industrial / Math.Max(1.0, b.Jobs)) / 0.40, 0.0, 1.0);
                dom *= dom;
                indRaw[b.By * Side + b.Bx] += (b.Industrial * dom) / BlockAreaKm2;
            }
            var hwyRaw = new double[Side * Side];
            for (int e = 0; e < c.Graph.EdgeCount; e++)
            {
                if (c.Graph.Layer[e] != EdgeLayer.Highway) continue;
                double flow = c.EdgeFlow[e];
                if (flow <= 0 || !double.IsFinite(flow)) continue;
                int u = c.Graph.From[e], v = c.Graph.To[e];
                double x0 = c.Graph.NodeX[u] / 256.0, y0 = c.Graph.NodeY[u] / 256.0;
                double x1 = c.Graph.NodeX[v] / 256.0, y1 = c.Graph.NodeY[v] / 256.0;
                double lenM = c.Graph.LengthMeters[e];
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) * 4.0));
                double wStep = flow * (lenM / steps) / 768.0;
                for (int s = 0; s < steps; s++)
                {
                    double t = (s + 0.5) / steps;
                    int bx = Math.Clamp((int)Math.Floor(x0 + t * (x1 - x0)), 0, Side - 1);
                    int by = Math.Clamp((int)Math.Floor(y0 + t * (y1 - y0)), 0, Side - 1);
                    hwyRaw[by * Side + bx] += wStep;
                }
            }

            // Isotropic noise layers (unchanged by wind)
            var indNoise = GaussianBlur(indRaw, 1.2, 4);
            var hwyNoise = GaussianBlur(hwyRaw, 0.65, 2);

            var sp = new ShoppingParams();
            var hp = new HousingParams(TasteDispersionEps: 6.0);
            var baseEq = HousingMarket.SolveWithImpedance(c.Zones, c.Homes, c.Jobs, c.CompositeImpedance,
                ShoppingModel.CombineAmenity(c.BaseGeoAmenity, c.ShopAccess, sp.ShopUtilityWeight), hp);
            var (baseR, baseV) = PumaCorrs(c, baseEq.Rent);
            Console.WriteLine($"  {"0. No nuisance (baseline)",-32} {baseR,7:F4} {0.0,+7:F4} {"   ---",7} {baseV,7:F4} {0.0,+7:F4} {"   ---",7}");

            double isoR = 0, isoV = 0;
            void EvalWind(string label, double indPlumeWeight, double[] indPlume, double hwyExhaustWeight, double[] hwyExhaust, bool isIso = false)
            {
                var baseAm = new double[c.Zones.Length];
                for (int i = 0; i < c.Zones.Length; i++)
                {
                    double wSum = 0, iPen = 0, hPen = 0;
                    bool hasH = c.Homes[i] > 1.0;
                    foreach (int bi in c.Zones[i].MemberBlocks)
                    {
                        var b = c.Graph.Blocks[bi];
                        int idx = b.By * Side + b.Bx;
                        double w = hasH ? Math.Max(0.1, b.Homes) : 1.0;
                        double sigInd = (1.0 - indPlumeWeight) * indNoise[idx] + indPlumeWeight * indPlume[idx];
                        double sigHwy = (1.0 - hwyExhaustWeight) * hwyNoise[idx] + hwyExhaustWeight * hwyExhaust[idx];
                        iPen += w * 0.16 * (1.0 - Math.Exp(-sigInd / 1600.0));
                        hPen += w * 0.07 * (1.0 - Math.Exp(-sigHwy / 12000.0));
                        wSum += w;
                    }
                    double ip = wSum > 0 ? iPen / wSum : 0;
                    double hpv = wSum > 0 ? hPen / wSum : 0;
                    baseAm[i] = Math.Clamp(c.BaseGeoAmenity[i] * (1.0 - ip) * (1.0 - hpv), 0.55, 1.50);
                }
                var eq = HousingMarket.SolveWithImpedance(c.Zones, c.Homes, c.Jobs, c.CompositeImpedance,
                    ShoppingModel.CombineAmenity(baseAm, c.ShopAccess, sp.ShopUtilityWeight), hp);
                var (rr, vr) = PumaCorrs(c, eq.Rent);
                if (isIso) { isoR = rr; isoV = vr; }
                Console.WriteLine($"  {label,-32} {rr,7:F4} {rr - baseR,+7:F4} {rr - isoR,+7:F4} {vr,7:F4} {vr - baseV,+7:F4} {vr - isoV,+7:F4}");
            }

            // 1. Isotropic (plume sigma=2.8, hwy exhaust=0.65)
            EvalWind("1. Isotropic (no wind)", 0.50, GaussianBlur(indRaw, 2.8, 8), 0.55, hwyNoise, isIso: true);

            // 2. True prevailing wind — Moderate plume (downwind 4.5 blk, upwind 1.0 blk; hwy exhaust 1.5 blk downwind)
            EvalWind("2. TRUE wind (Mod: 4.5 / 1.5b)", 0.50,
                WindPlume(indRaw, wx, wy, sigmaUp: 1.0, sigmaDown: 4.5, sigmaCross: 2.0, radius: 11),
                0.55, WindPlume(hwyRaw, wx, wy, sigmaUp: 0.5, sigmaDown: 1.5, sigmaCross: 0.8, radius: 4));

            // 3. True prevailing wind — Longer smog plume (downwind 7.0 blk, hwy exhaust 2.2 blk)
            EvalWind("3. TRUE wind (Long: 7.0 / 2.2b)", 0.50,
                WindPlume(indRaw, wx, wy, sigmaUp: 0.9, sigmaDown: 7.0, sigmaCross: 2.5, radius: 15),
                0.55, WindPlume(hwyRaw, wx, wy, sigmaUp: 0.5, sigmaDown: 2.2, sigmaCross: 1.0, radius: 6));

            if (elev != null)
            {
                EvalWind("3b. TRUE wind + Mtn barrier", 0.50,
                    WindPlume(indRaw, wx, wy, sigmaUp: 0.9, sigmaDown: 7.0, sigmaCross: 2.5, radius: 15, elev),
                    0.55, WindPlume(hwyRaw, wx, wy, sigmaUp: 0.5, sigmaDown: 2.2, sigmaCross: 1.0, radius: 6, elev));
            }

            // 4. Placebo: REVERSE wind (180 deg opposite!)
            EvalWind("4. PLACEBO: REVERSE wind (180)", 0.50,
                WindPlume(indRaw, -wx, -wy, sigmaUp: 1.0, sigmaDown: 4.5, sigmaCross: 2.0, radius: 11),
                0.55, WindPlume(hwyRaw, -wx, -wy, sigmaUp: 0.5, sigmaDown: 1.5, sigmaCross: 0.8, radius: 4));

            // 5. Placebo: REVERSE wind (Long)
            EvalWind("5. PLACEBO: REVERSE Long (180)", 0.50,
                WindPlume(indRaw, -wx, -wy, sigmaUp: 0.9, sigmaDown: 7.0, sigmaCross: 2.5, radius: 15),
                0.55, WindPlume(hwyRaw, -wx, -wy, sigmaUp: 0.5, sigmaDown: 2.2, sigmaCross: 1.0, radius: 6));

            // 6. Placebo: Cross-wind (90 deg)
            EvalWind("6. PLACEBO: Cross-wind (90)", 0.50,
                WindPlume(indRaw, -wy, wx, sigmaUp: 1.0, sigmaDown: 4.5, sigmaCross: 2.0, radius: 11),
                0.55, WindPlume(hwyRaw, -wy, wx, sigmaUp: 0.5, sigmaDown: 1.5, sigmaCross: 0.8, radius: 4));
        }

        // LA: map rotated 49 deg CW -> WSW->ENE sea breeze is (+0.895, +0.446) in grid (bx, by)
        TestCity(la, "WSW -> ENE sea breeze", 0.895, 0.446, BuildElevGrid(laCity));
        // London: north-up -> SW->NE prevailing westerlies is (+0.707, -0.707) in grid (bx, by)
        TestCity(london, "SW -> NE prevailing westerlies", 0.707, -0.707, null);
    }

    private static void RunShareWeightedComparison(NycBench.NuisanceCitySnapshot[] cities)
    {
        var variants = new (string Name, double ShareRef, double IndMax, double IndScale, double HwyMax)[]
        {
            ("Base (current)",           0.00, 0.00, 2200, 0.00),
            ("Raw Ind-14 + Hwy-08",      0.00, 0.14, 2200, 0.08),
            ("Share(0.35) Ind-14",       0.35, 0.14, 1800, 0.00),
            ("Share(0.35) Ind-18",       0.35, 0.18, 1800, 0.00),
            ("Share(0.40) Ind-16",       0.40, 0.16, 1600, 0.00),
            ("Share(0.35) 14 + Hwy-07",  0.35, 0.14, 1800, 0.07),
            ("Share(0.35) 16 + Hwy-08",  0.35, 0.16, 1800, 0.08),
            ("Share(0.40) 16 + Hwy-07",  0.40, 0.16, 1600, 0.07),
            ("Share(0.40) 14 + Hwy-06",  0.40, 0.14, 1600, 0.06),
        };

        foreach (var c in cities)
        {
            Console.WriteLine($"\n[{c.Title}]");
            Console.WriteLine($"  {"Variant",-25} {"Rent r",7} {"dRent",7} {"Val r",7} {"dVal",7} | {"Hi-Ind dR%",10} {"Hi-Hwy dR%",10} {"MaxPen%",8}");
            var (_, _, hwyF) = ComputeRawFields(c.Graph, c.EdgeFlow, 0.65);
            double baseRentR = 0, baseValR = 0;
            double[] baseRents = null!;

            foreach (var v in variants)
            {
                var indRaw = new double[Side * Side];
                foreach (var b in c.Graph.Blocks)
                {
                    if ((uint)b.Bx >= Side || (uint)b.By >= Side) continue;
                    double dom = v.ShareRef > 0
                        ? Math.Clamp((b.Industrial / Math.Max(1.0, b.Jobs)) / v.ShareRef, 0.0, 1.0)
                        : 1.0;
                    // Also require non-trivial industrial share squared so 5% corporate HQ in Midtown is ~2%, 40% factory district is 100%
                    if (v.ShareRef > 0) dom *= dom;
                    indRaw[b.By * Side + b.Bx] += (b.Industrial * dom) / BlockAreaKm2;
                }
                var indLoc = GaussianBlur(indRaw, 1.2, 4);
                var indPlume = GaussianBlur(indRaw, 2.8, 8);
                var spec = new NuisanceSpec(v.Name, v.IndMax, v.IndScale, 0.35, v.HwyMax, 12000, 0.65);
                var (eq, indPenZ, hwyPenZ, indSigZ, hwySigZ) = EvaluateSpec(c, spec, indLoc, indPlume, hwyF);
                var (rentR, valR) = PumaCorrs(c, eq.Rent);
                if (baseRents == null) { baseRentR = rentR; baseValR = valR; baseRents = eq.Rent; }
                double hiIndDr = MeanPctDiff(baseRents, eq.Rent, c.Homes, i => indSigZ[i] >= 800.0);
                double hiHwyDr = MeanPctDiff(baseRents, eq.Rent, c.Homes, i => hwySigZ[i] >= 5000.0);
                double maxPen = Enumerable.Range(0, c.Zones.Length)
                    .Where(i => c.Homes[i] > 50)
                    .Select(i => 100.0 * (1.0 - (1.0 - indPenZ[i]) * (1.0 - hwyPenZ[i])))
                    .DefaultIfEmpty(0).Max();
                Console.WriteLine($"  {v.Name,-25} {rentR,7:F4} {rentR - baseRentR,+7:F4} {valR,7:F4} {valR - baseValR,+7:F4} | {hiIndDr,+9:F1}% {hiHwyDr,+9:F1}% {maxPen,7:F1}%");
            }
        }
    }

    private static (double[] IndLocal, double[] IndPlume, double[] HwyLoad) ComputeRawFields(
        UnifiedGraph g, double[] edgeFlow, double hwySigma)
    {
        var indRaw = new double[Side * Side];
        foreach (var b in g.Blocks)
        {
            if ((uint)b.Bx < Side && (uint)b.By < Side)
                indRaw[b.By * Side + b.Bx] += b.Industrial / BlockAreaKm2;
        }

        var indLocal = GaussianBlur(indRaw, sigma: 1.2, radius: 4);
        var indPlume = GaussianBlur(indRaw, sigma: 2.8, radius: 8);

        // Rasterize bidirectional highway traffic (PCE/hr) onto blocks
        var hwyRaw = new double[Side * Side];
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.Highway) continue;
            double flow = edgeFlow[e];
            if (flow <= 0 || !double.IsFinite(flow)) continue;
            int u = g.From[e], v = g.To[e];
            double x0 = g.NodeX[u] / 256.0, y0 = g.NodeY[u] / 256.0;
            double x1 = g.NodeX[v] / 256.0, y1 = g.NodeY[v] / 256.0;
            double lenM = g.LengthMeters[e];
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) * 4.0));
            double weightPerStep = flow * (lenM / steps) / 768.0;
            for (int s = 0; s < steps; s++)
            {
                double t = (s + 0.5) / steps;
                int bx = Math.Clamp((int)Math.Floor(x0 + t * (x1 - x0)), 0, Side - 1);
                int by = Math.Clamp((int)Math.Floor(y0 + t * (y1 - y0)), 0, Side - 1);
                hwyRaw[by * Side + bx] += weightPerStep;
            }
        }
        var hwyBlurred = GaussianBlur(hwyRaw, sigma: hwySigma, radius: hwySigma > 0.8 ? 3 : 2);
        return (indLocal, indPlume, hwyBlurred);
    }

    private static double[] GaussianBlur(double[] src, double sigma, int radius)
    {
        var w = new double[radius + 1];
        for (int k = 0; k <= radius; k++) w[k] = Math.Exp(-(k * k) / (2.0 * sigma * sigma));
        var tmp = new double[Side * Side];
        var dst = new double[Side * Side];
        for (int y = 0; y < Side; y++)
        {
            int row = y * Side;
            for (int x = 0; x < Side; x++)
            {
                double sum = src[row + x] * w[0], wsum = w[0];
                for (int k = 1; k <= radius; k++)
                {
                    if (x - k >= 0) { sum += src[row + x - k] * w[k]; wsum += w[k]; }
                    if (x + k < Side) { sum += src[row + x + k] * w[k]; wsum += w[k]; }
                }
                tmp[row + x] = sum / wsum;
            }
        }
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                double sum = tmp[y * Side + x] * w[0], wsum = w[0];
                for (int k = 1; k <= radius; k++)
                {
                    if (y - k >= 0) { sum += tmp[(y - k) * Side + x] * w[k]; wsum += w[k]; }
                    if (y + k < Side) { sum += tmp[(y + k) * Side + x] * w[k]; wsum += w[k]; }
                }
                dst[y * Side + x] = sum / wsum;
            }
        }
        return dst;
    }

    private static (MarketEquilibrium Eq, double[] IndPenZ, double[] HwyPenZ, double[] IndSigZ, double[] HwySigZ)
        EvaluateSpec(NycBench.NuisanceCitySnapshot c, NuisanceSpec spec, double[] indLocal, double[] indPlume, double[] hwyField)
    {
        int z = c.Zones.Length;
        var indPenZ = new double[z];
        var hwyPenZ = new double[z];
        var indSigZ = new double[z];
        var hwySigZ = new double[z];
        var baseAm = new double[z];

        for (int i = 0; i < z; i++)
        {
            double wSum = 0, iPen = 0, hPen = 0, iSig = 0, hSig = 0;
            bool hasHomes = c.Homes[i] > 1.0;
            foreach (int bi in c.Zones[i].MemberBlocks)
            {
                var b = c.Graph.Blocks[bi];
                int idx = b.By * Side + b.Bx;
                double w = hasHomes ? Math.Max(0.1, b.Homes) : 1.0;
                double sigInd = (1.0 - spec.IndPlumeWeight) * indLocal[idx] + spec.IndPlumeWeight * indPlume[idx];
                double sigHwy = hwyField[idx];
                double pInd = spec.IndMaxPenalty > 0 ? spec.IndMaxPenalty * (1.0 - Math.Exp(-sigInd / spec.IndScaleJobsPerKm2)) : 0.0;
                double pHwy = spec.HwyMaxPenalty > 0 ? spec.HwyMaxPenalty * (1.0 - Math.Exp(-sigHwy / spec.HwyScalePcePerHr)) : 0.0;
                iPen += w * pInd;
                hPen += w * pHwy;
                iSig += w * sigInd;
                hSig += w * sigHwy;
                wSum += w;
            }
            if (wSum > 0)
            {
                indPenZ[i] = iPen / wSum;
                hwyPenZ[i] = hPen / wSum;
                indSigZ[i] = iSig / wSum;
                hwySigZ[i] = hSig / wSum;
            }
            baseAm[i] = Math.Clamp(c.BaseGeoAmenity[i] * (1.0 - indPenZ[i]) * (1.0 - hwyPenZ[i]), 0.55, 1.50);
        }

        var sp = new ShoppingParams();
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        var effAm = ShoppingModel.CombineAmenity(baseAm, c.ShopAccess, sp.ShopUtilityWeight);
        var eq = HousingMarket.SolveWithImpedance(c.Zones, c.Homes, c.Jobs, c.CompositeImpedance, effAm, hp);
        return (eq, indPenZ, hwyPenZ, indSigZ, hwySigZ);
    }

    private static (double RentLogR, double ValLogR) PumaCorrs(NycBench.NuisanceCitySnapshot c, double[] predRent)
    {
        var num = new Dictionary<string, double>();
        var den = new Dictionary<string, double>();
        for (int i = 0; i < c.Zones.Length; i++)
        {
            if (!c.ZonePuma.TryGetValue(i, out string? p) || c.Homes[i] <= 0) continue;
            num[p] = num.GetValueOrDefault(p) + predRent[i] * c.Homes[i];
            den[p] = den.GetValueOrDefault(p) + c.Homes[i];
        }
        var rx = new List<double>();
        var ry = new List<double>();
        var vx = new List<double>();
        var vy = new List<double>();
        foreach (var (p, v) in num)
        {
            if (!c.PumaTruth.TryGetValue(p, out var t)) continue;
            double pr = Math.Log(Math.Max(1.0, v / den[p]));
            if (t.MedRentPerRoom > 0) { rx.Add(pr); ry.Add(Math.Log(t.MedRentPerRoom)); }
            if (t.MedValPerRoom > 0) { vx.Add(pr); vy.Add(Math.Log(t.MedValPerRoom)); }
        }
        static double Corr(List<double> a, List<double> b)
        {
            if (a.Count < 3) return 0;
            double ma = a.Average(), mb = b.Average(), s = 0, da = 0, db = 0;
            for (int i = 0; i < a.Count; i++) { double x = a[i] - ma, y = b[i] - mb; s += x * y; da += x * x; db += y * y; }
            return da > 0 && db > 0 ? s / Math.Sqrt(da * db) : 0;
        }
        return (Corr(rx, ry), Corr(vx, vy));
    }

    private static double MeanPctDiff(double[] baseR, double[] newR, double[] homes, Func<int, bool> pred)
    {
        double num = 0, den = 0;
        for (int i = 0; i < baseR.Length; i++)
        {
            if (!pred(i) || homes[i] <= 0 || baseR[i] <= 0) continue;
            num += homes[i] * (newR[i] / baseR[i] - 1.0) * 100.0;
            den += homes[i];
        }
        return den > 0 ? num / den : 0.0;
    }

    private static void TestLaOpenSpaceBonus(CityDocument city, NycBench.NuisanceCitySnapshot la)
    {
        // Identify unbuilt land blocks (alt > 0.5m) with mild-to-hilly terrain (parks/mountains/open space)
        var built = new bool[Side * Side];
        foreach (var p in city.Placements)
        {
            int bx = p.X / 256, by = p.Y / 256;
            if ((uint)bx < Side && (uint)by < Side) built[by * Side + bx] = true;
        }
        var openSpace = new double[Side * Side];
        var hills = new double[Side * Side];
        var alt = city.HalfBlockAltitudes;
        if (alt != null)
        {
            for (int by = 0; by < Side; by++)
            for (int bx = 0; bx < Side; bx++)
            {
                if (built[by * Side + bx]) continue;
                int sx = Math.Clamp(bx * 2 + 1, 0, alt.Columns - 1);
                int sy = Math.Clamp(by * 2 + 1, 0, alt.Rows - 1);
                float h = alt.Meters[sy * alt.Columns + sx];
                if (h > 0.5f)
                {
                    openSpace[by * Side + bx] = 1.0;
                    if (h >= 120.0f) hills[by * Side + bx] = 1.0;
                }
            }
        }
        var greenHalo = GaussianBlur(openSpace, sigma: 1.5, radius: 4);
        var hillHalo = GaussianBlur(hills, sigma: 1.8, radius: 5);

        var (indLoc, indPlume, hwyF) = ComputeRawFields(la.Graph, la.EdgeFlow, 0.65);
        var modSpec = new NuisanceSpec("Combo-Mod (20/10)", 0.20, 2200, 0.35, 0.10, 12000, 0.65);
        var (_, indPenZ, hwyPenZ, _, _) = EvaluateSpec(la, modSpec, indLoc, indPlume, hwyF);

        var sp = new ShoppingParams();
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        void Eval(string label, double[]? bonusField, double bonusMax)
        {
            var baseAm = new double[la.Zones.Length];
            for (int i = 0; i < la.Zones.Length; i++)
            {
                double bAvg = 0;
                if (bonusField != null && bonusMax > 0)
                {
                    foreach (int bi in la.Zones[i].MemberBlocks)
                    {
                        var b = la.Graph.Blocks[bi];
                        bAvg += bonusField[b.By * Side + b.Bx];
                    }
                    bAvg /= Math.Max(1, la.Zones[i].MemberBlocks.Length);
                }
                baseAm[i] = Math.Clamp(la.BaseGeoAmenity[i] * (1.0 - indPenZ[i]) * (1.0 - hwyPenZ[i]) * (1.0 + bonusMax * bAvg), 0.55, 1.60);
            }
            var eq = HousingMarket.SolveWithImpedance(la.Zones, la.Homes, la.Jobs, la.CompositeImpedance,
                ShoppingModel.CombineAmenity(baseAm, la.ShopAccess, sp.ShopUtilityWeight), hp);
            var (rr, vr) = PumaCorrs(la, eq.Rent);
            Console.WriteLine($"  {label,-30} Log Rent r={rr:F4} | Log Home Value r={vr:F4}");
        }
        Eval("Combo-Mod (20/10) only", null, 0.0);
        Eval("Combo-Mod + OpenSpace +6%", greenHalo, 0.06);
        Eval("Combo-Mod + OpenSpace +10%", greenHalo, 0.10);
        Eval("Combo-Mod + Hills/Mtn +8%", hillHalo, 0.08);
    }

    // Controlled 1860->2020 experiment: isolate the effect of spatial industrial/highway nuisance + zoning separation
    private static void RunControlledGrowthExperiment(CityDocument city)
    {
        var np0 = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g, baseZones, _) = QuadGraphBuilder.Build(city, np0, targetZones: 350, arterialsCsv: null);
        int z = baseZones.Length;
        var basins = Validation.AssignBasins(baseZones);
        var coastKm = HousingMarket.ComputeCoastDistanceKm(baseZones, city);
        int dtlaZone = Enumerable.Range(0, z).MaxBy(i => baseZones[i].Jobs / Math.Max(1.0, baseZones[i].BlockCount));
        double dtlaX = baseZones[dtlaZone].CenterXCells / 256.0, dtlaY = baseZones[dtlaZone].CenterYCells / 256.0;
        double portX = 68.9, portY = 157.2;
        var distDtlaKm = new double[z];
        var distPortKm = new double[z];
        var netHa = new double[z];
        var realInd = new double[z];
        var realHomes = new double[z];
        for (int i = 0; i < z; i++)
        {
            double zx = baseZones[i].CenterXCells / 256.0, zy = baseZones[i].CenterYCells / 256.0;
            distDtlaKm[i] = Math.Sqrt((zx - dtlaX) * (zx - dtlaX) + (zy - dtlaY) * (zy - dtlaY)) * BlockKm;
            distPortKm[i] = Math.Sqrt((zx - portX) * (zx - portX) + (zy - portY) * (zy - portY)) * BlockKm;
            netHa[i] = Math.Max(1, baseZones[i].BlockCount) * BlockAreaKm2 * 100.0 * 0.52;
            foreach (int bi in baseZones[i].MemberBlocks)
            {
                realInd[i] += g.Blocks[bi].Industrial;
                realHomes[i] += g.Blocks[bi].Homes;
            }
        }

        // Precompute zone-to-zone spatial nuisance weights (fast O(Z^2) mirror of block Gaussian blur for 350z growth loop)
        var nearNeighbors = new List<(int J, double W)>[z];
        var indLocK = new List<(int J, double W)>[z];
        var indPlumeK = new List<(int J, double W)>[z];
        for (int i = 0; i < z; i++)
        {
            nearNeighbors[i] = [];
            indLocK[i] = [];
            indPlumeK[i] = [];
            double ix = baseZones[i].CenterXCells / 256.0, iy = baseZones[i].CenterYCells / 256.0;
            double locSum = 0, plSum = 0;
            for (int j = 0; j < z; j++)
            {
                double dx = ix - baseZones[j].CenterXCells / 256.0, dy = iy - baseZones[j].CenterYCells / 256.0;
                double dBlk = Math.Sqrt(dx * dx + dy * dy);
                double dKm = dBlk * BlockKm;
                if (dKm < 6.0) nearNeighbors[i].Add((j, Math.Exp(-dKm / 2.2)));
                if (dBlk < 4.5) { double w = Math.Exp(-(dBlk * dBlk) / (2.0 * 1.2 * 1.2)); indLocK[i].Add((j, w)); locSum += w; }
                if (dBlk < 9.0) { double w = Math.Exp(-(dBlk * dBlk) / (2.0 * 2.8 * 2.8)); indPlumeK[i].Add((j, w)); plSum += w; }
            }
            for (int k = 0; k < indLocK[i].Count; k++) indLocK[i][k] = (indLocK[i][k].J, indLocK[i][k].W / Math.Max(1e-9, locSum));
            for (int k = 0; k < indPlumeK[i].Count; k++) indPlumeK[i][k] = (indPlumeK[i][k].J, indPlumeK[i][k].W / Math.Max(1e-9, plSum));
        }

        var edgeDistDtlaKm = new double[g.EdgeCount];
        var edgeZones = new List<int>[g.EdgeCount];
        var blockZone = new int[Side * Side];
        Array.Fill(blockZone, -1);
        for (int i = 0; i < z; i++)
            foreach (int bi in baseZones[i].MemberBlocks)
                blockZone[g.Blocks[bi].By * Side + g.Blocks[bi].Bx] = i;
        for (int e = 0; e < g.EdgeCount; e++)
        {
            double x0 = g.NodeX[g.From[e]] / 256.0, y0 = g.NodeY[g.From[e]] / 256.0;
            double x1 = g.NodeX[g.To[e]] / 256.0, y1 = g.NodeY[g.To[e]] / 256.0;
            double mx = 0.5 * (x0 + x1), my = 0.5 * (y0 + y1);
            edgeDistDtlaKm[e] = Math.Sqrt((mx - dtlaX) * (mx - dtlaX) + (my - dtlaY) * (my - dtlaY)) * BlockKm;
            edgeZones[e] = [];
            if (g.Layer[e] == EdgeLayer.Highway)
            {
                int bx = Math.Clamp((int)Math.Floor(mx), 0, Side - 1);
                int by = Math.Clamp((int)Math.Floor(my), 0, Side - 1);
                int zi = blockZone[by * Side + bx];
                if (zi >= 0) edgeZones[e].Add(zi);
            }
        }

        int ZoneAt(double bx, double by) => Enumerable.Range(0, z).MinBy(i =>
        {
            double dx = baseZones[i].CenterXCells / 256.0 - bx, dy = baseZones[i].CenterYCells / 256.0 - by;
            return dx * dx + dy * dy;
        });
        double ZoneDistM(int u, int v) => Math.Max(768.0, Math.Sqrt(Math.Pow(baseZones[u].CenterXCells - baseZones[v].CenterXCells, 2) + Math.Pow(baseZones[u].CenterYCells - baseZones[v].CenterYCells, 2)) * 3.0);
        int zPort = ZoneAt(68.9, 157.2), zLax = ZoneAt(76.8, 122.9), zHobart = ZoneAt(100.2, 135.9);
        int zIndustry = ZoneAt(126.0, 152.0), zOnt = ZoneAt(152.7, 185.1), zSbYard = ZoneAt(181.1, 206.7);
        int zI15 = ZoneAt(206.6, 167.0), zI10E = ZoneAt(195.0, 245.0), zI5N = ZoneAt(124.7, 25.0), zI5S = ZoneAt(90.0, 248.0);

        // Era pollution multiplier curve (1860->2060):
        // 1860-1960 heavy coal/unregulated smokestacks (1.8x), 1965-2000 Clean Air Act drops to 1.0x, 2000-2060 cleaner logistics (0.75x)
        static double EraIndPollution(int yr) =>
            yr <= 1960 ? 1.80
            : yr <= 1995 ? 1.80 - 0.80 * ((yr - 1960.0) / 35.0)
            : 1.00 - 0.25 * Math.Clamp((yr - 1995.0) / 65.0, 0.0, 1.0);
        // Highway noise + exhaust curve: 45% tire/road noise (constant), 55% exhaust (1.35x pre-1975 leaded/no-cat -> 1.0x 2019 -> 0.20x EVs 2050)
        static double EraHwyNuisance(int yr)
        {
            double exhaust = yr <= 1972 ? 1.35
                : yr <= 2000 ? 1.35 - 0.35 * ((yr - 1972.0) / 28.0)
                : yr <= 2020 ? 1.00
                : 1.00 - 0.80 * Math.Clamp((yr - 2020.0) / 30.0, 0.0, 1.0);
            return 0.45 + 0.55 * exhaust;
        }

        void RunScenario(string name, bool spatialNuisance, bool cleanBufferZoning)
        {
            var homes = new double[z];
            var rooms = new double[z];
            var homeAge = new double[z];
            var retailJobs = new double[z];
            var officeJobs = new double[z];
            var indJobs = new double[z];
            var totalJobs = new double[z];

            for (int i = 0; i < z; i++)
            {
                if (distDtlaKm[i] < 4.5)
                {
                    double w = Math.Exp(-distDtlaKm[i] / 1.8);
                    homes[i] = 2800.0 * w; officeJobs[i] = 1000.0 * w; retailJobs[i] = 1400.0 * w; indJobs[i] = 1600.0 * w;
                }
                else if (distPortKm[i] < 4.5)
                {
                    double w = Math.Exp(-distPortKm[i] / 2.0);
                    homes[i] = 650.0 * w; retailJobs[i] = 250.0 * w; indJobs[i] = 850.0 * w;
                }
                else if (basins[i] is 4 or 5 && distDtlaKm[i] < 45.0 && coastKm[i] < 25.0 && i % 7 == 0)
                {
                    homes[i] = 180.0; retailJobs[i] = 80.0; indJobs[i] = 120.0;
                }
                homeAge[i] = 15.0;
                totalJobs[i] = retailJobs[i] + officeJobs[i] + indJobs[i];
            }
            double hs = 12_000.0 / homes.Sum(), js = 14_500.0 / totalJobs.Sum();
            for (int i = 0; i < z; i++)
            {
                homes[i] *= hs; rooms[i] = homes[i] * 5.2;
                retailJobs[i] *= js; officeJobs[i] *= js; indJobs[i] *= js;
                totalJobs[i] = retailJobs[i] + officeJobs[i] + indJobs[i];
            }

            double targetWorkers = totalJobs.Sum();
            var hp = new HousingParams(TasteDispersionEps: 6.0, RefRent: 415.0, RentFloor: 220.0, BaseWorkersPerHome: 1.18);
            var sp = new ShoppingParams();
            double[]? warmFlow = null, warmRent = null, warmWage = null, prevOd = null, prevPeak = null;
            var emptyUrban = new List<RailLink>();
            var emptyComm = new List<RailLink>();
            var noStn = new bool[z];

            Console.WriteLine($"\n  Scenario: {name}");
            Console.WriteLine($"  {"Yr",4} {"Pop",7} {"Rent$",6} {"Core$",6} {"Welf",7} {"IndExp%",8} {"HwyExp%",8} {"AvgPen%",8} {"Ind_r",6}");

            for (int year = 1860; year <= 2020; year += 2)
            {
                double tFrac = (year - 1860.0) / 160.0;
                bool carsExist = year >= 1908;
                double hwRad = year < 1940 ? -1 : year < 1950 ? 9 : year < 1958 ? 20 : year < 1966 ? 38 : year < 1974 ? 65 : 250;
                for (int e = 0; e < g.EdgeCount; e++)
                {
                    g.Closed[e] = g.Layer[e] == EdgeLayer.MajorArterial ? year < 1900
                        : g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector ? edgeDistDtlaKm[e] > hwRad
                        : false;
                }
                var np = new NetworkParams(SurfaceSpeedKmh: year < 1900 ? 18 : year < 1930 ? 22 : 25, SurfaceCapacityPerFace: 1800);
                double carCost = !carsExist ? 99 : year < 1925 ? 3.10 - 1.65 * (year - 1908) / 17.0 : year < 1955 ? 1.45 - 0.80 * (year - 1925) / 30.0 : year < 1980 ? 0.65 - 0.20 * (year - 1955) / 25.0 : 0.45;
                var mp = new MultiModeParams(EnableCar: carsExist, EnableBike: year >= 1892, EnableUrbanRail: false, EnableCommuterRail: false,
                    BusSpeedFactor: year < 1892 ? 0.36 : year < 1935 ? 0.72 : 0.58, CarEraCost: carCost, CarOwnKappa: 1.45);

                static double Ramp(int yr, int y0, int y1) => Math.Clamp((yr - y0) / (double)(y1 - y0), 0.0, 1.0);
                double portCap = 0.40 + 1.20 * Ramp(year, 1912, 1924) + 1.40 * Ramp(year, 1966, 1988);
                double portalScale = year < 1876 ? 0.20 : 0.60 + 0.40 * Ramp(year, 1876, 1955);
                var gateways = new List<FreightGateway>
                {
                    new("Port", GatewayKind.Seaport, zPort, portCap),
                    new("I10E", GatewayKind.BorderPortal, zI10E, 1.2 * portalScale),
                    new("I15", GatewayKind.BorderPortal, zI15, 1.1 * portalScale),
                    new("I5N", GatewayKind.BorderPortal, zI5N, 0.9 * portalScale),
                    new("I5S", GatewayKind.BorderPortal, zI5S, 0.6 * portalScale),
                };
                if (year >= 1946) gateways.Add(new("LAX", GatewayKind.Airport, zLax, Ramp(year, 1944, 1968)));
                var frRail = new List<FreightRailLink>();
                if (year >= 1876)
                {
                    double fs = year >= 2002 ? 55 : year >= 1968 ? 46 : 38;
                    frRail.Add(new(zPort, zHobart, ZoneDistM(zPort, zHobart), fs));
                    frRail.Add(new(zHobart, zI5N, ZoneDistM(zHobart, zI5N), fs));
                    frRail.Add(new(zHobart, zIndustry, ZoneDistM(zHobart, zIndustry), fs));
                    frRail.Add(new(zIndustry, zOnt, ZoneDistM(zIndustry, zOnt), fs));
                    frRail.Add(new(zOnt, zSbYard, ZoneDistM(zOnt, zSbYard), fs));
                    frRail.Add(new(zSbYard, zI15, ZoneDistM(zSbYard, zI15), fs));
                    frRail.Add(new(zSbYard, zI10E, ZoneDistM(zSbYard, zI10E), fs));
                }
                var fp = new FreightParams(RailIntermodalTransferMin: year >= 2002 ? 11 : 16, AirportTripsPerCapHr: 12000 * Ramp(year, 1946, 1972));
                double roadFrScale = !carsExist ? 0 : 0.25 + 0.75 * Ramp(year, 1916, 1960);

                var curZones = new Zone[z];
                for (int i = 0; i < z; i++)
                    curZones[i] = baseZones[i] with { Residents = homes[i] * 2.7, Workers = homes[i] * 1.18, Jobs = totalJobs[i], Commercial = retailJobs[i], Services = 0 };

                // Compute spatial industrial + highway nuisance
                var indDensKm2 = new double[z];
                for (int i = 0; i < z; i++) indDensKm2[i] = indJobs[i] / Math.Max(0.5, baseZones[i].BlockCount * BlockAreaKm2);
                var hwyLoadZ = new double[z];
                if (warmFlow != null)
                {
                    for (int e = 0; e < g.EdgeCount; e++)
                    {
                        if (g.Layer[e] != EdgeLayer.Highway || warmFlow[e] <= 0) continue;
                        foreach (int zi in edgeZones[e])
                            hwyLoadZ[zi] += warmFlow[e] * (g.LengthMeters[e] / 768.0) / Math.Max(1.0, baseZones[zi].BlockCount);
                    }
                }

                double indMult = EraIndPollution(year);
                double hwyMult = EraHwyNuisance(year);
                var baseAm = new double[z];
                var indPenZ = new double[z];
                var hwyPenZ = new double[z];

                for (int i = 0; i < z; i++)
                {
                    double coast = 0.16 * Math.Exp(-coastKm[i] / 12.0);
                    double ageP = 0.05 * Math.Min(1.0, Math.Max(0.0, (homeAge[i] - 25.0) / 55.0));
                    if (!spatialNuisance)
                    {
                        double id = indJobs[i] / Math.Max(1.0, netHa[i]);
                        double ip = 0.16 * Math.Min(1.0, id / 45.0);
                        indPenZ[i] = ip;
                        baseAm[i] = Math.Max(0.72, 1.0 + coast - ip - ageP);
                    }
                    else
                    {
                        double loc = 0, pl = 0;
                        foreach (var (j, w) in indLocK[i]) loc += indDensKm2[j] * w;
                        foreach (var (j, w) in indPlumeK[i]) pl += indDensKm2[j] * w;
                        double sigInd = (0.65 * loc + 0.35 * pl) * indMult;
                        double pInd = 0.20 * (1.0 - Math.Exp(-sigInd / 2200.0));
                        double pHwy = 0.10 * (1.0 - Math.Exp(-(hwyLoadZ[i] * hwyMult) / 12000.0));
                        indPenZ[i] = pInd;
                        hwyPenZ[i] = pHwy;
                        // Park buffer ring around central residential core in Scenario C
                        double parkBonus = (cleanBufferZoning && distDtlaKm[i] >= 7.5 && distDtlaKm[i] <= 11.5) ? 0.05 : 0.0;
                        baseAm[i] = Math.Clamp((1.0 + coast + parkBonus - ageP) * (1.0 - pInd) * (1.0 - pHwy), 0.55, 1.45);
                    }
                }

                var initT = new double[g.EdgeCount];
                TrafficAssignment.ComputeEdgeTimes(g, carsExist && warmFlow != null ? warmFlow : new double[g.EdgeCount], initT, np);
                var carT = new double[z * z]; var carD = new double[z * z];
                var surfT = new double[z * z]; var surfD = new double[z * z];
                TrafficAssignment.AllOrNothing(g, curZones, initT, null, null, carT, carD);
                var surfCost = new double[g.EdgeCount];
                for (int e = 0; e < g.EdgeCount; e++) surfCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector ? double.PositiveInfinity : initT[e];
                TrafficAssignment.AllOrNothing(g, curZones, surfCost, null, null, surfT, surfD);

                var mm = MultiMode.Compute(curZones, carT, carD, surfT, surfD, emptyUrban, emptyComm, noStn, noStn, np, mp);
                var shop = ShoppingModel.Solve(curZones, carT, carD, np.SurfaceSpeedKmh, sp);
                var fr = FreightModel.SolveDynamic(curZones, indJobs, officeJobs, retailJobs, carT, carD, np.SurfaceSpeedKmh, gateways, frRail, fp);
                var eq = HousingMarket.SolveWithImpedance(curZones, homes, totalJobs, mm.CompositeImpedance,
                    ShoppingModel.CombineAmenity(baseAm, shop.ShopAccess, sp.ShopUtilityWeight), hp,
                    totalWorkersTarget: targetWorkers, maxIters: 25, computeShadowRents: true, warmRent: warmRent, warmWage: warmWage);

                if (carsExist)
                {
                    var peak = new double[z * z];
                    for (int k = 0; k < z * z; k++)
                    {
                        double odVal = prevOd != null ? 0.35 * prevOd[k] + 0.65 * eq.CommuteOd[k] : eq.CommuteOd[k];
                        double raw = odVal * mm.ModeShares[(int)TravelMode.Car][k] * 0.225
                                   + shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k])
                                   + fr.TotalFreightPceOd[k] * roadFrScale;
                        peak[k] = prevPeak != null ? 0.5 * prevPeak[k] + 0.5 * raw : raw;
                    }
                    prevPeak = peak;
                    var ue = TrafficAssignment.SolveFrankWolfe(g, curZones, peak, np, maxIters: 6, targetRelGap: 0.015, warmEdgeFlow: warmFlow);
                    warmFlow = ue.EdgeFlow;
                }
                warmRent = eq.Rent; warmWage = eq.Wage; prevOd = eq.CommuteOd;

                if (year is 1900 or 1940 or 1970 or 2000 or 2020)
                {
                    double totH = Math.Max(1.0, homes.Sum());
                    double mRent = Enumerable.Range(0, z).Sum(i => eq.Rent[i] * homes[i]) / totH;
                    double cDen = Enumerable.Range(0, z).Where(i => distDtlaKm[i] < 10.0).Sum(i => homes[i]);
                    double cRent = cDen > 0 ? Enumerable.Range(0, z).Where(i => distDtlaKm[i] < 10.0).Sum(i => eq.Rent[i] * homes[i]) / cDen : mRent;
                    double indExp = 100.0 * Enumerable.Range(0, z).Where(i => indPenZ[i] >= 0.06).Sum(i => homes[i]) / totH;
                    double hwyExp = 100.0 * Enumerable.Range(0, z).Where(i => hwyPenZ[i] >= 0.04).Sum(i => homes[i]) / totH;
                    double avgPen = 100.0 * Enumerable.Range(0, z).Sum(i => homes[i] * (1.0 - (1.0 - indPenZ[i]) * (1.0 - hwyPenZ[i]))) / totH;
                    double indR = LogCorr(indJobs, realInd);
                    Console.WriteLine($"  {year,4} {totH * 2.7 / 1e6,6:F2}M {mRent,6:F0} {cRent,6:F0} {eq.MeanWelfare,7:F3} {indExp,7:F1}% {hwyExp,7:F1}% {avgPen,7:F2}% {indR,6:F3}");
                }
                if (year >= 2020) break;

                // Advance 2 years (developers + 3-sector firms)
                double waterMaxPop = 1_600_000 + 4_500_000 * Ramp(year, 1911, 1917) + 12_500_000 * Ramp(year, 1938, 1944) + 8_500_000 * Ramp(year, 1968, 1976);
                double waterRatio = homes.Sum() * 2.7 / waterMaxPop;
                double waterPen = waterRatio > 0.72 ? 0.45 * Math.Pow((waterRatio - 0.72) / 0.28, 2.0) : 0.0;
                double macroPull = year < 1920 ? 0.25 : year < 1965 ? 0.21 : 0.21 - 0.025 * (year - 1965) / 55.0;
                double wGap = (eq.MeanWelfare + macroPull - waterPen) - (-2.14 + 0.06 * tFrac);
                double maxGr = 0.04 + 0.16 / (1.0 + Math.Pow(targetWorkers / 6_500_000.0, 1.3));
                double gr2 = Math.Clamp(1.15 * wGap, -0.06, maxGr);

                var addV = new double[z]; var addR = new double[z]; var demo = new double[z]; var newRpu = new double[z];
                double totAdd = 0;
                for (int i = 0; i < z; i++)
                {
                    homeAge[i] += 2;
                    double zMax = year < 1940 ? (distDtlaKm[i] < 5 ? 140 : distDtlaKm[i] < 15 ? 50 : 22)
                        : (distDtlaKm[i] < 3.5 ? 200 : distDtlaKm[i] < 6.5 ? 90 : basins[i] is 1 or 3 ? 42 : basins[i] is 2 or 4 or 5 ? 30 : 18);
                    // In Clean Separation scenario, industrial-dedicated port/freight zone (distPort < 8 km) restricts housing to protect logistics & residents
                    if (cleanBufferZoning && distPortKm[i] < 7.0) zMax = Math.Min(zMax, 10.0);
                    double curDu = homes[i] / netHa[i];
                    double r = eq.Rent[i];
                    BuildingTypology? best = null; double bestRlv = -1e12;
                    foreach (var t in HousingMarket.Typologies)
                    {
                        if (t.DwellingsPerHa > zMax + 1e-6) continue;
                        double rmHa = t.DwellingsPerHa * t.RoomsPerDwelling;
                        double rlv = rmHa * Math.Max(0, 12 * r - t.AnnualOpExPerRoom) / 0.055 - rmHa * t.BuildCostPerRoom;
                        if (rlv > bestRlv) { bestRlv = rlv; best = t; }
                    }
                    double bDu = best?.DwellingsPerHa ?? Math.Min(zMax, 15);
                    double rpu = best?.RoomsPerDwelling ?? 5.5;
                    double maxH = netHa[i] * Math.Min(zMax, bDu);
                    if (maxH <= homes[i] + 5 || bestRlv <= 350_000) continue;
                    double nb = 0; foreach (var (j, w) in nearNeighbors[i]) nb += (homes[j] + totalJobs[j]) * w;
                    double ff = Math.Clamp(0.08 + nb / (nb + 8000), 0.08, 1.0);
                    double pr = Math.Clamp((bestRlv - 350_000) / 6_000_000.0, 0, 1.5);
                    double occ = Math.Clamp(curDu / Math.Max(15, bDu), 0, 1);
                    addV[i] = Math.Max(0, maxH - homes[i]) * (1 - occ) * ff * Math.Min(0.26, 0.04 + 0.22 * pr);
                    newRpu[i] = rpu;
                    totAdd += addV[i];
                }
                double maxReg = Math.Max(40_000, homes.Sum() * 0.22);
                double bsc = totAdd > maxReg ? maxReg / totAdd : 1.0;
                for (int i = 0; i < z; i++)
                {
                    double bn = addV[i] * bsc;
                    if (bn <= 0) continue;
                    rooms[i] += bn * newRpu[i];
                    homeAge[i] = (homes[i] * homeAge[i] + bn) / (homes[i] + bn);
                    homes[i] += bn;
                }
                targetWorkers = Math.Clamp(targetWorkers * (1 + gr2), 12_000, homes.Sum() * 1.18 * 1.18);

                double sInd = 0.42 - 0.24 * tFrac, sRet = 0.34 - 0.02 * tFrac, sOff = 1 - sInd - sRet;
                var retA = new double[z]; var offA = new double[z]; var indA = new double[z];
                double rSum = 0, oSum = 0, iSum = 0;
                for (int i = 0; i < z; i++)
                {
                    double rNorm = Math.Max(0.5, eq.Rent[i] / hp.RefRent);
                    double lp = 0, lo = 0;
                    foreach (var (j, w) in nearNeighbors[i]) { lp += homes[j] * w; lo += officeJobs[j] * w; }
                    retA[i] = Math.Max(0, homes[i] + 0.55 * lp);
                    offA[i] = Math.Pow(netHa[i], 0.72) * Math.Pow(1 + lo / 25000, 0.26) * Math.Pow(rNorm, -0.85) * (1.0 - 0.5 * indPenZ[i]);
                    // Clean Separation scenario: ban industry inside central residential core (<10 km from DTLA) after 1910!
                    bool indBanned = cleanBufferZoning && year >= 1910 && distDtlaKm[i] < 10.0;
                    indA[i] = indBanned ? 0.0 : netHa[i] * Math.Pow(Math.Clamp(fr.FreightAccess[i], 0.15, 4.5), 1.65) * Math.Pow(rNorm, -1.65);
                    rSum += retA[i]; oSum += offA[i]; iSum += indA[i];
                }
                for (int i = 0; i < z; i++)
                {
                    retailJobs[i] = 0.76 * retailJobs[i] + 0.24 * (rSum > 0 ? targetWorkers * sRet * retA[i] / rSum : 0);
                    officeJobs[i] = 0.76 * officeJobs[i] + 0.24 * (oSum > 0 ? targetWorkers * sOff * offA[i] / oSum : 0);
                    indJobs[i] = 0.76 * indJobs[i] + 0.24 * (iSum > 0 ? targetWorkers * sInd * indA[i] / iSum : 0);
                    totalJobs[i] = retailJobs[i] + officeJobs[i] + indJobs[i];
                }
            }
        }

        RunScenario("A. Old Intra-Zone Penalty Only", spatialNuisance: false, cleanBufferZoning: false);
        RunScenario("B. Spatial Ind+Hwy Nuisance (Unrestricted)", spatialNuisance: true, cleanBufferZoning: false);
        RunScenario("C. Spatial Nuisance + Clean Core Separation & Port Industrial Zone", spatialNuisance: true, cleanBufferZoning: true);
        Array.Clear(g.Closed);
    }

    private static double LogCorr(double[] a, double[] b)
    {
        var xs = new List<double>(); var ys = new List<double>();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] <= 1 && b[i] <= 1) continue;
            xs.Add(Math.Log(1 + Math.Max(0, a[i]))); ys.Add(Math.Log(1 + Math.Max(0, b[i])));
        }
        if (xs.Count < 5) return 0;
        double mx = xs.Average(), my = ys.Average(), c = 0, vx = 0, vy = 0;
        for (int i = 0; i < xs.Count; i++) { double dx = xs[i] - mx, dy = ys[i] - my; c += dx * dy; vx += dx * dx; vy += dy * dy; }
        return vx > 0 && vy > 0 ? c / Math.Sqrt(vx * vy) : 0;
    }
}
