namespace Megablock;

// One frozen direction of adaptive work routing. A column ends just
// BEFORE its exit road. A row starts ON its incoming road, so that the
// turn onto the exit belongs to this column and the exit to the next.
// Access nodes can start or terminate a trip but never join two roads.
internal sealed class DirectionalTransfers
{
    private sealed class Path(int road,Path? next)
    {
        internal readonly int Road=road;
        internal readonly Path? Next=next;
    }

    private readonly record struct Cell(int Id,double Seconds,Path? Path);
    private sealed record Column(Cell[] Entries,Cell[] Origins);
    private readonly AccessRoutes _routes;
    private readonly BoulevardGraph _graph;
    private readonly double[] _cost;
    private readonly bool[] _boundary,_access;
    private readonly bool _merged;
    private readonly Column?[] _columns;
    private readonly double[] _local,_distance,_best;
    private readonly Path?[] _continuation,_first;
    private readonly int[] _entry,_order,_next;
    private readonly PriorityQueue<int,double> _queue=new();
    private readonly PriorityQueue<Path,double> _inside=new();
    private readonly List<int> _touched=new();
    private readonly List<Cell> _entries=new(),_origins=new();
    private readonly bool[] _seenOrigin;

    internal DirectionalTransfers(AccessRoutes routes,double[] costs,CancellationToken token,
        int side=TransferAreas.BaseSide,TransferAreas? areas=null)
    {
        _merged=areas!=null;
        using var stage=SimulationProfile.Stage(_merged ? "merged transfer compilation" : "transfer compilation");
        token.ThrowIfCancellationRequested();
        if (side<=0 || costs.Length!=routes.Gates || costs.Any(x=>!(x>=0)))
            throw new ArgumentException("Expected a positive area size and nonnegative road and turn prices.");
        _routes=routes;
        _graph=routes.Graph;
        _cost=(double[])costs.Clone();
        int n=_graph.Nodes.Length,m=routes.Links;
        _access=new bool[n];
        foreach (var gate in _graph.Gates)
            foreach (int i in gate.AccessNodes) _access[i]=true;
        _columns=new Column[m];
        _local=new double[m];
        Array.Fill(_local,double.PositiveInfinity);
        _seenOrigin=new bool[n];
        _distance=new double[m];
        _best=new double[n];
        _continuation=new Path[m];
        _first=new Path[n];
        _next=new int[m];
        _order=new int[m];
        _entry=new int[_graph.Gates.Length];
        _boundary=areas?.Boundaries(_graph) ?? Boundaries(_graph,side,token);
        long columns=0,cells=0,origins=0;
        for (int l=0;l<m;l++)
        {
            if (!_boundary[l] || !Open(l)) continue;
            token.ThrowIfCancellationRequested();
            var column=_columns[l]=Compile(l,default,token);
            columns++;
            cells+=column.Entries.Length;
            origins+=column.Origins.Length;
        }
        SimulationProfile.Count(_merged ? "merged exit columns" : "transfer exit columns",columns);
        SimulationProfile.Count(_merged ? "merged crossing cells" : "transfer crossing cells",cells);
        SimulationProfile.Count(_merged ? "merged origin cells" : "transfer origin cells",origins);
    }

    private static bool[] Boundaries(BoulevardGraph graph,int side,CancellationToken token)
    {
        var result=ProtectedRoads(graph,token);
        var tiles=graph.Nodes.Select(p=>(Math.Floor(p.XCells/side),Math.Floor(p.YCells/side))).ToArray();
        for (int l=0;l<result.Length;l++)
        {
            var r=graph.Links[l];
            result[l]|=tiles[r.From]!=tiles[r.To];
        }
        return result;
    }

    // Keep strategic roads and physical bridges explicit. Find bridges
    // on the undirected road skeleton, treating opposite lanes as one
    // edge. Directed reachability always uses the original adjacency.
    internal static bool[] ProtectedRoads(BoulevardGraph graph,CancellationToken token)
    {
        int n=graph.Nodes.Length;
        var result=new bool[graph.Links.Length];
        var neighbours=new List<(int To,int Road)>[n];
        for (int i=0;i<n;i++) neighbours[i]=new();
        for (int l=0;l<result.Length;l++)
        {
            var r=graph.Links[l];
            result[l]=r.Kind!=RoadKind.Boulevard || r.Lanes>PerimeterRoad.DefaultLanes;
            if (!(r.CapacityPerHour>0)) continue;
            if (r.Opposite>=0 && r.Opposite<l && graph.Links[r.Opposite].CapacityPerHour>0) continue;
            neighbours[r.From].Add((r.To,l));
            neighbours[r.To].Add((r.From,l));
        }
        var seen=new int[n];
        var low=new int[n];
        var stack=new Stack<(int Node,int Parent,int Road,int Cursor)>();
        int clock=0;
        for (int start=0;start<n;start++)
        {
            if (seen[start]!=0) continue;
            seen[start]=low[start]=++clock;
            stack.Push((start,-1,-1,0));
            while (stack.TryPop(out var frame))
            {
                token.ThrowIfCancellationRequested();
                var (u,parent,edge,k)=frame;
                if (k==neighbours[u].Count)
                {
                    if (parent<0) continue;
                    low[parent]=Math.Min(low[parent],low[u]);
                    if (low[u]<=seen[parent]) continue;
                    result[edge]=true;
                    int reverse=graph.Links[edge].Opposite;
                    if (reverse>=0) result[reverse]=true;
                    continue;
                }
                stack.Push((u,parent,edge,k+1));
                var (v,road)=neighbours[u][k];
                if (road==edge) continue;
                if (seen[v]!=0) low[u]=Math.Min(low[u],seen[v]);
                else
                {
                    seen[v]=low[v]=++clock;
                    stack.Push((v,u,road,0));
                }
            }
        }
        return result;
    }

