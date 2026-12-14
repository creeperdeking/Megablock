namespace Megablock;

// For a given home and job tier, each offer can draw on the people
// willing to take it or a lower net wage. These pools are nested.
// Booking work must respect every cumulative limit, including work
// retained from an earlier round or granted priority after a move.
internal sealed class PayBids(int homes,int slots,Func<int,int,double> willing)
{
    private sealed class Row(int count)
    {
        internal readonly double[] Limit=new double[count],Used=new double[count];
        internal readonly List<int> Order=new();
        internal bool Sorted=true;
        internal (double Prefix,double Room)[]? Bounds;
        internal bool Ready;
    }

    private readonly Row?[] _rows=new Row[homes];
    private readonly double[] _weight=new double[slots],_slack=new double[slots];
    private readonly (int First,double Weight,double Room)[] _groups=new (int,double,double)[slots];

    private Row Include(int h,int k)
    {
        var row=_rows[h]??=new(slots);
        if (row.Limit[k]==0)
        {
            double limit=willing(h,k);
            // Zero is also the unseen sentinel.
            row.Limit[k]=limit>0 ? limit : -1;
            row.Order.Add(k);
            row.Sorted=row.Ready=false;
        }
        return row;
    }

    private static void Sort(Row row)
    {
        if (row.Sorted) return;
        row.Order.Sort((a,b)=>{
            int c=row.Limit[a].CompareTo(row.Limit[b]);
            return c!=0 ? c : a.CompareTo(b);
        });
        row.Sorted=true;
    }

    internal void Book(int h,int k,double amount)
    {
        if (amount==0) return;
        var row=Include(h,k);
        row.Used[k]+=amount;
        row.Ready=false;
    }

    // A reassignment to a better offer relaxes every affected limit.
    // Moving to a worse offer consumes room only below the old wage.
    internal double Room(int h,int k,int from=-1)
    {
        double limit=willing(h,k);
        double until=from<0 ? double.PositiveInfinity : willing(h,from);
        if (limit>=until) return double.PositiveInfinity;
        if (_rows[h] is not {} row) return limit;
        Sort(row);
        // Many vacancies ask about the same unchanged set of hires.
        // Precompute cumulative usage and suffix minima once per row.
        if (from<0)
        {
            var bounds=row.Bounds??=new (double Prefix,double Room)[slots];
            if (!row.Ready)
            {
                double sum=0;
                foreach (int i in row.Order)
                {
                    sum+=row.Used[i];
                    bounds[i]=(sum,row.Limit[i]-sum);
                }
                double free=double.PositiveInfinity;
                for (int i=row.Order.Count-1;i>=0;i--)
                {
                    int slot=row.Order[i];
                    bounds[slot].Room=free=Math.Min(free,bounds[slot].Room);
                }
                row.Ready=true;
            }
            int lo=0,hi=row.Order.Count;
            while (lo<hi)
            {
                int mid=(lo+hi)/2;
                if (row.Limit[row.Order[mid]]<=limit) lo=mid+1;
                else hi=mid;
            }
            double left=lo==0 ? limit : limit-bounds[row.Order[lo-1]].Prefix;
            if (lo<row.Order.Count) left=Math.Min(left,bounds[row.Order[lo]].Room);
            return Math.Max(0,left);
        }
        double prefix=0,room=limit;
        foreach (int i in row.Order)
        {
            if (row.Limit[i]>=until) break;
            prefix+=row.Used[i];
            room=Math.Min(room,Math.Max(limit,row.Limit[i])-prefix);
        }
        return Math.Max(0,room);
    }

    // Protect earlier contracts in the same order used by the final
    // payroll audit. Equal offers share any necessary cut proportionally.
    internal void Secure(int h)
    {
        if (_rows[h] is not {} row) return;
        Sort(row);
        row.Ready=false;
        double prefix=0;
        for (int i=0;i<row.Order.Count;)
        {
            int start=i;
            double requested=0,limit=row.Limit[row.Order[i]];
            do requested+=row.Used[row.Order[i++]];
            while (i<row.Order.Count && row.Limit[row.Order[i]]==limit);
            double accepted=Math.Min(requested,Math.Max(0,limit-prefix));
            if (accepted<requested)
                for (int j=start;j<i;j++) row.Used[row.Order[j]]*=accepted/requested;
            prefix+=accepted;
        }
    }

    internal double Secured(int h,int k) => _rows[h]!.Used[k];

    // Keep gravity proportions wherever possible. Pool adjacent ranges
    // when the cheaper offers would otherwise get a higher bid per unit
    // of weight. A binding prefix redirects excess to better offers.
    internal void Propose(int h,List<(int Destination,double Weight)> weights,double remaining,
        List<(int Origin,int Destination,double Amount)> proposals)
    {
        foreach (var (k,w) in weights)
        {
            Include(h,k);
            _weight[k]=w;
        }
        var row=_rows[h]!;
        Sort(row);
        var order=row.Order;
        double used=0;
        foreach (int k in order)
        {
            used+=row.Used[k];
            _slack[k]=Math.Max(0,row.Limit[k]-used);
        }
        // Already booked higher offers can tighten a lower prefix.
        double free=remaining;
        for (int i=order.Count-1;i>=0;i--)
        {
            int k=order[i];
            _slack[k]=free=Math.Min(free,_slack[k]);
        }
        int count=0;
        double prior=0;
        for (int i=0;i<order.Count;i++)
        {
            int k=order[i];
            if (_weight[k]<=0) continue;
            int first=i;
            double w=_weight[k],room=_slack[k]-prior;
            prior=_slack[k];
            while (count>0)
            {
                var last=_groups[count-1];
                if (last.Room*w<room*last.Weight) break;
                count--;
                first=last.First;
                w+=last.Weight;
                room+=last.Room;
            }
            _groups[count++]=(first,w,room);
        }
        for (int g=0;g<count;g++)
        {
            var group=_groups[g];
            int stop=g+1<count ? _groups[g+1].First : order.Count;
            for (int i=group.First;i<stop;i++)
            {
                int k=order[i];
                if (_weight[k]<=0) continue;
                double amount=group.Room*(_weight[k]/group.Weight);
                if (amount>0) proposals.Add((h,k,amount));
                _weight[k]=0;
            }
        }
    }
}
