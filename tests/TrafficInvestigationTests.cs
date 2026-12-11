using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>Frozen inputs and small, scoped city topology artifacts for the 7D investigation.</summary>
public sealed class TrafficInvestigationTests
{
    private static readonly int[] FocalLinks = [1771, 573, 1516, 636, 174, 74, 110];

    [Fact]
    public void G1_Pockets_have_finite_lane_storage_and_spill_back_through_the_trunk()
    {
        var results = new List<object>();
        foreach (int pocketLength in new[] { 48, 96, 192 })
        {
            var points = new[] { (0d, 0d), (1d, 0d), (1d, 1d), (2d, 0d),
                (1d, 2d), (0d, 1d), (2d, 1d) };
            var roads = new[] {
                (0, 1, 384d - pocketLength, 50d / 3.6d, 3600d),
                (1, 2, (double)pocketLength, 50d / 3.6d, 1800d),
                (1, 3, (double)pocketLength, 50d / 3.6d, 3600d),
                (4, 2, 100d, 50d / 3.6d, 3600d),
                (5, 2, 100d, 50d / 3.6d, 3600d),
                (6, 2, 100d, 50d / 3.6d, 3600d),
            };
            var graph = BoulevardGraph.FromDirected(points, roads,
                new[] { (0, 0), (1, 2), (2, 3) }, 3, 10, 30);
            var settings = new TrafficSettings();
            var parcels = Enumerable.Range(0, 3)
                .Select(i => new TrafficParcel(i, 0, 1, 1, 0, 0, 0)).ToArray();
            var demand = TrafficDemand.Solve(graph, parcels, settings);
            var greens = Enumerable.Range(0, 6).Select(bin => new GreenPatch(1, bin, 0,
                bin == 0 ? 1.1e-8 : 1d)).ToArray();
            var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions {
                Offers = [new ExogenousOffer(0, 1, true, false, 0, 960),
                    new ExogenousOffer(0, 2, true, false, 0, 240)],
                Greens = greens,
                LaneCountByLink = [2, 1, 2, 2, 2, 2],
                Resolution = new CtmResolution { CellTargetMeters = 24, MaxStepSeconds = 1.25,
                    MatchLinkTriangle = true }
            });
            Assert.Null(input.Failure);

            var expectedTrunk = 0.28 * (384 - pocketLength);
            var expectedThrough = 0.28 * pocketLength;
            var expectedPocket = 0.14 * pocketLength;
            Near(expectedTrunk, input.Storage[0]);
            Near(expectedPocket, input.Storage[1]);
            Near(expectedThrough, input.Storage[2]);
            var corridorStorage = input.Storage.Take(3).Sum();
            Near(107.52 + expectedPocket, corridorStorage);
            Near(1d, input.Cells[input.LinkFirst[0]].Geometry.Capacity);
            Near(0.5d, input.Cells[input.LinkFirst[1]].Geometry.Capacity);
            Near(1d, input.Cells[input.LinkFirst[2]].Geometry.Capacity);
            Near(384d, roads[0].Item3 + roads[1].Item3);
            Near(384d, roads[0].Item3 + roads[2].Item3);

            var peak = new double[input.LinkCount];
            var run = AggregateRun.Start(input, maxBins: 6);
            while (run.Advance())
                for (int link = 0; link < input.LinkCount; link++)
                {
                    double stock = 0;
                    for (int cell = 0; cell < input.LinkCells[link]; cell++)
                        stock += run.Cell(input.LinkFirst[link] + cell);
                    peak[link] = Math.Max(peak[link], stock);
                }
            var report = run.Finish();
            Assert.False(report.Failed, report.Failure);
            Assert.InRange(Math.Abs(report.Residual), 0, 1e-6);
            Assert.InRange(peak[1], expectedPocket * 0.95, expectedPocket + 1e-7);
            Assert.True(peak[0] > expectedTrunk * 0.25, $"The {pocketLength} m pocket did not back up into its trunk.");
            Assert.True(report.Arrivals > 1199.999, "The reopened pocket and independent through branch must drain the offered mass.");
            Assert.InRange(report.Queued, 0, 1e-6);
            Assert.InRange(report.Road, 0, 1e-6);
            var leftOutByBin = Enumerable.Range(0, 6).Select(bin => report.DischargeOf(1, bin)).ToArray();
            Assert.True(leftOutByBin[1] > leftOutByBin[0], "Reopening the left movement must increase discharge.");
            results.Add(new { pocketLengthMeters = pocketLength, trunkStorage = input.Storage[0],
                throughStorage = input.Storage[2], pocketStorage = input.Storage[1],
                totalStorage = corridorStorage, trunkCapacity = 1d, throughCapacity = 1d,
                pocketCapacity = 0.5d, stepSeconds = report.StepSeconds, peakStockByLink = peak,
                leftDischargeByBin = leftOutByBin, heldExternalVehicles = report.Queued,
                arrivals = report.Arrivals, residual = report.Residual });
        }

