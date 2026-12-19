using System.Diagnostics;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

internal static class Program
{
    private readonly record struct CorridorProbe(
        string Name,
        double HalfX0,
        double HalfY0,
        double HalfX1,
        double HalfY1,
        string RealRef);

    // Coordinates are half-blocks from tools/la-preview/highways/layout.txt.
    private static readonly CorridorProbe[] Probes =
    [
        new("I-405 Sepulveda Pass (SFV <-> Westside)", 192, 193, 169, 224, "~12k-15k peak dir/hr (280k-350k AADT)"),
        new("I-405 Westside / LAX",                  165, 239, 157, 255, "~12k-15k peak dir/hr (300k+ AADT)"),
        new("I-10 Santa Monica (Westside <-> DTLA)", 169, 224, 196, 252, "~10k-14k peak dir/hr (250k-300k AADT)"),
        new("US-101 Hollywood (SFV <-> DTLA)",       204, 211, 205, 252, "~10k-13k peak dir/hr (240k-290k AADT)"),
        new("I-5 Santa Ana (DTLA <-> OC)",           202, 302, 202, 339, "~9k-13k peak dir/hr  (220k-280k AADT)"),
        new("I-10 San Bernardino (SGV <-> IE)",      245, 296, 275, 331, "~9k-12k peak dir/hr  (210k-260k AADT)"),
        new("SR-91 Riverside (IE <-> OC)",           261, 395, 225, 370, "~9k-13k peak dir/hr  (220k-280k AADT)"),
        new("I-110 Harbor (South Bay <-> DTLA)",     171, 271, 196, 252, "~9k-12k peak dir/hr  (220k-270k AADT)"),
        new("SR-14 Antelope Valley (outer)",         354, 147, 311, 184, "~3k-6k peak dir/hr   (70k-120k AADT)"),
    ];

