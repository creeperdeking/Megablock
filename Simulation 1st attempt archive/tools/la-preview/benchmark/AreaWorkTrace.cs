using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Megablock;

internal static partial class AreaWork
{
    internal static bool Enabled,Trace,Metro,Tail;
    internal static string Prefix="";
    internal static int Roots;
    internal static void Configure(ref string[] args,bool district,bool suburban,bool fingerprint)
    {
        if (args.SingleOrDefault(x=>x.StartsWith("--supply-at=")) is {} early)
        {
            LocalReset=args.Contains("--supply-local");
            args=args.Where(x=>x!="--supply-local").ToArray();
            if (district!=fingerprint || args.Any(x=>x.StartsWith("--") && x!=early && x is not ("--district" or "--suburban")) ||
                !int.TryParse(early["--supply-at=".Length..],out SupplyAt) || SupplyAt is not (64 or 128 or 384))
                throw new ArgumentException("Expected --preview --supply-at=64/128/384 on LA, or a district with --fingerprint.");
            args=args.Where(x=>x!=early).ToArray();
            Enabled=true;
            Metro=!district;
            Prefix="tools/la-preview/out/gp183-"+(Metro?"la":suburban?"suburban":"dense");
            Console.WriteLine($"GP-183 {Prefix} supply switch {SupplyAt} local reset {LocalReset}");
            return;
        }
        if (args.SingleOrDefault(x=>x.StartsWith("--area-paths=")) is {} paths)
        {
            if (district || fingerprint || args.Any(x=>x.StartsWith("--") && x!=paths) ||
                !int.TryParse(paths.Split('=')[1],out Blocks) || Blocks is not (0 or 2 or 4 or 8 or 16))
                throw new ArgumentException("Expected --preview --area-paths=0/2/4/8/16 on LA.");
            args=args.Where(x=>x!=paths).ToArray();
            Enabled=true;
            return;
        }
        if (!args.Any(s=>s is "--area-trace" or "--area-control" or "--area-tail")) return;
        if (district!=fingerprint || args.Any(s=>s.StartsWith("--") && s is not
            ("--district" or "--suburban" or "--area-trace" or "--area-control" or "--area-tail")))
            throw new ArgumentException("Only a live LA replay or a live district fingerprint can trace supply.");
        var option=args.Single(s=>s is "--area-trace" or "--area-control" or "--area-tail");
        Trace=option=="--area-trace";
        Tail=option=="--area-tail";
        args=args.Where(s=>s!=option).ToArray();
        Enabled=true;
        Metro=!district;
        Prefix="tools/la-preview/out/gp182-"+(Metro?"la":suburban?"suburban":"dense");
        Console.WriteLine($"GP-182 {Prefix} {option}");
    }

    private static AccessRoutes.Demand Thaw(BoulevardGraph graph,TrafficSettings settings)
    {
        using var r=CombinedStudy.Read("movements");
        if (r.ReadString()!=Key(graph,settings)) throw new InvalidDataException("Rebuild GP-182 movements for this network.");
        double unmet=r.ReadDouble();
        int n=r.ReadInt32();
        if (n!=3*graph.Links.Length) throw new InvalidDataException("Gate count changed.");
        EdgeVolume Volume()
        {
            var v=new EdgeVolume { WorkOut=r.ReadDouble(),WorkBack=r.ReadDouble(),ShopOut=r.ReadDouble(),ShopBack=r.ReadDouble() };
            if (!double.IsFinite(v.Daily)||v.WorkOut<0||v.WorkBack<0||v.ShopOut<0||v.ShopBack<0)
                throw new InvalidDataException("Invalid demand.");
            return v;
        }
        var desired=new EdgeVolume[n];
        for (int i=0;i<n;i++) desired[i]=Volume();
        int count=r.ReadInt32();
        if (count<0 || count>(r.BaseStream.Length-r.BaseStream.Position)/40) throw new InvalidDataException("Invalid arcs.");
        var arcs=new AccessRoutes.Arc[count];
        var offsets=new int[n+1];
        for (int i=0;i<count;i++)
        {
            int from=r.ReadInt32(),to=r.ReadInt32();
            if ((uint)from>=n || (uint)to>=n || i>0 && from<arcs[i-1].From) throw new InvalidDataException("Invalid movement.");
            arcs[i]=new(from,to,Volume());
            offsets[from+1]++;
        }
        for (int i=0;i<=n;i++)
        {
            if (i>0) offsets[i]+=offsets[i-1];
            if (r.ReadInt32()!=offsets[i]) throw new InvalidDataException("Invalid movement offsets.");
        }
        CombinedStudy.End(r);
        return new(desired,arcs,offsets,unmet);
    }

