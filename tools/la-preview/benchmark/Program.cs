using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Globalization;
using Megablock;

namespace Megablock;

static class Probe
{
    internal sealed class InsufficientMemory : Exception {}
    internal static bool Sampling;
    static readonly Stopwatch Clock=new();
    static readonly Dictionary<string,double> Times=new();
    static double last;
    static int prices;
    internal static long Proposals,Passes;
    internal static double OfferTime,AcceptTime;
    static long allocated;
    const long GiB=1L<<30;

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx([In,Out] ulong[] status);

    static long Available()
    {
        if (!OperatingSystem.IsWindows()) return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes-GC.GetTotalMemory(false);
        var status=new ulong[8];
        status[0]=64;
        if (!GlobalMemoryStatusEx(status)) throw new InvalidOperationException("Memory status unavailable");
        Console.WriteLine($"RAM free {status[2]/(double)GiB:F3} GiB, available commit {status[4]/(double)GiB:F3} GiB");
        return (long)status[4];
    }
    internal static void Mark(string name)
    {
        double now=Clock.Elapsed.TotalSeconds;
        Times[name]=Times.GetValueOrDefault(name)+now-last;
        last=now;
        if (name=="round setup") prices++;
        if (name is "round setup" or "snapshot" or "build graph" or "finish pricing" or "graph and shortest paths" or "network setup" or "travel matrices" or "junctions")
            Console.WriteLine($"{now:F3}s {name}, prices started {prices}, working set {Environment.WorkingSet/1e6:F1} MB");
    }
    internal static void BeforeMatrices(BoulevardGraph g,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
    {
        Mark("network key");
        long n=parcels.Length, matrices=16*n*n;
        long homes=parcels.Count(p=>p.Workers(settings.EmployedResidentPercent/100.0)>0);
        long jobs=parcels.Count(p=>p.Jobs>0);
        long offsets=4*n*(g.Nodes.Length+n+1);
        int size=Unsafe.SizeOf<WorkDirection.Leg>();
        Console.WriteLine($"Nodes {g.Nodes.Length}, links {g.Links.Length}, parcels {n}, before screening {homes} worker origins, {jobs} job destinations.");
        Console.WriteLine($"Matrix payload {matrices} B, policy offsets {offsets} B. Leg size {size} B, two directions at opening counts {2*size*homes*jobs} B.");
        long available=Available();
        long budget=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes-GC.GetTotalMemory(false);
        Console.WriteLine($"Managed heap budget remaining {budget/(double)GiB:F3} GiB");
        Mark("memory check");
        if (matrices+offsets>Math.Min(available,budget))
        {
            Console.WriteLine("STOP before dense allocation. Even the two matrices plus policy offsets exceed memory. Starting separate route sample.");
            Sampling=true;
            _=new AccessRoutes(g,token);
            throw new InvalidOperationException("Incomplete route sample");
        }
    }
    internal static void SampleDone(int count,long bytes,int total) =>
        Console.WriteLine($"Sample {count} of {total}, array payload {bytes} B. Estimated retained policies {bytes/(double)count*total/GiB:F3} GiB excluding headers.");
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        string folder="tools/la-preview/out/benchmark/"+Guid.NewGuid().ToString("N");
        bool district=args.Contains("--district");
        string source=args.Where(x=>x!="--district").SingleOrDefault()??"data/city.json";
        Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} {source} {folder}");
        Directory.CreateDirectory(folder);
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var sub in new[]{"roads","templates","zones"})
        {
            Directory.CreateDirectory($"{folder}/{sub}");
            foreach (var f in Directory.GetFiles($"data/{sub}","*.json").Order(StringComparer.Ordinal))
            {
                string dest=$"{folder}/{sub}/{Path.GetFileName(f)}";
                File.Copy(f,dest);
                digest.AppendData(File.ReadAllBytes(dest));
            }
        }
        File.Copy(source,folder+"/city.json");
        Console.WriteLine($"City {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(folder+"/city.json")))} library {Convert.ToHexString(digest.GetHashAndReset())}");
        Available();
        long t=Stopwatch.GetTimestamp();
        var loaded=ProjectStore.Load(folder);
        if (loaded.Warnings.Any()) throw new InvalidDataException(string.Join("\n",loaded.Warnings));
        var s=loaded.Session;
        Console.WriteLine($"Input load {Stopwatch.GetElapsedTime(t).TotalSeconds:F3}s. Bins {TrafficSettings.Steps} x {TrafficSettings.Minutes*60}s");
        if (district)
        {
            var city=s.City;
            city.Placements.RemoveAll(p=>p.X<92*256||p.X>=108*256||p.Y<118*256||p.Y>=134*256);
            var net=city.Infrastructure;
            var ids=net.Nodes.Where(n=>n.X>=92*256&&n.X<=108*256&&n.Y>=118*256&&n.Y<=134*256).Select(n=>n.Id).ToHashSet();
            var edges=net.Edges.Where(e=>ids.Contains(e.From)&&ids.Contains(e.To)).ToArray();
            var used=edges.SelectMany(e=>new[]{e.From,e.To}).ToHashSet();
            net.Restore(net.Nodes.Where(n=>used.Contains(n.Id)).ToArray(),edges);
            city.PruneHighways(s.Library);
            city.PrunePerimeterRoads(s.Library);
            Console.WriteLine($"Isolated district x92-107 y118-133 {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ProjectStore.CityJson(city))))}");
        }
        var mode=TurnSnapshot.DefaultHiring;
        if (mode!=(NetworkMode.Spillback,true)) throw new InvalidOperationException("Recheck default method");
        Console.WriteLine($"Load including setup {Stopwatch.GetElapsedTime(t).TotalSeconds:F3}s. Year {s.City.Year}, {s.City.Placements.Count} blocks, {s.City.Infrastructure.Edges.Count} edges, {s.City.HighwayExits.Count} exits. Round limit {EmploymentFeedback.RoundLimit(true,mode.Mode)}");
        allocated=GC.GetTotalAllocatedBytes(true);
        Clock.Start();
        try
        {
            var snap=new TurnSnapshot(s.City,s.Library);
            var result=snap.Calculate(evolve:true);
            Mark("final review and development");
            if (!snap.Commit(s,result)) throw new InvalidOperationException("Commit failed");
            Mark("in-memory commit");
            Clock.Stop();
            var c=result.Plan.Congestion!;
            Console.WriteLine($"Completed {s.City.Year} in {Clock.Elapsed.TotalSeconds:F4}s. Rounds {result.Rounds.Length}, settled {result.Settled}, warm {result.Warm}, queued {c.Spillback?.Queued}, held {c.Spillback?.Held}, outstanding {c.Outstanding}, residual offers {c.ResidualOffers}, deferred {c.Deferred}, unmet shopping {result.Review?.UnmetShopping??c.UnmetShopping}");
            return 0;
        }
        catch (InsufficientMemory)
        {
            Console.WriteLine("Incomplete full turn. Sample does not produce a forecast.");
            return 2;
        }
        finally
        {
            Clock.Stop();
            Console.WriteLine($"All allocation passes {Passes}, proposals {Proposals}. Nested totals across markets, propose {OfferTime:F4}s, accept {AcceptTime:F4}s");
            Console.WriteLine($"Cumulative managed allocation {(GC.GetTotalAllocatedBytes(true)-allocated)/1e6:F1} MB, peak process working set {Process.GetCurrentProcess().PeakWorkingSet64/1e6:F1} MB");
            foreach (var pair in Times.OrderByDescending(x=>x.Value)) Console.WriteLine($"{pair.Value,10:F5} s  {pair.Key}");
        }
    }
}
public static partial class TrafficDemand
{
    static partial void Proposals(int iteration,int count)
    {
        Probe.Passes++;
        Probe.Proposals+=count;
    }
}
public sealed partial record EmploymentFeedback { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class WorkNetwork { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class SpillbackStudy { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class FractionalHiring { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class Market { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
