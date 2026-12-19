using System.Diagnostics;
using System.Text.Json;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

internal enum GrowthPolicy
{
    HistoricalLA,
    TransitFirst,
    NoPortOrFreightRail,
}

internal sealed record GrowthSnapshot(
    int Year,
    double Residents,
    double Homes,
    double AvgRoomsPerHome,
    double AvgPeoplePerHome,
    double TotalJobs,
    double RetailJobs,
    double OfficeJobs,
    double IndJobs,
    double MeanRentRm,
    double CoreRentRm,
    double OuterRentRm,
    double MeanCommuteMin,
    double MeanCommuteKm,
    double CarOwnPct,
    double CarOwnMinPct,
    double CarSharePct,
    double TransitSharePct,
    double WalkBikeSharePct,
    double HwVmtM,
    double HwSpeedKmh,
    double AgglomWage,
    double MeanWelfare,
    double GrowthRate2YrPct,
    double[] ZoneHomes,
    double[] ZoneJobs,
    double[] ZoneOffice,
    double[] ZoneInd,
    double[] ZoneRent,
    double[] ZoneCarOwn,
    double[] ZoneTransitPct,
    int[] ZoneStation,
    double TurnMs);

internal sealed record GrowthRunResult(
    GrowthPolicy Policy,
    string Name,
    List<GrowthSnapshot> Timeline,
    List<GrowthSnapshot> KeySnapshots,
    double TotalSeconds,
    double HomesCorr2019,
    double JobsCorr2019,
    double OfficeCorr2019,
    double IndCorr2019);

/// <summary>
/// Dynamic 2-year-step metropolitan growth engine (1860 -> 2020):
/// Couples multi-mode transport + endogenous car ownership + shadow-rent housing market +
/// RLV incremental housing developers + building aging + 3-sector firms (Retail, Office, Industrial) +
/// real LA regional water/aqueduct unlocks + open-city welfare-driven migration.
/// </summary>
internal static class GrowthLoop
{
    public static GrowthRunResult Run(
        CityDocument city,
        GrowthPolicy policy,
        int targetZones = 350,
        int startYear = 1860,
        int endYear = 2020,
        bool verbose = true,
        FarmStudy? farmStudy = null)
    {
        var totalSw = Stopwatch.StartNew();
        var baseNp = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g, baseZones, _) = QuadGraphBuilder.Build(city, baseNp, targetZones, "tools/network-bench/out/la_arterials.csv");
        int z = baseZones.Length;
        var basins = Validation.AssignBasins(baseZones);
        var coastKm = HousingMarket.ComputeCoastDistanceKm(baseZones, city);

        // Identify real LA anchors in block coordinates (256x256 grid, 768m/block)
        // IMPORTANT: use highest job *density* (jobs / block), not raw zone sum, so coarse 16-block suburban leaves never beat 1-block DTLA!
        int dtlaZone = Enumerable.Range(0, z).MaxBy(i => baseZones[i].Jobs / Math.Max(1.0, baseZones[i].BlockCount));
        double dtlaX = baseZones[dtlaZone].CenterXCells / 256.0;
        double dtlaY = baseZones[dtlaZone].CenterYCells / 256.0;
        // San Pedro / Long Beach port anchor (~block 68.9, 157.2) + real LA freight gateways & intermodal rail yards
        double portX = 68.9, portY = 157.2;
        int ZoneAt(double bx, double by)
        {
            int best = 0; double bd2 = double.PositiveInfinity;
            for (int i = 0; i < z; i++)
            {
                double dx = baseZones[i].CenterXCells / 256.0 - bx, dy = baseZones[i].CenterYCells / 256.0 - by;
                double d2 = dx * dx + dy * dy;
                if (d2 < bd2) { bd2 = d2; best = i; }
            }
            return best;
        }
        double ZoneDistM(int u, int v) => Math.Max(768.0, Math.Sqrt(Math.Pow(baseZones[u].CenterXCells - baseZones[v].CenterXCells, 2) + Math.Pow(baseZones[u].CenterYCells - baseZones[v].CenterYCells, 2)) * 3.0);
        int zPort = ZoneAt(68.9, 157.2);
        int zLax = ZoneAt(76.8, 122.9);
        int zHobart = ZoneAt(100.2, 135.9);
        int zIndustry = ZoneAt(126.0, 152.0);
        int zOnt = ZoneAt(152.7, 185.1);
        int zSbYard = ZoneAt(181.1, 206.7);
        int zI15 = ZoneAt(206.6, 167.0);
        int zI10E = ZoneAt(195.0, 245.0);
        int zI5N = ZoneAt(124.7, 25.0);
        int zI5S = ZoneAt(90.0, 248.0);
        farmStudy?.Prepare(g, baseZones);

        // Precompute static physical geography per zone
        var distDtlaKm = new double[z];
        var distPortKm = new double[z];
        var netBuildableHa = new double[z];
        var realHomes2019 = new double[z];
        var realJobs2019 = new double[z];
        var realOffice2019 = new double[z];
        var realInd2019 = new double[z];

        for (int i = 0; i < z; i++)
        {
            double zx = baseZones[i].CenterXCells / 256.0;
            double zy = baseZones[i].CenterYCells / 256.0;
            distDtlaKm[i] = Math.Sqrt((zx - dtlaX) * (zx - dtlaX) + (zy - dtlaY) * (zy - dtlaY)) * 0.768;
            distPortKm[i] = Math.Sqrt((zx - portX) * (zx - portX) + (zy - portY) * (zy - portY)) * 0.768;
            // Net developable parcel hectares (~52% of gross block area after streets/parks/civic)
            netBuildableHa[i] = Math.Max(1, baseZones[i].BlockCount) * 58.9824 * 0.52;

            foreach (int bi in baseZones[i].MemberBlocks)
            {
                var b = g.Blocks[bi];
                realHomes2019[i] += b.Homes;
                realJobs2019[i] += b.Jobs;
                realOffice2019[i] += b.Office;
                realInd2019[i] += b.Industrial;
            }
        }

        // Precompute highway edge distance from DTLA for progressive 1940-1975 freeway rollout
        var edgeDistDtlaKm = new double[g.EdgeCount];
        for (int e = 0; e < g.EdgeCount; e++)
        {
            double mx = 0.5 * (g.NodeX[g.From[e]] + g.NodeX[g.To[e]]) / 256.0;
            double my = 0.5 * (g.NodeY[g.From[e]] + g.NodeY[g.To[e]]) / 256.0;
            edgeDistDtlaKm[e] = Math.Sqrt((mx - dtlaX) * (mx - dtlaX) + (my - dtlaY) * (my - dtlaY)) * 0.768;
        }

        // Preload real LA rail network links (for steam/interurban/Metro unlocks)
        var railCsv = "tools/network-bench/out/la_rail.csv";
        var (allUrbanRail, allCommRail, allHasUrban, allHasComm) = MultiMode.LoadRailNetwork(railCsv, g, baseZones, new MultiModeParams());

        // Zone adjacency within 4.5 km for organic neighborhood spillover & office agglomeration
        var nearNeighbors = new List<(int J, double Weight)>[z];
        for (int i = 0; i < z; i++)
        {
            nearNeighbors[i] = new List<(int, double)>();
            double ix = baseZones[i].CenterXCells / 256.0, iy = baseZones[i].CenterYCells / 256.0;
            for (int j = 0; j < z; j++)
            {
                double dKm = Math.Sqrt((ix - baseZones[j].CenterXCells / 256.0) * (ix - baseZones[j].CenterXCells / 256.0)
                                     + (iy - baseZones[j].CenterYCells / 256.0) * (iy - baseZones[j].CenterYCells / 256.0)) * 0.768;
                if (dKm < 6.0)
                    nearNeighbors[i].Add((j, Math.Exp(-dKm / 2.2)));
            }
        }

        // --- Dynamic City State (starts from near-empty 1860 Los Angeles Pueblo + San Pedro Harbor!) ---
        var homes = new double[z];
        var rooms = new double[z];
        var homeAge = new double[z];
        var retailJobs = new double[z];
        var officeJobs = new double[z];
        var indJobs = new double[z];
        var totalJobs = new double[z];

