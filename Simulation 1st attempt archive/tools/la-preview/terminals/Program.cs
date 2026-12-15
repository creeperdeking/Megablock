using Megablock;
using System.Security.Cryptography;

const string stage="tools/la-preview/out/terminals";
const int step=SimConstants.InfrastructureCells;
const InfrastructureKind freeway=InfrastructureKind.Highway, street=InfrastructureKind.SurfaceRoad;
string source=args.SingleOrDefault() ?? "data/city.json";
Directory.CreateDirectory(stage);
foreach (var sub in new[]{"roads","templates","zones"})
{
    Directory.CreateDirectory($"{stage}/{sub}");
    foreach (var f in Directory.GetFiles($"data/{sub}","*.json"))
        File.Copy(f,$"{stage}/{sub}/{Path.GetFileName(f)}",true);
}
void Check(bool ok,string message)
{
    if (!ok) throw new InvalidDataException(message);
}
EditorSession Read()
{
    var loaded=ProjectStore.Load(stage);
    Check(!loaded.Warnings.Any(),string.Join("\n",loaded.Warnings));
    return loaded.Session;
}

File.Copy(source,stage+"/city.json",true);
var session=Read();
var city=session.City;
var net=city.Infrastructure;
var opening=File.ReadAllText(source);
var exits=city.HighwayExits.ToArray();
var nodes=net.Nodes.ToArray();
var edges=net.Edges.ToArray();
Check(opening==ProjectStore.CityJson(city) && city.Year==2019 && city.Placements.Count==12726 &&
    city.PreviousTurn==null && city.HighwayJunctions.Count==84 && exits.Length==813 &&
    edges.Count(e=>e.Kind==freeway)==819 && edges.Count(e=>e.Kind==street)==344,"Expected LA after surface roads");

HashSet<(int x,int y)> Ends() => net.Links().Where(r=>r.Kind==freeway)
    .SelectMany(r=>new[]{(r.X0,r.Y0),(r.X1,r.Y1)}).GroupBy(p=>p)
    .Where(g=>g.Count()==1).Select(g=>g.Key).ToHashSet();
var expected=Ends();
Check(expected.Count==31,"Unexpected freeway ends");

// Coordinates in original 768 m blocks, snapped to half-block vertices.
// Continue one half step to a transverse frontage outside existing ramp spacing.
void Stroke(double x,double y,double u,double v,bool highway)
{
    int a=(int)(2*x), b=(int)(2*y), c=(int)(2*u), d=(int)(2*v);
    Check(a==2*x && b==2*y && c==2*u && d==2*v && RoadStroke.Project(a,b,c,d)==(c,d)
        && new[]{a,b,c,d}.All(i=>i>=0 && i<=512),"Invalid half-block stroke");
    int lanes=highway ? 2 : 1;
    var r=new InfrastructureLink(highway ? freeway : street,a*step,b*step,c*step,d*step,new(lanes,lanes));
    if (highway)
    {
        Check(expected.Remove((r.X0,r.Y0)) && expected.Add((r.X1,r.Y1)),"Unexpected terminal extension");
    }
    else if (SurfaceRoad.Check(r,city,session.Library) is string error)
        throw new InvalidDataException($"{r}: {error}");
    Check(net.TryConnect(r.Kind,r.X0,r.Y0,r.X1,r.Y1,r.Lanes),$"Invalid stroke {r}");
}
void Extend(double x,double y,double u,double v) => Stroke(x,y,u,v,true);
Extend(64.5,152,64,151.5);
Extend(117.5,129,118,129.5);
Extend(76,124.5,75.5,124);
Extend(69.5,155.5,69,155);
Extend(104.5,122.5,104,123);
Extend(72.5,26,73,26);
Extend(51,2.5,51,2);
Extend(79,116.5,78.5,116);
Extend(83.5,120,84,120.5);
Extend(102.5,200,102,200.5);
Extend(131.5,256,131,256);
Extend(146.5,256,146,256);

// A single local lane in each direction across otherwise empty land.
// The three remote northern tips share the same route back to the grid.
void Local(params (double x,double y)[] route)
{
    for (int i=1;i<route.Length;i++)
        Stroke(route[i-1].x,route[i-1].y,route[i].x,route[i].y,false);
}
Local((81.5,256),(82,255.5),(82,252));
Local((134,0),(133,1),(133,11),(124,20),(124,37));
Local((139,11),(133,11));
Local((42.5,0),(46,3.5),(46,7));
Local((214,42),(215,42),(216,41));
Local((100.5,229.5),(101,230));
Local((256,159),(251,154),(251,145));
Check(Ends().SetEquals(expected),"Lost or unexpected highway ends");
var sites=TrafficDemand.CaptureParcels(city,session.Library);
var plan=HighwayPlan.Capture(city,sites);
Check(plan.Exits.SequenceEqual(exits),"Lost original exits");
var borders=PerimeterRoad.Edges(sites,city.PerimeterRoads);
bool OnGrid(double x,double y) => borders.Any(b=>b.Vertical ? x==b.At && y>=b.Start && y<=b.End :
    y==b.At && x>=b.Start && x<=b.End);