        var output = Environment.GetEnvironmentVariable("MEGABLOCK_FIXTURE_RESULTS");
        if (!string.IsNullOrWhiteSpace(output))
        {
            var path = Path.GetFullPath(output, TrafficStudy.ProjectRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new { schema = "stage-7d-g1-pocket-v1", results }, Options));
        }
    }

    [Fact]
    public void DiagnosticObserversPreserveFrozenCtmAndLtmSeries()
    {
        static AggregateReport Complete(IOutboundRun run)
        {
            while (run.Advance()) { }
            return run.Finish();
        }

        var ctmInput = TrafficTimeTests.Fixture(5, 3600, 900);
        var ctmClean = Complete(AggregateRun.Start(ctmInput, maxBins: 2));
        var ctmTrace = Complete(AggregateRun.Start(ctmInput, maxBins: 2, recordDetail: true));

        var ltmInput = CommodityLtmTests.Chain(2, 2);
        var ltmClean = Complete(new MulticommodityLtmRun(ltmInput, new LtmOptions { Bins = 2, StepCap = 2 }));
        var ltmTrace = Complete(new MulticommodityLtmRun(ltmInput,
            new LtmOptions { Bins = 2, StepCap = 2, DiagnosticTrace = true }));

        static void SameSeries(AggregateReport clean, AggregateReport traced)
        {
            Assert.False(clean.Failed, clean.Failure);
            Assert.False(traced.Failed, traced.Failure);
            Assert.Equal(clean.Admitted, traced.Admitted);
            Assert.Equal(clean.Discharge, traced.Discharge);
            Assert.Equal(clean.EndStock, traced.EndStock);
            Assert.Equal(clean.EndQueueByLink, traced.EndQueueByLink);
            Assert.Equal(clean.RoadTime, traced.RoadTime);
            Assert.Equal(clean.BinArrivals, traced.BinArrivals);
            Assert.Equal(clean.Arrivals, traced.Arrivals);
            Assert.Equal(clean.Queued, traced.Queued);
            Assert.Equal(clean.Road, traced.Road);
            Assert.Equal(clean.Residual, traced.Residual);
        }

        SameSeries(ctmClean, ctmTrace);
        SameSeries(ltmClean, ltmTrace);
    }

    [Fact]
    public void RefinedCtmCandidates_keep_the_same_geometry_and_conserve_a_bottleneck()
    {
        var points = new[] { (0d, 0d), (1d, 0d), (2d, 0d) };
        var roads = new[] { (0, 1, 384d, 50d / 3.6d, 3600d),
            (1, 2, 384d, 50d / 3.6d, 1800d) };
        var graph = BoulevardGraph.FromDirected(points, roads, new[] { (0, 0), (1, 2) }, 2, 10, 30);
        var settings = new TrafficSettings();
        var parcels = Enumerable.Range(0, 2).Select(i => new TrafficParcel(i, 0, 1, 1, 0, 0, 0)).ToArray();
        var demand = TrafficDemand.Solve(graph, parcels, settings);
        var candidates = new[] {
            (name: "C4a", cell: 96d, cap: 5d, expectedCells: 4),
            (name: "C4b", cell: 96d, cap: 2.5d, expectedCells: 4),
            (name: "C4c", cell: 96d, cap: 1.25d, expectedCells: 4),
            (name: "C8b", cell: 48d, cap: 2.5d, expectedCells: 8),
            (name: "C8c", cell: 48d, cap: 1.25d, expectedCells: 8),
            (name: "C16c", cell: 24d, cap: 1.25d, expectedCells: 16),
        };
        var results = new List<object>();
        foreach (var candidate in candidates)
        {
            var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions {
                Offers = [new ExogenousOffer(0, 1, true, false, 0, 1200)],
                LaneCountByLink = [2, 1],
                Resolution = new CtmResolution { CellTargetMeters = candidate.cell,
                    MaxStepSeconds = candidate.cap, MatchLinkTriangle = true }
            });
            Assert.Null(input.Failure);
            Assert.Equal(candidate.expectedCells, input.LinkCells[0]);
            Assert.Equal(candidate.expectedCells, input.LinkCells[1]);
            Near(107.52, input.Storage[0]);
            Near(53.76, input.Storage[1]);

            var peak = new double[input.LinkCount];
            var run = AggregateRun.Start(input, maxBins: 1);
            while (run.Advance())
                for (int link = 0; link < input.LinkCount; link++)
                {
                    double stock = 0;
                    for (int cell = 0; cell < input.LinkCells[link]; cell++)
                        stock += run.Cell(input.LinkFirst[link] + cell);
                    peak[link] = Math.Max(peak[link], stock);
                }
            var report = run.Finish();
            Assert.False(report.Failed, report.Failure);
            Assert.InRange(Math.Abs(report.Residual), 0, 1e-6);
            Assert.InRange(peak[0], 0, input.Storage[0] + 1e-7);
            Assert.InRange(peak[1], 0, input.Storage[1] + 1e-7);
            results.Add(new { candidate.name, candidate.expectedCells, requestedStepCap = candidate.cap,
                actualStepSeconds = report.StepSeconds, cellsPerLink = new[] { input.LinkCells[0], input.LinkCells[1] },
                cellLengthsMeters = input.Cells.Skip(input.LinkFirst[0]).Take(input.LinkCells[0])
                    .Select(cell => cell.Geometry.Length).ToArray(),
                storageByLink = input.Storage, peakStockByLink = peak,
                arrivals = report.Arrivals, roadInventory = report.Road, heldExternal = report.Queued,
                roadVehicleSeconds = report.Time.Total.RoadVehicleSeconds,
                correctedQueueVehicleSeconds = report.Time.Total.QueueVehicleSeconds,
                residual = report.Residual });
        }

        var output = Environment.GetEnvironmentVariable("MEGABLOCK_REFINEMENT_RESULTS");
        if (!string.IsNullOrWhiteSpace(output))
        {
            var path = Path.GetFullPath(output, TrafficStudy.ProjectRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new { schema = "stage-7d-ctm-refinement-v1", results }, Options));
        }
    }

    [Fact]
    public void Controlled_blocked_head_replay_separates_mixing_from_strict_fifo()
    {
        // F02: separate admission cohorts, one shared movement, both exits open.
        var f02 = StrictFifoGrants([new[] { 5d, 0d }, new[] { 0d, 5d }],
            [0, 0], [0, 0], 5, [5], [5]);
        Near(5, f02[0]);
        Near(0, f02[1]);
        var f02Mixed = ProportionalGrants([5, 5], [0, 0], [0, 0], 5, [5], [5]);
        Near(2.5, f02Mixed[0]);
        Near(2.5, f02Mixed[1]);

        // F03: A is the chronological head and its branch is closed; B's is open.
        var f03 = StrictFifoGrants([new[] { 5d, 0d }, new[] { 0d, 5d }],
            [0, 1], [0, 1], 5, [0, 5], [0, 5]);
        Near(0, f03[0]);
        Near(0, f03[1]);
        var f03MovementSeparated = ProportionalGrants([5, 5], [0, 1], [0, 1], 5, [0, 5], [0, 5]);
        Near(0, f03MovementSeparated[0]);
        Near(2.5, f03MovementSeparated[1]);

        // A simultaneous mixed head remains blocked independent of label order.
        var mixedHead = StrictFifoGrants([new[] { 5d, 5d }], [0, 1], [0, 1], 5, [0, 5], [0, 5]);
        var reversedHead = StrictFifoGrants([new[] { 5d, 5d }], [1, 0], [1, 0], 5, [5, 0], [5, 0]);
        Assert.Equal(mixedHead.Sum(), reversedHead.Sum(), 12);
        Near(0, mixedHead.Sum());

        // Replay the same staged labels in the actual mixed LTM with crossed boundary service.
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (1d, 1d) },
            new[] { (0, 1, 100d, 50d / 3.6d, 3600d), (1, 2, 100d, 50d / 3.6d, 3600d),
                (1, 3, 100d, 50d / 3.6d, 3600d) },
            new[] { (0, 0), (1, 2), (2, 3) }, 3, 10, 30);
        var parcels = Enumerable.Range(0, 3).Select(i => new TrafficParcel(i, 0, 1, 1, 0, 0, 0)).ToArray();
        var offers = new[] { new ExogenousOffer(0, 1, true, false, 0, 5),
            new ExogenousOffer(0, 2, true, false, 0, 5) };
        var input = CommodityLtmTests.Compile(graph, offers);
        var rates = new RatePiece[input.Queues.Length][];
        for (int q = 0; q < input.Queues.Length; q++)
            rates[q] = input.Queues[q].Destination == 1
                ? [CommodityLtmTests.Rate(0, 5, 1)]
                : input.Queues[q].Destination == 2
                    ? [CommodityLtmTests.Rate(5, 10, 1)]
                    : Array.Empty<RatePiece>();
        var ltm = new MulticommodityLtmRun(input, new LtmOptions {
            Bins = 1, CheckEveryStep = true, SourceRates = rates,
            Service = [new BoundaryService(0, 1, [CommodityLtmTests.Rate(0, 50, 0)]),
                new BoundaryService(0, 2, [CommodityLtmTests.Rate(0, 30, 0)])]
        });
        double mixedA = 0, mixedB = 0;
        int step = 0;
        double h = ltm.Grid.StepSeconds;
        while (ltm.Advance())
        {
            double t0 = step * h;
            double t1 = (step + 1) * h;
            if (t0 >= 30 - 1e-9 && t1 <= 35 + 1e-9)
            {
                mixedA += ltm.Boundaries.Enter[1];
                mixedB += ltm.Boundaries.Enter[2];
            }
            step++;
        }
        var report = ltm.Finish();
        Assert.False(report.Failed, report.Failure);
        Near(0, mixedA);
        Near(2.5, mixedB, 1e-7);
        Near(10, report.Arrivals, 1e-6);
        Assert.InRange(Math.Abs(report.Residual), 0, 1e-7);

        var output = Environment.GetEnvironmentVariable("MEGABLOCK_CONTROLLED_RESULTS");
        if (!string.IsNullOrWhiteSpace(output))
        {
            var path = Path.GetFullPath(output, TrafficStudy.ProjectRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new {
                schema = "stage-7d-controlled-replay-v1",
                F02 = new { proportionalMix = f02Mixed, strictFifo = f02, totalDischarge = 5 },
                F03 = new { proportionalMixActualLtm = new[] { mixedA, mixedB },
                    strictFifo = f03, movementSeparated = f03MovementSeparated,
                    simultaneousMixedHeadFifoTotal = mixedHead.Sum(),
                    reversedLabelOrderFifoTotal = reversedHead.Sum(),
                    recoveredArrivals = report.Arrivals, residual = report.Residual,
                    actualStepSeconds = h }
            }, Options));
        }
    }

    private static double[] StrictFifoGrants(IReadOnlyList<double[]> cohorts, int[] groupByLabel,
        int[] receiverByLabel, double sending, double[] service, double[] receiving)
    {
        var grants = new double[groupByLabel.Length];
        var serviceLeft = (double[])service.Clone();
        var receivingLeft = (double[])receiving.Clone();
        double sendingLeft = sending;
        foreach (var cohort in cohorts)
        {
            var total = cohort.Sum();
            if (total <= 1e-12 || sendingLeft <= 1e-12) continue;
            var requestTotal = Math.Min(total, sendingLeft);
            var requests = cohort.Select(stock => stock * requestTotal / total).ToArray();
            var byGroup = new double[serviceLeft.Length];
            var byReceiver = new double[receivingLeft.Length];
            for (int i = 0; i < requests.Length; i++)
            {
                byGroup[groupByLabel[i]] += requests[i];
                byReceiver[receiverByLabel[i]] += requests[i];
            }
            double fraction = 1;
            for (int i = 0; i < byGroup.Length; i++)
                if (byGroup[i] > 0) fraction = Math.Min(fraction, serviceLeft[i] / byGroup[i]);
            for (int i = 0; i < byReceiver.Length; i++)
                if (byReceiver[i] > 0) fraction = Math.Min(fraction, receivingLeft[i] / byReceiver[i]);
            fraction = Math.Clamp(fraction, 0, 1);
            for (int i = 0; i < requests.Length; i++)
            {
                var grant = requests[i] * fraction;
                grants[i] += grant;
                serviceLeft[groupByLabel[i]] -= grant;
                receivingLeft[receiverByLabel[i]] -= grant;
                sendingLeft -= grant;
            }
            if (cohort.Where((stock, i) => stock - requests[i] * fraction > 1e-12).Any()) break;
        }
        return grants;
    }

    private static double[] ProportionalGrants(double[] stocks, int[] groupByLabel,
        int[] receiverByLabel, double sending, double[] service, double[] receiving)
    {
        var total = stocks.Sum();
        var requested = stocks.Select(stock => total > 0 ? stock * Math.Min(1, sending / total) : 0).ToArray();
        var byGroup = new double[service.Length];
        for (int i = 0; i < requested.Length; i++) byGroup[groupByLabel[i]] += requested[i];
        for (int i = 0; i < requested.Length; i++)
            if (byGroup[groupByLabel[i]] > 0)
                requested[i] *= Math.Min(1, service[groupByLabel[i]] / byGroup[groupByLabel[i]]);
        var byReceiver = new double[receiving.Length];
        for (int i = 0; i < requested.Length; i++) byReceiver[receiverByLabel[i]] += requested[i];
        for (int i = 0; i < requested.Length; i++)
            if (byReceiver[receiverByLabel[i]] > 0)
                requested[i] *= Math.Min(1, receiving[receiverByLabel[i]] / byReceiver[receiverByLabel[i]]);
        return requested;
    }

    [Fact]
    public void WriteFrozenManifestAndSiteTopology()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_INVESTIGATION") != "1") return;
        var root = TrafficStudy.ProjectRoot;
        var data = Path.Combine(root, "data");
        var configuredOutput = Environment.GetEnvironmentVariable("MEGABLOCK_INVESTIGATION_DIR")
            ?? Path.Combine(root, ".godot", "study-7d-investigation-ed77af7");
        var output = Path.GetFullPath(configuredOutput, root);
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "dotnet-sdk-version.txt"), DotnetInfo(root), new UTF8Encoding(false));
        var session = ProjectStore.Load(data).Session;
        var demand = TrafficDemand.Compile(session.City, session.Library);
        var input = PhysicalRunInput.Compile(demand, session.City.Traffic);
        Assert.Null(input.Failure);
        Assert.Equal(1792, input.LinkCount);

        var graph = demand.Graph;
        var junctionByNode = demand.Junctions.Select((junction, index) => (junction.Node, index))
            .ToDictionary(item => item.Node, item => item.index);
        var inputHashes = Directory.EnumerateFiles(data).Order(StringComparer.Ordinal)
            .Select(path => new { path = Path.GetRelativePath(root, path).Replace('\\', '/'), sha256 = Hash(path) })
            .ToArray();
        var codeFiles = Directory.EnumerateFiles(Path.Combine(root, "src", "Model"), "*.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "Io"), "*.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "tools", "traffic"), "*.py"))
            .Order(StringComparer.Ordinal)
            .Select(path => new { path = Path.GetRelativePath(root, path).Replace('\\', '/'), sha256 = Hash(path) })
            .ToArray();
        var geometry = new { graph.Nodes, graph.Links, graph.Gates };
        var schedule = new {
            settings = session.City.Traffic,
            demand.Volumes,
            queueRates = input.QueueRates.Select(bin => bin.Select(rate =>
                new { queue = rate.Queue, rate = rate.PerSecond }).ToArray()).ToArray(),
            directRates = input.DirectRates.Select(bin => bin.Select(rate =>
                new { destination = rate.Destination, purpose = rate.Purpose, leg = rate.Leg, rate = rate.PerSecond }).ToArray()).ToArray(),
            left = input.LeftGreen,
            through = input.ThroughGreen
        };
        var currentCommit = Git(root, "rev-parse HEAD").Trim();
        var status = Git(root, "status --porcelain=v1");

        var manifest = new {
            schema = "megablock-traffic-investigation-v1",
            commit = currentCommit,
            workingTree = string.IsNullOrWhiteSpace(status) ? "clean" : "dirty",
            workingTreeStatus = status,
            cityName = "Uniform zoning",
            inputHashes,
            geometrySha256 = Hash(JsonSerializer.SerializeToUtf8Bytes(geometry, Options)),
            staticAssignmentAndSignalScheduleSha256 = Hash(JsonSerializer.SerializeToUtf8Bytes(schedule, Options)),
            compiler = new { sdk = DotnetInfo(root).Trim(), runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription },
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            cpuLogicalProcessors = Environment.ProcessorCount,
            cpuIdentifier = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
            memoryBytesAvailableToRuntime = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            build = new { configuration = "Release",
                appCommand = "dotnet build Megablock.csproj --nologo -v q",
                testProject = "tests/Megablock.Tests.csproj",
                testCommand = "dotnet test tests/Megablock.Tests.csproj -c Release",
                testResult = "See the dated investigation report for the runner and observed test count." },
            cleanReferenceCases = new[] { "R0Frozen", "MatchedFrozen", "L5Frozen", "L20Frozen" },
            city = new { blocks = demand.Blocks.Length, nodes = graph.Nodes.Length,
                junctions = demand.Junctions.Length, signalizedJunctions = demand.Junctions.Length, links = input.LinkCount,
                tours = input.Tours.Length, slots = input.LinkSlots, transitions = input.TransitionCount,
                servedVehicles = input.ServedVehicles, unserviceable = input.Unserviceable,
                policyRejected = input.PolicyRejected },
            model = new {
                ctmFundamentalDiagram = "Matched triangular",
                ctmCleanupVehicles = RoadFlow.RoundoffCutoff,
                ltmPositiveCleanupVehicles = 0,
                networkResidualTolerance = "max(1e-7, 1e-10 * scheduled offers)",
                perLinkLtmTolerance = "max(1e-9, 32 binary64 epsilons * cumulative scale)",
                timeAccounting = "TrafficTime trapezoidal endpoint integrals; raw and held-end fields retained",
                timeAccountingVersion = "TrafficTimeAccounting-v1",
                bins = 144, binSeconds = RoadFlow.BinSeconds,
                matchedCtmCellsPerTypicalLink = 4, matchedCtmRequestedStepSeconds = 5,
                ltmStepSeconds = new[] { 5, 20 },
                standardLink = new { lengthMeters = 384, lanes = 2, freeSpeedMps = 50d / 3.6,
                    capacityVehiclesPerSecond = 1d, jamDensityVehiclesPerMeter = 0.28,
                    storageVehicles = 107.52, backwardWaveMps = 4.8076923076923075,
                    forwardDelaySeconds = 27.648, backwardDelaySeconds = 79.872 },
                frozenInputStartsAtMidnight = true, horizonBins = 72,
                traceWindowSeconds = new { start = 4 * 3600, end = 12 * 3600, stepSeconds = 5 }
            },
            outputFormatVersion = new { citySeries = "traffic-study-series-v1", trace = "jsonl-gzip-v1", manifest = "megablock-traffic-investigation-v1" },
            codeHashes = codeFiles,
            benchmarkEnvironment = new { configuration = "Release", MEGABLOCK_BENCH = "1",
                MEGABLOCK_CASE = "Matched or L5", MEGABLOCK_BINS = "72",
                cleanId = "clean-1", traceId = "trace-21",
                resultsFolder = ".godot/study-7d-investigation-ed77af7/replays",
                traceStartsAtHour = 4, traceEndsAtHour = 12 },
            sourceDataRoot = "data/"
        };
        Write("manifest.json", manifest);
        Write("geometry.json", geometry);

        var csv = new StringBuilder("linkId,fromNode,toNode,fromX,fromY,toX,toY,lengthM,freeFlowSeconds,capacityVehPerHour,storageVeh,waveMPerS,roadId,oppositeLink,startAccessBlocks,endAccessBlocks,fromJunction,toJunction\n");
        foreach (var (link, id) in graph.Links.Select((link, id) => (link, id)))
        {
            var from = graph.Nodes[link.From];
            var to = graph.Nodes[link.To];
            var diagram = link.CapacityPerHour <= 0
                ? LinkDiagram.ClosedLink(link.LengthMeters)
                : LinkDiagram.Capped(link.LengthMeters,
                    link.LengthMeters / link.TimeSeconds, RoadFlow.WaveSpeed,
                    RoadFlow.ThroughLanes * RoadFlow.JamDensityPerLane, link.CapacityPerHour / 3600d);
            csv.Append(id).Append(',').Append(link.From).Append(',').Append(link.To).Append(',')
                .Append(from.XCells.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(from.YCells.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(to.XCells.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(to.YCells.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(link.LengthMeters.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(link.TimeSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(link.CapacityPerHour.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(diagram.Storage.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(diagram.WaveSpeed.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(link.RoadId).Append(',').Append(link.Opposite).Append(',')
                .Append(string.Join('|', AccessBlocks(link.From))).Append(',')
                .Append(string.Join('|', AccessBlocks(link.To))).Append(',')
                .Append(junctionByNode.GetValueOrDefault(link.From, -1)).Append(',')
                .Append(junctionByNode.GetValueOrDefault(link.To, -1)).AppendLine();
        }
        File.WriteAllText(Path.Combine(output, "links.csv"), csv.ToString(), new UTF8Encoding(false));

        int[] selected = [..FocalLinks, 1776]; // Negative control selected from the fixed rule in the report.
        var sites = selected.Select(id => {
            if ((uint)id >= (uint)input.LinkCount) throw new InvalidOperationException($"Unknown link {id}.");
            var road = graph.Links[id];
            var nodes = new HashSet<int> { road.From, road.To };
            var links = new HashSet<int> { id };
            foreach (var node in nodes.ToArray()) {
                links.UnionWith(graph.Incoming[node]);
                links.UnionWith(graph.Outgoing[node]);
            }
            var sourceGates = graph.Gates.Select((gate, block) => (gate, block))
                .Where(x => x.gate.AccessNodes.Contains(road.From) || x.gate.AccessNodes.Contains(road.To))
                .Select(x => new { block = x.block, accessNodes = x.gate.AccessNodes }).ToArray();
            var roadId = id;
            var assigned = new { workOut = demand.Volumes[roadId].WorkOut,
                workBack = demand.Volumes[roadId].WorkBack, shopOut = demand.Volumes[roadId].ShopOut,
                shopBack = demand.Volumes[roadId].ShopBack };
            return new { linkId = id, fromNode = road.From, toNode = road.To, nodes = nodes.Order().ToArray(),
                oneJunctionNeighborhoodLinks = links.Order().ToArray(), assigned, sourceGates };
        }).ToArray();
        var junctionDetails = demand.Junctions.Select((junction, id) => new {
            junctionId = id,
            node = junction.Node,
            incoming = junction.Approaches.Select(approach => new { approach.IncomingLink,
                approach.Heading,
                movements = approach.Movements.Select(m => new { m.ToLink, kind = m.Kind.ToString(),
                    m.Daily.WorkOut, m.Daily.WorkBack, m.Daily.ShopOut, m.Daily.ShopBack }).ToArray() }).ToArray()
        }).ToArray();
        Write("sites.json", new { focalLinks = FocalLinks,
            control = new { rule = "Among top-decile outbound-demand links, minimize maximum 144-bin inventory difference, requiring >=5 vehicles in both runs; tie by link ID.", selected = 1776 },
            sites, junctions = junctionDetails });
        Write("reference-files.json", new { cleanCityStudy = "../study/", originalStudyArchive = "../traffic-7B-7C-7D-ed77af7.zip",
            note = "Prior clean reference outputs and separate instrumented traces; city hash checked against manifest." });

        int[] AccessBlocks(int node) => graph.Gates.Select((gate, block) => (gate, block))
            .Where(item => item.gate.AccessNodes.Contains(node)).Select(item => item.block).ToArray();
        void Write(string name, object value) => File.WriteAllText(Path.Combine(output, name),
            JsonSerializer.Serialize(value, Options), new UTF8Encoding(false));
    }

    private static string Hash(string path) => Hash(File.ReadAllBytes(path));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static void Near(double expected, double actual, double tolerance = 1e-9) =>
        Assert.InRange(Math.Abs(expected - actual), 0, tolerance);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, IncludeFields = true };
    private static string Git(string root, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Could not start git.");
        var result = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(process.StandardError.ReadToEnd());
        return result;
    }

    private static string DotnetInfo(string root)
    {
        using var process = Process.Start(new ProcessStartInfo("C:\\Program Files\\dotnet\\dotnet.exe", "--version") {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Could not start dotnet --info.");
        var result = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(process.StandardError.ReadToEnd());
        return result;
    }
}
