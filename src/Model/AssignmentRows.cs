using System.Runtime.InteropServices;

namespace Megablock;

// Accepted offers arrive grouped by origin in each pass. Index just the
// current origin, retaining insertion order across passes for donor exchanges.
internal sealed class AssignmentRows(int origins,int destinations)
{
    private sealed class Row(int capacity)
    {
        internal (int Destination,double Workers)[] Items=new (int,double)[capacity];
        internal int Count;
        internal bool Ordered=true;
        internal void Add(int j,double amount)
        {
            if (Count==Items.Length) Array.Resize(ref Items,Math.Max(4,Count+Count/4));
            if (Count>0 && Items[Count-1].Destination>=j) Ordered=false;
            Items[Count++]=(j,amount);
        }
    }

    private readonly Row?[] _rows=new Row?[origins];
    private readonly int[] _capacity=new int[origins];
    // The first pass normally includes every reachable slot. Reserve
    // exactly that row when acceptance begins and transfer it on finish.
    internal void Expect(int h,int offers) => _capacity[h]=offers;
    private readonly int[] _slot=new int[destinations];
    private readonly int[] _owner=new int[destinations];
    private readonly List<(int Home,int Start,int Count)> _runs=new();
    private int _current=-1;
    private int _version;
    private PayBids? _exchange;

    // A neutral first pass has at most one offer per site in increasing
    // order. Store it in the eventual result row, without a second copy on
    // disk or a hash/index lookup. Do not debit either margin before all
    // homes have contributed to frozen demand.
    internal void Propose(int h,List<(int Destination,double Weight)> weights,double workers,double sum,
        double[] demand)
    {
        var row=_rows[h]=new Row(weights.Count);
        foreach (var (j,weight) in weights)
        {
            double amount=workers*weight/sum;
            row.Items[row.Count++]=(j,amount);
            demand[j]+=amount;
        }
    }

    // Wage bids also emit each slot once, in willingness order. Retain
    // that order for exchanges and switch off binary search when necessary.
    internal void ProposeBids(int h,List<(int Origin,int Destination,double Amount)> bids,double[] demand)
    {
        if (bids.Count==0) return;
        var row=_rows[h]=new Row(bids.Count);
        foreach (var (_,j,amount) in bids)
        {
            row.Add(j,amount);
            demand[j]+=amount;
        }
    }

    internal double AcceptFirst(double[] factors,double[] workers,double[] jobs,CancellationToken token,PayBids? bids)
    {
        double accepted=0;
        for (int h=0;h<_rows.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (_rows[h] is not {} row) continue;
            int used=0;
            for (int i=0;i<row.Count;i++)
            {
                var (j,amount)=row.Items[i];
                double take=amount*factors[j];
                if (take<=0) continue;
                bids?.Book(h,j,take);
                accepted+=take;
                row.Items[used++]=(j,take);
                workers[h]=Math.Max(0,workers[h]-take);
                jobs[j]=Math.Max(0,jobs[j]-take);
            }
            row.Count=used;
            if (used>0) _runs.Add((h,0,used));
        }
        return accepted;
    }

    private Row Select(int h)
    {
        var row=_rows[h]??=new(_capacity[h]);
        if (_current==h) return row;
        _current=h;
        if (++_version==int.MaxValue)
        {
            Array.Clear(_owner);
            _version=1;
        }
        for (int i=0;i<row.Count;i++)
        {
            int j=row.Items[i].Destination;
            _slot[j]=i;
            _owner[j]=_version;
        }
        return row;
    }

    // Exchanges jump between the donor and the waiting home. Neutral offers
    // arrive in site order, so look up existing entries in logarithmic time
    // instead of rebuilding a whole index twice per swap. During wage
    // exchanges the pay ledger already indexes all booked destinations.
    private int Find(int h,int j)
    {
        if (_rows[h] is not {} row) return -1;
        if (_exchange!=null)
        {
            int position=_exchange.Assignment(h,j);
            return (uint)position<row.Count && row.Items[position].Destination==j ? position : -1;
        }
        if (_current==h || !row.Ordered)
        {
            Select(h);
            return _owner[j]==_version ? _slot[j] : -1;
        }
        int lo=0,hi=row.Count;
        while (lo<hi)
        {
            int mid=(lo+hi)/2;
            int site=row.Items[mid].Destination;
            if (site==j) return mid;
            if (site<j) lo=mid+1;
            else hi=mid;
        }
        return -1;
    }

