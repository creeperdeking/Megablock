using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

internal static class NycBench
{
    private sealed record NycBlock(
        int Index, int Bx, int By, string Puma, string Region,
        double Residents, double Homes, double Workers, double Jobs,
        double Commercial, double Services, double Office, double Industrial);

    private sealed record NycPumaTruth(
        string Puma, string Region, string Name, double OccUnits, double Residents,
        double CarOwnShare, double AvgVeh, double MedRentPerRoom, double MedValPerRoom,
        double MedInc, double PeoplePerUnit, double RoomsPerPerson, double MfShare);

    private sealed class LeafNode
    {
        public int X0, Y0, Size;
        public List<int> Blocks = new();
        public double Weight;
    }

    public static void Run(int targetZones = 450, string? exportJsonPath = null)
        => RunCity(
            cityKey: "nyc",
            title: "GREATER NEW YORK 2019",
            dir: "tools/network-bench/out/nyc",
            prefix: "nyc",
            targetZones: targetZones,
            exportJsonPath: exportJsonPath,
            isInnerCore: r => r is "Manhattan" or "Brooklyn" or "Queens" or "Bronx" or "Staten Island",
            isPrimaryCore: r => r == "Manhattan",
            timetableLabel: "TEST B: IDENTICAL PARAMS + NYC RAIL HEADWAYS (2.5m / 6m)",
            timetableParams: EraCurves.ForYear(2019) with { UrbanRailWaitMin = 2.5, CommuterRailWaitMin = 6.0 });

    public static void RunDfw(int targetZones = 400, string? exportJsonPath = null)
        => RunCity(
            cityKey: "dfw",
            title: "DALLAS-FORT WORTH 2019",
            dir: "tools/network-bench/out/dfw",
            prefix: "dfw",
            targetZones: targetZones,
            exportJsonPath: exportJsonPath,
            isInnerCore: r => r is "Dallas Core" or "Fort Worth",
            isPrimaryCore: r => r == "Dallas Core",
            timetableLabel: "TEST B: IDENTICAL PARAMS + DFW RAIL HEADWAYS (7.5m DART / 18m TRE)",
            timetableParams: EraCurves.ForYear(2019) with { UrbanRailWaitMin = 7.5, CommuterRailWaitMin = 18.0 });

    public static void RunLondon(int targetZones = 450, string? exportJsonPath = null)
        => RunCity(
            cityKey: "london",
            title: "GREATER LONDON (UK 200 KM)",
            dir: "tools/network-bench/out/london",
            prefix: "london",
            targetZones: targetZones,
            exportJsonPath: exportJsonPath,
            isInnerCore: r => r is "Central London" or "Inner London" or "Outer London",
            isPrimaryCore: r => r == "Central London",
            timetableLabel: "TEST B: + UK POLICY (Fuel/Car Tax + Congestion Charge + Walk/Bike Streets)",
            timetableParams: EraCurves.ForYear(2019) with
            {
                CarEraCost = 1.40, DowntownParkingPenalty = 0.55, AscWalk = -1.15,
                BikeAccessShare = 0.50, AscBike = 0.95
            });

