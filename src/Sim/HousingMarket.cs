using System.Diagnostics;
using Megablock;

namespace Megablock.Sim;

public sealed record HousingParams(
    double TauMinutes = 15.0,
    double HousingShareAlpha = 0.30,     // Cobb-Douglas housing share of income
    double TasteDispersionEps = 5.5,     // Fréchet/logit dispersion (rent elasticity = alpha * eps)
    double CrowdingElasticity = 0.15,    // workers per dwelling elasticity wrt rent
    double RentFloor = 220.0,            // $/room/mo below which vacancies climb sharply
    double RefRent = 415.0,              // LA median $/room/mo anchor
    double BaseWorkersPerHome = 1.18);   // LA 2019 ratio (~7.0M jobs / ~5.97M homes)

public sealed record MarketEquilibrium(
    double[] Rent,              // $/room/mo equivalent per zone
    double[] Wage,              // relative wage index (mean 1.0) per zone
    double[] Occupancy,         // occupied share of housing stock [0..1]
    double[] WorkersPerHome,    // crowding (workers per occupied home)
    double[] WorkersHoused,     // total workers living in zone
    double[] JobsFilled,        // total jobs filled in zone
    double[] CommuteOd,         // Z x Z workers matrix
    double[] JobAccess,         // wage-weighted accessible jobs from zone
    double MeanWelfare,         // log-sum household utility index
    int Iterations,
    double ElapsedMs);

public sealed record BuildingTypology(
    string Name,
    double DwellingsPerHa,
    double RoomsPerDwelling,
    double BuildCostPerRoom,    // capitalized construction cost ($) per room
    double AnnualOpExPerRoom);  // operating/maintenance cost ($/yr) per room

public sealed record DevDecision(
    string Action,              // "Build", "Redevelop", "Wait"
    string ChosenTypology,
    double NetLandValuePerHa,
    double ExistingValuePerHa,
    double PreferredDuPerHa,
    string Reason);

public static partial class HousingMarket
{
    public static readonly BuildingTypology[] Typologies =
    [
        new("Detached houses",      15,  5.5, 52_000, 1_100),
        new("Small-lot / Duplex",   26,  4.9, 54_500, 1_140),
        new("Townhouses",           42,  4.2, 58_000, 1_200),
        new("Low-rise apartments",  90,  3.2, 68_000, 1_350),
        new("Mid-rise apartments", 180,  2.7, 84_000, 1_550),
        new("High-rise towers",    360,  2.3, 118_000, 1_900),
    ];

