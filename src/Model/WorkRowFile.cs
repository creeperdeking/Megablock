using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Megablock;

// Temporary, process-local rows used by a single turn. Keep order, zero
// entries and binary64 amounts, including distinct slots at the same site.
internal sealed class WorkRowFile(int rows) : IDisposable
{
    private readonly SafeFileHandle _file=File.OpenHandle(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
        FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,FileOptions.DeleteOnClose);
    private readonly (long Offset,int Count)[] _positions=new (long,int)[rows];
    private (int Destination,double Workers)[] _buffer=[];
    private long _end;

    internal void Reset()
    {
        Array.Clear(_positions);
        _end=0;
    }

    internal void Append(int index,ReadOnlySpan<(int Destination,double Workers)> row)
    {
        var bytes=MemoryMarshal.AsBytes(row);
        _positions[index]=(_end,row.Length);
        RandomAccess.Write(_file,bytes,_end);
        _end+=bytes.Length;
    }

    // Borrowed until the next read.
    internal ReadOnlySpan<(int Destination,double Workers)> Read(int index)
    {
        var (offset,count)=_positions[index];
        if (_buffer.Length<count) _buffer=new (int,double)[Math.Max(count,2*_buffer.Length)];
        var row=_buffer.AsSpan(0,count);
        var tail=MemoryMarshal.AsBytes(row);
        while (!tail.IsEmpty)
        {
            int n=RandomAccess.Read(_file,tail,offset);
            if (n==0) throw new EndOfStreamException("Incomplete employment history.");
            tail=tail[n..];
            offset+=n;
        }
        return row;
    }

    public void Dispose() => _file.Dispose();
}
