using System.Text.Json;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

internal static class ExplorerExport
{
    public static void Export(
        string outPath,
        CityDocument city,
        UnifiedGraph graph,
        Zone[] zones,
        NetworkParams p,
        string? lodesPath,
        string zonePumaCsv,
        string pumaTruthCsv,
        int fwIters = 20)
    {
        int z = zones.Length;
        Console.WriteLine($"Exporting Sim Explorer dataset to {outPath}...");

        // 1. Load real LODES OD (when matching zone count) and real ACS PUMA truth
        var realLodesOd = new double[z * z];
        lodesPath ??= z switch
        {
            1199 => "tools/network-bench/out/lodes_od_1200.bin",
            351 => "tools/network-bench/out/lodes_od.bin",
            _ => null
        };
        if (lodesPath != null && File.Exists(lodesPath))
        {
            byte[] raw = File.ReadAllBytes(lodesPath);
            if (raw.Length == z * z * sizeof(double))
                Buffer.BlockCopy(raw, 0, realLodesOd, 0, raw.Length);
        }
        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(zonePumaCsv, pumaTruthCsv);
        var z2p = new Dictionary<int, string>();
        if (oldZ2P.Count == z)
        {
            z2p = oldZ2P;
        }
        else if (File.Exists("tools/network-bench/out/block_zones.csv"))
        {
            var blockToPuma = new Dictionary<(int Bx, int By), string>();
            foreach (var line in File.ReadLines("tools/network-bench/out/block_zones.csv").Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                if (oldZ2P.TryGetValue(int.Parse(parts[2]), out string? puma))
                    blockToPuma[(int.Parse(parts[0]), int.Parse(parts[1]))] = puma;
            }
            for (int i = 0; i < z; i++)
            {
                var cb = graph.Blocks[zones[i].CentroidBlock];
                if (blockToPuma.TryGetValue((cb.Bx, cb.By), out string? puma))
                    z2p[i] = puma;
            }
        }

        var homes = new double[z];
        var jobs = new double[z];
        for (int i = 0; i < z; i++)
        {
            jobs[i] = zones[i].Jobs;
            foreach (int bi in zones[i].MemberBlocks)
                homes[i] += graph.Blocks[bi].Homes;
        }

        bool isQuadGraph = graph.ZoneNodes == null;
        double interZoneTerminalSec = isQuadGraph ? 2.0 * p.ZoneAccessSeconds : 0.0;

        // 2. Use the same LA 2019 equilibrium as the multimode comparison.
        var sp = new ShoppingParams();
        var hp = new HousingParams(TasteDispersionEps: 6);
        var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
        var mp = EraCurves.ForYear(city.Year);
        var (urban, commuter, hasUrban, hasComm) = MultiMode.LoadRailNetwork("tools/network-bench/out/la_rail.csv", graph, zones, mp);
        var (gateways, dedicated) = LaFreight(zones);
        var rail = BenchmarkRail(urban, commuter, hasUrban, hasComm, dedicated);
        var nuisance = new NuisanceModel(city, graph, zones);
        var baseline = CitySimulation.SolveNetwork(graph, zones, p, mp, rail, gateways, nuisance,
            out var basePeak, out _);
        var baseEq = baseline.Housing;
        var baseShop = baseline.Shopping;
        var baseUe = baseline.Assignment;
        var shopOnly = ShoppingModel.CombineAmenity(Enumerable.Repeat(1.0, z).ToArray(),
            baseShop.ShopAccess, sp.ShopUtilityWeight);
        var baseEqNoCoast = HousingMarket.SolveWithImpedance(zones, homes, jobs,
            baseline.MultiMode.CompositeImpedance, shopOnly, hp);

        // Rescale rents so LA median = $415/rm/mo (matching ACS 2019 median)
        double rentScale = 415.0 / Median(baseEq.Rent);
        double rentScaleNoCoast = 415.0 / Median(baseEqNoCoast.Rent);

        // 3. Scenario: Close I-405 Sepulveda Pass (exact same basePeak OD, only 6 highway links closed)
        Console.WriteLine("  Solving I-405 Sepulveda Pass closure...");
        var sepEdges = Program.FindSepulvedaEdges(graph);
        foreach (int e in sepEdges) graph.Closed[e] = true;
        var closedUe = TrafficAssignment.SolveFrankWolfe(graph, zones, basePeak, p, maxIters: fwIters, targetRelGap: 0.008);
        foreach (int e in sepEdges) graph.Closed[e] = false;
        var closedShop = ShoppingModel.Solve(zones, closedUe.OdTimeSec, closedUe.OdDistMeters, p.SurfaceSpeedKmh, sp);

        // 4. Scenarios: +500k Core Homes vs +500k Fringe Homes
        var basins = Validation.AssignBasins(zones);
        CitySimulationResult HousingShock(Func<int, bool> target, out double[] stock, out double[] peak)
        {
            stock = (double[])homes.Clone();
            double total = homes.Where((_, i) => target(basins[i])).Sum();
            for (int i = 0; i < z; i++)
                if (target(basins[i]) && total > 0) stock[i] += 500_000 * homes[i] / total;
            return CitySimulation.SolveNetwork(graph, zones, p, mp, rail, gateways,
                new NuisanceModel(city, graph, zones), out peak, out _, scenarioHomes: stock);
        }
        var core = HousingShock(b => b is 0 or 1, out var coreHomes, out var corePeak);
        var fringe = HousingShock(b => b == 6, out var fringeHomes, out var fringePeak);
        var (coreEq, coreUe, coreShop) = (core.Housing, core.Assignment, core.Shopping);
        var (fringeEq, fringeUe, fringeShop) = (fringe.Housing, fringe.Assignment, fringe.Shopping);

        // 5. Compute per-block surface traffic intensity (before & after I-405 closure)
        var baseNodeSurf = new double[graph.NodeCount];
        var closedNodeSurf = new double[graph.NodeCount];
        for (int e = 0; e < graph.EdgeCount; e++)
        {
            if (graph.Layer[e] != EdgeLayer.PorousSurface && graph.Layer[e] != EdgeLayer.GapRoad) continue;
            baseNodeSurf[graph.From[e]] += baseUe.EdgeFlow[e];
            baseNodeSurf[graph.To[e]] += baseUe.EdgeFlow[e];
            closedNodeSurf[graph.From[e]] += closedUe.EdgeFlow[e];
            closedNodeSurf[graph.To[e]] += closedUe.EdgeFlow[e];
        }

        // Build compact blocks list: [bx, by, zoneId, baseSurfFlow, closedSurfFlow]
        var blockToZone = new int[graph.Blocks.Length];
        Array.Fill(blockToZone, -1);
        for (int zi = 0; zi < z; zi++)
            foreach (int bi in zones[zi].MemberBlocks)
                blockToZone[bi] = zi;

        var blocksOut = new List<int[]>(graph.Blocks.Length);
        for (int bi = 0; bi < graph.Blocks.Length; bi++)
        {
            int zi = blockToZone[bi];
            if (zi < 0) continue;
            var b = graph.Blocks[bi];
            double normWidth = isQuadGraph ? Math.Max(1.0, Math.Sqrt(zones[zi].BlockCount)) : 1.0;
            blocksOut.Add([
                b.Bx,
                b.By,
                zi,
                (int)Math.Round(baseNodeSurf[b.NodeId] * 0.5 / normWidth),
                (int)Math.Round(closedNodeSurf[b.NodeId] * 0.5 / normWidth),
            ]);
        }

        // 6. Downsampled 64x64 terrain/ocean map (altitude in meters)
        var terrain64 = new int[64 * 64];
        if (city.HalfBlockAltitudes is { } alt)
        {
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                int gx = Math.Min(alt.Columns - 1, x * 8 + 4);
                int gy = Math.Min(alt.Rows - 1, y * 8 + 4);
                terrain64[y * 64 + x] = (int)Math.Round(alt.Meters[gy * alt.Columns + gx]);
            }
        }

