using System.Diagnostics;

namespace Megablock;

internal sealed partial class SpillbackStudy
{
    internal static SpillbackStudy? LastSectionStudy;
    internal string SectionDigest="";
    internal static readonly Dictionary<int,double[]> ReferenceBins=new();
    private static long _supplyVisits;
    static partial void Frontier(bool storage,int count,int sweep)
    {
        if (!storage && CombinedStudy.Sections) _supplyVisits+=count;
    }
    private long _changedGrants,_slots;
    private int _bins;
    private double _sumGap,_maxGap;

    private void CompareSections(int bin,double[] grants)
    {
        _bins++;
        _slots+=grants.Length;
        if (!ReferenceBins.TryGetValue(bin,out var original))
        {
            if (UseSections) throw new InvalidDataException("Unexpected active interval.");
            ReferenceBins.Add(bin,original=(double[])grants.Clone());
        }
        if (original.Length!=grants.Length) throw new InvalidDataException("Changed movement count.");
        for (int i=0;i<original.Length;i++)
        {
            if (!(grants[i]>=0 && double.IsFinite(grants[i]))) throw new InvalidDataException("Invalid grant.");
            double gap=Math.Abs(grants[i]-original[i]);
            if (gap==0) continue;
            _changedGrants++;
            _sumGap+=gap;
            _maxGap=Math.Max(_maxGap,gap);
        }
    }

    internal void SectionReport()
    {
        if (_bins!=ReferenceBins.Count) throw new InvalidDataException("Missing active interval.");
        Console.WriteLine($"GP-184 supply visits {_supplyVisits} skipped queue {QueueSkips} tiny {SmallQueueSkips} supply {SupplySkips} service {ServiceSkips}");
        _supplyVisits=0;
        Console.WriteLine($"GP-184 joins {Candidates} pairs {Pairs} joined {Projected} retained {Retained} bins {_bins} slots {_slots} changed {_changedGrants} sum {_sumGap:R} max {_maxGap:R}");
        Console.WriteLine($"GP-184 compile {CompileSeconds:F6} project {ProjectSeconds:F6} expand {ExpandSeconds:F6} paths {_pathSeconds:F6} storage {StorageMs/1000:F6}");
    }
}

internal sealed partial class WorkNetwork
{
    private void MeasureSections(Employment matches,RetailPlan shops,CancellationToken token)
    {
        string key=AreaWork.Key(_routes.Graph,_free.Settings);
        bool district=CombinedStudy.Input.StartsWith("District ");
        int repeats=district ? 6 : CombinedStudy.Mode=="--la-routing-sections-repeat" ? 2 : 1;
        long start=Stopwatch.GetTimestamp();
        var demand=_routes.Aggregate(_free,_free.Settings,token,matches,shops,this);
        Verify(demand.Desired);
        double load=Stopwatch.GetElapsedTime(start).TotalSeconds;
        Console.WriteLine($"GP-184 {key} aggregate {load:F6} unmet {demand.UnmetShopping:R}");
        string expected=_routes.Links switch
        {
            122490=>"5A9644C245A4646A2AF53496AE83400C07E14DACD2F49FEC1CBC73C0397CA0AE",
            1246=>"DC0AD1435B2C3721E6DD35B2200FBB725231C83A7A355A7CB9A6AE3A2BF70385",
            3112=>"1CB85127EDC5F44596DB5473657188FABD133D3E0F1CBB155BCB02DCF03CFA02",
            _=>throw new InvalidDataException("Expected a GP-183 opening network.")
        };
        string? reduced=null;
        AreaWork.Enabled=true;
        void Price(bool join,int pair)
        {
            SpillbackStudy.UseSections=join;
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            long timer=Stopwatch.GetTimestamp();
            CongestionEstimate result;
            bool fallback=false;
            try { result=CongestionEstimate.PriceFrozen(_free,_routes,demand,token,true); }
            catch (Exception e) when (join && (e is SpillbackStudy.InvalidSection or InvalidOperationException))
            {
                Console.WriteLine($"GP-184 detailed fallback {e.Message}");
                fallback=true;
                SpillbackStudy.UseSections=false;
                result=CongestionEstimate.PriceFrozen(_free,_routes,demand,token,true);
            }
            double gross=Stopwatch.GetElapsedTime(timer).TotalSeconds;
            long allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
            var study=SpillbackStudy.LastSectionStudy!;
            SpillbackStudy.LastSectionStudy=null;
            study.SectionReport();
            if (join && !fallback) reduced??=study.SectionDigest;
            if (study.SectionDigest!=(join && !fallback ? reduced : expected))
                throw new InvalidDataException("Grants or directional prices differ from the expected replay.");
            double solve=gross-study.AuditSeconds;
            Console.WriteLine($"GP-184 pair {pair} join {join} fallback {fallback} profile {solve:F6} total {load+solve:F6} audit {study.AuditSeconds:F6} gross {gross:F6} bytes {allocated} pending {result.Outstanding:R} deferred {result.Deferred:R} residual {result.ResidualOffers:R}");
            if (pair!=0) return;
            CombinedStudy.Write(join?"section-1":"section-0",w=>
            {
                w.Write(key);
                w.Write(result.Resources.Length);
                foreach (var p in result.Resources)
                {
                    w.Write(p.Delay.Out);
                    w.Write(p.Delay.Back);
                    w.Write(p.ShoppingDelay.Out);
                    w.Write(p.ShoppingDelay.Back);
                    w.Write(p.BlockedEntry);
                }
            },token);
        }
        try
        {
            for (int i=0;i<repeats;i++)
            {
                Price(i%2==1,i);
                Price(i%2==0,i);
            }
        }
        finally
        {
            SpillbackStudy.UseSections=false;
            SpillbackStudy.ReferenceBins.Clear();
            AreaWork.Enabled=false;
        }
        if (district) CompareSupply(matches.Workplaces,shops.RoadTrips!,token);
    }
}