    private static (PrevailingWind Wind, string Label) CityWind(string cityKey, string dir)
    {
        if (cityKey == "dfw") return (new(0, -1), "S -> N");
        if (cityKey == "london") return (new(0.924, -0.383), "WSW -> ENE");

        // nyc_build.py projects east/north onto (cos, -sin) and (-sin, -cos).
        using var grid = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "nyc_grid.json")));
        double theta = grid.RootElement.GetProperty("rotationDeg").GetDouble() * Math.PI / 180;
        var (sin, cos) = Math.SinCos(theta);
        return (new(0.924 * cos - 0.383 * sin, -0.924 * sin - 0.383 * cos), "WSW -> ENE");
    }

    private sealed record Comparison(MultiModeResult Mm, MarketEquilibrium Eq, AssignmentResult Ue,
        FreightResult Fr, NuisanceResult Nuis, object Summary);

    private static void RunCity(
        string cityKey, string title, string dir, string prefix, int targetZones, string? exportJsonPath,
        Func<string, bool> isInnerCore, Func<string, bool> isPrimaryCore,
        string timetableLabel, MultiModeParams timetableParams)
    {
        string blocksCsv = Path.Combine(dir, $"{prefix}_blocks.csv");
        string hwCsv = Path.Combine(dir, $"{prefix}_highways.csv");
        string artCsv = Path.Combine(dir, $"{prefix}_arterials.csv");
        string railCsv = Path.Combine(dir, $"{prefix}_rail.csv");
        string pumaCsv = Path.Combine(dir, $"{prefix}_puma_truth.csv");

        if (!File.Exists(blocksCsv))
            throw new FileNotFoundException($"Missing {blocksCsv}. Run {prefix}_download.py and {prefix}_build.py first.");

        Console.WriteLine("=====================================================================");
        Console.WriteLine($"  OUT-OF-SAMPLE VALIDATION: {title} (ZERO RETUNING!)");
        Console.WriteLine("=====================================================================");

        // 1. Load city blocks & PUMA ground truth
        var blocks = LoadBlocks(blocksCsv);
        var pumaTruth = LoadPumaTruth(pumaCsv);
        Console.WriteLine($"Loaded {blocks.Length:N0} {cityKey.ToUpperInvariant()} land blocks across {pumaTruth.Count} PUMAs | Pop={blocks.Sum(b => b.Residents) / 1e6:F2}M | Homes={blocks.Sum(b => b.Homes) / 1e6:F2}M | Jobs={blocks.Sum(b => b.Jobs) / 1e6:F2}M");

        // Exact LA 3-tier road NetworkParams (ZERO RETUNING!)
        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g, zones, zonePuma, zoneRegion, blockToZone, quadCells) = BuildNycQuadGraph(blocks, hwCsv, artCsv, np, targetZones, useAutoExits: true);
        int z = zones.Length;

        // Export <prefix>_block_zones.csv so <prefix>_build_od.py can aggregate real LODES OD onto these exact zones!
        ExportBlockZones(Path.Combine(dir, $"{prefix}_block_zones.csv"), blocks, blockToZone);

        // Connectivity check: verify all zones reach the highest-density CBD anchor
        int midtown = Enumerable.Range(0, z).MaxBy(i => zones[i].Jobs / Math.Max(1.0, zones[i].BlockCount));
        var homes = new double[z];
        var jobs = new double[z];
        for (int i = 0; i < z; i++)
        {
            jobs[i] = zones[i].Jobs;
            foreach (int bi in zones[i].MemberBlocks) homes[i] += blocks[bi].Homes;
        }

        var ffEdge = new double[g.EdgeCount];
        TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffEdge, np);
        var testTime = new double[z * z];
        var testDist = new double[z * z];
        TrafficAssignment.AllOrNothing(g, zones, ffEdge, null, null, testTime, testDist);
        int reachableFromMidtown = Enumerable.Range(0, z).Count(j => double.IsFinite(testTime[midtown * z + j]));
        Console.WriteLine($"Built {cityKey.ToUpperInvariant()} QuadGraph: {z} zones, {g.NodeCount:N0} nodes, {g.EdgeCount:N0} edges (Hw={g.Layer.Count(l => l == EdgeLayer.Highway):N0}, Art={g.Layer.Count(l => l == EdgeLayer.MajorArterial):N0}, Surf={g.Layer.Count(l => l == EdgeLayer.PorousSurface):N0})");
        Console.WriteLine($"CBD anchor = Zone #{midtown} ({zoneRegion[midtown]}, {zones[midtown].Jobs:N0} jobs in {zones[midtown].BlockCount} blk) | Reachable road zones: {reachableFromMidtown}/{z}");

        var (cityWind, windLabel) = CityWind(cityKey, dir);
        const double PeakCarVehPerCarCommuter = 0.225;

        // Load real LODES OD if already built
        double[]? realLodesOd = null;
        string odBin = Path.Combine(dir, $"{prefix}_lodes_od.bin");
        if (File.Exists(odBin))
        {
            byte[] raw = File.ReadAllBytes(odBin);
            if (raw.Length == z * z * sizeof(double))
            {
                realLodesOd = new double[z * z];
                Buffer.BlockCopy(raw, 0, realLodesOd, 0, raw.Length);
                Console.WriteLine($"Loaded real LODES 2019 OD ({realLodesOd.Sum() / 1e6:F2}M total commuters across {z}x{z} zones).");
            }
        }

        string[] modeNames = ["Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail"];

        // Real-world Seaports, Airports, Intermodal Yards & Interstate Border Portals per city (identical FreightParams — zero retuning!)
        var (cityGateways, cityFreightRail) = BuildCityFreightInfra(prefix, zones);
        var fp = new FreightParams();

        Comparison RunTest(string label, MultiModeParams mp)
        {
            var (urbanLinks, commLinks, hasUrban, hasComm) = LoadNycRailNetwork(railCsv, blocks, blockToZone, zones, mp);
            var rail = ExplorerExport.BenchmarkRail(urbanLinks, commLinks, hasUrban, hasComm, cityFreightRail);
            var nuisance = new NuisanceModel(g, zones, cityWind, 2019);
            var sim = CitySimulation.SolveNetwork(g, zones, np, mp, rail, cityGateways, nuisance,
                out var dampedPeakCar, out var dampedOd);
            var mm = sim.MultiMode;
            var eq = sim.Housing;
            var ue = sim.Assignment;
            var carDist = ue.OdDistMeters;
            var fr = sim.Freight;
            var shop = sim.Shopping;
            double totComm = Math.Max(1.0, mm.ModeTotalCommuters.Sum());
            double allMeanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / totComm;
            double allMeanKm = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m]) / totComm;
            double totPkm = Math.Max(1.0, Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m]));

            double CarOwnAvg(Func<int, bool> pred)
            {
                double num = 0, den = 0;
                for (int i = 0; i < z; i++) if (pred(i)) { num += homes[i] * mm.CarOwnership[i]; den += homes[i]; }
                return den > 0 ? 100.0 * num / den : 0;
            }
            double carMetro = CarOwnAvg(_ => true);
            double carNyc5 = CarOwnAvg(i => isInnerCore(zoneRegion[i]));
            double carManh = CarOwnAvg(i => isPrimaryCore(zoneRegion[i]));

            // Car VMT split across Highways / Major Arterials / Local Porous + Intra-zone roads (identical to LA!)
            double hwVmt = 0, artVmt = 0, locVmt = 0;
            for (int o = 0; o < z; o++)
            {
                double intraVeh = dampedPeakCar != null ? dampedPeakCar[o * z + o] : 0.0;
                if (intraVeh > 0) locVmt += intraVeh * (zones[o].IntraDistanceMeters / 1000.0);
            }
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double vmt = ue.EdgeFlow[e] * (g.LengthMeters[e] / 1000.0);
                switch (g.Layer[e])
                {
                    case EdgeLayer.Highway:
                    case EdgeLayer.Connector:
                        hwVmt += vmt; break;
                    case EdgeLayer.MajorArterial:
                        artVmt += vmt; break;
                    default:
                        // In NycBench, EdgeLayer.Ramp is the full zone-center-to-freeway surface feeder (dM),
                        // equivalent to LA's EdgeLayer.Access feeder — book it under Local Roads just like LA!
                        locVmt += vmt; break;
                }
            }
            double totCarVmt = Math.Max(1.0, hwVmt + artVmt + locVmt);
            double fwyVmtPct = 100.0 * hwVmt / totCarVmt;
            double artVmtPct = 100.0 * artVmt / totCarVmt;
            double locVmtPct = 100.0 * locVmt / totCarVmt;

            // Compute Commercial/Freight share of AM peak vehicle-km & PCE-km
            double commVehKm = 0, shopVehKm = 0;
            for (int o = 0; o < z; o++)
            for (int d = 0; d < z; d++)
            {
                int k = o * z + d;
                double dKm = (o == d ? zones[o].IntraDistanceMeters : carDist[k]) / 1000.0;
                if (!double.IsFinite(dKm)) continue;
                commVehKm += dampedOd[k] * mm.ModeShares[(int)TravelMode.Car][k] * PeakCarVehPerCarCommuter * dKm;
                shopVehKm += shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]) * dKm;
            }
            double totVehKm = Math.Max(1.0, commVehKm + shopVehKm + fr.HeavyTruckVmtKm + fr.LightVanVmtKm + fr.AirportCarVmtKm);
            double totPceKm = Math.Max(1.0, commVehKm + shopVehKm + fr.HeavyTruckVmtKm * fp.HeavyTruckPce + fr.LightVanVmtKm * fp.LightVanPce + fr.AirportCarVmtKm);
            double heavyTrkVehPct = 100.0 * fr.HeavyTruckVmtKm / totVehKm;
            double lightVanVehPct = 100.0 * fr.LightVanVmtKm / totVehKm;
            double commPcePct = 100.0 * commVehKm / totPceKm;
            double railDivPct = 100.0 * fr.HeavyRailTrips / Math.Max(1.0, fr.HeavyRailTrips + fr.HeavyTruckTrips);

            Console.WriteLine($"\n--- {label} (UrbanStns={hasUrban.Count(x => x)}, CommStns={hasComm.Count(x => x)}, RG={ue.RelativeGap:P2}) ---");
            Console.WriteLine($"  Overall Commute: mean={allMeanMin:F1}m ({allMeanKm:F1} km | {2.0 * allMeanKm:F1} km/d)");
            Console.WriteLine($"  Car Road Split:  Highway={fwyVmtPct:F1}% | Arterial={artVmtPct:F1}% | Local={locVmtPct:F1}%");
            Console.WriteLine($"  Freight & Comm:  CommutePCE={commPcePct:F1}% | HeavyTrk={heavyTrkVehPct:F1}% veh-km | LightVan={lightVanVehPct:F1}% veh-km | RailDiv={railDivPct:F1}%");
            double carFreeBikePct = MultiMode.ComputeCarFreeBikePct(mm, eq.CommuteOd);
            Console.WriteLine($"  Car Ownership:   Metro={carMetro:F1}% | InnerCore={carNyc5:F1}% | PrimaryCore={carManh:F1}% | CarFreeBike={carFreeBikePct:F2}%");
            Console.WriteLine($"  {"Mode",-14} {"Trip%",7} {"Pkm%",7} {"Commuters",11} {"MeanMin",8} {"MedMin",7} {"MeanKm",7}");
            var modesOut = new List<object>();
            for (int m = 0; m < MultiMode.ModeCount; m++)
            {
                double sh = 100.0 * mm.ModeTotalCommuters[m] / totComm;
                double pkm = 100.0 * mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m] / totPkm;
                modesOut.Add(new
                {
                    mode = modeNames[m],
                    tripPct = Math.Round(sh, 2),
                    pkmPct = Math.Round(pkm, 2),
                    commuters = Math.Round(mm.ModeTotalCommuters[m]),
                    meanMin = Math.Round(mm.ModeMeanMin[m], 1),
                    medMin = Math.Round(mm.ModeMedianMin[m], 1),
                    meanKm = Math.Round(mm.ModeMeanDistKm[m], 1),
                });
                if (mm.ModeTotalCommuters[m] < 10) continue;
                Console.WriteLine($"  {modeNames[m],-14} {sh,6:F2}% {pkm,6:F2}% {mm.ModeTotalCommuters[m],11:N0} {mm.ModeMeanMin[m],8:F1} {mm.ModeMedianMin[m],7:F1} {mm.ModeMeanDistKm[m],7:F1}");
            }

            var (carR, carMae, rentLogR, valLogR, regRows) = ValidatePumas(zones, homes, zonePuma, mm, eq, pumaTruth);

            double zoneCpc = 0, regCpc = 0;
            if (realLodesOd != null)
            {
                double realSum = realLodesOd.Sum(), simSum = eq.CommuteOd.Sum();
                double sc = realSum / Math.Max(1.0, simSum);
                double minSum = 0;
                for (int k = 0; k < z * z; k++) minSum += Math.Min(realLodesOd[k], eq.CommuteOd[k] * sc);
                var regNames = zoneRegion.Distinct().OrderBy(x => x).ToArray();
                var regIdx = regNames.Select((r, idx) => (r, idx)).ToDictionary(x => x.r, x => x.idx);
                int R = regNames.Length;
                var rSim = new double[R * R];
                var rReal = new double[R * R];
                for (int o = 0; o < z; o++)
                for (int d = 0; d < z; d++)
                {
                    int k = regIdx[zoneRegion[o]] * R + regIdx[zoneRegion[d]];
                    rSim[k] += eq.CommuteOd[o * z + d] * sc;
                    rReal[k] += realLodesOd[o * z + d];
                }
                double regMin = 0;
                for (int k = 0; k < R * R; k++) regMin += Math.Min(rSim[k], rReal[k]);
                zoneCpc = Math.Round(100.0 * minSum / realSum, 1);
                regCpc = Math.Round(100.0 * regMin / realSum, 1);
                Console.WriteLine($"  Real LODES 2019 OD Match: {z}x{z} Zone CPC = {zoneCpc:F1}% | {R}-Region CPC = {regCpc:F1}%");
            }

            var summary = new
            {
                label,
                relGapPct = Math.Round(ue.RelativeGap * 100.0, 2),
                meanMin = Math.Round(allMeanMin, 1),
                meanKm = Math.Round(allMeanKm, 1),
                carOwnMetro = Math.Round(carMetro, 1),
                carOwnNyc5 = Math.Round(carNyc5, 1),
                carOwnManh = Math.Round(carManh, 1),
                carR = Math.Round(carR, 3),
                carMaePp = Math.Round(carMae * 100.0, 1),
                rentLogR = Math.Round(rentLogR, 3),
                valLogR = Math.Round(valLogR, 3),
                zoneCpcPct = zoneCpc,
                regionCpcPct = regCpc,
                fwyVmtSharePct = Math.Round(fwyVmtPct, 1),
                artVmtSharePct = Math.Round(artVmtPct, 1),
                localVmtSharePct = Math.Round(locVmtPct, 1),
                commutePceSharePct = Math.Round(commPcePct, 1),
                heavyTruckVmtPct = Math.Round(heavyTrkVehPct, 1),
                lightVanVmtPct = Math.Round(lightVanVehPct, 1),
                freightRailDivPct = Math.Round(railDivPct, 1),
                modes = modesOut,
                regions = regRows,
            };
            return new(mm, eq, ue, fr, sim.Nuisance, summary);
        }

        var resA = RunTest("TEST A: STRICT ZERO-RETUNING (LA 2019)", EraCurves.ForYear(2019));
        // The card's second comparison uses rail waits in the US and the labelled UK policy in London.
        var resB = RunTest(timetableLabel, timetableParams);

        if (exportJsonPath != null)
            ExportCompareJson(exportJsonPath, Path.Combine(dir, $"{prefix}_acs_truth.json"), blocks, g, zones, homes, jobs, zonePuma, zoneRegion, blockToZone, quadCells, np, pumaTruth, railCsv, cityGateways, windLabel, resA, resB);
    }

    private static (List<FreightGateway> Gateways, List<FreightRailLink> RailLinks) BuildCityFreightInfra(string prefix, Zone[] zones)
    {
        int z = zones.Length;
        int ZoneAt(double bx, double by)
        {
            int best = 0; double bd2 = double.PositiveInfinity;
            for (int i = 0; i < z; i++)
            {
                double dx = zones[i].CenterXCells / 256.0 - bx, dy = zones[i].CenterYCells / 256.0 - by;
                double d2 = dx * dx + dy * dy;
                if (d2 < bd2) { bd2 = d2; best = i; }
            }
            return best;
        }
        double DistM(int u, int v) => Math.Max(768.0, Math.Sqrt(Math.Pow(zones[u].CenterXCells - zones[v].CenterXCells, 2) + Math.Pow(zones[u].CenterYCells - zones[v].CenterYCells, 2)) * 3.0);

        if (prefix == "dfw")
        {
            int zDfwAp = ZoneAt(123.1, 116.5);
            int zLove = ZoneAt(146.1, 124.1);
            int zAlliance = ZoneAt(89.1, 103.9);
            int zWilmer = ZoneAt(166.1, 161.7);
            int zI35N = ZoneAt(106.1, 36.9);
            int zI35S = ZoneAt(115.8, 224.9);
            int zI20W = ZoneAt(30.6, 139.6);
            int zI20E = ZoneAt(225.4, 142.5);
            return (
                [
                    new("DFW Intl Airport", GatewayKind.Airport, zDfwAp, 1.25),
                    new("Dallas Love Field", GatewayKind.Airport, zLove, 0.30),
                    new("I-35N Portal", GatewayKind.BorderPortal, zI35N, 1.3),
                    new("I-35S Portal", GatewayKind.BorderPortal, zI35S, 1.4),
                    new("I-20W Portal", GatewayKind.BorderPortal, zI20W, 1.1),
                    new("I-20E Portal", GatewayKind.BorderPortal, zI20E, 1.2),
                ],
                [
                    new(zAlliance, zWilmer, DistM(zAlliance, zWilmer), 55.0),
                    new(zAlliance, zI35N, DistM(zAlliance, zI35N), 55.0),
                    new(zAlliance, zI20W, DistM(zAlliance, zI20W), 55.0),
                    new(zWilmer, zI35S, DistM(zWilmer, zI35S), 55.0),
                    new(zWilmer, zI20E, DistM(zWilmer, zI20E), 55.0),
                ]);
        }
        if (prefix == "london")
        {
            int zPort = ZoneAt(174.5, 132.8);
            int zLhr = ZoneAt(95.2, 134.2);
            int zLgw = ZoneAt(119.7, 180.0);
            int zStn = ZoneAt(157.3, 74.1);
            int zBarking = ZoneAt(143.3, 124.8);
            int zM1N = ZoneAt(65.8, 43.0);
            int zM4W = ZoneAt(14.3, 137.1);
            int zM3Sw = ZoneAt(23.4, 195.1);
            int zM20Se = ZoneAt(230.8, 179.1);
            int zA14Ne = ZoneAt(221.8, 50.2);
            return (
                [
                    new("London Gateway / Tilbury", GatewayKind.Seaport, zPort, 2.2),
                    new("Heathrow Airport", GatewayKind.Airport, zLhr, 1.35),
                    new("Gatwick Airport", GatewayKind.Airport, zLgw, 0.55),
                    new("Stansted Airport", GatewayKind.Airport, zStn, 0.30),
                    new("M1 North Portal", GatewayKind.BorderPortal, zM1N, 1.4),
                    new("M4 West Portal", GatewayKind.BorderPortal, zM4W, 1.0),
                    new("M3 SW Portal", GatewayKind.BorderPortal, zM3Sw, 0.9),
                    new("Channel / Dover (M20)", GatewayKind.BorderPortal, zM20Se, 1.2),
                    new("Felixstowe / A14", GatewayKind.BorderPortal, zA14Ne, 1.0),
                ],
                [
                    new(zPort, zBarking, DistM(zPort, zBarking), 52.0),
                    new(zBarking, zM1N, DistM(zBarking, zM1N), 55.0),
                    new(zBarking, zA14Ne, DistM(zBarking, zA14Ne), 52.0),
                    new(zBarking, zM4W, DistM(zBarking, zM4W), 52.0),
                    new(zPort, zM20Se, DistM(zPort, zM20Se), 52.0),
                ]);
        }
        // NYC (Port Newark-Elizabeth + JFK/EWR/LGA + ExpressRail + Interstate Portals)
        int zNewarkPort = ZoneAt(117.0, 163.9);
        int zJfk = ZoneAt(155.8, 149.6);
        int zEwr = ZoneAt(114.5, 164.5);
        int zLga = ZoneAt(137.1, 137.5);
        int zCroxton = ZoneAt(120.3, 150.4);
        int zI95S = ZoneAt(96.6, 246.9);
        int zI78W = ZoneAt(32.4, 214.6);
        int zI80W = ZoneAt(30.6, 172.7);
        int zI95N = ZoneAt(194.0, 19.7);
        int zI87N = ZoneAt(66.8, 56.9);
        return (
            [
                new("Port Newark-Elizabeth", GatewayKind.Seaport, zNewarkPort, 2.6),
                new("JFK Airport", GatewayKind.Airport, zJfk, 1.10),
                new("Newark EWR Airport", GatewayKind.Airport, zEwr, 0.85),
                new("LaGuardia LGA", GatewayKind.Airport, zLga, 0.35),
                new("I-95S Portal", GatewayKind.BorderPortal, zI95S, 1.3),
                new("I-78W Portal (PA)", GatewayKind.BorderPortal, zI78W, 1.4),
                new("I-80W Portal", GatewayKind.BorderPortal, zI80W, 0.9),
                new("I-95N Portal (CT)", GatewayKind.BorderPortal, zI95N, 1.0),
                new("I-87N Portal", GatewayKind.BorderPortal, zI87N, 0.9),
            ],
            [
                new(zNewarkPort, zCroxton, DistM(zNewarkPort, zCroxton), 50.0),
                new(zNewarkPort, zI78W, DistM(zNewarkPort, zI78W), 55.0),
                new(zNewarkPort, zI95S, DistM(zNewarkPort, zI95S), 55.0),
                new(zCroxton, zI87N, DistM(zCroxton, zI87N), 52.0),
                new(zCroxton, zI80W, DistM(zCroxton, zI80W), 52.0),
            ]);
    }

    private static void ExportCompareJson(
        string outPath, string acsPath, NycBlock[] blocks, UnifiedGraph g, Zone[] zones, double[] homes, double[] jobs,
        string[] zonePuma, string[] zoneRegion, int[] blockToZone, int[][] quadCells, NetworkParams np, Dictionary<string, NycPumaTruth> pumaTruth,
        string railCsv, List<FreightGateway> gateways, string windLabel, Comparison resA, Comparison resB)
    {
        int z = zones.Length;
        // Rescale NYC rents to real NYC median rent/room
        var realRents = pumaTruth.Values.Where(v => v.MedRentPerRoom > 0).Select(v => v.MedRentPerRoom).OrderBy(x => x).ToArray();
        double realMedRent = realRents.Length > 0 ? realRents[realRents.Length / 2] : 450.0;
        var sortedPredRent = resA.Eq.Rent.OrderBy(x => x).ToArray();
        double rentScale = realMedRent / Math.Max(1.0, sortedPredRent[z / 2]);

        double[] ZoneModeShare(MultiModeResult mm, MarketEquilibrium eq, Func<int, bool> modePred)
        {
            var res = new double[z];
            for (int o = 0; o < z; o++)
            {
                double tot = 0, sub = 0;
                int row = o * z;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[row + d];
                    if (c <= 0) continue;
                    tot += c;
                    for (int m = 0; m < MultiMode.ModeCount; m++)
                        if (modePred(m)) sub += c * mm.ModeShares[m][row + d];
                }
                res[o] = tot > 0 ? Math.Round(100.0 * sub / tot, 1) : 0;
            }
            return res;
        }

        var trA = ZoneModeShare(resA.Mm, resA.Eq, m => m is 3 or 4 or 5);
        var rlA = ZoneModeShare(resA.Mm, resA.Eq, m => m is 4 or 5);
        var wbA = ZoneModeShare(resA.Mm, resA.Eq, m => m is 0 or 1);
        var trB = ZoneModeShare(resB.Mm, resB.Eq, m => m is 3 or 4 or 5);

        var zonesOut = new object[z];
        for (int i = 0; i < z; i++)
        {
            pumaTruth.TryGetValue(zonePuma[i], out var pt);
            zonesOut[i] = new
            {
                id = i,
                cx = Math.Round(zones[i].CenterXCells / 256.0, 2),
                cy = Math.Round(zones[i].CenterYCells / 256.0, 2),
                region = zoneRegion[i],
                puma = zonePuma[i],
                pumaName = pt?.Name ?? "",
                blocks = zones[i].BlockCount,
                homes = Math.Round(homes[i]),
                jobs = Math.Round(jobs[i]),
                nuisance = Math.Round(1 - (1 - resA.Nuis.ZoneIndPenalty[i]) * (1 - resA.Nuis.ZoneHwyPenalty[i]), 3),
                desirability = Math.Round(resA.Nuis.ZoneDesirability[i], 3),
                carOwnA = Math.Round(100.0 * resA.Mm.CarOwnership[i], 1),
                carOwnB = Math.Round(100.0 * resB.Mm.CarOwnership[i], 1),
                realCarOwn = pt != null ? Math.Round(100.0 * pt.CarOwnShare, 1) : 0.0,
                transitA = trA[i],
                transitB = trB[i],
                railA = rlA[i],
                walkBikeA = wbA[i],
                rent = Math.Round(resA.Eq.Rent[i] * rentScale, 1),
                realRentRm = pt != null ? Math.Round(pt.MedRentPerRoom, 1) : 0.0,
                freightAccess = Math.Round(resA.Fr.FreightAccess[i], 2),
                airportAccess = Math.Round(resA.Fr.AirportAccess[i], 2),
            };
        }

        // Per-zone porous surface traffic intensity (identical to LA ExplorerExport.cs)
        var baseNodeSurf = new double[g.NodeCount];
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.PorousSurface && g.Layer[e] != EdgeLayer.GapRoad) continue;
            baseNodeSurf[g.From[e]] += resA.Ue.EdgeFlow[e];
            baseNodeSurf[g.To[e]] += resA.Ue.EdgeFlow[e];
        }

        // Compact blocks [bx, by, zoneId, baseSurfFlow]
        var blocksOut = new int[blocks.Length][];
        for (int bi = 0; bi < blocks.Length; bi++)
        {
            int zi = blockToZone[bi];
            double normWidth = Math.Max(1.0, Math.Sqrt(zones[zi].BlockCount));
            blocksOut[bi] = [blocks[bi].Bx, blocks[bi].By, zi, (int)Math.Round(baseNodeSurf[zi] * 0.5 / normWidth)];
        }

        // Simulated highway edges [x0, y0, x1, y1, lanes, flow, vc] (peak direction per undirected link)
        var hwOut = new List<double[]>();
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.Highway) continue;
            int u = g.From[e], v = g.To[e];
            if (u > v) continue;
            double cap = Math.Max(1.0, g.CapacityPerHour[e]);
            double flow = resA.Ue.EdgeFlow[e];
            for (int r = g.Head[v]; r < g.Head[v + 1]; r++)
            {
                if (g.To[r] == u && g.Layer[r] == EdgeLayer.Highway)
                {
                    if (resA.Ue.EdgeFlow[r] > flow) flow = resA.Ue.EdgeFlow[r];
                    break;
                }
            }
            hwOut.Add([
                Math.Round(g.NodeX[u] / 256.0, 2),
                Math.Round(g.NodeY[u] / 256.0, 2),
                Math.Round(g.NodeX[v] / 256.0, 2),
                Math.Round(g.NodeY[v] / 256.0, 2),
                Math.Round(cap / np.HighwayLaneCapacity, 1),
                Math.Round(flow),
                Math.Round(flow / cap, 2),
            ]);
        }

        // Simulated Major Arterial quadtree edges [x0, y0, x1, y1, flow, vc]
        var artOut = new List<double[]>();
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.MajorArterial) continue;
            int u = g.From[e], v = g.To[e];
            if (u > v) continue;
            double cap = Math.Max(1.0, g.CapacityPerHour[e]);
            double flow = resA.Ue.EdgeFlow[e];
            for (int r = g.Head[v]; r < g.Head[v + 1]; r++)
            {
                if (g.To[r] == u && g.Layer[r] == EdgeLayer.MajorArterial)
                {
                    if (resA.Ue.EdgeFlow[r] > flow) flow = resA.Ue.EdgeFlow[r];
                    break;
                }
            }
            artOut.Add([
                Math.Round(g.NodeX[u] / 256.0, 2),
                Math.Round(g.NodeY[u] / 256.0, 2),
                Math.Round(g.NodeX[v] / 256.0, 2),
                Math.Round(g.NodeY[v] / 256.0, 2),
                Math.Round(flow),
                Math.Round(flow / cap, 2),
            ]);
        }

        // Compact rail lines [x0, y0, x1, y1, kind] (will be 8-dir diagonalized cleanly by build_8dir_nyc_rail.py)
        var railOut = new List<int[]>();
        if (File.Exists(railCsv))
        {
            foreach (var line in File.ReadLines(railCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var p = line.Split(',');
                int k = p[0].Trim() switch { "subway" => 0, "light_rail" => 1, "commuter" => 2, _ => -1 };
                if (k >= 0) railOut.Add([int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), k]);
            }
        }

        object? realAcsObj = null;
        if (File.Exists(acsPath))
            realAcsObj = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(acsPath));

        var payload = new
        {
            meta = new
            {
                engineVersion = "4C", windLabel,
                zones = z,
                blocks = blocks.Length,
                pumas = pumaTruth.Count,
                pop = Math.Round(blocks.Sum(b => b.Residents)),
                homes = Math.Round(blocks.Sum(b => b.Homes)),
                jobs = Math.Round(blocks.Sum(b => b.Jobs)),
                peoplePerHome = Math.Round(blocks.Sum(b => b.Residents) / Math.Max(1.0, blocks.Sum(b => b.Homes)), 2),
            },
            realAcs = realAcsObj,
            modelStrict = resA.Summary,
            modelTimetable = resB.Summary,
            blocks = blocksOut,
            highways = hwOut,
            arterials = artOut,
            quadCells = quadCells,
            railLines = railOut,
            gateways = gateways.Select(gw => new
            {
                name = gw.Name,
                kind = gw.Kind.ToString().ToLowerInvariant(),
                x = Math.Round(zones[gw.ZoneId].CenterXCells / 256.0, 1),
                y = Math.Round(zones[gw.ZoneId].CenterYCells / 256.0, 1),
                cap = Math.Round(gw.CapacityWeight, 2),
            }).ToArray(),
            zones = zonesOut,
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload));
        Console.WriteLine($"Wrote {Path.GetFullPath(outPath)} ({new FileInfo(outPath).Length / 1024.0:F0} KB)");
    }

    private static (double CarR, double CarMae, double RentLogR, double ValLogR, List<object> RegionRows) ValidatePumas(
        Zone[] zones, double[] homes, string[] zonePuma,
        MultiModeResult mm, MarketEquilibrium eq, Dictionary<string, NycPumaTruth> truth)
    {
        var carNum = new Dictionary<string, double>();
        var rentNum = new Dictionary<string, double>();
        var den = new Dictionary<string, double>();
        for (int i = 0; i < zones.Length; i++)
        {
            string p = zonePuma[i];
            if (string.IsNullOrEmpty(p)) continue;
            double w = Math.Max(1.0, homes[i]);
            carNum[p] = carNum.GetValueOrDefault(p) + mm.CarOwnership[i] * w;
            rentNum[p] = rentNum.GetValueOrDefault(p) + eq.Rent[i] * w;
            den[p] = den.GetValueOrDefault(p) + w;
        }
        var rows = new List<(string Puma, string Reg, string Name, double PredCar, double RealCar, double PredRent, double RealRent, double RealVal, double Hh)>();
        foreach (var (p, d) in den)
        {
            if (!truth.TryGetValue(p, out var t) || t.OccUnits <= 0) continue;
            rows.Add((p, t.Region, t.Name, carNum[p] / d, t.CarOwnShare, rentNum[p] / d, t.MedRentPerRoom, t.MedValPerRoom, t.OccUnits));
        }
        if (rows.Count < 10) return (0, 0, 0, 0, []);

        static double Corr(IList<double> a, IList<double> b)
        {
            double ma = a.Average(), mb = b.Average(), s = 0, da = 0, db = 0;
            for (int i = 0; i < a.Count; i++) { double x = a[i] - ma, y = b[i] - mb; s += x * y; da += x * x; db += y * y; }
            return da > 0 && db > 0 ? s / Math.Sqrt(da * db) : 0;
        }

        double carR = Corr(rows.Select(r => r.PredCar).ToList(), rows.Select(r => r.RealCar).ToList());
        double carMae = rows.Average(r => Math.Abs(r.PredCar - r.RealCar));
        double predCarW = rows.Sum(r => r.PredCar * r.Hh) / rows.Sum(r => r.Hh);
        double realCarW = rows.Sum(r => r.RealCar * r.Hh) / rows.Sum(r => r.Hh);

        var rentRows = rows.Where(r => r.RealRent > 0 && r.RealVal > 0).ToList();
        double rentLogR = Corr(rentRows.Select(r => Math.Log(Math.Max(1.0, r.PredRent))).ToList(), rentRows.Select(r => Math.Log(r.RealRent)).ToList());
        double valLogR = Corr(rentRows.Select(r => Math.Log(Math.Max(1.0, r.PredRent))).ToList(), rentRows.Select(r => Math.Log(r.RealVal)).ToList());

        Console.WriteLine($"  PUMA Validation (N={rows.Count} PUMAs):");
        Console.WriteLine($"    Car Ownership: Pred={100 * predCarW:F1}% vs Real={100 * realCarW:F1}% | Pearson r={carR:F3} | MAE={100 * carMae:F1} pp");
        Console.WriteLine($"    Housing Market (zero coastal term!): Log Rent/Room r={rentLogR:F3} | Log Home Value/Room r={valLogR:F3}");

        Console.WriteLine($"    {"Region",-18} {"PredCar",8} {"RealCar",8} {"Diff",7}");
        var regOut = new List<object>();
        foreach (var grp in rows.GroupBy(r => r.Reg).OrderBy(g => g.Sum(x => x.RealCar * x.Hh) / g.Sum(x => x.Hh)))
        {
            double hh = grp.Sum(x => x.Hh);
            double pc = 100.0 * grp.Sum(x => x.PredCar * x.Hh) / hh;
            double rc = 100.0 * grp.Sum(x => x.RealCar * x.Hh) / hh;
            Console.WriteLine($"    {grp.Key,-18} {pc,7:F1}% {rc,7:F1}% {pc - rc,+6:F1}pp");
            regOut.Add(new { region = grp.Key, predCar = Math.Round(pc, 1), realCar = Math.Round(rc, 1) });
        }
        return (carR, carMae, rentLogR, valLogR, regOut);
    }

    public static void RunAutoExitCrossCity()
    {
        Console.WriteLine("==============================================================================");
        Console.WriteLine("  CROSS-CITY ZERO-RETUNING TEST OF LA AUTO-EXIT ALGORITHM E5");
        Console.WriteLine("  (1.40-6.50 km, R=2 blk, ref=450, art snap 20%, cap 900/1800/3600 veh/h)");
        Console.WriteLine("==============================================================================\n");

        var specs = new (string Key, string Title, string Dir, string Prefix, int Zones, MultiModeParams Mp)[]
        {
            ("dfw", "DFW (400z · Test B)", "tools/network-bench/out/dfw", "dfw", 400,
                new MultiModeParams(UrbanRailWaitMin: 7.5, CommuterRailWaitMin: 18.0)),
            ("london", "Greater London (450z · Test B UK)", "tools/network-bench/out/london", "london", 450,
                new MultiModeParams(CarEraCost: 1.40, DowntownParkingPenalty: 0.55, AscWalk: -1.15, BikeAccessShare: 0.50, AscBike: 0.95)),
            ("nyc", "Greater NYC (450z · Test B)", "tools/network-bench/out/nyc", "nyc", 450,
                new MultiModeParams(UrbanRailWaitMin: 2.5, CommuterRailWaitMin: 6.0)),
        };

        foreach (var s in specs)
        {
            Console.WriteLine($"\n--- {s.Title} ---");
            RunOneCityComparison(s.Key, s.Dir, s.Prefix, s.Zones, s.Mp);
        }
    }

    private static void RunOneCityComparison(string cityKey, string dir, string prefix, int targetZones, MultiModeParams mp)
    {
        string blocksCsv = Path.Combine(dir, $"{prefix}_blocks.csv");
        string hwCsv = Path.Combine(dir, $"{prefix}_highways.csv");
        string artCsv = Path.Combine(dir, $"{prefix}_arterials.csv");
        string railCsv = Path.Combine(dir, $"{prefix}_rail.csv");
        string pumaCsv = Path.Combine(dir, $"{prefix}_puma_truth.csv");
        var blocks = LoadBlocks(blocksCsv);
        var pumaTruth = LoadPumaTruth(pumaCsv);
        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        var sp = new ShoppingParams();
        var fp = new FreightParams();
        const double PeakCarVehPerCarCommuter = 0.225;

        (double CommMin, double CarOwn, double HwVmt, double ArtVmt, double LocVmt, double CarShare, double RailShare, double BusShare, double WalkShare, double RentR, double CarR, double[] Rents, double[] Cars)
            SolveVariant(string label, bool useAutoExits)
        {
            var (g, zones, zonePuma, _, blockToZone, _) = BuildNycQuadGraph(blocks, hwCsv, artCsv, np, targetZones, useAutoExits);
            int z = zones.Length;
            var homes = new double[z];
            var jobs = new double[z];
            for (int i = 0; i < z; i++)
            {
                jobs[i] = zones[i].Jobs;
                foreach (int bi in zones[i].MemberBlocks) homes[i] += blocks[bi].Homes;
            }
            var uniformAmenity = Enumerable.Repeat(1.0, z).ToArray();
            var (cityGateways, cityFreightRail) = BuildCityFreightInfra(prefix, zones);
            var (urbanLinks, commLinks, hasUrban, hasComm) = LoadNycRailNetwork(railCsv, blocks, blockToZone, zones, mp);

            void ComputeSurfaceOnly(double[] edgeTimeSec, double[] surfTime, double[] surfDist)
            {
                var surfOnlyCost = new double[g.EdgeCount];
                for (int e = 0; e < g.EdgeCount; e++)
                    surfOnlyCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector
                        ? double.PositiveInfinity : edgeTimeSec[e];
                TrafficAssignment.AllOrNothing(g, zones, surfOnlyCost, null, null, surfTime, surfDist);
            }

            var ffEdge = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffEdge, np);
            var carTime = new double[z * z];
            var carDist = new double[z * z];
            var surfTime = new double[z * z];
            var surfDist = new double[z * z];
            TrafficAssignment.AllOrNothing(g, zones, ffEdge, null, null, carTime, carDist);
            ComputeSurfaceOnly(ffEdge, surfTime, surfDist);

            var mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp);
            var shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
            var fr = FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, cityGateways, cityFreightRail, fp);
            var effAm = ShoppingModel.CombineAmenity(uniformAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
            var dampedOd = (double[])eq.CommuteOd.Clone();
            AssignmentResult ue = null!;
            double[] lastPeakCar = null!;
            for (int pass = 0; pass < 3; pass++)
            {
                var peakCar = new double[z * z];
                for (int k = 0; k < z * z; k++)
                {
                    double carComm = dampedOd[k] * mm.ModeShares[(int)TravelMode.Car][k];
                    double shopCar = shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]);
                    peakCar[k] = carComm * PeakCarVehPerCarCommuter + shopCar + fr.TotalFreightPceOd[k];
                }
                lastPeakCar = peakCar;
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peakCar, np, maxIters: 14, targetRelGap: 0.010);
                carTime = ue.OdTimeSec;
                carDist = ue.OdDistMeters;
                ComputeSurfaceOnly(ue.EdgeTimeSec, surfTime, surfDist);
                var destCars = MultiMode.ComputeDestCarArrivals(zones, dampedOd, mm.ModeShares[(int)TravelMode.Car]);
                mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp, destCars);
                shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
                fr = FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, cityGateways, cityFreightRail, fp);
                effAm = ShoppingModel.CombineAmenity(uniformAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
                for (int k = 0; k < dampedOd.Length; k++) dampedOd[k] = 0.5 * dampedOd[k] + 0.5 * eq.CommuteOd[k];
            }

            MultiMode.SummarizeModes(mm, zones, eq.CommuteOd, carDist, surfDist);
            double totComm = Math.Max(1.0, mm.ModeTotalCommuters.Sum());
            double meanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / totComm;
            double carOwn = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarOwnership[i]) / Math.Max(1.0, homes.Sum());

            double hwVmt = 0, artVmt = 0, locVmt = 0;
            for (int o = 0; o < z; o++)
                if (lastPeakCar[o * z + o] > 0) locVmt += lastPeakCar[o * z + o] * (zones[o].IntraDistanceMeters / 1000.0);
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (g.Layer[e] == EdgeLayer.ZoneConnector || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double vmt = ue.EdgeFlow[e] * g.LengthMeters[e] / 1000.0;
                if (g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Connector) hwVmt += vmt;
                else if (g.Layer[e] == EdgeLayer.MajorArterial) artVmt += vmt;
                else locVmt += vmt;
            }
            double totVmt = Math.Max(1.0, hwVmt + artVmt + locVmt);

            // PUMA-level correlation vs real truth
            var pPredRent = new Dictionary<string, (double Num, double Den)>();
            var pPredCar = new Dictionary<string, (double Num, double Den)>();
            for (int i = 0; i < z; i++)
            {
                string pm = zonePuma[i];
                if (!pumaTruth.ContainsKey(pm) || homes[i] <= 0) continue;
                var rr = pPredRent.GetValueOrDefault(pm);
                pPredRent[pm] = (rr.Num + eq.Rent[i] * homes[i], rr.Den + homes[i]);
                var cc = pPredCar.GetValueOrDefault(pm);
                pPredCar[pm] = (cc.Num + mm.CarOwnership[i] * homes[i], cc.Den + homes[i]);
            }
            var rPairs = pPredRent.Where(kv => kv.Value.Den > 0 && pumaTruth[kv.Key].MedRentPerRoom > 0)
                .Select(kv => (Math.Log(kv.Value.Num / kv.Value.Den), Math.Log(pumaTruth[kv.Key].MedRentPerRoom))).ToArray();
            var cPairs = pPredCar.Where(kv => kv.Value.Den > 0)
                .Select(kv => (kv.Value.Num / kv.Value.Den, pumaTruth[kv.Key].CarOwnShare)).ToArray();
            double Pearson((double X, double Y)[] arr)
            {
                if (arr.Length < 3) return 0;
                double mx = arr.Average(p => p.X), my = arr.Average(p => p.Y);
                double sxy = 0, sxx = 0, syy = 0;
                foreach (var p in arr) { double dx = p.X - mx, dy = p.Y - my; sxy += dx * dy; sxx += dx * dx; syy += dy * dy; }
                return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
            }
            double rentR = Pearson(rPairs), carR = Pearson(cPairs);
            double carSh = 100.0 * mm.ModeTotalCommuters[(int)TravelMode.Car] / totComm;
            double railSh = 100.0 * (mm.ModeTotalCommuters[(int)TravelMode.UrbanRail] + mm.ModeTotalCommuters[(int)TravelMode.CommuterRail]) / totComm;
            double busSh = 100.0 * mm.ModeTotalCommuters[(int)TravelMode.Bus] / totComm;
            double walkSh = 100.0 * mm.ModeTotalCommuters[(int)TravelMode.Walk] / totComm;
            Console.WriteLine($"  {label,-22} Comm={meanMin,5:F2}m CarOwn={carOwn * 100,5:F1}% VMT={100 * hwVmt / totVmt,4:F1}/{100 * artVmt / totVmt,4:F1}/{100 * locVmt / totVmt,4:F1}% | Car={carSh,4:F1}% Rail={railSh,4:F1}% Bus={busSh,4:F1}% Walk={walkSh,4:F1}% | r(rent)={rentR:F3} r(car)={carR:F3}");
            return (meanMin, carOwn, 100 * hwVmt / totVmt, 100 * artVmt / totVmt, 100 * locVmt / totVmt, carSh, railSh, busSh, walkSh, rentR, carR, eq.Rent, mm.CarOwnership);
        }

        var b = SolveVariant("Baseline (all-node)", false);
        var a = SolveVariant("E5 Auto Exits", true);
        double CorrArr(double[] x, double[] y)
        {
            double mx = x.Average(), my = y.Average();
            double sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < x.Length; i++) { double dx = x[i] - mx, dy = y[i] - my; sxy += dx * dy; sxx += dx * dx; syy += dy * dy; }
            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
        }
        Console.WriteLine($"  Delta (E5 vs Base):    Comm={a.CommMin - b.CommMin:+0.00;-0.00}m CarOwn={(a.CarOwn - b.CarOwn) * 100:+0.00;-0.00}pp HwyVMT={a.HwVmt - b.HwVmt:+0.0;-0.0}pp | zone r(rent)={CorrArr(b.Rents, a.Rents):F4} r(car)={CorrArr(b.Cars, a.Cars):F4}");
    }

    private static (UnifiedGraph Graph, Zone[] Zones, string[] ZonePuma, string[] ZoneRegion, int[] BlockToZone, int[][] QuadCells)
        BuildNycQuadGraph(NycBlock[] blocks, string hwCsv, string artCsv, NetworkParams p, int targetZones, bool useAutoExits = false)
    {
        const int GridSize = 256;
        const int BlockCells = 256;
        const double BlockMeters = 768.0;

        var gridToBlock = new int[GridSize, GridSize];
        for (int y = 0; y < GridSize; y++)
        for (int x = 0; x < GridSize; x++)
            gridToBlock[x, y] = -1;

        var root = new LeafNode { X0 = 0, Y0 = 0, Size = GridSize };
        for (int i = 0; i < blocks.Length; i++)
        {
            var b = blocks[i];
            gridToBlock[b.Bx, b.By] = i;
            root.Blocks.Add(i);
            root.Weight += b.Residents + b.Jobs;
        }

        // Adaptive quadtree partitioning (identical algorithm to QuadGraphBuilder)
        var pq = new PriorityQueue<LeafNode, double>();
        var finalLeaves = new List<LeafNode>(targetZones);
        void EnqueueOrKeep(LeafNode leaf)
        {
            if (leaf.Blocks.Count == 0) return;
            if (leaf.Size > 1 && leaf.Blocks.Count > 1) pq.Enqueue(leaf, -leaf.Weight);
            else finalLeaves.Add(leaf);
        }
        EnqueueOrKeep(root);
        while (pq.Count > 0 && pq.Count + finalLeaves.Count < targetZones)
        {
            var leaf = pq.Dequeue();
            int half = leaf.Size / 2;
            var children = new LeafNode[4];
            for (int c = 0; c < 4; c++)
                children[c] = new LeafNode { X0 = leaf.X0 + (c & 1) * half, Y0 = leaf.Y0 + ((c >> 1) & 1) * half, Size = half };
            foreach (int bi in leaf.Blocks)
            {
                var b = blocks[bi];
                int cx = b.Bx >= leaf.X0 + half ? 1 : 0;
                int cy = b.By >= leaf.Y0 + half ? 1 : 0;
                var ch = children[(cy << 1) | cx];
                ch.Blocks.Add(bi);
                ch.Weight += b.Residents + b.Jobs;
            }
            for (int c = 0; c < 4; c++) EnqueueOrKeep(children[c]);
        }
        while (pq.Count > 0) finalLeaves.Add(pq.Dequeue());
        finalLeaves.Sort((a, b) => a.Y0 != b.Y0 ? a.Y0.CompareTo(b.Y0) : a.X0.CompareTo(b.X0));

        int z = finalLeaves.Count;
        var zones = new Zone[z];
        var zonePuma = new string[z];
        var zoneRegion = new string[z];
        var blockToZone = new int[blocks.Length];
        var nodeX = new List<double>(z + 8000);
        var nodeY = new List<double>(z + 8000);
        var graphBlocks = new BlockInfo[blocks.Length];

        for (int zi = 0; zi < z; zi++)
        {
            var lf = finalLeaves[zi];
            double res = 0, wkr = 0, job = 0, comm = 0, serv = 0, wx = 0, wy = 0, wsum = 0;
            var pumaCounts = new Dictionary<string, double>();
            var regCounts = new Dictionary<string, double>();
            foreach (int bi in lf.Blocks)
            {
                var b = blocks[bi];
                blockToZone[bi] = zi;
                double w = Math.Max(1.0, b.Residents + b.Jobs);
                double xc = b.Bx * BlockCells + 128.0;
                double yc = b.By * BlockCells + 128.0;
                wx += xc * w; wy += yc * w; wsum += w;
                res += b.Residents; wkr += b.Workers; job += b.Jobs;
                comm += b.Commercial; serv += b.Services;
                pumaCounts[b.Puma] = pumaCounts.GetValueOrDefault(b.Puma) + w;
                regCounts[b.Region] = regCounts.GetValueOrDefault(b.Region) + w;
                graphBlocks[bi] = new BlockInfo(bi, b.Bx, b.By, zi, xc, yc, b.Residents, b.Homes, b.Jobs, b.Commercial, b.Services, b.Office, b.Industrial);
            }
            double cxCells = wx / wsum, cyCells = wy / wsum;
            int centroidBlock = lf.Blocks[0];
            double bestD2 = double.PositiveInfinity;
            foreach (int bi in lf.Blocks)
            {
                double dx = graphBlocks[bi].XCells - cxCells, dy = graphBlocks[bi].YCells - cyCells;
                if (dx * dx + dy * dy < bestD2) { bestD2 = dx * dx + dy * dy; centroidBlock = bi; }
            }
            double intraM = Math.Max(384.0, 0.52 * Math.Sqrt(lf.Blocks.Count) * BlockMeters);
            zones[zi] = new Zone(zi, centroidBlock, zi, cxCells, cyCells, res, wkr, job, lf.Blocks.Count, intraM, lf.Blocks.ToArray(), comm, serv);
            zonePuma[zi] = pumaCounts.MaxBy(kv => kv.Value).Key;
            zoneRegion[zi] = regCounts.MaxBy(kv => kv.Value).Key;
            nodeX.Add(cxCells);
            nodeY.Add(cyCells);
        }

        var edgeList = new List<(int U, int V, double LenM, double FfSec, double Cap, EdgeLayer Layer)>(z * 12);
        void AddDir(int u, int v, double lenM, double speedKmh, double cap, EdgeLayer layer, double extraSec = 0)
        {
            double ff = (lenM * 3.6 / speedKmh) + extraSec;
            edgeList.Add((u, v, lenM, ff, cap, layer));
        }

        // 1. Porous surface faces ONLY across directly adjacent land-to-land block borders (water blocks stay strictly non-porous!)
        var faceCounts = new Dictionary<(int A, int B), int>();
        int[] dxs = [1, 0], dys = [0, 1];
        for (int bi = 0; bi < blocks.Length; bi++)
        {
            int bx = blocks[bi].Bx, by = blocks[bi].By;
            int za = blockToZone[bi];
            for (int d = 0; d < 2; d++)
            {
                int nx = bx + dxs[d], ny = by + dys[d];
                if ((uint)nx >= GridSize || (uint)ny >= GridSize) continue;
                int nb = gridToBlock[nx, ny];
                if (nb < 0) continue;
                int zb = blockToZone[nb];
                if (za == zb) continue;
                var key = za < zb ? (za, zb) : (zb, za);
                faceCounts[key] = faceCounts.GetValueOrDefault(key) + 1;
            }
        }
        var zoneDens = new double[z];
        for (int i = 0; i < z; i++) zoneDens[i] = MultiMode.ZoneBuiltDensity(zones[i]);
        double NodeDens(int nid) => nid < z ? zoneDens[nid] : 6500.0;

        foreach (var ((za, zb), faces) in faceCounts)
        {
            double distM = Math.Max(BlockMeters, Math.Sqrt(Math.Pow(zones[za].CenterXCells - zones[zb].CenterXCells, 2) + Math.Pow(zones[za].CenterYCells - zones[zb].CenterYCells, 2)) * 3.0);
            double cap = faces * p.SurfaceCapacityPerFace;
            double surfSpd = MultiMode.DensitySurfaceSpeedKmh(p.SurfaceSpeedKmh, 0.5 * (zoneDens[za] + zoneDens[zb]));
            AddDir(za, zb, distM, surfSpd, cap, EdgeLayer.PorousSurface);
            AddDir(zb, za, distM, surfSpd, cap, EdgeLayer.PorousSurface);
        }

        // 2. Explicit Major Arterials (INCLUDING water-crossing bridges/tunnels like Brooklyn, Manhattan, Williamsburg, Queensboro!)
        // Water blocks along bridges get explicit bridge nodes so traffic crosses rivers ONLY on real bridges!
        var bridgeNodeId = new Dictionary<(int Bx, int By), int>();
        int GetArterialNode(int bx, int by)
        {
            int bi = gridToBlock[bx, by];
            if (bi >= 0) return blockToZone[bi];
            if (bridgeNodeId.TryGetValue((bx, by), out int existing)) return existing;
            int id = nodeX.Count;
            nodeX.Add(bx * BlockCells + 128.0);
            nodeY.Add(by * BlockCells + 128.0);
            bridgeNodeId[(bx, by)] = id;
            return id;
        }
        var artAgg = new Dictionary<(int A, int B), (double Lanes, bool IsTrunk)>();
        if (File.Exists(artCsv))
        {
            foreach (var line in File.ReadLines(artCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                int x0 = int.Parse(parts[0]), y0 = int.Parse(parts[1]), x1 = int.Parse(parts[2]), y1 = int.Parse(parts[3]);
                double lanes = double.Parse(parts[4], CultureInfo.InvariantCulture);
                bool isTrunk = parts[5] == "1";
                int u = GetArterialNode(x0, y0);
                int v = GetArterialNode(x1, y1);
                if (u == v) continue;
                var key = u < v ? (u, v) : (v, u);
                if (artAgg.TryGetValue(key, out var prev))
                    artAgg[key] = (prev.Lanes + lanes, prev.IsTrunk || isTrunk);
                else
                    artAgg[key] = (lanes, isTrunk);
            }
        }
        foreach (var ((u, v), (lanes, isTrunk)) in artAgg)
        {
            double distM = Math.Max(BlockMeters, Math.Sqrt(Math.Pow(nodeX[u] - nodeX[v], 2) + Math.Pow(nodeY[u] - nodeY[v], 2)) * 3.0);
            double baseSpd = isTrunk ? 58.0 : 48.0;
            double spd = MultiMode.DensityArterialSpeedKmh(baseSpd, 0.5 * (NodeDens(u) + NodeDens(v)));
            double cap = Math.Min(lanes, 12.0) * p.ArterialLaneCapacity;
            AddDir(u, v, distM, spd, cap, EdgeLayer.MajorArterial);
            AddDir(v, u, distM, spd, cap, EdgeLayer.MajorArterial);
        }

        // 3. Explicit Highways + Highway Bridges & Tunnels (GW Bridge, Lincoln/Holland/Midtown/Battery Tunnels, Verrazzano, etc.!)
        var hwNodeId = new Dictionary<(int Bx, int By), int>();
        var hwRawEdges = new List<((int Bx, int By) A, (int Bx, int By) B, double Lanes)>();
        var artNodes = new HashSet<(int Bx, int By)>();
        if (useAutoExits && File.Exists(artCsv))
        {
            foreach (var line in File.ReadLines(artCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                artNodes.Add((int.Parse(parts[0]), int.Parse(parts[1])));
                artNodes.Add((int.Parse(parts[2]), int.Parse(parts[3])));
            }
        }

        int GetHwNode(int bx, int by)
        {
            if (hwNodeId.TryGetValue((bx, by), out int id)) return id;
            id = nodeX.Count;
            nodeX.Add(bx * BlockCells + 128.0);
            nodeY.Add(by * BlockCells + 128.0);
            hwNodeId[(bx, by)] = id;
            if (!useAutoExits)
            {
                // Original NycBench: connect every highway node on any land block with 5000 veh/h ramp
                int bi = gridToBlock[bx, by];
                if (bi >= 0)
                {
                    int zi = blockToZone[bi];
                    double dM = Math.Max(250.0, Math.Sqrt(Math.Pow(nodeX[id] - zones[zi].CenterXCells, 2) + Math.Pow(nodeY[id] - zones[zi].CenterYCells, 2)) * 3.0);
                    AddDir(zi, id, dM, 45.0, 5000.0, EdgeLayer.Ramp, p.RampPenaltySeconds);
                    AddDir(id, zi, dM, 45.0, 5000.0, EdgeLayer.Ramp, p.RampPenaltySeconds);
                }
            }
            return id;
        }
        if (File.Exists(hwCsv))
        {
            foreach (var line in File.ReadLines(hwCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                int x0 = int.Parse(parts[0]), y0 = int.Parse(parts[1]), x1 = int.Parse(parts[2]), y1 = int.Parse(parts[3]);
                double lanes = double.Parse(parts[4], CultureInfo.InvariantCulture);
                int u = GetHwNode(x0, y0);
                int v = GetHwNode(x1, y1);
                if (u == v) continue;
                hwRawEdges.Add(((x0, y0), (x1, y1), lanes));
                double distM = Math.Max(BlockMeters, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) * BlockMeters);
                double cap = lanes * p.HighwayLaneCapacity;
                int b0 = gridToBlock[x0, y0], b1 = gridToBlock[x1, y1];
                double d0 = b0 >= 0 ? zoneDens[blockToZone[b0]] : 6500.0;
                double d1 = b1 >= 0 ? zoneDens[blockToZone[b1]] : 6500.0;
                double hwSpd = MultiMode.DensityHighwaySpeedKmh(p.HighwaySpeedKmh, 0.5 * (d0 + d1));
                AddDir(u, v, distM, hwSpd, cap, EdgeLayer.Highway);
                AddDir(v, u, distM, hwSpd, cap, EdgeLayer.Highway);
            }
        }

        if (useAutoExits && hwRawEdges.Count > 0)
        {
            // Adapt CSV highway nodes and population to the same E5 generator as HighwayPlan.
            var activity = new CityDocument(EditorConstants.DefaultCitySize, EditorConstants.DefaultCitySize);
            foreach (var b in blocks)
                activity.Placements.Add(new(b.Bx * BlockCells, b.By * BlockCells)
                {
                    Source = new(b.Residents, b.Homes, b.Jobs, b.Office, b.Commercial, b.Industrial, b.Services)
                });

            var paths = Enumerable.Range(0, nodeX.Count).Select(_ => new List<int>()).ToList();
            var crossings = new Dictionary<int, HighwayExit>();
            var arterials = new HashSet<int>();
            foreach (var (pt, id) in hwNodeId)
            {
                if (gridToBlock[pt.Bx, pt.By] >= 0) crossings[id] = new(nodeX[id], nodeY[id], 1, 0);
                if (artNodes.Contains(pt)) arterials.Add(id);
            }
            foreach (var edge in hwRawEdges)
            {
                int a = hwNodeId[edge.A], b = hwNodeId[edge.B];
                if (paths[a].Contains(b)) continue;
                paths[a].Add(b);
                paths[b].Add(a);
            }
            double Meters(int a, int b) => EditorConstants.CellSizeMeters *
                Math.Sqrt(Math.Pow(nodeX[a] - nodeX[b], 2) + Math.Pow(nodeY[a] - nodeY[b], 2));
            var exits = new Dictionary<int, HighwayExit>();
            AutoHighwayExits.Generate(activity, paths, crossings, arterials, Meters, exits);
            foreach (var (id, exit) in exits)
            {
                int bi = gridToBlock[(int)(exit.X / BlockCells), (int)(exit.Y / BlockCells)];
                int zi = blockToZone[bi];
                double cap = exit.Ramps!.Value.Entry;
                double dM = Math.Max(250.0, Meters(zi, id));
                AddDir(zi, id, dM, 45.0, cap, EdgeLayer.Ramp, p.RampPenaltySeconds);
                AddDir(id, zi, dM, 45.0, cap, EdgeLayer.Ramp, p.RampPenaltySeconds);
            }
            int high = exits.Values.Count(e => e.Ramps?.Entry == 3600);
            Console.WriteLine($"  E5 Auto Exits: {exits.Count} | 1800: {exits.Count - high}, 3600: {high}");
        }

        // Pack into CSR UnifiedGraph
        int n = nodeX.Count;
        int m = edgeList.Count;
        var outCount = new int[n];
        foreach (var e in edgeList) outCount[e.U]++;
        var head = new int[n + 1];
        for (int i = 0; i < n; i++) head[i + 1] = head[i] + outCount[i];
        var cursor = (int[])head.Clone();
        var from = new int[m];
        var to = new int[m];
        var lenM = new double[m];
        var ffSec = new double[m];
        var capArr = new double[m];
        var layerArr = new EdgeLayer[m];
        foreach (var e in edgeList)
        {
            int idx = cursor[e.U]++;
            from[idx] = e.U; to[idx] = e.V; lenM[idx] = e.LenM; ffSec[idx] = e.FfSec; capArr[idx] = e.Cap; layerArr[idx] = e.Layer;
        }

        var quadCells = finalLeaves.Select(lf => new[] { lf.X0, lf.Y0, lf.Size }).ToArray();
        var graph = new UnifiedGraph(nodeX.ToArray(), nodeY.ToArray(), head, from, to, lenM, ffSec, capArr, layerArr, graphBlocks, gridToBlock);
        var (rawHwKm, smHwKm) = QuadGraphBuilder.SmoothHighwayChainLengths(graph, iters: 2);
        Console.WriteLine($"  Smoothed 8-dir highway lengths (2-iter 1-2-1): {rawHwKm * 0.5:F0} km -> {smHwKm * 0.5:F0} km ({100.0 * (smHwKm / Math.Max(1.0, rawHwKm) - 1.0):+0.0;-0.0}%)");
        return (graph, zones, zonePuma, zoneRegion, blockToZone, quadCells);
    }

    /// <summary>
    /// Loads NYC Subway, Light Rail, and Commuter Rail while tracing across water-tunnel blocks (Hudson & East River tubes!)
    /// so river crossings never break rail connectivity between Manhattan, Brooklyn, Queens, Bronx, and New Jersey.
    /// </summary>
    private static (List<RailLink> UrbanLinks, List<RailLink> CommLinks, bool[] HasUrban, bool[] HasComm)
        LoadNycRailNetwork(string railCsv, NycBlock[] blocks, int[] blockToZone, Zone[] zones, MultiModeParams mp)
    {
        int z = zones.Length;
        var hasUrban = new bool[z];
        var hasComm = new bool[z];
        var blockZoneMap = new Dictionary<(int Bx, int By), int>(blocks.Length);
        for (int i = 0; i < blocks.Length; i++) blockZoneMap[(blocks[i].Bx, blocks[i].By)] = blockToZone[i];

        // Build block-level adjacency per rail layer (subway/light_rail vs commuter) preserving trunk LineCount!
        var urbanAdj = new Dictionary<(int, int), List<((int, int) To, bool IsSubway, int Lines)>>();
        var commAdj = new Dictionary<(int, int), List<((int, int) To, int Lines)>>();

        foreach (var line in File.ReadLines(railCsv).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',');
            string kind = parts[0].Trim();
            var a = (int.Parse(parts[1]), int.Parse(parts[2]));
            var b = (int.Parse(parts[3]), int.Parse(parts[4]));
            int lines = parts.Length >= 7 && int.TryParse(parts[6].Trim(), out int lc) ? Math.Max(1, lc) : 1;
            if (a == b) continue;
            if (kind is "subway" or "light_rail")
            {
                bool sub = kind == "subway";
                if (!urbanAdj.TryGetValue(a, out var la)) urbanAdj[a] = la = new();
                if (!urbanAdj.TryGetValue(b, out var lb)) urbanAdj[b] = lb = new();
                la.Add((b, sub, lines)); lb.Add((a, sub, lines));
            }
            else if (kind == "commuter")
            {
                if (!commAdj.TryGetValue(a, out var la)) commAdj[a] = la = new();
                if (!commAdj.TryGetValue(b, out var lb)) commAdj[b] = lb = new();
                la.Add((b, lines)); lb.Add((a, lines));
            }
        }

        // Collapse block-level rail graphs (including river tunnels!) onto zone-to-zone RailLinks via short BFS across water
        var urbanMap = new Dictionary<(int A, int B), (double BestSpeed, bool IsSubway, int Lines)>();
        foreach (var (start, _) in urbanAdj)
        {
            if (!blockZoneMap.TryGetValue(start, out int z0)) continue;
            hasUrban[z0] = true;
            var q = new Queue<((int, int) Pos, int Steps, bool AnySub, int MaxLines)>();
            var vis = new HashSet<(int, int)> { start };
            q.Enqueue((start, 0, false, 1));
            while (q.Count > 0)
            {
                var (cur, steps, anySub, curL) = q.Dequeue();
                if (steps >= 6) continue;
                if (!urbanAdj.TryGetValue(cur, out var nbrs)) continue;
                foreach (var (nxt, isSub, eLines) in nbrs)
                {
                    if (!vis.Add(nxt)) continue;
                    bool sub = anySub || isSub;
                    int ml = Math.Max(curL, eLines);
                    if (blockZoneMap.TryGetValue(nxt, out int z1))
                    {
                        hasUrban[z1] = true;
                        if (z1 != z0)
                        {
                            var key = z0 < z1 ? (z0, z1) : (z1, z0);
                            double spd = sub ? mp.SubwaySpeedKmh : mp.LightRailSpeedKmh;
                            if (!urbanMap.TryGetValue(key, out var prev))
                                urbanMap[key] = (spd, sub, ml);
                            else
                                urbanMap[key] = (Math.Max(prev.BestSpeed, spd), prev.IsSubway || sub, Math.Max(prev.Lines, ml));
                        }
                    }
                    else
                    {
                        q.Enqueue((nxt, steps + 1, sub, ml));
                    }
                }
            }
        }

        var commMap = new Dictionary<(int A, int B), int>();
        foreach (var (start, _) in commAdj)
        {
            if (!blockZoneMap.TryGetValue(start, out int z0)) continue;
            hasComm[z0] = true;
            var q = new Queue<((int, int) Pos, int Steps, int MaxLines)>();
            var vis = new HashSet<(int, int)> { start };
            q.Enqueue((start, 0, 1));
            while (q.Count > 0)
            {
                var (cur, steps, curL) = q.Dequeue();
                if (steps >= 6) continue;
                if (!commAdj.TryGetValue(cur, out var nbrs)) continue;
                foreach (var (nxt, eLines) in nbrs)
                {
                    if (!vis.Add(nxt)) continue;
                    int ml = Math.Max(curL, eLines);
                    if (blockZoneMap.TryGetValue(nxt, out int z1))
                    {
                        hasComm[z1] = true;
                        if (z1 != z0)
                        {
                            var key = z0 < z1 ? (z0, z1) : (z1, z0);
                            commMap[key] = Math.Max(commMap.GetValueOrDefault(key), ml);
                        }
                    }
                    else
                    {
                        q.Enqueue((nxt, steps + 1, ml));
                    }
                }
            }
        }

        var urbanLinks = new List<RailLink>(urbanMap.Count);
        foreach (var ((a, b), (spd, sub, lc)) in urbanMap)
        {
            double dM = Math.Max(768.0, Math.Sqrt(Math.Pow(zones[a].CenterXCells - zones[b].CenterXCells, 2) + Math.Pow(zones[a].CenterYCells - zones[b].CenterYCells, 2)) * 3.0);
            urbanLinks.Add(new RailLink(a, b, dM, spd, IsCommuter: false, IsSubway: sub, LineCount: lc));
        }
        var commLinks = new List<RailLink>(commMap.Count);
        foreach (var ((a, b), lc) in commMap)
        {
            double dM = Math.Max(1500.0, Math.Sqrt(Math.Pow(zones[a].CenterXCells - zones[b].CenterXCells, 2) + Math.Pow(zones[a].CenterYCells - zones[b].CenterYCells, 2)) * 3.0);
            commLinks.Add(new RailLink(a, b, dM, mp.CommuterRailSpeedKmh, IsCommuter: true, IsSubway: false, LineCount: lc));
        }
        return (urbanLinks, commLinks, hasUrban, hasComm);
    }

    private static NycBlock[] LoadBlocks(string path)
    {
        var list = new List<NycBlock>(15000);
        int idx = 0;
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var p = line.Split(',');
            list.Add(new NycBlock(
                idx++, int.Parse(p[0]), int.Parse(p[1]), p[2].Trim(), p[3].Trim(),
                double.Parse(p[4], CultureInfo.InvariantCulture),
                double.Parse(p[5], CultureInfo.InvariantCulture),
                double.Parse(p[6], CultureInfo.InvariantCulture),
                double.Parse(p[7], CultureInfo.InvariantCulture),
                double.Parse(p[8], CultureInfo.InvariantCulture),
                double.Parse(p[9], CultureInfo.InvariantCulture),
                double.Parse(p[10], CultureInfo.InvariantCulture),
                double.Parse(p[11], CultureInfo.InvariantCulture)));
        }
        return list.ToArray();
    }

    private static Dictionary<string, NycPumaTruth> LoadPumaTruth(string path)
    {
        var map = new Dictionary<string, NycPumaTruth>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cols = new List<string>();
            bool inQ = false;
            var cur = new StringBuilder();
            foreach (char ch in line)
            {
                if (ch == '"') inQ = !inQ;
                else if (ch == ',' && !inQ) { cols.Add(cur.ToString()); cur.Clear(); }
                else cur.Append(ch);
            }
            cols.Add(cur.ToString());
            if (cols.Count < 13) continue;
            map[cols[0].Trim()] = new NycPumaTruth(
                cols[0].Trim(), cols[1].Trim(), cols[2].Trim(),
                double.Parse(cols[3], CultureInfo.InvariantCulture),
                double.Parse(cols[4], CultureInfo.InvariantCulture),
                double.Parse(cols[5], CultureInfo.InvariantCulture),
                double.Parse(cols[6], CultureInfo.InvariantCulture),
                double.Parse(cols[7], CultureInfo.InvariantCulture),
                double.Parse(cols[8], CultureInfo.InvariantCulture),
                double.Parse(cols[9], CultureInfo.InvariantCulture),
                double.Parse(cols[10], CultureInfo.InvariantCulture),
                double.Parse(cols[11], CultureInfo.InvariantCulture),
                double.Parse(cols[12], CultureInfo.InvariantCulture));
        }
        return map;
    }

    internal sealed record NuisanceCitySnapshot(
        string Title,
        UnifiedGraph Graph,
        Zone[] Zones,
        double[] Homes,
        double[] Jobs,
        double[] BaseGeoAmenity,
        double[] ShopAccess,
        double[] CompositeImpedance,
        double[] EdgeFlow,
        Dictionary<int, string> ZonePuma,
        Dictionary<string, (double MedRentPerRoom, double MedValPerRoom)> PumaTruth);

    internal static NuisanceCitySnapshot LoadSingleExternalCityForNuisance(string cityKey) =>
        LoadExternalCitiesForNuisance(cityKey)[0];

    internal static NuisanceCitySnapshot[] LoadExternalCitiesForNuisance(string? onlyKey = null)
    {
        var specs = new (string Key, string Title, string Dir, string Prefix, int Zones, MultiModeParams Mp)[]
        {
            ("dfw", "DFW (400z · 2019)", "tools/network-bench/out/dfw", "dfw", 400,
                new MultiModeParams(UrbanRailWaitMin: 7.5, CommuterRailWaitMin: 18.0)),
            ("london", "London (450z · 2019)", "tools/network-bench/out/london", "london", 450,
                new MultiModeParams(CarEraCost: 1.40, DowntownParkingPenalty: 0.55, AscWalk: -1.15, BikeAccessShare: 0.50, AscBike: 0.95)),
            ("nyc", "NYC (450z · 2019)", "tools/network-bench/out/nyc", "nyc", 450,
                new MultiModeParams(UrbanRailWaitMin: 2.5, CommuterRailWaitMin: 6.0)),
        };
        if (onlyKey != null) specs = specs.Where(s => s.Key == onlyKey).ToArray();

        var results = new NuisanceCitySnapshot[specs.Length];
        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        var sp = new ShoppingParams();
        var fp = new FreightParams();
        const double PeakCarVehPerCarCommuter = 0.225;

        for (int sIdx = 0; sIdx < specs.Length; sIdx++)
        {
            var s = specs[sIdx];
            var blocks = LoadBlocks(Path.Combine(s.Dir, $"{s.Prefix}_blocks.csv"));
            var pumaTruth = LoadPumaTruth(Path.Combine(s.Dir, $"{s.Prefix}_puma_truth.csv"));
            var (g, zones, zonePuma, _, blockToZone, _) = BuildNycQuadGraph(
                blocks,
                Path.Combine(s.Dir, $"{s.Prefix}_highways.csv"),
                Path.Combine(s.Dir, $"{s.Prefix}_arterials.csv"),
                np, s.Zones, useAutoExits: true);
            int z = zones.Length;
            var homes = new double[z];
            var jobs = new double[z];
            for (int i = 0; i < z; i++)
            {
                jobs[i] = zones[i].Jobs;
                foreach (int bi in zones[i].MemberBlocks) homes[i] += blocks[bi].Homes;
            }
            var uniformAmenity = Enumerable.Repeat(1.0, z).ToArray();
            var (cityGateways, cityFreightRail) = BuildCityFreightInfra(s.Prefix, zones);
            var (urbanLinks, commLinks, hasUrban, hasComm) = LoadNycRailNetwork(
                Path.Combine(s.Dir, $"{s.Prefix}_rail.csv"), blocks, blockToZone, zones, s.Mp);

            void ComputeSurfaceOnly(double[] edgeTimeSec, double[] surfTime, double[] surfDist)
            {
                var surfOnlyCost = new double[g.EdgeCount];
                for (int e = 0; e < g.EdgeCount; e++)
                    surfOnlyCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector
                        ? double.PositiveInfinity : edgeTimeSec[e];
                TrafficAssignment.AllOrNothing(g, zones, surfOnlyCost, null, null, surfTime, surfDist);
            }

            var ffEdge = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffEdge, np);
            var carTime = new double[z * z];
            var carDist = new double[z * z];
            var surfTime = new double[z * z];
            var surfDist = new double[z * z];
            TrafficAssignment.AllOrNothing(g, zones, ffEdge, null, null, carTime, carDist);
            ComputeSurfaceOnly(ffEdge, surfTime, surfDist);

            var mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, s.Mp);
            var shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
            var fr = FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, cityGateways, cityFreightRail, fp);
            var effAm = ShoppingModel.CombineAmenity(uniformAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
            var dampedOd = (double[])eq.CommuteOd.Clone();
            AssignmentResult ue = null!;
            for (int pass = 0; pass < 3; pass++)
            {
                var peakCar = new double[z * z];
                for (int k = 0; k < z * z; k++)
                {
                    double carComm = dampedOd[k] * mm.ModeShares[(int)TravelMode.Car][k];
                    double shopCar = shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]);
                    peakCar[k] = carComm * PeakCarVehPerCarCommuter + shopCar + fr.TotalFreightPceOd[k];
                }
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peakCar, np, maxIters: 14, targetRelGap: 0.010);
                carTime = ue.OdTimeSec;
                carDist = ue.OdDistMeters;
                ComputeSurfaceOnly(ue.EdgeTimeSec, surfTime, surfDist);
                var destCars = MultiMode.ComputeDestCarArrivals(zones, dampedOd, mm.ModeShares[(int)TravelMode.Car]);
                mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, s.Mp, destCars);
                shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
                fr = FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, cityGateways, cityFreightRail, fp);
                effAm = ShoppingModel.CombineAmenity(uniformAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
                for (int k = 0; k < dampedOd.Length; k++) dampedOd[k] = 0.5 * dampedOd[k] + 0.5 * eq.CommuteOd[k];
            }

            var z2p = new Dictionary<int, string>(z);
            for (int i = 0; i < z; i++) z2p[i] = zonePuma[i];
            var truthSimple = pumaTruth.ToDictionary(kv => kv.Key, kv => (kv.Value.MedRentPerRoom, kv.Value.MedValPerRoom));
            results[sIdx] = new NuisanceCitySnapshot(s.Title, g, zones, homes, jobs, uniformAmenity, shop.ShopAccess, mm.CompositeImpedance, ue.EdgeFlow, z2p, truthSimple);
        }
        return results;
    }

    private static void ExportBlockZones(string path, NycBlock[] blocks, int[] blockToZone)
    {
        using var sw = new StreamWriter(path);
        sw.WriteLine("bx,by,zone");
        for (int i = 0; i < blocks.Length; i++)
            sw.WriteLine($"{blocks[i].Bx},{blocks[i].By},{blockToZone[i]}");
    }
}