        // 7. Highway edges compact array: [x0, y0, x1, y1, lanes, baseFlow, baseVc, baseSpd, closedFlow, closedVc, closedSpd, coreFlow, fringeFlow, isSep]
        var sepSet = new HashSet<int>(sepEdges);
        var hwOut = new List<double[]>();
        for (int e = 0; e < graph.EdgeCount; e++)
        {
            if (graph.Layer[e] != EdgeLayer.Highway) continue;
            int u = graph.From[e], v = graph.To[e];
            double cap = Math.Max(1.0, graph.CapacityPerHour[e]);
            double lenKm = graph.LengthMeters[e] / 1000.0;
            double bSpd = baseUe.EdgeTimeSec[e] > 0 ? lenKm / (baseUe.EdgeTimeSec[e] / 3600.0) : 110;
            double cSpd = double.IsFinite(closedUe.EdgeTimeSec[e]) && closedUe.EdgeTimeSec[e] > 0 ? lenKm / (closedUe.EdgeTimeSec[e] / 3600.0) : 0;
            hwOut.Add([
                Math.Round(graph.NodeX[u] / 256.0, 2),
                Math.Round(graph.NodeY[u] / 256.0, 2),
                Math.Round(graph.NodeX[v] / 256.0, 2),
                Math.Round(graph.NodeY[v] / 256.0, 2),
                Math.Round(cap / p.HighwayLaneCapacity, 1),
                Math.Round(baseUe.EdgeFlow[e]),
                Math.Round(baseUe.EdgeFlow[e] / cap, 2),
                Math.Round(bSpd, 1),
                Math.Round(closedUe.EdgeFlow[e]),
                Math.Round(closedUe.EdgeFlow[e] / cap, 2),
                Math.Round(cSpd, 1),
                Math.Round(coreUe.EdgeFlow[e]),
                Math.Round(fringeUe.EdgeFlow[e]),
                sepSet.Contains(e) ? 1 : 0,
            ]);
        }

        // 7b. Major Arterial edges compact array: [x0, y0, x1, y1, baseFlow, baseVc, closedFlow]
        var artOut = new List<double[]>();
        for (int e = 0; e < graph.EdgeCount; e++)
        {
            if (graph.Layer[e] != EdgeLayer.MajorArterial) continue;
            int u = graph.From[e], v = graph.To[e];
            if (u > v) continue; // draw once per corridor using peak direction
            double cap = Math.Max(1.0, graph.CapacityPerHour[e]);
            double bFlow = baseUe.EdgeFlow[e];
            double cFlow = closedUe.EdgeFlow[e];
            // Find reverse edge to get peak direction across this corridor
            for (int r = graph.Head[v]; r < graph.Head[v + 1]; r++)
            {
                if (graph.To[r] == u && graph.Layer[r] == EdgeLayer.MajorArterial)
                {
                    if (baseUe.EdgeFlow[r] > bFlow) bFlow = baseUe.EdgeFlow[r];
                    if (closedUe.EdgeFlow[r] > cFlow) cFlow = closedUe.EdgeFlow[r];
                    break;
                }
            }
            artOut.Add([
                Math.Round(graph.NodeX[u] / 256.0, 2),
                Math.Round(graph.NodeY[u] / 256.0, 2),
                Math.Round(graph.NodeX[v] / 256.0, 2),
                Math.Round(graph.NodeY[v] / 256.0, 2),
                Math.Round(bFlow),
                Math.Round(bFlow / cap, 2),
                Math.Round(cFlow),
            ]);
        }

        // 8. Per-zone rich records
        string[] basinNames = ["DTLA / Central", "Westside", "SFV", "South Bay / LB", "SGV", "Orange County", "Inland Empire", "North / Ventura"];
        var zonesOut = new object[z];
        for (int i = 0; i < z; i++)
        {
            string pumaCode = z2p.GetValueOrDefault(i, "");
            pumaTruth.TryGetValue(pumaCode, out var pt);
            double baseMeanMin = ZoneMeanCommute(zones, i, baseEq.CommuteOd, baseUe.OdTimeSec, p.SurfaceSpeedKmh, interZoneTerminalSec);
            double closedMeanMin = ZoneMeanCommute(zones, i, baseEq.CommuteOd, closedUe.OdTimeSec, p.SurfaceSpeedKmh, interZoneTerminalSec);
            double coreMeanMin = ZoneMeanCommute(zones, i, coreEq.CommuteOd, coreUe.OdTimeSec, p.SurfaceSpeedKmh, interZoneTerminalSec);
            double fringeMeanMin = ZoneMeanCommute(zones, i, fringeEq.CommuteOd, fringeUe.OdTimeSec, p.SurfaceSpeedKmh, interZoneTerminalSec);

            zonesOut[i] = new
            {
                id = i,
                cx = Math.Round(zones[i].CenterXCells / 256.0, 2),
                cy = Math.Round(zones[i].CenterYCells / 256.0, 2),
                basin = basinNames[basins[i]],
                puma = pumaCode,
                pumaName = pt?.Name ?? "",
                nuisance = Math.Round(1 - (1 - baseline.Nuisance.ZoneIndPenalty[i]) * (1 - baseline.Nuisance.ZoneHwyPenalty[i]), 3),
                desirability = Math.Round(baseline.Nuisance.ZoneDesirability[i], 3),
                coastKm = Math.Round(coastKm[i], 1),
                blocks = zones[i].BlockCount,
                residents = Math.Round(zones[i].Residents),
                homes = Math.Round(homes[i]),
                jobs = Math.Round(jobs[i]),
                realRentRm = pt != null ? Math.Round(pt.MedRentPerRoom, 1) : 0,
                realValRm = pt != null ? Math.Round(pt.MedValPerRoom) : 0,
                realMedRent = pt != null ? Math.Round(pt.MedRent) : 0,
                realRmPerP = pt != null ? Math.Round(pt.RoomsPerPerson, 2) : 0,
                rent = Math.Round(baseEq.Rent[i] * rentScale, 1),
                rentNoCoast = Math.Round(baseEqNoCoast.Rent[i] * rentScaleNoCoast, 1),
                rentCore = Math.Round(coreEq.Rent[i] * rentScale, 1),
                rentFringe = Math.Round(fringeEq.Rent[i] * rentScale, 1),
                wage = Math.Round(baseEq.Wage[i], 3),
                occ = Math.Round(baseEq.Occupancy[i], 3),
                crowd = Math.Round(baseEq.WorkersPerHome[i], 3),
                crowdCore = Math.Round(coreEq.WorkersPerHome[i], 3),
                crowdFringe = Math.Round(fringeEq.WorkersPerHome[i], 3),
                commuteMin = Math.Round(baseMeanMin, 1),
                commuteClosedMin = Math.Round(closedMeanMin, 1),
                commuteCoreMin = Math.Round(coreMeanMin, 1),
                commuteFringeMin = Math.Round(fringeMeanMin, 1),
                jobAccess = Math.Round(baseEq.JobAccess[i] / 1000.0, 1),
                commercial = Math.Round(zones[i].Commercial + 0.5 * zones[i].Services),
                shopMin = Math.Round(baseShop.ZoneShopMin[i], 1),
                shopAccess = Math.Round(baseShop.ShopAccess[i] / 1000.0, 1),
                footfall = Math.Round(baseShop.Footfall[i]),
            };
        }

        // 9. Compact integer OD arrays (rounded to nearest 10 workers to keep JSON small)
        var simOdFlat = new int[z * z];
        var realOdFlat = new int[z * z];
        for (int k = 0; k < z * z; k++)
        {
            simOdFlat[k] = (int)Math.Round(baseEq.CommuteOd[k]);
            realOdFlat[k] = (int)Math.Round(realLodesOd[k]);
        }

        // 10. Live validation stats + Scenario summary KPIs + Corridors + Typologies
        double? zoneCpcPct = null, zoneR2 = null, basinCpcPct = null;
        double realSum = realLodesOd.Sum(), simSum = baseEq.CommuteOd.Sum();
        if (realSum > 0 && simSum > 0)
        {
            double scale = realSum / simSum, minSum = 0, residual = 0, variance = 0;
            var observed = new double[basinNames.Length * basinNames.Length];
            var predicted = new double[observed.Length];
            for (int k = 0; k < z * z; k++)
            {
                double r = realLodesOd[k], s = baseEq.CommuteOd[k] * scale;
                minSum += Math.Min(r, s);
                residual += (s - r) * (s - r);
                double dev = r - realSum / realLodesOd.Length;
                variance += dev * dev;
                int pair = basins[k / z] * basinNames.Length + basins[k % z];
                observed[pair] += r;
                predicted[pair] += s;
            }
            zoneCpcPct = Math.Round(100 * minSum / realSum, 1);
            if (variance > 0) zoneR2 = Math.Round(1 - residual / variance, 3);
            basinCpcPct = Math.Round(100 * observed.Zip(predicted, Math.Min).Sum() / realSum, 1);
        }
        var rentPairs = new List<(double, double)>();
        var valuePairs = new List<(double, double)>();
        foreach (var group in z2p.Keys.GroupBy(i => z2p[i]))
        {
            double stock = group.Sum(i => homes[i]);
            if (stock <= 0 || !pumaTruth.TryGetValue(group.Key, out var truth)) continue;
            double pred = Math.Log(Math.Max(1, group.Sum(i => homes[i] * baseEq.Rent[i]) / stock));
            if (truth.MedRentPerRoom > 0) rentPairs.Add((pred, Math.Log(truth.MedRentPerRoom)));
            if (truth.MedValPerRoom > 0) valuePairs.Add((pred, Math.Log(truth.MedValPerRoom)));
        }