    /// <summary>
    /// Solves the spatial rent-and-wage clearing equilibrium across Z zones:
    ///   T_ij = scale * H_i * (A_i * R_i^-alpha)^eps * J_j * w_j^eps * exp(-t_ij / tau)
    /// Subject to:
    ///   sum_j T_ij = H_i * occ(R_i) * workersPerHome(R_i)   [housing clears via rent R_i]
    ///   sum_i T_ij = J_j                                     [labor clears via wage w_j]
    /// </summary>
    public static MarketEquilibrium Solve(
        Zone[] zones,
        double[] homesPerZone,
        double[] jobsPerZone,
        double[] odTimeSec,
        double[] amenity,
        double surfaceSpeedKmh,
        HousingParams hp,
        double totalWorkersTarget = -1,
        int maxIters = 120)
    {
        int z = zones.Length;
        double invTauSec = 1.0 / (hp.TauMinutes * 60.0);
        var impedance = new double[z * z];
        for (int o = 0; o < z; o++)
        {
            double intraSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh + 220.0;
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double t = o == d ? intraSec : odTimeSec[row + d];
                impedance[row + d] = double.IsFinite(t) ? t * invTauSec : double.PositiveInfinity;
            }
        }
        return SolveWithImpedance(zones, homesPerZone, jobsPerZone, impedance, amenity, hp, totalWorkersTarget, maxIters);
    }

    public static MarketEquilibrium SolveWithImpedance(
        Zone[] zones,
        double[] homesPerZone,
        double[] jobsPerZone,
        double[] impedance,
        double[] amenity,
        HousingParams hp,
        double totalWorkersTarget = -1,
        int maxIters = 120,
        bool computeShadowRents = false,
        double[]? warmRent = null,
        double[]? warmWage = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        int z = zones.Length;
        double betaR = hp.HousingShareAlpha * hp.TasteDispersionEps;
        double eps = hp.TasteDispersionEps;

        var kernel = new double[z * z];
        for (int k = 0; k < z * z; k++)
            kernel[k] = double.IsFinite(impedance[k]) ? Math.Exp(-impedance[k]) : 0.0;

        double totalJobs = jobsPerZone.Sum();
        double workersTarget = totalWorkersTarget > 0 ? totalWorkersTarget : totalJobs;
        double baseWph = hp.BaseWorkersPerHome;

        var rent = new double[z];
        var wage = new double[z];
        var access = new double[z];
        var homePull = new double[z];
        var jobPull = new double[z];
        var occ = new double[z];
        var wph = new double[z];

        if (warmRent != null && warmRent.Length == z)
            for (int i = 0; i < z; i++) rent[i] = Math.Max(hp.RentFloor * 0.5, warmRent[i]);
        else
            Array.Fill(rent, hp.RefRent);

        if (warmWage != null && warmWage.Length == z)
            for (int i = 0; i < z; i++) wage[i] = Math.Clamp(warmWage[i], 0.25, 4.0);
        else
            Array.Fill(wage, 1.0);

        double SupplyPerHome(double r)
        {
            double ratio = hp.RentFloor / Math.Max(1.0, r);
            double o = 1.0 / (1.0 + Math.Pow(ratio, 4.0));
            double crowd = baseWph * Math.Pow(Math.Max(1.0, r) / hp.RefRent, hp.CrowdingElasticity);
            return o * crowd;
        }

        double SupplyWorkers(int i, double r) => homesPerZone[i] * SupplyPerHome(r);

        int iter = 0;
        double scale = 1.0;

        for (iter = 1; iter <= maxIters; iter++)
        {
            ct.ThrowIfCancellationRequested();
            // 1. Given wages, compute wage-weighted job access Phi_i = sum_j J_j * w_j^eps * K_ij
            for (int j = 0; j < z; j++)
                jobPull[j] = jobsPerZone[j] * Math.Pow(wage[j], eps);

            Parallel.For(0, z, i =>
            {
                double phi = 0;
                int row = i * z;
                for (int j = 0; j < z; j++) phi += kernel[row + j] * jobPull[j];
                access[i] = phi;
            });

            // 2. Find global utility scale so total housing supply equals workersTarget,
            //    with each zone's rent R_i clearing its local supply = demand:
            //      scale * H_i * A_i^eps * R_i^(-betaR) * Phi_i = SupplyWorkers(i, R_i)
            //    Notice LHS/H_i is strictly decreasing in R_i and RHS/H_i is strictly increasing in R_i!
            double SolveZoneRent(int i, double s, bool allowShadow = false)
            {
                if ((!allowShadow && homesPerZone[i] <= 0) || access[i] <= 0) return hp.RentFloor;
                double lhsConst = s * Math.Pow(amenity[i], eps) * access[i];
                // Fast bisection in log-rent (guaranteed unique root, ~24 steps -> 1e-7)
                double lo = Math.Log(hp.RentFloor * 0.25);
                double hi = Math.Log(hp.RefRent * 25.0);
                // In growth solves this is the inner loop of both bisections. In log rent
                // the supply equation has a positive, bounded derivative. Newton from
                // the lower bound converges monotonically (the function is concave).
                if (computeShadowRents && lhsConst > 0)
                {
                    double beta = betaR + hp.CrowdingElasticity;
                    double rhs = Math.Log(lhsConst / baseWph) + hp.CrowdingElasticity * Math.Log(hp.RefRent);
                    double floor = Math.Log(hp.RentFloor);
                    double x = lo;
                    for (int b = 0; b < 10; b++)
                    {
                        double ratio = Math.Exp(4 * (floor - x));
                        double delta = (rhs - beta * x + Math.Log(1 + ratio)) / (beta + 4 * ratio / (1 + ratio));
                        x = Math.Clamp(x + delta, lo, hi);
                        if (Math.Abs(delta) < 1e-8 || x == lo || x == hi) return Math.Exp(x);
                    }
                }
                for (int b = 0; b < 24; b++)
                {
                    double mid = 0.5 * (lo + hi);
                    double r = Math.Exp(mid);
                    double demPerHome = lhsConst * Math.Pow(r, -betaR);
                    double supPerHome = SupplyPerHome(r);
                    if (demPerHome > supPerHome) lo = mid;
                    else hi = mid;
                }
                return Math.Exp(0.5 * (lo + hi));
            }

            // Outer 1D bisection on log(scale) so sum_i SupplyWorkers(i, R_i(scale)) == workersTarget
            double sLo = -40.0, sHi = 20.0;
            for (int sb = 0; sb < 28; sb++)
            {
                double sMid = 0.5 * (sLo + sHi);
                double sVal = Math.Exp(sMid);
                double totSup = 0;
                for (int i = 0; i < z; i++)
                {
                    if (homesPerZone[i] <= 0) continue;
                    double r = SolveZoneRent(i, sVal);
                    totSup += SupplyWorkers(i, r);
                }
                if (totSup < workersTarget) sLo = sMid;
                else sHi = sMid;
            }
            scale = Math.Exp(0.5 * (sLo + sHi));

            double maxRentRel = 0;
            for (int i = 0; i < z; i++)
            {
                if (homesPerZone[i] <= 0 && !computeShadowRents)
                {
                    rent[i] = hp.RentFloor;
                    homePull[i] = 0;
                    continue;
                }
                double nextR = SolveZoneRent(i, scale, allowShadow: computeShadowRents);
                if (homesPerZone[i] > 0)
                {
                    double rel = Math.Abs(nextR - rent[i]) / Math.Max(1.0, rent[i]);
                    if (rel > maxRentRel) maxRentRel = rel;
                }
                rent[i] = 0.5 * rent[i] + 0.5 * nextR;
                homePull[i] = homesPerZone[i] * Math.Pow(amenity[i], eps) * Math.Pow(rent[i], -betaR);
            }

            // 3. Given rents, update wages w_j so each workplace fills its jobs J_j:
            //      scale * J_j * w_j^eps * sum_i homePull[i] * K_ij = J_j
            //      => w_j^eps = 1 / (scale * sum_i homePull[i] * K_ij)
            double maxWageRel = 0;
            double wageSum = 0, jobSum = 0;
            var nextWage = new double[z];
            Parallel.For(0, z, j =>
            {
                if (jobsPerZone[j] <= 0) { nextWage[j] = 1.0; return; }
                double workerAccess = 0;
                for (int i = 0; i < z; i++) workerAccess += homePull[i] * kernel[i * z + j];
                double wPow = workerAccess > 0 ? 1.0 / (scale * workerAccess) : 1.0;
                nextWage[j] = Math.Pow(wPow, 1.0 / eps);
            });
            for (int j = 0; j < z; j++)
            {
                if (jobsPerZone[j] <= 0) continue;
                wageSum += nextWage[j] * jobsPerZone[j];
                jobSum += jobsPerZone[j];
            }
            // Normalize job-weighted mean wage to 1.0 (numeraire)
            double wageNorm = jobSum > 0 ? wageSum / jobSum : 1.0;
            for (int j = 0; j < z; j++)
            {
                double nw = nextWage[j] / wageNorm;
                double rel = Math.Abs(nw - wage[j]) / Math.Max(1e-6, wage[j]);
                if (rel > maxWageRel) maxWageRel = rel;
                wage[j] = 0.5 * wage[j] + 0.5 * nw;
            }

            if (maxRentRel < 1e-4 && maxWageRel < 1e-4 && iter >= 5) break;
        }

        // Final exact OD matrix and diagnostics
        for (int i = 0; i < z; i++)
            homePull[i] = homesPerZone[i] * Math.Pow(amenity[i], eps) * Math.Pow(rent[i], -betaR);
        for (int j = 0; j < z; j++)
            jobPull[j] = jobsPerZone[j] * Math.Pow(wage[j], eps);

        var od = new double[z * z];
        double rawSum = 0;
        for (int i = 0; i < z; i++)
        {
            int row = i * z;
            double hpI = homePull[i];
            for (int j = 0; j < z; j++)
            {
                double v = hpI * jobPull[j] * kernel[row + j];
                od[row + j] = v;
                rawSum += v;
            }
        }
        double odScale = rawSum > 0 ? workersTarget / rawSum : 0;
        var workersHoused = new double[z];
        var jobsFilled = new double[z];
        for (int i = 0; i < z; i++)
        {
            int row = i * z;
            double phi = 0;
            for (int j = 0; j < z; j++)
            {
                od[row + j] *= odScale;
                workersHoused[i] += od[row + j];
                jobsFilled[j] += od[row + j];
                phi += kernel[row + j] * jobPull[j];
            }
            access[i] = phi;
            double ratio = hp.RentFloor / Math.Max(1.0, rent[i]);
            occ[i] = 1.0 / (1.0 + Math.Pow(ratio, 4.0));
            wph[i] = homesPerZone[i] * occ[i] > 0 ? workersHoused[i] / (homesPerZone[i] * occ[i]) : 0;
        }

        double welfare = 0;
        double odTotal = 0;
        for (int i = 0; i < z; i++)
        {
            double homeU = Math.Log(Math.Max(1e-6, amenity[i])) - hp.HousingShareAlpha * Math.Log(Math.Max(1.0, rent[i]));
            int row = i * z;
            for (int j = 0; j < z; j++)
            {
                double flow = od[row + j];
                if (flow <= 0) continue;
                double imp = impedance[row + j];
                if (!double.IsFinite(imp)) continue;
                double u = homeU + Math.Log(Math.Max(1e-6, wage[j])) - imp / eps;
                welfare += flow * u;
                odTotal += flow;
            }
        }
        welfare = odTotal > 0 ? welfare / odTotal : 0;
        sw.Stop();
        return new MarketEquilibrium(rent, wage, occ, wph, workersHoused, jobsFilled, od, access, welfare, iter, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Residual-land-value developer decision for a site, given local monthly rent per room ($/room/mo),
    /// zoning max/min density (dwellings/ha), and optional existing building value + demolition cost.
    /// </summary>
    public static DevDecision EvaluateSite(
        double monthlyRentPerRoom,
        double maxDuPerHa,
        double minDuPerHa,
        double existingAnnualNetIncomePerHa,
        double demolitionCostPerHa,
        double capRate = 0.055,
        double vacantLandReservePerHa = 400_000, double constructionMultiplier = 1)
    {
        double existingValuePerHa = existingAnnualNetIncomePerHa / capRate;
        double hurdle = existingValuePerHa > 0 ? existingValuePerHa + demolitionCostPerHa : vacantLandReservePerHa;

        BuildingTypology? bestUnconstrained = null;
        double bestUnconstrainedRlv = double.NegativeInfinity;
        BuildingTypology? bestPermitted = null;
        double bestPermittedRlv = double.NegativeInfinity;

        foreach (var t in Typologies)
        {
            double roomsPerHa = t.DwellingsPerHa * t.RoomsPerDwelling;
            double annualNoi = roomsPerHa * Math.Max(0, 12.0 * monthlyRentPerRoom - t.AnnualOpExPerRoom);
            double grossValue = annualNoi / capRate;
            double buildCost = roomsPerHa * t.BuildCostPerRoom * constructionMultiplier;
            double rlv = grossValue - buildCost;

            if (rlv > bestUnconstrainedRlv)
            {
                bestUnconstrainedRlv = rlv;
                bestUnconstrained = t;
            }
            if (t.DwellingsPerHa <= maxDuPerHa && t.DwellingsPerHa >= minDuPerHa && rlv > bestPermittedRlv)
            {
                bestPermittedRlv = rlv;
                bestPermitted = t;
            }
        }

        double preferredDu = bestUnconstrainedRlv > vacantLandReservePerHa ? bestUnconstrained!.DwellingsPerHa : 0;

        if (bestPermitted != null && bestPermittedRlv > hurdle)
        {
            string action = existingValuePerHa > 0 ? "Redevelop" : "Build";
            return new(action, bestPermitted.Name, bestPermittedRlv, existingValuePerHa, preferredDu,
                $"RLV ${bestPermittedRlv / 1e6:F2}M/ha clears hurdle ${hurdle / 1e6:F2}M/ha");
        }

        // Diagnose why the developer waited (directly matching block-composition.md).
        string reason;
        if (bestUnconstrainedRlv <= vacantLandReservePerHa)
            reason = $"Weak demand: rent ${monthlyRentPerRoom:F0}/rm/mo cannot cover construction cost (best RLV ${bestUnconstrainedRlv / 1e6:F2}M/ha)";
        else if (bestPermitted == null || bestPermittedRlv <= vacantLandReservePerHa)
            reason = $"Binding zoning ({minDuPerHa:F0}-{maxDuPerHa:F0} du/ha): site prefers {bestUnconstrained!.Name} ({bestUnconstrained.DwellingsPerHa:F0} du/ha)";
        else if (existingValuePerHa > 0)
            reason = $"Redevelopment too costly: new RLV ${bestPermittedRlv / 1e6:F2}M/ha <= existing ${existingValuePerHa / 1e6:F2}M + demo ${demolitionCostPerHa / 1e6:F2}M/ha";
        else
            reason = $"Below land reserve: RLV ${bestPermittedRlv / 1e6:F2}M/ha";

        return new("Wait", bestPermitted?.Name ?? "None", bestPermittedRlv, existingValuePerHa, preferredDu, reason);
    }

    // Use sampled sea-level terrain anywhere on the map.
    public static double[] ComputeCoastDistanceKm(Zone[] zones, CityDocument city)
    {
        var alt = city.HalfBlockAltitudes;
        var oceanPts = new List<(double X, double Y)>();
        if (alt != null)
        {
            for (int y = 0; y < alt.Rows; y += 2)
            for (int x = 0; x < alt.Columns; x += 2)
            {
                if (alt.Meters[y * alt.Columns + x] <= 0.5f)
                {
                    oceanPts.Add((x * (double)alt.Step, y * (double)alt.Step));
                }
            }
        }

        var distKm = new double[zones.Length];
        for (int z = 0; z < zones.Length; z++)
        {
            if (oceanPts.Count == 0) { distKm[z] = 30.0; continue; }
            double zx = zones[z].CenterXCells, zy = zones[z].CenterYCells;
            double best2 = double.PositiveInfinity;
            foreach (var (ox, oy) in oceanPts)
            {
                double dx = zx - ox, dy = zy - oy;
                double d2 = dx * dx + dy * dy;
                if (d2 < best2) best2 = d2;
            }
            distKm[z] = Math.Sqrt(best2) * 3.0 / 1000.0;
        }
        return distKm;
    }

}
