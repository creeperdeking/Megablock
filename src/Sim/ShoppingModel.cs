namespace Megablock.Sim;

public sealed record ShoppingParams(
    double TauShopMinutes = 5.0,          // steep decay: ~11-13 min real one-way shopping/errands
    double ShopTerminalSeconds = 120.0,   // 2 min total local parking/access (faster than office commute)
    double PeakTripsPerResident = 0.060,  // ~1.0M short AM peak shopping/errand/service veh/hr across 17M LA
    double ShopUtilityWeight = 0.022);    // modest mixed-use premium (~5% rent per 2x nearby shops)

public sealed record ShoppingResult(
    double[] PeakShopOd,                  // Z x Z AM peak shopping/local-service vehicle trips
    double[] ShopAccess,                  // Phi_shop per zone (accessible commercial+services)
    double[] ZoneShopMin,                 // mean one-way shopping trip minutes per resident in zone
    double[] Footfall,                    // peak shoppers arriving at each zone
    double MeanShopMin,
    double MeanShopDistKm,
    double IntraShopShare,
    double TotalPeakShopTrips);

public static class ShoppingModel
{
    /// <summary>
    /// Computes unconstrained local shopping &amp; service trips from each residential zone to
    /// Commercial + 0.5*Services destinations using congested road travel times (without work terminal time).
    /// </summary>
    public static ShoppingResult Solve(
        Zone[] zones,
        double[] rawRoadTimeSec,
        double[] rawRoadDistMeters,
        double surfaceSpeedKmh,
        ShoppingParams sp)
    {
        int z = zones.Length;
        double invTauSec = 1.0 / (sp.TauShopMinutes * 60.0);
        var shopAttr = new double[z];
        for (int k = 0; k < z; k++)
            shopAttr[k] = Math.Max(0.0, zones[k].Commercial + 0.5 * zones[k].Services);

        var od = new double[z * z];
        var access = new double[z];
        var zoneMin = new double[z];
        var footfall = new double[z];

        double totalTrips = 0, timeSum = 0, distSum = 0, intraTrips = 0;

        for (int o = 0; o < z; o++)
        {
            double intraRoadSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh;
            double gen = zones[o].Residents * sp.PeakTripsPerResident;
            int row = o * z;

            double phi = 0;
            for (int k = 0; k < z; k++)
            {
                if (shopAttr[k] <= 0) continue;
                double roadSec = o == k ? intraRoadSec : rawRoadTimeSec[row + k];
                if (!double.IsFinite(roadSec)) continue;
                double t = roadSec + sp.ShopTerminalSeconds;
                phi += shopAttr[k] * Math.Exp(-t * invTauSec);
            }
            access[o] = phi;
            if (gen <= 0 || phi <= 0) continue;

            double zTime = 0;
            for (int k = 0; k < z; k++)
            {
                if (shopAttr[k] <= 0) continue;
                double roadSec = o == k ? intraRoadSec : rawRoadTimeSec[row + k];
                if (!double.IsFinite(roadSec)) continue;
                double t = roadSec + sp.ShopTerminalSeconds;
                double share = (shopAttr[k] * Math.Exp(-t * invTauSec)) / phi;
                double trips = gen * share;
                od[row + k] = trips;
                footfall[k] += trips;

                double tMin = t / 60.0;
                double dKm = (o == k ? zones[o].IntraDistanceMeters : rawRoadDistMeters[row + k]) / 1000.0;
                zTime += share * tMin;
                timeSum += trips * tMin;
                distSum += trips * dKm;
                totalTrips += trips;
                if (o == k) intraTrips += trips;
            }
            zoneMin[o] = zTime;
        }

        return new ShoppingResult(
            od,
            access,
            zoneMin,
            footfall,
            totalTrips > 0 ? timeSum / totalTrips : 0,
            totalTrips > 0 ? distSum / totalTrips : 0,
            totalTrips > 0 ? intraTrips / totalTrips : 0,
            totalTrips);
    }

    /// <summary>
    /// Combines base geographic amenity with normalized local shopping access:
    ///   effectiveAmenity[i] = baseAmenity[i] * (shopAccess[i] / medianShopAccess) ^ thetaShop
    /// </summary>
    public static double[] CombineAmenity(double[] baseAmenity, double[] shopAccess, double thetaShop)
    {
        int z = baseAmenity.Length;
        var positive = shopAccess.Where(v => v > 0).OrderBy(v => v).ToArray();
        double refAccess = positive.Length > 0 ? positive[positive.Length / 2] : 1.0;
        var res = new double[z];
        for (int i = 0; i < z; i++)
        {
            double ratio = Math.Max(0.05, shopAccess[i] / Math.Max(1e-6, refAccess));
            res[i] = baseAmenity[i] * Math.Pow(ratio, thetaShop);
        }
        return res;
    }
}
