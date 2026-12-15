using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Megablock;

// GP-183. The reference stream follows the solver's grant slots, including
// external starts and ends. Compare before commit, after storage and rechecks.
internal static partial class AreaWork
{
    internal static int SupplyAt;
    internal static bool LocalReset;
    private static BinaryWriter? _referenceWriter;
    private static BinaryReader? _referenceReader;
    private static double[]? _reference;
    private static long _total,_different,_significant;
    private static int _binsChanged;
    private static double _l1,_largest,_mass;

    internal static void CompareGrants(int bin,double[] grants)
    {
        if (_referenceWriter is {} w)
        {
            w.Write(bin);
            w.Write(grants.Length);
            w.Write(MemoryMarshal.AsBytes(grants.AsSpan()));
        }
        else
        {
            var r=_referenceReader!;
            if (r.ReadInt32()!=bin || r.ReadInt32()!=grants.Length)
                throw new InvalidDataException("Active interval or movement count differs from the control.");
            _reference??=new double[grants.Length];
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(_reference.AsSpan()));
        }
        long before=_different;
        foreach (double x in grants)
        {
            if (!double.IsFinite(x) || x<0) throw new InvalidDataException("Invalid reconciled grant.");
            _mass+=x;
        }
        if (_reference!=null)
            for (int i=0;i<grants.Length;i++)
            {
                double gap=Math.Abs(_reference[i]-grants[i]);
                if (gap==0) continue;
                _different++;
                if (gap>1e-6) _significant++;
                _l1+=gap;
                _largest=Math.Max(gap,_largest);
            }
        if (_different!=before) _binsChanged++;
        _total+=grants.Length;
    }

    private static void MeasureSupply(AccessRoutes routes,AccessRoutes.Demand demand,
        TrafficSettings settings,string key,CancellationToken token)
    {
        var pressure=Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray();
        void Run()
        {
            long start=Stopwatch.GetTimestamp();
            var timing=new SignalTiming(routes,demand,settings,SignalPolicy.Coordinated);
            var study=SpillbackStudy.Run(routes,demand,settings,true,token,pressure,timing);
            double elapsed=Stopwatch.GetElapsedTime(start).TotalSeconds;
            Console.WriteLine($"GP-183 profile {elapsed-study.AuditSeconds:F6} audit {study.AuditSeconds:F6} gross {elapsed:F6} unmet {demand.UnmetShopping:R}");
            Console.WriteLine($"GP-183 grants {_total} mass {_mass:R} changed {_different} bins {_binsChanged} above1e-6 {_significant} L1 {_l1:R} max {_largest:R}");
            for (int k=0;k<study.Journeys.Length;k++)
            {
                var j=study.Journeys[k];
                Console.WriteLine($"GP-183 class {k} requested {j.Requested:R} finished {j.Finished:R} queued {j.Queued:R} held {j.Held:R} balance {j.Balance:R}");
            }
        }
        if (SupplyAt==384)
        {
            CombinedStudy.Write("supply-grants",w=>
            {
                w.Write(key);
                _referenceWriter=w;
                try { Run(); }
                finally { _referenceWriter=null; }
                using var r=CombinedStudy.Read("prices");
                if (r.ReadInt32()!=pressure.Length) throw new InvalidDataException("Invalid GP-180 gate count.");
                foreach (var p in pressure)
                    if (p.Delay!=new GateDelay(r.ReadDouble(),r.ReadDouble()))
                        throw new InvalidDataException("Control price differs from the original LA run.");
                CombinedStudy.End(r);
            },token);
        }
        else
        {
            using var r=CombinedStudy.Read("supply-grants");
            if (r.ReadString()!=key) throw new InvalidDataException("Control movement key differs.");
            _referenceReader=r;
            try { Run(); }
            finally { _referenceReader=null; }
            CombinedStudy.End(r);
        }
        CombinedStudy.Write($"supply-{SupplyAt}",w=>
        {
            w.Write(key);
            w.Write(pressure.Length);
            foreach (var p in pressure)
            {
                w.Write(p.Delay.Out);
                w.Write(p.Delay.Back);
                w.Write(p.ShoppingDelay.Out);
                w.Write(p.ShoppingDelay.Back);
                w.Write(p.BlockedEntry);
            }
        },token);
    }
}

internal sealed partial class SpillbackStudy
{
    private long _searchVisits,_searches,_pathStart;
    private int _handoffs;
    private double _pathSeconds,_auditSeconds;
    internal double AuditSeconds=>_auditSeconds;

    static partial void SupplySwitch(ref int sweeps)
    {
        if (AreaWork.SupplyAt!=0) sweeps=AreaWork.SupplyAt;
    }
    static partial void SupplyScratch(ref List<int>? touched)
    {
        if (AreaWork.LocalReset) touched=new();
    }
    partial void TraceSupplySearch() => _searches++;
    partial void TraceReconciliation(bool start)
    {
        if (start)
        {
            _handoffs++;
            _pathStart=Stopwatch.GetTimestamp();
        }
        else _pathSeconds+=Stopwatch.GetElapsedTime(_pathStart).TotalSeconds;
    }

    private void ReportReconciliation(string digest,long start)
    {
        if (!(MaxServiceExcess<=1e-7 && MaxStorageExcess<=1e-7) ||
            Journeys.Any(j=>!double.IsFinite(j.Balance)||Math.Abs(j.Balance)>1e-5 || j.Queued<0 || j.Held<0))
            throw new InvalidDataException("Service, storage or balance check failed.");
        if (AreaWork.Metro && AreaWork.SupplyAt==384 &&
            digest!="06B4E44E330FFC6831F1DE5177ECB63EF8CF9A97160739CC61B7FACDF0FF646F")
            throw new InvalidDataException("Expected the GP-182 LA control grants and prices.");
        Console.WriteLine($"GP-183 paths {_pass} handoffs {_handoffs} searches {_searches} visited {_searchVisits} seconds {_pathSeconds:F6} sweeps {SupplySweeps} storage {StorageSweeps}");
        _auditSeconds+=Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
}
