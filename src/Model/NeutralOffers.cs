using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Megablock;

// Only for the neutral, five-level assignment. All levels share one frozen
// commute matrix, budget rule and decay. Wages, routes and pay bids in the
// economic market can change the choice set and must never use this cache.
internal sealed class NeutralOffers : IDisposable
{
    internal readonly record struct Offer(int Job,double Decay);
    private readonly Func<int,double[]> _out,_back;
    private readonly bool _limit;
    private readonly double _tau;
    private readonly int[] _sites;
    private readonly int _words;
    private readonly ulong[]?[] _eligible;
    private readonly Offer[] _scratch;
    private readonly Offer[][]? _rows;
    private readonly SafeFileHandle? _file;
    private readonly (long Offset,int Count)[] _index;
    private long _end;

    internal NeutralOffers(TravelTable outward,TravelTable homeward,double[] jobs,bool limit,double tau)
    {
        _out=outward.RowReader();
        _back=homeward.RowReader();
        _limit=limit;
        _tau=tau;
        _sites=Enumerable.Range(0,jobs.Length).Where(j=>jobs[j]>0).ToArray();
        _words=(jobs.Length+63)/64;
        _eligible=new ulong[outward.Length][];
        _scratch=new Offer[_sites.Length];
        _index=new (long,int)[outward.Length];
        Array.Fill(_index,(0L,-1));
        if (TravelTable.Large(outward.Length))
            _file=File.OpenHandle(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,FileOptions.DeleteOnClose);
        else _rows=new Offer[outward.Length][];
    }

    // Origins are processed in sequence. Keep at most one row in memory
    // above the large-map threshold, including when a later tier adds homes.
    internal ReadOnlySpan<Offer> For(int h)
    {
        var (offset,count)=_index[h];
        if (count>=0)
        {
            if (_rows!=null) return _rows[h];
            var remaining=MemoryMarshal.AsBytes(_scratch.AsSpan(0,count));
            while (!remaining.IsEmpty)
            {
                int n=RandomAccess.Read(_file!,remaining,offset);
                if (n==0) throw new EndOfStreamException("Incomplete employment offers.");
                offset+=n;
                remaining=remaining[n..];
            }
            return _scratch.AsSpan(0,count);
        }

        var reachable=_eligible[h]=new ulong[_words];
        var outward=_out(h);
        var back=_back(h);
        count=0;
        foreach (int j in _sites)
        {
            if (!new Commute(outward[j],back[j]).CanHire(_limit)) continue;
            // A legal exchange can exist even if the exponential underflows.
            reachable[j>>6]|=1UL<<(j&63);
            double decay=TrafficDemand.Gravity(1,outward[j],_tau);
            if (decay>0) _scratch[count++]=new(j,decay);
        }
        var row=_scratch.AsSpan(0,count);
        _index[h]=(_end,count);
        if (_rows!=null) _rows[h]=row.ToArray();
        else
        {
            var bytes=MemoryMarshal.AsBytes(row);
            RandomAccess.Write(_file!,bytes,_end);
            _end+=bytes.Length;
        }
        return row;
    }

    // Vacancy transfers only consume openings. A donor with no reachable
    // opening at the start of repair can never take part in this exchange.
    // Use the same frozen vacancy set for waiting homes as the scalar scan.
    internal bool[] CanReachVacancies(double[] vacancies,double tiny)
    {
        var open=new ulong[_words];
        for (int j=0;j<vacancies.Length;j++)
            if (vacancies[j]>tiny) open[j>>6]|=1UL<<(j&63);
        var result=new bool[_eligible.Length];
        for (int h=0;h<result.Length;h++)
        {
            // Only homes that proposed can donate. If a tier submitted
            // nothing, no exchange can occur regardless of its waiting count.
            if (_eligible[h] is not {} row) continue;
            for (int k=0;k<open.Length;k++)
                if ((row[k]&open[k])!=0) { result[h]=true; break; }
        }
        return result;
    }

    internal bool Eligible(int h,int j) =>
        _eligible[h] is {} row && (row[j>>6]&(1UL<<(j&63)))!=0;

    public void Dispose() => _file?.Dispose();
}
