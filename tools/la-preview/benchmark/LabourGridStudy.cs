using System.Runtime.InteropServices;
using System.Text.Json;

namespace Megablock;

// Stop at the existing, unmodified opening market. No feedback or city update.
// Keep the fine tables available even if a time limit interrupts hiring.
internal static class LabourGridStudy
{
    internal static SimulationArea[] Areas=[];
    private static string? _folder;
    internal static bool Enabled => _folder!=null;
    internal static bool Complete { get; private set; }

    internal static void Start(string scope)
    {
        _folder=$"tools/la-preview/out/labour-grid/{scope}-{Guid.NewGuid():N}";
        Directory.CreateDirectory(_folder);
        Console.WriteLine($"Labour grid output {_folder}");
    }

    internal static void Costs(WorkAccess free,TravelTable a,TravelTable b,bool warm,CancellationToken token)
    {
        int n=Areas.Length;
        if (warm || n==0 || n!=a.Length || !BitConverter.IsLittleEndian)
            throw new InvalidOperationException("Expected cold adaptive opening and little-endian rows.");
        var metadata=Enumerable.Range(0,n).Select(i=>{
            var p=free.Parcels[i];
            var q=p.Qualifications!;
            return new { Areas[i].X, Areas[i].Y, Areas[i].Side, p.Population,
                workers=free.Workforce[i],jobs=free.Jobs[i],
                workerShare=p.Parking?.WorkerShare??1,jobShare=p.Parking?.JobShare??1,
                skills=Enumerable.Range(0,Levels.Count).Select(t=>q.Workers[t]),
                requirements=Enumerable.Range(0,Levels.Count).Select(t=>q.Required[t]) };
        });
        var readAm=a.RowReader();
        var readPm=b.RowReader();
        var readFree=free.Outward.RowReader();
        using (var file=File.Create($"{_folder}/travel.bin"))
        {
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                file.Write(MemoryMarshal.AsBytes(readFree(h).AsSpan()));
                file.Write(MemoryMarshal.AsBytes(readAm(h).AsSpan()));
                file.Write(MemoryMarshal.AsBytes(readPm(h).AsSpan()));
            }
        }
        File.WriteAllText($"{_folder}/areas.json",JsonSerializer.Serialize(metadata));
        Console.WriteLine($"Saved {n} fine areas and opening costs");
    }

    internal static void Export(WorkAccess current,CancellationToken token)
    {
        var e=current.Limited;
        using (var file=new BinaryWriter(File.Create($"{_folder}/flows.bin")))
        for (int h=0;h<Areas.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in e.Workplaces[h])
            {
                file.Write(h);
                file.Write(j);
                file.Write(w);
            }
        }
        File.WriteAllText($"{_folder}/opening.json",JsonSerializer.Serialize(new {
            assigned=e.Assigned.Sum(),unmatched=e.Unmatched.Sum(),residual=e.Residual.Sum(),vacant=e.Vacant.Sum()
        }));
    }

    internal static void Flows(WorkAccess current)
    {
        if (!File.Exists($"{_folder}/opening.json")) throw new InvalidOperationException("No clearing checkpoint.");
        Complete=true;
        Console.WriteLine($"Saved {current.Limited.Assigned.Sum():R} opening hires. Stopped before feedback and commit.");
        throw new Probe.DiagnosticStop();
    }
}

public sealed partial class WorkAccess
{
    static partial void AuditClearing(WorkAccess current,CancellationToken token)
    {
        // Leave an independently auditable snapshot even if later shopping times out.
        if (LabourGridStudy.Enabled)
        {
            Probe.Mark("employment cleared");
            LabourGridStudy.Export(current,token);
        }
    }
}

public sealed partial record EmploymentFeedback
{
    static partial void AuditOpeningMarket(WorkAccess current,CancellationToken token)
    {
        if (MacroGrid.Enabled)
            Console.WriteLine($"GP-185 opening assigned {current.Limited.Assigned.Sum():R}, unmatched {current.Limited.Unmatched.Sum():R}, unresolved {current.Limited.Residual.Sum():R}, served {current.Shops!.Customers.Sum():R}, unmet {current.Shops.Unserved:R}");
        if (CombinedStudy.Capture) CombinedStudy.Save(current,token);
        if (LabourGridStudy.Enabled) LabourGridStudy.Flows(current);
        if (ShoppingReach.Opening)
        {
            ShoppingReach.Final(current,token);
            ShoppingReach.Complete=true;
            throw new Probe.DiagnosticStop();
        }
    }
}
