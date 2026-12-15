using System.Diagnostics;

namespace Megablock;

// Isolate the same visit rule with and without proposal buffering. Neither
// calculation here runs a city, changes staffing or estimates road pressure.
internal static class ShoppingBenchmark
{
    internal static int Run()
    {
        const int n=3072;
        const double tau=480;
        var a=TravelTable.Create(n,true);
        var b=TravelTable.Create(n,true);
        var visits=new double[n];
        var capacity=new double[n];
        var benefit=new double[n];
        var row=new double[n];
        for (int h=0;h<n;h++)
        {
            visits[h]=50+h%100;
            capacity[h]=h%4==0 ? 0 : 80+h%120;
            for (int j=0;j<n;j++) row[j]=60+Math.Abs(h-j)*3+(j%8)*20;
            a.SetRow(h,row);
            for (int j=0;j<n;j++) row[j]=90+Math.Abs(h-j)*2+h%100;
            b.SetRow(h,row);
        }
        bool Reach(int h,int j) => a[h][j]>=0 && b[h][j]>=0 && double.IsFinite(a[h][j]+b[h][j]);

        TrafficDemand.VisitAllocation Buffered()
        {
            var result=TrafficDemand.AllocateCapacity(visits,capacity,Reach,
                (h,j)=>.5*(a[h][j]+b[h][j])-benefit[j],tau,default,repair:false);
            var customers=new double[n];
            for (int h=0;h<n;h++)
                foreach (var (j,v) in result.ByOrigin[h])
                {
                    if (v<0 || !Reach(h,j)) throw new InvalidDataException();
                    customers[j]+=v;
                }
            return new(customers,result.Vacant,result.Unmatched,result.Residual,result.Assigned,result.ByOrigin);
        }

        TrafficDemand.VisitAllocation Measure(bool stream,bool opening)
        {
            long bytes=GC.GetTotalAllocatedBytes(true);
            long count=Probe.Proposals;
            long start=Stopwatch.GetTimestamp();
            var result=stream
                ? TrafficDemand.AllocateVisits(visits,capacity,a,b,benefit,tau,opening,default)
                : Buffered();
            double elapsed=Stopwatch.GetElapsedTime(start).TotalSeconds;
            double mb=(GC.GetTotalAllocatedBytes(true)-bytes)/1e6;
            Console.WriteLine($"{(opening ? "opening" : "priced")} {(stream ? "streamed" : "buffered")} {elapsed:F4}s {mb:F2} MB managed, {Probe.Proposals-count} offers");
            return result;
        }

        foreach (bool opening in new[]{true,false})
        {
            if (!opening)
                for (int j=0;j<n;j++) benefit[j]=(j%13-6)*80;
            for (int i=0;i<3;i++)
            {
                bool first=i%2==1;
                var x=Measure(first,opening);
                var y=Measure(!first,opening);
                if (!x.Customers.SequenceEqual(y.Customers) || !x.Vacant.SequenceEqual(y.Vacant) ||
                    !x.Unmatched.SequenceEqual(y.Unmatched) || !x.Residual.SequenceEqual(y.Residual) ||
                    !x.Served.SequenceEqual(y.Served))
                    throw new InvalidDataException("Visit margins differ");
                if (!opening)
                    for (int h=0;h<n;h++)
                        if (!x.Rows![h].SequenceEqual(y.Rows![h]))
                            throw new InvalidDataException($"Priced row {h} differs");
            }
        }
        Console.WriteLine("All margins and priced trips match.");
        return 0;
    }
}
