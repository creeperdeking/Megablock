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
    "170FE67FA354C421CD103BB1A59F5BCD807396E6448E32690476BA7190BD1975", "Unexpected highway baseline");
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
    double Count(int column)
    {
        double n = double.Parse(fields[column]);
        Check(double.IsFinite(n) && n >= 0, $"Invalid source count at {x},{y}");
        return n;
    }
    var counts = new SourceCounts(Count(6), Count(7), Count(8), Count(9), Count(10), Count(11), Count(12));
    city.Placements.Add(new Placement(block.Id,x*256,y*256) { Source = counts });
}
Check(seen.Count==65536 && city.Placements.Count==12726, "Incomplete map");
var json = ProjectStore.CityJson(city);
File.WriteAllText(stage+"/city.json",json);
var reloaded = ProjectStore.Load(stage);
Check(!reloaded.Warnings.Any(),string.Join("\n",reloaded.Warnings));
var test = reloaded.Session.City;
Check(test.Placements.Count==12726 && test.Placements.Select(p=>p.TemplateId).Distinct().Count()==17,"Missing blocks");
Check(test.Placements.All(p=>p.Source!=null),"Missing source counts");
Check(test.Infrastructure.Links().Length==819 && test.HighwayJunctions.Count==84 && test.HighwayExits.Count==0,"Highway change");
Check(MapParcels.CaptureParcels(test,reloaded.Session.Library).Length==12726,"Parcel capture failed");
var totals = test.SourceTotals();
Console.WriteLine($"{test.Placements.Count} placements, {totals.Residents:N2} residents, {totals.Homes:N2} homes, {totals.Jobs:N2} jobs");
Check(ProjectStore.CityJson(test)==json,"Reload changed city");
Console.WriteLine("Reload stable. Staged only.");
