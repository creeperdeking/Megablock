namespace Megablock;

// For a given home and job tier, each offer can draw on the people
// willing to take it or a lower net wage. These pools are nested.
// Booking work must respect every cumulative limit, including work
// retained from an earlier round or granted priority after a move.
internal sealed class PayBids(int homes,int slots,Func<int,int,double> willing)
{
    // Keep only encountered offers, in cumulative willingness order. The
    // slot lookup uses one-based indices so an untouched slot costs one int.
    private struct Offer : IComparable<Offer>
    {
        internal int Slot,Assignment;
        internal double Limit,Used,Decay;
        public readonly int CompareTo(Offer other)
        {
            int c=Limit.CompareTo(other.Limit);
            return c!=0 ? c : Slot.CompareTo(other.Slot);
        }
    }

    private sealed class Row(int slots)
    {
        internal readonly int[] Index=new int[slots];
        internal Offer[] Items=[];
        internal int Count;
        internal bool Sorted=true;

        internal void Reserve(int size)
        {
            if (size>Items.Length) Array.Resize(ref Items,size);
        }

        internal void Sort()
        {
            if (Sorted) return;
            Array.Sort(Items,0,Count);
            for (int i=0;i<Count;i++) Index[Items[i].Slot]=i+1;
            Sorted=true;
        }
    }

    // Vacancy checks normally walk a home at a time. Only the current
    // sorted row needs cached prefix and suffix bounds.
    private (double Prefix,double Room,int Through)[]? _bounds;
    private Row? _ready;
    private readonly Row?[] _rows=new Row[homes];
    private readonly double[] _weight=new double[slots],_slack=new double[slots];
    private readonly (int First,double Weight,double Room)[] _groups=new (int,double,double)[slots];

    internal double BidLimit(int h,int k)=>willing(h,k);

    internal void Reserve(int h,int count)
    {
        if (count>0) (_rows[h]??=new(slots)).Reserve(count);
    }

    private ref Offer Include(Row row,int h,int k)
    {
        int position=row.Index[k];
        if (position!=0) return ref row.Items[position-1];
        if (row.Count==row.Items.Length) row.Reserve(Math.Max(4,row.Count+row.Count/4));
        double limit=willing(h,k);
        row.Items[row.Count]=new Offer { Slot=k,Limit=limit>0 ? limit : -1 };
        row.Sorted=false;
        if (_ready==row) _ready=null;
        row.Index[k]=++row.Count;
        return ref row.Items[row.Count-1];
    }

    internal void Book(int h,int k,double amount)
    {
        if (amount==0) return;
        var row=_rows[h]??=new(slots);
        Include(row,h,k).Used+=amount;
        if (_ready==row) _ready=null;
    }

    // During repair the accepted rows are append-only. Their indices
    // survive sorting the pay offers, unlike an index into Items itself.
    internal void Remember(int h,int k,int assignment)
    {
        var row=_rows[h]!;
        row.Items[row.Index[k]-1].Assignment=assignment+1;
    }

    internal int Assignment(int h,int k)
    {
        if (_rows[h] is not {} row || row.Index[k]==0) return -1;
        return row.Items[row.Index[k]-1].Assignment-1;
    }

    private double Limit(Row row,int h,int k)
    {
        int position=row.Index[k];
        if (position!=0 && row.Items[position-1].Limit>0) return row.Items[position-1].Limit;
        return willing(h,k);
    }