        object ScenarioMetrics(string name, MarketEquilibrium eq, AssignmentResult ue, ShoppingResult shop, double[] scHomes, double[] peak)
        {
            double tSum = 0, dSum = 0, wTot = 0, u15 = 0, o45 = 0, o60 = 0, intraVmt = 0;
            for (int o = 0; o < z; o++)
            {
                double intraSec = zones[o].IntraDistanceMeters * 3.6 / p.SurfaceSpeedKmh + 2.0 * p.ZoneAccessSeconds;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[o * z + d];
                    if (c <= 0) continue;
                    double tMin = (o == d ? intraSec : ue.OdTimeSec[o * z + d] + interZoneTerminalSec) / 60.0;
                    double dKm = (o == d ? zones[o].IntraDistanceMeters : ue.OdDistMeters[o * z + d]) / 1000.0;
                    tSum += c * tMin; dSum += c * dKm; wTot += c;
                    if (tMin < 15) u15 += c;
                    if (tMin > 45) o45 += c;
                    if (tMin > 60) o60 += c;
                    if (o == d) intraVmt += peak[o * z + d] * dKm;
                }
            }
            double hwVmt = 0, hwVht = 0, artVmt = 0, artVht = 0, srfVmt = intraVmt, srfVht = intraVmt / p.SurfaceSpeedKmh;
            for (int e = 0; e < graph.EdgeCount; e++)
            {
                if (graph.Layer[e] == EdgeLayer.ZoneConnector || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double km = graph.LengthMeters[e] / 1000.0;
                double vmt = ue.EdgeFlow[e] * km;
                double vht = ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                if (graph.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector) { hwVmt += vmt; hwVht += vht; }
                else if (graph.Layer[e] == EdgeLayer.MajorArterial) { artVmt += vmt; artVht += vht; }
                else { srfVmt += vmt; srfVht += vht; }
            }
            double totVmt = Math.Max(1.0, hwVmt + artVmt + srfVmt);
            double MeanRent(Func<int, bool> pred)
            {
                double num = 0, den = 0;
                for (int i = 0; i < z; i++) if (pred(i)) { num += eq.Rent[i] * eq.WorkersHoused[i]; den += eq.WorkersHoused[i]; }
                return den > 0 ? Math.Round((num / den) * rentScale, 1) : 0;
            }
            double crowd = eq.WorkersHoused.Sum() / Math.Max(1, Enumerable.Range(0, z).Sum(i => scHomes[i] * eq.Occupancy[i]));
            double meanWork = tSum / wTot;
            return new
            {
                name,
                meanCommuteMin = Math.Round(meanWork, 2),
                meanDistKm = Math.Round(dSum / wTot, 2),
                meanShopMin = Math.Round(shop.MeanShopMin, 2),
                meanShopDistKm = Math.Round(shop.MeanShopDistKm, 2),
                dailyTravelMin = Math.Round(2.0 * meanWork + 1.1 * shop.MeanShopMin, 1),
                under15Pct = Math.Round(100.0 * u15 / wTot, 1),
                over45Pct = Math.Round(100.0 * o45 / wTot, 1),
                over60Pct = Math.Round(100.0 * o60 / wTot, 1),
                fwyVmtM = Math.Round(hwVmt / 1e6, 2),
                fwyVmtSharePct = Math.Round(100.0 * hwVmt / totVmt, 1),
                artVmtSharePct = Math.Round(100.0 * artVmt / totVmt, 1),
                hwSpeedKmh = Math.Round(hwVmt / Math.Max(1e-6, hwVht), 1),
                artSpeedKmh = artVht > 0 ? Math.Round(artVmt / artVht, 1) : 0,
                surfSpeedKmh = Math.Round(srfVmt / Math.Max(1e-6, srfVht), 1),
                metroRent = MeanRent(_ => true),
                coreRent = MeanRent(i => basins[i] is 0 or 1),
                ieRent = MeanRent(i => basins[i] == 6),
                crowding = Math.Round(crowd, 3),
                welfare = Math.Round(eq.MeanWelfare, 4),
                relGapPct = Math.Round(ue.RelativeGap * 100.0, 2),
            };
        }

        var corridorsOut = Program.MeasureAllCorridors(graph, baseUe.EdgeFlow, baseUe.EdgeTimeSec, closedUe.EdgeFlow, closedUe.EdgeTimeSec);

        var payload = new
        {
            meta = new
            {
                engineVersion = "4C",
                windLabel = city.Wind.CompassLabel(49),
                blocks = blocksOut.Count,
                nodes = graph.NodeCount,
                edges = graph.EdgeCount,
                zones = z,
                totalHomes = Math.Round(homes.Sum()),
                totalJobs = Math.Round(jobs.Sum()),
                totalResidents = Math.Round(zones.Sum(x => x.Residents)),
                paramsNet = p,
                paramsHousing = hp,
                paramsShopping = sp,
                acsTruth = new { meanMin = 31.7, medianMin = 25.0, under15Pct = 17.1, over45Pct = 16.9, over60Pct = 6.5, carSharePct = 91.2, avgOcc = 1.07, peak1hSharePct = 23.1, rentP90P10 = 1.88, medianRentRm = 415.0 },
                validation = new { zoneCpcPct, zoneR2, basinCpcPct, pumaHomeValR = Pearson(valuePairs),
                    pumaRentLogR = Pearson(rentPairs), aonPassMs = Math.Round(baseUe.AvgAonMs, 1), housingSolveMs = Math.Round(baseEq.ElapsedMs, 1) },
            },
            scenarios = new
            {
                baseline = ScenarioMetrics("Baseline (LA 2019)", baseEq, baseUe, baseShop, homes, basePeak),
                i405Closed = ScenarioMetrics("I-405 Sepulveda Closed", baseEq, closedUe, closedShop, homes, basePeak),
                core500k = ScenarioMetrics("+500k Core Homes (DTLA/Westside)", coreEq, coreUe, coreShop, coreHomes, corePeak),
                fringe500k = ScenarioMetrics("+500k Fringe Homes (Inland Empire)", fringeEq, fringeUe, fringeShop, fringeHomes, fringePeak),
            },
            corridors = corridorsOut,
            typologies = HousingMarket.Typologies,
            terrain64,
            blocks = blocksOut,
            highways = hwOut,
            arterials = artOut,
            zones = zonesOut,
            simOd = simOdFlat,
            realOd = realOdFlat,
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        var json = JsonSerializer.Serialize(payload);
        File.WriteAllText(outPath, json);
        Console.WriteLine($"Wrote {Path.GetFullPath(outPath)} ({new FileInfo(outPath).Length / 1024.0:F0} KB)");
        // Print surface flow smoothness check + updated baseline metrics
        var surfFlows = blocksOut.Select(b => b[3]).OrderBy(v => v).ToArray();
        double surfMean = surfFlows.Average();
        int surfP95 = surfFlows[(int)(surfFlows.Length * 0.95)];
        int surfMax = surfFlows[^1];
        Console.WriteLine($"Surface flow smoothness: mean={surfMean:F0}, p95={surfP95:N0} ({surfP95 / Math.Max(1, surfMean):F2}x mean), max={surfMax:N0}");
        Console.WriteLine($"Baseline scenario: {JsonSerializer.Serialize(payload.scenarios.baseline)}");
    }

    internal static RailNetwork BenchmarkRail(List<RailLink> urban, List<RailLink> commuter,
        bool[] hasUrban, bool[] hasComm, List<FreightRailLink> dedicated)
    {
        // Match RailStations.Build. Shared track runs at 72% of dedicated freight speed.
        var freight = new List<FreightRailLink>(dedicated);
        freight.AddRange(commuter.Select(l => new FreightRailLink(l.FromZone, l.ToZone, l.DistMeters, 55 * 0.72)));
        return new([], urban, commuter, hasUrban, hasComm, freight);
    }

