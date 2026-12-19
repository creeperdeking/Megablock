using System.Diagnostics;

namespace Megablock.Sim;

public enum TravelMode : byte
{
    Walk = 0,
    Bike = 1,
    Car = 2,
    Bus = 3,
    UrbanRail = 4,
    CommuterRail = 5,
}

public sealed record MultiModeParams(
    bool EnableWalk = true,
    bool EnableBike = true,
    bool EnableCar = true,
    bool EnableBus = true,
    bool EnableUrbanRail = true,
    bool EnableCommuterRail = true,
    // Mode-specific Marchetti comfort tolerances (minutes per 1.0 unit of generalized disutility)
    double TauWalk = 6.5,
    double TauWalkAccess = 6.5,     // transit walk-access/egress tolerance (decoupled from pure walk-commute era tau)
    double TauBike = 10.5,
    double TauCar = 15.0,
    double TauBus = 17.0,
    double TauUrbanRail = 20.0,
    double TauCommuterRail = 28.0,
    double TauWait = 9.0,           // waiting feels ~1.7x worse than riding a car
    // Mode speeds & overheads
    double WalkSpeedKmh = 5.0,
    double BikeSpeedKmh = 15.0,
    double BusSpeedFactor = 0.58,   // bus speed as fraction of arterial/surface car speed (0.85 for BRT)
    double BusWaitMin = 6.0,
    double SubwaySpeedKmh = 45.0,
    double LightRailSpeedKmh = 33.0,
    double UrbanRailWaitMin = 4.5,
    double UrbanRailStopDwellMin = 0.75,   // deceleration + boarding dwell + acceleration per station stop
    double UrbanRailStationOverheadMin = 2.5, // stairs / turnstile / platform entry+exit
    double CommuterRailSpeedKmh = 68.0,
    double CommuterRailWaitMin = 10.0,
    double CommuterRailStopDwellMin = 1.25,   // per suburban station stop
    double CommuterRailStationOverheadMin = 4.5, // concourse / platform boarding overhead
    // Mode-specific constants (ASC: baseline car = 0 when car is owned; reflects comfort, safety, reliability)
    double AscWalk = -0.35,         // convenience bonus on very short walks (no car startup/parking)
    double AscBike = 1.45,          // conditional effort/weather/traffic friction for cyclists (vs already-owned car)
    double BikeAccessShare = 0.18,  // fraction of commuters who own a bicycle & feel safe cycling on current streets
    double AscBus = 0.95,           // schedule/reliability/comfort penalty vs an already-owned car
    double AscUrbanRail = 0.65,     // transfer/schedule friction
    double AscCommuterRail = 0.95,  // infrequent timetable + feeder friction
    // Dynamic physical destination parking scarcity (no city-specific zone parameter!)
    double DestParkingCapPerKm2 = 5500.0,  // physical commuter cars/km^2 accommodated comfortably before garage/search scarcity kicks in
    double DestParkingSensitivity = 0.85,  // disutility scale per log-unit of oversubscribed parking demand
    double DowntownParkingPenalty = 0.0,   // optional extra player policy fee / congestion charge (0 in baseline LA & NYC!)
    double LogitLambda = 1.6,
    // Endogenous car ownership: P(car | o) = sigmoid(CarOwnKappa * (ln(Phi_car / Phi_noCar) - CarEraCost - HomeParkingCost * ln(1 + max(0, dens-1800)/3800)))
    double CarEraCost = 0.55,             // era-driven ownership cost net of non-commute utility (low in 2019, ~1.45 in 1925, disabled in 1860)
    double HomeParkingCost = 0.36,        // physical home/curb parking scarcity (smooth concave log — scales naturally from LA suburbs to Paris & Manhattan!)
    double CarOwnKappa = 1.45);

public sealed record RailLink(int FromZone, int ToZone, double DistMeters, double SpeedKmh, bool IsCommuter, bool IsSubway, int LineCount = 1);

public sealed record MultiModeResult(
    double[] CompositeImpedance,    // Z x Z dimensionless G_eff(o, d) passed to HousingMarket
    double[][] ModeShares,          // [6][Z * Z] probability of each mode per OD pair
    double[][] ModeDoorMin,         // [6][Z * Z] actual door-to-door minutes per mode
    double[] CarOwnership,          // [Z] endogenous car ownership rate [0..1] per residential zone
    double[] CarAccessGain,         // [Z] ln(Phi_car / Phi_noCar) accessibility advantage of owning a car
    double[] ModeTotalCommuters,    // total commuters per mode (filled after EvaluateSummary)
    double[] ModeMeanMin,
    double[] ModeMedianMin,
    double[] ModeMeanDistKm,
    double ElapsedMs,
    float[]? NoCarOdFrac = null,
    float[]? NoCarBikeOdShare = null);

public static partial class MultiMode
{
    public const int ModeCount = 6;

    public static double ZoneBuiltDensity(Zone z)
    {
        double areaKm2 = Math.Max(0.59, z.BlockCount * 0.768 * 0.768);
        return (z.Residents + z.Jobs) / areaKm2;
    }

