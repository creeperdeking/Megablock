using Megablock.Sim;

namespace NetworkBench;

internal static class Validation
{
    private readonly record struct Basin(string Name, double HalfX, double HalfY);

    // Rough macro-basin anchors (half-block coordinates matching tools/la-preview/highways/layout.txt).
    private static readonly Basin[] Basins =
    [
        new("DTLA / Central",   204, 256),
        new("Westside",         168, 226),
        new("SFV",              195, 180),
        new("South Bay / LB",   162, 295),
        new("SGV",              242, 275),
        new("Orange County",    200, 365),
        new("Inland Empire",    320, 395),
        new("North / Ventura",  130, 100),
    ];

    public static int[] AssignBasins(Zone[] zones)
    {
        var map = new int[zones.Length];
        for (int z = 0; z < zones.Length; z++)
            map[z] = BasinAt(zones[z].CenterXCells, zones[z].CenterYCells);
        return map;
    }

    internal static int BasinAt(double cellX, double cellY)
    {
        double hx = cellX / 128.0;
        double hy = cellY / 128.0;
        int best = 0;
        double bestD2 = double.PositiveInfinity;
        for (int b = 0; b < Basins.Length; b++)
        {
            double dx = hx - Basins[b].HalfX, dy = hy - Basins[b].HalfY;
            double d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = b; }
        }
        return best;
    }

    /// <summary>
    /// Builds a short-range local non-commute AM peak vehicle matrix (school/errands/local delivery),
    /// using a tight 6-minute decay so non-commute trips load local streets rather than 25 km freeway commutes.
    /// </summary>
    public static double[] BuildLocalNonCommuteOd(Zone[] zones, double[] odTimeSec, double surfaceSpeedKmh, double tripsPerResident = 0.035, double tauMin = 6.0)
    {
        int z = zones.Length;
        var od = new double[z * z];
        double invTauSec = 1.0 / (tauMin * 60.0);

        for (int o = 0; o < z; o++)
        {
            double gen = zones[o].Residents * tripsPerResident;
            if (gen <= 0) continue;
            double intraSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh;
            double sumW = 0;
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double t = o == d ? intraSec : odTimeSec[row + d];
                if (!double.IsFinite(t)) continue;
                double attr = zones[d].Jobs + 0.25 * zones[d].Residents;
                sumW += attr * Math.Exp(-t * invTauSec);
            }
            if (sumW <= 0) continue;
            for (int d = 0; d < z; d++)
            {
                double t = o == d ? intraSec : odTimeSec[row + d];
                if (!double.IsFinite(t)) continue;
                double attr = zones[d].Jobs + 0.25 * zones[d].Residents;
                od[row + d] = gen * (attr * Math.Exp(-t * invTauSec) / sumW);
            }
        }
        return od;
    }

    /// <summary>
    /// Compares a simulated OD matrix directly against real 2019 LODES OD:
    /// CPC (Common Part of Commuters), R^2, distance buckets, and macro basin-to-basin flows.
    /// </summary>
    public static void CompareOdMatrices(
        string label,
        Zone[] zones,
        double[] realOd,
        double[] simOd,
        double[] odDistMeters,
        double[] odTimeSec,
        double surfaceSpeedKmh)
    {
        int z = zones.Length;
        double realTotal = realOd.Sum();
        double simTotal = simOd.Sum();
        double scale = simTotal > 0 ? realTotal / simTotal : 1.0;

        double minSum = 0, realMean = realTotal / (z * z);
        double ssRes = 0, ssTot = 0;
        double sumXY = 0, sumX2 = 0, sumY2 = 0;

        double rDistSum = 0, sDistSum = 0, rAirSum = 0, sAirSum = 0;
        double rIntra = 0, sIntra = 0;
        var rDistBins = new double[5]; // <5, 5-15, 15-30, 30-50, >50 km road
        var sDistBins = new double[5];

        static int DistBin(double km) => km < 5 ? 0 : km < 15 ? 1 : km < 30 ? 2 : km < 50 ? 3 : 4;

        var basinOf = AssignBasins(zones);
        int nb = Basins.Length;
        var realBasin = new double[nb, nb];
        var simBasin = new double[nb, nb];

        for (int o = 0; o < z; o++)
        {
            int row = o * z;
            int bo = basinOf[o];
            for (int d = 0; d < z; d++)
            {
                double r = realOd[row + d];
                double s = simOd[row + d] * scale;
                minSum += Math.Min(r, s);
                double diff = s - r;
                ssRes += diff * diff;
                double dev = r - realMean;
                ssTot += dev * dev;
                sumXY += r * s;
                sumX2 += r * r;
                sumY2 += s * s;

                double roadKm = (o == d ? zones[o].IntraDistanceMeters : odDistMeters[row + d]) / 1000.0;
                double airKm = o == d
                    ? zones[o].IntraDistanceMeters / 1000.0
                    : Math.Sqrt(Math.Pow(zones[o].CenterXCells - zones[d].CenterXCells, 2) +
                                Math.Pow(zones[o].CenterYCells - zones[d].CenterYCells, 2)) * 3.0 / 1000.0;

                if (double.IsFinite(roadKm))
                {
                    rDistSum += r * roadKm;
                    sDistSum += s * roadKm;
                    rAirSum += r * airKm;
                    sAirSum += s * airKm;
                    int b = DistBin(roadKm);
                    rDistBins[b] += r;
                    sDistBins[b] += s;
                }
                if (o == d) { rIntra += r; sIntra += s; }

                int bd = basinOf[d];
                realBasin[bo, bd] += r;
                simBasin[bo, bd] += s;
            }
        }

        double cpc = (realTotal + simTotal * scale) > 0 ? 2.0 * minSum / (realTotal + simTotal * scale) : 0;
        double r2 = ssTot > 0 ? 1.0 - ssRes / ssTot : 0;
        double cosine = (sumX2 > 0 && sumY2 > 0) ? sumXY / Math.Sqrt(sumX2 * sumY2) : 0;

        // Also compute CPC at the 8-basin macro level
        double basinMin = 0;
        for (int i = 0; i < nb; i++)
        for (int j = 0; j < nb; j++)
            basinMin += Math.Min(realBasin[i, j], simBasin[i, j]);
        double basinCpc = realTotal > 0 ? basinMin / realTotal : 0;

        Console.WriteLine($"--- Test B: {label} vs Real 2019 LODES OD ---");
        Console.WriteLine($"  Zone-level (351x351):  CPC={cpc:P1}  R^2={r2:F3}  Cosine={cosine:F3} | Basin-level (8x8) CPC={basinCpc:P1}");
        Console.WriteLine($"  Mean road distance:    Real={rDistSum / realTotal:F2} km  Sim={sDistSum / realTotal:F2} km | Air: Real={rAirSum / realTotal:F2} km  Sim={sAirSum / realTotal:F2} km");
        Console.WriteLine($"  Intra-zone share:      Real={rIntra / realTotal:P1}  Sim={sIntra / realTotal:P1}");
        Console.WriteLine($"  Road dist buckets:     <5km   5-15km  15-30km  30-50km   >50km");
        Console.WriteLine($"    Real LODES 2019:  {rDistBins[0] / realTotal,6:P1}  {rDistBins[1] / realTotal,7:P1}  {rDistBins[2] / realTotal,7:P1}  {rDistBins[3] / realTotal,7:P1}  {rDistBins[4] / realTotal,6:P1}");
        Console.WriteLine($"    Simulated OD:     {sDistBins[0] / realTotal,6:P1}  {sDistBins[1] / realTotal,7:P1}  {sDistBins[2] / realTotal,7:P1}  {sDistBins[3] / realTotal,7:P1}  {sDistBins[4] / realTotal,6:P1}");

        // Print key cross-basin commuter corridors (real vs sim)
        Console.WriteLine("  Key macro basin commuter flows (home -> work, thousands of workers):");
        (int O, int D, string Tag)[] pairs =
        [
            (2, 1, "SFV -> Westside"),
            (2, 0, "SFV -> DTLA/Central"),
            (6, 5, "Inland Empire -> Orange County"),
            (6, 4, "Inland Empire -> SGV"),
            (6, 0, "Inland Empire -> DTLA/Central"),
            (5, 0, "Orange County -> DTLA/Central"),
            (5, 3, "Orange County -> South Bay"),
            (4, 0, "SGV -> DTLA/Central"),
            (3, 1, "South Bay -> Westside"),
            (3, 0, "South Bay -> DTLA/Central"),
            (6, 6, "Inland Empire -> Inland Empire (stay)"),
            (5, 5, "Orange County -> Orange County (stay)"),
            (2, 2, "SFV -> SFV (stay)"),
        ];
        Console.WriteLine($"    {"Flow",-38} {"Real",8} {"Sim",8} {"Ratio",7}");
        foreach (var (bo, bd, tag) in pairs)
        {
            double rv = realBasin[bo, bd] / 1000.0;
            double sv = simBasin[bo, bd] / 1000.0;
            Console.WriteLine($"    {tag,-38} {rv,7:F1}k {sv,7:F1}k {sv / Math.Max(0.1, rv),6:F2}x");
        }
        Console.WriteLine();
    }
}
