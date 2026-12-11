using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Megablock.Tests;

public class ScalarLtmBenchTests
{
    [TrafficBenchmark]
    public void Single_corridors_and_long_links()
    {
        var note = new StringBuilder();
        Header(note);
        note.AppendLine("invariant " + (InvariantProbe() ? "pass" : "FAIL"));
        var closure = new[] { Rate(1800d, 3600d, 0d) };
        var offer = new[] { Rate(0d, 3600d, 1d) };
        note.AppendLine(TimeLink("ring 1x384 24h", new[] { LinkDiagram.Boulevard() }, offer, closure, 86400d, 5d, true));
        note.AppendLine(TimeLink("full 1x384 24h", new[] { LinkDiagram.Boulevard() }, offer, closure, 86400d, 5d, false));
        var loadedOffer = new[] { Rate(0d, 7200d, 1d) };
        var loadedCap = new[] { Rate(0d, 7200d, 0.5d) };
        note.AppendLine(TimeLink("ring 10x384 loaded 24h", Boulevards(10), loadedOffer, loadedCap, 86400d, 5d, true));
        note.AppendLine(TimeLink("ring 100x384 loaded 24h", Boulevards(100), loadedOffer, loadedCap, 86400d, 5d, true));
        note.AppendLine(TimeLink("full 100x384 loaded 24h", Boulevards(100), loadedOffer, loadedCap, 86400d, 5d, false));
        foreach (var requested in new[] { 10d, 15d, 20d, 25d })
            note.AppendLine(TimeLink($"ring 100x384 loaded cap {requested:0}s", Boulevards(100), loadedOffer, loadedCap, 86400d, requested, true));
        note.AppendLine(TimeLink("ring 2000m 24h", new[] { Highway(2000d) }, offer, Array.Empty<RatePiece>(), 86400d, 5d, true));
        note.AppendLine(TimeLink("ring 5000m 24h", new[] { Highway(5000d) }, offer, Array.Empty<RatePiece>(), 86400d, 5d, true));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-7b5-bench-small.txt"), note.ToString());
    }

    [TrafficBenchmark]
    public void City_sized_disjoint_corridors()
    {
        var note = new StringBuilder();
        Header(note);
        note.AppendLine(TimeCorridor("ring 1792 links 2h", 112, 16, 7200d, 5d));
        note.AppendLine(TimeCorridor("ring 1792 links 24h", 112, 16, 86400d, 5d));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-7b5-bench-city.txt"), note.ToString());
    }

    [TrafficBenchmark]
    public void Wide_disjoint_corridors()
    {
        var note = new StringBuilder();
        Header(note);
        note.AppendLine(TimeCorridor("ring 8000 links 2h", 500, 16, 7200d, 5d));
        note.AppendLine(TimeCorridor("ring 8000 links 24h", 500, 16, 86400d, 5d));
        note.AppendLine(TimeCorridor("ring 40000 links 2h", 2500, 16, 7200d, 5d));
        var wide = TimeCorridor("ring 40000 links 24h", 2500, 16, 86400d, 5d);
        note.AppendLine(wide);
        if (wide.Contains("workingSet ") && WorkingSetMb(wide) < 1500d)
            note.AppendLine(TimeCorridor("ring 80000 links 2h", 5000, 16, 7200d, 5d, repeats: 1));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-7ab-bench-wide.txt"), note.ToString());
    }

    private static bool InvariantProbe()
    {
        var scenario = Scenario(new[] { LinkDiagram.Boulevard(), LinkDiagram.Boulevard() }, Chain(2, new[] { Rate(0d, 60d, 0.4d) }, Array.Empty<RatePiece>()), 600d, 5d, true);
        scenario = WithInvariants(scenario);
        if (!ScalarLtmEngine.TryPrepare(scenario, out var engine, out _))
            return false;
        return engine!.Execute().Failure == null;
    }

    private static string TimeLink(string name, LinkDiagram[] links, RatePiece[] offer, RatePiece[] sink, double horizon, double requested, bool ring)
    {
        var scenario = Scenario(links, Chain(links.Length, offer, sink), horizon, requested, ring);
        return Measure(name, scenario);
    }

    private static string TimeCorridor(string name, int corridors, int linksEach, double horizon, double requested, int repeats = 3)
    {
        var built = Corridors(corridors, linksEach, horizon);
        var scenario = Scenario(built.Links, (built.Nodes, built.Offers, built.Service), horizon, requested, true);
        return Measure(name, scenario, repeats);
    }

    private static LinkDiagram[] Boulevards(int count)
    {
        var links = new LinkDiagram[count];
        var diagram = LinkDiagram.Boulevard();
        for (var index = 0; index < count; index++)
            links[index] = diagram;
        return links;
    }

    private static string Measure(string name, ScalarLtmScenario scenario, int repeats = 3)
    {
        Assert.True(ScalarLtmEngine.TryPrepare(scenario, out var engine, out var failure), failure);
        var allocatedBefore = GC.GetTotalAllocatedBytes(false);
        var gcBefore = GC.CollectionCount(0);
        engine!.Execute();
        var samples = new double[repeats];
        ScalarLtmReport? last = null;
        for (var index = 0; index < repeats; index++)
        {
            last = engine.Execute();
            samples[index] = last.PhysicsSeconds;
        }

        Array.Sort(samples);
        var report = last!;
        Assert.True(report.Failure == null, report.Failure);
        var allocated = GC.GetTotalAllocatedBytes(false) - allocatedBefore;
        var steps = report.Steps;
        var links = report.Links.Length;
        var visits = links * (long)steps;
        var perLink = visits == 0 ? 0d : report.PhysicsSeconds * 1e9 / visits;
        return $"{name} links {links} steps {steps} dt {report.StepSeconds:0.###} history {report.HistoryEntries} historyBytes {report.HistoryBytes} visits {visits} physics {samples[samples.Length / 2]:0.000}s range {samples[0]:0.000}-{samples[^1]:0.000} budget {report.BudgetSeconds:0.000}s grants {report.GrantSeconds:0.000}s commit {report.CommitSeconds:0.000}s setup {report.SetupSeconds:0.000}s offered {report.Offered:0.0} completed {report.Completed:0.0} residual {report.Residual:0.000e0} ns/link {perLink:0.0} alloc {allocated} gc0 {GC.CollectionCount(0) - gcBefore} workingSet {Process.GetCurrentProcess().WorkingSet64}";
    }

