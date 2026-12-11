using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class CommodityBenchTests
{
    [Fact]
    public void Corridors()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1") return;
        Directory.CreateDirectory(TrafficStudy.Folder);
        var path = Path.Combine(TrafficStudy.Folder, $"corridors-{Guid.NewGuid():N}.jsonl");
        foreach (var size in new[] { 10, 100, 1792 })
        foreach (int labels in new[] { 1, 8, 32 })
        {
            var ctm = Build(size, labels, false);
            var ltm = Build(size, labels, true);
            Assert.Equal(ctm.LinkSlots, ltm.LinkSlots);
            const int bins = 4;
            foreach (int h in new[] { 0, 5, 10, 20 })
            {
                IOutboundRun Start(int limit) => h == 0 ? AggregateRun.Start(ctm, limit)
                    : new MulticommodityLtmRun(ltm, new LtmOptions { StepCap = h, Bins = limit });
                var warm = Start(1);
                while (warm.Advance()) { }
                var run = Start(bins);
                var alloc = GC.GetAllocatedBytesForCurrentThread();
                int gc = GC.CollectionCount(0);
                var clock = Stopwatch.StartNew();
                while (run.Advance()) { }
                clock.Stop();
                var bytes = GC.GetAllocatedBytesForCurrentThread() - alloc;
                int gc0 = GC.CollectionCount(0) - gc;
                var r = run.Finish();
                Assert.False(r.Failed, r.Failure);
                Assert.InRange(Math.Abs(r.Residual), 0, LinkTolerance.Network(r.Scheduled));
                Assert.Equal(ltm.QueueRates[0].Sum(x => x.PerSecond) * 600, r.Scheduled, 5);
                var multi = run as MulticommodityLtmRun;
                var row = new { size, labels, model = h == 0 ? "CTM" : "LTM", r.StepSeconds,
                    r.LinkSlots, r.EstimatedBytes, r.PeakLiveSlots, r.Scheduled, r.Arrivals, r.Residual, r.Roundoff,
                    wall = clock.Elapsed.TotalSeconds, r.PhysicsSeconds, r.TransitionApplies, r.NodeRequests,
                    bytes, gc0, peak = Process.GetCurrentProcess().PeakWorkingSet64,
                    multi?.PeakPending, multi?.PeakEligible, multi?.HistoryBytes, multi?.CalendarBytes,
                    work = multi?.Work[bins-1] };
                File.AppendAllText(path, JsonSerializer.Serialize(row) + Environment.NewLine);
            }
        }
    }

    private static PhysicalRunInput Build(int count, int labels, bool linkOnly)
    {
        // Equal numbers of free and bottlenecked chains. Distinct destination
        // blocks have gates at every terminal. Physical corridors are disjoint.
        int length = count == 1792 ? 16 : count == 100 ? 10 : 5;
        int chains = count / length;
        var nodes = new List<(double,double)>();
        var edges = new List<(int,int,double,double,double)>();
        var gates = new List<(int,int)>();
        var offers = new List<ExogenousOffer>();
        for (int c = 0; c < chains; c++)
        {
            int first = nodes.Count;
            gates.Add((c, first));
            for (int i = 0; i <= length; i++)
            {
                nodes.Add((i, c));
                if (i < length)
                    edges.Add((first+i, first+i+1, 384, 50/3.6, c%2 == 1 && i == length-1 ? 1440 : 3600));
            }
            for (int k = 0; k < labels; k++)
            {
                gates.Add((chains+k, first+length));
                offers.Add(new ExogenousOffer(c, chains+k, true, false, 0, (c%2 == 0 ? 180d : 720d)/labels));
            }
        }
        var graph = BoulevardGraph.FromDirected(nodes.ToArray(), edges.ToArray(), gates.ToArray(), chains+labels, 10, 30);
        return CommodityLtmTests.Compile(graph, offers.ToArray(), linkOnly);
    }
}