foreach (var (x,y) in expected.OrderBy(p=>p.y).ThenBy(p=>p.x))
{
    if (exits.Any(e=>e.X==x && e.Y==y)) continue;
    var candidates=plan.Crossings.Where(e=>e.X==x && e.Y==y && plan.Available(e)).ToArray();
    Check(candidates.Length==1,$"No unique legal exit at {x/256d},{y/256d}");
    int capacity=OnGrid(x,y) ? 3600 : 1800;
    city.HighwayExits.Add(candidates[0] with { Ramps=new(capacity,capacity) });
}
Check(city.HighwayExits.Count==838,"Expected 25 new ramp pairs");
var json=ProjectStore.CityJson(city);
var installed=city.HighwayExits.ToArray();
net.Restore(nodes,edges);
city.HighwayExits.RemoveRange(exits.Length,installed.Length-exits.Length);
Check(ProjectStore.CityJson(city)==opening,"Unexpected city changes");
File.WriteAllText(stage+"/city.json",json);

var reload=Read().City;
Check(ProjectStore.CityJson(reload)==json,"Reload changed the map");
var final=HighwayPlan.Capture(reload,sites);
Check(final.Exits.SequenceEqual(installed),"Ramp spacing, axis or placement rejected");
var graph=BoulevardGraph.FromParcels(sites,reload.Traffic,final,reload.PerimeterRoads);
var links=graph.Links;
Check(links.All(l=>l.LengthMeters>0 && l.TimeSeconds>0 && l.CapacityPerHour>0),"Empty link");
Check(links.Count(l=>l.Kind==RoadKind.Connector)==498 && links.Count(l=>l.Kind==RoadKind.Ramp)==2904,
    "Changed interchange or ramp count");
var local=links.Where(l=>l.Kind==RoadKind.Boulevard).ToArray();
Check(local.Select(l=>(l.From,l.To)).Distinct().Count()==local.Length,"Parallel street capacity");
var start=links.First(l=>l.Kind==RoadKind.Ramp).From;
HashSet<int> Reach(bool reverse,bool streetsOnly)
{
    var seen=new HashSet<int>();
    var todo=new Queue<int>();
    if (streetsOnly)
    {
        foreach (var g in graph.Gates)
            foreach (var access in g.AccessNodes) todo.Enqueue(access);
    }
    else todo.Enqueue(start);
    while (todo.TryDequeue(out int node))
        if (seen.Add(node))
            foreach (var i in reverse ? graph.Incoming[node] : graph.Outgoing[node])
                if (!streetsOnly || links[i].Kind==RoadKind.Boulevard)
                    todo.Enqueue(reverse ? links[i].From : links[i].To);
    return seen;
}
var grid=Reach(false,true);
grid.IntersectWith(Reach(true,true));
var both=Reach(false,false);
both.IntersectWith(Reach(true,false));
Check(graph.Gates.Count(g=>g.AccessNodes.Any(both.Contains))==12721,"Lost mainland reachability");
foreach (var (x,y) in expected)
{
    var point=new TrafficNode(x,y);
    var up=links.Single(l=>l.Kind==RoadKind.Ramp && graph.Nodes[l.From]==point && grid.Contains(l.From));
    var down=links.Single(l=>l.Kind==RoadKind.Ramp && graph.Nodes[l.To]==point && grid.Contains(l.To));
    var exit=installed.Single(e=>e.X==x && e.Y==y);
    var pair=exit.Ramps ?? RampPair.Standard;
    Check(up.From==down.To && both.Contains(up.From) && up.CapacityPerHour==pair.Entry &&
        down.CapacityPerHour==pair.Exit && graph.Outgoing[up.To].Any(i=>links[i].Kind==RoadKind.Highway &&
        links[i].CapacityPerHour>=pair.Entry) && graph.Incoming[down.From].Any(i=>links[i].Kind==RoadKind.Highway &&
        links[i].CapacityPerHour>=pair.Exit),$"Missing terminal movement at {point}");
    var supply=graph.Outgoing[up.From].Select(i=>links[i]).Where(l=>l.Kind==RoadKind.Boulevard).Sum(l=>l.CapacityPerHour);
    Check(supply>=Math.Max(pair.Entry,pair.Exit),$"Undersized street at {point}");
}
Console.WriteLine($"Verified {expected.Count} two-way terminal exits, {installed.Length} exits total, {final.SurfaceRoads.Length} surface links");
Console.WriteLine($"{reload.Infrastructure.Edges.Count(e=>e.Kind==freeway)} highway sections, {installed.Skip(exits.Length).Count(e=>e.Ramps!.Value.Entry==3600)} new high-capacity pairs");
Console.WriteLine($"Staged SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(stage+"/city.json")))}");