    private static (List<FreightGateway>, List<FreightRailLink>) LaFreight(Zone[] zones)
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
        double ZoneDistM(int u, int v) => Math.Max(768.0, Math.Sqrt(Math.Pow(zones[u].CenterXCells - zones[v].CenterXCells, 2) + Math.Pow(zones[u].CenterYCells - zones[v].CenterYCells, 2)) * 3.0);
        int zPort = ZoneAt(68.9, 157.2), zLax = ZoneAt(76.8, 122.9), zHobart = ZoneAt(100.2, 135.9), zIndustry = ZoneAt(126.0, 152.0);
        int zOnt = ZoneAt(152.7, 185.1), zSbYard = ZoneAt(181.1, 206.7), zI15 = ZoneAt(206.6, 167.0), zI10E = ZoneAt(195.0, 245.0), zI5N = ZoneAt(124.7, 25.0), zI5S = ZoneAt(90.0, 248.0);
        List<FreightGateway> laGateways =
        [
            new("Port of LA/Long Beach", GatewayKind.Seaport, zPort, 3.0),
            new("LAX Airport", GatewayKind.Airport, zLax, 1.0),
            new("Ontario Airport", GatewayKind.Airport, zOnt, 0.30),
            new("I-10 East Portal", GatewayKind.BorderPortal, zI10E, 1.2),
            new("I-15 NE Portal", GatewayKind.BorderPortal, zI15, 1.1),
            new("I-5 North Portal", GatewayKind.BorderPortal, zI5N, 0.9),
            new("I-5 South Portal", GatewayKind.BorderPortal, zI5S, 0.6),
        ];
        List<FreightRailLink> laFreightRail =
        [
            new(zPort, zHobart, ZoneDistM(zPort, zHobart), 55.0),
            new(zHobart, zIndustry, ZoneDistM(zHobart, zIndustry), 55.0),
            new(zIndustry, zOnt, ZoneDistM(zIndustry, zOnt), 55.0),
            new(zOnt, zSbYard, ZoneDistM(zOnt, zSbYard), 55.0),
            new(zSbYard, zI15, ZoneDistM(zSbYard, zI15), 55.0),
            new(zSbYard, zI10E, ZoneDistM(zSbYard, zI10E), 55.0),
            new(zHobart, zI5N, ZoneDistM(zHobart, zI5N), 50.0),
        ];