    internal static void AtGraph(BoulevardGraph g,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
    {
        if (!Enabled) return;
        Roots=parcels.Count(p=>p.Workers(settings.EmployedResidentPercent/100)>0)+parcels.Count(p=>p.Jobs>0);
        if (Trace || Prefix.Length==0) Map(g,Prefix.Length==0?"tools/la-preview/out/gp182-la":Prefix,token);
        if (Prefix.Length==0) Paths(g,parcels,settings,token);
        if (!Metro) return;
        var demand=Thaw(g,settings);
        // Keep all streets, turn slots and junctions. No destination policies
        // are needed after the exact movement arrays have been assembled.
        var routes=new AccessRoutes(g.WithGates([]),token);
        if (SupplyAt!=0)
        {
            MeasureSupply(routes,demand,settings,Key(g,settings),token);
            CombinedStudy.Stop();
        }
        var pressure=Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray();
        var timing=new SignalTiming(routes,demand,settings,SignalPolicy.Coordinated);
        var result=SpillbackStudy.Run(routes,demand,settings,true,token,pressure,timing);
        if (result.MaxServiceExcess>1e-7 || result.MaxStorageExcess>1e-7 ||
            result.Journeys.Any(j=>!double.IsFinite(j.Balance)||Math.Abs(j.Balance)>1e-5))
            throw new InvalidDataException("Spillback check failed.");
        using var reader=CombinedStudy.Read("prices");
        if (reader.ReadInt32()!=pressure.Length) throw new InvalidDataException("Invalid GP-180 gate count.");
        foreach (var p in pressure)
            if (p.Delay!=new GateDelay(reader.ReadDouble(),reader.ReadDouble()))
                throw new InvalidDataException("Work price differs from the original LA run.");
        CombinedStudy.End(reader);
        Console.WriteLine($"GP-182 replay matched all {pressure.Length} work price pairs. Unmet shopping {demand.UnmetShopping:R}");
        CombinedStudy.Stop();
    }

    // Choose boundaries with the full site gates before dropping unused
    // destination policies from the frozen pressure replay.
    private static void Map(BoulevardGraph g,string prefix,CancellationToken token)
    {
        var keep=DirectionalTransfers.ProtectedRoads(g,token);
        var areas=new TransferAreas(g,Roots,token);
        File.WriteAllLines(prefix+"-access.csv",
            g.Gates.SelectMany(a=>a.AccessNodes).Distinct().Order().Select(i=>i.ToString()).Prepend("node"));
        using var map=new StreamWriter(prefix+"-map.csv");
        map.WriteLine("link,kind,start,end,x,y,u,v,side,other,keep,capacity,storage");
        for (int i=0;i<g.Links.Length;i++)
        {
            var r=g.Links[i];
            var a=g.Nodes[r.From];
            var b=g.Nodes[r.To];
            double storage=r.LengthMeters*r.Lanes*RoadFlow.JamDensityPerLane;
            map.WriteLine($"{i},{r.Kind},{r.From},{r.To},{a.XCells},{a.YCells},{b.XCells},{b.YCells},{areas.SideAt(r.From)},{areas.SideAt(r.To)},{(keep[i]?1:0)},{r.CapacityPerHour},{storage:R}");
        }
    }
}

internal sealed partial class SpillbackStudy
{
    private struct Visits
    {
        internal int Calls,Checks,Shortages,Late,Small,Rescheduled,SignalBins,RoadBins,Searches,ReverseSearches;
    }
    private struct Cuts
    {
        internal int Forward,Small,Blocked;
    }
    private static int _pass;
    private Visits[]? _visits;
    private Cuts[]? _cuts;
    private AccessRoutes? _source;
    private AccessRoutes.Demand? _frozen;
    private int _sweep;
    private long _totalVisits,_totalShortages,_totalLate,_totalSmall;
    private int _sweeps,_reverseSweeps;
    private double[]? _grants;
    private IncrementalHash? _digest;
    private readonly double[]? _seconds=AreaWork.Tail ? new double[5] : null;
    private readonly double[]? _reductions=AreaWork.Tail ? new double[5] : null;
    private long _since;
    private int _band;

