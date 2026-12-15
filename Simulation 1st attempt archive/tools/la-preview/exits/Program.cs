using Megablock;
using System.Security.Cryptography;

const string root = "tools/la-preview/out";
const string stage = root+"/exits";
void Check(bool ok,string message)
{
    if (!ok) throw new InvalidDataException(message);
}

var path=args.Length>0 ? args[0] : "data/city.json";
Directory.CreateDirectory(stage);
foreach (var folder in new[] {"roads","templates","zones"})
{
    Directory.CreateDirectory($"{stage}/{folder}");
    foreach (var f in Directory.EnumerateFiles("data/"+folder,"*.json"))
        File.Copy(f,$"{stage}/{folder}/{Path.GetFileName(f)}",true);
}
File.Copy(path,stage+"/city.json",true);
CityDocument Load()
{
    var loaded=ProjectStore.Load(stage);
    Check(!loaded.Warnings.Any(),string.Join("\n",loaded.Warnings));
    return loaded.Session.City;
}
var input=ProjectStore.Load(stage);
Check(!input.Warnings.Any(),string.Join("\n",input.Warnings));
var city=input.Session.City;
Check(city.Year==2019 && city.Placements.Count==12726 && city.HighwayExits.Count==0 &&
    city.Infrastructure.Links().Length==819 && city.HighwayJunctions.Count==84 &&
    city.PreviousTurn==null && city.PerimeterRoads.Count==0,"Expected populated unedited opening");
Check(File.ReadAllText(path)==ProjectStore.CityJson(city),"Opening changed on load");
var parcels=TrafficDemand.CaptureParcels(city,input.Session.Library);
var sites=File.ReadLines(root+"/highways/exits.csv").Skip(1).Select(line=>
{
    var values=line.Split(',').Skip(1).Take(8).Select(int.Parse).ToArray();
    var e=new HighwayExit(values[0],values[1],values[2],values[3],
        new(values[4],values[5]),values[6]==0 ? null : new RampPair(values[6],values[7]));
    Check(e.Valid && (values[6]!=0 || values[7]==0),"Invalid ramp pair");
    return e;
}).ToArray();
Check(sites.Length==813 && sites.Select(e=>(e.X,e.Y)).Distinct().Count()==sites.Length,"Missing or duplicate sites");
city.HighwayExits.AddRange(sites);
var plan=HighwayPlan.Capture(city,parcels);
Check(plan.Exits.SequenceEqual(sites),"Rejected exits: "+string.Join(", ",sites.Except(plan.Exits).Take(6)));
var json=ProjectStore.CityJson(city);
File.WriteAllText(stage+"/city.json",json);
var reloaded=Load();
Check(ProjectStore.CityJson(reloaded)==json && reloaded.HighwayExits.SequenceEqual(sites),"Exit round trip");
reloaded.HighwayExits.Clear();
Check(ProjectStore.CityJson(reloaded)==File.ReadAllText(path),"Unexpected non-exit changes");

var graph=BoulevardGraph.FromParcels(parcels,city.Traffic,plan,city.PerimeterRoads);
var links=graph.Links;
Check(links.All(l=>l.LengthMeters>0 && l.TimeSeconds>0 && l.CapacityPerHour>0),"Empty link");
Check(links.Count(l=>l.Kind==RoadKind.Connector)==498,"Interchange changed");
var ramps=links.Where(l=>l.Kind==RoadKind.Ramp).ToArray();
Check(ramps.Length==2854 && ramps.Length==sites.Sum(s=>s.Reverse.HasValue ? 4 : 2),"Missing ramp links");
var at=ramps.ToLookup(l=>graph.Nodes[l.From]);
var streets=new HashSet<int>();
foreach (var s in sites)
{
    var rampsHere=at[new(s.X,s.Y)].ToArray();
    var g=rampsHere.Select(r=>r.From).Distinct().Single(n=>graph.Outgoing[n].Any(i=>links[i].Kind==RoadKind.Boulevard));
    streets.Add(g);
    foreach (var side in s.Reverse.HasValue ? new[]{1,-1} : new[]{0})
    {
        var pair=side<0 ? s.Reverse!.Value : s.Ramps!.Value;
        var entry=rampsHere.Single(l=>l.From==g && l.RampSide==side);
        var exit=rampsHere.Single(l=>l.To==g && l.RampSide==side);
        Check(entry.CapacityPerHour==pair.Entry && exit.CapacityPerHour==pair.Exit,"Ramp service changed");
        Check(graph.Outgoing[entry.To].Any(i=>links[i].Kind==RoadKind.Highway && links[i].CapacityPerHour>=pair.Entry) &&
              graph.Incoming[exit.From].Any(i=>links[i].Kind==RoadKind.Highway && links[i].CapacityPerHour>=pair.Exit),
              "Missing or undersized freeway arm");
    }
    var supply=graph.Outgoing[g].Select(i=>links[i]).Where(l=>l.Kind==RoadKind.Boulevard).Sum(l=>l.CapacityPerHour);
    Check(supply>=rampsHere.Where(l=>l.From==g).Sum(l=>l.CapacityPerHour) &&
          supply>=rampsHere.Where(l=>l.To==g).Sum(l=>l.CapacityPerHour),"Insufficient street cross-section");
}

// Both directions from a single reference prove pairwise reachability.
HashSet<int> Reach(bool reverse)
{
    var seen=new HashSet<int>();
    var todo=new Queue<int>();
    todo.Enqueue(streets.First());
    while(todo.TryDequeue(out var n))
        if(seen.Add(n))
            foreach(var i in (reverse ? graph.Incoming[n] : graph.Outgoing[n]))
                todo.Enqueue(reverse ? links[i].From : links[i].To);
    return seen;
}
var both=Reach(false);
both.IntersectWith(Reach(true));
Check(streets.IsSubsetOf(both),"Disconnected ramp");
int connected=graph.Gates.Count(g=>g.AccessNodes.Any(both.Contains));
Console.WriteLine($"{sites.Length} sites, {sites.Count(s=>s.Reverse!=null)} directional, {ramps.Length} directed ramp links");
Console.WriteLine($"{connected}/{parcels.Length} blocks in the same round-trip component as all exits");
Console.WriteLine("Validated staging only: "+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(stage+"/city.json"))));