    public static void Main(string[] args)
    {
        if (args.Contains("--serve") || args.Contains("--export-live-web"))
        {
            int dataIndex = Array.IndexOf(args, "--data");
            if (dataIndex == args.Length - 1) throw new ArgumentException("Expected --data <directory>.");
            string directory = dataIndex < 0 ? "data" : args[dataIndex + 1];
            if (args.Contains("--serve"))
            {
                int portIndex = Array.IndexOf(args, "--port");
                int port = 5177;
                if (portIndex >= 0 && (portIndex + 1 == args.Length ||
                    !int.TryParse(args[portIndex + 1], out port) || port is < 1 or > 65535))
                    throw new ArgumentException("Expected --port 1..65535.");
                SimApiServer.Run(directory, port).GetAwaiter().GetResult();
            }
            else SimApiServer.Export(directory);
            return;
        }
        if (args.Contains("--build-la-1860")) { NativeLosAngeles.Build1860(); return; }
        if (args.Contains("--test-growth-engine")) { NativeLosAngeles.TestGrowth(); return; }
        if (args.Contains("--test-growth-calib")) { NativeLosAngeles.TestGrowthCalibration(); return; }
        if (args.Contains("--test-growth-historical")) { NativeLosAngeles.TestGrowthHistorical(); return; }
        if (args.Contains("--test-growth-infra")) { NativeLosAngeles.TestGrowthWithInfra(); return; }
        if (args.Contains("--farm-hub-study")) { FarmStudy.RunHubComparison(Path.Combine("data", "terrain")); return; }
        if (args.Contains("--farm-hub-verify")) { FarmStudy.RunSecondaryGrowthVerify(Path.Combine("data", "terrain")); return; }
        if (args.Contains("--build-native-la"))
        {
            NativeLosAngeles.Build();
            return;
        }
        if (args.Contains("--score-native-la"))
        {
            NativeLosAngeles.Score(ProjectStore.ParseCity(File.ReadAllText("data/city.json"), []), 400);
            return;
        }
        if (args.Contains("--exit-study"))
        {
            ExitStudy.Run();
            return;
        }
        if (args.Contains("--exit-study-cities"))
        {
            NycBench.RunAutoExitCrossCity();
            return;
        }
        if (args.Contains("--nuisance-study"))
        {
            NuisanceStudy.Run(args.Contains("--share-only"), args.Contains("--wind-only"), args.Contains("--hills-only"));
            return;
        }
        string dataDir = "data";
        string? exportZonesPath = null;
        string? lodesOdPath = null;
        string? exportExplorerPath = null;
        string? exportMultiModePath = null;
        string? exportGrowthPath = null;
        string? farmStudy = null;
        string? exportNycPath = null;
        string? exportDfwPath = null;
        string? exportLondonPath = null;
        string? arterialsCsv = null;
        bool runHousing = false;
        bool runQuadStudy = false;
        bool runCalibrateFwy = false;
        bool runArterialStudy = false;
        bool runMultiModeStudy = false;
        bool runFreightStudy = false;
        bool runGrowthStudy = false;
        bool runNycStudy = false;
        bool runDfwStudy = false;
        bool runLondonStudy = false;
        bool useQuadGraph = false;
        int targetZones = 350;
        double tauMin = 15.0;
        double commutePeakShare = 0.225;
        double nonCommuteMult = 1.45;
        int fwIters = 25;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data" when i + 1 < args.Length: dataDir = args[++i]; break;
                case "--export-zones" when i + 1 < args.Length: exportZonesPath = args[++i]; break;
                case "--lodes" when i + 1 < args.Length: lodesOdPath = args[++i]; break;
                case "--export-explorer" when i + 1 < args.Length: exportExplorerPath = args[++i]; break;
                case "--export-multimode" when i + 1 < args.Length: exportMultiModePath = args[++i]; break;
                case "--export-growth" or "--export-growth-4c" when i + 1 < args.Length: exportGrowthPath = args[++i]; break;
                case "--export-nyc" when i + 1 < args.Length: exportNycPath = args[++i]; break;
                case "--export-dfw" when i + 1 < args.Length: exportDfwPath = args[++i]; break;
                case "--export-london" when i + 1 < args.Length: exportLondonPath = args[++i]; break;
                case "--arterials" when i + 1 < args.Length: arterialsCsv = args[++i]; break;
                case "--housing": runHousing = true; break;
                case "--quad-study": runQuadStudy = true; break;
                case "--calibrate-fwy": runCalibrateFwy = true; break;
                case "--arterial-study": runArterialStudy = true; break;
                case "--multimode-study": runMultiModeStudy = true; break;
                case "--freight-study": runFreightStudy = true; break;
                case "--growth-study": runGrowthStudy = true; break;
                case "--farm-study":
                    farmStudy = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "fields";
                    break;
                case "--nyc-study": runNycStudy = true; break;
                case "--dfw-study": runDfwStudy = true; break;
                case "--london-study": runLondonStudy = true; break;
                case "--quad": useQuadGraph = true; break;
                case "--zones" when i + 1 < args.Length: targetZones = int.Parse(args[++i]); break;
                case "--tau" when i + 1 < args.Length: tauMin = double.Parse(args[++i]); break;
                case "--iters" when i + 1 < args.Length: fwIters = int.Parse(args[++i]); break;
            }
        }

        if (runNycStudy || exportNycPath != null)
        {
            NycBench.Run(targetZones: targetZones > 350 ? targetZones : 450, exportJsonPath: exportNycPath);
            return;
        }
        if (runDfwStudy || exportDfwPath != null)
        {
            NycBench.RunDfw(targetZones: targetZones > 350 ? targetZones : 400, exportJsonPath: exportDfwPath);
            return;
        }
        if (runLondonStudy || exportLondonPath != null)
        {
            NycBench.RunLondon(targetZones: targetZones > 350 ? targetZones : 450, exportJsonPath: exportLondonPath);
            return;
        }

        if (exportGrowthPath != null)
        {
            ExplorerExport.ExportGrowth4C(exportGrowthPath, dataDir);
            return;
        }
        if (exportExplorerPath != null || exportMultiModePath != null)
        {
            var la = ExplorerExport.LoadLa(dataDir, 2019);
            if (!args.Contains("--zones")) targetZones = 1200;
            bool arterials = arterialsCsv != null || la.PerimeterRoads.Any(r => r.Lanes >= 2) ||
                la.Infrastructure.Edges.Any(e => e.Kind == InfrastructureKind.SurfaceRoad && e.Lanes?.Forward >= 2);
            var exportParams = new NetworkParams(SurfaceSpeedKmh: EraCurves.SurfaceSpeedKmh(la.Year),
                HighwaySpeedKmh: EraCurves.HighwaySpeedKmh(la.Year), SurfaceCapacityPerFace: arterials ? 1800 : 3600);
            // QuadGraphBuilder captures HighwayPlan, including E5 automatic exits.
            var grid = targetZones switch
            {
                1200 or 1199 => ExplorerExport.ReadGrid("block_zones_1200.csv"),
                350 or 351 => ExplorerExport.ReadGrid("block_zones.csv"),
                _ => null
            };
            var (qGraph, qZones, _) = QuadGraphBuilder.Build(la, exportParams, targetZones, arterialsCsv, fixedZones: grid);
            const string zonePumas = "tools/network-bench/out/zone_pumas.csv";
            const string truth = "tools/network-bench/out/la_puma_truth.csv";
            if (exportExplorerPath != null)
                ExplorerExport.Export(exportExplorerPath, la, qGraph, qZones, exportParams,
                    lodesOdPath, zonePumas, truth, fwIters: Math.Min(fwIters, 18));
            if (exportMultiModePath != null)
                ExplorerExport.ExportMultiMode(exportMultiModePath, la, qGraph, qZones, exportParams,
                    "tools/network-bench/out/la_rail.csv", zonePumas, truth,
                    "tools/network-bench/out/la_puma_veh.csv", arterialsCsv, targetZones, grid);
            return;
        }

        var loadSw = Stopwatch.StartNew();
        var loaded = ProjectStore.Load(dataDir);
        var city = loaded.Session.City;
        loadSw.Stop();

        if (farmStudy != null)
        {
            var study = new FarmStudy(farmStudy, Path.Combine(dataDir, "terrain"));
            GrowthLoop.Run(city, GrowthPolicy.HistoricalLA, verbose: false, farmStudy: study);
            return;
        }

        var p = new NetworkParams();
        if (runQuadStudy)
        {
            RunQuadStudy(city, p);
            return;
        }
        if (runCalibrateFwy)
        {
            RunCalibrationStudy(city);
            return;
        }
        if (runGrowthStudy)
        {
            var hist = GrowthLoop.Run(city, GrowthPolicy.HistoricalLA, targetZones: 350);
            var transit = GrowthLoop.Run(city, GrowthPolicy.TransitFirst, targetZones: 350);
            var noPort = GrowthLoop.Run(city, GrowthPolicy.NoPortOrFreightRail, targetZones: 350);
            Console.WriteLine("\n=== 2020 Divergence Summary: Historical LA vs. Transit-First vs. No Port/LAX/FreightRail ===");
            var hEnd = hist.Timeline[^1];
            var tEnd = transit.Timeline[^1];
            var nEnd = noPort.Timeline[^1];
            Console.WriteLine($"  {"Metric",-28} {"Historical LA",15} {"Transit-First",15} {"No Port/Rail",15}");
            Console.WriteLine($"  {"2020 Population",-28} {hEnd.Residents / 1e6,14:F2}M {tEnd.Residents / 1e6,14:F2}M {nEnd.Residents / 1e6,14:F2}M");
            Console.WriteLine($"  {"2020 Homes / Jobs",-28} {hEnd.Homes / 1e6,6:F2}M/{hEnd.TotalJobs / 1e6,6:F2}M {tEnd.Homes / 1e6,6:F2}M/{tEnd.TotalJobs / 1e6,6:F2}M {nEnd.Homes / 1e6,6:F2}M/{nEnd.TotalJobs / 1e6,6:F2}M");
            Console.WriteLine($"  {"Avg Rooms/Home & People/Home",-28} {hEnd.AvgRoomsPerHome,5:F2}rm/{hEnd.AvgPeoplePerHome,4:F2}p {tEnd.AvgRoomsPerHome,5:F2}rm/{tEnd.AvgPeoplePerHome,4:F2}p {nEnd.AvgRoomsPerHome,5:F2}rm/{nEnd.AvgPeoplePerHome,4:F2}p");
            Console.WriteLine($"  {"Metro / Core Rent ($/rm)",-28} {"$" + hEnd.MeanRentRm.ToString("F0") + "/$" + hEnd.CoreRentRm.ToString("F0"),15} {"$" + tEnd.MeanRentRm.ToString("F0") + "/$" + tEnd.CoreRentRm.ToString("F0"),15} {"$" + nEnd.MeanRentRm.ToString("F0") + "/$" + nEnd.CoreRentRm.ToString("F0"),15}");
            Console.WriteLine($"  {"Mean Commute (min / km)",-28} {hEnd.MeanCommuteMin,5:F1}m/{hEnd.MeanCommuteKm,4:F1}k {tEnd.MeanCommuteMin,5:F1}m/{tEnd.MeanCommuteKm,4:F1}k {nEnd.MeanCommuteMin,5:F1}m/{nEnd.MeanCommuteKm,4:F1}k");
            Console.WriteLine($"  {"Car Ownership (mean / min)",-28} {hEnd.CarOwnPct,5:F1}%/{hEnd.CarOwnMinPct,4:F1}% {tEnd.CarOwnPct,5:F1}%/{tEnd.CarOwnMinPct,4:F1}% {nEnd.CarOwnPct,5:F1}%/{nEnd.CarOwnMinPct,4:F1}%");
            Console.WriteLine($"  {"Freeway VMT / Speed",-28} {hEnd.HwVmtM,5:F1}M({hEnd.HwSpeedKmh,3:F0}k) {tEnd.HwVmtM,5:F1}M({tEnd.HwSpeedKmh,3:F0}k) {nEnd.HwVmtM,5:F1}M({nEnd.HwSpeedKmh,3:F0}k)");
            Console.WriteLine($"  {"Agglom+Trade Wage Index",-28} {hEnd.AgglomWage,14:F3}x {tEnd.AgglomWage,14:F3}x {nEnd.AgglomWage,14:F3}x");
            Console.WriteLine($"  {"2019 Spatial Fit (H/J/O/I)",-28} {hist.HomesCorr2019:F2}/{hist.JobsCorr2019:F2}/{hist.OfficeCorr2019:F2}/{hist.IndCorr2019:F2} {transit.HomesCorr2019:F2}/{transit.JobsCorr2019:F2}/{transit.OfficeCorr2019:F2}/{transit.IndCorr2019:F2} {noPort.HomesCorr2019:F2}/{noPort.JobsCorr2019:F2}/{noPort.OfficeCorr2019:F2}/{noPort.IndCorr2019:F2}");
            return;
        }
        if (runMultiModeStudy)
        {
            RunMultiModeStudy(city);
            return;
        }
        if (runFreightStudy)
        {
            RunFreightStudy(city);
            return;
        }
        if (runArterialStudy)
        {
            RunArterialStudy(city, arterialsCsv ?? "tools/network-bench/out/la_arterials.csv");
            return;
        }
        if (useQuadGraph && exportZonesPath != null)
        {
            var (qGraph, qZones, _) = QuadGraphBuilder.Build(city, p, targetZones, arterialsCsv);
            ZoneBuilder.ExportBlockZones(exportZonesPath, qGraph, qZones);
            Console.WriteLine($"Exported {qZones.Sum(z => z.BlockCount):N0} blocks across {qZones.Length} quadtree zones to {Path.GetFullPath(exportZonesPath)}");
            return;
        }
        var buildSw = Stopwatch.StartNew();
        var graph = UnifiedGraph.Build(city, p);
        buildSw.Stop();

        // Seed connectivity check from the block with the most jobs (Downtown LA).
        int dtlaBlock = Enumerable.Range(0, graph.Blocks.Length).MaxBy(i => graph.Blocks[i].Jobs);
        var mainland = graph.MainlandBlockMask(graph.Blocks[dtlaBlock].NodeId);
        int connectedCount = mainland.Count(x => x);

        var zoneSw = Stopwatch.StartNew();
        var zones = ZoneBuilder.BuildAdaptive(graph, mainland, targetZones);
        zoneSw.Stop();

        if (exportZonesPath != null)
        {
            ZoneBuilder.ExportBlockZones(exportZonesPath, graph, zones);
            Console.WriteLine($"Exported {zones.Sum(z => z.BlockCount):N0} blocks across {zones.Length} zones to {Path.GetFullPath(exportZonesPath)}");
            return;
        }

        // Attach origin/destination-only multi-block zone connectors to eliminate centroid starbursts.
        graph = graph.WithZoneConnectors(zones, p);

        if (lodesOdPath != null)
        {
            RunLodesValidation(graph, zones, p, lodesOdPath, fwIters);
            return;
        }

        if (exportExplorerPath != null)
        {
            ExplorerExport.Export(
                exportExplorerPath, city, graph, zones, p,
                "tools/network-bench/out/lodes_od.bin",
                "tools/network-bench/out/zone_pumas.csv",
                "tools/network-bench/out/la_puma_truth.csv",
                fwIters: Math.Min(fwIters, 20));
            return;
        }

        if (runHousing)
        {
            RunHousingExperiment(city, graph, zones, p, fwIters);
            return;
        }

        int hwEdges = graph.Layer.Count(l => l == EdgeLayer.Highway);
        int rampEdges = graph.Layer.Count(l => l == EdgeLayer.Ramp);
        int connEdges = graph.Layer.Count(l => l == EdgeLayer.Connector);
        int surfEdges = graph.Layer.Count(l => l == EdgeLayer.PorousSurface);
        int gapEdges = graph.Layer.Count(l => l == EdgeLayer.GapRoad);

        Console.WriteLine("=== Megablock LA 2019 Unified Network Benchmark ===");
        Console.WriteLine($"Loaded {city.Placements.Count:N0} blocks ({connectedCount:N0} mainland, {city.Placements.Count - connectedCount} island/isolated) in {loadSw.ElapsedMilliseconds} ms");
        Console.WriteLine($"Unified graph: {graph.NodeCount:N0} nodes, {graph.EdgeCount:N0} directed edges (build: {buildSw.ElapsedMilliseconds} ms)");
        Console.WriteLine($"  PorousSurface={surfEdges:N0}, GapRoad={gapEdges:N0}, Highway={hwEdges:N0}, Ramp={rampEdges:N0}, Connector={connEdges:N0}");
        Console.WriteLine($"Adaptive zones: {zones.Length} (cluster: {zoneSw.ElapsedMilliseconds} ms), threads={Environment.ProcessorCount}");
        Console.WriteLine($"  Total mainland residents={zones.Sum(z => z.Residents):N0}, jobs={zones.Sum(z => z.Jobs):N0}");
        Console.WriteLine($"  Peak scaling: {commutePeakShare:F3} commute veh/worker * {nonCommuteMult:F2}x all-purpose = {commutePeakShare * nonCommuteMult:F3} veh/hr per worker ({zones.Sum(z => z.Workers) * commutePeakShare * nonCommuteMult:N0} AM peak veh/hr)");
        Console.WriteLine($"  Surface prior: {p.SurfaceSpeedKmh:F0} km/h free-flow, {p.SurfaceCapacityPerFace:N0} veh/hr per block face; tau={tauMin:F1} min");
        Console.WriteLine();

        // 1. Free-flow baseline
        var ffEdgeTime = new double[graph.EdgeCount];
        TrafficAssignment.ComputeEdgeTimes(graph, new double[graph.EdgeCount], ffEdgeTime, p);
        var ffOdTime = new double[zones.Length * zones.Length];
        var ffOdDist = new double[zones.Length * zones.Length];
        double ffAonMs = TrafficAssignment.AllOrNothing(graph, zones, ffEdgeTime, null, null, ffOdTime, ffOdDist);

        var ffCommuteOd = ZoneBuilder.SolveGravityOd(zones, ffOdTime, tauMin, p.SurfaceSpeedKmh);
        double peakScale = commutePeakShare * nonCommuteMult;
        var ffPeakOd = ScaleOd(ffCommuteOd, peakScale);

        var ffFlow = new double[graph.EdgeCount];
        TrafficAssignment.AllOrNothing(graph, zones, ffEdgeTime, ffPeakOd, ffFlow, ffOdTime, ffOdDist);
        var ffSummary = Summarize("1. Free-Flow (no congestion)", graph, zones, ffCommuteOd, ffPeakOd, ffFlow, ffEdgeTime, ffOdTime, ffOdDist, p);
        Console.WriteLine($"Single parallel AON pass ({zones.Length} Dijkstras on {graph.NodeCount:N0} nodes): {ffAonMs:F1} ms");
        PrintSummary(ffSummary);

        // 2. Fixed-OD Congested User Equilibrium (Frank-Wolfe)
        var fixedUe = TrafficAssignment.SolveFrankWolfe(graph, zones, ffPeakOd, p, maxIters: fwIters, targetRelGap: 0.005);
        var fixedSummary = Summarize($"2. Congested UE — Fixed OD ({fixedUe.Iterations} FW iters, RG={fixedUe.RelativeGap:P2}, {fixedUe.TotalMs:F0} ms, avg AON {fixedUe.AvgAonMs:F1} ms)",
            graph, zones, ffCommuteOd, ffPeakOd, fixedUe.EdgeFlow, fixedUe.EdgeTimeSec, fixedUe.OdTimeSec, fixedUe.OdDistMeters, p);
        PrintSummary(fixedSummary);

        // 3. Coupled OD + Congested UE (workers re-allocate jobs using congested travel times)
        var coupledSw = Stopwatch.StartNew();
        var curCommuteOd = (double[])ffCommuteOd.Clone();
        var curOdTime = (double[])fixedUe.OdTimeSec.Clone();
        AssignmentResult coupledUe = fixedUe;
        for (int outer = 0; outer < 4; outer++)
        {
            var nextOd = ZoneBuilder.SolveGravityOd(zones, curOdTime, tauMin, p.SurfaceSpeedKmh);
            double damp = 0.6;
            for (int k = 0; k < curCommuteOd.Length; k++)
                curCommuteOd[k] = (1.0 - damp) * curCommuteOd[k] + damp * nextOd[k];
            var curPeakOd = ScaleOd(curCommuteOd, peakScale);
            coupledUe = TrafficAssignment.SolveFrankWolfe(graph, zones, curPeakOd, p, maxIters: fwIters, targetRelGap: 0.005);
            curOdTime = coupledUe.OdTimeSec;
        }
        coupledSw.Stop();
        var coupledPeakOd = ScaleOd(curCommuteOd, peakScale);
        var coupledSummary = Summarize($"3. Congested UE — Coupled OD (4 outer passes, {coupledSw.ElapsedMilliseconds} ms, final RG={coupledUe.RelativeGap:P2})",
            graph, zones, curCommuteOd, coupledPeakOd, coupledUe.EdgeFlow, coupledUe.EdgeTimeSec, coupledUe.OdTimeSec, coupledUe.OdDistMeters, p);
        PrintSummary(coupledSummary);
        PrintCorridors("Named LA Freeway Corridors (Coupled Congested UE)", graph, coupledUe.EdgeFlow, coupledUe.EdgeTimeSec);

        // 4. Intervention Sanity Test: Close I-405 Sepulveda Pass
        Console.WriteLine();
        Console.WriteLine("=== 4. Intervention Test: Close I-405 through Sepulveda Pass ===");
        var sepEdges = FindCorridorHighwayEdges(graph, Probes[0]);
        foreach (int e in sepEdges) graph.Closed[e] = true;
        var closedUe = TrafficAssignment.SolveFrankWolfe(graph, zones, coupledPeakOd, p, maxIters: fwIters, targetRelGap: 0.005);
        foreach (int e in sepEdges) graph.Closed[e] = false;

        Console.WriteLine($"Closed {sepEdges.Count} directed highway links on I-405 Sepulveda Pass (re-solved in {closedUe.TotalMs:F0} ms, RG={closedUe.RelativeGap:P2}):");
        CompareCorridorChange(graph, coupledUe.EdgeFlow, coupledUe.EdgeTimeSec, closedUe.EdgeFlow, closedUe.EdgeTimeSec);

        // Compare SFV <-> Westside travel time vs Inland Empire control pair
        int zSfv = NearestZone(zones, 192 * 128, 175 * 128);      // Sherman Oaks / Van Nuys
        int zWest = NearestZone(zones, 165 * 128, 224 * 128);     // Westwood / Santa Monica
        int zIeW = NearestZone(zones, 300 * 128, 370 * 128);      // Ontario / Rancho Cucamonga
        int zIeE = NearestZone(zones, 355 * 128, 424 * 128);      // Redlands / San Bernardino
        double sfvBefore = coupledUe.OdTimeSec[zSfv * zones.Length + zWest] / 60.0;
        double sfvAfter = closedUe.OdTimeSec[zSfv * zones.Length + zWest] / 60.0;
        double ieBefore = coupledUe.OdTimeSec[zIeW * zones.Length + zIeE] / 60.0;
        double ieAfter = closedUe.OdTimeSec[zIeW * zones.Length + zIeE] / 60.0;
        Console.WriteLine($"  SFV -> Westside travel time:        {sfvBefore:F1} min -> {sfvAfter:F1} min ({sfvAfter - sfvBefore:+0.0;-0.0} min)");
        Console.WriteLine($"  Inland Empire control travel time:  {ieBefore:F1} min -> {ieAfter:F1} min ({ieAfter - ieBefore:+0.0;-0.0} min)");

        // Measure surface flow diverted near Sepulveda Pass box
        double surfBefore = LocalSurfaceFlowInBox(graph, coupledUe.EdgeFlow, 160, 185, 200, 230);
        double surfAfter = LocalSurfaceFlowInBox(graph, closedUe.EdgeFlow, 160, 185, 200, 230);
        Console.WriteLine($"  Sepulveda Pass local surface veh-km/hr: {surfBefore:N0} -> {surfAfter:N0} ({(surfAfter - surfBefore) / Math.Max(1, surfBefore):+0.0%;-0.0%})");

        // 5. Porosity Sensitivity Sweep
        Console.WriteLine();
        Console.WriteLine("=== 5. Surface Porosity Sensitivity (Coupled OD, same highways) ===");
        Console.WriteLine($"{"SurfCap",8} {"SurfSpd",8} {"MeanMin",8} {"DistKm",8} {"AvgKmh",8} {"FwyVMT%",8} {"FwyKmh",8} {"SrfKmh",8} {"Hw>1.0",8} {"I405Max",9}");
        foreach (var (cap, spd) in new[] { (1800.0, 35.0), (3600.0, 35.0), (5400.0, 35.0), (7200.0, 35.0), (3600.0, 45.0) })
        {
            var sp = p with { SurfaceCapacityPerFace = cap, SurfaceSpeedKmh = spd };
            var sg = UnifiedGraph.Build(city, sp).WithZoneConnectors(zones, sp);
            var sFfTime = new double[sg.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(sg, new double[sg.EdgeCount], sFfTime, sp);
            var sOdTime = new double[zones.Length * zones.Length];
            var sOdDist = new double[zones.Length * zones.Length];
            TrafficAssignment.AllOrNothing(sg, zones, sFfTime, null, null, sOdTime, sOdDist);
            var sCommute = ZoneBuilder.SolveGravityOd(zones, sOdTime, tauMin, spd);
            AssignmentResult sUe = null!;
            for (int outer = 0; outer < 3; outer++)
            {
                sUe = TrafficAssignment.SolveFrankWolfe(sg, zones, ScaleOd(sCommute, peakScale), sp, maxIters: 20, targetRelGap: 0.008);
                var next = ZoneBuilder.SolveGravityOd(zones, sUe.OdTimeSec, tauMin, spd);
                for (int k = 0; k < sCommute.Length; k++) sCommute[k] = 0.4 * sCommute[k] + 0.6 * next[k];
            }
            var sPeak = ScaleOd(sCommute, peakScale);
            var sum = Summarize("", sg, zones, sCommute, sPeak, sUe.EdgeFlow, sUe.EdgeTimeSec, sUe.OdTimeSec, sUe.OdDistMeters, sp);
            var i405 = MeasureCorridor(sg, Probes[0], sUe.EdgeFlow, sUe.EdgeTimeSec);
            Console.WriteLine($"{cap,8:F0} {spd,8:F0} {sum.MeanMin,8:F2} {sum.MeanDistKm,8:F2} {sum.AvgSpeedKmh,8:F1} {sum.FreewayVmtShare * 100,7:F1}% {sum.HwAvgSpeedKmh,8:F1} {sum.SurfAvgSpeedKmh,8:F1} {sum.HwOverCapShare * 100,7:F1}% {i405.PeakDirFlow,9:N0}");
        }
    }

    private static double[] ScaleOd(double[] od, double factor)
    {
        var scaled = new double[od.Length];
        for (int i = 0; i < od.Length; i++) scaled[i] = od[i] * factor;
        return scaled;
    }

    private sealed record RunSummary(
        string Title,
        double MeanMin,
        double MedianMin,
        double Under15Share,
        double Over45Share,
        double Over60Share,
        double IntraZoneShare,
        double MeanDistKm,
        double AvgSpeedKmh,
        double FreewayVmtShare,
        double HwAvgSpeedKmh,
        double RampAvgSpeedKmh,
        double SurfAvgSpeedKmh,
        double HwOver80Share,
        double HwOverCapShare,
        double HwMaxVc,
        double SurfOverCapShare);

    private static RunSummary Summarize(
        string title,
        UnifiedGraph g,
        Zone[] zones,
        double[] commuteOd,
        double[] peakOd,
        double[] edgeFlow,
        double[] edgeTimeSec,
        double[] odTimeSec,
        double[] odDistMeters,
        NetworkParams p)
    {
        int z = zones.Length;
        double totalCommuters = 0, timeSum = 0, distSum = 0;
        double under15 = 0, over45 = 0, over60 = 0, intra = 0;
        var pairs = new List<(double Min, double Weight)>(z * z);

        double intraVmt = 0;
        for (int o = 0; o < z; o++)
        {
            double intraSec = zones[o].IntraDistanceMeters * 3.6 / p.SurfaceSpeedKmh;
            int row = o * z;
            for (int d = 0; d < z; d++)
            {
                double c = commuteOd[row + d];
                if (c <= 0) continue;
                double tMin = (o == d ? intraSec : odTimeSec[row + d]) / 60.0;
                double distKm = (o == d ? zones[o].IntraDistanceMeters : odDistMeters[row + d]) / 1000.0;
                if (!double.IsFinite(tMin)) continue;
                totalCommuters += c;
                timeSum += c * tMin;
                distSum += c * distKm;
                if (tMin < 15) under15 += c;
                if (tMin > 45) over45 += c;
                if (tMin > 60) over60 += c;
                if (o == d)
                {
                    intra += c;
                    intraVmt += peakOd[row + d] * distKm;
                }
                pairs.Add((tMin, c));
            }
        }

        pairs.Sort((a, b) => a.Min.CompareTo(b.Min));
        double acc = 0, median = 0;
        foreach (var item in pairs)
        {
            acc += item.Weight;
            if (acc >= totalCommuters * 0.5) { median = item.Min; break; }
        }

        double hwVmt = 0, hwVht = 0, rampVmt = 0, rampVht = 0, surfVmt = intraVmt, surfVht = intraVmt / p.SurfaceSpeedKmh;
        double hwLenTotal = 0, hwLenOver80 = 0, hwLenOver100 = 0, hwMaxVc = 0;
        double surfLenTotal = 0, surfLenOver100 = 0;

        for (int e = 0; e < g.EdgeCount; e++)
        {
            double f = edgeFlow[e];
            double km = g.LengthMeters[e] / 1000.0;
            double vmt = f * km;
            double vht = f * (edgeTimeSec[e] / 3600.0);
            double vc = g.CapacityPerHour[e] > 0 ? f / g.CapacityPerHour[e] : 0;

            switch (g.Layer[e])
            {
                case EdgeLayer.Highway:
                    hwVmt += vmt; hwVht += vht;
                    hwLenTotal += km;
                    if (vc > 0.8) hwLenOver80 += km;
                    if (vc > 1.0) hwLenOver100 += km;
                    if (vc > hwMaxVc) hwMaxVc = vc;
                    break;
                case EdgeLayer.Ramp:
                case EdgeLayer.Connector:
                    rampVmt += vmt; rampVht += vht;
                    break;
                case EdgeLayer.ZoneConnector:
                    break;
                default:
                    surfVmt += vmt; surfVht += vht;
                    if (g.Layer[e] == EdgeLayer.PorousSurface)
                    {
                        surfLenTotal += km;
                        if (vc > 1.0) surfLenOver100 += km;
                    }
                    break;
            }
        }

        double totalVmt = hwVmt + rampVmt + surfVmt;
        double meanMin = totalCommuters > 0 ? timeSum / totalCommuters : 0;
        double meanDistKm = totalCommuters > 0 ? distSum / totalCommuters : 0;
        return new RunSummary(
            title,
            meanMin,
            median,
            under15 / totalCommuters,
            over45 / totalCommuters,
            over60 / totalCommuters,
            intra / totalCommuters,
            meanDistKm,
            meanMin > 0 ? meanDistKm / (meanMin / 60.0) : 0,
            totalVmt > 0 ? (hwVmt + rampVmt) / totalVmt : 0,
            hwVht > 0 ? hwVmt / hwVht : p.HighwaySpeedKmh,
            rampVht > 0 ? rampVmt / rampVht : EditorDefaults.Roads.RampSpeedKmh,
            surfVht > 0 ? surfVmt / surfVht : p.SurfaceSpeedKmh,
            hwLenTotal > 0 ? hwLenOver80 / hwLenTotal : 0,
            hwLenTotal > 0 ? hwLenOver100 / hwLenTotal : 0,
            hwMaxVc,
            surfLenTotal > 0 ? surfLenOver100 / surfLenTotal : 0);
    }

    private static void PrintSummary(RunSummary s)
    {
        Console.WriteLine($"--- {s.Title} ---");
        Console.WriteLine($"  Commute time: mean={s.MeanMin:F2} min, median={s.MedianMin:F2} min | <15m={s.Under15Share:P1}, >45m={s.Over45Share:P1}, >60m={s.Over60Share:P1} (intra-zone={s.IntraZoneShare:P1})");
        Console.WriteLine($"    [Real LA 2019 ACS ref: mean ~31.5 min, <15m ~17%, >45m ~26%, >60m ~13%]");
        Console.WriteLine($"  Distance & speed: mean={s.MeanDistKm:F2} km, door-to-door={s.AvgSpeedKmh:F1} km/h | Freeway+Ramp VMT={s.FreewayVmtShare:P1}");
        Console.WriteLine($"    [Real LA ref: ~18-22 km, ~32-40 km/h, Freeway VMT ~45-55%]");
        Console.WriteLine($"  Loaded speeds: Highway={s.HwAvgSpeedKmh:F1} km/h, Ramp/Conn={s.RampAvgSpeedKmh:F1} km/h, Surface={s.SurfAvgSpeedKmh:F1} km/h");
        Console.WriteLine($"  Congestion (by km): Highway v/c>0.8={s.HwOver80Share:P1}, v/c>1.0={s.HwOverCapShare:P1} (max v/c={s.HwMaxVc:F2}) | Surface v/c>1.0={s.SurfOverCapShare:P1}");
        Console.WriteLine();
    }

    private readonly record struct CorridorReading(int LinkCount, double PeakDirFlow, double OppDirFlow, double Lanes, double PeakVc, double PeakSpeedKmh);

    internal static List<int> FindSepulvedaEdges(UnifiedGraph g) => FindCorridorHighwayEdges(g, Probes[0]);

    internal static object[] MeasureAllCorridors(UnifiedGraph g, double[] baseFlow, double[] baseTime, double[] closedFlow, double[] closedTime)
    {
        return Probes.Select(probe =>
        {
            var b = MeasureCorridor(g, probe, baseFlow, baseTime);
            var a = MeasureCorridor(g, probe, closedFlow, closedTime);
            return (object)new
            {
                name = probe.Name,
                realRef = probe.RealRef,
                lanes = Math.Round(b.Lanes, 1),
                basePeak = Math.Round(b.PeakDirFlow),
                baseOpp = Math.Round(b.OppDirFlow),
                baseVc = Math.Round(b.PeakVc, 2),
                baseSpd = Math.Round(b.PeakSpeedKmh, 1),
                closedPeak = Math.Round(a.PeakDirFlow),
                closedSpd = Math.Round(a.PeakSpeedKmh, 1),
            };
        }).ToArray();
    }

    private static List<int> FindCorridorHighwayEdges(UnifiedGraph g, CorridorProbe probe)
    {
        double ax = probe.HalfX0 * 128.0, ay = probe.HalfY0 * 128.0;
        double bx = probe.HalfX1 * 128.0, by = probe.HalfY1 * 128.0;
        double abx = bx - ax, aby = by - ay;
        double ab2 = abx * abx + aby * aby;
        double abLen = Math.Sqrt(ab2);
        var result = new List<int>();

        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.Highway) continue;
            int u = g.From[e], v = g.To[e];
            double mx = 0.5 * (g.NodeX[u] + g.NodeX[v]);
            double my = 0.5 * (g.NodeY[u] + g.NodeY[v]);
            double t = ((mx - ax) * abx + (my - ay) * aby) / ab2;
            if (t < 0.05 || t > 0.95) continue;
            double px = ax + t * abx, py = ay + t * aby;
            double perpDist = Math.Sqrt((mx - px) * (mx - px) + (my - py) * (my - py));
            if (perpDist > 400.0) continue; // within ~1.2 km of corridor axis

            // Must be roughly aligned with corridor direction (avoid crossing highways).
            double ex = g.NodeX[v] - g.NodeX[u], ey = g.NodeY[v] - g.NodeY[u];
            double eLen = Math.Sqrt(ex * ex + ey * ey);
            if (eLen < 1e-3) continue;
            double cos = Math.Abs((ex * abx + ey * aby) / (eLen * abLen));
            if (cos > 0.7) result.Add(e);
        }
        return result;
    }

    private static CorridorReading MeasureCorridor(UnifiedGraph g, CorridorProbe probe, double[] flow, double[] edgeTimeSec)
    {
        var edges = FindCorridorHighwayEdges(g, probe);
        if (edges.Count == 0) return new(0, 0, 0, 0, 0, 0);

        double ax = probe.HalfX0 * 128.0, ay = probe.HalfY0 * 128.0;
        double abx = probe.HalfX1 * 128.0 - ax, aby = probe.HalfY1 * 128.0 - ay;

        double fwdFlowLen = 0, fwdLen = 0, fwdCapLen = 0, fwdTime = 0, fwdVmt = 0;
        double revFlowLen = 0, revLen = 0, revCapLen = 0, revTime = 0, revVmt = 0;

        foreach (int e in edges)
        {
            int u = g.From[e], v = g.To[e];
            double dot = (g.NodeX[v] - g.NodeX[u]) * abx + (g.NodeY[v] - g.NodeY[u]) * aby;
            double len = g.LengthMeters[e];
            if (dot >= 0)
            {
                fwdFlowLen += flow[e] * len; fwdLen += len; fwdCapLen += g.CapacityPerHour[e] * len;
                fwdVmt += flow[e] * len / 1000.0; fwdTime += flow[e] * edgeTimeSec[e] / 3600.0;
            }
            else
            {
                revFlowLen += flow[e] * len; revLen += len; revCapLen += g.CapacityPerHour[e] * len;
                revVmt += flow[e] * len / 1000.0; revTime += flow[e] * edgeTimeSec[e] / 3600.0;
            }
        }

        double fwdFlow = fwdLen > 0 ? fwdFlowLen / fwdLen : 0;
        double revFlow = revLen > 0 ? revFlowLen / revLen : 0;
        double fwdCap = fwdLen > 0 ? fwdCapLen / fwdLen : 1;
        double revCap = revLen > 0 ? revCapLen / revLen : 1;
        bool fwdPeak = fwdFlow >= revFlow;
        double peakFlow = fwdPeak ? fwdFlow : revFlow;
        double oppFlow = fwdPeak ? revFlow : fwdFlow;
        double peakCap = fwdPeak ? fwdCap : revCap;
        double peakSpd = fwdPeak ? (fwdTime > 0 ? fwdVmt / fwdTime : 110) : (revTime > 0 ? revVmt / revTime : 110);

        return new(edges.Count, peakFlow, oppFlow, peakCap / 2100.0, peakFlow / Math.Max(1, peakCap), peakSpd);
    }

    private static void RunLodesValidation(UnifiedGraph graph, Zone[] zones, NetworkParams p, string lodesPath, int fwIters)
    {
        int z = zones.Length;
        byte[] raw = File.ReadAllBytes(lodesPath);
        if (raw.Length != z * z * sizeof(double))
            throw new InvalidDataException($"Expected {z * z * sizeof(double)} bytes for {z}x{z} LODES OD, got {raw.Length}.");
        var realOd = new double[z * z];
        Buffer.BlockCopy(raw, 0, realOd, 0, raw.Length);
        double realWorkers = realOd.Sum();

        // Replace zone worker/job marginals with exact LODES marginals for apples-to-apples Test B comparison.
        var lodesZones = new Zone[z];
        for (int o = 0; o < z; o++)
        {
            double w = 0, j = 0;
            for (int k = 0; k < z; k++)
            {
                w += realOd[o * z + k];
                j += realOd[k * z + o];
            }
            lodesZones[o] = zones[o] with { Workers = w, Jobs = j };
        }

        // Real ACS 2019 Greater LA car commute factor:
        // 91.2% car share / 1.07 avg occupancy * 0.90 workday attendance * 23.1% peak-hour departure = 0.177
        // Plus ACS counts all workers (~7.67M car commuters in 5 counties vs ~6.5M in-map LODES primary jobs),
        // so scale LODES primary jobs by ~0.215 (~1.4-1.5M AM peak car commute veh/hr) + short-range local non-commute trips.
        const double AcsPeakCommuteFactor = 0.215;
        var ffEdgeTime = new double[graph.EdgeCount];
        TrafficAssignment.ComputeEdgeTimes(graph, new double[graph.EdgeCount], ffEdgeTime, p);
        var ffOdTime = new double[z * z];
        var ffOdDist = new double[z * z];
        TrafficAssignment.AllOrNothing(graph, lodesZones, ffEdgeTime, null, null, ffOdTime, ffOdDist);

        var localNonCommute = Validation.BuildLocalNonCommuteOd(lodesZones, ffOdTime, p.SurfaceSpeedKmh, tripsPerResident: 0.035, tauMin: 6.0);
        double localTotal = localNonCommute.Sum();

        Console.WriteLine("=== LA 2019 Ground-Truth Validation: Test A (Real LODES OD) & Test B (Gravity vs LODES) ===");
        Console.WriteLine($"LODES 2019 in-LA OD: {realWorkers:N0} primary workers across {z} zones (intra-zone={Enumerable.Range(0, z).Sum(i => realOd[i * z + i]) / realWorkers:P1})");
        Console.WriteLine($"Network: HighwayCap={p.HighwayLaneCapacity:F0} veh/hr/lane, Surface={p.SurfaceSpeedKmh:F0} km/h @ {p.SurfaceCapacityPerFace:N0} veh/hr/face");
        Console.WriteLine($"AM Peak load: {realWorkers * AcsPeakCommuteFactor:N0} commute veh/hr ({AcsPeakCommuteFactor:F3}/job) + {localTotal:N0} short local non-commute veh/hr (tau=6m) = {realWorkers * AcsPeakCommuteFactor + localTotal:N0} total veh/hr");
        Console.WriteLine($"Real ACS 2019 5-county car commute truth: mean=31.70 min, median=25 min | <15m=17.1%, >45m=16.9%, >60m=6.5%");
        Console.WriteLine();

        // TEST A1: Real LODES OD (commute vehicles only)
        var realPeakOnly = ScaleOd(realOd, AcsPeakCommuteFactor);
        var ueRealOnly = TrafficAssignment.SolveFrankWolfe(graph, lodesZones, realPeakOnly, p, maxIters: fwIters, targetRelGap: 0.005);
        PrintSummary(Summarize($"TEST A1: Real LODES OD — Commute Vehicles Only ({realPeakOnly.Sum():N0} veh/hr, RG={ueRealOnly.RelativeGap:P2}, {ueRealOnly.TotalMs:F0} ms)",
            graph, lodesZones, realOd, realPeakOnly, ueRealOnly.EdgeFlow, ueRealOnly.EdgeTimeSec, ueRealOnly.OdTimeSec, ueRealOnly.OdDistMeters, p));

        // TEST A2: Real LODES OD + Short-Range Local Non-Commute Vehicles
        var realPeakPlusLocal = new double[z * z];
        for (int k = 0; k < z * z; k++) realPeakPlusLocal[k] = realPeakOnly[k] + localNonCommute[k];
        var ueRealPlusLocal = TrafficAssignment.SolveFrankWolfe(graph, lodesZones, realPeakPlusLocal, p, maxIters: fwIters, targetRelGap: 0.005);
        PrintSummary(Summarize($"TEST A2: Real LODES OD + Short Local Non-Commute ({realPeakPlusLocal.Sum():N0} veh/hr, RG={ueRealPlusLocal.RelativeGap:P2}, {ueRealPlusLocal.TotalMs:F0} ms)",
            graph, lodesZones, realOd, realPeakPlusLocal, ueRealPlusLocal.EdgeFlow, ueRealPlusLocal.EdgeTimeSec, ueRealPlusLocal.OdTimeSec, ueRealPlusLocal.OdDistMeters, p));
        PrintCorridors("Test A2 Corridors (Real LODES OD + Local Non-Commute)", graph, ueRealPlusLocal.EdgeFlow, ueRealPlusLocal.EdgeTimeSec);
        Console.WriteLine();

        // TEST B: Compare Gravity OD (using Test A2's congested travel times, AND coupled self-consistent gravity) against Real LODES OD
        foreach (double tau in new[] { 15.0, 20.0, 25.0 })
        {
            var gravOnRealTimes = ZoneBuilder.SolveGravityOd(lodesZones, ueRealPlusLocal.OdTimeSec, tau, p.SurfaceSpeedKmh);
            Validation.CompareOdMatrices($"Gravity exp(-t/{tau:F0}m) on Test A2 Congested Times", lodesZones, realOd, gravOnRealTimes, ueRealPlusLocal.OdDistMeters, ueRealPlusLocal.OdTimeSec, p.SurfaceSpeedKmh);
        }

        // Also run full self-consistent Coupled Gravity (tau=15m and tau=20m) with identical ACS peak scaling + local non-commute
        foreach (double tau in new[] { 15.0, 20.0 })
        {
            var curOd = ZoneBuilder.SolveGravityOd(lodesZones, ffOdTime, tau, p.SurfaceSpeedKmh);
            AssignmentResult ue = null!;
            for (int outer = 0; outer < 4; outer++)
            {
                var peak = new double[z * z];
                for (int k = 0; k < z * z; k++) peak[k] = curOd[k] * AcsPeakCommuteFactor + localNonCommute[k];
                ue = TrafficAssignment.SolveFrankWolfe(graph, lodesZones, peak, p, maxIters: fwIters, targetRelGap: 0.005);
                var next = ZoneBuilder.SolveGravityOd(lodesZones, ue.OdTimeSec, tau, p.SurfaceSpeedKmh);
                for (int k = 0; k < z * z; k++) curOd[k] = 0.4 * curOd[k] + 0.6 * next[k];
            }
            var finalPeak = new double[z * z];
            for (int k = 0; k < z * z; k++) finalPeak[k] = curOd[k] * AcsPeakCommuteFactor + localNonCommute[k];
            PrintSummary(Summarize($"TEST B Coupled Gravity (tau={tau:F0}m, {finalPeak.Sum():N0} veh/hr, RG={ue.RelativeGap:P2})",
                graph, lodesZones, curOd, finalPeak, ue.EdgeFlow, ue.EdgeTimeSec, ue.OdTimeSec, ue.OdDistMeters, p));
            Validation.CompareOdMatrices($"Self-Consistent Coupled Gravity (tau={tau:F0}m)", lodesZones, realOd, curOd, ue.OdDistMeters, ue.OdTimeSec, p.SurfaceSpeedKmh);
            if (tau == 15.0)
                PrintCorridors("Test B Corridors (Coupled Gravity tau=15m)", graph, ue.EdgeFlow, ue.EdgeTimeSec);
        }
    }

    private static void RunHousingExperiment(CityDocument city, UnifiedGraph graph, Zone[] zones, NetworkParams p, int fwIters)
    {
        int z = zones.Length;
        Console.WriteLine("=== Paradigm #2: LA 2019 Spatial Rent-Wage Equilibrium & Developer Loop ===");

        // Compute zone home counts from member blocks
        var homes = new double[z];
        var jobs = new double[z];
        for (int i = 0; i < z; i++)
        {
            jobs[i] = zones[i].Jobs;
            foreach (int bi in zones[i].MemberBlocks)
                homes[i] += graph.Blocks[bi].Homes;
        }
        Console.WriteLine($"Mainland stock: {homes.Sum():N0} homes, {jobs.Sum():N0} primary jobs across {z} zones.");

        // 1. Obtain realistic LA 2019 congested travel-time matrix via 2 coupled UE passes
        var ffEdgeTime = new double[graph.EdgeCount];
        TrafficAssignment.ComputeEdgeTimes(graph, new double[graph.EdgeCount], ffEdgeTime, p);
        var odTime = new double[z * z];
        var odDist = new double[z * z];
        TrafficAssignment.AllOrNothing(graph, zones, ffEdgeTime, null, null, odTime, odDist);

        var localNonCommute = Validation.BuildLocalNonCommuteOd(zones, odTime, p.SurfaceSpeedKmh, tripsPerResident: 0.035, tauMin: 6.0);
        const double AcsPeakFactor = 0.215;

        var curOd = ZoneBuilder.SolveGravityOd(zones, odTime, 15.0, p.SurfaceSpeedKmh);
        AssignmentResult baseUe = null!;
        for (int outer = 0; outer < 2; outer++)
        {
            var peak = new double[z * z];
            for (int k = 0; k < z * z; k++) peak[k] = curOd[k] * AcsPeakFactor + localNonCommute[k];
            baseUe = TrafficAssignment.SolveFrankWolfe(graph, zones, peak, p, maxIters: Math.Min(fwIters, 20), targetRelGap: 0.008);
            odTime = baseUe.OdTimeSec;
            odDist = baseUe.OdDistMeters;
            var next = ZoneBuilder.SolveGravityOd(zones, odTime, 15.0, p.SurfaceSpeedKmh);
            for (int k = 0; k < z * z; k++) curOd[k] = 0.4 * curOd[k] + 0.6 * next[k];
        }
        Console.WriteLine($"Baseline congested network ready (RG={baseUe.RelativeGap:P2}).\n");

        var (z2p, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");

        // 2. Model 0: Pure job access + housing scarcity (uniform amenity = 1.0 everywhere)
        var uniformAmenity = new double[z];
        Array.Fill(uniformAmenity, 1.0);
        foreach (double eps in new[] { 4.5, 6.0, 7.5 })
        {
            var hp = new HousingParams(TasteDispersionEps: eps);
            var eq = HousingMarket.Solve(zones, homes, jobs, odTime, uniformAmenity, p.SurfaceSpeedKmh, hp);
            HousingMarket.ValidateAgainstPumas($"Model 0: Pure Access + Scarcity (A=1, eps={eps:F1}, beta_r={hp.HousingShareAlpha * eps:F2})",
                zones, homes, eq, z2p, pumaTruth);
        }

        // 3. Model 1: Add a single 1-parameter coastal proximity amenity (climate/coast)
        var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
        var coastalAmenity = new double[z];
        for (int i = 0; i < z; i++)
            coastalAmenity[i] = 1.0 + 0.16 * Math.Exp(-coastKm[i] / 12.0);
        var hpBase = new HousingParams(TasteDispersionEps: 6.0);
        var eqCoast = HousingMarket.Solve(zones, homes, jobs, odTime, coastalAmenity, p.SurfaceSpeedKmh, hpBase);
        HousingMarket.ValidateAgainstPumas("Model 1: Access + Scarcity + Coastal Proximity (+16% * exp(-coastKm/12), eps=6.0)",
            zones, homes, eqCoast, z2p, pumaTruth);

        // 4. Developer 3-Station Railway Test (from block-composition.md)
        Console.WriteLine("=== Developer Test 1: Three Stations, Identical Apartment Zoning (max 120 du/ha) ===");
        int zWest = NearestZone(zones, 168 * 128, 224 * 128);     // Westside (high rent)
        int zDtla = NearestZone(zones, 204 * 128, 256 * 128);     // Central LA (high rent)
        int zFringe = NearestZone(zones, 355 * 128, 424 * 128);   // Far Inland Empire (low rent)

        // Rescale rents to LA median $415/rm/mo
        var sortedRents = eqCoast.Rent.OrderBy(r => r).ToArray();
        double rentScale = 415.0 / sortedRents[sortedRents.Length / 2];
        double rHigh = eqCoast.Rent[zWest] * rentScale;
        double rMid = eqCoast.Rent[zDtla] * rentScale;
        double rLow = eqCoast.Rent[zFringe] * rentScale;

        var s1 = HousingMarket.EvaluateSite(rHigh, maxDuPerHa: 120, minDuPerHa: 0, existingAnnualNetIncomePerHa: 0, demolitionCostPerHa: 0);
        var s2 = HousingMarket.EvaluateSite(rMid, maxDuPerHa: 120, minDuPerHa: 0, existingAnnualNetIncomePerHa: 550_000, demolitionCostPerHa: 2_000_000);
        var s3 = HousingMarket.EvaluateSite(rLow, maxDuPerHa: 120, minDuPerHa: 0, existingAnnualNetIncomePerHa: 0, demolitionCostPerHa: 0);
        var s4 = HousingMarket.EvaluateSite(rHigh, maxDuPerHa: 15, minDuPerHa: 0, existingAnnualNetIncomePerHa: 0, demolitionCostPerHa: 0);
        var s5 = HousingMarket.EvaluateSite(rHigh, maxDuPerHa: 400, minDuPerHa: 0, existingAnnualNetIncomePerHa: 550_000, demolitionCostPerHa: 2_000_000);

        Console.WriteLine($"  Station 1 (Vacant near Westside, ${rHigh:F0}/rm):       {s1.Action,-9} -> {s1.ChosenTypology,-20} | {s1.Reason}");
        Console.WriteLine($"  Station 2 (Occupied workshops,   ${rMid:F0}/rm):       {s2.Action,-9} -> {s2.ChosenTypology,-20} | {s2.Reason}");
        Console.WriteLine($"  Station 3 (Vacant far fringe,    ${rLow:F0}/rm):       {s3.Action,-9} -> {s3.ChosenTypology,-20} | {s3.Reason}");
        Console.WriteLine($"  Control A (Westside capped 15du, ${rHigh:F0}/rm):       {s4.Action,-9} -> {s4.ChosenTypology,-20} | {s4.Reason} (preferred={s4.PreferredDuPerHa:F0} du/ha)");
        Console.WriteLine($"  Control B (Occupied upzoned 400, ${rHigh:F0}/rm):       {s5.Action,-9} -> {s5.ChosenTypology,-20} | {s5.Reason}");
        Console.WriteLine();

        // 5. LA Counterfactual: +500,000 Homes in Core (Westside/DTLA) vs +500,000 Homes on Fringe (Inland Empire)
        Console.WriteLine("=== Developer Test 2: LA Counterfactual (+500,000 Homes in Core vs Fringe, Re-solving Traffic + Rents) ===");
        var basins = Validation.AssignBasins(zones);
        void RunCounterfactual(string name, Func<int, bool> targetBasin)
        {
            var newHomes = (double[])homes.Clone();
            var targetIdx = Enumerable.Range(0, z).Where(i => targetBasin(basins[i]) && homes[i] > 0).ToArray();
            double baseSum = targetIdx.Sum(i => homes[i]);
            foreach (int i in targetIdx)
                newHomes[i] += 500_000.0 * (homes[i] / baseSum);

            // Solve coupled housing + traffic equilibrium (2 passes)
            var cfOdTime = (double[])odTime.Clone();
            var cfOdDist = (double[])odDist.Clone();
            MarketEquilibrium cfEq = null!;
            AssignmentResult cfUe = null!;
            for (int pass = 0; pass < 2; pass++)
            {
                cfEq = HousingMarket.Solve(zones, newHomes, jobs, cfOdTime, coastalAmenity, p.SurfaceSpeedKmh, hpBase);
                var peak = new double[z * z];
                for (int k = 0; k < z * z; k++) peak[k] = cfEq.CommuteOd[k] * AcsPeakFactor + localNonCommute[k];
                cfUe = TrafficAssignment.SolveFrankWolfe(graph, zones, peak, p, maxIters: 15, targetRelGap: 0.008);
                cfOdTime = cfUe.OdTimeSec;
                cfOdDist = cfUe.OdDistMeters;
            }
            cfEq = HousingMarket.Solve(zones, newHomes, jobs, cfOdTime, coastalAmenity, p.SurfaceSpeedKmh, hpBase);

            // Measure weighted mean rent, core rent, IE rent, crowding, commute time & distance
            double MeanRent(Func<int, bool> pred)
            {
                double num = 0, den = 0;
                for (int i = 0; i < z; i++) if (pred(i)) { num += cfEq.Rent[i] * cfEq.WorkersHoused[i]; den += cfEq.WorkersHoused[i]; }
                return den > 0 ? (num / den) * rentScale : 0;
            }
            double MeanWph(Func<int, bool> pred)
            {
                double wSum = 0, hSum = 0;
                for (int i = 0; i < z; i++) if (pred(i)) { wSum += cfEq.WorkersHoused[i]; hSum += newHomes[i] * cfEq.Occupancy[i]; }
                return hSum > 0 ? wSum / hSum : 0;
            }
            double tSum = 0, dSum = 0, wTot = 0;
            for (int o = 0; o < z; o++)
            {
                double intraSec = zones[o].IntraDistanceMeters * 3.6 / p.SurfaceSpeedKmh;
                for (int d = 0; d < z; d++)
                {
                    double c = cfEq.CommuteOd[o * z + d];
                    tSum += c * (o == d ? intraSec : cfOdTime[o * z + d]) / 60.0;
                    dSum += c * (o == d ? zones[o].IntraDistanceMeters : cfOdDist[o * z + d]) / 1000.0;
                    wTot += c;
                }
            }
            double fwyVmt = 0;
            for (int e = 0; e < graph.EdgeCount; e++)
                if (graph.Layer[e] == EdgeLayer.Highway) fwyVmt += cfUe.EdgeFlow[e] * graph.LengthMeters[e] / 1000.0;

            Console.WriteLine($"  {name,-26} | MetroRent=${MeanRent(_ => true),4:F0}  Core=${MeanRent(i => basins[i] is 0 or 1),4:F0}  IE=${MeanRent(i => basins[i] == 6),4:F0} | Crowd={MeanWph(_ => true):F3} | Commute={tSum / wTot:F2}m ({dSum / wTot:F2}km) | FwyVMT={fwyVmt / 1e6:F2}M | Welfare={cfEq.MeanWelfare:F4}");
        }

        RunCounterfactual("Baseline (LA 2019)", _ => false);
        RunCounterfactual("+500k Core (DTLA/West)", b => b is 0 or 1);
        RunCounterfactual("+500k Fringe (Inland Emp)", b => b == 6);
    }

    private static void RunQuadStudy(CityDocument city, NetworkParams p)
    {
        Console.WriteLine("=== Option 2: Porous Quadtree Cells + Explicit Highway Graph Resolution Study ===");
        Console.WriteLine($"Real LA 2019 ACS ref: mean=31.70m, <15m=17.1%, >45m=16.9%, >60m=6.5% | Highway ~55-70 km/h, Surface ~25-35 km/h");

        // Build block -> PUMA lookup from our existing 351-zone PUMA table so any quadtree resolution maps cleanly to all 115 PUMAs
        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");
        var blockToPuma = new Dictionary<(int Bx, int By), string>();
        foreach (var line in File.ReadLines("tools/network-bench/out/block_zones.csv").Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(',');
            int bx = int.Parse(parts[0]), by = int.Parse(parts[1]), oz = int.Parse(parts[2]);
            if (oldZ2P.TryGetValue(oz, out string? puma))
                blockToPuma[(bx, by)] = puma;
        }

        Console.WriteLine();
        Console.WriteLine($"{"Zones",5} {"Nodes",6} {"Edges",6} {"1x1/2x2/4x4/8x8",17} {"AONms",6} {"1UE_s",6} {"Full_s",6} {"RG%",5} {"MeanM",6} {"DistK",6} {"<15%",5} {">60%",5} {"Fwy%",5} {"HwSpd",5} {"I405",6} {"SR91",6} {"RentR",6} {"ValR",6}");

        foreach (int targetZ in new[] { 350, 750, 1200, 1800, 2400 })
        {
            var fullSw = Stopwatch.StartNew();
            var (g, zones, leaves) = QuadGraphBuilder.Build(city, p, targetZ);
            int z = zones.Length;

            int c1 = leaves.Count(l => l.Size == 1);
            int c2 = leaves.Count(l => l.Size == 2);
            int c4 = leaves.Count(l => l.Size == 4);
            int c8 = leaves.Count(l => l.Size >= 8);

            var homes = new double[z];
            var jobs = new double[z];
            var z2p = new Dictionary<int, string>();
            for (int i = 0; i < z; i++)
            {
                jobs[i] = zones[i].Jobs;
                foreach (int bi in zones[i].MemberBlocks)
                    homes[i] += g.Blocks[bi].Homes;
                var cb = g.Blocks[zones[i].CentroidBlock];
                if (blockToPuma.TryGetValue((cb.Bx, cb.By), out string? puma))
                    z2p[i] = puma;
            }

            var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
            var amenity = coastKm.Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();
            var hp = new HousingParams(TasteDispersionEps: 6.0);

            var ffEdgeTime = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffEdgeTime, p);
            var odTime = new double[z * z];
            var odDist = new double[z * z];
            double aonMs = TrafficAssignment.AllOrNothing(g, zones, ffEdgeTime, null, null, odTime, odDist);
            // Add 220s door-to-door terminal time to inter-zone times for apples-to-apples comparison with ACS
            for (int k = 0; k < odTime.Length; k++)
                if (double.IsFinite(odTime[k])) odTime[k] += 220.0;

            var localNonCommute = Validation.BuildLocalNonCommuteOd(zones, odTime, p.SurfaceSpeedKmh, tripsPerResident: 0.035, tauMin: 6.0);
            const double AcsPeakFactor = 0.215;

            var eq = HousingMarket.Solve(zones, homes, jobs, odTime, amenity, p.SurfaceSpeedKmh, hp);
            var dampedOd = (double[])eq.CommuteOd.Clone();
            AssignmentResult ue = null!;
            double firstUeSec = 0;

            for (int pass = 0; pass < 3; pass++)
            {
                var peak = new double[z * z];
                for (int k = 0; k < peak.Length; k++) peak[k] = dampedOd[k] * AcsPeakFactor + localNonCommute[k];
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peak, p, maxIters: 18, targetRelGap: 0.008);
                if (pass == 0) firstUeSec = ue.TotalMs / 1000.0;
                odTime = (double[])ue.OdTimeSec.Clone();
                for (int k = 0; k < odTime.Length; k++)
                    if (double.IsFinite(odTime[k])) odTime[k] += 220.0;
                odDist = ue.OdDistMeters;
                eq = HousingMarket.Solve(zones, homes, jobs, odTime, amenity, p.SurfaceSpeedKmh, hp);
                for (int k = 0; k < dampedOd.Length; k++)
                    dampedOd[k] = 0.5 * dampedOd[k] + 0.5 * eq.CommuteOd[k];
            }

            var finalPeak = new double[z * z];
            for (int k = 0; k < finalPeak.Length; k++) finalPeak[k] = dampedOd[k] * AcsPeakFactor + localNonCommute[k];
            ue = TrafficAssignment.SolveFrankWolfe(g, zones, finalPeak, p, maxIters: 18, targetRelGap: 0.008);
            odTime = (double[])ue.OdTimeSec.Clone();
            for (int k = 0; k < odTime.Length; k++)
                if (double.IsFinite(odTime[k])) odTime[k] += 220.0;
            eq = HousingMarket.Solve(zones, homes, jobs, odTime, amenity, p.SurfaceSpeedKmh, hp);
            fullSw.Stop();

            // Compute commute & VMT metrics
            double tSum = 0, dSum = 0, wTot = 0, u15 = 0, o60 = 0, intraVmt = 0;
            for (int o = 0; o < z; o++)
            {
                double intraSec = zones[o].IntraDistanceMeters * 3.6 / p.SurfaceSpeedKmh + 220.0;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[o * z + d];
                    if (c <= 0) continue;
                    double tMin = (o == d ? intraSec : odTime[o * z + d]) / 60.0;
                    double dKm = (o == d ? zones[o].IntraDistanceMeters : ue.OdDistMeters[o * z + d]) / 1000.0;
                    tSum += c * tMin; dSum += c * dKm; wTot += c;
                    if (tMin < 15) u15 += c;
                    if (tMin > 60) o60 += c;
                    if (o == d) intraVmt += finalPeak[o * z + d] * dKm;
                }
            }
            double hwVmt = 0, hwVht = 0, srfVmt = intraVmt;
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double km = g.LengthMeters[e] / 1000.0;
                if (g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector)
                {
                    hwVmt += ue.EdgeFlow[e] * km;
                    hwVht += ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                }
                else srfVmt += ue.EdgeFlow[e] * km;
            }

            var i405 = MeasureCorridor(g, Probes[0], ue.EdgeFlow, ue.EdgeTimeSec);
            var sr91 = MeasureCorridor(g, Probes[6], ue.EdgeFlow, ue.EdgeTimeSec);
            var (rentLogR, valLogR) = QuickPumaCorrelations(zones, homes, eq, z2p, pumaTruth);

            string splitStr = $"{c1}/{c2}/{c4}/{c8}";
            Console.WriteLine($"{z,5} {g.NodeCount,6} {g.EdgeCount,6} {splitStr,17} {aonMs,6:F0} {firstUeSec,6:F2} {fullSw.Elapsed.TotalSeconds,6:F1} {ue.RelativeGap * 100,5:F2} {tSum / wTot,6:F2} {dSum / wTot,6:F2} {100 * u15 / wTot,5:F1} {100 * o60 / wTot,5:F1} {100 * hwVmt / Math.Max(1, hwVmt + srfVmt),5:F1} {hwVmt / Math.Max(1e-6, hwVht),5:F1} {i405.PeakDirFlow,6:F0} {sr91.PeakDirFlow,6:F0} {rentLogR,6:F3} {valLogR,6:F3}");

            if (fullSw.Elapsed.TotalSeconds > 75.0)
            {
                Console.WriteLine("  (Stopping sweep above 75 s full coupled runtime.)");
                break;
            }
        }
    }

    private static (double RentLogR, double ValLogR) QuickPumaCorrelations(
        Zone[] zones, double[] homes, MarketEquilibrium eq,
        Dictionary<int, string> z2p, Dictionary<string, HousingMarket.PumaTruth> truth)
    {
        var num = new Dictionary<string, double>();
        var den = new Dictionary<string, double>();
        for (int i = 0; i < zones.Length; i++)
        {
            if (!z2p.TryGetValue(i, out string? p)) continue;
            double h = Math.Max(1.0, homes[i]);
            num[p] = num.GetValueOrDefault(p) + eq.Rent[i] * h;
            den[p] = den.GetValueOrDefault(p) + h;
        }
        var px = new List<double>();
        var ry = new List<double>();
        var vy = new List<double>();
        foreach (var (p, v) in num)
        {
            if (!truth.TryGetValue(p, out var t) || t.MedRentPerRoom <= 0) continue;
            px.Add(Math.Log(Math.Max(1.0, v / den[p])));
            ry.Add(Math.Log(t.MedRentPerRoom));
            vy.Add(Math.Log(Math.Max(1.0, t.MedValPerRoom)));
        }
        static double Corr(List<double> a, List<double> b)
        {
            double ma = a.Average(), mb = b.Average();
            double s = 0, da = 0, db = 0;
            for (int i = 0; i < a.Count; i++) { double x = a[i] - ma, y = b[i] - mb; s += x * y; da += x * x; db += y * y; }
            return da > 0 && db > 0 ? s / Math.Sqrt(da * db) : 0;
        }
        return (Corr(px, ry), Corr(px, vy));
    }

    private static void RunCalibrationStudy(CityDocument city)
    {
        Console.WriteLine("=== Freeway Calibration + Real Local Shopping Study (351-cell Porous Quadtree LA 2019) ===");
        Console.WriteLine("Real LA 2019 refs: Work mean=31.7m (<15m=17.1%, >60m=6.5%) | AM Peak Fwy VMT ~55-62% | Peak Hw ~55-65 km/h | Shop ~10-14m");

        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");

        void RunCase(string label, NetworkParams np, bool useRealShopping, ShoppingParams sp)
        {
            var (g, zones, _) = QuadGraphBuilder.Build(city, np, targetZones: 350);
            int z = zones.Length;
            var homes = new double[z];
            var jobs = new double[z];
            for (int i = 0; i < z; i++)
            {
                jobs[i] = zones[i].Jobs;
                foreach (int bi in zones[i].MemberBlocks) homes[i] += g.Blocks[bi].Homes;
            }
            var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
            var baseAmenity = coastKm.Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();
            var hp = new HousingParams(TasteDispersionEps: 6.0);

            var ffTime = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffTime, np);
            var rawOdTime = new double[z * z];
            var rawOdDist = new double[z * z];
            TrafficAssignment.AllOrNothing(g, zones, ffTime, null, null, rawOdTime, rawOdDist);

            double[] AddWorkTerm(double[] r) => r.Select(t => double.IsFinite(t) ? t + 220.0 : t).ToArray();
            var workOdTime = AddWorkTerm(rawOdTime);

            const double AcsPeakFactor = 0.215;
            ShoppingResult? shopRes = useRealShopping ? ShoppingModel.Solve(zones, rawOdTime, rawOdDist, np.SurfaceSpeedKmh, sp) : null;
            var dummyLocal = Validation.BuildLocalNonCommuteOd(zones, workOdTime, np.SurfaceSpeedKmh, tripsPerResident: 0.035, tauMin: 6.0);
            var effAmenity = useRealShopping ? ShoppingModel.CombineAmenity(baseAmenity, shopRes!.ShopAccess, sp.ShopUtilityWeight) : baseAmenity;

            var eq = HousingMarket.Solve(zones, homes, jobs, workOdTime, effAmenity, np.SurfaceSpeedKmh, hp);
            var dampedWork = (double[])eq.CommuteOd.Clone();
            AssignmentResult ue = null!;

            for (int pass = 0; pass < 4; pass++)
            {
                var localPart = useRealShopping ? shopRes!.PeakShopOd : dummyLocal;
                var peak = new double[z * z];
                for (int k = 0; k < peak.Length; k++) peak[k] = dampedWork[k] * AcsPeakFactor + localPart[k];
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peak, np, maxIters: 20, targetRelGap: 0.008);
                rawOdTime = ue.OdTimeSec;
                rawOdDist = ue.OdDistMeters;
                workOdTime = AddWorkTerm(rawOdTime);
                if (useRealShopping)
                {
                    shopRes = ShoppingModel.Solve(zones, rawOdTime, rawOdDist, np.SurfaceSpeedKmh, sp);
                    effAmenity = ShoppingModel.CombineAmenity(baseAmenity, shopRes.ShopAccess, sp.ShopUtilityWeight);
                }
                eq = HousingMarket.Solve(zones, homes, jobs, workOdTime, effAmenity, np.SurfaceSpeedKmh, hp);
                for (int k = 0; k < dampedWork.Length; k++)
                    dampedWork[k] = 0.5 * dampedWork[k] + 0.5 * eq.CommuteOd[k];
            }

            var finalLocal = useRealShopping ? shopRes!.PeakShopOd : dummyLocal;
            var finalPeak = new double[z * z];
            for (int k = 0; k < finalPeak.Length; k++) finalPeak[k] = dampedWork[k] * AcsPeakFactor + finalLocal[k];
            ue = TrafficAssignment.SolveFrankWolfe(g, zones, finalPeak, np, maxIters: 20, targetRelGap: 0.008);
            rawOdTime = ue.OdTimeSec;
            rawOdDist = ue.OdDistMeters;
            workOdTime = AddWorkTerm(rawOdTime);
            if (useRealShopping)
            {
                shopRes = ShoppingModel.Solve(zones, rawOdTime, rawOdDist, np.SurfaceSpeedKmh, sp);
                effAmenity = ShoppingModel.CombineAmenity(baseAmenity, shopRes.ShopAccess, sp.ShopUtilityWeight);
            }
            eq = HousingMarket.Solve(zones, homes, jobs, workOdTime, effAmenity, np.SurfaceSpeedKmh, hp);

            // Compute metrics (including intra-zone VMT in surface VMT so share is apples-to-apples!)
            double wSum = 0, tSum = 0, dSum = 0, u15 = 0, o60 = 0, intraVmt = 0;
            for (int o = 0; o < z; o++)
            {
                double intraSec = zones[o].IntraDistanceMeters * 3.6 / np.SurfaceSpeedKmh + 220.0;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[o * z + d];
                    if (c <= 0) continue;
                    double tMin = (o == d ? intraSec : workOdTime[o * z + d]) / 60.0;
                    double dKm = (o == d ? zones[o].IntraDistanceMeters : rawOdDist[o * z + d]) / 1000.0;
                    tSum += c * tMin; dSum += c * dKm; wSum += c;
                    if (tMin < 15) u15 += c;
                    if (tMin > 60) o60 += c;
                    if (o == d) intraVmt += finalPeak[o * z + d] * dKm;
                }
            }

            double hwVmt = 0, hwVht = 0, srfVmt = intraVmt, srfVht = intraVmt / np.SurfaceSpeedKmh;
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double km = g.LengthMeters[e] / 1000.0;
                double vmt = ue.EdgeFlow[e] * km;
                double vht = ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                if (g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector) { hwVmt += vmt; hwVht += vht; }
                else { srfVmt += vmt; srfVht += vht; }
            }

            var i405 = MeasureCorridor(g, Probes[0], ue.EdgeFlow, ue.EdgeTimeSec);
            var i10 = MeasureCorridor(g, Probes[2], ue.EdgeFlow, ue.EdgeTimeSec);
            var sr91 = MeasureCorridor(g, Probes[6], ue.EdgeFlow, ue.EdgeTimeSec);
            var (rentR, valR) = QuickPumaCorrelations(zones, homes, eq, oldZ2P, pumaTruth);

            double workMin = tSum / wSum;
            double shopMin = shopRes?.MeanShopMin ?? 0;
            double shopKm = shopRes?.MeanShopDistKm ?? 0;
            double dailyMin = 2.0 * workMin + 1.1 * shopMin;
            double fwyShare = 100.0 * hwVmt / Math.Max(1, hwVmt + srfVmt);

            Console.WriteLine($"\n--- {label} (RG={ue.RelativeGap:P2}) ---");
            Console.WriteLine($"  Work commute: mean={workMin:F2}m ({dSum / wSum:F2}km) | <15m={100 * u15 / wSum:F1}%, >60m={100 * o60 / wSum:F1}%");
            if (useRealShopping)
                Console.WriteLine($"  Shopping:     mean={shopMin:F2}m ({shopKm:F2}km, intra={shopRes!.IntraShopShare:P1}) | Daily budget (2*work + 1.1*shop) = {dailyMin:F1} min/day");
            Console.WriteLine($"  Network:      FwyVMT={fwyShare:F1}% (incl. intra) | HwSpd={hwVmt / hwVht:F1} km/h, SrfSpd={srfVmt / srfVht:F1} km/h");
            Console.WriteLine($"  Corridors:    I-405={i405.PeakDirFlow:N0} (vc={i405.PeakVc:F2}, {i405.PeakSpeedKmh:F0}k) | I-10={i10.PeakDirFlow:N0} ({i10.PeakSpeedKmh:F0}k) | SR-91={sr91.PeakDirFlow:N0} ({sr91.PeakSpeedKmh:F0}k)");
            Console.WriteLine($"  115-PUMA fit: Rent log-r={rentR:F3}, HomeVal log-r={valR:F3}");
        }

        var spDefault = new ShoppingParams();
        RunCase("0. Old Baseline (alpha_hw=0.15, ramp=+0s, dummy local)", new NetworkParams(RampPenaltySeconds: 0, HighwayBprAlpha: 0.15), false, spDefault);
        RunCase("1. + Calibrated Freeway (alpha_hw=0.40, ramp=+55s)", new NetworkParams(RampPenaltySeconds: 55, HighwayBprAlpha: 0.40), false, spDefault);
        RunCase("2. + Real Local Shopping (Commercial+0.5*Services, tau=6.5m)", new NetworkParams(RampPenaltySeconds: 55, HighwayBprAlpha: 0.40), true, spDefault);
        RunCase("3. + Faster Arterial Surface Proxy (42 km/h) + Shopping", new NetworkParams(SurfaceSpeedKmh: 42.0, RampPenaltySeconds: 55, HighwayBprAlpha: 0.40), true, spDefault);
    }

    private static void RunArterialStudy(CityDocument city, string arterialsCsv)
    {
        Console.WriteLine("=== 3-Tier Road Hierarchy Test: Local Porous + Real LA Major Arterials + Highways (351-cell Quadtree) ===");
        Console.WriteLine("Real LA 2019 refs: Work ~31.7m, Shop ~10-14m | VMT split: ~50-60% Freeway, ~30-35% Arterial, ~10-15% Local");

        var (oldZ2P, pumaTruth) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");

        void Eval(string label, NetworkParams np, string? artCsv)
        {
            var (g, zones, _) = QuadGraphBuilder.Build(city, np, targetZones: 350, artCsv);
            int z = zones.Length;
            int artEdges = g.Layer.Count(l => l == EdgeLayer.MajorArterial);
            var homes = new double[z];
            var jobs = new double[z];
            for (int i = 0; i < z; i++)
            {
                jobs[i] = zones[i].Jobs;
                foreach (int bi in zones[i].MemberBlocks) homes[i] += g.Blocks[bi].Homes;
            }
            var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
            var baseAmenity = coastKm.Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();
            var hp = new HousingParams(TasteDispersionEps: 6.0);
            var sp = new ShoppingParams();
            const double AcsPeakFactor = 0.215;

            var ffTime = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffTime, np);
            var rawT = new double[z * z];
            var rawD = new double[z * z];
            TrafficAssignment.AllOrNothing(g, zones, ffTime, null, null, rawT, rawD);
            double[] AddTerm(double[] r) => r.Select(t => double.IsFinite(t) ? t + 220.0 : t).ToArray();

            var shop = ShoppingModel.Solve(zones, rawT, rawD, np.SurfaceSpeedKmh, sp);
            var effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.Solve(zones, homes, jobs, AddTerm(rawT), effAm, np.SurfaceSpeedKmh, hp);
            var damped = (double[])eq.CommuteOd.Clone();
            AssignmentResult ue = null!;

            for (int pass = 0; pass < 4; pass++)
            {
                var peak = new double[z * z];
                for (int k = 0; k < peak.Length; k++) peak[k] = damped[k] * AcsPeakFactor + shop.PeakShopOd[k];
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peak, np, maxIters: 20, targetRelGap: 0.008);
                rawT = ue.OdTimeSec; rawD = ue.OdDistMeters;
                shop = ShoppingModel.Solve(zones, rawT, rawD, np.SurfaceSpeedKmh, sp);
                effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                eq = HousingMarket.Solve(zones, homes, jobs, AddTerm(rawT), effAm, np.SurfaceSpeedKmh, hp);
                for (int k = 0; k < damped.Length; k++) damped[k] = 0.5 * damped[k] + 0.5 * eq.CommuteOd[k];
            }
            var finalPeak = new double[z * z];
            for (int k = 0; k < finalPeak.Length; k++) finalPeak[k] = damped[k] * AcsPeakFactor + shop.PeakShopOd[k];
            ue = TrafficAssignment.SolveFrankWolfe(g, zones, finalPeak, np, maxIters: 20, targetRelGap: 0.008);
            rawT = ue.OdTimeSec; rawD = ue.OdDistMeters;
            var workT = AddTerm(rawT);
            shop = ShoppingModel.Solve(zones, rawT, rawD, np.SurfaceSpeedKmh, sp);
            effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            eq = HousingMarket.Solve(zones, homes, jobs, workT, effAm, np.SurfaceSpeedKmh, hp);

            double wSum = 0, tSum = 0, dSum = 0, u15 = 0, o60 = 0, intraVmt = 0;
            for (int o = 0; o < z; o++)
            {
                double intraSec = zones[o].IntraDistanceMeters * 3.6 / np.SurfaceSpeedKmh + 220.0;
                for (int d = 0; d < z; d++)
                {
                    double c = eq.CommuteOd[o * z + d];
                    if (c <= 0) continue;
                    double tMin = (o == d ? intraSec : workT[o * z + d]) / 60.0;
                    double dKm = (o == d ? zones[o].IntraDistanceMeters : rawD[o * z + d]) / 1000.0;
                    tSum += c * tMin; dSum += c * dKm; wSum += c;
                    if (tMin < 15) u15 += c;
                    if (tMin > 60) o60 += c;
                    if (o == d) intraVmt += finalPeak[o * z + d] * dKm;
                }
            }

            double hwVmt = 0, hwVht = 0, artVmt = 0, artVht = 0, locVmt = intraVmt, locVht = intraVmt / np.SurfaceSpeedKmh;
            double artOverCap = 0, artLenTot = 0;
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double km = g.LengthMeters[e] / 1000.0;
                double vmt = ue.EdgeFlow[e] * km;
                double vht = ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
                switch (g.Layer[e])
                {
                    case EdgeLayer.Highway:
                    case EdgeLayer.Ramp:
                    case EdgeLayer.Connector:
                        hwVmt += vmt; hwVht += vht; break;
                    case EdgeLayer.MajorArterial:
                        artVmt += vmt; artVht += vht;
                        artLenTot += km;
                        if (ue.EdgeFlow[e] > g.CapacityPerHour[e]) artOverCap += km;
                        break;
                    default:
                        locVmt += vmt; locVht += vht; break;
                }
            }

            double totVmt = hwVmt + artVmt + locVmt;
            var i405 = MeasureCorridor(g, Probes[0], ue.EdgeFlow, ue.EdgeTimeSec);
            var i10 = MeasureCorridor(g, Probes[2], ue.EdgeFlow, ue.EdgeTimeSec);
            var sr91 = MeasureCorridor(g, Probes[6], ue.EdgeFlow, ue.EdgeTimeSec);
            var (rentR, valR) = QuickPumaCorrelations(zones, homes, eq, oldZ2P, pumaTruth);

            Console.WriteLine($"\n--- {label} (ArtEdges={artEdges:N0}, RG={ue.RelativeGap:P2}) ---");
            Console.WriteLine($"  Work: {tSum / wSum:F2}m ({dSum / wSum:F2}km, <15m={100 * u15 / wSum:F1}%, >60m={100 * o60 / wSum:F1}%) | Shop: {shop.MeanShopMin:F2}m ({shop.MeanShopDistKm:F2}km)");
            Console.WriteLine($"  VMT split: Freeway={100 * hwVmt / totVmt:F1}% | MajorArterial={100 * artVmt / totVmt:F1}% | Local/Intra={100 * locVmt / totVmt:F1}%");
            Console.WriteLine($"  Speeds:    Highway={hwVmt / Math.Max(1e-6, hwVht):F1} km/h | Arterial={(artVht > 0 ? artVmt / artVht : 0):F1} km/h (v/c>1: {100 * artOverCap / Math.Max(1e-6, artLenTot):F1}%) | Local={locVmt / Math.Max(1e-6, locVht):F1} km/h");
            Console.WriteLine($"  Corridors: I-405={i405.PeakDirFlow:N0} ({i405.PeakSpeedKmh:F0}k) | I-10={i10.PeakDirFlow:N0} ({i10.PeakSpeedKmh:F0}k) | SR-91={sr91.PeakDirFlow:N0} ({sr91.PeakSpeedKmh:F0}k) | RentR={rentR:F3}, ValR={valR:F3}");
        }

        Eval("2-Tier (35 km/h uniform surface, no arterials)", new NetworkParams(SurfaceSpeedKmh: 35.0, SurfaceCapacityPerFace: 3600.0), null);
        Eval("3-Tier (25 km/h local + Real LA Arterials 48/58 km/h)", new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0), arterialsCsv);
    }

    private static void RunMultiModeStudy(CityDocument city)
    {
        Console.WriteLine("=== Part 2: Multi-Mode Transport Study (Mode-Specific tau, 3-Tier LA 2019 Quadtree) ===");
        Console.WriteLine("Real Greater LA 2019 ACS PUMS (non-WFH):");
        Console.WriteLine("  Car 91.22% (31.7m/25m) | Bus 3.25% (51.5m/45m) | Walk 2.30% (13.1m/10m) | Bike 0.60% (22.6m/17m) | Metro/LRT 0.53% (58m/52m) | CommuterRail 0.28% (77.7m/60m)");

        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g, zones, _) = QuadGraphBuilder.Build(city, np, targetZones: 350, "tools/network-bench/out/la_arterials.csv");
        int z = zones.Length;

        var homes = new double[z];
        var jobs = new double[z];
        for (int i = 0; i < z; i++)
        {
            jobs[i] = zones[i].Jobs;
            foreach (int bi in zones[i].MemberBlocks) homes[i] += g.Blocks[bi].Homes;
        }
        var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
        var baseAmenity = coastKm.Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        var sp = new ShoppingParams();
        // Peak vehicle factor per *car* commuter = (1 / 1.07 occ) * 0.90 workday * 0.231 peak1h * 1.15 all-worker scale = 0.223
        const double PeakCarVehPerCarCommuter = 0.225;

        // Helper: compute surface-only travel times (blocking highways/ramps/connectors) for Bus/Walk/Bike
        void ComputeSurfaceOnly(double[] edgeTimeSec, double[] surfTime, double[] surfDist)
        {
            var surfOnlyCost = new double[g.EdgeCount];
            for (int e = 0; e < g.EdgeCount; e++)
                surfOnlyCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector
                    ? double.PositiveInfinity : edgeTimeSec[e];
            TrafficAssignment.AllOrNothing(g, zones, surfOnlyCost, null, null, surfTime, surfDist);
        }

        string[] modeNames = ["Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail"];

        // Load real 2019 LA ACS PUMS car ownership across 115 PUMAs for validation
        var (z2p, _) = HousingMarket.LoadPumaTruth(
            "tools/network-bench/out/zone_pumas.csv",
            "tools/network-bench/out/la_puma_truth.csv");
        var realPumaVeh = new Dictionary<string, (string Name, double Hh, double CarShare)>();
        if (File.Exists("tools/network-bench/out/la_puma_veh.csv"))
        {
            foreach (var line in File.ReadLines("tools/network-bench/out/la_puma_veh.csv").Skip(1))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                // Simple CSV parse handling quoted PUMA names containing commas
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
                    realPumaVeh[cols[0].Trim()] = (cols[1].Trim(), double.Parse(cols[2], System.Globalization.CultureInfo.InvariantCulture), double.Parse(cols[3], System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        void ValidateCarOwnership(MultiModeResult mm)
        {
            if (realPumaVeh.Count == 0) return;
            var predNum = new Dictionary<string, double>();
            var predDen = new Dictionary<string, double>();
            var gainNum = new Dictionary<string, double>();
            for (int i = 0; i < z; i++)
            {
                if (!z2p.TryGetValue(i, out string? p)) continue;
                double w = Math.Max(1.0, homes[i]);
                predNum[p] = predNum.GetValueOrDefault(p) + mm.CarOwnership[i] * w;
                gainNum[p] = gainNum.GetValueOrDefault(p) + mm.CarAccessGain[i] * w;
                predDen[p] = predDen.GetValueOrDefault(p) + w;
            }
            var rows = new List<(string Puma, string Name, double Pred, double Real, double Hh, double Gain)>();
            foreach (var (p, den) in predDen)
            {
                if (!realPumaVeh.TryGetValue(p, out var rv)) continue;
                rows.Add((p, rv.Name, predNum[p] / den, rv.CarShare, rv.Hh, gainNum[p] / den));
            }
            if (rows.Count < 5) return;

            double predW = rows.Sum(r => r.Pred * r.Hh) / rows.Sum(r => r.Hh);
            double realW = rows.Sum(r => r.Real * r.Hh) / rows.Sum(r => r.Hh);
            double mae = rows.Average(r => Math.Abs(r.Pred - r.Real));

            double mp = rows.Average(r => r.Pred), mr = rows.Average(r => r.Real);
            double s = 0, dp = 0, dr = 0;
            foreach (var r in rows) { double a = r.Pred - mp, b = r.Real - mr; s += a * b; dp += a * a; dr += b * b; }
            double pearson = dp > 0 && dr > 0 ? s / Math.Sqrt(dp * dr) : 0;

            // Spearman rank correlation
            var rankP = rows.Select((r, i) => (r.Pred, i)).OrderBy(x => x.Pred).Select((x, rk) => (x.i, rk)).ToDictionary(x => x.i, x => (double)x.rk);
            var rankR = rows.Select((r, i) => (r.Real, i)).OrderBy(x => x.Real).Select((x, rk) => (x.i, rk)).ToDictionary(x => x.i, x => (double)x.rk);
            double mrp = rankP.Values.Average(), mrr = rankR.Values.Average(), sr = 0, drp = 0, drr = 0;
            for (int i = 0; i < rows.Count; i++) { double a = rankP[i] - mrp, b = rankR[i] - mrr; sr += a * b; drp += a * a; drr += b * b; }
            double spearman = drp > 0 && drr > 0 ? sr / Math.Sqrt(drp * drr) : 0;

            Console.WriteLine($"  PUMA Car-Ownership Validation (N={rows.Count} LA PUMAs): Pred={100 * predW:F2}% vs Real={100 * realW:F2}% | Pearson r={pearson:F3} | Spearman rho={spearman:F3} | MAE={100 * mae:F2} pp");
            Console.WriteLine("  Lowest 6 real car-ownership PUMAs (Pred vs Real | AccessGain):");
            foreach (var r in rows.OrderBy(x => x.Real).Take(6))
                Console.WriteLine($"    {r.Puma}  Pred={100 * r.Pred,5:F1}%  Real={100 * r.Real,5:F1}%  (gain={r.Gain:F2})  {r.Name[..Math.Min(56, r.Name.Length)]}");
            Console.WriteLine("  Highest 5 real car-ownership PUMAs (Pred vs Real | AccessGain):");
            foreach (var r in rows.OrderByDescending(x => x.Real).Take(5))
                Console.WriteLine($"    {r.Puma}  Pred={100 * r.Pred,5:F1}%  Real={100 * r.Real,5:F1}%  (gain={r.Gain:F2})  {r.Name[..Math.Min(56, r.Name.Length)]}");
        }

        void RunScenario(string title, MultiModeParams mp, bool addRadialRail, bool closeHighways, bool validatePumas = false)
        {
            var (urbanLinks, commLinks, hasUrban, hasComm) = MultiMode.LoadRailNetwork("tools/network-bench/out/la_rail.csv", g, zones, mp);
            if (addRadialRail)
                MultiMode.AddSyntheticRadialRail(zones, urbanLinks, commLinks, hasUrban, hasComm, mp);

            if (closeHighways)
                for (int e = 0; e < g.EdgeCount; e++)
                    if (g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector) g.Closed[e] = true;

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
            var effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
            var dampedOd = (double[])eq.CommuteOd.Clone();
            var dampedCarArr = MultiMode.ComputeDestCarArrivals(zones, eq.CommuteOd, mm.ModeShares[(int)TravelMode.Car]);
            AssignmentResult ue = null!;

            for (int pass = 0; pass < 4; pass++)
            {
                var peakCar = new double[z * z];
                if (mp.EnableCar)
                {
                    for (int k = 0; k < z * z; k++)
                    {
                        double carCommuters = dampedOd[k] * mm.ModeShares[(int)TravelMode.Car][k];
                        // Scale shopping car load gently by local car share
                        double shopCar = shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]);
                        peakCar[k] = carCommuters * PeakCarVehPerCarCommuter + shopCar;
                    }
                }
                ue = TrafficAssignment.SolveFrankWolfe(g, zones, peakCar, np, maxIters: 18, targetRelGap: 0.008);
                carTime = ue.OdTimeSec;
                carDist = ue.OdDistMeters;
                ComputeSurfaceOnly(ue.EdgeTimeSec, surfTime, surfDist);
                mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp, dampedCarArr);
                shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
                effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
                var nextCarArr = MultiMode.ComputeDestCarArrivals(zones, eq.CommuteOd, mm.ModeShares[(int)TravelMode.Car]);
                for (int k = 0; k < dampedOd.Length; k++) dampedOd[k] = 0.5 * dampedOd[k] + 0.5 * eq.CommuteOd[k];
                for (int i = 0; i < z; i++) dampedCarArr[i] = 0.5 * dampedCarArr[i] + 0.5 * nextCarArr[i];
            }

            MultiMode.SummarizeModes(mm, zones, eq.CommuteOd, carDist, surfDist);
            double totComm = mm.ModeTotalCommuters.Sum();
            double allMeanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / Math.Max(1, totComm);
            double allMeanKm = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanDistKm[m]) / Math.Max(1, totComm);

            double totHomes = homes.Sum();
            double avgCarOwn = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarOwnership[i]) / Math.Max(1, totHomes);
            double minCarOwn = mm.CarOwnership.Min(), maxCarOwn = mm.CarOwnership.Max();
            double avgGain = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarAccessGain[i]) / Math.Max(1, totHomes);

            double hwVmt = 0, hwVht = 0;
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (g.Layer[e] != EdgeLayer.Highway || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                hwVmt += ue.EdgeFlow[e] * g.LengthMeters[e] / 1000.0;
                hwVht += ue.EdgeFlow[e] * ue.EdgeTimeSec[e] / 3600.0;
            }
            var i405 = MeasureCorridor(g, Probes[0], ue.EdgeFlow, ue.EdgeTimeSec);

            // Station vs non-station rent comparison
            double stRentNum = 0, stDen = 0, nonRentNum = 0, nonDen = 0;
            double medRent = eq.Rent.OrderBy(r => r).ElementAt(z / 2);
            double rScale = 415.0 / Math.Max(1e-6, medRent);
            for (int i = 0; i < z; i++)
            {
                if (hasUrban[i] || hasComm[i]) { stRentNum += eq.Rent[i] * rScale * homes[i]; stDen += homes[i]; }
                else { nonRentNum += eq.Rent[i] * rScale * homes[i]; nonDen += homes[i]; }
            }

            Console.WriteLine($"\n--- {title} (MultiMode compute: {mm.ElapsedMs:F0} ms | UrbanStns={hasUrban.Count(x => x)}, CommStns={hasComm.Count(x => x)}) ---");
            Console.WriteLine($"  CarOwn: {100 * avgCarOwn:F1}% (zone range {100 * minCarOwn:F1}%..{100 * maxCarOwn:F1}%, mean access gain={avgGain:F2})");
            Console.WriteLine($"  Overall: mean={allMeanMin:F1}m ({allMeanKm:F1}km) | HwVMT={hwVmt / 1e6:F2}M ({(hwVht > 0 ? hwVmt / hwVht : 0):F1} km/h) | I-405={i405.PeakDirFlow:N0} | StationRent=${stRentNum / Math.Max(1, stDen):F0} vs Non-Stn=${nonRentNum / Math.Max(1, nonDen):F0} | Welfare={eq.MeanWelfare:F4}");
            Console.WriteLine($"  {"Mode",-14} {"Share",7} {"Commuters",11} {"MeanMin",8} {"MedMin",7} {"MeanKm",7}");
            for (int m = 0; m < MultiMode.ModeCount; m++)
            {
                if (mm.ModeTotalCommuters[m] < 10) continue;
                Console.WriteLine($"  {modeNames[m],-14} {100 * mm.ModeTotalCommuters[m] / totComm,6:F2}% {mm.ModeTotalCommuters[m],11:N0} {mm.ModeMeanMin[m],8:F1} {mm.ModeMedianMin[m],7:F1} {mm.ModeMeanDistKm[m],7:F1}");
            }
            if (validatePumas)
                ValidateCarOwnership(mm);

            if (closeHighways)
                Array.Clear(g.Closed);
        }

        // 1. Real LA 2019 (exact OSM Metro Subway/LRT + Metrolink)
        RunScenario("1. Real LA 2019 (3-tier roads + real Metro & Metrolink)", new MultiModeParams(), addRadialRail: false, closeHighways: false, validatePumas: true);

        // 2. High-Transit / Chicago-Style Investment on LA
        var chicagoStyle = new MultiModeParams(
            BusSpeedFactor: 0.75,        // dedicated BRT / signal priority on boulevards
            BusWaitMin: 4.0,
            UrbanRailWaitMin: 2.5,
            CommuterRailWaitMin: 5.0,    // frequent 10-min RER/Metra regional rail
            BikeAccessShare: 0.50,       // protected bike network
            AscBike: 0.95,
            AscBus: 0.50,
            AscUrbanRail: 0.15,
            AscCommuterRail: 0.35,
            DowntownParkingPenalty: 0.85 // real downtown parking cost ($15-20/day equivalent)
        );
        RunScenario("2. High-Transit / Chicago-Style LA (Radial Metro + Frequent RER + BRT + Downtown Parking)", chicagoStyle, addRadialRail: true, closeHighways: false);

        // 3. 1925 Early-Car / Streetcar Era (cars expensive, no freeways, fast streetcars on arterials + interurban rail)
        var era1925 = new MultiModeParams(
            EnableWalk: true,
            EnableBike: true,
            EnableCar: true,
            EnableBus: true,             // Electric streetcars on boulevards (~22 km/h)
            EnableUrbanRail: false,
            EnableCommuterRail: true,    // Pacific Electric / steam commuter rail (~50 km/h)
            BusSpeedFactor: 0.72,
            BusWaitMin: 4.0,
            CommuterRailSpeedKmh: 50.0,
            CommuterRailWaitMin: 8.0,
            BikeAccessShare: 0.30,
            AscBike: 1.35,
            AscBus: 0.25,
            AscCommuterRail: 0.35,
            CarEraCost: 1.45,            // expensive early autos (~35-45% ownership)
            HomeParkingCost: 0.25
        );
        RunScenario("3. 1925 Early-Car & Streetcar Era (High CarEraCost, NO Freeways, Streetcars + Interurban Rail)", era1925, addRadialRail: false, closeHighways: true);

        // 4. 1860 Pre-Car Era Check (NO Cars, NO Highways, NO Bike, NO Subway — Walk + Horsecar + Steam Rail)
        var era1860 = new MultiModeParams(
            EnableWalk: true,
            EnableBike: false,
            EnableCar: false,
            EnableBus: true,             // Horsecar / Omnibus on major avenues (~11 km/h)
            EnableUrbanRail: false,
            EnableCommuterRail: true,    // Steam commuter rail (~42 km/h)
            BusSpeedFactor: 0.35,        // ~11-14 km/h horsecar
            BusWaitMin: 5.0,
            CommuterRailSpeedKmh: 45.0,
            CommuterRailWaitMin: 12.0,
            AscBus: 0.20,
            AscCommuterRail: 0.35
        );
        RunScenario("4. 1860 Pre-Car Era Test (Walk + Horsecar + Steam Rail, NO Cars/Highways)", era1860, addRadialRail: false, closeHighways: true);
    }

    private static void RunFreightStudy(CityDocument city)
    {
        Console.WriteLine("=====================================================================");
        Console.WriteLine("  LA COMMERCIAL / FREIGHT & GATEWAY CONTROLLED EXPERIMENT (400 ZONES)");
        Console.WriteLine("=====================================================================");

        var np = new NetworkParams(SurfaceSpeedKmh: 25.0, SurfaceCapacityPerFace: 1800.0);
        var (g, zones, _) = QuadGraphBuilder.Build(city, np, targetZones: 400, "tools/network-bench/out/la_arterials.csv");
        int z = zones.Length;
        var homes = new double[z];
        var jobs = new double[z];
        var ind = new double[z];
        for (int i = 0; i < z; i++)
        {
            jobs[i] = zones[i].Jobs;
            foreach (int bi in zones[i].MemberBlocks)
            {
                homes[i] += g.Blocks[bi].Homes;
                ind[i] += g.Blocks[bi].Industrial;
            }
        }
        var coastKm = HousingMarket.ComputeCoastDistanceKm(zones, city);
        var baseAmenity = coastKm.Select(d => 1.0 + 0.16 * Math.Exp(-d / 12.0)).ToArray();
        var hp = new HousingParams(TasteDispersionEps: 6.0);
        var sp = new ShoppingParams();
        var mp = new MultiModeParams();
        var fp = new FreightParams();
        var basins = Validation.AssignBasins(zones);
        string[] basinNames = ["DTLA/Central", "Westside", "SFV", "South Bay/LB", "SGV", "Orange Co.", "Inland Empire", "North/Ventura"];

        int ZoneAt(double bx, double by) => NearestZone(zones, bx * 256.0, by * 256.0);
        double ZoneDistM(int u, int v) => Math.Max(768.0, Math.Sqrt(Math.Pow(zones[u].CenterXCells - zones[v].CenterXCells, 2) + Math.Pow(zones[u].CenterYCells - zones[v].CenterYCells, 2)) * 3.0);

        // Locate real LA Gateways & Freight Rail Hubs on the 400-zone quadtree
        int zPort = ZoneAt(68.9, 157.2);    // Port of LA / Long Beach
        int zLax = ZoneAt(76.8, 122.9);     // LAX Airport
        int zHobart = ZoneAt(100.2, 135.9); // Vernon / Hobart Intermodal Yard (Alameda Corridor N terminus)
        int zOnt = ZoneAt(152.7, 185.1);    // Ontario Airport / IE Logistics Hub
        int zSbYard = ZoneAt(181.1, 206.7); // San Bernardino BNSF Intermodal Yard
        int zI15 = ZoneAt(206.6, 167.0);    // I-15 NE Border Portal (Cajon Pass)
        int zI10E = ZoneAt(195.0, 245.0);   // I-10 East Border Portal (Banning)
        int zI5N = ZoneAt(124.7, 25.0);     // I-5 North Border Portal (Tejon)
        int zI5S = ZoneAt(90.0, 248.0);     // I-5 South Border Portal (San Clemente)

        Console.WriteLine($"Gateways: Port LA/LB=Z#{zPort} ({basinNames[basins[zPort]]}), LAX=Z#{zLax} ({basinNames[basins[zLax]]}), Hobart=Z#{zHobart}, Ontario=Z#{zOnt}, SB Yard=Z#{zSbYard}");
        Console.WriteLine($"Total Industrial Jobs = {ind.Sum():N0} | Total All Jobs = {jobs.Sum():N0}");

        var (urbanLinks, commLinks, hasUrban, hasComm) = MultiMode.LoadRailNetwork("tools/network-bench/out/la_rail.csv", g, zones, mp);
        const double PeakCarVehPerCarCommuter = 0.225;

        // Extra corridor probe for I-710 Long Beach Port Freeway (exact layout.txt line 9: 160,304 -> 207,274)
        var i710Probe = new CorridorProbe("I-710 Long Beach (Port <-> Vernon)", 160, 304, 207, 274, "~10k-14k PCE/hr (heavy port trucks!)");

        void ComputeSurfaceOnly(double[] edgeTimeSec, double[] surfTime, double[] surfDist)
        {
            var surfOnlyCost = new double[g.EdgeCount];
            for (int e = 0; e < g.EdgeCount; e++)
                surfOnlyCost[e] = g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector ? double.PositiveInfinity : edgeTimeSec[e];
            TrafficAssignment.AllOrNothing(g, zones, surfOnlyCost, null, null, surfTime, surfDist);
        }

        List<FreightGateway> MakeGateways(double portMult) =>
        [
            new("Port of LA/Long Beach", GatewayKind.Seaport, zPort, 3.0 * portMult),
            new("LAX Airport", GatewayKind.Airport, zLax, 1.0),
            new("Ontario Airport", GatewayKind.Airport, zOnt, 0.30),
            new("I-10 East Portal", GatewayKind.BorderPortal, zI10E, 1.2),
            new("I-15 NE Portal (Cajon)", GatewayKind.BorderPortal, zI15, 1.1),
            new("I-5 North Portal", GatewayKind.BorderPortal, zI5N, 0.9),
            new("I-5 South Portal", GatewayKind.BorderPortal, zI5S, 0.6),
        ];

        int zIndustry = ZoneAt(126.0, 152.0); // City of Industry / UP Intermodal Yard
        List<FreightRailLink> alamedaRail =
        [
            new(zPort, zHobart, ZoneDistM(zPort, zHobart), 55.0),
            new(zHobart, zIndustry, ZoneDistM(zHobart, zIndustry), 55.0),
            new(zIndustry, zOnt, ZoneDistM(zIndustry, zOnt), 55.0),
            new(zOnt, zSbYard, ZoneDistM(zOnt, zSbYard), 55.0),
            new(zSbYard, zI15, ZoneDistM(zSbYard, zI15), 55.0),
            new(zSbYard, zI10E, ZoneDistM(zSbYard, zI10E), 55.0),
            new(zHobart, zI5N, ZoneDistM(zHobart, zI5N), 50.0),
        ];

        (AssignmentResult Ue, FreightResult? Fr, double MeanMin, double CarOwnPct) RunCase(string title, bool enableFreight, double portMult, bool enableRail)
        {
            var ffEdge = new double[g.EdgeCount];
            TrafficAssignment.ComputeEdgeTimes(g, new double[g.EdgeCount], ffEdge, np);
            var carTime = new double[z * z];
            var carDist = new double[z * z];
            var surfTime = new double[z * z];
            var surfDist = new double[z * z];
            TrafficAssignment.AllOrNothing(g, zones, ffEdge, null, null, carTime, carDist);
            ComputeSurfaceOnly(ffEdge, surfTime, surfDist);

            var gws = enableFreight ? MakeGateways(portMult) : new List<FreightGateway>();
            var frLinks = (enableFreight && enableRail) ? alamedaRail : new List<FreightRailLink>();

            var mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp);
            var shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
            var effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
            var eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp);
            var dampedOd = (double[])eq.CommuteOd.Clone();
            var dampedCarArr = MultiMode.ComputeDestCarArrivals(zones, eq.CommuteOd, mm.ModeShares[(int)TravelMode.Car]);
            double[]? dampedPeakPce = null;
            double[]? warmFlow = null;
            AssignmentResult ue = null!;
            FreightResult? fr = null;

            for (int pass = 0; pass < 5; pass++)
            {
                fr = enableFreight ? FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, gws, frLinks, fp) : null;
                var nextPeak = new double[z * z];
                for (int k = 0; k < z * z; k++)
                {
                    double carComm = dampedOd[k] * mm.ModeShares[(int)TravelMode.Car][k];
                    double shopCar = shop.PeakShopOd[k] * (0.15 + 0.85 * mm.ModeShares[(int)TravelMode.Car][k]);
                    double frPce = fr != null ? fr.TotalFreightPceOd[k] : 0.0;
                    nextPeak[k] = carComm * PeakCarVehPerCarCommuter + shopCar + frPce;
                }
                if (dampedPeakPce == null) dampedPeakPce = nextPeak;
                else for (int k = 0; k < z * z; k++) dampedPeakPce[k] = 0.6 * dampedPeakPce[k] + 0.4 * nextPeak[k];

                ue = TrafficAssignment.SolveFrankWolfe(g, zones, dampedPeakPce, np, maxIters: 24, targetRelGap: 0.008, warmEdgeFlow: warmFlow);
                warmFlow = ue.EdgeFlow;
                carTime = ue.OdTimeSec;
                carDist = ue.OdDistMeters;
                ComputeSurfaceOnly(ue.EdgeTimeSec, surfTime, surfDist);
                mm = MultiMode.Compute(zones, carTime, carDist, surfTime, surfDist, urbanLinks, commLinks, hasUrban, hasComm, np, mp, dampedCarArr);
                shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
                effAm = ShoppingModel.CombineAmenity(baseAmenity, shop.ShopAccess, sp.ShopUtilityWeight);
                eq = HousingMarket.SolveWithImpedance(zones, homes, jobs, mm.CompositeImpedance, effAm, hp, warmRent: eq.Rent, warmWage: eq.Wage);
                for (int k = 0; k < dampedOd.Length; k++) dampedOd[k] = 0.6 * dampedOd[k] + 0.4 * eq.CommuteOd[k];
                var nextArr = MultiMode.ComputeDestCarArrivals(zones, eq.CommuteOd, mm.ModeShares[(int)TravelMode.Car]);
                for (int i = 0; i < z; i++) dampedCarArr[i] = 0.6 * dampedCarArr[i] + 0.4 * nextArr[i];
            }
            if (enableFreight) fr = FreightModel.Solve(g, zones, carTime, carDist, np.SurfaceSpeedKmh, gws, frLinks, fp);

            MultiMode.SummarizeModes(mm, zones, eq.CommuteOd, carDist, surfDist);
            double totComm = Math.Max(1.0, mm.ModeTotalCommuters.Sum());
            double meanMin = Enumerable.Range(0, MultiMode.ModeCount).Sum(m => mm.ModeTotalCommuters[m] * mm.ModeMeanMin[m]) / totComm;
            double carOwn = Enumerable.Range(0, z).Sum(i => homes[i] * mm.CarOwnership[i]) / Math.Max(1.0, homes.Sum()) * 100.0;

            // Compute AM Peak Vehicle-km & PCE-km composition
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
            double trkVehKm = fr?.HeavyTruckVmtKm ?? 0;
            double vanVehKm = fr?.LightVanVmtKm ?? 0;
            double airVehKm = fr?.AirportCarVmtKm ?? 0;
            double totVehKm = Math.Max(1.0, commVehKm + shopVehKm + trkVehKm + vanVehKm + airVehKm);
            double totPceKm = Math.Max(1.0, commVehKm + shopVehKm + trkVehKm * fp.HeavyTruckPce + vanVehKm * fp.LightVanPce + airVehKm);

            // Road-tier PCE-km split
            double hwVmt = 0, artVmt = 0, locVmt = 0;
            for (int o = 0; o < z; o++)
                locVmt += dampedPeakPce![o * z + o] * (zones[o].IntraDistanceMeters / 1000.0);
            for (int e = 0; e < g.EdgeCount; e++)
            {
                if (g.Layer[e] == EdgeLayer.ZoneConnector || ue.EdgeFlow[e] <= 0 || !double.IsFinite(ue.EdgeTimeSec[e])) continue;
                double v = ue.EdgeFlow[e] * g.LengthMeters[e] / 1000.0;
                if (g.Layer[e] is EdgeLayer.Highway or EdgeLayer.Connector) hwVmt += v;
                else if (g.Layer[e] == EdgeLayer.MajorArterial) artVmt += v;
                else locVmt += v;
            }
            double totRoad = Math.Max(1.0, hwVmt + artVmt + locVmt);

            Console.WriteLine($"\n--- {title} (RG={ue.RelativeGap:P2}) ---");
            Console.WriteLine($"  Commute={meanMin:F1}m | CarOwn={carOwn:F1}% | CarSh={100 * mm.ModeTotalCommuters[2] / totComm:F1}% | TransitSh={100 * (mm.ModeTotalCommuters[3] + mm.ModeTotalCommuters[4] + mm.ModeTotalCommuters[5]) / totComm:F1}%");
            Console.WriteLine($"  AM Peak Veh-km ({totVehKm / 1e6:F2}M): Commute={100 * commVehKm / totVehKm:F1}% | Shop={100 * shopVehKm / totVehKm:F1}% | HeavyTrk={100 * trkVehKm / totVehKm:F1}% | LightVan={100 * vanVehKm / totVehKm:F1}% | Airport={100 * airVehKm / totVehKm:F1}%");
            Console.WriteLine($"  AM Peak PCE-km ({totPceKm / 1e6:F2}M): Commute={100 * commVehKm / totPceKm:F1}% | Shop={100 * shopVehKm / totPceKm:F1}% | HeavyTrk={100 * trkVehKm * fp.HeavyTruckPce / totPceKm:F1}% | LightVan={100 * vanVehKm * fp.LightVanPce / totPceKm:F1}% | Airport={100 * airVehKm / totPceKm:F1}%");
            Console.WriteLine($"  Road-Tier PCE Split: Highway={100 * hwVmt / totRoad:F1}% | Arterial={100 * artVmt / totRoad:F1}% | Local={100 * locVmt / totRoad:F1}%  (HM-71 Ref: 49.7 / 37.8 / 12.5%)");
            if (fr != null)
            {
                double railSh = 100.0 * fr.HeavyRailTrips / Math.Max(1.0, fr.HeavyRailTrips + fr.HeavyTruckTrips);
                Console.WriteLine($"  Freight Rail Diversion: {railSh:F1}% of heavy containers ({fr.HeavyRailTrips:N0} rail vs {fr.HeavyTruckTrips:N0} truck trips | {fr.HeavyRailTkm / 1e6:F2}M rail-km)");
                Console.Write("  Basin FreightAccess (med=1.0): ");
                for (int b = 0; b < 7; b++)
                {
                    double num = 0, den = 0;
                    for (int i = 0; i < z; i++) if (basins[i] == b) { num += fr.FreightAccess[i] * Math.Max(1.0, ind[i]); den += Math.Max(1.0, ind[i]); }
                    Console.Write($"{basinNames[b]}={num / Math.Max(1.0, den):F2}  ");
                }
                Console.WriteLine();
            }

            // Key corridors including I-710 Port Corridor
            var r710 = MeasureCorridor(g, i710Probe, ue.EdgeFlow, ue.EdgeTimeSec);
            var r405 = MeasureCorridor(g, Probes[1], ue.EdgeFlow, ue.EdgeTimeSec);
            var r10 = MeasureCorridor(g, Probes[5], ue.EdgeFlow, ue.EdgeTimeSec);
            var r91 = MeasureCorridor(g, Probes[6], ue.EdgeFlow, ue.EdgeTimeSec);
            Console.WriteLine($"  Key Corridors (PCE/hr | v/c | spd): I-710 Port={r710.PeakDirFlow:N0} ({r710.PeakVc:F2}, {r710.PeakSpeedKmh:F0}k) | I-405 LAX={r405.PeakDirFlow:N0} ({r405.PeakVc:F2}, {r405.PeakSpeedKmh:F0}k) | I-10 IE={r10.PeakDirFlow:N0} ({r10.PeakVc:F2}, {r10.PeakSpeedKmh:F0}k) | SR-91={r91.PeakDirFlow:N0} ({r91.PeakVc:F2}, {r91.PeakSpeedKmh:F0}k)");
            return (ue, fr, meanMin, carOwn);
        }

        RunCase("0. CONTROL (No Commercial/Freight — Commute + Shop Only)", enableFreight: false, portMult: 0.0, enableRail: false);
        RunCase("1. +COMMERCIAL & FREIGHT (Trucks Only, NO Freight Rail)", enableFreight: true, portMult: 1.0, enableRail: false);
        RunCase("2. +ALAMEDA CORRIDOR & IE FREIGHT RAIL (ON)", enableFreight: true, portMult: 1.0, enableRail: true);
        RunCase("3. COUNTERFACTUAL: PORT EXPANSION (+50% Port Capacity, With Rail)", enableFreight: true, portMult: 1.5, enableRail: true);
        RunCase("4. COUNTERFACTUAL: PORT CLOSED (0% Seaport, Border Portals Only)", enableFreight: true, portMult: 0.0, enableRail: true);
    }

    private static void PrintCorridors(string header, UnifiedGraph g, double[] flow, double[] edgeTimeSec)
    {
        Console.WriteLine($"=== {header} ===");
        Console.WriteLine($"{"Corridor",-40} {"PeakDir",8} {"OppDir",8} {"Lanes",5} {"v/c",5} {"Spd",6}  Real LA 2019 Ref");
        foreach (var probe in Probes)
        {
            var r = MeasureCorridor(g, probe, flow, edgeTimeSec);
            Console.WriteLine($"{probe.Name,-40} {r.PeakDirFlow,8:N0} {r.OppDirFlow,8:N0} {r.Lanes,5:F1} {r.PeakVc,5:F2} {r.PeakSpeedKmh,5:F0}k  {probe.RealRef}");
        }
    }

    private static void CompareCorridorChange(UnifiedGraph g, double[] flowBefore, double[] timeBefore, double[] flowAfter, double[] timeAfter)
    {
        Console.WriteLine($"  {"Corridor",-40} {"Before",8} {"After",8} {"Delta",8} {"Spd",11}");
        foreach (int idx in new[] { 0, 1, 2, 3, 4, 7, 6 })
        {
            var probe = Probes[idx];
            var b = MeasureCorridor(g, probe, flowBefore, timeBefore);
            var a = MeasureCorridor(g, probe, flowAfter, timeAfter);
            Console.WriteLine($"  {probe.Name,-40} {b.PeakDirFlow,8:N0} {a.PeakDirFlow,8:N0} {a.PeakDirFlow - b.PeakDirFlow,+8:N0} {b.PeakSpeedKmh,4:F0}->{a.PeakSpeedKmh,3:F0}km/h");
        }
    }

    private static int NearestZone(Zone[] zones, double xCells, double yCells)
    {
        int best = 0;
        double bestD2 = double.PositiveInfinity;
        for (int i = 0; i < zones.Length; i++)
        {
            double dx = zones[i].CenterXCells - xCells, dy = zones[i].CenterYCells - yCells;
            double d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = i; }
        }
        return best;
    }

    private static double LocalSurfaceFlowInBox(UnifiedGraph g, double[] flow, double hx0, double hy0, double hx1, double hy1)
    {
        double x0 = hx0 * 128, y0 = hy0 * 128, x1 = hx1 * 128, y1 = hy1 * 128;
        double vmt = 0;
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.PorousSurface && g.Layer[e] != EdgeLayer.GapRoad) continue;
            double mx = 0.5 * (g.NodeX[g.From[e]] + g.NodeX[g.To[e]]);
            double my = 0.5 * (g.NodeY[g.From[e]] + g.NodeY[g.To[e]]);
            if (mx >= x0 && mx <= x1 && my >= y0 && my <= y1)
                vmt += flow[e] * g.LengthMeters[e] / 1000.0;
        }
        return vmt;
    }
}