    partial void TraceStart(AccessRoutes routes,AccessRoutes.Demand demand)
    {
        if (!AreaWork.Enabled) return;
        _source=routes;
        _frozen=demand;
        _digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        _grants=new double[_flows.Length];
        if (!AreaWork.Trace) return;
        _visits=new Visits[Roads.Length];
        _cuts=new Cuts[_flows.Length];
    }

    partial void TraceBin(int bin)
    {
        _sweeps=_reverseSweeps=0;
        _totalVisits=_totalLate=_totalShortages=_totalSmall=0;
    }

    partial void TraceLimit(int road,double total)
    {
        if (_visits==null) return;
        if (total>Roads[road].Capacity) _visits[road].RoadBins++;
        int g=Roads.Length+2*road;
        if (_requests[g]>_service[g] || _requests[g+1]>_service[g+1]) _visits[road].SignalBins++;
    }

    partial void SampleCuts(bool storage,int sweep,bool finished)
    {
        if (!finished) _sweep=sweep;
        else if (storage) _reverseSweeps=sweep;
        else _sweeps=sweep;
        if (storage || _seconds==null || !finished && sweep!=0 && sweep!=64 && sweep!=128 &&
            sweep!=256 && sweep!=MaxSweeps) return;
        // Measure the actual monotone reduction in the grant array. Keep
        // the time to take these snapshots out of the elapsed band times.
        if (sweep==0 && !finished) _band=0;
        else _seconds[_band]+=Stopwatch.GetElapsedTime(_since).TotalSeconds;
        double delta=0;
        for (int i=0;i<_flows.Length;i++)
        {
            double grant=_flows[i].Grant;
            if (sweep>0) delta+=_grants![i]-grant;
            _grants![i]=grant;
        }
        _reductions![_band]+=delta;
        if (!finished && sweep!=0) _band++;
        _since=Stopwatch.GetTimestamp();
    }

    partial void CheckSkipped(int road,int mask)
    {
        if (_visits==null) return;
        ref var v=ref _visits[road];
        v.Calls++;
        v.Checks+=System.Numerics.BitOperations.PopCount((uint)mask);
        _totalVisits++;
        if (_sweep>=64) { v.Late++; _totalLate++; }
    }

    partial void TraceShortage(int road,int kind,double amount)
    {
        if (_visits==null) return;
        _visits[road].Shortages++;
        _totalShortages++;
        if (amount<1e-6) { _visits[road].Small++; _totalSmall++; }
    }

    partial void TraceForward(ref Flow flow,double cut)
    {
        if (_cuts==null) return;
        // The ref is an element of this contiguous flow array.
        int slot=(int)(Unsafe.ByteOffset(ref _flows[0],ref flow)/Unsafe.SizeOf<Flow>());
        _cuts[slot].Forward++;
        if (cut<1e-6) _cuts[slot].Small++;
    }

    partial void TraceReschedule(int road)
    {
        if (_visits!=null && road>=0 && !_pending[road]) _visits[road].Rescheduled++;
    }

    partial void TraceBlock(int slot,double cut)
    {
        if (_cuts!=null) _cuts[slot].Blocked++;
    }

    partial void TracePath(int road,bool storage)
    {
        if (!storage && AreaWork.SupplyAt!=0) _searchVisits++;
        if (_visits==null) return;
        if (storage) _visits[road].ReverseSearches++;
        else _visits[road].Searches++;
    }

    partial void TraceCommit(int bin)
    {
        if (_grants==null) return;
        long start=Stopwatch.GetTimestamp();
        for (int i=0;i<_flows.Length;i++) _grants[i]=_flows[i].Grant;
        _digest!.AppendData(BitConverter.GetBytes(bin));
        _digest.AppendData(MemoryMarshal.AsBytes(_grants.AsSpan()));
        if (CombinedStudy.Sections) CompareSections(bin,_grants);
        if (AreaWork.SupplyAt!=0)
        {
            if (AreaWork.Metro) AreaWork.CompareGrants(bin,_grants);
            _auditSeconds+=Stopwatch.GetElapsedTime(start).TotalSeconds;
        }
        if (_visits!=null)
            Console.WriteLine($"GP-182 bin {_pass} {bin} {_sweeps} {_reverseSweeps} {_totalVisits} {_totalShortages} {_totalLate} {_totalSmall}");
    }

