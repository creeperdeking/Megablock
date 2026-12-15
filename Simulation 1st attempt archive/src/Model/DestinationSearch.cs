namespace Megablock;

// Repeated reverse searches on the same road network. Only the work queue
// uses time bins. Labels, ties and the subsequent policy sort use exact doubles.
internal sealed class DestinationSearch
{
    private readonly record struct Arc(int From,int Link,double Seconds);
    private readonly int[] _offset;
    private readonly Arc[] _arcs;
    private readonly double[] _distance;
    private readonly int[] _pending;
    // A nonnegative link is proven unique at the final distance. For a
    // possible tie, the policy builder checks the original outgoing order.
    internal readonly int[] Unique;
    private const int BinCount=4096;
    private readonly List<int>?[] _bins=new List<int>?[BinCount];

    internal DestinationSearch(BoulevardGraph graph)
    {
        int n=graph.Nodes.Length;
        _distance=new double[n];
        _pending=new int[n];
        Unique=new int[n];
        _offset=new int[n+1];
        _arcs=new Arc[graph.Links.Length];
        int p=0;
        for (int i=0;i<n;i++)
        {
            foreach (int l in graph.Incoming[i])
            {
                ref readonly var link=ref graph.Links[l];
                if (!(link.CapacityPerHour>0)) continue;
                if (!(link.TimeSeconds>=0)) throw new InvalidOperationException("Invalid road time.");
                _arcs[p++]=new(link.From,l,link.TimeSeconds);
            }
            _offset[i+1]=p;
        }
    }

    // Nonnegative arcs never move work into a finished bin. Revisit nodes
    // improved after processing, including in the unbounded final bin.
    private static int Bin(double seconds) => !(seconds>0) ? 0 : seconds>=16*BinCount ? BinCount-1 : (int)(seconds/16);

    internal double[] To(ParcelGate gate)
    {
        var distance=_distance;
        Array.Fill(distance,double.PositiveInfinity);
        int first=Bin(gate.ConnectorSeconds),last=first;
        var seeds=_bins[last]??=new();
        foreach (int i in gate.AccessNodes)
        {
            if (_pending[i]!=0 || !double.IsFinite(gate.ConnectorSeconds)) continue;
            Unique[i]=-1;
            distance[i]=gate.ConnectorSeconds;
            seeds.Add(i);
            _pending[i]=first+1;
        }
        for (int b=first;b<=last;b++)
        {
            if (_bins[b] is not {} work) continue;
            for (int k=0;k<work.Count;k++)
            {
                int i=work[k];
                double time=distance[i];
                if (_pending[i]!=b+1) continue; // stale entry moved to an earlier bin
                _pending[i]=0;
                for (int p=_offset[i];p<_offset[i+1];p++)
                {
                    var arc=_arcs[p];
                    int j=arc.From;
                    double next=time+arc.Seconds;
                    double old=distance[j];
                    // Every open incoming arc is relaxed at its final suffix
                    // distance. A strict improvement beyond the tie window
                    // rules out all earlier candidates. Smaller improvements
                    // (even from the same link) conservatively request a scan.
                    const double tie=SimulationParameters.Solver.TieSeconds;
                    if (next>=old)
                    {
                        if (next-old<=tie) Unique[j]=-1;
                        continue;
                    }
                    Unique[j]=old-next>tie && time<next ? arc.Link : -1;
                    distance[j]=next;
                    int slot=Bin(next);
                    if (_pending[j]==slot+1) continue;
                    (_bins[slot]??=new()).Add(j);
                    _pending[j]=slot+1;
                    if (slot>last) last=slot;
                }
            }
            work.Clear();
        }
        return distance;
    }
}
