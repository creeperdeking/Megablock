using Megablock;
using System.Text.Json;
string dir = "tools/la-preview/out/highways/";
string input = File.ReadAllText(args.Length == 0 ? dir + "candidate.json" : args[0]);
var warnings = new List<string>();
var city = ProjectStore.ParseCity(input, warnings);
var data = JsonDocument.Parse(input).RootElement.GetProperty("infrastructure");
void Check(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
Check(warnings.Count == 0, string.Join(", ", warnings));
Check(city.Year == 2019 && city.Placements.Count == 0 && city.HighwayExits.Count == 0, "year or parcels");
var road = city.Infrastructure;
var links = road.Links();
var ids = road.Nodes.ToDictionary(n => n.Id);
int step = SimConstants.InfrastructureCells;
Check(ids.Count == data.GetProperty("nodes").GetArrayLength() && links.Length == data.GetProperty("edges").GetArrayLength(), "unexpected merge or split");
Check(road.Nodes.Select(n => (n.X, n.Y)).Distinct().Count() == ids.Count, "duplicate");
foreach (var n in ids.Values)
    Check(!n.Anchored && n.X % step == 0 && n.Y % step == 0, "grid");
foreach (var link in links)
{
    var p = RoadStroke.Project(link.X0 / step, link.Y0 / step, link.X1 / step, link.Y1 / step);
    Check(link.Kind == InfrastructureKind.Highway && (link.Lanes ?? HighwayLanes.Standard).Valid && p == (link.X1 / step, link.Y1 / step), "not player drawable");
}
Check(city.HighwayJunctions.Count == data.GetProperty("junctions").GetArrayLength(), "missing junctions");
foreach (var j in city.HighwayJunctions)
{
    var a = HighwayTurn.Arms(road, j.X, j.Y);
    Check(a.Length > 2 && j.Turns is { Length: > 0 } && j.Turns.All(t => t.Valid && a.Contains(t.From) && a.Contains(t.To)), "connector");
}
var cp = ProjectStore.CityJson(city);
var second = ProjectStore.ParseCity(cp, warnings);
Check(warnings.Count == 0 && ProjectStore.CityJson(second) == cp && links.SequenceEqual(second.Infrastructure.Links()), "round trip");
var plan = HighwayPlan.Capture(city, Array.Empty<TrafficParcel>());
var g = BoulevardGraph.FromParcels(Array.Empty<TrafficParcel>(), city.Traffic, plan);
Check(g.Links.All(l => l.LengthMeters > 0 && l.CapacityPerHour > 0 && l.TimeSeconds > 0), "nonpositive");
HashSet<int> FindReachable(int seed, bool reverse)
{
    var reached = new HashSet<int>() { seed }; var q = new Queue<int>(); q.Enqueue(seed);
    while (q.TryDequeue(out var idx))
    {
        foreach (var i in (reverse ? g.Incoming[idx] : g.Outgoing[idx]))
        {
            var l = g.Links[i]; int to = reverse ? l.From : l.To;
            if (reached.Add(to)) q.Enqueue(to);
        }
    }
    return reached;
}
int start = Array.FindIndex(g.Nodes, x => Math.Abs(x.XCells - 196 * step) < 44 && Math.Abs(x.YCells - 252 * step) < 44);
Check(start >= 0, "missing downtown reference junction");
var forward = FindReachable(start, false);
var reverse = FindReachable(start, true);
var sourceNodes = Enumerable.Range(0, g.Nodes.Length).Where(i => g.Incoming[i].Length == 0).ToArray();
var sinkNodes = Enumerable.Range(0, g.Nodes.Length).Where(i => g.Outgoing[i].Length == 0).ToArray();
var orphans = Enumerable.Range(0, g.Nodes.Length).Where(i => !forward.Contains(i) && !reverse.Contains(i)).ToArray();
Console.WriteLine($"Non-returning entries {sourceNodes.Count(i => !reverse.Contains(i))}, inaccessible ends {sinkNodes.Count(i => !forward.Contains(i))}. Orphan nodes {orphans.Length}.");
foreach (int i in sourceNodes.Where(i => !reverse.Contains(i)).Concat(orphans.Take(4))) Console.WriteLine(g.Nodes[i]);
int reachPairs = 0, totalPairs = 0;
foreach (int src in sourceNodes)
{
    var reaching = FindReachable(src, false);
    foreach (int dst in sinkNodes) if (g.Nodes[src] != g.Nodes[dst])
        {
            totalPairs++;
            if (reaching.Contains(dst)) reachPairs++;
            else if (totalPairs - reachPairs < 10) Console.WriteLine($"No path from {g.Nodes[src]} to {g.Nodes[dst]}");
        }
}
Console.WriteLine($"Terminal reachability {reachPairs}/{totalPairs}");
Check(totalPairs > 0 && reachPairs == totalPairs, "unreachable terminal pair");

int both = Enumerable.Range(0, g.Nodes.Length).Count(i => g.Incoming[i].Length > 0 && g.Outgoing[i].Length > 0);
int sources = g.Incoming.Count(x => x.Length == 0);
int sinks = g.Outgoing.Count(x => x.Length == 0);
Console.WriteLine($"grid {step} cells. {road.Nodes.Count} nodes, {links.Length} sections, {city.HighwayJunctions.Count} junctions. City reload stable. No warnings.");
Console.WriteLine($"Compiled {g.Links.Length} directed links, {both} internal nodes. {sources} starts, {sinks} ends. Forward {forward.Count}, reverse {reverse.Count}");
Check(sourceNodes.All(reverse.Contains) && sinkNodes.All(forward.Contains) && orphans.Length == 0, "disconnected terminal");
Check(g.Links.Count(l => l.Kind == RoadKind.Connector) == city.HighwayJunctions.Sum(j => j.Turns!.Length), "missing turn");
if (args.Length == 0) File.WriteAllText(dir + "verified.json", cp);
