using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Megablock;

internal sealed partial class AccessRoutes
{
    // One bit per possible edge (including each virtual access), in the
    // graph's original order. Counts and probabilities follow deterministically
    // from this DAG. Keep the original sweep order, even for equal distances.
    private sealed class PackedPolicies : IDisposable
    {
        private readonly BoulevardGraph _graph;
        private readonly SafeFileHandle _file;
        private readonly int[][] _choices;
        private readonly int _maskBytes;
        private readonly int[] _firstBit;
        private readonly byte[] _buffer;
        private readonly int _indexBytes;
        private readonly long[] _positions;
        private long _end;
        internal long Bytes => _end;

        internal PackedPolicies(BoulevardGraph graph)
        {
            _graph=graph;
            _choices=graph.Outgoing.Concat(graph.Gates.Select(g=>g.AccessNodes)).ToArray();
            _maskBytes=checked((_choices.Sum(c=>c.Length)+7)/8);
            _indexBytes=graph.Nodes.Length<=65536 ? 2 : 4;
            _firstBit=new int[_choices.Length+1];
            for (int i=0;i<_choices.Length;i++) _firstBit[i+1]=_firstBit[i]+_choices[i].Length;
            _buffer=new byte[checked(_maskBytes+_indexBytes*graph.Nodes.Length)];
            _positions=new long[graph.Gates.Length+1];
            _file=File.OpenHandle(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,FileOptions.DeleteOnClose);
        }

        public void Dispose() => _file.Dispose();

        // Written only during construction. Encode choices while compiling
        // instead of building and immediately discarding full probability rows.
        internal void Choose(int row,int slot)
        {
            int bit=_firstBit[row]+slot;
            _buffer[bit>>3]|=(byte)(1<<(bit&7));
        }

        internal void Save(int d,int[] sorted,int count)
        {
            var bytes=_buffer.AsSpan(0,_maskBytes+_indexBytes*count);
            var order=bytes[_maskBytes..];
            if (_indexBytes==2)
            {
                var indices=MemoryMarshal.Cast<byte,ushort>(order);
                for (int i=0;i<indices.Length;i++) indices[i]=checked((ushort)sorted[i]);
            }
            else sorted.AsSpan(0,count).CopyTo(MemoryMarshal.Cast<byte,int>(order));
            RandomAccess.Write(_file,bytes,_end);
            _end+=bytes.Length;
            _positions[d+1]=_end;
            bytes[.._maskBytes].Clear();
        }

        // Each traversal owns its scratch. No decoded policy survives a
        // move to the next destination, and concurrent readers are separate.
        internal Func<int,Policy> Reader()
        {
            var buffer=new byte[_buffer.Length];
            var offsets=new int[_choices.Length+1];
            var ways=new double[_graph.Nodes.Length];
            var edges=new int[_firstBit[^1]];
            var shares=new double[edges.Length];
            int[] order=[];
            return Read;

            Policy Read(int d)
            {
                long start=_positions[d];
                var bytes=buffer.AsSpan(0,checked((int)(_positions[d+1]-start)));
                for (int pos=0;pos<bytes.Length;)
                {
                    int count=RandomAccess.Read(_file,bytes[pos..],start+pos);
                    if (count==0) throw new EndOfStreamException("Incomplete route policy.");
                    pos+=count;
                }
                var raw=bytes[_maskBytes..];
                if (order.Length!=raw.Length/_indexBytes) order=new int[raw.Length/_indexBytes];
                if (_indexBytes==2)
                {
                    var indices=MemoryMarshal.Cast<byte,ushort>(raw);
                    for (int i=0;i<indices.Length;i++) order[i]=indices[i];
                }
                else MemoryMarshal.Cast<byte,int>(raw).CopyTo(order);

                int bit=0;
                int p=0;
                for (int i=0;i<_choices.Length;i++)
                {
                    foreach (int candidate in _choices[i])
                    {
                        if ((bytes[bit>>3]&(1<<(bit&7)))!=0) edges[p++]=candidate;
                        bit++;
                    }
                    offsets[i+1]=p;
                }
                Array.Clear(ways);
                foreach (int i in _graph.Gates[d].AccessNodes) ways[i]=1;
                foreach (int i in order)
                {
                    for (int k=offsets[i];k<offsets[i+1];k++)
                        ways[i]+=ways[_graph.Links[edges[k]].To];
                    for (int k=offsets[i];k<offsets[i+1];k++)
                        shares[k]=ways[_graph.Links[edges[k]].To]/ways[i];
                }
                for (int i=ways.Length;i<_choices.Length;i++)
                {
                    double total=0;
                    for (int k=offsets[i];k<offsets[i+1];k++) total+=ways[edges[k]];
                    for (int k=offsets[i];k<offsets[i+1];k++) shares[k]=ways[edges[k]]/total;
                }
                return new(order,offsets,edges,shares);
            }
        }
    }
}