    // A reassignment to a better offer relaxes every affected limit.
    // Moving to a worse offer consumes room only below the old wage.
    internal double Room(int h,int k,int from=-1)
    {
        var row=_rows[h];
        double limit=row==null ? willing(h,k) : Limit(row,h,k);
        double until=from<0 ? double.PositiveInfinity : row==null ? willing(h,from) : Limit(row,h,from);
        if (limit>=until) return double.PositiveInfinity;
        if (row==null) return limit;
        row.Sort();
        var items=row.Items;
        // Many vacancies ask about the same unchanged set of hires.
        // Precompute cumulative usage and suffix minima once per row.
        if (from<0)
        {
            var bounds=_bounds??=new (double Prefix,double Room,int Through)[slots];
            if (_ready!=row)
            {
                double sum=0;
                for (int i=0;i<row.Count;i++)
                {
                    sum+=items[i].Used;
                    bounds[i]=(sum,items[i].Limit-sum,i);
                }
                double free=double.PositiveInfinity;
                for (int i=row.Count-1;i>=0;i--)
                {
                    bounds[i].Room=free=Math.Min(free,bounds[i].Room);
                    // An additional hire competes with the entire tied group.
                    if (i+1<row.Count && items[i].Limit==items[i+1].Limit)
                        bounds[i].Through=bounds[i+1].Through;
                }
                _ready=row;
            }
            int index=row.Index[k]-1;
            if (index>=0 && items[index].Limit==limit)
                return Math.Max(0,bounds[bounds[index].Through].Room);
            int lo=0,hi=row.Count;
            while (lo<hi)
            {
                int mid=(lo+hi)/2;
                if (items[mid].Limit<=limit) lo=mid+1;
                else hi=mid;
            }
            double left=lo==0 ? limit : limit-bounds[lo-1].Prefix;
            if (lo<row.Count) left=Math.Min(left,bounds[lo].Room);
            return Math.Max(0,left);
        }
        double prefix=0,room=limit;
        for (int i=0;i<row.Count;i++)
        {
            if (items[i].Limit>=until) break;
            prefix+=items[i].Used;
            room=Math.Min(room,Math.Max(limit,items[i].Limit)-prefix);
            if (room<=0) return 0;
        }
        return Math.Max(0,room);
    }

    // Protect earlier contracts in the same order used by the final
    // payroll audit. Equal offers share any necessary cut proportionally.
    internal void Secure(int h)
    {
        if (_rows[h] is not {} row) return;
        row.Sort();
        var items=row.Items;
        if (_ready==row) _ready=null;
        double prefix=0;
        for (int i=0;i<row.Count;)
        {
            int start=i;
            double requested=0,limit=items[i].Limit;
            do requested+=items[i++].Used;
            while (i<row.Count && items[i].Limit==limit);
            double accepted=Math.Min(requested,Math.Max(0,limit-prefix));
            if (accepted<requested)
                for (int j=start;j<i;j++) items[j].Used*=accepted/requested;
            prefix+=accepted;
        }
    }

    internal double Secured(int h,int k)
    {
        var row=_rows[h]!;
        return row.Items[row.Index[k]-1].Used;
    }

    // Keep gravity proportions wherever possible. Pool adjacent ranges
    // when the cheaper offers would otherwise get a higher bid per unit
    // of weight. A binding prefix redirects excess to better offers.
    internal void Propose(int h,List<(int Destination,double Weight)> weights,double remaining,
        List<(int Origin,int Destination,double Amount)> proposals,double[]? decay=null)
    {
        var row=_rows[h]??=new(slots);
        row.Reserve(weights.Count);
        // The retry after a road cut can have different eligible jobs.
        // Never reuse the previous allocation's candidate set for it.
        for (int i=0;i<row.Count;i++)
        {
            row.Items[i].Decay=0;
            _weight[row.Items[i].Slot]=0;
        }
        foreach (var (k,w) in weights)
        {
            Include(row,h,k).Decay=decay?[k] ?? 0;
            _weight[k]=w;
        }
        row.Sort();
        int count=Split(row,remaining);
        var items=row.Items;
        for (int g=0;g<count;g++)
        {
            var group=_groups[g];
            int stop=g+1<count ? _groups[g+1].First : row.Count;
            for (int i=group.First;i<stop;i++)
            {
                int k=items[i].Slot;
                if (_weight[k]<=0) continue;
                double amount=group.Room*(_weight[k]/group.Weight);
                if (amount>0) proposals.Add((h,k,amount));
                _weight[k]=0;
            }
        }
    }