        return (laGateways, laFreightRail);
    }

    private static double ZoneMeanCommute(Zone[] zones, int o, double[] od, double[] odTimeSec, double surfaceSpeedKmh, double terminalSec)
    {
        int z = zones.Length;
        double intraSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh + 220.0;
        double sum = 0, w = 0;
        int row = o * z;
        for (int d = 0; d < z; d++)
        {
            double c = od[row + d];
            if (c <= 0) continue;
            double t = o == d ? intraSec : odTimeSec[row + d] + terminalSec;
            if (!double.IsFinite(t)) continue;
            sum += c * t / 60.0;
            w += c;
        }
        return w > 0 ? sum / w : 0;
    }

    private static double? Pearson(IReadOnlyCollection<(double X, double Y)> pairs)
    {
        if (pairs.Count < 2) return null;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y);
        double cov = 0, vx = 0, vy = 0;
        foreach (var (x, y) in pairs)
        {
            cov += (x - mx) * (y - my);
            vx += (x - mx) * (x - mx);
            vy += (y - my) * (y - my);
        }
        return vx > 0 && vy > 0 ? Math.Round(cov / Math.Sqrt(vx * vy), 4) : null;
    }

    private static double Median(double[] vals)
    {
        var s = vals.OrderBy(v => v).ToArray();
        return s[s.Length / 2];
    }

    public static void ExportMultiMode(
        string outPath,
        CityDocument city,
        UnifiedGraph graph,
        Zone[] zones,
        NetworkParams np,
        string railCsv,
        string zonePumaCsv,
        string pumaTruthCsv,
        string pumaVehCsv,
        string? arterialsCsv, int targetZones, IReadOnlyDictionary<int, int>? fixedZones)
    {
        int z = zones.Length;
        Console.WriteLine($"Exporting Multi-Mode & Rail Explorer dataset ({z} zones) to {outPath}...");

        // Map each quadtree zone to its PUMA via block_zones.csv (handles both 351 and 1,199 zones cleanly)
        var (oldZ2P, _) = HousingMarket.LoadPumaTruth(zonePumaCsv, pumaTruthCsv);
        var z2p = new Dictionary<int, string>();
        if (oldZ2P.Count == z)
        {
            z2p = oldZ2P;
        }
        else if (File.Exists("tools/network-bench/out/block_zones.csv"))
        {
            var blockToPuma = new Dictionary<(int Bx, int By), string>();
            foreach (var line in File.ReadLines("tools/network-bench/out/block_zones.csv").Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                if (oldZ2P.TryGetValue(int.Parse(parts[2]), out string? puma))
                    blockToPuma[(int.Parse(parts[0]), int.Parse(parts[1]))] = puma;
            }
            for (int i = 0; i < z; i++)
            {
                var cb = graph.Blocks[zones[i].CentroidBlock];
                if (blockToPuma.TryGetValue((cb.Bx, cb.By), out string? puma))
                    z2p[i] = puma;
            }
        }

        // Load real 2019 ACS PUMS vehicle ownership by PUMA
        var realPumaVeh = new Dictionary<string, (string Name, double Hh, double CarShare)>();
        if (File.Exists(pumaVehCsv))
        {
            foreach (var line in File.ReadLines(pumaVehCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var cols = new List<string>();
                bool inQ = false;
                var cur = new System.Text.StringBuilder();
                foreach (char ch in line)
                {
                    if (ch == '"') inQ = !inQ;
                    else if (ch == ',' && !inQ) { cols.Add(cur.ToString()); cur.Clear(); }
                    else cur.Append(ch);
                }
                cols.Add(cur.ToString());
                if (cols.Count >= 4)
                    realPumaVeh[cols[0].Trim()] = (
                        cols[1].Trim(),
                        double.Parse(cols[2], System.Globalization.CultureInfo.InvariantCulture),
                        double.Parse(cols[3], System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        var realCarOwnZone = new double[z];
        for (int i = 0; i < z; i++)
        {
            if (z2p.TryGetValue(i, out string? p) && realPumaVeh.TryGetValue(p, out var rv))
                realCarOwnZone[i] = Math.Round(100.0 * rv.CarShare, 1);
        }

        // Export exact real LA rail block-links from la_rail.csv: [x0, y0, x1, y1, kind] (0=subway, 1=light_rail, 2=commuter)
        var railLines = new List<int[]>();
        var railDedup = new HashSet<(int, int, int, int, int)>();
        if (File.Exists(railCsv))
        {
            foreach (var line in File.ReadLines(railCsv).Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                int kind = parts[0].Trim() switch { "subway" => 0, "light_rail" => 1, "commuter" => 2, _ => -1 };
                if (kind < 0) continue;
                int x0 = int.Parse(parts[1]), y0 = int.Parse(parts[2]), x1 = int.Parse(parts[3]), y1 = int.Parse(parts[4]);
                var key = (x0 < x1 || (x0 == x1 && y0 <= y1)) ? (x0, y0, x1, y1, kind) : (x1, y1, x0, y0, kind);
                if (railDedup.Add(key))
                    railLines.Add([x0, y0, x1, y1, kind]);
            }
        }

        var homes = zones.Select(zone => zone.MemberBlocks.Sum(b => graph.Blocks[b].Homes)).ToArray();
        var fp = new FreightParams();
        const double PeakCarVehPerCarCommuter = 0.225;
        string[] modeNames = ["Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail"];
        var (laGateways, laFreightRail) = LaFreight(zones);
        var syntheticRailOut = new List<double[]>();
        object? pumaValOut = null;

        object SolveExportScenario(string id, string name, string shortName, string eraNote, int year, MultiModeParams mp, bool addRadialRail, bool closeHighways, bool recordPumaVal = false)
        {
            Console.WriteLine($"  Solving {name}...");
            var scenario = city.Snapshot();
            scenario.Year = year;
            var network = np with
            {
                SurfaceSpeedKmh = EraCurves.SurfaceSpeedKmh(year),
                HighwaySpeedKmh = mp.EnableCar ? EraCurves.HighwaySpeedKmh(year) : 110
            };
            // Road speeds are baked into edge costs at graph construction.
            var roads = year == city.Year ? graph : QuadGraphBuilder.Build(scenario, network, targetZones,
                arterialsCsv, fixedZones: fixedZones).Graph;
            var (urbanLinks, commLinks, hasUrban, hasComm) = MultiMode.LoadRailNetwork(railCsv, roads, zones, mp);
            if (!mp.EnableUrbanRail) { urbanLinks.Clear(); Array.Clear(hasUrban); }
            int baseUrbanCount = urbanLinks.Count;
            int baseCommCount = commLinks.Count;
            if (addRadialRail)
            {
                MultiMode.AddSyntheticRadialRail(zones, urbanLinks, commLinks, hasUrban, hasComm, mp);
                if (syntheticRailOut.Count == 0)
                {
                    for (int k = baseUrbanCount; k < urbanLinks.Count; k++)
                    {
                        var l = urbanLinks[k];
                        syntheticRailOut.Add([Math.Round(zones[l.FromZone].CenterXCells / 256.0, 2), Math.Round(zones[l.FromZone].CenterYCells / 256.0, 2), Math.Round(zones[l.ToZone].CenterXCells / 256.0, 2), Math.Round(zones[l.ToZone].CenterYCells / 256.0, 2), 3]);
                    }
                    for (int k = baseCommCount; k < commLinks.Count; k++)
                    {
                        var l = commLinks[k];
                        syntheticRailOut.Add([Math.Round(zones[l.FromZone].CenterXCells / 256.0, 2), Math.Round(zones[l.FromZone].CenterYCells / 256.0, 2), Math.Round(zones[l.ToZone].CenterXCells / 256.0, 2), Math.Round(zones[l.ToZone].CenterYCells / 256.0, 2), 4]);
                    }
                }
            }

            if (closeHighways)
                for (int e = 0; e < roads.EdgeCount; e++)
                    if (roads.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector) roads.Closed[e] = true;

            var rail = BenchmarkRail(urbanLinks, commLinks, hasUrban, hasComm, laFreightRail);
            var sim = CitySimulation.SolveNetwork(roads, zones, network, mp, rail, laGateways,
                new NuisanceModel(scenario, roads, zones), out var lastPeakCar, out var dampedOd);
            var mm = sim.MultiMode;
            var eq = sim.Housing;
            var shop = sim.Shopping;
            var ue = sim.Assignment;
            var carDist = ue.OdDistMeters;
            FreightResult? fr = mp.EnableCar ? sim.Freight : null;
            double totComm = Math.Max(1.0, mm.ModeTotalCommuters.Sum());
            double allMeanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / totComm;
            double allMeanKm = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m]) / totComm;

            double totHomes = Math.Max(1.0, homes.Sum());
            double avgCarOwn = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarOwnership[i]) / totHomes;

            double hwVmt = 0, hwVht = 0, artVmt = 0, locVmt = 0;
            if (lastPeakCar != null)
            {
                for (int o = 0; o < z; o++)
                {
                    double intraVeh = lastPeakCar[o * z + o];
                    if (intraVeh > 0) locVmt += intraVeh * (zones[o].IntraDistanceMeters / 1000.0);
                }
            }
            if (ue != null)
            {
                for (int e = 0; e < roads.EdgeCount; e++)
                {
                    if (roads.Layer[e] == EdgeLayer.ZoneConnector || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                    double vmt = ue.EdgeFlow[e] * roads.LengthMeters[e] / 1000.0;
                    if (roads.Layer[e] is EdgeLayer.Highway or EdgeLayer.Connector)
                    {
                        hwVmt += vmt;
                        hwVht += ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                    }
                    else if (roads.Layer[e] == EdgeLayer.MajorArterial) artVmt += vmt;
                    else locVmt += vmt;
                }
            }
            double totCarVmt = Math.Max(1.0, hwVmt + artVmt + locVmt);
            double fwyVmtPct = 100.0 * hwVmt / totCarVmt;
            double artVmtPct = 100.0 * artVmt / totCarVmt;
            double locVmtPct = 100.0 * locVmt / totCarVmt;
            double heavyTrkVehPct = 0, lightVanVehPct = 0, railDivPct = 0, commPcePct = 0;
            if (fr != null)
            {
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
                heavyTrkVehPct = 100.0 * fr.HeavyTruckVmtKm / totVehKm;
                lightVanVehPct = 100.0 * fr.LightVanVmtKm / totVehKm;
                commPcePct = 100.0 * commVehKm / totPceKm;
                railDivPct = 100.0 * fr.HeavyRailTrips / Math.Max(1.0, fr.HeavyRailTrips + fr.HeavyTruckTrips);
            }
            if (ue != null)
                Console.WriteLine($"    Car Road Split ({id}): Highway={fwyVmtPct:F1}% | Arterial={artVmtPct:F1}% | Local={locVmtPct:F1}% | HeavyTrk={heavyTrkVehPct:F1}% | Van={lightVanVehPct:F1}% | RailDiv={railDivPct:F1}%");

            double rScale = 415.0 / Math.Max(1e-6, Median(eq.Rent));
            double stRentNum = 0, stDen = 0, nonRentNum = 0, nonDen = 0;
            var carOwnArr = new double[z];
            var carGainArr = new double[z];
            var transitPctArr = new double[z];
            var railPctArr = new double[z];
            var walkBikePctArr = new double[z];
            var carPctArr = new double[z];
            var rentArr = new double[z];
            var stnArr = new int[z];

            for (int o = 0; o < z; o++)
            {
                carOwnArr[o] = Math.Round(100.0 * mm.CarOwnership[o], 1);
                carGainArr[o] = Math.Round(mm.CarAccessGain[o], 2);
                rentArr[o] = Math.Round(eq.Rent[o] * rScale, 1);
                stnArr[o] = (hasUrban[o] ? 1 : 0) | (hasComm[o] ? 2 : 0);
                if (stnArr[o] > 0) { stRentNum += rentArr[o] * homes[o]; stDen += homes[o]; }
                else { nonRentNum += rentArr[o] * homes[o]; nonDen += homes[o]; }

                double wSum = 0, cSum = 0, trSum = 0, rlSum = 0, wbSum = 0;
                int row = o * z;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[row + d];
                    if (c <= 0) continue;
                    wSum += c;
                    cSum += c * mm.ModeShares[(int)TravelMode.Car][row + d];
                    double rSh = mm.ModeShares[(int)TravelMode.UrbanRail][row + d] + mm.ModeShares[(int)TravelMode.CommuterRail][row + d];
                    rlSum += c * rSh;
                    trSum += c * (rSh + mm.ModeShares[(int)TravelMode.Bus][row + d]);
                    wbSum += c * (mm.ModeShares[(int)TravelMode.Walk][row + d] + mm.ModeShares[(int)TravelMode.Bike][row + d]);
                }
                if (wSum > 0)
                {
                    carPctArr[o] = Math.Round(100.0 * cSum / wSum, 1);
                    transitPctArr[o] = Math.Round(100.0 * trSum / wSum, 1);
                    railPctArr[o] = Math.Round(100.0 * rlSum / wSum, 1);
                    walkBikePctArr[o] = Math.Round(100.0 * wbSum / wSum, 1);
                }
            }

            if (recordPumaVal && realPumaVeh.Count > 0)
            {
                var pNum = new Dictionary<string, double>();
                var pDen = new Dictionary<string, double>();
                for (int i = 0; i < z; i++)
                {
                    if (!z2p.TryGetValue(i, out string? p)) continue;
                    double w = Math.Max(1.0, homes[i]);
                    pNum[p] = pNum.GetValueOrDefault(p) + mm.CarOwnership[i] * w;
                    pDen[p] = pDen.GetValueOrDefault(p) + w;
                }
                var rows = new List<(double Pred, double Real, double Hh)>();
                foreach (var (p, den) in pDen)
                    if (realPumaVeh.TryGetValue(p, out var rv))
                        rows.Add((pNum[p] / den, rv.CarShare, rv.Hh));
                if (rows.Count >= 5)
                {
                    double predW = rows.Sum(r => r.Pred * r.Hh) / rows.Sum(r => r.Hh);
                    double realW = rows.Sum(r => r.Real * r.Hh) / rows.Sum(r => r.Hh);
                    double mae = rows.Average(r => Math.Abs(r.Pred - r.Real));
                    double mpMean = rows.Average(r => r.Pred), mrMean = rows.Average(r => r.Real);
                    double cov = 0, vp = 0, vr = 0;
                    foreach (var r in rows) { double a = r.Pred - mpMean, b = r.Real - mrMean; cov += a * b; vp += a * a; vr += b * b; }
                    double pearson = vp > 0 && vr > 0 ? cov / Math.Sqrt(vp * vr) : 0;
                    var rankP = rows.Select((r, i) => (r.Pred, i)).OrderBy(x => x.Pred).Select((x, rk) => (x.i, (double)rk)).ToDictionary(x => x.i, x => x.Item2);
                    var rankR = rows.Select((r, i) => (r.Real, i)).OrderBy(x => x.Real).Select((x, rk) => (x.i, (double)rk)).ToDictionary(x => x.i, x => x.Item2);
                    double mrp = rankP.Values.Average(), mrr = rankR.Values.Average(), scov = 0, svp = 0, svr = 0;
                    for (int i = 0; i < rows.Count; i++) { double a = rankP[i] - mrp, b = rankR[i] - mrr; scov += a * b; svp += a * a; svr += b * b; }
                    double spearman = svp > 0 && svr > 0 ? scov / Math.Sqrt(svp * svr) : 0;
                    pumaValOut = new
                    {
                        count = rows.Count,
                        predPct = Math.Round(100.0 * predW, 2),
                        realPct = Math.Round(100.0 * realW, 2),
                        pearsonR = Math.Round(pearson, 3),
                        spearmanRho = Math.Round(spearman, 3),
                        maePp = Math.Round(100.0 * mae, 2),
                    };
                }
            }


            double carFreeBikePct = MultiMode.ComputeCarFreeBikePct(mm, eq.CommuteOd);
            double bikePctLog = 100.0 * mm.ModeTotalCommuters[(int)TravelMode.Bike] / totComm;
            Console.WriteLine($"  [{id}] CarOwn={100.0 * avgCarOwn:F1}% | Bike={bikePctLog:F2}% (CarFreeBike={carFreeBikePct:F2}%) | MeanMin={allMeanMin:F1}m | Hwy/Art/Loc={fwyVmtPct:F1}/{artVmtPct:F1}/{locVmtPct:F1}%");

            return new
            {
                id,
                name,
                shortName,
                eraNote,
                hasHighways = !closeHighways,
                hasSyntheticRail = addRadialRail,
                carOwnPct = Math.Round(100.0 * avgCarOwn, 1),
                carOwnMinPct = Math.Round(100.0 * mm.CarOwnership.Min(), 1),
                carOwnMaxPct = Math.Round(100.0 * mm.CarOwnership.Max(), 1),
                meanMin = Math.Round(allMeanMin, 1),
                meanKm = Math.Round(allMeanKm, 1),
                hwVmtM = Math.Round(hwVmt / 1e6, 2),
                hwSpeedKmh = hwVht > 0 ? Math.Round(hwVmt / hwVht, 1) : 0.0,
                fwyVmtSharePct = Math.Round(fwyVmtPct, 1),
                artVmtSharePct = Math.Round(artVmtPct, 1),
                localVmtSharePct = Math.Round(locVmtPct, 1),
                commutePceSharePct = Math.Round(commPcePct, 1),
                heavyTruckVmtPct = Math.Round(heavyTrkVehPct, 1),
                lightVanVmtPct = Math.Round(lightVanVehPct, 1),
                freightRailDivPct = Math.Round(railDivPct, 1),
                stationRent = Math.Round(stRentNum / Math.Max(1.0, stDen), 0),
                nonStationRent = Math.Round(nonRentNum / Math.Max(1.0, nonDen), 0),
                welfare = Math.Round(eq.MeanWelfare, 4),
                modes = Enumerable.Range(0, MultiMode.ModeCount).Select(m => new
                {
                    mode = modeNames[m],
                    sharePct = Math.Round(100.0 * mm.ModeTotalCommuters[m] / totComm, 2),
                    commuters = Math.Round(mm.ModeTotalCommuters[m]),
                    meanMin = Math.Round(mm.ModeMeanMin[m], 1),
                    medMin = Math.Round(mm.ModeMedianMin[m], 1),
                    meanKm = Math.Round(mm.ModeMeanDistKm[m], 1),
                }).ToArray(),
                carOwn = carOwnArr,
                carGain = carGainArr,
                transitPct = transitPctArr,
                railPct = railPctArr,
                walkBikePct = walkBikePctArr,
                carPct = carPctArr,
                rent = rentArr,
                station = stnArr,
                freightAccess = fr != null ? fr.FreightAccess.Select(v => Math.Round(v, 2)).ToArray() : Enumerable.Repeat(1.0, z).ToArray(),
                airportAccess = fr != null ? fr.AirportAccess.Select(v => Math.Round(v, 2)).ToArray() : Enumerable.Repeat(1.0, z).ToArray(),
            };
        }

        var scLa2019 = SolveExportScenario(
            "la2019", "Real LA 2019", "LA 2019",
            "3-tier roads + real LA Metro Subway/LRT & Metrolink",
            2019, EraCurves.ForYear(2019), addRadialRail: false, closeHighways: false, recordPumaVal: true);

        var chicagoParams = new MultiModeParams(
            BusSpeedFactor: 0.75, BusWaitMin: 4.0, UrbanRailWaitMin: 2.5, CommuterRailWaitMin: 5.0,
            BikeAccessShare: 0.45, AscBike: 1.35, AscBus: 0.50, AscUrbanRail: 0.15, AscCommuterRail: 0.35, DowntownParkingPenalty: 0.85);
        var scHighTransit = SolveExportScenario(
            "highTransit", "High-Transit / Chicago-Style LA", "High-Transit",
            "Radial Metro + 10-min RER + boulevard BRT + downtown parking pricing",
            2019, chicagoParams, addRadialRail: true, closeHighways: false);

        var sc1925 = SolveExportScenario(
            "era1925", "1925 Early-Car & Streetcar Era", "1925 Era",
            "Expensive early autos, no freeways, electric streetcars + Pacific Electric interurban rail",
            1925, EraCurves.ForYear(1925) with { EnableUrbanRail = false }, addRadialRail: false, closeHighways: true);

        var sc1860 = SolveExportScenario(
            "era1860", "1860 Pre-Car Era", "1860 Era",
            "Walk + horsecar omnibuses + steam commuter rail (no cars, no freeways)",
            1860, EraCurves.ForYear(1860) with { EnableUrbanRail = false }, addRadialRail: false, closeHighways: true);

        var payload = new
        {
            engineVersion = "4C",
            zones = z,
            acsModes = new[]
            {
                new { mode = "Walk", sharePct = 2.30, meanMin = 13.1, medMin = 10.0 },
                new { mode = "Bike", sharePct = 0.60, meanMin = 22.6, medMin = 17.0 },
                new { mode = "Car", sharePct = 91.22, meanMin = 31.7, medMin = 25.0 },
                new { mode = "Bus", sharePct = 3.25, meanMin = 51.5, medMin = 45.0 },
                new { mode = "UrbanRail", sharePct = 0.53, meanMin = 58.0, medMin = 52.0 },
                new { mode = "CommuterRail", sharePct = 0.28, meanMin = 77.7, medMin = 60.0 },
            },
            modeTaus = new[]
            {
                new { mode = "Walk", tauMin = 6.5, note = "Short comfort limit (~10-15 min)" },
                new { mode = "Bike", tauMin = 10.5, note = "Effort-limited (~15-25 min)" },
                new { mode = "Car", tauMin = 15.0, note = "Classic Marchetti anchor (~30 min)" },
                new { mode = "Bus", tauMin = 17.0, note = "In-vehicle relaxed, wait hurts 1.7x" },
                new { mode = "UrbanRail", tauMin = 20.0, note = "Smooth ride, predictable timetable" },
                new { mode = "CommuterRail", tauMin = 28.0, note = "Seated/reading — 60-80 min commutes!" },
            },
            pumaValidation = pumaValOut,
            realCarOwn = realCarOwnZone,
            railLines,
            syntheticRail = syntheticRailOut,
            gateways = laGateways.Select(gw => new
            {
                name = gw.Name,
                kind = gw.Kind.ToString().ToLowerInvariant(),
                x = Math.Round(zones[gw.ZoneId].CenterXCells / 256.0, 1),
                y = Math.Round(zones[gw.ZoneId].CenterYCells / 256.0, 1),
                cap = Math.Round(gw.CapacityWeight, 2),
            }).ToArray(),
            scenarios = new
            {
                la2019 = scLa2019,
                highTransit = scHighTransit,
                era1925 = sc1925,
                era1860 = sc1860,
            },
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload));
        Console.WriteLine($"Wrote {Path.GetFullPath(outPath)} ({new FileInfo(outPath).Length / 1024.0:F0} KB, {railLines.Count} real rail links, {syntheticRailOut.Count} synthetic links)");
    }

    internal static CityDocument LoadLa(string dataDir, int year)
    {
        var slot = MapCatalog.Open(dataDir, readOnly: true).Maps.Single(m => m.Name == $"Los Angeles {year}");
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText(Path.Combine(dataDir, "maps", slot.Id, "city.json")), warnings);
        if (warnings.Count != 0) throw new InvalidDataException(warnings[0]);
        if (city.Year != year) throw new InvalidDataException($"Unexpected year in {slot.Name}.");
        return city;
    }

    private const int Side = NuisanceModel.Side;
    private const int Cells = EditorConstants.BlockCells;

    internal static Dictionary<int, int> ReadGrid(string file)
    {
        var result = new Dictionary<int, int>();
        foreach (var line in File.ReadLines(Path.Combine("tools/network-bench/out", file)).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = line.Split(',');
            int x = int.Parse(fields[0]), y = int.Parse(fields[1]), z = int.Parse(fields[2]);
            if ((uint)x >= Side || (uint)y >= Side || z < 0) throw new InvalidDataException($"Bad grid row in {file}");
            result.Add(y * Side + x, z);
        }
        if (!result.Values.Distinct().Order().SequenceEqual(Enumerable.Range(0, result.Values.Max() + 1)))
            throw new InvalidDataException($"Missing zone IDs in {file}");
        return result;
    }

    internal sealed class GrowthGrid(Dictionary<int, int> coarse, CityDocument native)
    {
        private readonly int zones350 = coarse.Values.Max() + 1;
        private readonly Dictionary<int, SourceCounts> observed = Stocks(native);

        // New settlements can lie outside the 2019 mainland footprint. Assign their
        // stocks to the nearest mapped block for display only. Keep the CSV areas fixed.
        private readonly Dictionary<int, int> display = new(coarse);
        internal int DisplayZone(int block)
        {
            if (display.TryGetValue(block, out int id)) return id;
            int x = block % Side, y = block / Side;
            int closest = coarse.Keys.MinBy(k =>
            {
                int dx = k % Side - x, dy = k / Side - y;
                return dx * dx + dy * dy;
            });
            return display[block] = coarse[closest];
        }

        internal (double Homes, double Jobs, double Office, double Industry) Correlations(CityDocument city)
        {
            // Compare across the 351 coarse LA zones against real 2019 stocks (apples-to-apples with milestone benchmarks).
            var predicted = Stocks(city);
            double Correlation(Func<SourceCounts, double> select)
            {
                var predZ = new double[zones350];
                var obsZ = new double[zones350];
                foreach (var (block, s) in predicted) predZ[DisplayZone(block)] += select(s);
                foreach (var (block, s) in observed) if (coarse.TryGetValue(block, out int z)) obsZ[z] += select(s);
                var pairs = Enumerable.Range(0, zones350).Select(z => (X: predZ[z], Y: obsZ[z])).ToArray();
                return Math.Round(Pearson(pairs) ?? 0, 3);
            }
            return (Correlation(s => s.Homes), Correlation(s => s.Jobs),
                Correlation(s => s.Office), Correlation(s => s.Industrial));
        }
    }

    public static void ExportGrowth4C(string outPath, string dataDir)
    {
        var seed = LoadLa(dataDir, 1860);
        var native = LoadLa(dataDir, 2019);
        var rivers = RiverStore.Load(Path.Combine(dataDir, "terrain", "rivers.json"));
        var history = new HistoricalLosAngeles(native);
        var options = new GrowthOptions(TargetZones: 256);
        var coarse = ReadGrid("block_zones.csv");
        var fine = ReadGrid("block_zones_1200.csv");
        int zones350 = coarse.Values.Max() + 1, zones1200 = fine.Values.Max() + 1;
        var z350Blocks = new int[zones350];
        foreach (int z in coarse.Values) z350Blocks[z]++;
        var map1200To350 = Enumerable.Repeat(-1, zones1200).ToArray();
        foreach (var (block, id) in fine)
        {
            if (!coarse.TryGetValue(block, out int parent) || (map1200To350[id] >= 0 && map1200To350[id] != parent))
                throw new InvalidDataException($"Fine zone {id} has no unique parent on the Explorer grid.");
            map1200To350[id] = parent;
        }

        var grid = new GrowthGrid(coarse, native);
        object Run(string name, bool full, bool transitFirst)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var city = seed.Snapshot();
            if (transitFirst) city.Policy = city.Policy with { TransitStationUpzoning = true };
            GrowthWarmState? warm = null;
            var series = new List<object>();
            var snapshots = new List<object>();
            var sim = CitySimulation.Solve(city, new CitySimOptions(TargetZones: options.TargetZones));
            double welfare = sim.Housing.MeanWelfare;
            while (true)
            {
                var turn = SimApiEngine.Turn(city, sim, welfare, 0);
                var (seriesPoint, snapPoint) = GrowthPoint(city, sim, turn, warm?.AgglomWage ?? 1, coarse, grid.DisplayZone, zones350);
                series.Add(seriesPoint);
                if (snapPoint != null)
                {
                    snapshots.Add(snapPoint);
                    if (city.Year % 10 == 0)
                        Console.WriteLine($"{name} {city.Year}: {turn.Homes:N0} homes, {turn.Jobs:N0} jobs");
                }
                if (city.Year == 2020) break;
                history.Open(city, full, transitFirst: transitFirst);
                var step = CityGrowthEngine.Step(city, options, warm, rivers: rivers);
                city = step.City;
                warm = step.Warm;
                sim = step.Simulation;
                welfare = step.Summary.Welfare;
            }

            var fit = grid.Correlations(city);
            return new
            {
                name, totalSeconds = Math.Round(timer.Elapsed.TotalSeconds, 1),
                homesCorr2019 = fit.Homes, jobsCorr2019 = fit.Jobs,
                officeCorr2019 = fit.Office, indCorr2019 = fit.Industry,
                series, snapshots
            };
        }

        static double B(int cells) => Math.Round(cells / (double)Cells, 1);
        var scheduled = history.ScheduledLinks().ToList();
        var hwSchedule = scheduled
            .Where(s => s.Link.Kind == InfrastructureKind.Highway && s.Year >= 0)
            .Select(s => new double[] { B(s.Link.X0), B(s.Link.Y0), B(s.Link.X1), B(s.Link.Y1), s.Year })
            .ToArray();
        var blvdSchedule = seed.Infrastructure.Links()
            .Where(l => l.Kind == InfrastructureKind.SurfaceRoad)
            .Select(l => new double[] { B(l.X0), B(l.Y0), B(l.X1), B(l.Y1), 0 })
            .Concat(scheduled
                .Where(s => s.Link.Kind == InfrastructureKind.SurfaceRoad && s.Year >= 0)
                .Select(s => new double[] { B(s.Link.X0), B(s.Link.Y0), B(s.Link.X1), B(s.Link.Y1), s.Year }))
            .ToArray();
        static int RailCode(RailMode? mode) => mode switch
        {
            RailMode.Subway => 0,
            RailMode.LightRail => 1,
            RailMode.CommuterRail => 2,
            RailMode.FreightRail => 3,
            _ => -1,
        };
        var railSchedule = scheduled
            .Where(s => s.Link.Kind == InfrastructureKind.Railway && s.Year >= 0 && RailCode(s.Link.Rail?.Mode) >= 0)
            .Select(s => new double[] { B(s.Link.X0), B(s.Link.Y0), B(s.Link.X1), B(s.Link.Y1), RailCode(s.Link.Rail?.Mode), s.Year })
            .ToArray();
        var radialSchedule = history.RadialLinks()
            .Where(s => RailCode(s.Link.Rail?.Mode) >= 0)
            .Select(s => new double[] { B(s.Link.X0), B(s.Link.Y0), B(s.Link.X1), B(s.Link.Y1), RailCode(s.Link.Rail?.Mode), s.Year })
            .ToArray();

        var payload = new
        {
            engineVersion = "4C", zones350, zones1200, z350Blocks, map1200To350,
            correlationMethod = "Pearson across 351 coarse LA zones (2020 grown vs real 2019)",
            network = new { highways = hwSchedule, boulevards = blvdSchedule, rail = railSchedule, transitRadials = radialSchedule },
            historical = Run("Historical LA", full: true, transitFirst: false),
            transitFirst = Run("Transit-First LA", full: true, transitFirst: true),
            control = Run("Historical Control", full: false, transitFirst: false)
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        }));
    }

    private static Dictionary<int, SourceCounts> Stocks(CityDocument city) =>
        city.Placements.Where(p => p.Source != null).ToDictionary(p => p.Y / Cells * Side + p.X / Cells, p => p.Source!);

    private static (object Series, object? Snapshot) GrowthPoint(CityDocument city, CitySimulationResult sim, ApiGrowthTurn turn,
        double agglomWage, Dictionary<int, int> grid, Func<int, int> displayZone, int count)
    {
        var homes = new double[count];
        var jobs = new double[count];
        var office = new double[count];
        var ind = new double[count];
        var rents = new double[count];
        var carOwnZ = new double[count];
        var transitZ = new double[count];
        var stnZ = new int[count];
        var nuisanceZ = new double[count];
        var desirabilityZ = new double[count];
        var stocks = Stocks(city);
        var zoneHomes = new double[sim.Zones.Length];
        double rooms = 0, core = 0, coreHomes = 0, outer = 0, outerHomes = 0;
        foreach (var (block, s) in stocks)
        {
            int z = displayZone(block);
            homes[z] += s.Homes;
            jobs[z] += s.Jobs;
            office[z] += s.Office;
            ind[z] += s.Industrial;
            rooms += s.Rooms;
        }

        // Match NuisanceModel's home weighting, with area means in unsettled zones.
        var environmentalWeight = new double[count];
        void Environment(int block, int z, double weight)
        {
            nuisanceZ[z] += weight * sim.Nuisance.BlockTotalNuisance[block];
            desirabilityZ[z] += weight * sim.Nuisance.BlockDesirability[block];
            environmentalWeight[z] += weight;
        }
        foreach (var (block, s) in stocks)
        {
            int z = displayZone(block);
            if (homes[z] > 1) Environment(block, z, s.Homes);
        }
        foreach (var (block, z) in grid)
            if (homes[z] <= 1) Environment(block, z, 1);

        var marketWeight = new double[count];
        var transit = new double[sim.Zones.Length];
        for (int o = 0; o < transit.Length; o++)
        {
            double trips = 0, transitTrips = 0;
            for (int d = 0; d < transit.Length; d++)
            {
                int k = o * transit.Length + d;
                double commuters = sim.Housing.CommuteOd[k];
                if (commuters <= 0) continue;
                trips += commuters;
                var shares = sim.MultiMode.ModeShares;
                transitTrips += commuters * (shares[(int)TravelMode.Bus][k] +
                    shares[(int)TravelMode.UrbanRail][k] + shares[(int)TravelMode.CommuterRail][k]);
            }
            transit[o] = trips > 0 ? transitTrips / trips : 0;
        }
        foreach (var station in sim.Stations)
        {
            if (station.Mode == RailMode.FreightRail) continue;
            int x = Math.Clamp((int)(station.XCells / Cells), 0, Side - 1);
            int y = Math.Clamp((int)(station.YCells / Cells), 0, Side - 1);
            stnZ[displayZone(y * Side + x)] |= station.Mode == RailMode.CommuterRail ? 2 : 1;
        }
        foreach (var b in sim.Graph.Blocks)
        {
            int i = b.NodeId;
            if ((uint)i >= sim.Zones.Length) continue;
            double rent = sim.Housing.Rent[i];
            zoneHomes[i] += b.Homes;
            int basin = Validation.BasinAt(b.XCells, b.YCells);
            if (basin is 0 or 1) { core += rent * b.Homes; coreHomes += b.Homes; }
            if (basin is 5 or 6 or 7) { outer += rent * b.Homes; outerHomes += b.Homes; }
            int z = displayZone(b.By * Side + b.Bx);
            double weight = homes[z] > 1 ? b.Homes : 1;
            marketWeight[z] += weight;
            rents[z] += weight * rent;
            carOwnZ[z] += weight * sim.MultiMode.CarOwnership[i];
            transitZ[z] += weight * transit[i];
        }
        for (int z = 0; z < count; z++)
        {
            double w = marketWeight[z];
            rents[z] = w > 0 ? Math.Round(rents[z] / w, 1) : 0;
            carOwnZ[z] = w > 0 ? Math.Round(100 * carOwnZ[z] / w, 1) : 0;
            transitZ[z] = w > 0 ? Math.Round(100 * transitZ[z] / w, 1) : 0;
            nuisanceZ[z] = Math.Round(nuisanceZ[z] / environmentalWeight[z], 4);
            desirabilityZ[z] = Math.Round(desirabilityZ[z] / environmentalWeight[z], 4);
        }

        double km = 0, hours = 0;
        for (int e = 0; e < sim.Graph.EdgeCount; e++)
        {
            if (sim.Graph.Layer[e] is not (EdgeLayer.Highway or EdgeLayer.Connector)) continue;
            double flow = sim.Assignment.EdgeFlow[e];
            if (flow <= 0) continue;
            km += flow * sim.Graph.LengthMeters[e] / 1000;
            hours += flow * sim.Assignment.EdgeTimeSec[e] / 3600;
        }
        double minCar = sim.MultiMode.CarOwnership.Where((_, i) => zoneHomes[i] > 0).DefaultIfEmpty().Min();
        var modes = turn.ModeShares;
        double popM = Math.Round(turn.Population / 1e6, 3);
        double homesM = Math.Round(turn.Homes / 1e6, 3);
        double jobsM = Math.Round(turn.Jobs / 1e6, 3);
        double rmPerH = Math.Round(rooms / Math.Max(1, turn.Homes), 2);
        double pPerH = Math.Round(turn.Population / Math.Max(1, turn.Homes), 2);
        double retailM = Math.Round((turn.Jobs - office.Sum() - ind.Sum()) / 1e6, 3);
        double officeM = Math.Round(office.Sum() / 1e6, 3);
        double indM = Math.Round(ind.Sum() / 1e6, 3);
        double meanRent = Math.Round(turn.MeanRent, 1);
        double coreRent = Math.Round(core / Math.Max(1, coreHomes), 1);
        double outerRent = Math.Round(outer / Math.Max(1, outerHomes), 1);
        double commMin = Math.Round(turn.MeanCommuteMin, 1);
        double commKm = Math.Round(sim.MeanCommuteKm, 1);
        double carOwn = Math.Round(100 * turn.CarOwnership, 1);
        double carOwnMin = Math.Round(100 * minCar, 1);
        double carSh = Math.Round(100 * modes[(int)TravelMode.Car], 1);
        double trSh = Math.Round(100 * (modes[(int)TravelMode.Bus] + modes[(int)TravelMode.UrbanRail] + modes[(int)TravelMode.CommuterRail]), 1);
        double wbSh = Math.Round(100 * (modes[(int)TravelMode.Walk] + modes[(int)TravelMode.Bike]), 1);
        double hwVmt = Math.Round(km / 1e6, 2);
        double hwSpd = Math.Round(hours > 0 ? km / hours : 0, 1);
        double agglomR = Math.Round(agglomWage, 3);
        double welfareR = Math.Round(turn.Welfare, 3);
        double oxnardHomes = Math.Round(turn.OxnardHomes);
        double oxnardJobs = Math.Round(turn.OxnardJobs);
        double palmdaleHomes = Math.Round(turn.PalmdaleHomes);
        double palmdaleJobs = Math.Round(turn.PalmdaleJobs);

        object seriesObj = new
        {
            year = turn.Year, popM, homesM, jobsM, rmPerH, pPerH, rent = meanRent, coreRent, outerRent,
            commMin, commKm, carOwn, carOwnMin, carSh, trSh, wbSh, hwVmt, agglomWage = agglomR, welfare = welfareR,
            oxnardHomes, oxnardJobs, palmdaleHomes, palmdaleJobs
        };

        for (int z = 0; z < count; z++)
        {
            homes[z] = Math.Round(homes[z]);
            jobs[z] = Math.Round(jobs[z]);
            office[z] = Math.Round(office[z]);
            ind[z] = Math.Round(ind[z]);
            nuisanceZ[z] = Math.Round(nuisanceZ[z], 3);
            desirabilityZ[z] = Math.Round(desirabilityZ[z], 3);
        }
        object snapObj = new
        {
            year = turn.Year, popM, homesM, jobsM, rmPerH, pPerH, retailM, officeM, indM,
            rent = meanRent, coreRent, outerRent, commMin, commKm, carOwn, carOwnMin, carSh, trSh, wbSh,
            hwVmt, hwSpd, agglomWage = agglomR, welfare = welfareR,
            oxnardHomes, oxnardJobs, palmdaleHomes, palmdaleJobs,
            homes, jobs, office, ind, rents, carOwnZ, transitZ, stnZ, nuisanceZ, desirabilityZ
        };
        return (seriesObj, snapObj);
    }
}