        // Seed ~12,000 homes / ~14,000 jobs / ~26,000 residents in 1860 around DTLA pueblo, San Pedro port & river valleys
        for (int i = 0; i < z; i++)
        {
            if (distDtlaKm[i] < 4.5)
            {
                double w = Math.Exp(-distDtlaKm[i] / 1.8);
                homes[i] = 2800.0 * w;
                officeJobs[i] = 1000.0 * w;
                retailJobs[i] = 1400.0 * w;
                indJobs[i] = 1600.0 * w;
            }
            else if (distPortKm[i] < 4.5)
            {
                double w = Math.Exp(-distPortKm[i] / 2.0);
                homes[i] = 650.0 * w;
                retailJobs[i] = 250.0 * w;
                indJobs[i] = 850.0 * w;
            }
            else if (basins[i] is 4 or 5 && distDtlaKm[i] < 45.0 && coastKm[i] < 25.0 && i % 7 == 0)
            {
                // Tiny historic mission / farming settlements (San Gabriel, Santa Ana, etc.)
                homes[i] = 180.0;
                retailJobs[i] = 80.0;
                indJobs[i] = 120.0;
            }
            homeAge[i] = 15.0;
            totalJobs[i] = retailJobs[i] + officeJobs[i] + indJobs[i];
        }

        // Normalize 1860 initial seed cleanly to exactly 12,000 homes and 14,500 jobs (~26k residents)
        double hSeedScale = 12_000.0 / Math.Max(1.0, homes.Sum());
        double jSeedScale = 14_500.0 / Math.Max(1.0, totalJobs.Sum());
        for (int i = 0; i < z; i++)
        {
            homes[i] *= hSeedScale;
            rooms[i] = homes[i] * 5.2; // 1860s detached & townhouse stock averages ~5.2 rooms/home
            retailJobs[i] *= jSeedScale;
            officeJobs[i] *= jSeedScale;
            indJobs[i] *= jSeedScale;
            totalJobs[i] = retailJobs[i] + officeJobs[i] + indJobs[i];
        }

        // Endogenous household size: large homes (Rooms/Home) + high rent-to-wage burden => larger, more crowded households!
        // Calibrated to US national reference rent ($300/rm): Midwest detached ~$280 => 2.57, LA detached ~$450 => 2.9+, Paris/Tokyo apts => 1.9-2.2
        static double EraBasePpr(int yr) =>
            yr < 1920 ? 1.28 - 0.23 * ((yr - 1860.0) / 60.0)
            : yr < 1970 ? 1.05 - 0.21 * ((yr - 1920.0) / 50.0)
            : 0.84 - 0.08 * ((yr - 1970.0) / 50.0);

        static double EndogenousPeoplePerHome(double rpu, double rentRm, double wageIndex, int yr)
        {
            double basePpr = EraBasePpr(yr);
            double rClamped = Math.Clamp(rpu, 2.0, 6.2);
            double realBurden = Math.Clamp((rentRm / Math.Max(0.5, wageIndex)) / 300.0, 0.55, 2.8);
            double pph = Math.Pow(rClamped, 0.75) * basePpr * Math.Pow(realBurden, 0.34);
            return Math.Clamp(pph, 1.35, 5.8);
        }

        double targetWorkers = totalJobs.Sum();
        var hp = new HousingParams(TasteDispersionEps: 6.0, RefRent: 415.0, RentFloor: 220.0, BaseWorkersPerHome: 1.18);
        var sp = new ShoppingParams();
        const double PeakCarVehPerCarCommuter = 0.225;

        double[]? warmEdgeFlow = null;
        double[]? warmRent = null;
        double[]? warmWage = null;
        double[]? prevCommuteOd = null;
        double[]? prevPeakCar = null;

        var timeline = new List<GrowthSnapshot>();
        var keyYears = new HashSet<int> { 1860, 1880, 1900, 1914, 1926, 1940, 1954, 1970, 1986, 2000, 2020 };
        var keySnaps = new List<GrowthSnapshot>();

        if (verbose)
        {
            Console.WriteLine($"\n=== Dynamic 2-Year Growth Simulation: {policy} ({startYear} -> {endYear}, {z} zones) ===");
            Console.WriteLine($"{"Year",4} {"Pop",8} {"Homes",8} {"Rm/H",5} {"P/H",5} {"Rent$",6} {"Comm",6} {"Km",5} {"Car%",5} {"MinC",5} {"Tr%",5} {"W+B%",5} {"HwVMT",6} {"2yGr%",6} {"ms",5}");
        }

        double prevAgglomWage = 1.0;

