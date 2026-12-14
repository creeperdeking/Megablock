using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Globalization;
using Megablock;

namespace Megablock;

static class Probe
{
    internal sealed class DiagnosticStop : Exception {}
    static bool routesOnly;
    static readonly Stopwatch Clock=new();
    internal static bool TimingTurn => Clock.IsRunning;
    static readonly Dictionary<string,double> Times=new();
    static double last;
    static int prices;
    internal static long Proposals,Passes;
    internal static double OfferTime,AcceptTime,ExchangeTime,FinishTime;
    static long allocated;
    const long GiB=1L<<30;

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx([In,Out] ulong[] status);

    static long Available(bool report=true)
    {
        if (!OperatingSystem.IsWindows()) return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes-GC.GetTotalMemory(false);
        var status=new ulong[8];
        status[0]=64;
        if (!GlobalMemoryStatusEx(status)) throw new InvalidOperationException("Memory status unavailable");
        if (report) Console.WriteLine($"RAM free {status[2]/(double)GiB:F3} GiB, available commit {status[4]/(double)GiB:F3} GiB");
        return (long)status[4];
    }
    internal static void Mark(string name)
    {
        double now=Clock.Elapsed.TotalSeconds;
        Times[name]=Times.GetValueOrDefault(name)+now-last;
        last=now;
        if (name=="round setup") prices++;
        if (prices==0 && name is ("hiring" or "reservation pay" or "payroll"))
            Console.WriteLine($"{now:F3}s opening {name}, {Proposals} proposals, generate {OfferTime:F3}s, accept {AcceptTime:F3}s, exchange {ExchangeTime:F3}s, finalize rows {FinishTime:F3}s, managed {GC.GetTotalMemory(false)/1e6:F1} MB");
        if (name=="graph and shortest paths")
            Console.WriteLine($"Routing substeps: search {RouteSeconds[0]:F3}s, sort {RouteSeconds[1]:F3}s, choices {RouteSeconds[2]:F3}s, packed gates and times {RouteSeconds[3]:F3}s, pack {RouteSeconds[4]:F3}s, direct trees {RouteSeconds[5]:F3}s");
        if (name is "free assignment" or "opening assignment" or "opening shopping costs" or "opening shop allocation" or "opening market")
            Console.WriteLine($"Cumulative allocation through {name}: {Proposals} proposals, generate {OfferTime:F3}s, accept {AcceptTime:F3}s, exchange {ExchangeTime:F3}s, finalize rows {FinishTime:F3}s");
        if (name=="departures and parking" && routesOnly) throw new DiagnosticStop();
        if (name is "adaptive grid" or "departures and parking" or "free assignment" or "opening assignment" or "round setup" or "snapshot" or "build graph" or "finish pricing" or "graph and shortest paths" or "network setup" or "travel matrices" or "junctions" or "opening shopping costs" or "opening shop allocation" or "market setup" or "opening market")
            Console.WriteLine($"{now:F3}s {name}, prices started {prices}, working set {Environment.WorkingSet/1e6:F1} MB");
    }
    internal static void BeforeMatrices(BoulevardGraph g,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
    {
        Mark("network key");
        long n=parcels.Length;
        Console.WriteLine($"Nodes {g.Nodes.Length}, links {g.Links.Length}, parcels {n}, directed table {8*n*n} B");
        Console.WriteLine($"Residents {parcels.Sum(p=>p.Population):F3}, active jobs {parcels.Sum(p=>p.Jobs):F3}, workers {parcels.Sum(p=>p.Workers(settings.EmployedResidentPercent/100)):F3}, parking {parcels.Sum(p=>p.Parking?.Supply.Total??0):F3}");
        Available();
        Mark("memory check");
    }
    private static readonly double[] RouteSeconds=new double[6];
    internal static void RouteTime(ref long start,int stage)
    {
        long end=Stopwatch.GetTimestamp();
        RouteSeconds[stage]+=Stopwatch.GetElapsedTime(start,end).TotalSeconds;
        start=end;
    }
    internal static void Progress(int destinations,long packed)
    {
        Console.WriteLine($"{Clock.Elapsed.TotalSeconds:F2}s destinations {destinations}, policy bytes {packed}, managed {GC.GetTotalMemory(false)/1e6:F1} MB, working set {Environment.WorkingSet/1e6:F1} MB");
    }
    internal static void ProgressOffers(int iteration,int count) =>
        Console.WriteLine($"{Clock.Elapsed.TotalSeconds:F2}s allocation pass {iteration+1}, {count} offers, managed {GC.GetTotalMemory(false)/1e6:F1} MB");

    private static bool auditOpening;
    private static int? firstOffers,expectedOffers;
    private static long auditedOffers;
    private static string? freeTable;
    internal static void AuditFreeTable(TravelTable homeward,string phase,CancellationToken token)
    {
        if (!auditOpening) return;
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var read=homeward.RowReader();
        for (int h=0;h<homeward.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(MemoryMarshal.AsBytes(read(h).AsSpan()));
        }
        string signature=Convert.ToHexString(hash.GetHashAndReset());
        Console.WriteLine($"Free table after {phase}: {signature}");
        freeTable??=signature;
        if (freeTable!=signature) throw new InvalidDataException($"Free travel times changed after {phase}.");
    }

    internal static bool AuditTier => auditOpening && (firstOffers==null || expectedOffers!=null);
    internal static void AuditRow(int h,double[] jobs,Func<int,int,bool> allowed,Func<int,int,double> cost,
        double tau,List<(int Destination,double Weight)> weights)
    {
        const double tiny=SimulationParameters.Solver.Tolerance;
        int seen=0;
        for (int j=0;j<jobs.Length;j++)
        {
            if (jobs[j]<=tiny || !allowed(h,j)) continue;
            double weight=TrafficDemand.Gravity(jobs[j],cost(h,j),tau);
            if (weight<=0) continue;
            if (seen>=weights.Count || weights[seen]!=(j,weight))
                throw new InvalidDataException($"Offer mismatch at home {h}, site {j}, position {seen} in {weights.Count}, expected weight {weight:R}");
            seen++;
        }
        if (seen!=weights.Count) throw new InvalidDataException($"Unexpected extra offers at home {h}.");
        auditedOffers+=seen;
    }

    internal static void RecordInitial(int iteration,int count)
    {
        if (!auditOpening || iteration!=0) return;
        if (AuditTier)
        {
            Console.WriteLine($"Direct per-home enumeration {auditedOffers}, generated {count}");
            if (auditedOffers!=count) throw new InvalidDataException("Proposal buffer count differs from checked rows.");
            auditedOffers=0;
        }
        firstOffers??=count;
        if (expectedOffers is not {} expected) return;
        Console.WriteLine($"Opening allocation generated {count} offers, expected {expected}");
        if (expected!=count) throw new InvalidDataException("Opening offer count disagrees with direct enumeration.");
        expectedOffers=null;
    }

    // Independently enumerate the highest tier on a cold developing opening.
    // Include empty and unassigned pairs when checking all parking increments.
    internal static void CheckOpening(WorkAccess free,TravelTable a,TravelTable b,bool warm,CancellationToken token)
    {
        if (!auditOpening) return;
        if (warm) throw new InvalidOperationException("The opening audit requires a cold save.");
        Mark("opening cost tables");
        AuditFreeTable(free.Homeward,"parking costs",token);
        var parcels=free.Parcels;
        int n=parcels.Length,prior=0,after=0;
        var am=a.RowReader();
        var pm=b.RowReader();
        var original=free.CostReader();
        const double tiny=SimulationParameters.Solver.Tolerance;
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            var outRow=am(h);
            var backRow=pm(h);
            double workers=free.Workforce[h]*(parcels[h].Parking?.WorkerShare??1)*parcels[h].Qualifications!.Workers.VeryHigh;
            for (int j=0;j<n;j++)
            {
                var old=original(h,j);
                var current=new Commute(outRow[j],backRow[j]);
                var increment=BlockParking.Costs(parcels[h].Parking,parcels[j].Parking);
                if (current.Out!=old.Out+increment.Out || current.Back!=old.Back+increment.Back ||
                    current.Out<old.Out || current.Back<old.Back)
                    throw new InvalidDataException($"Invalid parking cost at {h}/{j}: {old} -> {current}");
                if ((j&255)==(h&255) && (old!=free.Cost(h,j) || current!=new Commute(a[h][j],b[h][j])))
                    throw new InvalidDataException($"Row differs from direct travel table at {h}/{j}.");
                if (workers<=tiny || free.Jobs[j]*parcels[j].Qualifications!.Required.VeryHigh<=tiny) continue;
                if (old.HiringEligibility==WorkEligibility.Feasible) prior++;
                if (current.HiringEligibility==WorkEligibility.Feasible) after++;
            }
        }
        Console.WriteLine($"Parking checked {(long)n*n} pairs. Highest tier free offers {firstOffers}, enumerated {prior}, with parking {after}");
        if (firstOffers!=prior || after>prior) throw new InvalidDataException("Free offer count failed the opening audit.");
        expectedOffers=after;
        Mark("opening audit");
    }

