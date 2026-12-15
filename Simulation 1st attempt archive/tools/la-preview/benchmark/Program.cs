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
    static SimulationProfile? firstUpdate;
    static readonly Stopwatch Clock=new();
    internal static bool TimingTurn => Clock.IsRunning;
    static int prices;
    internal static long Proposals,Passes;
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
        if (firstUpdate!=null && name is "read actual shares" or "update expectations and shopping costs" or "work routes" or "updated market" or "shopping road admission")
            Console.WriteLine($"{now:F3}s {name}");
        if (name=="round setup")
        {
            prices++;
            if (firstUpdate!=null)
            {
                Console.WriteLine("Opening stages before feedback");
                Console.WriteLine(firstUpdate);
            }
        }
        if (name=="audit" && firstUpdate!=null)
        {
            Console.WriteLine($"First feedback update audited at {now:F3}s. No final review or commit.");
            throw new DiagnosticStop();
        }
        if (prices==0 && name is ("hiring" or "reservation pay" or "payroll"))
            Console.WriteLine($"{now:F3}s opening {name}, {Proposals} proposals, managed {GC.GetTotalMemory(false)/1e6:F1} MB");
        if (name=="departures and parking" && routesOnly) throw new DiagnosticStop();
        if (name is "adaptive grid" or "departures and parking" or "free assignment" or "opening assignment" or "round setup" or "snapshot" or "build graph" or "finish pricing" or "graph and shortest paths" or "network setup" or "travel matrices" or "junctions" or "opening shopping costs" or "opening shop allocation" or "market setup" or "employment cleared" or "opening market")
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
        AreaWork.AtGraph(g,parcels,settings,token);
        CombinedStudy.StudyAreas(g,parcels,settings,token);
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
        if (LabourGridStudy.Enabled) LabourGridStudy.Costs(free,a,b,warm,token);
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
    private static void Fingerprint(EmploymentFeedback r,string label="Outcome")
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
        Console.WriteLine($"{label} SHA256 {Convert.ToHexString(SHA256.HashData(bytes))}");
    }

    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if (args.SingleOrDefault(x=>x.StartsWith("--contracts=",StringComparison.Ordinal)) is {} option)
        {
            if (!int.TryParse(option["--contracts=".Length..],out int target) || target<0)
                throw new ArgumentException("Expected a nonnegative work offer target.");
            bool complete=args.Contains("--complete-contracts");
            EmploymentCandidates.Override=(target,complete);
            args=args.Where(x=>x!="--complete-contracts").ToArray();
            Console.WriteLine($"Reopen all remaining direct wage offers: {complete}");
            Console.WriteLine($"Experimental fractional work offer target {target} per large home/tier row");
            args=args.Where(x=>x!=option).ToArray();
        }
        else Console.WriteLine($"Live fractional work offer target {SimulationParameters.Labour.ContractTarget} with completion");
        if (args is ["--candidate-kernel"]) return CandidateBenchmark.Run();
        if (args is ["--weight-kernel"]) return CandidateBenchmark.Weights();
        if (args is ["--shopping-kernel"]) return ShoppingBenchmark.Run();
        string folder="tools/la-preview/out/benchmark/"+Guid.NewGuid().ToString("N");
        auditOpening=args.Contains("--audit-opening");
        args=args.Where(x=>x!="--audit-opening").ToArray();
        routesOnly=args.Contains("--routes-only");
        bool timed=args.Contains("--ten-minutes");
        args=args.Where(x=>x!="--routes-only" && x!="--ten-minutes").ToArray();
        CorridorBudget.Audit=args.Contains("--audit-refills");
        args=args.Where(x=>x!="--audit-refills").ToArray();
        var profile=args.Contains("--no-profile") || CorridorBudget.Audit ? null : new SimulationProfile();
        args=args.Where(x=>x!="--no-profile").ToArray();
        bool fingerprint=args.Contains("--fingerprint");
        args=args.Where(x=>x!="--fingerprint").ToArray();
        bool adaptive=!args.Contains("--regular");
        bool gridOnly=args.Contains("--grid-only");
        if (gridOnly && !adaptive) throw new ArgumentException("--grid-only requires the quadtree.");
        args=args.Where(x=>x!="--grid-only").ToArray();
        bool preview=args.Contains("--adaptive") || args.Contains("--preview");
        args=args.Where(x=>x!="--regular" && x!="--adaptive" && x!="--preview").ToArray();
        if (args.Contains("--first-update"))
        {
            if (!adaptive || gridOnly || routesOnly || profile==null || EmploymentCandidates.Override!=null ||
                auditOpening || args.Contains("--labour-grid") || args.Contains("--hierarchical-work"))
                throw new ArgumentException("Expected a profiled live adaptive turn.");
            timed=true; // Keep first-update diagnostics within the LA benchmark budget.
            firstUpdate=profile;
            args=args.Where(x=>x!="--first-update").ToArray();
        }
        bool suburban=args.Contains("--suburban");
        bool district=args.Contains("--district") || suburban;
        if (args.SingleOrDefault(x=>x.StartsWith("--intervention=")) is {} intervention)
        {
            string choice=intervention["--intervention=".Length..];
            if (!district || preview || gridOnly || routesOnly || choice is not ("baseline" or "bypass" or "jobs") ||
                !(args.Contains("--macro=0") || args.Contains("--macro=8") && args.Contains("--macro-split=170000")) ||
                args.Any(x=>x.StartsWith("--macro-rounds=")||x=="--macro-128"))
                throw new ArgumentException("Expected a complete ordinary or mixed district turn with baseline, bypass or jobs.");
            DecisionResponse.Choice=choice;
            args=args.Where(x=>x!=intervention).ToArray();
        }
        int splitAbove=0;
        if (args.SingleOrDefault(x=>x.StartsWith("--macro-split=")) is {} split)
        {
            if (!args.Contains("--macro=8") || !int.TryParse(split["--macro-split=".Length..],out splitAbove) || splitAbove<=0)
                throw new ArgumentException("Expected --macro=8 --macro-split=<positive residents plus jobs>.");
            args=args.Where(x=>x!=split).ToArray();
            Console.WriteLine($"GP-186 split 8x8 above {splitAbove} residents plus active jobs.");
        }
        bool macroMap=args.Contains("--macro-map");
        if (macroMap)
        {
            if (district || gridOnly || (!args.Contains("--macro=8") &&
                (!preview || !args.Contains("--macro=16") || !args.Contains("--macro-rounds=4") || !args.Contains("--macro-128"))))
                throw new ArgumentException("Expected an LA 8-block run or the GP-185 16-block preview.");
            args=args.Where(x=>x!="--macro-map").ToArray();
        }
        if (args.SingleOrDefault(x=>x.StartsWith("--macro=")) is {} macro)
        {
            string? cap=args.SingleOrDefault(x=>x.StartsWith("--macro-rounds="));
            bool reference=args.Contains("--macro-128");
            int rounds=FractionalHiring.SpillbackLimit;
            if (!adaptive || routesOnly || auditOpening || firstUpdate!=null || profile==null ||
                EmploymentCandidates.Override!=null || CorridorBudget.Audit || fingerprint && !district ||
                args.Any(x=>x.StartsWith("--") && x!=macro && x!=cap && x is not ("--district" or "--suburban" or "--macro-128")) ||
                !int.TryParse(macro.Split('=')[1],out int blocks) || blocks is not (0 or 2 or 4 or 8 or 16 or 32) ||
                cap!=null && (!int.TryParse(cap.Split('=')[1],out rounds) || rounds<1 || rounds>FractionalHiring.SpillbackLimit))
                throw new ArgumentException("Expected [--preview] --macro=0/2/4/8/16/32 [--macro-rounds=1..30] [--macro-128].");
            args=args.Where(x=>x!=macro && x!=cap && x!="--macro-128").ToArray();
            MacroGrid.Configure(blocks,rounds,splitAbove);
            AreaWork.SupplyAt=reference ? 128 : 16;
            AreaWork.LocalReset=true;
            timed=true;
            Console.WriteLine($"GP-185 width {blocks} rounds {rounds} handoff {AreaWork.SupplyAt} local reset");
        }
        AreaWork.Configure(ref args,district,suburban,fingerprint);
        if (AreaWork.Enabled)
        {
            if (!preview || !adaptive || profile==null || routesOnly || gridOnly || auditOpening || firstUpdate!=null ||
                EmploymentCandidates.Override!=null || CorridorBudget.Audit)
                throw new ArgumentException("Expected a profiled live preview for area measurements.");
            timed=true;
        }
        if (args.Contains("--joint-response") && args.Contains("--transfer-work"))
        {
            if (!preview || !adaptive || profile==null || routesOnly || gridOnly || auditOpening || firstUpdate!=null ||
                EmploymentCandidates.Override!=null || district!=fingerprint ||
                args.Any(x=>x.StartsWith("--") && x is not ("--joint-response" or "--transfer-work" or "--suburban" or "--district")))
                throw new ArgumentException("Expected the combined live preview, with fingerprints only for districts.");
            DetourStudy.JointResponse=true;
            args=args.Where(x=>x!="--joint-response").ToArray();
            Console.WriteLine("GP-180 fixed transfers with joint price and response.");
        }
        if (CombinedStudy.Parse(ref args,district,fingerprint))
        {
            if (!preview || !adaptive || profile==null || routesOnly || gridOnly || auditOpening || firstUpdate!=null ||
                EmploymentCandidates.Override!=null)
                throw new ArgumentException("Expected a profiled live preview.");
            timed=true;
        }
        if (args.Contains("--route-changes") || args.Contains("--joint-response"))
        {
            bool joint=args.Contains("--joint-response");
            string study=joint ? "--joint-response" : "--route-changes";
            if (!preview || !adaptive || profile==null || routesOnly || gridOnly || auditOpening || firstUpdate!=null ||
                EmploymentCandidates.Override!=null || !district || !fingerprint ||
                args.Any(x=>x.StartsWith("--") && x!=study && x is not ("--suburban" or "--district")))
                throw new ArgumentException("Expected --preview --fingerprint with one route update study and a district.");
            timed=true;
            DetourStudy.Changes=!joint;
            DetourStudy.JointResponse=joint;
            Console.WriteLine($"GP-179 {study} on the detailed live turn");
            args=args.Where(x=>x!=study).ToArray();
        }
        if (args.Contains("--shopping-reach"))
        {
            if (!preview || !adaptive || profile==null || routesOnly || gridOnly || auditOpening || firstUpdate!=null ||
                EmploymentCandidates.Override!=null || fingerprint && !district ||
                args.Any(x=>x.StartsWith("--") && x is not ("--shopping-reach" or "--suburban" or "--district")))
                throw new ArgumentException("Expected --preview --shopping-reach on the ordinary adaptive turn.");
            timed=true;
            ShoppingReach.Enabled=true;
            ShoppingReach.Opening=!district;
            Console.WriteLine(district ? "GP-178 final district shopping study" : "GP-178 opening shopping study");
            args=args.Where(x=>x!="--shopping-reach").ToArray();
        }
        bool compareTransfers=args.Contains("--transfer-compare");
        TransferStudy.Merge=args.Contains("--merge-areas");
        args=args.Where(x=>x!="--merge-areas").ToArray();
        var transfers=args.Where(x=>x is "--transfer-audit" or "--transfer-sample" or "--transfer-work" or "--transfer-compare").ToArray();
        if (TransferStudy.Merge && transfers.Length==0)
            throw new ArgumentException("Choose a transfer study for --merge-areas.");
        if (transfers.Length!=0)
        {
            bool sample=args.Contains("--transfer-sample");
            bool use=args.Contains("--transfer-work") || compareTransfers;
            if (transfers.Length!=1 || !adaptive || gridOnly || routesOnly || profile==null || EmploymentCandidates.Override!=null ||
                auditOpening || firstUpdate!=null || args.Contains("--labour-grid") || args.Contains("--hierarchical-work") ||
                args.Contains("--detour-sample") || args.Contains("--observe-work") || args.Contains("--bounded-detours") ||
                args.Contains("--sparse-work") || sample && fingerprint || use && !preview || compareTransfers && !district)
                throw new ArgumentException("Expected one transfer study on the ordinary profiled live turn.");
            timed=true;
            TransferStudy.Opening=sample;
            TransferStudy.Feedback=!sample && !use;
            TransferStudy.Use=use;
            Console.Write(TransferStudy.Merge ? "GP-177 selective areas, " : "GP-176 fixed areas, ");
            Console.WriteLine(use ? "experimental preview using expanded transfer paths, including changed ties." :
                sample ? "paired zero-delay transfer sample" :
                "paired transfer audit at live detour prices. The detailed search drives the turn.");
            args=args.Where(x=>x!=transfers[0]).ToArray();
        }
        if (args.Contains("--sparse-work") || args.Contains("--observe-work"))
        {
            if (!adaptive || gridOnly || routesOnly || profile==null || EmploymentCandidates.Override!=null ||
                auditOpening || args.Contains("--labour-grid") || args.Contains("--hierarchical-work") ||
                args.Contains("--detour-sample") || args.Contains("--observe-work") &&
                    (firstUpdate!=null || fingerprint || args.Contains("--bounded-detours")))
                throw new ArgumentException("Expected a profiled live adaptive turn and compatible work diagnostics.");
            timed=true;
            DetourStudy.Sparse=args.Contains("--sparse-work");
            DetourStudy.Observe=args.Contains("--observe-work");
            Console.WriteLine($"GP-175 sparse work {DetourStudy.Sparse}, opening observation study {DetourStudy.Observe}");
            args=args.Where(x=>x!="--sparse-work" && x!="--observe-work").ToArray();
        }
        if (args.Contains("--bounded-detours") || args.Contains("--detour-sample"))
        {
            bool sample=args.Contains("--detour-sample");
            if (!adaptive || gridOnly || routesOnly || profile==null || EmploymentCandidates.Override!=null ||
                auditOpening || args.Contains("--labour-grid") || args.Contains("--hierarchical-work") ||
                sample && (firstUpdate!=null || args.Contains("--bounded-detours") || fingerprint))
                throw new ArgumentException("Expected a profiled live adaptive turn and one detour diagnostic.");
            timed=true;
            DetourStudy.Sample=sample;
            DetourStudy.Bounded=!sample;
            DetourStudy.Profile=profile;
            DetourStudy.Folder=folder;
            Console.WriteLine(sample ? "GP-173 paired free-flow detour sample" : "GP-173 bounded work detours");
            args=args.Where(x=>x!="--bounded-detours" && x!="--detour-sample").ToArray();
        }
        if (args.Contains("--district-bids"))
        {
            if (!adaptive || gridOnly || routesOnly || EmploymentCandidates.Override!=null ||
                CorridorBudget.Audit || auditOpening || args.Contains("--hierarchical-work"))
                throw new ArgumentException("Expected live adaptive turn with individual travel weights.");
            // Compatibility spelling for the GP-170 command. This is now the default.
            args=args.Where(x=>x!="--district-bids").ToArray();
        }
        if (args.Contains("--hierarchical-work"))
        {
            if (!adaptive || gridOnly || routesOnly || EmploymentCandidates.Override!=null ||
                CorridorBudget.Audit || auditOpening) throw new ArgumentException("Expected live adaptive turn.");
            EmploymentDistricts.StudyWeights=true;
            Console.WriteLine("GP-169 hierarchical work, target 1500 districts, daily spread 300 s");
            args=args.Where(x=>x!="--hierarchical-work").ToArray();
        }
        else Console.WriteLine($"Live district bids, target {SimulationParameters.Labour.DistrictTarget} districts, daily spread {SimulationParameters.Labour.BidSpreadSeconds} s");
        if (args.Contains("--labour-grid"))
        {
            if (!adaptive || preview || gridOnly || routesOnly || EmploymentCandidates.Override!=null ||
                CorridorBudget.Audit || auditOpening) throw new ArgumentException("Expected unmodified live turn.");
            LabourGridStudy.Start(district ? suburban ? "suburban" : "dense" : "metro");
            args=args.Where(x=>x!="--labour-grid").ToArray();
        }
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
        CombinedStudy.Input=$"City {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(folder+"/city.json")))} library {Convert.ToHexString(digest.GetHashAndReset())}";
        Console.WriteLine(CombinedStudy.Input);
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
            if (DecisionResponse.Choice!=null) DecisionResponse.Prepare(s,suburban);
            if (CombinedStudy.Verify || CombinedStudy.Sections) CombinedStudy.Input=$"District {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ProjectStore.CityJson(city))))} "+CombinedStudy.Input;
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
        EmploymentFeedback Calculate()
        {
            var snap=new TurnSnapshot(s.City,s.Library);
            var result=adaptive ? snap.CalculateTurn(token:stop.Token,onGrid:areas=>
            {
                Mark("adaptive grid");
                if (CombinedStudy.Mode is "--la-routing-market-opening" or "--la-routing-market-review")
                    CombinedStudy.MarketAreas=areas;
                if (LabourGridStudy.Enabled) LabourGridStudy.Areas=areas;
                foreach (var group in areas.GroupBy(a=>a.Side))
                    Console.WriteLine($"{group.Key} cells wide: {group.Count()} areas, {group.Sum(a=>a.Members.Length)} memberships");
                if (gridOnly)
                {
                    Console.WriteLine($"{areas.Length} simulation areas. Stopped before market calculations.");
                    throw new DiagnosticStop();
                }
            }) : snap.Calculate(evolve:true,token:stop.Token);
            Mark("final review and development");
            if (!preview)
            {
                if (!snap.Commit(s,result)) throw new InvalidOperationException("Commit failed");
                Mark("in-memory commit");
            }
            return result;
        }
        try
        {
            var result=profile==null ? Calculate() : profile.Measure(Calculate);
            Clock.Stop();
            if (CorridorBudget.Audit) CorridorBudget.PrintAudit();
            var c=result.Plan.Congestion!;
            if (DecisionResponse.Choice!=null) DecisionResponse.Report(result);
            if (result.Behaviour is { } report)
                Console.WriteLine($"Residents {report.Residents:F3}, workers {report.Workforce:F3}, assigned {result.Plan.Limited.Assigned.Sum():F3}, departures {result.Departures.Sum(d=>d.People):F3}, commute {report.Commute.Mean:F2}s, below 90m {report.Commute.ShareBelow90:P2}, served visits {report.ServedVisits:F3}");
            Console.WriteLine($"Completed {(preview ? "preview" : "turn")} {s.City.Year} in {Clock.Elapsed.TotalSeconds:F4}s. Rounds {result.Rounds.Length}, settled {result.Settled}, warm {result.Warm}, queued {c.Spillback?.Queued}, held {c.Spillback?.Held}, outstanding {c.Outstanding}, residual offers {c.ResidualOffers}, deferred {c.Deferred}, unmet shopping {result.Review?.UnmetShopping??c.UnmetShopping}");
            if (MacroGrid.Enabled)
            {
                var plan=result.Plan;
                if (!result.Fractional || result.NetworkMode!=NetworkMode.Spillback || !plan.ShoppingFeedback ||
                    !plan.BusinessDynamics || result.Review==null || result.Growth==null)
                    throw new InvalidOperationException("Expected developing fractional spillback with live shops and review.");
                var work=plan.Limited;
                double local=0;
                for (int h=0;h<work.Workplaces.Length;h++)
                    foreach (var (j,w) in work.Workplaces[h])
                        if (j==h) local+=w;
                Console.WriteLine($"GP-185 within-area workers {local:R} of {work.Assigned.Sum():R}");
                Console.WriteLine($"GP-185 final areas {plan.Parcels.Length} unmatched {work.Unmatched.Sum():R} residual {work.Residual.Sum():R} vacant {work.Vacant.Sum():R}");
                Console.WriteLine("GP-185 review "+System.Text.Json.JsonSerializer.Serialize(result.Review));
                foreach (var r in result.Rounds)
                    Console.WriteLine($"GP-185 update {r.Seconds:F3}s placed {r.Placed:F2} change {r.ChangedShare:R} pending {r.Pending:R}");
                // A commit redistributed the stocks. Draw the reference partition
                // from the original copy, outside the timed turn.
                if (macroMap) AreaWorkMap.Export(preview?s:ProjectStore.Load(folder).Session,result,CombinedStudy.Input);
            }
            if (fingerprint)
            {
                var a=result.Plan;
                if (!result.Fractional || result.NetworkMode!=NetworkMode.Spillback || !a.ShoppingFeedback)
                    throw new InvalidOperationException("Expected live fractional spillback and shopping feedback.");
                var e=a.Limited;
                Console.WriteLine($"Final site pairs {e.Workplaces.Sum(row=>row.Length)}, unmatched {e.Unmatched.Sum():R}, unresolved {e.Residual.Sum():R}, vacancies {e.Vacant.Sum():R}");
                Console.WriteLine("Review "+System.Text.Json.JsonSerializer.Serialize(result.Review));
                foreach (var group in Enumerable.Range(0,a.Parcels.Length).GroupBy(i=>(a.Parcels[i].X/1024,a.Parcels[i].Y/1024)))
                    Console.WriteLine($"Local {group.Key.Item1} {group.Key.Item2} {group.Sum(i=>e.Assigned[i]):R} {group.Sum(i=>a.Jobs[i]-e.Vacant[i]):R} {group.Sum(i=>e.OutSeconds[i]+e.BackSeconds[i]):R} {group.Sum(i=>a.Economy![i].Unmet+a.Economy[i].Unresolved):R}");
                Fingerprint(result);
            }
            if (ShoppingReach.Enabled)
                ShoppingReach.Final(result.Plan,stop.Token);
            if (compareTransfers)
            {
                Console.WriteLine("Replaying detailed district preview outside the timer. Process totals include both turns.");
                TransferStudy.Use=false;
                // GP-177 compares both partition choices on the same live
                // prices inside the control replay, outside the pilot timer.
                var replay=TransferStudy.Merge ? new SimulationProfile() : null;
                TransferStudy.Feedback=replay!=null;
                var detailed=replay==null ? Calculate() : replay.Measure(Calculate);
                if (replay!=null) Console.WriteLine("Control with three paired audits\n"+replay);
                if (fingerprint) Fingerprint(detailed,"Detailed");
                TransferStudy.Compare(detailed,result);
            }
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Console.WriteLine($"Incomplete turn at {Clock.Elapsed.TotalSeconds:F2}s. Stop reason {(lowMemory?"low available commit":"ten-minute benchmark limit")}. No city saved.");
            Mark("unfinished stage");
            return 3;
        }
        catch (DiagnosticStop) when (ShoppingReach.Complete || CombinedStudy.Complete) { return 0; }
        catch (DiagnosticStop) when (DetourStudy.Sample || DetourStudy.Observe || TransferStudy.Opening) { return 0; }
        catch (DiagnosticStop) when (firstUpdate!=null && prices==1) { return 0; }
        catch (DiagnosticStop) when (LabourGridStudy.Complete) { return 0; }
        catch (DiagnosticStop) when (gridOnly) { return 0; }
        catch (DiagnosticStop)
        {
            Console.WriteLine("Stopped after departure screening and parking as requested. No assignment or forecast.");
            return 2;
        }
        finally
        {
            Clock.Stop();
            Console.WriteLine($"All allocation passes {Passes}, proposals {Proposals}.");
            Console.WriteLine($"Cumulative managed allocation {(GC.GetTotalAllocatedBytes(true)-allocated)/1e6:F1} MB, peak process working set {Process.GetCurrentProcess().PeakWorkingSet64/1e6:F1} MB");
            if (profile!=null) Console.WriteLine(profile);
        }
    }
}