        for (int year = startYear; year <= endYear; year += 2)
        {
            var turnSw = Stopwatch.StartNew();

            // 1. Configure era road network, rail network, multi-mode params & zoning caps
            var (np, mp, urbanLinks, commLinks, hasUrban, hasComm, zoneMaxDu, waterCapDu) =
                ConfigureEra(year, policy, g, baseZones, basins, coastKm, distDtlaKm, distPortKm, edgeDistDtlaKm, allUrbanRail, allCommRail, allHasUrban, allHasComm);

            // 1b. Configure era Freight Gateways (Ports, Airports, Border Portals) & Freight Rail
            bool noGateways = policy == GrowthPolicy.NoPortOrFreightRail;
            static double EraRamp(int yr, int y0, int y1) => Math.Clamp((yr - y0) / (double)(y1 - y0), 0.0, 1.0);
            double portCap = noGateways ? 0.35
                : 0.40 + 1.20 * EraRamp(year, 1912, 1924) + 1.40 * EraRamp(year, 1966, 1988);
            double laxCap = noGateways ? 0.0 : 0.25 * EraRamp(year, 1944, 1950) + 0.75 * EraRamp(year, 1950, 1968);
            double ontCap = noGateways ? 0.0 : 0.30 * EraRamp(year, 1966, 1984);
            double portalScale = year < 1876 ? 0.20 : (noGateways ? 0.55 : 0.60 + 0.40 * EraRamp(year, 1876, 1955));
            var eraGateways = new List<FreightGateway>
            {
                new("Port of LA/LB", GatewayKind.Seaport, zPort, portCap),
                new("I-10 East Portal", GatewayKind.BorderPortal, zI10E, 1.2 * portalScale),
                new("I-15 NE Portal", GatewayKind.BorderPortal, zI15, 1.1 * portalScale),
                new("I-5 North Portal", GatewayKind.BorderPortal, zI5N, 0.9 * portalScale),
                new("I-5 South Portal", GatewayKind.BorderPortal, zI5S, 0.6 * portalScale),
            };
            if (laxCap > 0.01) eraGateways.Add(new("LAX Airport", GatewayKind.Airport, zLax, laxCap));
            if (ontCap > 0.01) eraGateways.Add(new("Ontario Airport", GatewayKind.Airport, zOnt, ontCap));

            var eraFreightRail = new List<FreightRailLink>();
            double frRailSpd = year >= 2002 ? 55.0 : year >= 1968 ? 46.0 : 38.0;
            if (!noGateways && year >= 1876)
            {
                eraFreightRail.Add(new(zPort, zHobart, ZoneDistM(zPort, zHobart), frRailSpd));
                eraFreightRail.Add(new(zHobart, zI5N, ZoneDistM(zHobart, zI5N), frRailSpd));
                if (year >= 1968)
                {
                    eraFreightRail.Add(new(zHobart, zIndustry, ZoneDistM(zHobart, zIndustry), frRailSpd));
                    eraFreightRail.Add(new(zIndustry, zOnt, ZoneDistM(zIndustry, zOnt), frRailSpd));
                    eraFreightRail.Add(new(zOnt, zSbYard, ZoneDistM(zOnt, zSbYard), frRailSpd));
                    eraFreightRail.Add(new(zSbYard, zI15, ZoneDistM(zSbYard, zI15), frRailSpd));
                    eraFreightRail.Add(new(zSbYard, zI10E, ZoneDistM(zSbYard, zI10E), frRailSpd));
                }
                else
                {
                    eraFreightRail.Add(new(zHobart, zI15, ZoneDistM(zHobart, zI15), frRailSpd));
                    eraFreightRail.Add(new(zHobart, zI10E, ZoneDistM(zHobart, zI10E), frRailSpd));
                }
                // Shared mainline rail freight: commuter rail tracks historically (and still) carry slower shared freight!
                if (farmStudy?.EnableSharedRailFreight == true && year >= 1890)
                {
                    double sharedSpd = frRailSpd * 0.72;
                    foreach (var cl in allCommRail)
                        eraFreightRail.Add(new(cl.FromZone, cl.ToZone, cl.DistMeters, sharedSpd));
                }
            }
            var eraFp = new FreightParams(
                RailIntermodalTransferMin: year >= 2002 ? 11.0 : 16.0,
                AirportTripsPerCapHr: 12000.0 * EraRamp(year, 1946, 1972));
            // Scale road truck/van load smoothly from early motorized era (1914) to full postwar freight (1960+)
            double roadFreightScale = !mp.EnableCar ? 0.0 : 0.25 + 0.75 * EraRamp(year, 1916, 1960);

            // Build current live Zone[] records using endogenous household size (Rooms/Home x rent crowding)
            var curZones = new Zone[z];
            double totHomesNow = Math.Max(1.0, homes.Sum());
            for (int i = 0; i < z; i++)
            {
                double rpu = homes[i] > 1.0 ? rooms[i] / homes[i] : 5.2;
                double estRent = warmRent != null ? warmRent[i] : hp.RefRent;
                double pph = EndogenousPeoplePerHome(rpu, estRent, prevAgglomWage, year);
                double estRes = homes[i] * pph;
                curZones[i] = baseZones[i] with
                {
                    Residents = estRes,
                    Workers = homes[i] * 1.18,
                    Jobs = totalJobs[i],
                    Commercial = retailJobs[i],
                    Services = 0.0,
                };
            }

            // Compute residential amenity: coast + mild building-age effect - industrial disamenity!
            var baseAmenity = new double[z];
            for (int i = 0; i < z; i++)
            {
                double coastBonus = 0.16 * Math.Exp(-coastKm[i] / 12.0);
                double indDens = indJobs[i] / Math.Max(1.0, netBuildableHa[i]);
                double indPenalty = 0.16 * Math.Min(1.0, indDens / 45.0);
                double agePenalty = 0.05 * Math.Min(1.0, Math.Max(0.0, (homeAge[i] - 25.0) / 55.0));
                baseAmenity[i] = Math.Max(0.72, 1.0 + coastBonus - indPenalty - agePenalty);
            }

            // 2. Solve Traffic + Multi-Mode + Shopping + Housing Equilibrium (warm-started!)
            var carTime = new double[z * z];
            var carDist = new double[z * z];
            var surfTime = new double[z * z];
            var surfDist = new double[z * z];

            void ComputeSurfaceOnly(double[] edgeTimeSec)
            {
                var surfCost = new double[g.EdgeCount];
                for (int e = 0; e < g.EdgeCount; e++)
                    surfCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector
                        ? double.PositiveInfinity : edgeTimeSec[e];
                TrafficAssignment.AllOrNothing(g, curZones, surfCost, null, null, surfTime, surfDist);
            }

            // Initial travel times from warm-started flow (or free-flow if no cars / first turn)
            var initEdgeTime = new double[g.EdgeCount];
            if (mp.EnableCar && warmEdgeFlow != null)
                TrafficAssignment.ComputeEdgeTimes(g, warmEdgeFlow, initEdgeTime, np);
            else
                TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], initEdgeTime, np);
            TrafficAssignment.AllOrNothing(g, curZones, initEdgeTime, null, null, carTime, carDist);
            ComputeSurfaceOnly(initEdgeTime);

            var mm = MultiMode.Compute(curZones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp);
            var shop = ShoppingModel.Solve(curZones, carTime, carDist, np.SurfaceSpeedKmh, sp);
            var freight = FreightModel.SolveDynamic(curZones, indJobs, officeJobs, retailJobs, carTime, carDist, np.SurfaceSpeedKmh, eraGateways, eraFreightRail, eraFp);
            var effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.SolveWithImpedance(
                curZones, homes, totalJobs, mm.CompositeImpedance, effAm, hp,
                totalWorkersTarget: targetWorkers, maxIters: 30, computeShadowRents: true,
                warmRent: warmRent, warmWage: warmWage);

            AssignmentResult? ue = null;
            if (mp.EnableCar)
            {
                // 1 warm-started coupled UE pass (2 passes on milestone years), with cross-turn peakCar damping to prevent cobweb oscillations!
                int uePasses = keyYears.Contains(year) ? 2 : 1;
                int fwMax = keyYears.Contains(year) ? 10 : 6;
                for (int pass = 0; pass < uePasses; pass++)
                {
                    var peakCar = new double[z * z];
                    for (int k = 0; k < z * z; k++)
                    {
                        double odVal = (pass == 0 && prevCommuteOd != null)
                            ? 0.35 * prevCommuteOd[k] + 0.65 * eq.CommuteOd[k]
                            : eq.CommuteOd[k];
                        double carComm = odVal * mm.ModeShares[(int)TravelMode.Car][k];
                        double shopCar = shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]);
                        double rawPeak = carComm * PeakCarVehPerCarCommuter + shopCar + freight.TotalFreightPceOd[k] * roadFreightScale;
                        peakCar[k] = prevPeakCar != null ? 0.50 * prevPeakCar[k] + 0.50 * rawPeak : rawPeak;
                    }
                    prevPeakCar = peakCar;
                    ue = TrafficAssignment.SolveFrankWolfe(g, curZones, peakCar, np, maxIters: fwMax, targetRelGap: 0.012, warmEdgeFlow: warmEdgeFlow);
                    warmEdgeFlow = ue.EdgeFlow;
                    carTime = ue.OdTimeSec;
                    carDist = ue.OdDistMeters;
                    ComputeSurfaceOnly(ue.EdgeTimeSec);
                    mm = MultiMode.Compute(curZones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp);
                    shop = ShoppingModel.Solve(curZones, carTime, carDist, np.SurfaceSpeedKmh, sp);
                    freight = FreightModel.SolveDynamic(curZones, indJobs, officeJobs, retailJobs, carTime, carDist, np.SurfaceSpeedKmh, eraGateways, eraFreightRail, eraFp);
                    effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                    eq = HousingMarket.SolveWithImpedance(
                        curZones, homes, totalJobs, mm.CompositeImpedance, effAm, hp,
                        totalWorkersTarget: targetWorkers, maxIters: 30, computeShadowRents: true,
                        warmRent: eq.Rent, warmWage: eq.Wage);
                }
            }
            else
            {
                warmEdgeFlow = null;
            }

            warmRent = eq.Rent;
            warmWage = eq.Wage;
            prevCommuteOd = eq.CommuteOd;

            // Summarize modes & traffic diagnostics
            MultiMode.SummarizeModes(mm, curZones, eq.CommuteOd, carDist, surfDist);
            double totComm = Math.Max(1.0, mm.ModeTotalCommuters.Sum());
            double meanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / totComm;
            double meanKm = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m]) / totComm;
            double carSh = 100.0 * mm.ModeTotalCommuters[(int)TravelMode.Car] / totComm;
            double trSh = 100.0 * (mm.ModeTotalCommuters[(int)TravelMode.Bus] + mm.ModeTotalCommuters[(int)TravelMode.UrbanRail] + mm.ModeTotalCommuters[(int)TravelMode.CommuterRail]) / totComm;
            double wbSh = 100.0 * (mm.ModeTotalCommuters[(int)TravelMode.Walk] + mm.ModeTotalCommuters[(int)TravelMode.Bike]) / totComm;

            double hwVmt = 0, hwVht = 0;
            if (ue != null)
            {
                for (int e = 0; e < g.EdgeCount; e++)
                {
                    if (g.Layer[e] != EdgeLayer.Highway || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                    hwVmt += ue.EdgeFlow[e] * g.LengthMeters[e] / 1000.0;
                    hwVht += ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                }
            }

            double avgCarOwn = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarOwnership[i]) / totHomesNow;
            double minCarOwn = Enumerable.Range(0, z).Where(i => homes[i] > 100).Select(i => mm.CarOwnership[i]).DefaultIfEmpty(0).Min();

            double MeanRent(Func<int, bool> pred)
            {
                double num = 0, den = 0;
                for (int i = 0; i < z; i++) if (pred(i) && eq.WorkersHoused[i] > 0) { num += eq.Rent[i] * eq.WorkersHoused[i]; den += eq.WorkersHoused[i]; }
                return den > 0 ? num / den : hp.RefRent;
            }
            double meanRent = MeanRent(_ => true);
            double coreRent = MeanRent(i => basins[i] is 0 or 1);
            double outerRent = MeanRent(i => basins[i] is 5 or 6 or 7);

            // 3. Agglomeration productivity bonus + Open-City Migration
            // Office/knowledge concentration raises metro real wages (empirical elasticity ~0.05)
            double effectiveOfficeCluster = 0;
            for (int i = 0; i < z; i++)
            {
                if (officeJobs[i] <= 0) continue;
                double localCluster = 0;
                foreach (var (j, w) in nearNeighbors[i]) localCluster += officeJobs[j] * w;
                effectiveOfficeCluster += officeJobs[i] * localCluster;
            }
            effectiveOfficeCluster /= Math.Max(1.0, officeJobs.Sum());
            // Combine Office agglomeration + Regional Gateway Trade Connectivity (Ports + Airports + Freight Rail!)
            double tradeWageMult = 1.0 + 0.045 * Math.Log(Math.Clamp(freight.TradeConnectivityScore / 2.2, 0.25, 2.5));
            double agglomWage = (1.0 + 0.048 * Math.Log(1.0 + effectiveOfficeCluster / 25_000.0)) * tradeWageMult;
            prevAgglomWage = agglomWage;

            // Compute exact endogenous residents & average household size from built Rooms/Home + equilibrium Rent/Wage!
            double totOccHomes = 0, totResidentsNow = 0, totRoomsNow = 0;
            for (int i = 0; i < z; i++)
            {
                if (homes[i] <= 0) continue;
                double rpu = rooms[i] / homes[i];
                double occH = homes[i] * eq.Occupancy[i];
                double pph = EndogenousPeoplePerHome(rpu, eq.Rent[i], agglomWage, year);
                totOccHomes += occH;
                totResidentsNow += occH * pph;
                totRoomsNow += rooms[i];
            }
            double avgRoomsPerHome = totRoomsNow / Math.Max(1.0, totHomesNow);
            double avgPeoplePerHome = totResidentsNow / Math.Max(1.0, totOccHomes);

            // Era California/US macro attractiveness + finite regional aqueduct water volume ceiling!
            // California's Pacific trade / tech / entertainment economy stays attractive through 2020 (no Rust Belt demand collapse!)
            double tFrac = (year - 1860.0) / 160.0;
            double macroPull = year < 1920 ? 0.25 : year < 1965 ? 0.21 : 0.21 - 0.025 * ((year - 1965.0) / 55.0);
            // Smooth California aqueduct regional water supply capacity (residents):
            //   Local LA River (1.6M) + Owens Valley 1911-1917 (+4.5M) + Colorado River 1938-1944 (+12.5M) + State Water Project 1968-1976 (+8.5M) = 27.1M
            static double Ramp(int yr, int y0, int y1) => Math.Clamp((yr - y0) / (double)(y1 - y0), 0.0, 1.0);
            double waterMaxPop = 1_600_000.0
                + 4_500_000.0 * Ramp(year, 1911, 1917)
                + 12_500_000.0 * Ramp(year, 1938, 1944)
                + 8_500_000.0 * Ramp(year, 1968, 1976);
            double curPopNow = totResidentsNow;
            double waterRatio = curPopNow / waterMaxPop;
            // Water scarcity penalty kicks in gently above 75% of regional aqueduct capacity and binds hard near 100%
            double waterPenalty = waterRatio > 0.72 ? 0.45 * Math.Pow((waterRatio - 0.72) / 0.28, 2.0) : 0.0;

            double outsideWelfare = -2.14 + 0.06 * tFrac;
            double welfareGap = (eq.MeanWelfare + Math.Log(agglomWage) + macroPull - waterPenalty) - outsideWelfare;

            // Smooth bounded 2-year migration response: booms up to +18%/2yr in small frontier era, cooling naturally with size & rent!
            double sizeDamp = 1.0 / (1.0 + Math.Pow(targetWorkers / 6_500_000.0, 1.3));
            double max2YrGrowth = 0.04 + 0.16 * sizeDamp;
            double growthRate2Yr = Math.Clamp(1.15 * welfareGap, -0.06, max2YrGrowth);

            // Capture snapshot BEFORE applying next turn's construction so snapshot matches this turn's equilibrium
            turnSw.Stop();
            var snapZoneTransit = new double[z];
            var snapZoneStn = new int[z];
            if (keyYears.Contains(year))
            {
                for (int o = 0; o < z; o++)
                {
                    snapZoneStn[o] = (hasUrban[o] ? 1 : 0) | (hasComm[o] ? 2 : 0);
                    double ws = 0, ts = 0;
                    int row = o * z;
                    for (int d = 0; d < z; d++)
                    {
                        double c = eq.CommuteOd[row + d];
                        if (c <= 0) continue;
                        ws += c;
                        ts += c * (mm.ModeShares[(int)TravelMode.Bus][row + d]
                                 + mm.ModeShares[(int)TravelMode.UrbanRail][row + d]
                                 + mm.ModeShares[(int)TravelMode.CommuterRail][row + d]);
                    }
                    snapZoneTransit[o] = ws > 0 ? Math.Round(100.0 * ts / ws, 1) : 0;
                }
            }

            var snap = new GrowthSnapshot(
                Year: year,
                Residents: Math.Round(totResidentsNow),
                Homes: Math.Round(totHomesNow),
                AvgRoomsPerHome: Math.Round(avgRoomsPerHome, 2),
                AvgPeoplePerHome: Math.Round(avgPeoplePerHome, 2),
                TotalJobs: Math.Round(totalJobs.Sum()),
                RetailJobs: Math.Round(retailJobs.Sum()),
                OfficeJobs: Math.Round(officeJobs.Sum()),
                IndJobs: Math.Round(indJobs.Sum()),
                MeanRentRm: Math.Round(meanRent, 1),
                CoreRentRm: Math.Round(coreRent, 1),
                OuterRentRm: Math.Round(outerRent, 1),
                MeanCommuteMin: Math.Round(meanMin, 1),
                MeanCommuteKm: Math.Round(meanKm, 1),
                CarOwnPct: Math.Round(100.0 * avgCarOwn, 1),
                CarOwnMinPct: Math.Round(100.0 * minCarOwn, 1),
                CarSharePct: Math.Round(carSh, 1),
                TransitSharePct: Math.Round(trSh, 1),
                WalkBikeSharePct: Math.Round(wbSh, 1),
                HwVmtM: Math.Round(hwVmt / 1e6, 2),
                HwSpeedKmh: hwVht > 0 ? Math.Round(hwVmt / hwVht, 1) : 0,
                AgglomWage: Math.Round(agglomWage, 3),
                MeanWelfare: Math.Round(eq.MeanWelfare, 4),
                GrowthRate2YrPct: Math.Round(100.0 * growthRate2Yr, 1),
                ZoneHomes: keyYears.Contains(year) ? homes.Select(v => Math.Round(v)).ToArray() : [],
                ZoneJobs: keyYears.Contains(year) ? totalJobs.Select(v => Math.Round(v)).ToArray() : [],
                ZoneOffice: keyYears.Contains(year) ? officeJobs.Select(v => Math.Round(v)).ToArray() : [],
                ZoneInd: keyYears.Contains(year) ? indJobs.Select(v => Math.Round(v)).ToArray() : [],
                ZoneRent: keyYears.Contains(year) ? eq.Rent.Select(v => Math.Round(v, 1)).ToArray() : [],
                ZoneCarOwn: keyYears.Contains(year) ? mm.CarOwnership.Select(v => Math.Round(100.0 * v, 1)).ToArray() : [],
                ZoneTransitPct: keyYears.Contains(year) ? snapZoneTransit : [],
                ZoneStation: keyYears.Contains(year) ? snapZoneStn : [],
                TurnMs: Math.Round(turnSw.Elapsed.TotalMilliseconds, 0));

            timeline.Add(snap);
            if (keyYears.Contains(year))
            {
                keySnaps.Add(snap);
                farmStudy?.Report(snap, homes, totalJobs, eq.Occupancy, eq.Rent, dtlaZone, carTime);
                if (verbose)
                {
                    Console.WriteLine(
                        $"{year,4} {snap.Residents / 1e6,7:F2}M {snap.Homes / 1e6,7:F2}M {snap.AvgRoomsPerHome,5:F2} {snap.AvgPeoplePerHome,5:F2} " +
                        $"{snap.MeanRentRm,6:F0} {snap.MeanCommuteMin,5:F1}m {snap.MeanCommuteKm,5:F1} " +
                        $"{snap.CarOwnPct,5:F1} {snap.CarOwnMinPct,5:F1} {snap.TransitSharePct,5:F1} {snap.WalkBikeSharePct,5:F1} " +
                        $"{snap.HwVmtM,6:F2} {snap.GrowthRate2YrPct,+6:F1} {snap.TurnMs,5:F0}");
                }
            }

            if (year >= endYear) break;

            // =========================================================================
            // 4. ADVANCE CITY STATE BY 2 YEARS (Developers + 3-Sector Firms + Migration)
            // =========================================================================

            // 4a. Housing Developers: RLV profitability + Zoning + Water Cap + Aging + Incremental Construction
            // Compute local "urban frontier" proximity so virgin land builds organically outward from existing towns/stations
            var frontierFactor = new double[z];
            for (int i = 0; i < z; i++)
            {
                double nearBuilt = 0;
                foreach (var (j, w) in nearNeighbors[i]) nearBuilt += (homes[j] + totalJobs[j]) * w;
                double stnBoost = (hasUrban[i] || hasComm[i]) ? 0.65 : 0.0;
                frontierFactor[i] = Math.Clamp(0.08 + stnBoost + nearBuilt / (nearBuilt + 8_000.0), 0.08, 1.0);
            }

            // Construction cost & land reserve calibrated to real $415/rm median rent
            const double CapRate = 0.055;
            const double LandReservePerHa = 350_000.0;
            const double DemoCostPerHome = 32_000.0;

            var desiredAddVacant = new double[z];
            var desiredAddRedev = new double[z];
            var desiredDemoHomes = new double[z];
            var desiredNewRoomsPerHome = new double[z];
            double totalDesiredAdd = 0;

            for (int i = 0; i < z; i++)
            {
                homeAge[i] += 2.0;
                double effMaxDu = Math.Min(zoneMaxDu[i], waterCapDu[i]);
                double curDuHa = homes[i] / netBuildableHa[i];
                double curRpu = homes[i] > 1.0 ? rooms[i] / homes[i] : 5.2;
                double r = eq.Rent[i];

                // Decline / abandonment if rents collapse far below op-ex floor
                if (homes[i] > 10 && r < hp.RentFloor * 0.92 && eq.Occupancy[i] < 0.72)
                {
                    homes[i] *= 0.96;
                    rooms[i] *= 0.96;
                    continue;
                }

                // Evaluate best profitable permitted typology via Residual Land Value (Card 3)
                BuildingTypology? bestTyp = null;
                double bestRlv = -1e12;
                foreach (var typ in HousingMarket.Typologies)
                {
                    if (typ.DwellingsPerHa > effMaxDu + 1e-6) continue;
                    double roomsHa = typ.DwellingsPerHa * typ.RoomsPerDwelling;
                    double noi = roomsHa * Math.Max(0.0, 12.0 * r - typ.AnnualOpExPerRoom);
                    double rlv = noi / CapRate - roomsHa * typ.BuildCostPerRoom;
                    if (rlv > bestRlv) { bestRlv = rlv; bestTyp = typ; }
                }

                // If water-capped below detached (15 du/ha), allow low-density ranch homes at effMaxDu
                double bestDuHa = bestTyp?.DwellingsPerHa ?? Math.Min(effMaxDu, 15.0);
                double newRpu = bestTyp?.RoomsPerDwelling ?? 5.5;
                if (bestTyp == null)
                {
                    double roomsHa = bestDuHa * newRpu;
                    double noi = roomsHa * Math.Max(0.0, 12.0 * r - 1100.0);
                    bestRlv = noi / CapRate - roomsHa * 52_000.0;
                }

                double zoneLandReserve = farmStudy?.LandReservePerHa(i, homes[i] / netBuildableHa[i]) ?? LandReservePerHa;
                double maxHomesZone = netBuildableHa[i] * Math.Min(effMaxDu, bestDuHa);
                if (maxHomesZone <= homes[i] + 5.0 || bestRlv <= zoneLandReserve) continue;

                // Profitability signal (0..1)
                double profitRatio = Math.Clamp((bestRlv - zoneLandReserve) / 6_000_000.0, 0.0, 1.5);

                // Split gap into greenfield expansion vs. redevelopment of existing older buildings
                double occupiedFrac = Math.Clamp(curDuHa / Math.Max(15.0, bestDuHa), 0.0, 1.0);
                double vacantGap = Math.Max(0.0, maxHomesZone - homes[i]) * (1.0 - occupiedFrac);
                double redevGap = Math.Max(0.0, maxHomesZone - homes[i]) * occupiedFrac;

                double addVacant = vacantGap * frontierFactor[i] * Math.Min(0.26, 0.04 + 0.22 * profitRatio);

                // Redevelopment hurdle: only redevelop when new RLV clears depreciated existing value + demo cost
                double addRedev = 0;
                double demoHomes = 0;
                if (redevGap > 20 && curDuHa > 1.0)
                {
                    double ageDep = 1.0 - 0.40 * Math.Min(1.0, homeAge[i] / 65.0);
                    double existingValPerHa = curDuHa * curRpu * Math.Max(0.0, 12.0 * r - 1150.0) / CapRate * ageDep;
                    double demoPerHa = curDuHa * DemoCostPerHome;
                    if (bestRlv > existingValPerHa + demoPerHa)
                    {
                        double redevMargin = Math.Clamp((bestRlv - existingValPerHa - demoPerHa) / 10_000_000.0, 0.0, 1.0);
                        double redevRate = Math.Min(0.14, 0.02 + 0.12 * redevMargin);
                        addRedev = redevGap * redevRate;
                        demoHomes = homes[i] * redevRate * occupiedFrac;
                    }
                }

                desiredAddVacant[i] = addVacant;
                desiredAddRedev[i] = addRedev;
                desiredDemoHomes[i] = demoHomes;
                desiredNewRoomsPerHome[i] = newRpu;
                totalDesiredAdd += addVacant + addRedev;
            }

            // Cap regional construction boom per 2-year turn (labor/materials + regional aqueduct water volume ceiling!)
            double waterBuildRoom = Math.Max(0.0, waterMaxPop / Math.Max(1.5, avgPeoplePerHome) - totHomesNow);
            double maxRegionalBuild = Math.Min(Math.Max(40_000.0, totHomesNow * 0.22), waterBuildRoom * 0.55 + 15_000.0);
            double buildScale = totalDesiredAdd > maxRegionalBuild ? maxRegionalBuild / totalDesiredAdd : 1.0;
            for (int i = 0; i < z; i++)
            {
                double builtVacant = desiredAddVacant[i] * buildScale;
                double builtRedevNet = desiredAddRedev[i] * buildScale;
                double builtNet = builtVacant + builtRedevNet;
                if (builtNet <= 0) continue;

                double curRpu = homes[i] > 1.0 ? rooms[i] / homes[i] : 5.2;
                double demoH = Math.Min(homes[i] * 0.5, desiredDemoHomes[i] * buildScale);
                double grossNewH = builtNet + demoH;
                double nextH = homes[i] + builtNet;
                // Update room stock accurately: remove demolished old rooms, add brand-new typology rooms!
                rooms[i] = Math.Max(nextH * 2.0, rooms[i] - demoH * curRpu + grossNewH * desiredNewRoomsPerHome[i]);
                homeAge[i] = ((homes[i] - demoH) * homeAge[i] + grossNewH * 1.0) / Math.Max(1.0, nextH);
                homes[i] = nextH;
            }

            // 4b. Open-City Target Workers update (constrained softly by actual housing stock so rents signal scarcity!)
            double nextHomesTot = homes.Sum();
            double nextWorkers = targetWorkers * (1.0 + growthRate2Yr);
            // Workers can crowd moderately (+18%) when housing is tight, driving rents up for developers next turn
            double maxWorkersSupported = nextHomesTot * hp.BaseWorkersPerHome * 1.18;
            targetWorkers = Math.Clamp(nextWorkers, 12_000.0, maxWorkersSupported);

            // 4c. Endogenous 3-Sector Businesses (Retail/Services, Office/CBD, Industrial/Logistics)
            // Era sector composition shifts smoothly from 1860 craft/trade -> 2020 knowledge/services
            double sInd = 0.42 - 0.24 * tFrac;     // 42% -> 18%
            double sRet = 0.34 - 0.02 * tFrac;     // 34% -> 32%
            double sOff = 1.0 - sInd - sRet;       // 24% -> 50%

            double targetIndTot = targetWorkers * sInd;
            // Only the optional farming experiment reserves part of this turn's industrial demand.
            if (farmStudy != null)
                targetIndTot -= farmStudy.Allocate(year, dtlaZone, carTime, homes, totalJobs, netBuildableHa, targetIndTot, freight.FreightAccess, hasComm);
            double targetRetTot = targetWorkers * sRet;
            double targetOffTot = targetWorkers * sOff;

            // Compute labor-pool accessibility Psi[j] = sum_i WorkersHoused[i] * exp(-G_eff(i, j))
            var workerAccess = new double[z];
            var imp = mm.CompositeImpedance;
            Parallel.For(0, z, j =>
            {
                double psi = 0;
                for (int i = 0; i < z; i++)
                {
                    double w = eq.WorkersHoused[i];
                    if (w <= 0) continue;
                    double gij = imp[i * z + j];
                    if (double.IsFinite(gij)) psi += w * Math.Exp(-gij);
                }
                workerAccess[j] = psi;
            });

            // Compute 3 sector attraction weights across all zones
            var retAttr = new double[z];
            var offAttr = new double[z];
            var indAttr = new double[z];
            double retSum = 0, offSum = 0, indSum = 0;

            for (int i = 0; i < z; i++)
            {
                // Water availability restricts commercial sprawl too (dry uninhabited desert can't host office parks)
                double waterFactor = Math.Clamp(waterCapDu[i] / 20.0, 0.04, 1.0);
                double landCap = netBuildableHa[i];
                double rNorm = Math.Max(0.5, eq.Rent[i] / hp.RefRent);

                // Sector 1: Local Retail & Services — follows local resident demand & footfall!
                double localPop = 0;
                foreach (var (j, w) in nearNeighbors[i]) localPop += homes[j] * w;
                double retScore = (homes[i] + 0.55 * localPop) * waterFactor * ((hasUrban[i] || hasComm[i]) ? 1.25 : 1.0);
                retAttr[i] = Math.Max(0.0, retScore);
                retSum += retAttr[i];

                // Sector 2: Office / CBD / Knowledge — worker access + concave agglomeration + transit hubs + airport access + site capacity - rent
                // Scaling by landCap^0.72 + stronger rent aversion (-0.85) produces BOTH a towering DTLA CBD AND polycentric Westside/OC/SFV hubs!
                double localOff = 0;
                foreach (var (j, w) in nearNeighbors[i]) localOff += officeJobs[j] * w;
                double agglom = Math.Pow(1.0 + localOff / 25_000.0, 0.26);
                double stnHub = hasUrban[i] && hasComm[i] ? 1.85 : (hasUrban[i] || hasComm[i] ? 1.35 : 1.0);
                double airBoost = laxCap > 0.05 ? Math.Pow(Math.Clamp(freight.AirportAccess[i], 0.45, 2.6), 0.32) : 1.0;
                double offZon = Math.Clamp(zoneMaxDu[i] / 80.0, 0.35, 3.2);
                double wageNorm = Math.Clamp(eq.Wage[i], 0.5, 2.0);
                double wageComp = farmStudy?.EnableLocalOfficeAndWage == true ? Math.Pow(wageNorm, -0.60) : 1.0;
                double offScore = Math.Pow(landCap, 0.72) * Math.Pow(Math.Max(1.0, workerAccess[i]), 1.05) * agglom * stnHub * airBoost * offZon * waterFactor * Math.Pow(rNorm, -0.85) * wageComp;
                offAttr[i] = Math.Max(0.0, offScore);
                offSum += offAttr[i];

                // Sector 3: Industrial / Logistics — PURE network-solved FreightAccess (Ports + Border Portals + Freight Rail + Highways) + cheap spacious land!
                double freightPull = Math.Pow(Math.Clamp(freight.FreightAccess[i], 0.15, 4.5), 1.65);
                double indScore = landCap * freightPull * waterFactor * Math.Pow(Math.Max(1.0, workerAccess[i]), 0.35) * Math.Pow(rNorm, -1.65) * wageComp;
                indAttr[i] = Math.Max(0.0, indScore);
                indSum += indAttr[i];
            }

            // Incremental 2-year firm adjustment (firms have inertia: 24% adjustment toward equilibrium share per 2 years)
            const double FirmAdjust = 0.24;
            double localOffShare = farmStudy?.EnableLocalOfficeAndWage == true ? 0.32 : 0.0;
            for (int i = 0; i < z; i++)
            {
                double tgtR = retSum > 0 ? targetRetTot * (retAttr[i] / retSum) : 0;
                double tgtO = (offSum > 0 ? targetOffTot * (1.0 - localOffShare) * (offAttr[i] / offSum) : 0)
                            + (retSum > 0 && localOffShare > 0 ? targetOffTot * localOffShare * (retAttr[i] / retSum) : 0);
                double tgtI = indSum > 0 ? targetIndTot * (indAttr[i] / indSum) : 0;
                if (farmStudy != null) tgtI += farmStudy.JobTargets[i];

                // Soft density cap per hectare for jobs: real CBD skyscrapers hold 2,000+ jobs/ha, suburban parks ~100-250 jobs/ha
                double jobPerDuMult = zoneMaxDu[i] >= 180 ? 8.5 : 2.8;
                double maxJobsZone = netBuildableHa[i] * Math.Max(80.0, zoneMaxDu[i] * jobPerDuMult);
                retailJobs[i] = Math.Max(0.0, (1.0 - FirmAdjust) * retailJobs[i] + FirmAdjust * tgtR);
                officeJobs[i] = Math.Max(0.0, (1.0 - FirmAdjust) * officeJobs[i] + FirmAdjust * tgtO);
                indJobs[i] = Math.Max(0.0, (1.0 - FirmAdjust) * indJobs[i] + FirmAdjust * tgtI);

                double jSum = retailJobs[i] + officeJobs[i] + indJobs[i];
                if (jSum > maxJobsZone)
                {
                    double sc = maxJobsZone / jSum;
                    retailJobs[i] *= sc;
                    officeJobs[i] *= sc;
                    indJobs[i] *= sc;
                    jSum = maxJobsZone;
                }
                totalJobs[i] = jSum;
            }

            // Rescale totalJobs gently to match exact targetWorkers
            double jTotNow = totalJobs.Sum();
            if (jTotNow > 0)
            {
                double js = targetWorkers / jTotNow;
                for (int i = 0; i < z; i++)
                {
                    retailJobs[i] *= js;
                    officeJobs[i] *= js;
                    indJobs[i] *= js;
                    totalJobs[i] *= js;
                }
            }
        }

        // Reset any closed edges before returning
        Array.Clear(g.Closed);
        totalSw.Stop();

        // Compare our 2020 unscripted grown geography against real 2019 LA!
        double hCorr = LogCorr(homes, realHomes2019);
        double jCorr = LogCorr(totalJobs, realJobs2019);
        double oCorr = LogCorr(officeJobs, realOffice2019);
        double iCorr = LogCorr(indJobs, realInd2019);

        if (verbose)
        {
            Console.WriteLine($"  Completed {timeline.Count} two-year turns in {totalSw.Elapsed.TotalSeconds:F1}s ({totalSw.Elapsed.TotalMilliseconds / timeline.Count:F0} ms/turn)");
            Console.WriteLine($"  2020 Grown vs Real 2019 LA Spatial Log-Correlations ({z} zones): Homes r={hCorr:F3} | TotalJobs r={jCorr:F3} | Office r={oCorr:F3} | Industrial r={iCorr:F3}");
        }

        string label = policy switch
        {
            GrowthPolicy.HistoricalLA => "Historical LA (Freeways + Single-Family Zoning + Port/LAX/Rail)",
            GrowthPolicy.TransitFirst => "Transit-First LA (Radial Metro/RER + Station Upzoning + Port/LAX/Rail)",
            _ => "No Port / No LAX / No Freight Rail (Counterfactual)",
        };
        return new GrowthRunResult(policy, label, timeline, keySnaps, totalSw.Elapsed.TotalSeconds, hCorr, jCorr, oCorr, iCorr);
    }

    private static (
        NetworkParams Np,
        MultiModeParams Mp,
        List<RailLink> UrbanLinks,
        List<RailLink> CommLinks,
        bool[] HasUrban,
        bool[] HasComm,
        double[] ZoneMaxDu,
        double[] WaterCapDu)
        ConfigureEra(
            int year,
            GrowthPolicy policy,
            UnifiedGraph g,
            Zone[] zones,
            int[] basins,
            double[] coastKm,
            double[] distDtlaKm,
            double[] distPortKm,
            double[] edgeDistDtlaKm,
            List<RailLink> allUrbanRail,
            List<RailLink> allCommRail,
            bool[] allHasUrban,
            bool[] allHasComm)
    {
        int z = zones.Length;
        bool isTransitFirst = policy == GrowthPolicy.TransitFirst;

        // 1. Road network availability by era
        bool arterialsOpen = year >= 1900;
        double hwUnlockRadiusKm = year < 1940 ? -1.0
            : year < 1950 ? 9.0
            : year < 1958 ? 20.0
            : year < 1966 ? 38.0
            : year < 1974 ? 65.0
            : 250.0;

        for (int e = 0; e < g.EdgeCount; e++)
        {
            var layer = g.Layer[e];
            if (layer == EdgeLayer.MajorArterial)
            {
                g.Closed[e] = !arterialsOpen;
            }
            else if (layer is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector)
            {
                if (!isTransitFirst)
                    g.Closed[e] = edgeDistDtlaKm[e] > hwUnlockRadiusKm;
                else
                    // Transit-First LA: never builds inner urban freeways (< 35 km from DTLA); only outer intercity highways after 1960
                    g.Closed[e] = year < 1960 || edgeDistDtlaKm[e] < 35.0;
            }
            else
            {
                g.Closed[e] = false;
            }
        }

        double surfSpd = year < 1900 ? 18.0 : year < 1930 ? 22.0 : 25.0;
        var np = new NetworkParams(SurfaceSpeedKmh: surfSpd, SurfaceCapacityPerFace: 1800.0);

        // 2. Era car ownership & transit parameters
        bool carsExist = year >= 1908;
        // Smooth historical car cost curve: expensive in 1910 (3.0) -> 1925 (1.45) -> 1955 (0.65) -> 1980+ (0.45)
        double carEraCost = !carsExist ? 99.0
            : year < 1925 ? 3.10 - 1.65 * ((year - 1908.0) / 17.0)
            : year < 1955 ? 1.45 - 0.80 * ((year - 1925.0) / 30.0)
            : year < 1980 ? 0.65 - 0.20 * ((year - 1955.0) / 25.0)
            : 0.45;

        bool bikeExists = year >= 1892;
        bool urbanRailOpen = (!isTransitFirst && year >= 1990) || (isTransitFirst && year >= 1946);
        bool commRailOpen = (!isTransitFirst && (year >= 1876 && year < 1960 || year >= 1990))
                         || (isTransitFirst && year >= 1876);

        double busFactor = year < 1892 ? 0.36          // horsecar (~7-10 km/h)
            : year < 1935 ? 0.72                       // electric streetcar on boulevards (~20-22 km/h)
            : isTransitFirst ? 0.78                    // preserved streetcar / dedicated BRT
            : 0.58;                                    // mixed-traffic LA bus

        double busWait = year < 1935 ? 4.5 : (isTransitFirst ? 3.5 : 6.0);
        double commSpd = year < 1905 ? 44.0 : year < 1945 ? 52.0 : 68.0;
        double commWait = year < 1905 ? 12.0 : year < 1945 ? 8.0 : (isTransitFirst ? 5.0 : 10.0);

        var mp = new MultiModeParams(
            EnableWalk: true,
            EnableBike: bikeExists,
            EnableCar: carsExist,
            EnableBus: true,
            EnableUrbanRail: urbanRailOpen,
            EnableCommuterRail: commRailOpen,
            BusSpeedFactor: busFactor,
            BusWaitMin: busWait,
            UrbanRailWaitMin: isTransitFirst ? 2.5 : 4.5,
            CommuterRailSpeedKmh: commSpd,
            CommuterRailWaitMin: commWait,
            BikeAccessShare: isTransitFirst && year >= 1970 ? 0.45 : (year < 1940 ? 0.30 : 0.18),
            AscBike: isTransitFirst && year >= 1970 ? 1.35 : (year < 1940 ? 1.35 : 1.45),
            AscBus: year < 1935 ? 0.25 : (isTransitFirst ? 0.45 : 0.95),
            AscUrbanRail: isTransitFirst ? 0.15 : 0.65,
            AscCommuterRail: year < 1945 ? 0.35 : (isTransitFirst ? 0.35 : 0.95),
            DowntownParkingPenalty: isTransitFirst && year >= 1955 ? 0.85 : 0.15,
            CarEraCost: carEraCost,
            HomeParkingCost: year < 1935 ? 0.25 : 0.35,
            CarOwnKappa: 1.45);

        // 3. Active rail links for this turn
        var urbanLinks = new List<RailLink>();
        var commLinks = new List<RailLink>();
        var hasUrban = new bool[z];
        var hasComm = new bool[z];

        if (urbanRailOpen)
        {
            urbanLinks.AddRange(allUrbanRail);
            Array.Copy(allHasUrban, hasUrban, z);
        }
        if (commRailOpen)
        {
            // Scale speed to era steam/interurban/modern
            foreach (var l in allCommRail)
                commLinks.Add(l with { SpeedKmh = commSpd });
            Array.Copy(allHasComm, hasComm, z);
        }
        if (isTransitFirst && year >= 1952)
        {
            MultiMode.AddSyntheticRadialRail(zones, urbanLinks, commLinks, hasUrban, hasComm, mp);
        }

        // 4. Real LA Regional Water / Aqueduct Unlocks + Zoning Caps
        var waterCap = new double[z];
        var maxDu = new double[z];

        for (int i = 0; i < z; i++)
        {
            int b = basins[i];
            // Historical California Aqueducts (ramped smoothly over 6 years so there's no 1-turn cliff!):
            //  1860-1910: LA River (Basin 0) + local coastal/valley groundwater; arid SFV/Westside/IE capped!
            //  1911-1917: Owens Valley Aqueduct unlocks San Fernando Valley (2) & Westside (1)
            //  1938-1944: Colorado River Aqueduct unlocks Orange County (5), SGV (4), Inland Empire (6)
            //  1968-1976: State Water Project unlocks North / Santa Clarita / Ventura (7)
            static double AqRamp(int yr, int y0, int y1) => Math.Clamp((yr - y0) / (double)(y1 - y0), 0.0, 1.0);
            double rOwens = AqRamp(year, 1911, 1917);
            double rColo = AqRamp(year, 1938, 1944);
            double rSwp = AqRamp(year, 1968, 1976);
            double wCap = b switch
            {
                0 => 400.0,
                3 => 35.0 + 365.0 * rOwens,
                1 => (coastKm[i] < 4.0 ? 20.0 : 1.5) + 380.0 * rOwens,
                2 => 1.2 + 398.8 * rOwens,
                4 => (distDtlaKm[i] < 20.0 ? 30.0 : 2.5) + 370.0 * rColo,
                5 => (coastKm[i] < 10.0 ? 18.0 : 2.0) + 382.0 * rColo,
                6 => 1.2 + 398.8 * rColo,
                _ => 1.2 + 398.8 * rSwp,
            };
            waterCap[i] = wCap;

            if (year < 1940)
            {
                maxDu[i] = distDtlaKm[i] < 5.0 ? 140.0 : distDtlaKm[i] < 15.0 ? 50.0 : 22.0;
            }
            else if (!isTransitFirst)
            {
                // Historical postwar LA: famously dense small-lot suburbs (26-42 du/ha bungalows/duplexes/dingbats across
                // Westside, South Bay, OC, SFV, SGV), 15 du/ha outer IE/Antelope Valley, and tall zoning in DTLA (<3.5 km)
                maxDu[i] = distDtlaKm[i] < 3.5 ? 200.0
                    : distDtlaKm[i] < 6.5 ? 90.0
                    : b is 1 or 3 ? 42.0
                    : b is 2 or 4 or 5 ? 30.0
                    : 18.0;
            }
            else
            {
                // Transit-First LA: Station-area upzoning around Metro & RER hubs, compact core, moderate suburbs
                bool hasStn = hasUrban[i] || hasComm[i];
                maxDu[i] = (hasStn && distDtlaKm[i] < 10.0) ? 360.0
                    : hasStn ? 180.0
                    : distDtlaKm[i] < 14.0 ? 110.0
                    : 30.0;
            }
        }

        return (np, mp, urbanLinks, commLinks, hasUrban, hasComm, maxDu, waterCap);
    }

    private static double LogCorr(double[] a, double[] b)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] <= 1 && b[i] <= 1) continue;
            xs.Add(Math.Log(1.0 + Math.Max(0.0, a[i])));
            ys.Add(Math.Log(1.0 + Math.Max(0.0, b[i])));
        }
        if (xs.Count < 5) return 0;
        double mx = xs.Average(), my = ys.Average(), cov = 0, vx = 0, vy = 0;
        for (int i = 0; i < xs.Count; i++)
        {
            double dx = xs[i] - mx, dy = ys[i] - my;
            cov += dx * dy; vx += dx * dx; vy += dy * dy;
        }
        return vx > 0 && vy > 0 ? cov / Math.Sqrt(vx * vy) : 0;
    }

    public static void ExportGrowthJson(
        string outPath,
        CityDocument city,
        GrowthRunResult hist,
        GrowthRunResult transit)
    {
        // Map the 351 growth zones onto the Explorer's 1,199 quadtree zones via centroid nearest-block lookup
        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g350, z350, _) = QuadGraphBuilder.Build(city, np, targetZones: 350, "tools/network-bench/out/la_arterials.csv");
        var (g1200, z1200, _) = QuadGraphBuilder.Build(city, np, targetZones: 1200, "tools/network-bench/out/la_arterials.csv");

        var blockTo350 = new Dictionary<(int Bx, int By), int>(g350.Blocks.Length);
        for (int zi = 0; zi < z350.Length; zi++)
            foreach (int bi in z350[zi].MemberBlocks)
                blockTo350[(g350.Blocks[bi].Bx, g350.Blocks[bi].By)] = zi;

        var map1200To350 = new int[z1200.Length];
        for (int i = 0; i < z1200.Length; i++)
        {
            var cb = g1200.Blocks[z1200[i].CentroidBlock];
            if (blockTo350.TryGetValue((cb.Bx, cb.By), out int p350))
                map1200To350[i] = p350;
            else
                map1200To350[i] = 0;
        }

        // Also export each 350-zone's area in blocks so Explorer can show crisp Homes/block & Jobs/block density!
        var z350Blocks = z350.Select(x => x.BlockCount).ToArray();

        object SerializeRun(GrowthRunResult r) => new
        {
            name = r.Name,
            totalSeconds = Math.Round(r.TotalSeconds, 1),
            homesCorr2019 = Math.Round(r.HomesCorr2019, 3),
            jobsCorr2019 = Math.Round(r.JobsCorr2019, 3),
            officeCorr2019 = Math.Round(r.OfficeCorr2019, 3),
            indCorr2019 = Math.Round(r.IndCorr2019, 3),
            // Full 81-point 2-year time series for charts!
            series = r.Timeline.Select(s => new
            {
                year = s.Year,
                popM = Math.Round(s.Residents / 1e6, 3),
                homesM = Math.Round(s.Homes / 1e6, 3),
                rmPerH = s.AvgRoomsPerHome,
                pPerH = s.AvgPeoplePerHome,
                jobsM = Math.Round(s.TotalJobs / 1e6, 3),
                rent = s.MeanRentRm,
                coreRent = s.CoreRentRm,
                outerRent = s.OuterRentRm,
                commMin = s.MeanCommuteMin,
                commKm = s.MeanCommuteKm,
                carOwn = s.CarOwnPct,
                carOwnMin = s.CarOwnMinPct,
                carSh = s.CarSharePct,
                trSh = s.TransitSharePct,
                wbSh = s.WalkBikeSharePct,
                hwVmt = s.HwVmtM,
                agglomWage = s.AgglomWage,
                welfare = s.MeanWelfare,
            }).ToArray(),
            // 11 key map snapshots (1860 .. 2020) indexed on the 351 growth zones (tiny JSON!)
            snapshots = r.KeySnapshots.Select(s => new
            {
                year = s.Year,
                popM = Math.Round(s.Residents / 1e6, 3),
                homesM = Math.Round(s.Homes / 1e6, 3),
                rmPerH = s.AvgRoomsPerHome,
                pPerH = s.AvgPeoplePerHome,
                jobsM = Math.Round(s.TotalJobs / 1e6, 3),
                retailM = Math.Round(s.RetailJobs / 1e6, 3),
                officeM = Math.Round(s.OfficeJobs / 1e6, 3),
                indM = Math.Round(s.IndJobs / 1e6, 3),
                rent = s.MeanRentRm,
                coreRent = s.CoreRentRm,
                outerRent = s.OuterRentRm,
                commMin = s.MeanCommuteMin,
                commKm = s.MeanCommuteKm,
                carOwn = s.CarOwnPct,
                carOwnMin = s.CarOwnMinPct,
                carSh = s.CarSharePct,
                trSh = s.TransitSharePct,
                wbSh = s.WalkBikeSharePct,
                hwVmt = s.HwVmtM,
                hwSpd = s.HwSpeedKmh,
                agglomWage = s.AgglomWage,
                welfare = s.MeanWelfare,
                homes = s.ZoneHomes,
                jobs = s.ZoneJobs,
                office = s.ZoneOffice,
                ind = s.ZoneInd,
                rents = s.ZoneRent,
                carOwnZ = s.ZoneCarOwn,
                transitZ = s.ZoneTransitPct,
                stnZ = s.ZoneStation,
            }).ToArray(),
        };

        var payload = new
        {
            zones350 = z350.Length,
            zones1200 = z1200.Length,
            z350Blocks,
            map1200To350,
            historical = SerializeRun(hist),
            transitFirst = SerializeRun(transit),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload));
        Console.WriteLine($"Wrote {Path.GetFullPath(outPath)} ({new FileInfo(outPath).Length / 1024.0:F0} KB)");
    }
}