    partial void TraceEnd(Pressure[] resources)
    {
        if (MacroGrid.Enabled)
        {
            if (!(MaxServiceExcess<=1e-7 && MaxStorageExcess<=1e-7) ||
                Journeys.Any(j=>!double.IsFinite(j.Balance)||Math.Abs(j.Balance)>1e-5 || j.Queued<0 || j.Held<0))
                throw new InvalidDataException("Service, storage or balance check failed.");
            Console.WriteLine($"GP-185 pressure active {_active.Length} movements {_moves.Length} excess {MaxStorageExcess:R} {MaxServiceExcess:R} balance {Journeys.Max(j=>Math.Abs(j.Balance)):R}");
        }
        if (_digest==null) return;
        long start=Stopwatch.GetTimestamp();
        using var hash=_digest;
        if (_seconds!=null)
            for (int i=0;i<_seconds.Length;i++)
                Console.WriteLine($"GP-182 band {_pass} {i} {_seconds[i]:R} {_reductions![i]:R}");
        foreach (var p in resources)
        {
            var x=p.Delay;
            var y=p.ShoppingDelay;
            hash.AppendData(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref x,1)));
            hash.AppendData(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref y,1)));
        }
        string digest=Convert.ToHexString(hash.GetHashAndReset());
        if (CombinedStudy.Sections) SectionDigest=digest;
        Console.WriteLine($"GP-182 pass {_pass} {digest} active {_active.Length} movements {_moves.Length} excess {MaxStorageExcess:R} {MaxServiceExcess:R} rounding {Rounding:R} balance {Journeys.Max(j=>Math.Abs(j.Balance)):R} queued {Journeys.Sum(j=>j.Queued):R} held {Journeys.Sum(j=>j.Held):R}");
        if (AreaWork.SupplyAt!=0) ReportReconciliation(digest,start);
        if (CombinedStudy.Sections) LastSectionStudy=this;
        if (_visits!=null) Export(resources);
        _pass++;
    }

    private void Export(Pressure[] resources)
    {
        string stem=$"{AreaWork.Prefix}-{_pass}";
        using var roads=new StreamWriter(stem+"-roads.csv");
        using var arcs=new StreamWriter(stem+"-arcs.csv");
        roads.WriteLine("link,workOut,workBack,shopOut,shopBack,visits,checks,shortages,late,small,requeues,signal,capacity,path,reverse,full,blocked,queue,roadDelay,workDelay,shopDelay");
        static double Max(GateDelay x)=>Math.Max(x.Out,x.Back);
        for (int i=0;i<Roads.Length;i++)
        {
            var v=_visits![i];
            var d=_frozen!.Desired[i];
            var r=Roads[i];
            var a=resources[_source!.Left(i)];
            var b=resources[_source.Through(i)];
            double w=Max(resources[i].Delay);
            double work=Math.Max(w,Math.Max(Max(a.Delay),Max(b.Delay)));
            double shop=Math.Max(Max(resources[i].ShoppingDelay),Math.Max(Max(a.ShoppingDelay),Max(b.ShoppingDelay)));
            roads.WriteLine($"{i},{d.WorkOut:R},{d.WorkBack:R},{d.ShopOut:R},{d.ShopBack:R},{v.Calls},{v.Checks},{v.Shortages},{v.Late},{v.Small},{v.Rescheduled},{v.SignalBins},{v.RoadBins},{v.Searches},{v.ReverseSearches},{r.FullBins},{r.BlockedAttempts:R},{r.PeakQueue:R},{w:R},{work:R},{shop:R}");
        }
        arcs.WriteLine("start,end,gate,kind,daily,cuts,small,blocked");
        foreach (ref var m in _moves.AsSpan())
        {
            var c=_cuts![m.Slot];
            arcs.WriteLine($"{m.From},{m.To},{m.Gate},{m.Kind},{m.Daily:R},{c.Forward},{c.Small},{c.Blocked}");
        }
    }
}
