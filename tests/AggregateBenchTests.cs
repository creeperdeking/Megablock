using System.Diagnostics;
using Xunit;
using System.Runtime.InteropServices;
using System.Text;

namespace Megablock.Tests;

public class AggregateBenchTests
{
    [Fact]
    public void Five_by_five_outbound_day()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        Warm();
        var settings = new TrafficSettings();
        var parcels = new TrafficParcel[25];
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 5; x++)
            {
                var homes = (x + y) % 2 == 0 ? 400d : 0d;
                var jobs = (x + y) % 2 == 1 ? 400d : 0d;
                var shops = x == 2 && y == 2 ? 2000d : 0d;
                parcels[y * 5 + x] = new TrafficParcel(x * 256, y * 256, 256, 256, homes, jobs, shops);
            }
        }

        var demand = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
        var input = PhysicalRunInput.Compile(demand, settings);
        var note = new StringBuilder();
        note.AppendLine(Machine());
        note.AppendLine(Describe(input));
        Assert.True(input.Failure == null, input.Failure);
        var paired = Pair(input, TrafficSettings.Steps, compareLinksAt: new[] { 0, 143 }, note);
        var extra = new[] { TimeCandidate(input, TrafficSettings.Steps), TimeCandidate(input, TrafficSettings.Steps) };
        note.AppendLine($"candidateTimes {paired.CandidateSeconds:0.000} {extra[0].Seconds:0.000} {extra[1].Seconds:0.000}");
        note.AppendLine($"candidateMedian {Median(paired.CandidateSeconds, extra[0].Seconds, extra[1].Seconds):0.000}");
        note.AppendLine($"referenceSeconds {paired.ReferenceSeconds:0.000} referencePhysics {paired.ReferencePhysics:0.000}");
        note.AppendLine($"alloc {extra[0].Allocated} {extra[1].Allocated} gc {extra[0].Collections} workingSet {extra[1].WorkingSet}");
        var path = Path.Combine(Path.GetTempPath(), "megablock-6c-5x5.txt");
        File.WriteAllText(path, note.ToString());
        Assert.False(paired.Candidate.Failed, paired.Candidate.Failure);
        Assert.Equal(TrafficSettings.Steps, paired.Candidate.CompletedBins);
        Assert.True(paired.MaxGap <= 0d, note.ToString());
    }

    [Fact]
    public void City_outbound_prefix()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        Warm();
        var loaded = LoadCity();
        var city = loaded.Session.City;
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        var input = PhysicalRunInput.Compile(demand, city.Traffic);
        var note = new StringBuilder();
        note.AppendLine(Machine());
        note.AppendLine($"blocks {demand.Blocks.Length} junctions {demand.Junctions.Length}");
        note.AppendLine(Describe(input));
        var path = Path.Combine(Path.GetTempPath(), "megablock-6c-city.txt");
        if (input.Failure != null)
        {
            note.AppendLine($"compileFailure {input.Failure}");
            File.WriteAllText(path, note.ToString());
            Assert.Fail(note.ToString());
        }

        const int bins = 32;
        var paired = Pair(input, bins, compareLinksAt: new[] { 30, 31 }, note);
        var extra = new[] { TimeCandidate(input, bins), TimeCandidate(input, bins) };
        note.AppendLine($"candidateTimes {paired.CandidateSeconds:0.000} {extra[0].Seconds:0.000} {extra[1].Seconds:0.000}");
        note.AppendLine($"candidateMedian {Median(paired.CandidateSeconds, extra[0].Seconds, extra[1].Seconds):0.000}");
        note.AppendLine($"candidatePhysics {paired.Candidate.PhysicsSeconds:0.000} {extra[0].Report.PhysicsSeconds:0.000} {extra[1].Report.PhysicsSeconds:0.000}");
        note.AppendLine($"referenceSeconds {paired.ReferenceSeconds:0.000} referencePhysics {paired.ReferencePhysics:0.000} referenceCompleted {paired.ReferenceCompleted} cancelled {paired.ReferenceCancelled}");
        note.AppendLine($"alloc {extra[0].Allocated} {extra[1].Allocated} gc {extra[0].Collections}/{extra[1].Collections} workingSet {extra[0].WorkingSet}/{extra[1].WorkingSet}");
        note.AppendLine($"bin30 refPackets {paired.ReferencePackets[30]} live {paired.Candidate.LiveAtBin[30]}");
        note.AppendLine($"bin31 refPackets {paired.ReferencePackets[31]} live {paired.Candidate.LiveAtBin[31]}");
        note.AppendLine($"peakLive {paired.Candidate.PeakLiveSlots} refPeakBinEnd {paired.ReferencePeak}");
        File.WriteAllText(path, note.ToString());
        Assert.False(paired.Candidate.Failed, note.ToString());
        Assert.False(paired.ReferenceCancelled, note.ToString());
        Assert.Equal(bins, paired.Candidate.CompletedBins);
        Assert.True(paired.MaxGap <= 0d, note.ToString());
    }

    [Fact]
    public void City_prefix_resolution()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var loaded = LoadCity();
        var city = loaded.Session.City;
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        var configs = new[]
        {
            ("R0", 100d, 5d),
            ("R1", 100d, 7d),
            ("R2", 200d, 5d),
            ("R3", 200d, 14d),
            ("R4", 400d, 5d),
            ("R5", 400d, 28d),
        };
        var note = new StringBuilder();
        note.AppendLine(Machine());
        AggregateReport? fine = null;
        const int bins = 32;
        foreach (var (name, target, cap) in configs)
        {
            var input = PhysicalRunInput.Compile(demand, city.Traffic, new PhysicalOptions
            {
                Resolution = new CtmResolution { CellTargetMeters = target, MaxStepSeconds = cap },
            });
            if (input.Failure != null)
            {
                note.AppendLine($"{name} failure {input.Failure}");
                continue;
            }

            var timed = TimeCandidate(input, bins);
            var report = timed.Report;
            fine ??= report;
            var arrivalGap = fine.Arrivals == 0d ? 0d : (report.Arrivals - fine.Arrivals) / fine.Arrivals;
            var stockGap = fine.Road + fine.Queued == 0d ? 0d : ((report.Road + report.Queued) - (fine.Road + fine.Queued)) / (fine.Road + fine.Queued);
            note.AppendLine($"{name} cells {report.CellCount} dt {report.StepSeconds:0.######} steps {report.StepsPerBin} completed {report.CompletedBins} cancelled {report.Cancelled} setup {input.SetupSeconds:0.000}s run {timed.Seconds:0.000}s physics {report.PhysicsSeconds:0.000}s slots {report.SlotCount} livePeak {report.PeakLiveSlots} bin30 {report.LiveAtBin[30]} bin31 {report.LiveAtBin[31]} arrivals {report.Arrivals:0.000} road {report.Road:0.000} queued {report.Queued:0.000} residual {report.Residual:0.000e0} arrivalGap {arrivalGap:0.0000} stockGap {stockGap:0.0000} alloc {timed.Allocated} ws {timed.WorkingSet}");
            Assert.False(report.Failed, $"{name} {report.Failure}");
            Assert.True(Math.Abs(report.Residual) <= 1e-4 + 1e-8 * report.Scheduled, note.ToString());
        }

        var path = Path.Combine(Path.GetTempPath(), "megablock-6c-resolution.txt");
        File.WriteAllText(path, note.ToString());
    }

    private static void Warm()
    {
        var settings = new TrafficSettings();
        var graph = BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d) },
            new[] { (0, 1, 200d, 20d, 3600d), (1, 0, 200d, 20d, 3600d) },
            new[] { (0, 0), (1, 1) },
            2, 10, 30);
        var demand = TrafficDemand.Solve(graph, new[] { new TrafficParcel(0, 0, 1, 1, 20, 0, 0), new TrafficParcel(1, 0, 1, 1, 0, 20, 0) }, settings);
        var input = PhysicalRunInput.Compile(demand, settings);
        AggregateRun.Run(input, 1);
        var reference = DynamicDay.MatchedReference.Start(input, 1);
        while (reference.Advance())
        {
        }
    }

    private readonly record struct PairResult(
        AggregateReport Candidate,
        double CandidateSeconds,
        double ReferenceSeconds,
        double ReferencePhysics,
        int ReferenceCompleted,
        bool ReferenceCancelled,
        int[] ReferencePackets,
        int ReferencePeak,
        double MaxGap);

    private static PairResult Pair(PhysicalRunInput input, int bins, int[] compareLinksAt, StringBuilder note)
    {
        var reference = DynamicDay.MatchedReference.Start(input, bins);
        var started = Stopwatch.StartNew();
        var candidate = AggregateRun.Start(input, bins);
        started.Stop();
        var roadA = new List<CommodityView>();
        var roadB = new List<CommodityView>();
        var maxGap = 0d;
        var compared = 0;
        for (var bin = 0; bin < bins; bin++)
        {
            for (var step = 0; step < input.StepsPerBin; step++)
            {
                if (!reference.Advance())
                {
                    note.AppendLine($"reference stopped at bin {reference.CompletedBins} cancelled {reference.Cancelled}");
                    var early = candidate.Finish();
                    var earlyReport = reference.Finish();
                    return new PairResult(early, early.ElapsedSeconds, earlyReport.ElapsedSeconds, earlyReport.PhysicsSeconds, reference.CompletedBins, true, reference.PacketsAtBin, 0, maxGap);
                }

                Assert.True(candidate.Advance(), candidate.Failure);
            }

            var view = reference.View();
            maxGap = Math.Max(maxGap, Gap(view.Scheduled, candidate.Scheduled));
            maxGap = Math.Max(maxGap, Gap(view.Road, candidate.Road()));
            maxGap = Math.Max(maxGap, Gap(view.Queued, candidate.Queued()));
            maxGap = Math.Max(maxGap, Gap(view.Activity + view.Home, candidate.Arrivals));
            maxGap = Math.Max(maxGap, Gap(view.Roundoff, candidate.Roundoff));
            if (Array.IndexOf(compareLinksAt, bin) >= 0)
            {
                reference.CopyRoad(roadA);
                candidate.CopyRoad(roadB);
                maxGap = Math.Max(maxGap, LinkGap(roadA, roadB));
                compared++;
            }
        }

        var report = candidate.Finish();
        var finished = reference.Finish();
        var peak = 0;
        foreach (var packets in reference.PacketsAtBin)
            peak = Math.Max(peak, packets);
        note.AppendLine($"bufferAlloc {started.Elapsed.TotalSeconds:0.000}s linkCompares {compared} maxGap {maxGap:0.000e0}");
        note.AppendLine($"paired candidate {report.ElapsedSeconds:0.000}s physics {report.PhysicsSeconds:0.000}s schedule {report.ScheduleSeconds:0.000}s visits {report.CommodityVisits} requests {report.NodeRequests} transitions {report.TransitionApplies} fallback {report.FallbackSteps} residual {report.MaxResidual:0.000e0}");
        note.AppendLine($"paired reference {finished.ElapsedSeconds:0.000}s physics {finished.PhysicsSeconds:0.000}s schedule {finished.ScheduleSeconds:0.000}s fallback {finished.FallbackSteps} scheduled {finished.Scheduled:0.000} arrivals {finished.ActivityArrivals + finished.HomeArrivals:0.000} road {finished.Road:0.000} queued {finished.Queued:0.000}");
        return new PairResult(report, report.ElapsedSeconds, finished.ElapsedSeconds, finished.PhysicsSeconds, reference.CompletedBins, reference.Cancelled, reference.PacketsAtBin, peak, maxGap);
    }

    private readonly record struct TimedRun(AggregateReport Report, double Seconds, long Allocated, string Collections, long WorkingSet);

    private static TimedRun TimeCandidate(PhysicalRunInput input, int bins)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(true);
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var wall = Stopwatch.StartNew();
        var report = AggregateRun.Run(input, bins);
        wall.Stop();
        var allocated = GC.GetTotalAllocatedBytes(true) - before;
        var process = Process.GetCurrentProcess();
        process.Refresh();
        var collections = $"{GC.CollectionCount(0) - gen0}/{GC.CollectionCount(1) - gen1}/{GC.CollectionCount(2) - gen2}";
        return new TimedRun(report, wall.Elapsed.TotalSeconds, allocated, collections, process.WorkingSet64);
    }

    private static double Gap(double expected, double actual)
    {
        var error = Math.Abs(expected - actual);
        var limit = 1e-8 + 1e-9 * Math.Max(Math.Abs(expected), Math.Abs(actual));
        return error <= limit ? 0d : error - limit;
    }

    private static double LinkGap(List<CommodityView> reference, List<CommodityView> candidate)
    {
        var left = new Dictionary<int, double>();
        var right = new Dictionary<int, double>();
        foreach (var row in reference)
            left[row.Link] = left.GetValueOrDefault(row.Link) + row.Amount;
        foreach (var row in candidate)
            right[row.Link] = right.GetValueOrDefault(row.Link) + row.Amount;
        var gap = 0d;
        foreach (var pair in left)
            gap = Math.Max(gap, Gap(pair.Value, right.GetValueOrDefault(pair.Key)));
        foreach (var pair in right)
        {
            if (!left.ContainsKey(pair.Key))
                gap = Math.Max(gap, Gap(0d, pair.Value));
        }

        return gap;
    }

    private static double Median(double a, double b, double c)
    {
        if (a > b)
            (a, b) = (b, a);
        if (b > c)
            (b, c) = (c, b);
        if (a > b)
            (a, b) = (b, a);
        return b;
    }

    private static string Describe(PhysicalRunInput input) =>
        $"failure {input.Failure} dt {input.StepSeconds:0.######} steps {input.StepsPerBin} cells {input.CellCount} links {input.LinkCount} tours {input.Tours.Length} served {input.ServedVehicles:0.0} zeroRoad {input.ZeroRoadVehicles:0.0} intrablock {input.Intrablock:0.0} unserviceable {input.Unserviceable:0.0} rejected {input.PolicyRejected:0.0} slots {input.SlotCount} linkSlots {input.LinkSlots} transitions {input.TransitionCount} queues {input.Queues.Length} bytes {input.EstimatedBytes} setup {input.SetupSeconds:0.000}s shortcuts {input.ShortcutMismatches}";

    private static string Machine() =>
        $"{RuntimeInformation.OSDescription} | {RuntimeInformation.FrameworkDescription} | cpus {Environment.ProcessorCount} | process64 {Environment.Is64BitProcess}";

    private static LoadResult LoadCity()
    {
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data"));
        return ProjectStore.Load(data);
    }
}