// Audits and console progress are compiled only into this executable.
// The profiler itself is shared with the game and has no console dependency.
internal sealed partial class CorridorBudget
{
    internal static bool Audit;
    private static long fullTicks,replayTicks,batches,cuts,requests;
    private RefillBatch? full,replay;
    internal static void PrintAudit() => Console.WriteLine(
        $"Checked {requests} requests in {batches} batches ({cuts} constrained). Full {fullTicks/(double)Stopwatch.Frequency:F4}s, selective {replayTicks/(double)Stopwatch.Frequency:F4}s. Turn timing includes audit.");

    partial void AuditRefill((int Destination,double Workers)[][] rows,Func<int,int> site,
        int count,bool constrained,CancellationToken token)
    {
        if (!Audit) return;
        full??=new(rows.Length,0);
        replay??=new(rows.Length);
        var offeredOut=_out.Load.ToArray();
        var offeredBack=_back.Load.ToArray();
        long Run(RefillBatch batch)
        {
            long start=Stopwatch.GetTimestamp();
            batch.Index(rows,site,count,token);
            _out.SweepRefill(batch,rows,site,_vehicles,WorkDirection.RefillPass.Request,token);
            _back.SweepRefill(batch,rows,site,_vehicles,WorkDirection.RefillPass.Request,token);
            long ticks=Stopwatch.GetTimestamp()-start;
            if (!offeredOut.AsSpan().SequenceEqual(_out.Load) || !offeredBack.AsSpan().SequenceEqual(_back.Load))
                throw new InvalidDataException("Refill requests changed.");
            if (!constrained) return ticks;
            start=Stopwatch.GetTimestamp();
            Array.Fill(batch.Ratios,1d,0,count);
            _out.RefillGrants(batch,rows,site,token,_back);
            _out.SweepRefill(batch,rows,site,_vehicles,WorkDirection.RefillPass.Reload,token);
            _back.SweepRefill(batch,rows,site,_vehicles,WorkDirection.RefillPass.Reload,token);
            return ticks+Stopwatch.GetTimestamp()-start;
        }
        bool first=(batches++&1)==0;
        requests+=count;
        if (constrained) cuts++;
        long a=Run(first ? full : replay);
        var acceptedOut=_out.Load.ToArray();
        var acceptedBack=_back.Load.ToArray();
        long b=Run(first ? replay : full);
        fullTicks+=first ? a : b;
        replayTicks+=first ? b : a;
        if (!acceptedOut.AsSpan().SequenceEqual(_out.Load) || !acceptedBack.AsSpan().SequenceEqual(_back.Load) ||
            constrained && !full.Ratios.AsSpan(0,count).SequenceEqual(replay.Ratios.AsSpan(0,count)))
            throw new InvalidDataException("Refill grants or accepted loads changed.");
        offeredOut.CopyTo(_out.Load,0);
        offeredBack.CopyTo(_back.Load,0);
    }
}

