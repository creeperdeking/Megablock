namespace Megablock;

public static partial class TrafficDemand
{
    // Shopping has one offer per store, no wage bids, exchanges or priority
    // debits. Frozen margins and one denominator per home therefore suffice
    // to reproduce each proposal exactly. Costs never change within Shop.
    private sealed record VisitPass(double[] Visits,double[] Slots,int[] Open,
        double[] Sum,double[] Factor);

    private static bool ShopReachable(double a,double b) =>
        a>=0 && b>=0 && double.IsFinite(a+b);

    internal sealed record VisitAllocation(double[] Customers,double[] Vacant,double[] Unmatched,
        double[] Residual,double[] Served,(int Destination,double Visits)[][]? Rows);


    internal static VisitAllocation AllocateVisits(double[] eligible,double[] capacity,
        TravelTable outward,TravelTable homeward,double[] benefit,double tau,bool totalsOnly,
        CancellationToken token,TurnAccessibility? access=null)
    {
        int n=eligible.Length;
        var there=outward.RowReader();
        var back=homeward.RowReader();
        var visits=eligible;
        var slots=capacity;
        var demand=new double[n];
        var weights=new double[n];
        var passes=new List<VisitPass>();
        int[] Open() => Enumerable.Range(0,n).Where(j=>slots[j]>Tolerance).ToArray();
        int[] open=Open();

        double Weight(int home,double a,double b,int j,double available) =>
            (access==null || access.ShoppingCandidate(home,j)) && ShopReachable(a,b) ? Gravity(available,.5*(a+b)-benefit[j],tau) : 0;

        for (int iteration=0;iteration<IterationLimit;iteration++)
        {
            using var timing=SimulationProfile.Stage("shopping proposals");
            var sum=new double[n];
            var factor=new double[n];
            int count=0;
            Array.Clear(demand);
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                if (visits[h]<=Tolerance || open.Length==0) continue;
                var a=there(h);
                var b=back(h);
                double total=0;
                foreach (int j in open)
                {
                    double w=weights[j]=Weight(h,a[j],b[j],j,slots[j]);
                    if (w<=0) continue;
                    total+=w;
                    count++;
                }
                if (total<=0) continue;
                sum[h]=total;
                foreach (int j in open)
                    if (weights[j]>0) demand[j]+=visits[h]*weights[j]/total;
            }
            SimulationProfile.Count("shopping offers",count);
            timing.Next("shopping acceptance");
            Proposals(iteration,count);
            if (count==0) break;

            foreach (int j in open)
                if (demand[j]>0) factor[j]=Math.Min(1,slots[j]/demand[j]);
            var pass=new VisitPass(visits,slots,open,sum,factor);
            passes.Add(pass);
            visits=(double[])visits.Clone();
            slots=(double[])slots.Clone();
            // Debit in the same home/store order as AllocateCapacity. Using
            // demand * factor here would round differently near exhaustion.
            double accepted=0;
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                if (sum[h]<=0) continue;
                var a=there(h);
                var b=back(h);
                foreach (int j in open)
                {
                    double w=Weight(h,a[j],b[j],j,pass.Slots[j]);
                    double take=pass.Visits[h]*w/sum[h]*factor[j];
                    if (take<=0) continue;
                    accepted+=take;
                    visits[h]=Math.Max(0,visits[h]-take);
                    slots[j]=Math.Max(0,slots[j]-take);
                }
            }
            open=Open();
            if (accepted<=Tolerance) break;
        }

        using var finish=SimulationProfile.Stage("shopping rows");
        var unmatched=new double[n];
        var residual=new double[n];
        var customers=new double[n];
        var served=new double[n];
        var rows=totalsOnly ? null : new (int Destination,double Visits)[n][];
        var amounts=new double[n];
        var sites=new int[n];
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            if (rows!=null) rows[h]=[];
            double left=visits[h];
            residual[h]=left;
            if (eligible[h]<=Tolerance) continue;
            if (passes.Count==0 && open.Length==0)
            {
                unmatched[h]=left;
                residual[h]=0;
                continue;
            }
            var a=there(h);
            var b=back(h);
            if (left>Tolerance)
            {
                bool reachable=false;
                foreach (int j in open)
                    if ((access==null || access.ShoppingCandidate(h,j)) && ShopReachable(a[j],b[j])) { reachable=true; break; }
                if (!reachable)
                {
                    residual[h]=0;
                    unmatched[h]=left;
                }
            }

            // Merge repeat visits per pair before adding to the store total.
            // One store occurs at most once per final row, so its additions
            // remain in home order even without sorting the bootstrap rows.
            int used=0;
            foreach (var pass in passes)
            {
                if (pass.Sum[h]<=0) continue;
                foreach (int j in pass.Open)
                {
                    double w=Weight(h,a[j],b[j],j,pass.Slots[j]);
                    double take=pass.Visits[h]*w/pass.Sum[h]*pass.Factor[j];
                    if (take<=0) continue;
                    if (amounts[j]==0) sites[used++]=j;
                    amounts[j]+=take;
                }
            }
            var row=rows==null || used==0 ? null : new (int Destination,double Visits)[used];
            for (int i=0;i<used;i++)
            {
                int j=sites[i];
                double v=amounts[j];
                if (v<0 || !ShopReachable(a[j],b[j])) throw new InvalidOperationException("Invalid shop visit.");
                customers[j]+=v;
                served[h]+=v;
                if (row!=null) row[i]=(j,v);
                amounts[j]=0;
            }
            if (row!=null)
            {
                AssignmentRows.Sort(row);
                rows![h]=row;
            }
        }
        return new(customers,slots,unmatched,residual,served,rows);
    }
}