    public static double DensitySurfaceSpeedKmh(double baseSpeedKmh, double builtDensPerKm2)
        => Math.Clamp(baseSpeedKmh * Math.Pow(6500.0 / Math.Max(400.0, builtDensPerKm2), 0.22), 17.0, 42.0);

    public static double DensityArterialSpeedKmh(double baseArtKmh, double builtDensPerKm2)
        => Math.Clamp(baseArtKmh * Math.Pow(6500.0 / Math.Max(500.0, builtDensPerKm2), 0.16), 30.0, 72.0);

    public static double DensityHighwaySpeedKmh(double baseHwKmh, double builtDensPerKm2)
        => Math.Clamp(baseHwKmh * Math.Pow(6500.0 / Math.Max(500.0, builtDensPerKm2), 0.06), 86.0, 114.0);

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);

    /// <summary>
    /// Computes all-pairs generalized disutility, mode shares, and composite multi-mode impedance across all 6 modes.
    /// </summary>
    public static double[] ComputeDestCarArrivals(Zone[] zones, double[] commuteOd, double[] carShares)
    {
        int z = zones.Length;
        var arrivals = new double[z];
        for (int o = 0; o < z; o++)
        {
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double c = commuteOd[row + d];
                if (c > 0) arrivals[d] += c * carShares[row + d];
            }
        }
        return arrivals;
    }

    public static MultiModeResult Compute(
        Zone[] zones,
        double[] carRoadTimeSec,        // Z x Z congested car driving time (excl. terminal time)
        double[] carRoadDistMeters,     // Z x Z car road distance
        double[] surfaceOnlyTimeSec,    // Z x Z arterial+local driving time (for Bus)
        double[] surfaceOnlyDistMeters, // Z x Z surface distance (for Walk/Bike/Bus)
        List<RailLink> urbanLinks,
        List<RailLink> commuterLinks,
        bool[] hasUrbanStation,
        bool[] hasCommuterStation,
        NetworkParams np,
        MultiModeParams mp,
        double[]? destCarArrivals = null)
    {
        var sw = Stopwatch.StartNew();
        int z = zones.Length;

        // 1. All-pairs in-vehicle rail travel times via parallel Dijkstra (including mesh-independent per-stop dwell times!)
        var urbanRailMin = mp.EnableUrbanRail ? AllPairsRailMinutes(zones, urbanLinks, isCommuter: false, mp) : null;
        var commRailMin = mp.EnableCommuterRail ? AllPairsRailMinutes(zones, commuterLinks, isCommuter: true, mp) : null;

        // Precompute each zone's nearest station (for UrbanRail and CommuterRail) and station access times
        var nearUrbanStation = new int[z];
        var urbanAccessWalkMin = new double[z];
        var nearCommStation = new int[z];
        var commAccessCarMin = new double[z];    // origin access for car owners (Park-and-Ride, walk, or bus)
        var commAccessNoCarMin = new double[z];  // origin access for car-free households (walk or feeder bus)
        var commEgressWalkMin = new double[z];   // destination egress (walk or local feeder bus)

        // Precompute per-station trunk line counts from merged RailLinks (Rail Mohring Effect!)
        var urbanLines = new int[z];
        var commLines = new int[z];
        for (int i = 0; i < z; i++)
        {
            urbanLines[i] = hasUrbanStation[i] ? 1 : 0;
            commLines[i] = hasCommuterStation[i] ? 1 : 0;
        }
        foreach (var l in urbanLinks)
        {
            int lc = Math.Max(1, l.LineCount);
            if (lc > urbanLines[l.FromZone]) urbanLines[l.FromZone] = lc;
            if (lc > urbanLines[l.ToZone]) urbanLines[l.ToZone] = lc;
        }
        foreach (var l in commuterLinks)
        {
            int lc = Math.Max(1, l.LineCount);
            if (lc > commLines[l.FromZone]) commLines[l.FromZone] = lc;
            if (lc > commLines[l.ToZone]) commLines[l.ToZone] = lc;
        }

        var parkingPenalty = new double[z];
        var homeParkingCost = new double[z];
        var builtDensArr = new double[z];
        var zoneSurfSpeed = new double[z];
        var busWalkEndMin = new double[z];
        for (int i = 0; i < z; i++)
        {
            double areaKm2 = Math.Max(0.59, zones[i].BlockCount * 0.768 * 0.768);
            double jobDens = zones[i].Jobs / areaKm2;
            double builtDens = (zones[i].Jobs + zones[i].Residents) / areaKm2;
            builtDensArr[i] = builtDens;
            zoneSurfSpeed[i] = DensitySurfaceSpeedKmh(np.SurfaceSpeedKmh, builtDens);
            // Bus Mohring stop spacing: dense cores have frequent grid routes (1.8-3m walk), sparse sprawl much wider (8-12m)
            busWalkEndMin[i] = Math.Clamp(2.75 * Math.Pow(7000.0 / Math.Max(150.0, builtDens), 0.30), 1.8, 12.0);
            double localBusWait = Math.Clamp(mp.BusWaitMin * Math.Pow(7000.0 / Math.Max(100.0, builtDens), 0.50), 3.0, 45.0);

            // Dynamic physical destination parking scarcity:
            //  1) As building density rises (e.g. Midtown Manhattan / City of London), buildings cover the land so available
            //     surface/garage parking capacity per km^2 shrinks: cap(i) = BaseCap / (1 + builtDens / 40,000).
            //  2) When arriving commuter cars exceed capacity, search time + garage scarcity climbs steeper than log!
            double effParkCapKm2 = mp.DestParkingCapPerKm2 / (1.0 + builtDens / 40_000.0);
            double arrivalsKm2 = destCarArrivals != null ? destCarArrivals[i] / areaKm2 : (0.55 * jobDens);
            double parkLoad = arrivalsKm2 / Math.Max(400.0, effParkCapKm2);
            double over = Math.Max(0.0, parkLoad - 0.65);
            double physicalScarcity = mp.DestParkingSensitivity * (Math.Log(1.0 + over) + 0.24 * Math.Pow(Math.Min(over, 60.0), 0.72));
            double policyFee = mp.DowntownParkingPenalty * Math.Min(3.0, Math.Max(0.0, (jobDens - 4000.0) / 10000.0));
            parkingPenalty[i] = physicalScarcity + policyFee;

            // Physical home/curb parking scarcity: gentle log in suburbs/mid-density, steeper above ~12k/km^2 where street parking saturates!
            double competingDens = (zones[i].Residents + 0.35 * zones[i].Jobs) / areaKm2;
            double baseHomePark = mp.HomeParkingCost * Math.Log(1.0 + Math.Max(0.0, competingDens - 1800.0) / 3800.0);
            double denseHomeSurcharge = 0.22 * Math.Pow(Math.Max(0.0, (competingDens - 12_000.0) / 16_000.0), 0.85);
            homeParkingCost[i] = baseHomePark + denseHomeSurcharge;

            // Nearest UrbanRail station
            int bestU = -1;
            double bestUDist = double.PositiveInfinity;
            for (int s = 0; s < z; s++)
            {
                if (!hasUrbanStation[s]) continue;
                double dM = s == i ? zones[i].IntraDistanceMeters * 0.55
                    : Hypot(zones[i].CenterXCells - zones[s].CenterXCells, zones[i].CenterYCells - zones[s].CenterYCells) * 3.0 * 1.2 + zones[i].IntraDistanceMeters * 0.35;
                if (dM < bestUDist) { bestUDist = dM; bestU = s; }
            }
            nearUrbanStation[i] = bestU;
            // Access to metro: walk if close, or density-scaled feeder bus (Mohring) if > 1.2 km
            double walkU = bestUDist / 1000.0 / mp.WalkSpeedKmh * 60.0;
            double feederU = mp.EnableBus ? (bestUDist / 1000.0 / 16.0 * 60.0 + 0.65 * localBusWait) : double.PositiveInfinity;
            urbanAccessWalkMin[i] = bestU >= 0 && bestUDist < 10_000.0 ? Math.Min(walkU, feederU) : double.PositiveInfinity;

            // Nearest CommuterRail station
            int bestC = -1;
            double bestCDist = double.PositiveInfinity;
            for (int s = 0; s < z; s++)
            {
                if (!hasCommuterStation[s]) continue;
                double dM = s == i ? zones[i].IntraDistanceMeters * 0.65
                    : Hypot(zones[i].CenterXCells - zones[s].CenterXCells, zones[i].CenterYCells - zones[s].CenterYCells) * 3.0 * 1.2 + zones[i].IntraDistanceMeters * 0.4;
                if (dM < bestCDist) { bestCDist = dM; bestC = s; }
            }
            nearCommStation[i] = bestC;
            double walkC = bestCDist / 1000.0 / mp.WalkSpeedKmh * 60.0;
            double pnrC = mp.EnableCar ? (bestCDist / 1000.0 / 28.0 * 60.0 + 4.0) : double.PositiveInfinity;
            double busC = mp.EnableBus ? (bestCDist / 1000.0 / 16.0 * 60.0 + 0.75 * localBusWait) : double.PositiveInfinity;
            commAccessCarMin[i] = bestC >= 0 && bestCDist < 18_000.0 ? Math.Min(walkC, Math.Min(pnrC, busC)) : double.PositiveInfinity;
            commAccessNoCarMin[i] = bestC >= 0 && bestCDist < 10_000.0 ? Math.Min(walkC, busC) : double.PositiveInfinity;
            commEgressWalkMin[i] = bestC >= 0 && bestCDist < 10_000.0 ? Math.Min(walkC, busC) : double.PositiveInfinity;
        }

        var composite = new double[z * z];
        var shares = new double[ModeCount][];
        var doorMin = new double[ModeCount][];
        for (int m = 0; m < ModeCount; m++)
        {
            shares[m] = new double[z * z];
            doorMin[m] = new double[z * z];
        }
        var carOwnership = new double[z];
        var carAccessGain = new double[z];
        var noCarOdFrac = new float[z * z];
        var noCarBikeOdShare = new float[z * z];

        double lam = mp.LogitLambda;
        double bikeAccess = mp.EnableBike ? Math.Clamp(mp.BikeAccessShare, 0.0, 1.0) : 0.0;
        double carTermMin = (2.0 * np.ZoneAccessSeconds) / 60.0;

        // 2-segment choice-set logit: fraction bikeAccess has Bike in its choice set;
        // remaining (1 - bikeAccess) cannot/will not cycle (no bicycle, safety barrier, etc.).
        static void LogitBundle(ReadOnlySpan<double> g, bool allowCar, double bikeAccess, double lam, out double gComp, Span<double> outShares)
        {
            const int bikeIdx = (int)TravelMode.Bike;
            const int carIdx = (int)TravelMode.Car;
            double gBike = bikeAccess > 0.0 ? g[bikeIdx] : double.PositiveInfinity;
            bool hasBike = double.IsFinite(gBike);

            // 1. Compute non-bike bundle (always needed when bikeAccess < 1, and reused for with-bike!)
            double minNoBike = double.PositiveInfinity;
            for (int m = 0; m < ModeCount; m++)
            {
                if (m == bikeIdx) continue;
                if (!allowCar && m == carIdx) continue;
                if (g[m] < minNoBike) minNoBike = g[m];
            }

            if (!double.IsFinite(minNoBike))
            {
                outShares.Clear();
                if (hasBike)
                {
                    gComp = gBike;
                    outShares[bikeIdx] = 1.0;
                }
                else
                {
                    gComp = double.PositiveInfinity;
                }
                return;
            }

            double sumNoBike = 0;
            for (int m = 0; m < ModeCount; m++)
            {
                if (m == bikeIdx || (!allowCar && m == carIdx)) { outShares[m] = 0; continue; }
                if (double.IsFinite(g[m]))
                {
                    double v = Math.Exp(-lam * (g[m] - minNoBike));
                    outShares[m] = v;
                    sumNoBike += v;
                }
                else outShares[m] = 0;
            }
            double gNoBike = minNoBike - Math.Log(sumNoBike) / lam;

            if (!hasBike)
            {
                gComp = gNoBike;
                double inv = 1.0 / sumNoBike;
                for (int m = 0; m < ModeCount; m++) outShares[m] *= inv;
                return;
            }

            // 2. Add Bike for the bikeAccess segment without recomputing other exponentials
            double minAll = Math.Min(minNoBike, gBike);
            double sNo = minNoBike > minAll ? Math.Exp(-lam * (minNoBike - minAll)) : 1.0;
            double wBike = gBike > minAll ? Math.Exp(-lam * (gBike - minAll)) : 1.0;
            double sumAll = sumNoBike * sNo + wBike;
            double gWithBike = minAll - Math.Log(sumAll) / lam;

            // 3. Mix the two commuter segments (expected log-sum surplus + exact segment shares)
            gComp = bikeAccess * gWithBike + (1.0 - bikeAccess) * gNoBike;
            double invNo = (1.0 - bikeAccess) / sumNoBike;
            double invAll = bikeAccess / sumAll;
            double otherMult = invNo + sNo * invAll;
            for (int m = 0; m < ModeCount; m++)
            {
                if (m == bikeIdx) outShares[m] = wBike * invAll;
                else outShares[m] *= otherMult;
            }
        }

        Parallel.For(0, z, o =>
        {
            double intraM = zones[o].IntraDistanceMeters;
            double intraSurfMin = intraM * 3.6 / np.SurfaceSpeedKmh / 60.0;
            int row = o * z;
            int uOrig = nearUrbanStation[o];
            int cOrig = nearCommStation[o];
            double uAccO = urbanAccessWalkMin[o];
            double cAccCarO = commAccessCarMin[o];
            double cAccNoCarO = commAccessNoCarMin[o];

            // Row scratchbuffers for the two household types (with-car vs car-free)
            var gCarRow = new double[z];
            var gNoCarRow = new double[z];
            var shCarRow = new double[ModeCount * z];
            var shNoCarRow = new double[ModeCount * z];
            var tDoorRow = new double[ModeCount * z];

            Span<double> g = stackalloc double[ModeCount];
            Span<double> gNoCar = stackalloc double[ModeCount];
            Span<double> tDoor = stackalloc double[ModeCount];
            Span<double> tmpShCar = stackalloc double[ModeCount];
            Span<double> tmpShNoCar = stackalloc double[ModeCount];
            Span<double> shCarAcc = stackalloc double[ModeCount];
            Span<double> shNoCarAcc = stackalloc double[ModeCount];
            Span<double> tAcc = stackalloc double[ModeCount];
            Span<double> wAcc = stackalloc double[ModeCount];

            double phiCar = 0.0;
            double phiNoCar = 0.0;

            for (int d = 0; d < z; d++)
            {
                int idx = row + d;
                double jobsD = Math.Max(0.0, zones[d].Jobs);

                if (o == d)
                {
                    // 3-point intra-zone distance quadrature (same-block ~0.4km, nearby ~1.2km, cross-zone ~2.5km)
                    ReadOnlySpan<double> dMult = [0.22, 0.75, 1.45];
                    ReadOnlySpan<double> dWeight = [0.30, 0.42, 0.28];
                    double kCarSum = 0, kNoCarSum = 0;
                    shCarAcc.Clear();
                    shNoCarAcc.Clear();
                    tAcc.Clear();
                    wAcc.Clear();

                    for (int q = 0; q < 3; q++)
                    {
                        double subM = Math.Max(250.0, intraM * dMult[q]);
                        double subCarMin = subM * 3.6 / zoneSurfSpeed[o] / 60.0;
                        for (int m = 0; m < ModeCount; m++) { g[m] = double.PositiveInfinity; tDoor[m] = double.PositiveInfinity; }
                        if (mp.EnableWalk)
                        {
                            double tW = subM / 1000.0 / mp.WalkSpeedKmh * 60.0;
                            tDoor[0] = tW;
                            g[0] = tW / mp.TauWalk + mp.AscWalk;
                        }
                        if (mp.EnableBike)
                        {
                            double tB = subM / 1000.0 / mp.BikeSpeedKmh * 60.0 + 1.5;
                            tDoor[1] = tB;
                            g[1] = tB / mp.TauBike + mp.AscBike;
                        }
                        if (mp.EnableCar)
                        {
                            double tC = subCarMin + carTermMin;
                            tDoor[2] = tC;
                            g[2] = tC / mp.TauCar + parkingPenalty[d];
                        }
                        if (mp.EnableBus)
                        {
                            double inVeh = subCarMin / mp.BusSpeedFactor;
                            double bWalk = 2.0 * busWalkEndMin[o];
                            double bWait = Math.Clamp(mp.BusWaitMin * Math.Pow(7000.0 / Math.Max(100.0, builtDensArr[o]), 0.50), 3.0, 45.0);
                            tDoor[3] = inVeh + bWalk + bWait;
                            g[3] = inVeh / mp.TauBus + bWalk / (mp.TauWalkAccess * 1.25) + bWait / mp.TauWait + mp.AscBus;
                        }

                        LogitBundle(g, allowCar: mp.EnableCar, bikeAccess, lam, out double gcq, tmpShCar);
                        LogitBundle(g, allowCar: false, bikeAccess, lam, out double gnq, tmpShNoCar);

                        double kcq = double.IsFinite(gcq) ? dWeight[q] * Math.Exp(-gcq) : 0;
                        double knq = double.IsFinite(gnq) ? dWeight[q] * Math.Exp(-gnq) : 0;
                        kCarSum += kcq;
                        kNoCarSum += knq;

                        for (int m = 0; m < ModeCount; m++)
                        {
                            shCarAcc[m] += kcq * tmpShCar[m];
                            shNoCarAcc[m] += knq * tmpShNoCar[m];
                            double wm = kcq * tmpShCar[m] + knq * tmpShNoCar[m];
                            if (double.IsFinite(tDoor[m]) && wm > 0)
                            {
                                tAcc[m] += wm * tDoor[m];
                                wAcc[m] += wm;
                            }
                        }
                    }

                    gCarRow[d] = kCarSum > 0 ? -Math.Log(kCarSum) : double.PositiveInfinity;
                    gNoCarRow[d] = kNoCarSum > 0 ? -Math.Log(kNoCarSum) : double.PositiveInfinity;
                    phiCar += jobsD * kCarSum;
                    phiNoCar += jobsD * kNoCarSum;
                    for (int m = 0; m < ModeCount; m++)
                    {
                        shCarRow[m * z + d] = kCarSum > 0 ? shCarAcc[m] / kCarSum : 0;
                        shNoCarRow[m * z + d] = kNoCarSum > 0 ? shNoCarAcc[m] / kNoCarSum : 0;
                        tDoorRow[m * z + d] = wAcc[m] > 1e-12 ? tAcc[m] / wAcc[m] : double.PositiveInfinity;
                    }
                    continue;
                }

                double surfDistM = surfaceOnlyDistMeters[idx];
                double airDistM = Hypot(zones[o].CenterXCells - zones[d].CenterXCells, zones[o].CenterYCells - zones[d].CenterYCells) * 3.0;
                double walkDistM = double.IsFinite(surfDistM) ? Math.Min(surfDistM, airDistM * 1.25) : airDistM * 1.25;
                double surfRoadMin = surfaceOnlyTimeSec[idx] / 60.0;

                for (int m = 0; m < ModeCount; m++) { g[m] = double.PositiveInfinity; gNoCar[m] = double.PositiveInfinity; tDoor[m] = double.PositiveInfinity; }

                // 0. Walk
                if (mp.EnableWalk && walkDistM < 12_000.0)
                {
                    double tW = walkDistM / 1000.0 / mp.WalkSpeedKmh * 60.0;
                    tDoor[0] = tW;
                    g[0] = gNoCar[0] = tW / mp.TauWalk + mp.AscWalk;
                }

                // 1. Bike
                if (mp.EnableBike && walkDistM < 30_000.0)
                {
                    double tB = walkDistM / 1000.0 / mp.BikeSpeedKmh * 60.0 + 1.5;
                    tDoor[1] = tB;
                    g[1] = gNoCar[1] = tB / mp.TauBike + mp.AscBike;
                }

                // 2. Car
                if (mp.EnableCar)
                {
                    double driveMin = carRoadTimeSec[idx] / 60.0;
                    if (double.IsFinite(driveMin))
                    {
                        double tC = driveMin + carTermMin;
                        tDoor[2] = tC;
                        g[2] = tC / mp.TauCar + parkingPenalty[d];
                    }
                }

                // 3. Bus (Mohring Effect: headway ~ rho^-0.5, stop spacing ~ rho^-0.3 across corridor density)
                if (mp.EnableBus && double.IsFinite(surfRoadMin))
                {
                    double rhoBus = Math.Sqrt(Math.Max(50.0, builtDensArr[o]) * Math.Max(50.0, builtDensArr[d]));
                    double inVeh = surfRoadMin / mp.BusSpeedFactor;
                    double walkAccess = busWalkEndMin[o] + busWalkEndMin[d];
                    double wait = Math.Clamp(mp.BusWaitMin * Math.Pow(7000.0 / Math.Max(100.0, rhoBus), 0.50), 3.0, 45.0);
                    tDoor[3] = inVeh + walkAccess + wait;
                    g[3] = gNoCar[3] = inVeh / mp.TauBus + walkAccess / (mp.TauWalkAccess * 1.25) + wait / mp.TauWait + mp.AscBus;
                }

                // 4. Urban Rail (Trunk frequency stacking from shared LineCount + corridor density!)
                if (mp.EnableUrbanRail && urbanRailMin != null && uOrig >= 0 && nearUrbanStation[d] >= 0 && uOrig != nearUrbanStation[d])
                {
                    int uDest = nearUrbanStation[d];
                    double inVeh = urbanRailMin[uOrig * z + uDest];
                    double accEgr = uAccO + urbanAccessWalkMin[d] + mp.UrbanRailStationOverheadMin;
                    if (double.IsFinite(inVeh) && double.IsFinite(accEgr))
                    {
                        int sharedU = Math.Max(1, Math.Min(urbanLines[uOrig], urbanLines[uDest]));
                        double rhoU = Math.Clamp(0.5 * (builtDensArr[uOrig] + builtDensArr[uDest]), 1500.0, 35_000.0);
                        double wait = Math.Clamp(mp.UrbanRailWaitMin * Math.Pow(sharedU, -0.45) * Math.Pow(7000.0 / rhoU, 0.15), 2.0, 9.0);
                        tDoor[4] = inVeh + accEgr + wait;
                        g[4] = gNoCar[4] = inVeh / mp.TauUrbanRail + accEgr / (mp.TauWalkAccess * 1.35) + wait / mp.TauWait + mp.AscUrbanRail;
                    }
                }

                // 5. Commuter Rail (Trunk frequency stacking from shared LineCount + corridor density!)
                if (mp.EnableCommuterRail && commRailMin != null && cOrig >= 0 && nearCommStation[d] >= 0 && cOrig != nearCommStation[d])
                {
                    int cDest = nearCommStation[d];
                    double inVeh = commRailMin[cOrig * z + cDest];
                    double egr = commEgressWalkMin[d] + mp.CommuterRailStationOverheadMin * 0.5;
                    if (double.IsFinite(inVeh) && double.IsFinite(egr))
                    {
                        int sharedC = Math.Max(1, Math.Min(commLines[cOrig], commLines[cDest]));
                        double rhoC = Math.Clamp(0.5 * (builtDensArr[cOrig] + builtDensArr[cDest]), 1200.0, 30_000.0);
                        double wait = Math.Clamp(mp.CommuterRailWaitMin * Math.Pow(sharedC, -0.42) * Math.Pow(7000.0 / rhoC, 0.18), 4.0, 20.0);
                        double accOverhead = mp.CommuterRailStationOverheadMin * 0.5;
                        if (double.IsFinite(cAccCarO))
                        {
                            double accC = cAccCarO + accOverhead;
                            tDoor[5] = inVeh + accC + egr + wait;
                            g[5] = inVeh / mp.TauCommuterRail + accC / 14.0 + egr / (mp.TauWalkAccess * 1.35) + wait / (mp.TauWait * 1.25) + mp.AscCommuterRail;
                        }
                        if (double.IsFinite(cAccNoCarO))
                        {
                            double accN = cAccNoCarO + accOverhead;
                            if (!double.IsFinite(tDoor[5])) tDoor[5] = inVeh + accN + egr + wait;
                            gNoCar[5] = inVeh / mp.TauCommuterRail + accN / (mp.TauWalkAccess * 1.35) + egr / (mp.TauWalkAccess * 1.35) + wait / (mp.TauWait * 1.25) + mp.AscCommuterRail;
                        }
                    }
                }

                LogitBundle(g, allowCar: mp.EnableCar, bikeAccess, lam, out double gc, tmpShCar);
                LogitBundle(gNoCar, allowCar: false, bikeAccess, lam, out double gn, tmpShNoCar);

                gCarRow[d] = gc;
                gNoCarRow[d] = gn;
                if (double.IsFinite(gc)) phiCar += jobsD * Math.Exp(-gc);
                if (double.IsFinite(gn)) phiNoCar += jobsD * Math.Exp(-gn);
                for (int m = 0; m < ModeCount; m++)
                {
                    shCarRow[m * z + d] = tmpShCar[m];
                    shNoCarRow[m * z + d] = tmpShNoCar[m];
                    tDoorRow[m * z + d] = tDoor[m];
                }
            }

            // Endogenous car ownership decision at origin zone o:
            // Compare job-accessibility gain ln(Phi_car / Phi_noCar) against era car cost + home parking friction.
            double pCar;
            double gain = 0.0;
            double costCar = mp.CarEraCost + homeParkingCost[o];
            double lnPhiEff;

            if (!mp.EnableCar || phiCar <= 1e-12)
            {
                pCar = 0.0;
                lnPhiEff = phiNoCar > 1e-12 ? Math.Log(phiNoCar) : double.NegativeInfinity;
            }
            else if (phiNoCar <= 1e-12)
            {
                pCar = 1.0;
                gain = 6.0;
                lnPhiEff = Math.Log(phiCar) - costCar;
            }
            else
            {
                gain = Math.Max(0.0, Math.Log(phiCar / phiNoCar));
                double x = mp.CarOwnKappa * (gain - costCar);
                pCar = x >= 0 ? 1.0 / (1.0 + Math.Exp(-x)) : Math.Exp(x) / (1.0 + Math.Exp(x));
                // Exact nested-logit inclusive value: ln(Phi_noCar) + (1/kappa) * ln(1 + exp(kappa * (gain - costCar)))
                double log1pExp = x > 30.0 ? x : (x < -30.0 ? 0.0 : Math.Log(1.0 + Math.Exp(x)));
                lnPhiEff = Math.Log(phiNoCar) + log1pExp / mp.CarOwnKappa;
            }

            carOwnership[o] = pCar;
            carAccessGain[o] = gain;

            // Combine car-owning & car-free destination/mode kernels so car-free workers genuinely sort
            // into walkable & transit-accessible jobs while car owners spread across highways.
            double phiEff = double.IsFinite(lnPhiEff) ? Math.Exp(lnPhiEff) : 0.0;
            double invPhiCar = phiCar > 1e-12 ? 1.0 / phiCar : 0.0;
            double invPhiNoCar = phiNoCar > 1e-12 ? 1.0 / phiNoCar : 0.0;

            for (int d = 0; d < z; d++)
            {
                int idx = row + d;
                double wCar = (pCar > 0 && double.IsFinite(gCarRow[d])) ? pCar * Math.Exp(-gCarRow[d]) * invPhiCar : 0.0;
                double wNoCar = (pCar < 1.0 && double.IsFinite(gNoCarRow[d])) ? (1.0 - pCar) * Math.Exp(-gNoCarRow[d]) * invPhiNoCar : 0.0;
                double wTot = wCar + wNoCar;
                if (wTot <= 1e-30 || phiEff <= 0)
                {
                    composite[idx] = double.PositiveInfinity;
                    continue;
                }

                composite[idx] = -Math.Log(phiEff * wTot);
                double fCar = wCar / wTot;
                double fNoCar = 1.0 - fCar;
                noCarOdFrac[idx] = (float)fNoCar;
                noCarBikeOdShare[idx] = (float)shNoCarRow[(int)TravelMode.Bike * z + d];
                for (int m = 0; m < ModeCount; m++)
                {
                    shares[m][idx] = fCar * shCarRow[m * z + d] + fNoCar * shNoCarRow[m * z + d];
                    doorMin[m][idx] = tDoorRow[m * z + d];
                }
            }
        });

        sw.Stop();
        return new MultiModeResult(
            composite, shares, doorMin, carOwnership, carAccessGain,
            new double[ModeCount], new double[ModeCount], new double[ModeCount], new double[ModeCount],
            sw.Elapsed.TotalMilliseconds, noCarOdFrac, noCarBikeOdShare);
    }

    public static double ComputeCarFreeBikePct(MultiModeResult mm, double[] commuteOd)
    {
        if (mm.NoCarOdFrac == null || mm.NoCarBikeOdShare == null) return 0.0;
        double noCarTot = 0.0, noCarBike = 0.0;
        for (int k = 0; k < commuteOd.Length; k++)
        {
            double trips = commuteOd[k];
            if (trips <= 0) continue;
            double nc = trips * mm.NoCarOdFrac[k];
            noCarTot += nc;
            noCarBike += nc * mm.NoCarBikeOdShare[k];
        }
        return noCarTot > 0 ? 100.0 * noCarBike / noCarTot : 0.0;
    }

    public static void SummarizeModes(
        MultiModeResult mm,
        Zone[] zones,
        double[] commuteOd,
        double[] carRoadDistMeters,
        double[] surfaceOnlyDistMeters)
    {
        int z = zones.Length;
        var lists = new List<(double Min, double W)>[ModeCount];
        var distSums = new double[ModeCount];
        var timeSums = new double[ModeCount];
        var totals = new double[ModeCount];
        for (int m = 0; m < ModeCount; m++) lists[m] = new List<(double, double)>(z * 10);

        for (int o = 0; o < z; o++)
        {
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double trips = commuteOd[row + d];
                if (trips <= 0) continue;
                double dCarKm = (o == d ? zones[o].IntraDistanceMeters : carRoadDistMeters[row + d]) / 1000.0;
                double dSurfKm = (o == d ? zones[o].IntraDistanceMeters : surfaceOnlyDistMeters[row + d]) / 1000.0;
                double dAirKm = o == d ? zones[o].IntraDistanceMeters / 1000.0
                    : Hypot(zones[o].CenterXCells - zones[d].CenterXCells, zones[o].CenterYCells - zones[d].CenterYCells) * 3.0 / 1000.0;

                for (int m = 0; m < ModeCount; m++)
                {
                    double sh = mm.ModeShares[m][row + d];
                    if (sh <= 1e-6) continue;
                    double w = trips * sh;
                    double t = mm.ModeDoorMin[m][row + d];
                    if (!double.IsFinite(t)) continue;
                    double dk = m == (int)TravelMode.Car ? dCarKm : (m <= 1 ? Math.Min(dSurfKm, dAirKm * 1.25) : dAirKm * 1.15);
                    totals[m] += w;
                    timeSums[m] += w * t;
                    distSums[m] += w * dk;
                    if (w >= 0.5) lists[m].Add((t, w));
                }
            }
        }

        for (int m = 0; m < ModeCount; m++)
        {
            mm.ModeTotalCommuters[m] = totals[m];
            mm.ModeMeanMin[m] = totals[m] > 0 ? timeSums[m] / totals[m] : 0;
            mm.ModeMeanDistKm[m] = totals[m] > 0 ? distSums[m] / totals[m] : 0;
            lists[m].Sort((a, b) => a.Min.CompareTo(b.Min));
            double acc = 0, target = lists[m].Sum(x => x.W) * 0.5;
            double med = 0;
            foreach (var (min, w) in lists[m])
            {
                acc += w;
                if (acc >= target) { med = min; break; }
            }
            mm.ModeMedianMin[m] = med;
        }
    }

    private static double[] AllPairsRailMinutes(Zone[] zones, List<RailLink> links, bool isCommuter, MultiModeParams mp)
    {
        int z = zones.Length;
        var zoneDens = new double[z];
        for (int i = 0; i < z; i++)
        {
            double areaKm2 = Math.Max(0.59, zones[i].BlockCount * 0.768 * 0.768);
            zoneDens[i] = (zones[i].Residents + zones[i].Jobs) / areaKm2;
        }

        var adj = new List<(int To, double Min)>[z];
        for (int i = 0; i < z; i++) adj[i] = new List<(int, double)>(4);
        foreach (var l in links)
        {
            double runMin = (l.DistMeters / 1000.0) / l.SpeedKmh * 60.0;
            // Mesh-independent per-stop dwell: dense urban cores have tighter stop spacing (~800m -> ~26 km/h NYC/Paris metro),
            // sparser suburban lines have wider stop spacing (~1.8km -> ~35 km/h LA Metro, ~3.2km -> ~47 km/h commuter rail)
            double avgDens = 0.5 * (zoneDens[l.FromZone] + zoneDens[l.ToZone]);
            double stopSpacingM;
            double dwellMin;
            if (isCommuter)
            {
                stopSpacingM = 3200.0;
                dwellMin = mp.CommuterRailStopDwellMin;
            }
            else
            {
                // Smoothly interpolates 800m (dense core >=25k/km^2) to 1800m (suburban <=3k/km^2)
                double tUrban = Math.Clamp((avgDens - 3000.0) / 22000.0, 0.0, 1.0);
                stopSpacingM = 1800.0 - 1000.0 * tUrban;
                dwellMin = mp.UrbanRailStopDwellMin;
            }
            double stops = l.DistMeters / stopSpacingM;
            double min = runMin + stops * dwellMin;
            adj[l.FromZone].Add((l.ToZone, min));
            adj[l.ToZone].Add((l.FromZone, min));
        }

        var mat = new double[z * z];
        Array.Fill(mat, double.PositiveInfinity);

        Parallel.For(0, z, src =>
        {
            if (adj[src].Count == 0) return;
            var dist = new double[z];
            Array.Fill(dist, double.PositiveInfinity);
            var pq = new PriorityQueue<int, double>();
            dist[src] = 0;
            pq.Enqueue(src, 0);
            while (pq.TryDequeue(out int u, out double du))
            {
                if (du > dist[u]) continue;
                foreach (var (v, w) in adj[u])
                {
                    double nd = du + w;
                    if (nd < dist[v]) { dist[v] = nd; pq.Enqueue(v, nd); }
                }
            }
            int row = src * z;
            for (int d = 0; d < z; d++) mat[row + d] = dist[d];
        });
        return mat;
    }
}