    private static ScalarLtmScenario Scenario(LinkDiagram[] links, (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) built, double horizon, double requested, bool ring) =>
        new()
        {
            Links = links,
            Nodes = built.Nodes,
            Offers = built.Offers,
            Service = built.Service,
            HorizonSeconds = horizon,
            RequestedStepSeconds = requested,
            Ring = ring,
            Trace = false,
            Invariants = false,
        };

    private static ScalarLtmScenario WithInvariants(ScalarLtmScenario scenario) =>
        new()
        {
            Links = scenario.Links,
            Nodes = scenario.Nodes,
            Offers = scenario.Offers,
            Service = scenario.Service,
            HorizonSeconds = scenario.HorizonSeconds,
            RequestedStepSeconds = scenario.RequestedStepSeconds,
            Ring = scenario.Ring,
            Trace = false,
            Invariants = true,
        };

    private static (LinkDiagram[] Links, ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) Corridors(int corridors, int linksEach, double horizon)
    {
        var links = new LinkDiagram[corridors * linksEach];
        var boulevard = LinkDiagram.Boulevard();
        for (var index = 0; index < links.Length; index++)
            links[index] = boulevard;
        var nodes = new ScalarNode[corridors * (linksEach + 1)];
        var offers = new RatePiece[nodes.Length][];
        var service = new RatePiece[nodes.Length][];
        for (var corridor = 0; corridor < corridors; corridor++)
        {
            var first = corridor * linksEach;
            var node = corridor * (linksEach + 1);
            nodes[node] = ScalarNode.Source(first);
            var kind = corridor % 3;
            offers[node] = kind switch
            {
                1 => new[] { Rate(0d, Math.Min(1800d, horizon), 0.3d) },
                2 => new[] { Rate(0d, Math.Min(3600d, horizon), 1.2d) },
                _ => Array.Empty<RatePiece>(),
            };
            service[node] = Array.Empty<RatePiece>();
            for (var link = 0; link < linksEach - 1; link++)
            {
                nodes[node + 1 + link] = ScalarNode.Connector(first + link, first + link + 1);
                offers[node + 1 + link] = Array.Empty<RatePiece>();
                service[node + 1 + link] = Array.Empty<RatePiece>();
            }

            var sink = node + linksEach;
            nodes[sink] = ScalarNode.Sink(first + linksEach - 1);
            offers[sink] = Array.Empty<RatePiece>();
            service[sink] = kind == 2
                ? new[] { Rate(0d, horizon, 0.4d) }
                : Array.Empty<RatePiece>();
        }

        return (links, nodes, offers, service);
    }

    private static (ScalarNode[] Nodes, RatePiece[][] Offers, RatePiece[][] Service) Chain(int links, RatePiece[] offer, RatePiece[] sink)
    {
        var nodes = new ScalarNode[links + 1];
        nodes[0] = ScalarNode.Source(0);
        for (var link = 0; link < links - 1; link++)
            nodes[link + 1] = ScalarNode.Connector(link, link + 1);
        nodes[^1] = ScalarNode.Sink(links - 1);
        var offers = new RatePiece[nodes.Length][];
        var service = new RatePiece[nodes.Length][];
        for (var index = 0; index < nodes.Length; index++)
        {
            offers[index] = Array.Empty<RatePiece>();
            service[index] = Array.Empty<RatePiece>();
        }

        offers[0] = offer;
        service[^1] = sink;
        return (nodes, offers, service);
    }

    private static LinkDiagram Highway(double length)
    {
        var speed = 100d / 3.6d;
        var capacity = 6000d / 3600d;
        var jam = 0.42d;
        var wave = capacity / (jam - capacity / speed);
        return LinkDiagram.Capped(length, speed, wave, jam, capacity);
    }

    private static double[] Flat(int count, Func<int, double> value)
    {
        var values = new double[count];
        for (var index = 0; index < count; index++)
            values[index] = value(index);
        return values;
    }

    private static double[] Flat(int count, double value)
    {
        var values = new double[count];
        for (var index = 0; index < count; index++)
            values[index] = value;
        return values;
    }

    private static double WorkingSetMb(string line)
    {
        var marker = "workingSet ";
        var at = line.LastIndexOf(marker, StringComparison.Ordinal);
        if (at < 0 || !long.TryParse(line[(at + marker.Length)..], out var bytes))
            return double.PositiveInfinity;
        return bytes / 1048576d;
    }

    private static void Header(StringBuilder note)
    {
        note.AppendLine($"cpu {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")} processors {Environment.ProcessorCount}");
        note.AppendLine($"os {RuntimeInformation.OSDescription} runtime {Environment.Version} ram {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes}");
        note.AppendLine("build Release no debugger");
    }

    private static RatePiece Rate(double start, double end, double perSecond) =>
        new() { StartSeconds = start, EndSeconds = end, VehiclesPerSecond = perSecond };

}