    internal double Get(int h,int j)
    {
        int i=Find(h,j);
        return i<0 ? 0 : _rows[h]!.Items[i].Workers;
    }

    internal void Adjust(int h,int j,double amount)
    {
        int i=Find(h,j);
        if (i>=0) _rows[h]!.Items[i].Workers+=amount;
        else if (_exchange!=null)
        {
            // New transfers cannot donate again in the same repair.
            var row=_rows[h]??=new(0);
            _exchange.Remember(h,j,row.Count);
            row.Add(j,amount);
            _current=-1;
        }
        else Add(h,j,amount);
    }

    internal void Add(int h,int j,double amount)
    {
        var row=Select(h);
        if (_owner[j]==_version)
        {
            int i=_slot[j];
            row.Items[i]=(j,row.Items[i].Workers+amount);
            return;
        }
        if (_runs.Count>0 && _runs[^1].Home==h)
        {
            var last=_runs[^1];
            _runs[^1]=(h,last.Start,last.Count+1);
        }
        else _runs.Add((h,row.Count,1));
        _slot[j]=row.Count;
        _owner[j]=_version;
        row.Add(j,amount);
    }

    internal void CollectDonors(List<int>?[] donors,double[] vacancies,double tiny,bool[]? possible=null,
        PayBids? bids=null)
    {
        _exchange=bids;
        foreach (var (h,start,count) in _runs)
        {
            if (possible!=null && !possible[h]) continue;
            var row=_rows[h]!;
            for (int i=start;i<start+count;i++)
            {
                var (j,amount)=row.Items[i];
                bids?.Remember(h,j,i);
                if (amount>tiny && vacancies[j]<=tiny) (donors[j]??=new()).Add(h);
            }
        }
    }

    internal (int Destination,double Workers)[] Finish(int h,out double assigned,bool deferSort=false)
    {
        assigned=0;
        var row=_rows[h];
        if (row==null) return [];
        _rows[h]=null;
        var items=row.Items;
        int used=0;
        for (int i=0;i<row.Count;i++)
        {
            var pair=items[i];
            if (pair.Workers<=0) continue;
            items[used++]=pair;
            assigned+=pair.Workers;
        }
        if (used==0) return [];
        Array.Resize(ref items,used);
        if (!deferSort) Sort(items);
        return items;
    }

    internal static void Sort((int Destination,double Workers)[] items) =>
        Array.Sort(items,static (left,right)=>right.Workers.CompareTo(left.Workers));
}

// Acceptance needs the complete demand vector, but only one batch of the
// original frozen proposals. Preserve their order and binary64 amounts.
internal sealed class ProposalBuffer : IDisposable
{
    private const int Batch=262144;
    private FileStream? _file;
    private int _count;
    internal int Count => _count+Pending.Count;
    internal readonly List<(int Origin,int Destination,double Amount)> Pending=new();

    internal void Start()
    {
        if (_file!=null) _file.Position=0;
        _count=0;
        Pending.Clear();
    }

    internal void FlushIfFull()
    {
        if (Pending.Count<Batch) return;
        _file??=new FileStream(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,4096,
            FileOptions.DeleteOnClose|FileOptions.SequentialScan);
        _file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Pending)));
        _count=checked(_count+Pending.Count);
        Pending.Clear();
    }

    internal void Accept(Action<int,int,double> apply,CancellationToken token)
    {
        if (_count>0)
        {
            var batch=new (int Origin,int Destination,double Amount)[Math.Min(Batch,_count)];
            _file!.Position=0;
            for (int left=_count;left>0;left-=batch.Length)
            {
                token.ThrowIfCancellationRequested();
                var span=batch.AsSpan(0,Math.Min(left,batch.Length));
                _file.ReadExactly(MemoryMarshal.AsBytes(span));
                foreach (var p in span) apply(p.Origin,p.Destination,p.Amount);
            }
        }
        foreach (var p in Pending) apply(p.Origin,p.Destination,p.Amount);
    }

    public void Dispose() => _file?.Dispose();
}
