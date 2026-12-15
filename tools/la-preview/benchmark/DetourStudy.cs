using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Megablock;

internal static class DetourStudy
{
    internal static bool Bounded,Sample,Sparse,Observe,Changes,JointResponse;
    internal static SimulationProfile Profile=null!;
    internal static string Folder="";
}

public sealed partial record EmploymentFeedback
{
    static partial void StudySparse(ref bool sparse) => sparse=DetourStudy.Sparse;
    static partial void StudyDetours(WorkNetwork network,TurnAccessibility access,CancellationToken token)
    {
        CombinedStudy.NetworkReady(network,token);
        if (DetourStudy.Changes) network.TrackChanges();
        network.JointResponse=DetourStudy.JointResponse;
        if (TransferStudy.Use) network.TransferDetours=true;
        if (TransferStudy.Use && TransferStudy.Merge) network.MergeTransferAreas=true;
        if (TransferStudy.Opening)
        {
            network.SampleTransfers(null,token);
            Console.WriteLine("Completed matched transfer sample before market feedback. No forecast or commit.");
            throw new Probe.DiagnosticStop();
        }
        if (DetourStudy.Observe)
        {
            network.SampleObservations(access,token);
            Console.WriteLine("Completed opening observations before market feedback. No forecast or commit.");
            throw new Probe.DiagnosticStop();
        }
        if (DetourStudy.Bounded) network.DetourBounds=access;
        if (!DetourStudy.Sample) return;
        network.SampleDetours(access,token);
        Console.WriteLine("Completed matched search sample before market feedback. No forecast or commit.");
        throw new Probe.DiagnosticStop();
    }
}

internal sealed partial class WorkNetwork
{
    // Same direct paths, zero road delays and active population in both
    // processes. Do not retain both large mapped networks simultaneously.
    internal void SampleObservations(TurnAccessibility access,CancellationToken token)
    {
        var delays=new GateDelay[_routes.Gates];
        for (int repeat=1;repeat<=3;repeat++)
        {
            using var stage=SimulationProfile.Stage($"direct observations {repeat}");
            ObserveRoutes(delays,token);
            Probe.Mark("observation complete");
        }
        using var check=SimulationProfile.Stage("observation digest");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var row=new double[_jobs.Length*3];
        long count=0;
        foreach (int h in _homes)
        {
            token.ThrowIfCancellationRequested();
            int next=0;
            foreach (int j in _jobs)
            {
                if (!access.WorkRoute(h,j)) continue;
                row[next++]=_out.Get(h,j).Time;
                row[next++]=_back.Get(h,j).Time;
                row[next++]=Raw(h,j,true);
                count++;
            }
            hash.AppendData(MemoryMarshal.AsBytes(row.AsSpan(0,next)));
        }
        Console.WriteLine($"{_homes.Length} active homes, {_jobs.Length} active workplaces, {count} candidate observations SHA256 {Convert.ToHexString(hash.GetHashAndReset())}");
    }