    // Cold-run comparison on small districts. Only wall-clock fields are omitted.
    private static void Fingerprint(EmploymentFeedback r)
    {
        var a=r.Plan;
        var options=new System.Text.Json.JsonSerializerOptions
        {
            IncludeFields=true,
            NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            a.Limited,a.Shops,a.Economy,a.JobsFrom,a.WorkersFor,r.Census,r.Behaviour,
            r.Departures,r.Growth!.Changes,r.Review,r.Expectations,
            Rounds=r.Rounds.Select(x=>x with {Seconds=0}),
            Out=Enumerable.Range(0,a.Parcels.Length).Select(i=>a.Outward[i].Copy()),
            Back=Enumerable.Range(0,a.Parcels.Length).Select(i=>a.Homeward[i].Copy())
        },options);
        Console.WriteLine($"Outcome SHA256 {Convert.ToHexString(SHA256.HashData(bytes))}");
    }

    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if (args is ["--shopping-kernel"]) return ShoppingBenchmark.Run();
        string folder="tools/la-preview/out/benchmark/"+Guid.NewGuid().ToString("N");
        auditOpening=args.Contains("--audit-opening");
        args=args.Where(x=>x!="--audit-opening").ToArray();
        routesOnly=args.Contains("--routes-only");
        bool timed=args.Contains("--ten-minutes");
        args=args.Where(x=>x!="--routes-only" && x!="--ten-minutes").ToArray();
        bool fingerprint=args.Contains("--fingerprint");
        args=args.Where(x=>x!="--fingerprint").ToArray();
        bool adaptive=args.Contains("--adaptive");
        bool preview=adaptive || args.Contains("--preview");
        args=args.Where(x=>x!="--adaptive" && x!="--preview").ToArray();
        bool suburban=args.Contains("--suburban");
        bool district=args.Contains("--district") || suburban;
        string source=args.Where(x=>x!="--district" && x!="--suburban").SingleOrDefault()??"data/city.json";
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
            var (left,top,right,bottom)=suburban ? (168,192,180,204) : (92,118,108,134);
            city.Placements.RemoveAll(p=>p.X<left*256||p.X>=right*256||p.Y<top*256||p.Y>=bottom*256);
            var net=city.Infrastructure;
            var ids=net.Nodes.Where(n=>n.X>=left*256&&n.X<=right*256&&n.Y>=top*256&&n.Y<=bottom*256).Select(n=>n.Id).ToHashSet();
            var edges=net.Edges.Where(e=>ids.Contains(e.From)&&ids.Contains(e.To)).ToArray();
            var used=edges.SelectMany(e=>new[]{e.From,e.To}).ToHashSet();
            net.Restore(net.Nodes.Where(n=>used.Contains(n.Id)).ToArray(),edges);
            city.PruneHighways(s.Library);
            city.PrunePerimeterRoads(s.Library);
            Console.WriteLine($"Isolated district x{left}-{right-1} y{top}-{bottom-1} {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ProjectStore.CityJson(city))))}");
        }
        var mode=TurnSnapshot.DefaultHiring;
        if (mode!=(NetworkMode.Spillback,true)) throw new InvalidOperationException("Recheck default method");
        Console.WriteLine($"Load including setup {Stopwatch.GetElapsedTime(t).TotalSeconds:F3}s. Year {s.City.Year}, {s.City.Placements.Count} blocks, {s.City.Infrastructure.Edges.Count} edges, {s.City.HighwayExits.Count} exits. Round limit {EmploymentFeedback.RoundLimit(true,mode.Mode)}");
        allocated=GC.GetTotalAllocatedBytes(true);
        using var stop=new CancellationTokenSource();
        bool lowMemory=false;
        using var guard=new Timer(_=>
        {
            if (Available(false)<512L*1024*1024)
            {
                lowMemory=true;
                stop.Cancel();
            }
        },null,1000,1000);
        Clock.Start();
        if (timed) stop.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            var snap=new TurnSnapshot(s.City,s.Library);
            var result=adaptive ? snap.CalculateAdaptive(token:stop.Token,onGrid:areas=>
            {
                Mark("adaptive grid");
                foreach (var group in areas.GroupBy(a=>a.Side))
                    Console.WriteLine($"{group.Key} cells wide: {group.Count()} areas, {group.Sum(a=>a.Members.Length)} memberships");
            }) : snap.Calculate(evolve:true,token:stop.Token);
            Mark("final review and development");
            if (!preview)
            {
                if (!snap.Commit(s,result)) throw new InvalidOperationException("Commit failed");
                Mark("in-memory commit");
            }
            Clock.Stop();
            var c=result.Plan.Congestion!;
            if (result.Behaviour is { } report)
                Console.WriteLine($"Residents {report.Residents:F3}, workers {report.Workforce:F3}, assigned {result.Plan.Limited.Assigned.Sum():F3}, departures {result.Departures.Sum(d=>d.People):F3}, commute {report.Commute.Mean:F2}s, below 90m {report.Commute.ShareBelow90:P2}, served visits {report.ServedVisits:F3}");
            Console.WriteLine($"Completed {(preview ? "preview" : "turn")} {s.City.Year} in {Clock.Elapsed.TotalSeconds:F4}s. Rounds {result.Rounds.Length}, settled {result.Settled}, warm {result.Warm}, queued {c.Spillback?.Queued}, held {c.Spillback?.Held}, outstanding {c.Outstanding}, residual offers {c.ResidualOffers}, deferred {c.Deferred}, unmet shopping {result.Review?.UnmetShopping??c.UnmetShopping}");
            if (fingerprint) Fingerprint(result);
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Console.WriteLine($"Incomplete turn at {Clock.Elapsed.TotalSeconds:F2}s. Stop reason {(lowMemory?"low available commit":"ten-minute benchmark limit")}. No city saved.");
            Mark("unfinished stage");
            return 3;
        }
        catch (DiagnosticStop)
        {
            Console.WriteLine("Stopped after departure screening and parking as requested. No assignment or forecast.");
            return 2;
        }
        finally
        {
            Clock.Stop();
            Console.WriteLine($"All allocation passes {Passes}, proposals {Proposals}. Nested totals across markets, propose {OfferTime:F4}s, accept {AcceptTime:F4}s, exchange {ExchangeTime:F4}s, finalize rows {FinishTime:F4}s");
            Console.WriteLine($"Cumulative managed allocation {(GC.GetTotalAllocatedBytes(true)-allocated)/1e6:F1} MB, peak process working set {Process.GetCurrentProcess().PeakWorkingSet64/1e6:F1} MB");
            foreach (var pair in Times.OrderByDescending(x=>x.Value)) Console.WriteLine($"{pair.Value,10:F5} s  {pair.Key}");
        }
    }
}
public static partial class TrafficDemand
{
    static long visitStart;
    static partial void VisitStage(string stage)
    {
        double seconds=Stopwatch.GetElapsedTime(visitStart).TotalSeconds;
        if (stage=="generate") Probe.OfferTime+=seconds;
        if (stage=="accept") Probe.AcceptTime+=seconds;
        if (stage=="finish") Probe.FinishTime+=seconds;
        visitStart=Stopwatch.GetTimestamp();
    }

    static partial void Proposals(int iteration,int count)
    {
        Probe.RecordInitial(iteration,count);
        Probe.Passes++;
        Probe.Proposals+=count;
        if (count>1000000 && Probe.TimingTurn) Probe.ProgressOffers(iteration,count);
    }
}
public sealed partial record EmploymentFeedback { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class WorkNetwork { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class SpillbackStudy { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class FractionalHiring { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
internal sealed partial class Market { static partial void Checkpoint(string stage)=>Probe.Mark(stage); }