public static partial class TrafficDemand
{
    static partial void AuditWeights(int origin,double[] jobs,Func<int,int,bool> allowed,
        Func<int,int,double> cost,double tau,List<(int Destination,double Weight)> weights)
    {
        if (Probe.AuditTier) Probe.AuditRow(origin,jobs,allowed,cost,tau,weights);
    }

    static partial void Proposals(int iteration,int count)
    {
        Probe.RecordInitial(iteration,count);
        Probe.Passes++;
        Probe.Proposals+=count;
        if (count>1000000 && Probe.TimingTurn) Probe.ProgressOffers(iteration,count);
    }
}
internal sealed partial class SpillbackStudy
{
    static int committed;
    static partial void Checkpoint(string stage)
    {
        if (stage=="spillback setup") committed=0;
        if (stage=="storage" && ++committed%24==0)
            Console.WriteLine($"Spillback reconciled {committed} active intervals");
    }
}
public sealed partial record EmploymentFeedback
{
    static partial void Checkpoint(string stage)=>Probe.Mark(stage);
    static partial void RouteInput(BoulevardGraph graph,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
        => Probe.BeforeMatrices(graph,parcels,settings,token);
    static partial void AuditTravel(TravelTable homeward,string phase,CancellationToken token)
        => Probe.AuditFreeTable(homeward,phase,token);
    static partial void AuditOpening(WorkAccess free,TravelTable outward,TravelTable homeward,bool warm,CancellationToken token)
        => Probe.CheckOpening(free,outward,homeward,warm,token);
}
internal sealed partial class AccessRoutes
{
    static partial void Progress(int destinations,long packed)=>Probe.Progress(destinations,packed);
}
internal sealed partial class Market
{
    static partial void Checkpoint(string stage)=>Probe.Mark(stage);
    static partial void Offers(int level,TrafficDemand.Allocation result,bool accepted)
    {
        if (accepted)
            SimulationProfile.Count("pay accepted slot contracts",result.ByOrigin.Sum(row=>row.Length));
    }
}
