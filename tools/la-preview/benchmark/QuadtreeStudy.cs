namespace Megablock;

// GP-181 counts road records under alternative partitions. A work delay
// flag is a sensitivity probe only. It cannot certify spare capacity.
internal sealed class QuadtreeStudy
{
    private readonly BoulevardGraph _graph;
    private readonly bool[] _protected;
    private readonly double[] _peak;
    private readonly double[] _road;
    internal readonly record struct Counts(int Seconds,int Tiles,int Interiors,int Protected,int Explicit,
        int Flagged,int Inside,int Affected,int KeepRoads,int KeepTiles,int InsideRoadDelay=0);

    internal QuadtreeStudy(BoulevardGraph graph,GateDelay[] prices,CancellationToken token)
    {
        int n=graph.Links.Length;
        if (prices.Length!=3*n) throw new InvalidDataException("Expected road and two turn prices per link.");
        _graph=graph;
        _protected=DirectionalTransfers.ProtectedRoads(graph,token);
        _peak=new double[n];
        _road=new double[n];
        double Peak(int gate)
        {
            var p=prices[gate];
            if (!double.IsFinite(p.Out) || !double.IsFinite(p.Back) || p.Out<0 || p.Back<0)
                throw new InvalidDataException("Invalid gate price.");
            return Math.Max(p.Out,p.Back);
        }
        // Same layout as AccessRoutes.Left and Through. Avoid building
        // destination policies just to inspect the saved price vector.
        for (int l=0;l<n;l++)
        {
            _road[l]=Peak(l);
            _peak[l]=Math.Max(_road[l],Math.Max(Peak(n+2*l),Peak(n+2*l+1)));
        }
    }

    private (int Side,double X,double Y) Tile(int i,int side)
    {
        var p=_graph.Nodes[i];
        return (side,Math.Floor(p.XCells/side),Math.Floor(p.YCells/side));
    }

    private static bool Flag(double price,int seconds) => price>0 && price>=seconds;

    // A flag only forces a split while it is internal to the candidate
    // parent. Once it crosses a boundary it is already represented.
    private Func<int,int> Refine(int seconds,CancellationToken token)
    {
        const int smallest=TransferAreas.BaseSide,largest=8*smallest;
        var split=new HashSet<(int,double,double)>();
        for (int l=0;l<_peak.Length;l++)
        {
            if (_protected[l] || !Flag(_peak[l],seconds)) continue;
            token.ThrowIfCancellationRequested();
            var link=_graph.Links[l];
            for (int side=largest;side>smallest;side/=2)
            {
                var tile=Tile(link.From,side);
                if (tile!=Tile(link.To,side)) break;
                split.Add(tile);
            }
        }
        return i=>
        {
            int side=largest;
            while (side>smallest && split.Contains(Tile(i,side))) side/=2;
            return side;
        };
    }

    internal IEnumerable<Counts> Measure(Func<int,int>? sideAt,CancellationToken token)
    {
        int retained=_protected.Count(x=>x);
        foreach (int seconds in new[]{0,30,60,120})
        {
            token.ThrowIfCancellationRequested();
            var side=sideAt??Refine(seconds,token);
            var tiles=_graph.Nodes.Select((_,i)=>Tile(i,side(i))).ToArray();
            int occupied=tiles.Distinct().Count();
            int boundary=0,flagged=0,inside=0,roadDelay=0;
            var local=new Dictionary<(int,double,double),(int Roads,bool Flagged)>();
            for (int l=0;l<_peak.Length;l++)
            {
                var link=_graph.Links[l];
                var tile=tiles[link.From];
                bool mark=Flag(_peak[l],seconds);
                if (mark) flagged++;
                if (_protected[l] || tile!=tiles[link.To])
                {
                    boundary++;
                    continue;
                }
                if (mark) inside++;
                if (Flag(_road[l],seconds)) roadDelay++;
                var state=local.GetValueOrDefault(tile);
                local[tile]=(state.Roads+1,state.Flagged || mark);
            }
            var affected=local.Values.Where(s=>s.Flagged).ToArray();
            yield return new(seconds,occupied,local.Count,retained,boundary,flagged,inside,
                affected.Length,boundary+inside,boundary+affected.Sum(s=>s.Roads),roadDelay);
        }
    }
}
