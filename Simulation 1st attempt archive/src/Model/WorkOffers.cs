namespace Megablock;

// One home-ordered offer per route pair, read in both directions. The
// borrowed buffer is valid only at the destination's retained columns.
internal sealed class WorkOffers
{
    private readonly WorkPairs? _pairs;
    private readonly TravelTable? _dense;
    private readonly TravelTable.Row[]? _packed;
    private readonly double[] _buffer;

    internal WorkOffers(int homes,int jobs,bool mapped,WorkPairs? pairs)
    {
        _pairs=pairs;
        _buffer=new double[Math.Max(homes,jobs)];
        if (pairs==null) _dense=TravelTable.Rectangular(homes,jobs,mapped);
        else _packed=TravelTable.WorkRows(homes,jobs,1,mapped,pairs.ByHome);
    }

    private TravelTable.Row Row(int h) => _dense!=null ? _dense[h] : _packed![h];
    internal void Clear(int h) => Array.Clear(_buffer,0,Row(h).Length);
    internal void Set(int h,int j,double amount) => _buffer[_pairs?.ByHome[h].Slot(j) ?? j]=amount;
    internal void Flush(int h) => Row(h).Store(_buffer);

    internal Func<int,double[]> Reader(bool back)
    {
        if (_dense!=null) return back ? _dense.RowReader() : _dense.ColumnReader();
        if (back) return h=>
        {
            int slot=0;
            foreach (int j in _pairs!.ByHome[h]) _buffer[j]=_packed![h][slot++];
            return _buffer;
        };
        return j=>
        {
            foreach (int h in _pairs!.ByJob[j]) _buffer[h]=_packed![h][_pairs.ByHome[h].Slot(j)];
            return _buffer;
        };
    }
}
