namespace Megablock;

// A partition of the transport graph only. The economic grid, parcel
// gates and every physical road and turn survive the choice of boundaries.
internal sealed class TransferAreas
{
    private const int Levels=4;
    internal const int BaseSide=2*SimConstants.BlockCells;
    private readonly BoulevardGraph _graph;
    private readonly bool[] _explicit;
    private readonly Area[] _selected;
    internal int SideAt(int node) => BaseSide<<_selected[node].Level;
    internal bool Explicit(int road) => _explicit[road];

    internal bool[] Boundaries(BoulevardGraph graph) => ReferenceEquals(graph,_graph) ? _explicit :
        throw new ArgumentException("Rebuild transport areas for the new graph.");

    private sealed class Area(int level)
    {
        internal readonly int Level=level;
        internal Area? Parent;
        internal bool Merge;
        internal Estimate Own,Children;
        internal Estimate Best => Level==0 || Merge ? Own : Children;
    }

    private readonly record struct Estimate(long Exits,long Cells,long Work)
    {
        public static Estimate operator +(Estimate a,Estimate b) =>
            new(a.Exits+b.Exits,a.Cells+b.Cells,a.Work+b.Work);
    }

    // Components separated by strategic roads or barriers have separate
    // column counts. Weak connectivity gives an upper bound if some local
    // streets are one-way. Only the directed compiler creates actual cells.
    private struct Component
    {
        internal int Entries,Exits,Access,GateUses,Local;

        internal readonly Estimate Cost(int searches,int heap)
        {
            long cells=(long)Exits*(Entries+Access);
            long links=Local+Entries;
            // Each global search scans cells and uses a priority queue for
            // the exits. Local searches compile each exit once per peak and
            // visit the destination's access nodes when a query terminates.
            long local=(2L*Exits+2L*GateUses)*links*Depth(links);
            return new(Exits,cells,searches*(cells+(long)heap*Exits)+local);
        }
    }

    private static int Depth(long count) => 1+System.Numerics.BitOperations.Log2((ulong)count);

    internal TransferAreas(BoulevardGraph graph,int searches,CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("transport area selection");
        token.ThrowIfCancellationRequested();
        if (searches<0) throw new ArgumentOutOfRangeException(nameof(searches));
        _graph=graph;
        _explicit=DirectionalTransfers.ProtectedRoads(graph,token);
        int n=graph.Nodes.Length;
        var gates=new int[n];
        foreach (var gate in graph.Gates)
            foreach (int node in gate.AccessNodes) gates[node]++;
        var tiles=graph.Nodes.Select(p=>((int)Math.Floor(p.XCells/BaseSide),(int)Math.Floor(p.YCells/BaseSide))).ToArray();
        _selected=new Area[n];
        var current=new Area[n];
        var roots=new int[n];
        var parts=new Component[n];
        int Root(int node)
        {
            while (roots[node]>=0)
            {
                if (roots[roots[node]]>=0) roots[node]=roots[roots[node]];
                node=roots[node];
            }
            return node;
        }

        // Join components incrementally. A local road at one level remains
        // local at every coarser level. Price all four levels independently
        // of the order in which the bottom-up decisions are visited.
        Array.Fill(roots,-1);
        int heap=Depth(graph.Links.Length);
        for (int level=0;level<Levels;level++)
        {
            token.ThrowIfCancellationRequested();
            var areas=new Dictionary<(int,int),Area>();
            for (int i=0;i<n;i++)
            {
                var (x,y)=tiles[i];
                var key=(x>>level,y>>level);
                if (!areas.TryGetValue(key,out var area)) areas.Add(key,area=new(level));
                if (level==0) _selected[i]=area;
                else if (current[i].Parent==null)
                {
                    current[i].Parent=area;
                    area.Children+=current[i].Best;
                }
                current[i]=area;
            }
            bool Local(int l,TrafficLink r) => !_explicit[l] && current[r.From]==current[r.To];
            for (int l=0;l<graph.Links.Length;l++)
            {
                var r=graph.Links[l];
                if (!(r.CapacityPerHour>0) || !Local(l,r)) continue;
                int a=Root(r.From),b=Root(r.To);
                if (a==b) continue;
                if (roots[a]>roots[b]) (a,b)=(b,a);
                roots[a]+=roots[b];
                roots[b]=a;
            }
            Array.Clear(parts);
            for (int l=0;l<graph.Links.Length;l++)
            {
                var r=graph.Links[l];
                if (!(r.CapacityPerHour>0)) continue;
                if (Local(l,r)) parts[Root(r.From)].Local++;
                else
                {
                    parts[Root(r.From)].Exits++;
                    parts[Root(r.To)].Entries++;
                }
            }
            for (int i=0;i<n;i++)
            {
                if (gates[i]==0) continue;
                ref var part=ref parts[Root(i)];
                part.Access++;
                part.GateUses+=gates[i];
            }
            for (int i=0;i<n;i++)
                if (roots[i]<0) current[i].Own+=parts[i].Cost(searches,heap);
            foreach (var area in areas.Values)
            {
                if (level==0)
                {
                    SimulationProfile.Count("base transport areas");
                    SimulationProfile.Count("base transport cell estimate",area.Own.Cells);
                    continue;
                }
                var candidate=area.Own;
                var children=area.Children;
                if (candidate.Exits>=children.Exits) continue;
                if (candidate.Cells>children.Cells) SimulationProfile.Count("transport merges rejected by cell count");
                else if (candidate.Work>=children.Work) SimulationProfile.Count("transport merges rejected by work");
                else area.Merge=true;
            }
        }
        var chosen=new HashSet<Area>();
        for (int i=0;i<n;i++)
        {
            for (var parent=_selected[i].Parent;parent!=null;parent=parent.Parent)
                if (parent.Merge) _selected[i]=parent;
            chosen.Add(_selected[i]);
        }
        foreach (var area in chosen)
        {
            SimulationProfile.Count($"transport areas {BaseSide<<area.Level} cells");
            SimulationProfile.Count("selected transport cell estimate",area.Own.Cells);
        }
        for (int l=0;l<graph.Links.Length;l++)
        {
            var r=graph.Links[l];
            _explicit[l]|=_selected[r.From]!=_selected[r.To];
        }
    }
}
