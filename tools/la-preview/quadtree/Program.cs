using Megablock;
using System.Security.Cryptography;
using System.Text.Json;

// Only load a scratch copy. All subdivision and local roads are preview-only.
const string output = "tools/la-preview/out";
const string save = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json";
const int side = SimConstants.BlockCells;
const int half = side/2;
const int splitAbove = 10200;
var folder = Directory.CreateTempSubdirectory("megablock-quads-");
try
{
    foreach (string sub in new[]{"roads","templates","zones"})
    {
        string dest = folder.CreateSubdirectory(sub).FullName;
        foreach (var file in Directory.GetFiles($"data/{sub}", "*.json"))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)));
    }
    string copy = Path.Combine(folder.FullName,"city.json");
    File.Copy(save,copy);
    var loaded = ProjectStore.Load(folder.FullName);
    if (loaded.Warnings.Any()) throw new InvalidDataException(string.Join("\n",loaded.Warnings));
    var session = loaded.Session;
    var city = session.City;
    var sites = TrafficDemand.CaptureParcels(city,session.Library);
    if (sites.Length!=city.Placements.Count || sites.Any(p =>
        p.Width!=side || p.Height!=side || p.X%side!=0 || p.Y%side!=0))
        throw new InvalidDataException("Expected one 768 m square per placement.");
    // Keep saved ramp connections. Only the two centre lines of each dense
    // block are new. Its four quarters share these streets and the old borders.
    var roads = HighwayPlan.Capture(city,sites);
    var parcels = new List<TrafficParcel>();
    var streets = new List<PerimeterRoad>();
    var start = new int[sites.Length];
    var quarters = new Dictionary<int,double[][]>();
    for (int i=0;i<sites.Length;i++)
    {
        var p=sites[i];
        start[i]=parcels.Count;
        if (p.Population+p.Jobs<=splitAbove)
        {
            parcels.Add(p);
            continue;
        }
        streets.Add(new(true,p.X+half,p.Y,p.Y+side,1));
        streets.Add(new(false,p.Y+half,p.X,p.X+side,1));
        quarters.Add(i,new double[4][]);
        for (int q=0;q<4;q++)
            parcels.Add(p with { X=p.X+q%2*half, Y=p.Y+q/2*half, Width=half, Height=half,
                Population=p.Population/4, Jobs=p.Jobs/4, CommercialFloorM2=p.CommercialFloorM2/4 });
    }
    var graph = BoulevardGraph.FromParcels(parcels,city.Traffic.Snapshot(),roads,
        city.PerimeterRoads.Concat(streets).ToArray());
    Console.WriteLine($"{quarters.Count} splits, {parcels.Count} parcels, {graph.Nodes.Length} nodes, {graph.Links.Length} links");
    var distances = new double[graph.Nodes.Length];
    var queue = new PriorityQueue<int,double>();
    var times = new double?[sites.Length][];
    foreach (int i in quarters.Keys)
    for (int q=0;q<4;q++)
    {
        int j=start[i]+q;
        var gate=graph.Gates[j];
        if (gate.AccessNodes.Length!=4) throw new InvalidDataException("Missing quarter access.");
        graph.Gates[j]=gate with { ConnectorSeconds=gate.ConnectorSeconds/2, IntrablockSeconds=gate.IntrablockSeconds/2 };
    }
    foreach (var (i,matrix) in quarters)
    for (int q=0;q<4;q++)
    {
        var origin=graph.Route(start[i]+q,false,distances,queue);
        matrix[q]=Enumerable.Range(start[i],4).Select(j=>graph.TimeTo(origin,j)).ToArray();
        if (!matrix[q].All(double.IsFinite)) throw new InvalidDataException("Disconnected quarter.");
    }
    int done=0;
    // Keep only pairs that could ever share a 4x4 parent. Allow routes to
    // leave the parent and re-enter it. Never add a gate at an empty tile.
    foreach (var root in Enumerable.Range(0,sites.Length).GroupBy(i=>(sites[i].X/(4*side),sites[i].Y/(4*side))))
    {
        // A subdivided parent cannot join any merge. The original-grid
        // comparison uses only its saved within-block time.
        int[] members = root.Where(i=>!quarters.ContainsKey(i)).ToArray();
        foreach (int i in members)
        {
            var row = times[i]=new double?[16];
            // Most nearby destinations are settled within the merge radius.
            // Keep the exact longer times for the atlas diagnostic as well.
            var search = members.Length==1 ? default : graph.Route(start[i],false,distances,queue,600);
            if (members.Length>1 && members.Any(j=>!double.IsFinite(graph.TimeTo(search,start[j]))))
                search=graph.Route(start[i],false,distances,queue);
            foreach (int j in members)
            {
                double t = i==j ? graph.Gates[start[i]].IntrablockSeconds : graph.TimeTo(search,start[j]);
                row[sites[j].X/side%4 + 4*(sites[j].Y/side%4)] = double.IsFinite(t) ? t : null;
            }
            if (++done%2000==0) Console.WriteLine($"Routed {done}");
        }
    }
    var result = new {
        hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(copy))),
        times, quarters, splitAbove, nodes=graph.Nodes.Length, links=graph.Links.Length,
        streets=streets.Select(r=>r.Vertical ? new[]{r.At,r.Start,r.At,r.End,r.Lanes} : new[]{r.Start,r.At,r.End,r.At,r.Lanes}),
        borders=PerimeterRoad.Edges(sites,city.PerimeterRoads,true)
            .Select(r=>r.Vertical ? new[]{r.At,r.Start,r.At,r.End,r.Lanes} : new[]{r.Start,r.At,r.End,r.At,r.Lanes})
    };
    Directory.CreateDirectory(output);
    File.WriteAllText($"{output}/quad-routes.json",JsonSerializer.Serialize(result));
}
finally
{
    folder.Delete(recursive:true);
}