    // The full LA opening can consume the entire time budget before the
    // first congestion prices exist. Compare both searches on the same
    // actual network at zero delay. This measures no feedback outcomes.
    internal void SampleDetours(TurnAccessibility access,CancellationToken token)
    {
        using var sample=SimulationProfile.Stage("paired detour sample");
        long pairs=0,eligible=0;
        var read=_free.CostReader();
        foreach (int h in _homes)
        {
            token.ThrowIfCancellationRequested();
            foreach (int j in _jobs)
            {
                var kind=read(h,j).HiringEligibility;
                bool keep=kind is not (WorkEligibility.Unreachable or WorkEligibility.OverBudget);
                if (keep!=access.WorkRoute(h,j)) throw new InvalidDataException($"Screen changed at {h}/{j}.");
                pairs++;
                if (keep) eligible++;
            }
        }
        Console.WriteLine($"Screen checked {pairs} active pairs including same-area, {eligible} retained.");
        var costs=new double[_routes.Gates];
        for (int l=0;l<_routes.Links;l++) costs[l]=_routes.Graph.Links[l].TimeSeconds;
        var scratch=new double[_routes.Links];
        var a=new List<int>();
        var b=new List<int>();
        var fullReader=new WorkTree.Cursor();
        var boundedReader=new WorkTree.Cursor();
        WorkTree.Storage? fullStore=TravelTable.Large(_free.Parcels.Length) ? new() : null;
        WorkTree.Storage? boundedStore=fullStore==null ? null : new();
        foreach (bool back in new[]{false,true})
        {
            int[] origins=back ? _jobs : _homes, destinations=back ? _homes : _jobs;
            int size=Math.Min(destinations.Length,256);
            long checkedPaths=0,legs=0;
            DetourTargets targets;
            using (SimulationProfile.Stage("sample target index"))
                targets=new(_routes.Graph,access.WorkRoute,origins,back);
            for (int k=0;k<size;k++)
            {
                token.ThrowIfCancellationRequested();
                int d=destinations[(2*k+1)*destinations.Length/(2*size)];
                WorkTree Search(bool bounded)
                {
                    using var timing=SimulationProfile.Stage(bounded ? "sample bounded search" : "sample full search");
                    return WorkTree.Detour(_routes,d,costs,token,bounded ? boundedStore : fullStore,bounded ? targets : null);
                }
                // Alternate which search gets the warmer graph.
                bool first=(k%2==0)==back;
                var one=Search(first);
                var two=Search(!first);
                var (full,bounded)=first ? (two,one) : (one,two);
                using (SimulationProfile.Stage("sample full fold")) full.Fold(costs,scratch,false);
                using (SimulationProfile.Stage("sample bounded fold")) bounded.Fold(costs,scratch,false);
                foreach (int o in origins)
                {
                    if (o==d) continue;
                    legs++;
                    if (!(back ? access.WorkRoute(d,o) : access.WorkRoute(o,d))) continue;
                    a.Clear();
                    b.Clear();
                    full.Bid(o,0,scratch,scratch,a,fullReader);
                    bounded.Bid(o,0,scratch,scratch,b,boundedReader);
                    if (!a.SequenceEqual(b)) throw new InvalidDataException($"Path changed at {o}->{d}, return={back}.");
                    checkedPaths++;
                }
            }
            Console.WriteLine($"Return={back}, {size}/{destinations.Length} trees, {checkedPaths}/{legs} inter-area legs retained and checked.");
        }
        var profile=DetourStudy.Profile;
        long Count(string key)=>profile.Counts.GetValueOrDefault(key);
        Console.WriteLine($"Full settled {Count("full detour settled links")}, retained {Count("full detour retained links")}");
        Console.WriteLine($"100% settled {Count("bounded detour settled links")}, retained {Count("bounded detour retained links")}");
        CheckOpeningInputs(token);
        // Uniform speed changes preserve the ordering of road path lengths.
        // Keep the original priorities to avoid changing floating-point ties.
        // Only the list of targets changes. Never use these masks for hiring.
        var gates=_routes.Graph.Gates;
        for (int percent=90;percent>=40;percent-=10)
        {
            double speed=percent/100d;
            bool Include(int h,int j)
            {
                var trip=_free.Cost(h,j);
                double accessTime=2*(gates[h].ConnectorSeconds+gates[j].ConnectorSeconds);
                return trip.Total+Math.Max(0,trip.Total-accessTime)*(1/speed-1)<=Commute.Budget;
            }
            long start=Count("bounded detour settled links"),stored=Count("bounded detour retained links");
            using var timing=SimulationProfile.Stage($"sample {percent}% frontier");
            foreach (bool back in new[]{false,true})
            {
                int[] origins=back ? _jobs : _homes, destinations=back ? _homes : _jobs;
                var targets=new DetourTargets(_routes.Graph,Include,origins,back);
                int size=Math.Min(destinations.Length,256);
                for (int k=0;k<size;k++)
                {
                    token.ThrowIfCancellationRequested();
                    int d=destinations[(2*k+1)*destinations.Length/(2*size)];
                    WorkTree.Detour(_routes,d,costs,token,boundedStore,targets);
                }
            }
            Console.WriteLine($"{percent}% settled {Count("bounded detour settled links")-start}, retained {Count("bounded detour retained links")-stored}");
        }
    }

    // Validate the existing labour-grid export before reading its assigned
    // pairs. Recreate its travel digest without writing a second large file.
    private void CheckOpeningInputs(CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("sample opening digest");
        var read=_free.Outward.RowReader();
        var reverse=_free.Homeward.RowReader();
        var sites=_free.Parcels;
        var am=new double[sites.Length];
        var pm=new double[sites.Length];
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var row=read(h);
            var back=reverse(h);
            for (int j=0;j<sites.Length;j++)
            {
                var extra=BlockParking.Costs(sites[h].Parking,sites[j].Parking);
                am[j]=row[j]+extra.Out;
                pm[j]=back[j]+extra.Back;
            }
            hash.AppendData(MemoryMarshal.AsBytes(row.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(am.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(pm.AsSpan()));
        }
        string digest=Convert.ToHexString(hash.GetHashAndReset());
        Console.WriteLine($"Opening travel SHA256 {digest}");
        File.WriteAllLines($"{DetourStudy.Folder}/connectors.csv",new[]{digest}.Concat(
            _routes.Graph.Gates.Select((g,i)=>$"{g.ConnectorSeconds:R},{_free.Workforce[i]:R},{_free.Jobs[i]:R}")));
    }
}
