using Megablock;
using System.Security.Cryptography;

const string stage="tools/la-preview/out/streets";
const string input="tools/la-preview/streets/roads.csv";
string source=args.Length==0 ? "data/city.json" : args[0];
void Check(bool ok,string message)
{
    if (!ok) throw new InvalidDataException(message);
}

Directory.CreateDirectory(stage);
foreach (string folder in new[]{"zones","templates","roads"})
{
    Directory.CreateDirectory($"{stage}/{folder}");
    foreach (var f in Directory.EnumerateFiles($"data/{folder}","*.json"))
        File.Copy(f,$"{stage}/{folder}/{Path.GetFileName(f)}",true);
}
File.Copy(source,stage+"/city.json",true);
EditorSession Load()
{
    var loaded=ProjectStore.Load(stage);
    Check(!loaded.Warnings.Any(),string.Join("\n",loaded.Warnings));
    return loaded.Session;
}

var s=Load();
var city=s.City;
var network=city.Infrastructure;
Check(city.Year==2019 && city.Placements.Count==12726 && city.PreviousTurn==null &&
    network.Edges.Count==819 && city.HighwayJunctions.Count==84 && city.HighwayExits.Count==813 &&
    city.PerimeterRoads.Count==0 && network.Edges.All(e=>e.Kind==InfrastructureKind.Highway),
    "Expected the LA opening after the local freeway exits stage");
var before=ProjectStore.CityJson(city);
Check(before==File.ReadAllText(source),"Opening changed on load");
var originalNodes=network.Nodes.ToArray();
var originalEdges=network.Edges.ToArray();
var streets=new List<InfrastructureLink>();
int step=SimConstants.InfrastructureCells;
double length=0;
foreach (var line in File.ReadLines(input).Skip(1))
{
    var row=line.Split(',').Select(int.Parse).ToArray();
    Check(row.Length==5 && row.Take(4).All(n=>n>=0 && n<=512),"Invalid grid position");
    int x=row[0]*step,y=row[1]*step,u=row[2]*step,v=row[3]*step;
    Check(RoadStroke.Project(row[0],row[1],row[2],row[3])==(row[2],row[3]),"Invalid stroke");
    var road=new InfrastructureLink(InfrastructureKind.SurfaceRoad,x,y,u,v,new(row[4],row[4]));
    var error=SurfaceRoad.Check(road,city,s.Library);
    Check(error==null,$"{line}: {error}");
    Check(network.TryConnect(road.Kind,x,y,u,v,road.Lanes),"Could not place "+line);
    streets.Add(road);
    length+=Math.Sqrt((double)(u-x)*(u-x)+(double)(v-y)*(v-y))*SimConstants.CellSizeMeters;
}
Check(streets.Count==342,"Incomplete route list");
Check(network.Nodes.Take(originalNodes.Length).SequenceEqual(originalNodes) &&
      network.Edges.Take(originalEdges.Length).SequenceEqual(originalEdges),"Changed freeway geometry");
var json=ProjectStore.CityJson(city);
network.Restore(originalNodes,originalEdges);
Check(ProjectStore.CityJson(city)==before,"Changed original city");
File.WriteAllText(stage+"/city.json",json);

var reload=Load();
Check(ProjectStore.CityJson(reload.City)==json,"Reload changed saved geometry");
var parcels=TrafficDemand.CaptureParcels(reload.City,reload.Library);
Check(parcels.Length==12726,"Missing block gates");
var plan=HighwayPlan.Capture(reload.City,parcels);
Check(plan.Exits.SequenceEqual(city.HighwayExits),"Lost or changed a freeway exit");
Check(plan.SurfaceRoads.All(r=>r.Lanes.HasValue && SurfaceRoad.Valid(r.Lanes.Value)),"Lost lane settings");
var graph=BoulevardGraph.FromParcels(parcels,city.Traffic,plan,city.PerimeterRoads);
var links=graph.Links;
Check(links.Count(l=>l.Kind==RoadKind.Ramp)==2854 && links.Count(l=>l.Kind==RoadKind.Connector)==498,
      "Changed ramps or interchange turns");
Check(links.All(l=>l.LengthMeters>0 && l.TimeSeconds>0 && l.CapacityPerHour>0),"Empty link");
var local=links.Where(l=>l.Kind==RoadKind.Boulevard).ToArray();
Check(local.Select(l=>(l.From,l.To)).Distinct().Count()==local.Length,"Parallel street capacity");
var start=links.First(l=>l.Kind==RoadKind.Ramp).From;
HashSet<int> Reach(bool reverse)
{
    var seen=new HashSet<int>();
    var todo=new Queue<int>();
    todo.Enqueue(start);
    while (todo.TryDequeue(out var n))
        if (seen.Add(n))
            foreach (int i in reverse ? graph.Incoming[n] : graph.Outgoing[n])
                todo.Enqueue(reverse ? links[i].From : links[i].To);
    return seen;
}
var both=Reach(false);
both.IntersectWith(Reach(true));
var missing=Enumerable.Range(0,parcels.Length).Where(i=>!graph.Gates[i].AccessNodes.Any(both.Contains)).ToArray();
Console.WriteLine($"{streets.Count} strokes, {plan.SurfaceRoads.Length} sections, {length/1000:F3} km");
Console.WriteLine($"{parcels.Length-missing.Length}/{parcels.Length} blocks have round-trip road access");
foreach (int i in missing) Console.WriteLine($"Detached tile {parcels[i].X/256},{parcels[i].Y/256}");
Check(missing.Length==5 && missing.All(i=>parcels[i].X/256 is >=15 and <=20 &&
    parcels[i].Y/256 is >=182 and <=190),"Unexpected disconnected blocks");
var byPoint=both.Select(i=>graph.Nodes[i]).ToHashSet();
Check(plan.SurfaceRoads.All(r=>byPoint.Contains(new(r.X0,r.Y0)) && byPoint.Contains(new(r.X1,r.Y1))),
      "Disconnected surface road");
Console.WriteLine($"Offshore residents {missing.Sum(i=>parcels[i].Population):F2}, positions {missing.Sum(i=>parcels[i].Jobs):F2}");
Console.WriteLine("Validated staging only: "+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(stage+"/city.json"))));
