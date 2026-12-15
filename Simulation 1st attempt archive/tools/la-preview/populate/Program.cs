using Megablock;
using System.Globalization;
using System.Security.Cryptography;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string output = "tools/la-preview/out";
const string stage = output + "/populate";
const string source = output + "/highways/verified.json";
void Check(bool valid, string error)
{
    if (!valid) throw new InvalidDataException(error);
}
Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))) ==
    "97CF3544E6D31382739451846E8F976E74C645EF4F6123B4CD72A1A2649CF845", "Unexpected highway baseline");
Directory.CreateDirectory(stage);
foreach (var folder in new[] {"roads", "zones", "templates"})
{
    Directory.CreateDirectory($"{stage}/{folder}");
    // Refresh generated copies from the shared library, including LA 15–17.
    foreach (var path in Directory.EnumerateFiles($"data/{folder}", "*.json"))
        File.Copy(path, $"{stage}/{folder}/{Path.GetFileName(path)}", overwrite:true);
}
File.Copy(source, stage + "/city.json", true);
var loaded = ProjectStore.Load(stage);
Check(!loaded.Warnings.Any(), string.Join("\n",loaded.Warnings));
var city = loaded.Session.City;
var library = loaded.Session.Library;
var designs = library.All.Where(b=>b.Name.StartsWith("LA ",StringComparison.Ordinal)).ToDictionary(b=>b.Name);
var seen = new HashSet<(int,int)>();
var rows = File.ReadLines(output + "/tiles.csv").Skip(1);
foreach (var line in rows)
{
    var fields = line.Split(',');
    int x = int.Parse(fields[0]), y = int.Parse(fields[1]), design = int.Parse(fields[4]);
    Check(x is >=0 and <256 && y is >=0 and <256 && seen.Add((x,y)), "Invalid tile");
    if (design == 0) continue;
    var block = designs[$"LA {design:00} {fields[5]}"];
    Check(block.Width==256 && block.Height==256 && design is >=1 and <=17, "Unexpected size or design");
    if (!StampRules.CanPlaceIntoCity(city,library,block.Id,x*256,y*256,out var error))
        throw new InvalidDataException(error);
    // Each coordinate occurs once and every template fills exactly one tile.
    var stats = block.Stats;
    double capacity=JobSites.From(stats).Total;
    double residents = double.Parse(fields[6]), homes = double.Parse(fields[7]), jobs = double.Parse(fields[8]);
    double housing = stats.Dwellings is >0 ? Math.Min(1,homes/stats.Dwellings.Value) : 1;
    double workplaces = capacity>0 ? Math.Min(1,jobs/capacity) : 1;
    double people = homes>0 ? residents*Math.Min(1,(stats.Dwellings??0)/homes) : 0;
    var stock = BlockStock.Full(stats,city.Year,new PlacementDensity(housing,workplaces)) with { Residents=people };
    Check(Math.Abs((stock.BuiltHomes??0)-double.Parse(fields[14]))<.51 &&
        Math.Abs(stock.BuiltJobs.Total-double.Parse(fields[15]))<.51, "Design mismatch");
    city.Placements.Add(new Placement(block.Id,x*256,y*256){Stock=stock});
}
Check(seen.Count==65536 && city.Placements.Count==12726, "Incomplete map");
// Optionally preserve the original placement IDs and legacy construction units.
// Only the unedited opening is eligible. Never rewrite a live city here.
if (args.Length!=0)
{
    Check(args.Length==2 && args[0]=="--migrate-opening","Expected --migrate-opening <opening city.json>");
    Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[1]))) ==
        "936EFF7DC2209030B6C48F4256E3A6507279975738CCB3092EE1B089D60672BB","Unexpected opening save");
    var warnings=new List<string>();
    var original=ProjectStore.ParseCity(File.ReadAllText(args[1]),warnings);
    Check(warnings.Count==0 && original.Placements.Count==city.Placements.Count,"Invalid opening save");
    for (int i=0;i<city.Placements.Count;i++)
    {
        var p=original.Placements[i];
        var old=p.Stock!;
        var target=city.Placements[i];
        var cap=target.Stock!;
        Check((p.X,p.Y,p.TemplateId)==(target.X,target.Y,target.TemplateId) &&
            old.Residents==cap.Residents && old.BuiltJobs==cap.BuiltJobs && old.ActiveJobs==cap.ActiveJobs &&
            Math.Abs((old.BuiltHomes??0)-(cap.BuiltHomes??0))<1e-7,"Opening stock mismatch");
        original.Placements[i]=p with { Stock=old with {
            Density=cap.Density, ZonedResidents=old.BuiltResidents, ZonedHomes=cap.ZonedHomes,
            ZonedBySize=cap.ZonedBySize, ZonedJobs=old.BuiltJobs } };
    }
    city=original;
}
city.Reconcile(library);
var json = ProjectStore.CityJson(city);
File.WriteAllText(stage+"/city.json",json);
var reloaded = ProjectStore.Load(stage);
Check(!reloaded.Warnings.Any(),string.Join("\n",reloaded.Warnings));
var test = reloaded.Session.City;
Check(test.Placements.Count==12726 && test.Placements.Select(p=>p.TemplateId).Distinct().Count()==17,"Missing blocks");
Check(test.Placements.All(p=>p.Stock!=null) && test.Displaced==default,"Invalid stock");
Check(test.Infrastructure.Links().Length==819 && test.HighwayJunctions.Count==84 && test.HighwayExits.Count==0,"Highway change");
Check(TrafficDemand.CaptureParcels(test,reloaded.Session.Library).Length==12726,"Parcel capture failed");
var stocks = test.Placements.Select(p=>p.Stock!).ToArray();
Check(stocks.All(s=>s.Density!=null && s.ZonedResidents==s.BuiltResidents &&
    s.ZonedJobs==s.BuiltJobs && s.BuiltJobs==s.ActiveJobs),"Unused opening capacity");
Console.WriteLine($"{stocks.Length} placements, {stocks.Sum(s=>s.Residents):N2} residents, {stocks.Sum(s=>s.BuiltHomes):N2} homes, {stocks.Sum(s=>s.ActiveJobs.Total):N2} jobs");
Check(ProjectStore.CityJson(test)==json,"Reload changed city");
Console.WriteLine("Reload stable. Staged only.");
