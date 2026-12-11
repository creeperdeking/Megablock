using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

/// <summary>One cold scenario per process. Persist arrays only after integration.</summary>
public class TrafficStudy
{
    [Fact]
    public void SavedCityStaticBuckets()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1") return;
        var session = ProjectStore.Load(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../data"))).Session;
        var demand = TrafficDemand.Compile(session.City, session.Library);
        var input = PhysicalRunInput.Compile(demand, session.City.Traffic, new PhysicalOptions { LinkOnly = true });
        Assert.Null(input.Failure);
        var volumes = new EdgeVolume[input.LinkCount];
        foreach (var t in input.Tours)
        {
            var outward = input.Routing.Replay(demand.Graph, t.Home, t.Destination, t.Daily);
            var back = input.Routing.Replay(demand.Graph, t.Destination, t.Home, t.Daily);
            Assert.Equal(t.Daily, outward.Arrived, 7);
            Assert.Equal(t.Daily, back.Arrived, 7);
            for (int i = 0; i < volumes.Length; i++)
            {
                if (t.Work)
                {
                    volumes[i].WorkOut += outward.Flow[i];
                    volumes[i].WorkBack += back.Flow[i];
                }
                else
                {
                    volumes[i].ShopOut += outward.Flow[i];
                    volumes[i].ShopBack += back.Flow[i];
                }
            }
        }
        for (int i = 0; i < volumes.Length; i++)
        {
            var expected = demand.Volumes[i];
            Assert.Equal(expected.WorkOut, volumes[i].WorkOut, 5);
            Assert.Equal(expected.WorkBack, volumes[i].WorkBack, 5);
            Assert.Equal(expected.ShopOut, volumes[i].ShopOut, 5);
            Assert.Equal(expected.ShopBack, volumes[i].ShopBack, 5);
        }
    }

    internal const int Bins = TrafficSettings.Steps;

    public sealed record Series(double[] In, double[] Out, double[] End, double[] Queue,
        double[] Time, double[] Arrivals, double[] Storage, double[] Demand);

