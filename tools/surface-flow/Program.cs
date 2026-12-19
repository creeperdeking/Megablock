using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SurfaceFlow;
using static SurfaceFlow.Surface;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

static void Check(string label, double actual, double expected)
{
    if (actual != expected && (!double.IsFinite(actual) || Math.Abs(actual - expected) > 1e-7))
        throw new InvalidOperationException($"{label}: got {actual}, expected {expected}");
}

// From NW to SE around one development block. Both ways take two crossings.
static void Fork(string name, double eastWest, double northSouth, double localEast, double expectedEast,
    double? farSide = null, bool blockTurn = false)
{
    var map = new Surface(2, 2);
    map.AddBlock(0, 0, eastWest, northSouth, boulevard: 0);
    int start = map.Cell(0, 0), east = map.Cell(1, 0), south = map.Cell(0, 1), end = map.Cell(1, 1);
    if (farSide.HasValue) map.SetFace(east, South, farSide.Value);
    map.Compile((cell, entry, exit) => !(blockTurn && cell == east && entry == West && exit == South));
    var local = map.Send([end], [(start, 120)], includeDownstream: false);
    Check(name, local.Entering(east, West), localEast);
    Check(name, local.Arrived, 120);
    var result = map.Send([end], [(start, 120)]);
    Check(name, result.Arrived, 120);
    Check(name, result.Unreachable, 0);
    Check(name, result.From(start), 2);
    Check(name, result.Entering(east, West), expectedEast);
    Check(name, result.Entering(south, North), 120 - expectedEast);
    Check(name, result.Entering(end, North), expectedEast);
    Check(name, result.Entering(end, West), 120 - expectedEast);
    Console.WriteLine($"{name,-32} {local.Entering(east, West),6:F1}/{local.Entering(south, North),5:F1}" +
        $"       {result.Entering(east, West),6:F1}/{result.Entering(south, North),5:F1}");
}

Console.WriteLine("Trips going east / south first    Local only        With downstream");
Fork("Equal", 1, 1, 60, 60);
// Both paths to the opposite corner have one crossing on each axis.
Fork("E-W permeability x3", 3, 1, 90, 60);
Fork("Rotated by 90 degrees", 1, 3, 30, 60);
// Two parallel routes with total resistance 1 + 10 and 1 + 1 respectively.
Fork("Downstream permeability x0.1", 1, 1, 60, 120 * 2.0 / 13, farSide: 0.1);
Fork("Downstream closed", 1, 1, 0, 0, farSide: 0);
Fork("W to S turn prohibited", 1, 1, 0, 0, blockTurn: true);

// Sensitivity check. All trips must take this same last crossing after the
// branches rejoin. Changing only that crossing should leave the split unchanged.
var bridge = new Surface(3, 2);
bridge.AddBlock(0, 0, 1, 1, 0);
bridge.SetFace(bridge.Cell(1, 0), South, 0.1);
foreach (double k in new[] { 0.1, 1.0 })
{
    bridge.SetFace(bridge.Cell(1, 1), East, k);
    bridge.Compile();
    var run = bridge.Send([bridge.Cell(2, 1)], [(bridge.Cell(0, 0), 120)]);
    Check("All trips cross the bridge", run.Entering(bridge.Cell(2, 1), West), 120);
    double east = run.Entering(bridge.Cell(1, 0), West);
    Check("Common bridge cannot bias the split", east, 240.0 / 13);
    Console.WriteLine($"Common outlet K={k:F1}: {east:F1} east first (independent-branch reference: {240.0 / 13:F1})");
}

// Two equally near, interchangeable destinations, one on each axis.
foreach (bool rotated in new[] { false, true })
{
    var map = new Surface(2, 2);
    map.AddBlock(0, 0, rotated ? 1 : 3, rotated ? 3 : 1, 0);
    map.Compile();
    var result = map.Send([map.Cell(1, 0), map.Cell(0, 1)], [(map.Cell(0, 0), 120)]);
    Check("Oriented grid", result.Entering(map.Cell(1, 0), West), rotated ? 30 : 90);
    Check("Oriented grid total", result.Arrived, 120);
}

var shared = new Surface(2, 3);
shared.AddBlock(0, 0, 2, 1, 5);
shared.AddBlock(0, 1, 3, 1, 5);
Check("One boulevard plus two halves", shared.Permeability(shared.Cell(0, 1), East), 5 + 2 + 3);
Check("Neighbour sees same crossing", shared.Permeability(shared.Cell(1, 1), West), 5 + 2 + 3);

var line = new Surface(3, 1);
line.SetFace(0, East, 1, seconds: 2);
line.SetFace(1, East, 1, seconds: 3);
line.Compile();
var forward = line.Send([2], [(0, 100)]);
var reverse = line.Send([0], [(2, 100)]);
Check("Full traversal time", forward.From(0), 5);
Check("Eastbound", forward.Entering(1, West), 100);
Check("Westbound", reverse.Entering(1, East), 100);
Console.WriteLine($"Opposing trips through centre   eastbound {forward.Entering(1, West)}   westbound {reverse.Entering(1, East)}");