    // Repeat bids have the same decay and willingness order. Store the
    // proportional ranges, not a second (home,slot,amount) stream. Rebuild
    // unusually fragmented rows from frozen inputs to keep memory bounded.
    private const int MaxRanges=16;
    private readonly record struct Range(int First,int Stop,double Weight,double Room);
    private readonly List<Range> _ranges=new();
    private readonly (int First,int Count)[] _repeat=new (int,int)[homes];
    private readonly double[] _open=new double[slots];

    internal void BeginRepeat(double[] openings)
    {
        Array.Copy(openings,_open,slots);
        _ranges.Clear();
        Array.Clear(_repeat);
    }

    private int Prepare(Row row,double remaining)
    {
        bool any=false;
        for (int i=0;i<row.Count;i++)
        {
            ref readonly var offer=ref row.Items[i];
            int k=offer.Slot;
            double weight=_open[k]>SimulationParameters.Solver.Tolerance ? _open[k]*offer.Decay : 0;
            _weight[k]=weight;
            any|=weight>0;
        }
        return any ? Split(row,remaining) : 0;
    }

    private Range Group(int g,int count,int end)
    {
        var group=_groups[g];
        return new(group.First,g+1<count ? _groups[g+1].First : end,group.Weight,group.Room);
    }

    internal int Repeat(int h,double remaining,double[] demand)
    {
        var row=_rows[h]!;
        int count=Prepare(row,remaining),offers=0;
        if (count==0) return 0;
        _repeat[h]=(_ranges.Count,count);
        for (int g=0;g<count;g++)
        {
            var range=Group(g,count,row.Count);
            if (count<=MaxRanges) _ranges.Add(range);
            for (int i=range.First;i<range.Stop;i++)
            {
                int k=row.Items[i].Slot;
                if (_weight[k]<=0) continue;
                double amount=range.Room*(_weight[k]/range.Weight);
                if (amount<=0) continue;
                demand[k]+=amount;
                offers++;
            }
        }
        return offers;
    }

    internal double AcceptRepeat(double[] factors,double[] workers,double[] jobs,
        AssignmentRows trips,CancellationToken token)
    {
        SimulationProfile.Count("stored repeat ranges",_ranges.Count);
        double accepted=0;
        for (int h=0;h<homes;h++)
        {
            token.ThrowIfCancellationRequested();
            var (first,count)=_repeat[h];
            if (count==0) continue;
            var row=_rows[h]!;
            // No other home's acceptance can change this home's pay ledger.
            if (count>MaxRanges)
            {
                SimulationProfile.Count("reconstructed repeat rows");
                Prepare(row,workers[h]);
            }
            for (int g=0;g<count;g++)
            {
                var range=count>MaxRanges ? Group(g,count,row.Count) : _ranges[first+g];
                for (int i=range.First;i<range.Stop;i++)
                {
                    ref var offer=ref row.Items[i];
                    int k=offer.Slot;
                    if (_open[k]<=SimulationParameters.Solver.Tolerance || offer.Decay<=0) continue;
                    double amount=range.Room*((_open[k]*offer.Decay)/range.Weight);
                    double take=amount*factors[k];
                    if (take<=0) continue;
                    offer.Used+=take;
                    if (_ready==row) _ready=null;
                    accepted+=take;
                    trips.Add(h,k,take);
                    workers[h]=Math.Max(0,workers[h]-take);
                    jobs[k]=Math.Max(0,jobs[k]-take);
                }
            }
        }
        return accepted;
    }

    private int Split(Row row,double remaining)
    {
        var items=row.Items;
        double used=0;
        for (int i=0;i<row.Count;i++)
        {
            used+=items[i].Used;
            _slack[i]=Math.Max(0,items[i].Limit-used);
        }
        // Already booked higher offers can tighten a lower prefix.
        double free=remaining;
        for (int i=row.Count-1;i>=0;i--)
            _slack[i]=free=Math.Min(free,_slack[i]);
        int count=0;
        double prior=0;
        for (int i=0;i<row.Count;i++)
        {
            int k=items[i].Slot;
            if (_weight[k]<=0) continue;
            int first=i;
            double w=_weight[k],room=_slack[i]-prior;
            prior=_slack[i];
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
        return count;
    }
}