    internal static string ProjectRoot { get; } = FindProjectRoot();
    internal static string Folder
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("MEGABLOCK_RESULTS");
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Path.GetTempPath(), "traffic-" + Environment.ProcessId)
                : Path.GetFullPath(configured, ProjectRoot);
        }
    }

    [Fact]
    public void ColdRun()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1") return;
        var name = Environment.GetEnvironmentVariable("MEGABLOCK_CASE") ?? "SmallR0";
        var bins = int.Parse(Environment.GetEnvironmentVariable("MEGABLOCK_BINS") ?? "144");
        var id = Environment.GetEnvironmentVariable("MEGABLOCK_ID") ?? Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + "-" + id);
        var small = name.StartsWith("Small", StringComparison.Ordinal);
        var model = small ? name[5..] : name;
        if (model is not ("R0" or "R1" or "R2" or "R3" or "R4" or "R5" or "Matched"
            or "L5" or "L10" or "L15" or "L20" or "L25") || bins is < 1 or > Bins)
            throw new ArgumentException("Unknown traffic benchmark case or horizon.");
        bool link = model.StartsWith('L');
        var warm = link ? CommodityLtmTests.Chain(2, 2) : TrafficTimeTests.Fixture(5, 3600, 900);
        var warmRun = Start(warm, model, 2);
        while (warmRun.Advance()) { }
        Assert.False(warmRun.Finish().Failed);

        var clock = Stopwatch.StartNew();
        var data = Path.Combine(ProjectRoot, "data");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data, "city.json"))));
        var settings = new TrafficSettings();
        TrafficDemandResult demand;
        if (small)
        {
            var parcels = Enumerable.Range(0, 25).Select(i => new TrafficParcel(i % 5 * 256, i / 5 * 256,
                256, 256, i % 2 == 0 ? 400 : 0, i % 2 == 1 ? 400 : 0, i == 12 ? 2000 : 0)).ToArray();
            demand = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
        }
        else
        {
            var session = ProjectStore.Load(data).Session;
            settings = session.City.Traffic;
            demand = TrafficDemand.Compile(session.City, session.Library);
        }
        var demandSeconds = clock.Elapsed.TotalSeconds;
        var (length, cap) = model switch
        {
            "R1" => (100, 7), "R2" => (200, 5), "R3" => (200, 14),
            "R4" => (400, 5), "R5" => (400, 28), _ => (100, 5)
        };
        var options = new PhysicalOptions { LinkOnly = link, Resolution = new CtmResolution {
            CellTargetMeters = length, MaxStepSeconds = cap, MatchLinkTriangle = model == "Matched" } };
        clock.Restart();
        var input = PhysicalRunInput.Compile(demand, settings, options);
        Assert.Null(input.Failure);
        bool captureSteps = id.StartsWith("trace", StringComparison.Ordinal);
        using var stepTrace = captureSteps ? new TrafficStepTrace(input, Folder, name, id) : null;
        var run = Start(input, model, bins, captureSteps, stepTrace?.Links);
        var setup = clock.Elapsed.TotalSeconds;
        var wall = new double[bins];
        var physics = new double[bins];
        var allocations = new long[bins];
        var gcBins = new int[bins];
        var multi = run as MulticommodityLtmRun;
        var histograms = new List<object>();
        bool profile = id.StartsWith("profile", StringComparison.Ordinal);
        var traceSummary = captureSteps ? new StepTrace(input, stepTrace!.Links) : null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var gc = GC.CollectionCount(0);
        clock.Restart();
        var prior = 0d;
        for (var b = 0; b < bins; b++)
        {
            while (run.CompletedBins <= b && run.Advance())
            {
                traceSummary?.Record(run);
                stepTrace?.Record(run);
            }
            wall[b] = clock.Elapsed.TotalSeconds;
            physics[b] = run.PhysicsSeconds - prior;
            prior = run.PhysicsSeconds;
            allocations[b] = GC.GetAllocatedBytesForCurrentThread() - before;
            gcBins[b] = GC.CollectionCount(0) - gc;
            if (profile && multi != null && b is 31 or 47 or 53 or 101 or 143)
                histograms.Add(Histogram(multi, b+1));
            if (run.CompletedBins <= b) break;
        }
        clock.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var collections = GC.CollectionCount(0) - gc;
        var r = run.Finish();
        Assert.False(r.Failed, r.Failure);
        Assert.Equal(bins, r.CompletedBins);
        Assert.InRange(Math.Abs(r.Residual), 0, LinkTolerance.Network(r.Scheduled));
        Assert.InRange(Math.Abs(r.Time.Total.RoadVehicleSeconds - r.RoadTime.Sum()), 0, 1e-4);
        Assert.InRange(Math.Abs(r.Time.Total.QueueVehicleSeconds - r.Time.BySource.Sum(s => s.QueueVehicleSeconds)), 0, 1e-4);
        Assert.InRange(Math.Abs(r.Arrivals - r.BinArrivals.Sum()), 0, LinkTolerance.Network(r.Scheduled));
        var weights = demand.Volumes.Select(v => v.WorkOut + v.ShopOut).ToArray();
        var series = new Series(r.Admitted, r.Discharge, r.EndStock, r.EndQueueByLink, r.RoadTime, r.BinArrivals, r.Storage, weights);
        var info = new {
            name, bins, hash, blocks = demand.Blocks.Length, junctions = demand.Junctions.Length,
            tours = input.Tours.Length, input.ServedVehicles, input.Unserviceable, input.PolicyRejected,
            input.LinkCount, input.LinkSlots, input.TransitionCount, r.CellCount, r.StepSeconds,
            demandSeconds, input.SetupSeconds, setup, elapsed = clock.Elapsed.TotalSeconds, r.PhysicsSeconds,
            r.ScheduleSeconds, allocated, collections, workingSet = Process.GetCurrentProcess().PeakWorkingSet64,
            r.EstimatedBytes, r.PeakLiveSlots, r.CommodityVisits, r.TransitionApplies, r.NodeRequests,
            r.Scheduled, r.Arrivals, r.Road, r.Queued, r.Roundoff, r.Residual, r.MaxResidual, r.FallbackSteps,
            r.Time.Direct, r.Time.QueueCleanup, r.Time.SourceAdmitted, r.Time.Total,
            admitted = r.Admitted.Sum(), discharged = r.Discharge.Sum(), peakQueue = r.Time.PeakQueue.Max(),
            wall, physics, allocations, gcBins, r.LiveAtBin, r.Time.Bins, r.Time.EndQueue, r.Time.EndRoad, r.Time.PeakQueue,
            multi?.Grid.ShortestLink, multi?.Guards, multi?.MaxExcess, multi?.MaxEligibilityError, multi?.Reconciliations,
            multi?.MaxKeyResidual, multi?.PeakPending, multi?.PeakEligible, multi?.JunctionEvaluations,
            multi?.HistoryBytes, multi?.CalendarBytes, multi?.Work, histograms,
            multi?.OfferedByKey, multi?.HeldByKey, r.ArrivalsByKey, trace = traceSummary,
            lastRequests = traceSummary != null && multi != null
                ? multi.Requests.ToArray().Select(q => new { q.Index, q.From, q.To, q.Group, q.Demand, q.Provisional, q.Amount })
                : null
        };
        using (var stream = File.Open(path + ".json", FileMode.CreateNew))
            JsonSerializer.Serialize(stream, info);
        if (id.EndsWith("1", StringComparison.Ordinal))
        {
            using var stream = File.Open(path + ".gz", FileMode.CreateNew);
            using var zip = new GZipStream(stream, CompressionLevel.Fastest);
            JsonSerializer.Serialize(zip, series);
        }
    }

    // Diagnostic runs only. Keep the two solvers on their own physical step clocks.
    private sealed class StepTrace(PhysicalRunInput input, IReadOnlySet<int> links)
    {
        private int _step;
        public double[] First { get; } = new double[input.LinkCount];
        public double[] Last { get; } = new double[input.LinkCount];
        public double[] Peak { get; } = new double[input.LinkCount];
        public double[] Requested { get; } = new double[input.LinkCount * 3];
        public double[] AfterSignal { get; } = new double[input.LinkCount * 3];
        public double[] Granted { get; } = new double[input.LinkCount * 3];

        public void Record(IOutboundRun run)
        {
            var link = run as MulticommodityLtmRun;
            double time = ++_step * (link?.Grid.StepSeconds ?? input.StepSeconds);
            if (time <= 4 * 3600d) return;
            foreach (int i in links)
            {
                double stock = 0, capacity;
                if (link != null)
                {
                    stock = link.Boundaries.A[i] - link.Boundaries.B[i];
                    capacity = link.Boundaries.Links[i].Storage;
                }
                else
                {
                    for (int j = 0; j < input.LinkCells[i]; j++)
                        stock += ((AggregateRun)run).Cell(input.LinkFirst[i] + j);
                    capacity = input.Storage[i];
                }
                Peak[i] = Math.Max(Peak[i], stock);
                if (capacity <= 0 || stock < capacity * 0.5) continue;
                if (First[i] == 0) First[i] = time;
                Last[i] = time;
            }
            if (link == null) return;
            link.TraceRequests(request =>
            {
                if (request.FromLink < 0 || !links.Contains(request.FromLink)) return;
                int group = 3 * request.FromLink + request.Group;
                Requested[group] += request.BeforeSignal;
                AfterSignal[group] += request.AfterSignal;
                Granted[group] += request.Actual;
            });
        }
    }

    private static IOutboundRun Start(PhysicalRunInput input, string model, int bins,
        bool diagnosticTrace = false, IReadOnlySet<int>? diagnosticLinks = null)
    {
        if (input.LinkOnly)
            return new MulticommodityLtmRun(input, new LtmOptions { Bins = bins, StepCap = int.Parse(model[1..]),
                DiagnosticTrace = diagnosticTrace, DiagnosticLinks = diagnosticLinks });
        return AggregateRun.Start(input, bins, recordDetail: diagnosticTrace, traceLinks: diagnosticLinks);
    }

    private static object Histogram(MulticommodityLtmRun run, int bin)
    {
        double[] limits = [1e-12, 1e-9, 1e-6, 1e-4, 0.001, 0.01, 0.1, 1, 10, double.MaxValue];
        var pending = new int[limits.Length];
        var mass = new double[limits.Length];
        var eligible = new int[limits.Length];
        var ready = new double[limits.Length];
        int Band(double a)
        {
            int i = 0;
            while (a > limits[i]) i++;
            return i;
        }
        run.VisitPending((_, a) => { int i = Band(a); pending[i]++; mass[i] += a; });
        foreach (var a in run.Eligible)
        {
            if (a == 0) continue;
            int i = Band(a);
            eligible[i]++;
            ready[i] += a;
        }
        return new { bin, limits, pending, mass, eligible, ready };
    }

    private static string FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Megablock.csproj"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not find Megablock.csproj above the test assembly.");
    }
}
