using System.Collections;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;

namespace Megablock;

// Keep small maps on the managed heap. A large directed table lives in a private,
// delete-on-close mapping so the OS can reclaim clean pages under pressure.
[CollectionBuilder(typeof(TravelTable), nameof(FromRows))]
internal sealed partial class TravelTable : IEnumerable<double[]>
{
    static partial void TestStorage(ref bool mapped);
    internal static bool Large(int count)
    {
        bool mapped=count>=3072;
        TestStorage(ref mapped);
        return mapped;
    }
    private readonly double[][]? _rows;
    private readonly MemoryMappedViewAccessor? _view;
    private readonly bool _transpose;
    private readonly int _width;
    private readonly Row[] _index;
    public int Length => _index.Length;
    internal Row this[int h] => _index[h];

    internal sealed class Row(TravelTable owner,int h)
    {
        internal int Length => owner._rows != null && !owner._transpose ? owner._rows[h].Length : owner._width;
        internal double this[int j]
        {
            get => owner._transpose ? owner.Read(j,h) : owner.Read(h,j);
            set
            {
                if (owner._transpose) owner.Write(j,h,value);
                else owner.Write(h,j,value);
            }
        }
        internal double[] Copy()
        {
            var result=new double[Length];
            for (int j=0;j<result.Length;j++) result[j]=this[j];
            return result;
        }
    }

    private double Read(int h,int j) => _rows!=null ? _rows[h][j] : _view!.ReadDouble(Position(h,j));
    private void Write(int h,int j,double value)
    {
        if (_rows!=null) _rows[h][j]=value;
        else _view!.Write(Position(h,j),value);
    }
    private long Position(int h,int j)
    {
        if ((uint)h>=Length || (uint)j>=_width) throw new IndexOutOfRangeException();
        return ((long)h*_width+j)*sizeof(double);
    }

    private TravelTable(int n,double[][]? rows,MemoryMappedViewAccessor? view,bool transpose,int width)
    {
        _width=width;
        _rows=rows;
        _view=view;
        _transpose=transpose;
        _index=new Row[n];
        for (int i=0;i<n;i++) _index[i]=new(this,i);
    }

    internal static TravelTable Create(int n,bool mapped=false) => Rectangular(n,n,mapped || Large(n));

    internal static TravelTable Rectangular(int n,int width,bool mapped)
    {
        if (!mapped || n==0 || width==0)
            return Enumerable.Range(0,n).Select(_=>new double[width]).ToArray();
        return new(n,null,Map(checked(8L*n*width)),false,width);
    }

    // Keep the delete-on-close file live as long as any table or packed tree
    // uses its view. Closing the last handle while dirty pages are still in
    // use can put the backing file into the delete-pending state on Windows.
    private static readonly ConditionalWeakTable<MemoryMappedViewAccessor,FileStream> BackingFiles=new();

    internal static MemoryMappedViewAccessor Map(long bytes)
    {
        var file=new FileStream(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,4096,FileOptions.DeleteOnClose);
        try
        {
            using var mapping=MemoryMappedFile.CreateFromFile(file,null,bytes,
                MemoryMappedFileAccess.ReadWrite,HandleInheritability.None,true);
            var view=mapping.CreateViewAccessor();
            BackingFiles.Add(view,file);
            return view;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    // A snapshot reader for sequential sweeps over immutable costs. Read a
    // stripe of adjacent columns at once for the reverse view, then transpose
    // in cache. The returned row is borrowed until the next call.
    internal Func<int,double[]> RowReader()
    {
        if (!_transpose && _rows!=null) return h=>_rows[h];
        if (!_transpose)
        {
            var row=new double[_width];
            return h=>{
                _view!.ReadArray(Position(h,0),row,0,_width);
                return row;
            };
        }
        return ReadStripes(Length,_width);
    }

    // Read a rectangular home-by-workplace table in workplace order.
    internal Func<int,double[]> ColumnReader()
    {
        if (_transpose) throw new InvalidOperationException("Expected a stored table.");
        return ReadStripes(_width,Length);
    }

    private Func<int,double[]> ReadStripes(int rows,int columns)
    {
        if (columns==0) return _=>Array.Empty<double>();
        const int stripe=64;
        var block=Enumerable.Range(0,Math.Min(rows,stripe)).Select(_=>new double[columns]).ToArray();
        var buffer=new double[stripe];
        int start=-stripe;
        return h=>{
            if (h<start || h>=start+stripe)
            {
                start=h/stripe*stripe;
                int count=Math.Min(stripe,rows-start);
                for (int j=0;j<columns;j++)
                {
                    if (_rows!=null) Array.Copy(_rows[j],start,buffer,0,count);
                    else _view!.ReadArray(Position(j,start),buffer,0,count);
                    for (int k=0;k<count;k++) block[k][j]=buffer[k];
                }
            }
            return block[h-start];
        };
    }

    internal void SetRow(int h,double[] row)
    {
        if (row.Length!=_width) throw new ArgumentException("Expected a complete stored row.");
        if (_transpose)
        {
            for (int j=0;j<_width;j++) this[h][j]=row[j];
            return;
        }
        if (_rows!=null) Array.Copy(row,_rows[h],_width);
        else _view!.WriteArray(Position(h,0),row,0,_width);
    }

    internal TravelTable Transpose()
    {
        if (_width!=Length) throw new InvalidOperationException("Only square travel tables have a reverse view.");
        return new(Length,_rows,_view,!_transpose,Length);
    }
    internal bool IsTransposeOf(TravelTable other) =>
        _transpose!=other._transpose && _rows==other._rows && _view==other._view;
    internal TravelTable Copy(CancellationToken token)
    {
        var result=Create(Length);
        for (int h=0;h<Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (result._rows!=null && _rows!=null && !_transpose)
                Array.Copy(_rows[h],result._rows[h],Length);
            else for (int j=0;j<Length;j++) result[h][j]=this[h][j];
        }
        return result;
    }

    public static implicit operator TravelTable(double[][] rows) => new(rows.Length,rows,null,false,rows.Length==0?0:rows[0].Length);
    public static TravelTable FromRows(ReadOnlySpan<double[]> rows) => rows.ToArray();
    public IEnumerator<double[]> GetEnumerator()
    {
        foreach (var row in _index) yield return row.Copy();
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