line.Compile((cell, entry, _) => cell != 1 || entry == Local);
var stopped = line.Send([2], [(0, 100), (1, 25), (2, 5)]);
Check("Local access and same-cell trips", stopped.Arrived, 30);
Check("No public crossing", stopped.Unreachable, 100);
Check("No through flow", stopped.Entering(2, West), 25);
Check("Access from either side", line.Send([1], [(0, 10), (2, 20)]).Arrived, 30);
Console.WriteLine($"Local access without crossing   arrived {stopped.Arrived}   unreachable {stopped.Unreachable}");

if (args is [var path]) RunFootprint(path, null);
else if (args is [var opening, "--axes"]) RunFootprint(opening, null, studyAxes: true);
else if (args is [var city, "--inspect", var html] && html.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
    RunFootprint(city, html);
else if (args.Length > 0) throw new ArgumentException("Expected [LA-city.json [--axes | --inspect output.html]].");

// Read the LA opening footprint only. No game loader, save operations, template
// classification, highway routing, trip generation or employment assignment.
static void RunFootprint(string path, string? html, bool studyAxes = false)
{
    const int block = 256;
    using var file = File.OpenRead(path);
    using var doc = JsonDocument.Parse(file);
    var root = doc.RootElement;
    int width = root.GetProperty("width").GetInt32(), height = root.GetProperty("height").GetInt32();
    if (root.GetProperty("version").GetInt32() != 3 || width != 256 * block || height != 256 * block)
        throw new InvalidDataException("Expected the LA format 3 regional map.");
    var map = new Surface(width / block + 1, height / block + 1);
    var demand = new Dictionary<int, double>();
    var sites = new HashSet<(int, int)>();
    double largest = -1;
    int[] sinks = [];
    (int X, int Y) destination = default;
    foreach (var placement in root.GetProperty("placements").EnumerateArray())
    {
        int x = placement.GetProperty("x").GetInt32(), y = placement.GetProperty("y").GetInt32();
        if (x % block != 0 || y % block != 0 || !sites.Add((x, y)))
            throw new InvalidDataException("Expected distinct aligned LA placements.");
        x /= block;
        y /= block;
        map.AddBlock(x, y, eastWest: 1, northSouth: 1, boulevard: 1);
        int[] corners = [map.Cell(x, y), map.Cell(x + 1, y), map.Cell(x, y + 1), map.Cell(x + 1, y + 1)];
        foreach (var corner in corners) demand[corner] = demand.GetValueOrDefault(corner) + 0.25;
        double jobs = placement.GetProperty("source").GetProperty("jobs").GetDouble();
        if (jobs > largest)
        {
            largest = jobs;
            sinks = corners;
            destination = (x, y);
        }
    }
    if (sinks.Length == 0) throw new InvalidDataException("No destination found.");
    var origins = demand.Select(p => (p.Key, p.Value)).ToArray();
    map.Compile();
    var result = map.Send(sinks, origins);
    Check("Trip balance", result.Arrived + result.Unreachable, sites.Count);
    // Independent check for this fixture with all turns open. An ordinary
    // flood fill should find exactly the same reachable origin mass.
    var seen = sinks.ToHashSet();
    var queue = new Queue<int>(sinks);
    int stride = width / block + 1;
    int[] step = [-stride, 1, stride, -1];
    while (queue.TryDequeue(out var c))
        for (int side = 0; side < 4; side++)
            if (map.Permeability(c, side) > 0 && seen.Add(c + step[side])) queue.Enqueue(c + step[side]);
    Check("Reachable mass", result.Arrived, seen.Sum(c => demand[c]));
    Console.WriteLine($"LA footprint: {sites.Count} blocks, {demand.Count} active cells, destination {destination}.");
    Console.WriteLine($"Synthetic units: {result.Arrived:F2} arrived, {result.Unreachable:F2} unreachable.");
    if (studyAxes)
    {
        AxisStudy.Run(map, stride, sinks, origins, result);
        return;
    }
    for (int i = 0; i < 3; i++) map.Send(sinks, origins);
    var ms = new double[11];
    for (int i = 0; i < ms.Length; i++)
    {
        var start = Stopwatch.GetTimestamp();
        var run = map.Send(sinks, origins);
        ms[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Check("Repeat", run.Arrived, result.Arrived);
    }
    Array.Sort(ms);
    Console.WriteLine($"One field and flow pass, 11 warm runs: median {ms[5]:F1} ms, range {ms[0]:F1} to {ms[^1]:F1} ms.");
    if (html != null)
        Inspection.Write(html, root, map, stride, sinks, origins, result);
}