    private bool Open(int l) => _graph.Links[l].CapacityPerHour>0 && double.IsFinite(_cost[l]);

    // Reverse shortest paths stop on entering links. Store the winning
    // suffix once per link, including the final turn onto the next road.
    // A terminal column can have several access nodes in different areas.
    private Column Compile(int exit,ReadOnlySpan<int> terminals,CancellationToken token)
    {
        void Visit(int node,Path? tail,double seconds)
        {
            if (_access[node] && !_seenOrigin[node])
            {
                _seenOrigin[node]=true;
                _origins.Add(new(node,seconds,tail));
            }
            foreach (int l in _graph.Incoming[node])
            {
                if (!Open(l)) continue;
                int turn=_routes.Movement(l,tail?.Road ?? -1);
                double candidate=_cost[l]+seconds+(turn<0 ? 0 : _cost[turn]);
                if (candidate>=_local[l]) continue;
                if (double.IsPositiveInfinity(_local[l])) _touched.Add(l);
                _local[l]=candidate;
                _inside.Enqueue(new(l,tail),candidate);
            }
        }

        if (exit>=0) Visit(_graph.Links[exit].From,new(exit,null),0);
        else foreach (int node in terminals) Visit(node,null,0);
        int settled=0;
        while (_inside.TryDequeue(out var path,out double seconds))
        {
            int l=path.Road;
            if (seconds!=_local[l]) continue;
            if ((settled++&1023)==0) token.ThrowIfCancellationRequested();
            if (_boundary[l]) _entries.Add(new(l,seconds,path));
            else Visit(_graph.Links[l].From,path,seconds);
        }
        SimulationProfile.Count(exit>=0 ? (_merged ? "merged compile links" : "transfer compile links") :
            (_merged ? "merged terminal links" : "transfer terminal links"),settled);
        var result=new Column(_entries.ToArray(),_origins.ToArray());
        foreach (int l in _touched) _local[l]=double.PositiveInfinity;
        foreach (var cell in _origins) _seenOrigin[cell.Id]=false;
        _touched.Clear();
        _entries.Clear();
        _origins.Clear();
        return result;
    }

    // No new capacity or storage is attached to a cell. Expand the chosen
    // paths into the same shared-tail representation used by the market,
    // road grants, signal waits, shopping and spillback.
    internal WorkTree Search(int destination,CancellationToken token,WorkTree.Storage? storage=null)
    {
        token.ThrowIfCancellationRequested();
        Array.Fill(_distance,double.PositiveInfinity);
        Array.Fill(_best,double.PositiveInfinity);
        Array.Fill(_next,-2);
        void Extend(Column column,double suffix)
        {
            foreach (var cell in column.Origins)
            {
                double total=cell.Seconds+suffix;
                if (total>=_best[cell.Id]) continue;
                _best[cell.Id]=total;
                _first[cell.Id]=cell.Path;
            }
            foreach (var cell in column.Entries)
            {
                double total=cell.Seconds+suffix;
                if (total>=_distance[cell.Id]) continue;
                _distance[cell.Id]=total;
                _continuation[cell.Id]=cell.Path!.Next;
                _queue.Enqueue(cell.Id,total);
            }
        }
        var gates=_graph.Gates;
        Extend(Compile(-1,gates[destination].AccessNodes,token),0);
        int settled=0;
        while (_queue.TryDequeue(out int l,out double seconds))
        {
            if (seconds!=_distance[l]) continue;
            if ((settled++&1023)==0) token.ThrowIfCancellationRequested();
            Extend(_columns[l]!,seconds);
        }
        SimulationProfile.Count(_merged ? "merged settled crossings" : "transfer settled crossings",settled);
        int count=0;
        for (int h=0;h<gates.Length;h++)
        {
            if ((h&255)==0) token.ThrowIfCancellationRequested();
            double best=double.PositiveInfinity;
            Path? path=null;
            if (h!=destination)
                foreach (int node in gates[h].AccessNodes)
                    if (_best[node]<best) { best=_best[node]; path=_first[node]; }
            _entry[h]=path?.Road ?? -1;
            int start=count;
            while (path!=null)
            {
                int l=path.Road;
                if (_next[l]==-3) throw new InvalidOperationException("Cycle in expanded transfer path.");
                if (_next[l]!=-2) break;
                _next[l]=-3;
                path=_boundary[l] ? _continuation[l] : path.Next;
                _order[count++]=l;
            }
            // The WorkTree constructor expects every suffix before its users.
            Array.Reverse(_order,start,count-start);
            int suffix=path?.Road ?? -1;
            for (int i=start;i<count;i++)
            {
                _next[_order[i]]=suffix;
                suffix=_order[i];
            }
        }
        SimulationProfile.Count(_merged ? "merged expanded links" : "transfer expanded links",count);
        return new(_routes,_entry,_next,_order.AsSpan(0,count),storage);
    }
}
