using System.Diagnostics;

namespace Megablock;

// Isolate ordered enumeration from bid sorting, retention and road work.
// Synthetic frozen inputs only. No turn, alternative solver or saved city.
internal static class CandidateBenchmark
{
    // Same slots and order on both sides. Include the price index build,
    // all tier and vacancy masks and the ordered sum before sampling.
    internal static int Weights()
    {
        const int n=768;
        var am=TravelTable.Create(n,false);
        var pm=am.Transpose();
        var workers=Enumerable.Repeat(50d,n).ToArray();
        var slots=Enumerable.Range(0,n*2).Select(k=>(Site:k/2,Office:k%2==0,Count:12d)).ToList();
        var openings=new[]{slots.Select(x=>x.Count).ToArray(),slots.Select((x,k)=>k%3==0 ? 1d : 0d).ToArray()};
        var premiums=Enumerable.Range(0,Levels.Count).Select(q=>
            slots.Select(s=>s.Office ? q*30d : 0).ToArray()).ToArray();
        var ids=new int[slots.Count];
        var decay=new double[slots.Count];
        foreach (int spacing in new[]{2,11})
        {
            for (int h=0;h<n;h++)
            for (int j=0;j<n;j++)
                am[h][j]=Math.Abs(h-j)*spacing+(h>j ? 60 : 0);
            (long Visits,ulong Hash,long Reuse) Sweep(bool fast)
            {
                var index=new EmploymentCandidates(am,pm,null,default,live:true);
                var read=WorkAccess.CostReader(am,pm);
                long visited=0,reused=0;
                ulong hash=0;
                for (int q=Levels.Count-1;q>=0;q--)
                {
                    var premium=premiums[q];
                    index.BeginTier(q,slots,workers,(_,_)=>true,default,_=>true,premium);
                    foreach (var jobs in openings)
                    {
                        index.Open(jobs,0);
                        for (int h=0;h<n;h++)
                        {
                            double sum=0;
                            if (fast)
                                sum=index.Weigh(h,jobs,1200,new(null,null),ids,decay,ref visited,ref reused,out _);
                            else
                            {
                                int count=0;
                                var scan=new EmploymentCandidates.Scan(index,h,null,0);
                                while (scan.Next(out int k))
                                {
                                    visited++;
                                    if (!index.Allows(h,k)) continue;
                                    double cost=.5*(read(h,slots[k].Site).Total-premium[k]);
                                    double factor=TrafficDemand.Gravity(1,cost,1200);
                                    if (jobs[k]*factor<=0) continue;
                                    ids[count++]=k;
                                    decay[k]=factor;
                                    sum+=jobs[k]*factor;
                                }
                            }
                            hash=unchecked(hash*16777619+BitConverter.DoubleToUInt64Bits(sum));
                        }
                    }
                }
                return (visited,hash,reused);
            }
            var reference=Sweep(false);
            Sweep(true);
            for (int r=0;r<6;r++)
            for (int arm=0;arm<2;arm++)
            {
                bool fast=(r+arm)%2==1;
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                var result=Sweep(fast);
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
                if (result.Visits!=reference.Visits || result.Hash!=reference.Hash)
                    throw new InvalidDataException("Candidate weight sums changed.");
                Console.WriteLine($"{spacing} {r+1} {(fast ? "row" : "scalar")} {ms:F3} ms {bytes} B {result.Visits} visits {result.Reuse} reused {result.Hash:X16}");
            }
        }
        return 0;
    }

    internal static int Run()
    {
        const int n=768, repeats=5;
        Console.WriteLine($"{Environment.Version} {n} homes, two slots per site, five tiers, two vacancy snapshots");
        var slots=Enumerable.Range(0,n*2).Select(k=>(Site:k/2,Office:k%2==0,Count:1d)).ToList();
        var workers=Enumerable.Repeat(1d,n).ToArray();
        var openings=new[]{slots.Select(_=>1d).ToArray(),slots.Select((_,k)=>k%3==0 ? 1d : 0d).ToArray()};
        var sites=new TrafficParcel[n];
        foreach (bool sparse in new[]{false,true})
        {
            var am=TravelTable.Create(n,false);
            var pm=am.Transpose();
            for (int h=0;h<n;h++)
            for (int j=0;j<n;j++)
                am[h][j]=Math.Abs(h-j)*(sparse ? 11 : 2)+(h>j ? 60 : 0);
            var bounds=new TurnAccessibility(sites,am,pm,default);
            var cost=WorkAccess.CostReader(am,pm);
            double Net(int k,double seconds)
            {
                double gross=slots[k].Office ? 1.04 : 1;
                return gross-ResidentialValue.TimeCost(seconds,gross,1);
            }
            double Minimum(int h)=>sparse && h%5==0 ? .97 : .85;
            bool Accept(int h,int k)=>Net(k,cost(h,slots[k].Site).Total)>Minimum(h);
            var open=new int[slots.Count];
            (long Count,ulong Hash) Sweep(bool indexed)
            {
                var index=indexed ? new EmploymentCandidates(am,pm,bounds,default) : null;
                long count=0;
                ulong hash=0;
                for (int level=Levels.Count-1;level>=0;level--)
                {
                    if (index!=null)
                    {
                        double worst=double.PositiveInfinity;
                        for (int k=0;k<slots.Count;k++) worst=Math.Min(worst,Net(k,Commute.HiringLimit));
                        index.BeginTier(level,slots,workers,Accept,default,h=>worst>Minimum(h));
                    }
                    foreach (var jobs in openings)
                    {
                        int length=0;
                        if (index!=null) index.Open(jobs,0);
                        else for (int k=0;k<jobs.Length;k++) if (jobs[k]>0) open[length++]=k;
                        for (int h=0;h<n;h++)
                        {
                            void Visit(int k)
                            {
                                count++;
                                hash=unchecked(hash*16777619+(uint)(h*slots.Count+k));
                            }
                            if (index!=null)
                            {
                                var scan=new EmploymentCandidates.Scan(index,h,null,0);
                                while (scan.Next(out int k))
                                    if (index.Allows(h,k)) Visit(k);
                            }
                            else for (int i=0;i<length;i++)
                            {
                                int k=open[i],j=slots[k].Site;
                                if (bounds.WorkCandidate(h,j,level) && cost(h,j).CanHire(true) && Accept(h,k))
                                    Visit(k);
                            }
                        }
                    }
                }
                return (count,hash);
            }
            var expected=Sweep(false);
            if (Sweep(true)!=expected) throw new InvalidDataException("Candidate order changed.");
            Console.WriteLine($"{(sparse ? "Separated" : "Dense")} {expected.Count} candidates, ordered checksum {expected.Hash:X16}");
            for (int r=0;r<repeats;r++)
            for (int i=0;i<2;i++)
            {
                bool indexed=(i+r)%2!=0;
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                var result=Sweep(indexed);
                double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
                if (result!=expected) throw new InvalidDataException("Candidate order changed.");
                Console.WriteLine($"{r+1} {(indexed ? "indexed" : "direct")} {ms:F3} ms {bytes} B");
            }
        }
        return 0;
    }
}
