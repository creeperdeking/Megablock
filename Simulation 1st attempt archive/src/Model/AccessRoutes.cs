using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>
/// One shared free-flow DAG per destination. Virtual origins at the end of the
/// node array choose entry points. They can never be used as shortcuts.
/// </summary>
internal sealed partial class AccessRoutes
{
    private const double TieSeconds = P.Solver.TieSeconds;
    private sealed record Policy(int[] Order, int[] Offset, int[] Edge, double[] Share);
    private readonly Policy[] _policies;
    private readonly PackedPolicies? _packed;
    internal long PackedBytes => _packed?.Bytes ?? 0;
    private Func<int,Policy> Policies() => _packed?.Reader() ?? (d=>_policies[d]);
    private readonly int _nodes;
    private readonly int[] _turnSlot;
    private readonly int[][] _turnGate;
    public BoulevardGraph Graph { get; }
    public Junction[] Junctions { get; }
    public int Links => Graph.Links.Length;
    public int Gates { get; }
    public int Left(int link) => Links + 2 * link;
    public int Through(int link) => Left(link) + 1;
    internal int Movement(int link,int exit) =>
        exit < 0 || _turnGate[link] == null ? -1 : _turnGate[link][_turnSlot[exit]];

    // Ties use the same destination-specific hash whether we sample while
    // counting suffixes or read a completed policy for a newly active site.
    private static double Draw(int i,int destination)
    {
        uint x=unchecked((uint)(i*0x9E3779B9u + destination*0x85EBCA6Bu));
        x^=x>>16;
        x=unchecked(x*0x7FEB352Du);
        x^=x>>15;
        return x/4294967296d;
    }

    private readonly WorkTree?[]? _direct;
    internal WorkTree? Direct(int d) => _direct?[d];

    // The full policy remains available to shopping. Work needs just one
    // consistent outgoing link per node and one entry per virtual origin.
    private sealed class DirectBuilder(AccessRoutes routes,WorkTree.Storage? storage)
    {
        internal readonly int[] Start=new int[routes._nodes];
        internal readonly int[] Entry=new int[routes._policies.Length];
        private readonly int[] _links=new int[routes._nodes];
        private readonly int[] _next=new int[routes.Links];
        private readonly bool[] _used=new bool[routes.Links];

        internal WorkTree Finish(ReadOnlySpan<int> order)
        {
            // Trace only sampled branches that an origin can actually use.
            // Keep the original sweep order, including equal-distance nodes.
            foreach (int first in Entry)
            {
                int l=first;
                while (l>=0 && !_used[l])
                {
                    _used[l]=true;
                    int exit=Start[routes.Graph.Links[l].To];
                    _next[l]=exit;
                    l=exit;
                }
            }
            int count=0;
            foreach (int i in order)
            {
                int l=Start[i];
                if (l<0 || !_used[l]) continue;
                _used[l]=false;
                _links[count++]=l;
            }
            return new WorkTree(routes,Entry,_next,_links.AsSpan(0,count),storage);
        }
    }

    internal Func<int,WorkTree> WorkTrees(WorkTree.Storage? storage)
    {
        var read=Policies();
        var builder=new DirectBuilder(this,storage);
        return MakeTree;

        WorkTree MakeTree(int destination)
        {
            var (order,offset,edges,shares) = read(destination);
            int Pick(int i)
            {
                if (offset[i] == offset[i+1]) return -1;
                if (offset[i]+1==offset[i+1]) return edges[offset[i]];
                double r=Draw(i,destination);
                for (int p=offset[i]; p<offset[i+1]; p++)
                    if ((r-=shares[p]) <= 0) return edges[p];
                return edges[offset[i+1]-1];
            }
            foreach (int i in order) builder.Start[i]=Pick(i);
            for (int h=0;h<builder.Entry.Length;h++)
            {
                int i=Pick(_nodes+h);
                builder.Entry[h]=i<0 ? -1 : builder.Start[i];
            }
            return builder.Finish(order);
        }
    }

    static partial void Progress(int destinations,long packed);

    public AccessRoutes(BoulevardGraph graph, CancellationToken token, TravelTable? outward = null, TravelTable? homeward = null,
        TrafficParcel[]? workSites=null)
    {
        Graph = graph;
        using var stage=SimulationProfile.Stage("junctions");
        Junctions = IntersectionModel.Build(graph);
        _nodes = graph.Nodes.Length;
        Gates = 3 * Links;
        _turnSlot = new int[Links];
        _turnGate = new int[Links][];
        foreach (var row in graph.Outgoing)
            for (int i = 0; i < row.Length; i++) _turnSlot[row[i]] = i;
        foreach (var junction in Junctions)
        foreach (var approach in junction.Approaches)
        {
            int link = approach.IncomingLink;
            var outgoing = graph.Outgoing[junction.Node];
            var gates = _turnGate[link] = new int[outgoing.Length];
            for (int t = 0; t < outgoing.Length; t++)
            {
                var edge = graph.Links[outgoing[t]];
                var a = graph.Nodes[edge.From];
                var b = graph.Nodes[edge.To];
                // A virtual ramp has no map heading. Use the existing through/right
                // phase on the boulevard rather than inferring a turn from (0,0).
                var kind = edge.Kind == RoadKind.Ramp ? TurnKind.Right :
                    IntersectionModel.Classify(approach.Heading, Math.Atan2(b.YCells - a.YCells, b.XCells - a.XCells));
                gates[t] = kind is TurnKind.Left or TurnKind.UTurn ? Left(link) : Through(link);
            }
        }
        stage.Next("route policies");
        _policies = new Policy[graph.Gates.Length];
        if (TravelTable.Large(_policies.Length)) _packed=new PackedPolicies(graph);
        // On large developing turns avoid a second traversal and decode
        // of every packed policy. Inactive sites can be built later if a
        // cached graph is reused after population or employment changes.
        if (_packed!=null && workSites!=null) _direct=new WorkTree?[_policies.Length];
        try
        {
            var workspace=new CompileWorkspace(graph,_nodes,graph.Gates.Length);
            var direct=_direct==null ? null : new DirectBuilder(this,new WorkTree.Storage());
            for (int d = 0; d < _policies.Length; d++)
            {
                token.ThrowIfCancellationRequested();
                workspace.Direct=direct!=null && (workSites![d].Population>0 || workSites[d].Jobs>0) ? direct : null;
                if (d%512==0) Progress(d,PackedBytes);
                Compile(d,outward,homeward,workspace);
                if (d+1==_policies.Length) Progress(d+1,PackedBytes);
            }
        }
        catch
        {
            _packed?.Dispose();
            throw;
        }
    }

    private sealed class CompileWorkspace(BoulevardGraph graph,int nodes,int gates)
    {
        internal readonly double[] Keys=new double[nodes],Ways=new double[nodes+gates],Best=new double[gates];
        internal readonly int[] Order=new int[nodes];
        internal readonly DestinationSearch Search=new(graph);
        internal readonly double[] Times=new double[gates];
        internal DirectBuilder? Direct;
        internal readonly int[] Options=new int[Math.Max(graph.Outgoing.Select(r=>r.Length).DefaultIfEmpty().Max(),
            graph.Gates.Select(g=>g.AccessNodes.Length).DefaultIfEmpty().Max())];
    }

    private void Compile(int destination, TravelTable? outward, TravelTable? homeward,CompileWorkspace workspace)
    {
        var g = Graph;
        using var timing=SimulationProfile.Stage("route search");
        var distance=workspace.Search.To(g.Gates[destination]);
        timing.Next("route sort");
        var direct=workspace.Direct;
        var options=workspace.Options;
        var order=workspace.Order;
        for (int i=0;i<_nodes;i++) order[i]=i;
        distance.CopyTo(workspace.Keys,0);
        Array.Sort(workspace.Keys,order);
        timing.Next("route choices");
        int reachable = order.Length;
        while (reachable > 0 && !double.IsFinite(distance[order[reachable-1]])) reachable--;
        var ways=workspace.Ways;
        Array.Clear(ways);
        var offset=_packed==null ? new int[ways.Length+1] : null;
        foreach (int i in g.Gates[destination].AccessNodes) ways[i] = 1;

        bool Follows(int i, int l)
        {
            var edge = g.Links[l];
            return edge.CapacityPerHour > 0 && distance[edge.To] < distance[i] &&
                Math.Abs(distance[i] - (edge.TimeSeconds + distance[edge.To])) <= TieSeconds;
        }

        int Pick(int row,int count,bool access)
        {
            if (count==0) return -1;
            if (count==1) return options[0];
            double r=Draw(row,destination);
            for (int k=0;k<count;k++)
            {
                int option=options[k];
                int next=access ? option : g.Links[option].To;
                if ((r-=ways[next]/ways[row])<=0) return option;
            }
            return options[count-1];
        }

        // Counts of equal shortest suffixes also give the probabilities for
        // access ties. Fail explicitly on an unsupported degenerate network.
        foreach (int i in order.AsSpan(0,reachable))
        {
            int unique=workspace.Search.Unique[i];
            if (unique>=0)
            {
                ways[i]+=ways[g.Links[unique].To];
                if (_packed!=null) _packed.Choose(i,_turnSlot[unique]);
                else offset![i+1]++;
                if (direct!=null) direct.Start[i]=unique;
            }
            else
            {
                int count=0;
                var outgoing=g.Outgoing[i];
                for (int k=0;k<outgoing.Length;k++)
                {
                    int l=outgoing[k];
                    if (!Follows(i,l)) continue;
                    ways[i]+=ways[g.Links[l].To];
                    if (_packed!=null) _packed.Choose(i,k);
                    else offset![i+1]++;
                    if (direct!=null) options[count++]=l;
                }
                if (direct!=null) direct.Start[i]=Pick(i,count,false);
            }
            if (!double.IsFinite(ways[i]) || ways[i] <= 0)
                throw new InvalidOperationException("Unsupported shortest path count or zero-time road.");
        }
        timing.Next("access and travel times");
        var best=workspace.Best;
        for (int h = 0; h < best.Length; h++)
        {
            if (direct!=null) direct.Entry[h]=-1;
            best[h] = double.PositiveInfinity;
            if (h == destination) continue;
            foreach (int i in g.Gates[h].AccessNodes) best[h] = Math.Min(best[h], distance[i]);
            if (!double.IsFinite(best[h])) continue;
            int count=0;
            var choices=g.Gates[h].AccessNodes;
            for (int k=0;k<choices.Length;k++)
            {
                int i=choices[k];
                if (distance[i] > best[h]+TieSeconds) continue;
                if (_packed!=null) _packed.Choose(_nodes+h,k);
                else offset![_nodes+h+1]++;
                ways[_nodes+h]+=ways[i];
                if (direct!=null) options[count++]=i;
            }
            if (direct!=null && count>0) direct.Entry[h]=direct.Start[Pick(_nodes+h,count,true)];
        }
        if (outward!=null && homeward!=null)
        {
            // Access minima are already available from the virtual origins.
            var times=workspace.Times;
            for (int h=0;h<best.Length;h++)
                times[h]=h==destination ? g.Gates[h].IntrablockSeconds : best[h]+g.Gates[h].ConnectorSeconds;
            homeward.SetRow(destination,times);
            if (!outward.IsTransposeOf(homeward))
                for (int h=0;h<best.Length;h++) outward[h][destination]=times[h];
        }
        if (_packed!=null)
        {
            timing.Next("pack routes");
            _packed.Save(destination,order,reachable);
            timing.Next("direct trees");
            if (direct!=null) _direct![destination]=direct.Finish(order.AsSpan(0,reachable));
            return;
        }
        timing.Next("store route shares");
        order=order.AsSpan(0,reachable).ToArray();
        for (int i = 1; i < offset!.Length; i++) offset[i] += offset[i-1];
        var edge = new int[offset[^1]];
        var share = new double[edge.Length];
        foreach (int i in order)
        {
            int p = offset[i];
            foreach (int l in g.Outgoing[i])
            {
                if (!Follows(i, l)) continue;
                edge[p] = l;
                share[p++] = ways[g.Links[l].To] / ways[i];
            }
        }
        for (int h = 0; h < best.Length; h++)
        {
            if (!double.IsFinite(best[h])) continue;
            int p = offset[_nodes+h];
            foreach (int i in g.Gates[h].AccessNodes)
            {
                if (distance[i] > best[h] + TieSeconds) continue;
                edge[p] = i;
                share[p++] = ways[i] / ways[_nodes+h];
            }
        }
        _policies[destination]=new Policy(order,offset,edge,share);
    }

    private readonly record struct Injection(int Origin, double Vehicles, bool Shopping);
    internal readonly record struct Arc(int From, int To, EdgeVolume Demand);
    internal sealed record Demand(EdgeVolume[] Desired, Arc[] Arcs, int[] Offset, double UnmetShopping);

    // Flow is accumulated from all origins before each shared continuation.
    // Record exact turns from this policy, never a product of citywide marginals.
    public Demand Aggregate(WorkAccess free, TrafficSettings s, CancellationToken token, Employment? matches = null,
        RetailPlan? retail = null, WorkNetwork? network = null)
    {
        matches ??= free.Limited;
        int count = _policies.Length;
        var shopping = retail?.RoadTrips ?? retail?.ByOrigin;
        double unmet = retail?.Unserved ?? 0;
        if (shopping == null)
        {
            var visits = free.Parcels.Select(p => p.Population * Math.Clamp(s.ShoppingVisitsPercent, 0, 100) / 100).ToArray();
            var fixedPlan = TrafficDemand.AllocateShopping(visits, free.Parcels, free.Outward, free.Homeward, s);
            shopping = fixedPlan.ByOrigin;
            unmet = fixedPlan.Unmet.Sum();
        }
        var outward = Enumerable.Range(0,count).Select(_ => new List<Injection>()).ToArray();
        double work = TrafficDemand.Vehicles(1, s.WorkplaceAttendancePercent, s.WorkCarModePercent, s.WorkOccupantsPerVehicle);
        double shop = TrafficDemand.Vehicles(1, 100, s.ShoppingCarModePercent, s.ShoppingOccupantsPerVehicle);
        for (int h = 0; h < count; h++)
        {
            foreach (var (j,w) in matches.Workplaces[h])
                if (network == null && j != h && work > 0) outward[j].Add(new(h, w * work, false));
            foreach (var (j,v) in shopping[h])
                if (j != h && shop > 0) outward[j].Add(new(h, v * shop, true));
        }
        var desired = new EdgeVolume[Gates];
        var load = new EdgeVolume[_nodes];
        var turns = Graph.Links.Select(l => new EdgeVolume[Graph.Outgoing[l.To].Length]).ToArray();
        var read=Policies();
        for (int d = 0; d < count; d++)
        {
            token.ThrowIfCancellationRequested();
            var policy = read(d);
            var offset = policy.Offset;
            var edge = policy.Edge;
            var share = policy.Share;
            void Seed(int origin, EdgeVolume value)
            {
                if (origin == d) return;
                int row = _nodes + origin;
                for (int p = offset[row]; p < offset[row+1]; p++) Add(ref load[edge[p]], value, share[p]);
            }
            foreach (var trip in outward[d])
                Seed(trip.Origin, trip.Shopping ? new() { ShopOut = trip.Vehicles } : new() { WorkOut = trip.Vehicles });
            if (network == null)
                foreach (var (j,w) in matches.Workplaces[d]) Seed(j, new() { WorkBack = work * w });
            foreach (var (j,v) in shopping[d]) Seed(j, new() { ShopBack = shop * v });
            for (int k = policy.Order.Length-1; k >= 0; k--)
            {
                int i = policy.Order[k];
                var value = load[i];
                if (value.Daily == 0) continue;
                load[i] = default;
                for (int p = offset[i]; p < offset[i+1]; p++)
                {
                    int l = edge[p], next = Graph.Links[l].To;
                    Add(ref desired[l], value, share[p]);
                    Add(ref load[next], value, share[p]);
                    for (int q = offset[next]; q < offset[next+1]; q++)
                        Add(ref turns[l][_turnSlot[edge[q]]], value, share[p] * share[q]);
                }
            }
        }
        if (network != null)
            network.Load(matches,desired,(l,exit,v) => Add(ref turns[l][_turnSlot[exit]],v,1),token);
        var arcs = new List<Arc>();
        for (int l = 0; l < Links; l++)
        {
            var exits = Graph.Outgoing[Graph.Links[l].To];
            for (int t = 0; t < exits.Length; t++)
            {
                var flow = turns[l][t];
                if (flow.Daily <= 0) continue;
                int via = _turnGate[l]?[t] ?? l;
                if (via != l) Add(ref desired[via], flow, 1);
                arcs.Add(new(via, exits[t], flow));
            }
            if (desired[Left(l)].Daily > 0) arcs.Add(new(l, Left(l), desired[Left(l)]));
            if (desired[Through(l)].Daily > 0) arcs.Add(new(l, Through(l), desired[Through(l)]));
        }
        var index = new int[Gates + 1];
        foreach (var arc in arcs) index[arc.From + 1]++;
        for (int i = 0; i < Gates; i++) index[i+1] += index[i];
        return new Demand(desired, arcs.OrderBy(a => a.From).ToArray(), index, unmet);
    }

    private static void Add(ref EdgeVolume a, EdgeVolume b, double fraction)
    {
        a.WorkOut += b.WorkOut * fraction;
        a.WorkBack += b.WorkBack * fraction;
        a.ShopOut += b.ShopOut * fraction;
        a.ShopBack += b.ShopBack * fraction;
    }

    // Both price and grant sweeps depend on every tied successor and its
    // actual signal phase. Nodes are visited downstream first, so Changed
    // always refers to this destination's current sweep.
    private bool Affected(int i,int[] offset,int[] edges,bool[] gates,bool[] changed)
    {
        for (int p=offset[i];p<offset[i+1];p++)
        {
            int l=edges[p], next=Graph.Links[l].To;
            if (gates[l] || changed[next]) return true;
            if (_turnGate[l] is { } phases)
                for (int q=offset[next];q<offset[next+1];q++)
                    if (gates[phases[_turnSlot[edges[q]]]]) return true;
        }
        return false;
    }

    // A shop visit uses both directions. The estimator splits demand over
    // equal shortest paths, so the common OD grant must fit every used suffix.
    internal void ShoppingGrants(double[] grants,(int Destination,double Visits)[][] trips,
        double[][] ratios,CancellationToken token,RouteChanges.Track<double,int>? changes=null)
    {
        changes?.Begin(this,grants);
        var incoming=new List<(int Home,int Slot)>?[_policies.Length];
        for (int h=0;h<trips.Length;h++)
        for (int k=0;k<trips[h].Length;k++)
        {
            int j=trips[h][k].Destination;
            if (j!=h) (incoming[j]??=new()).Add((h,k));
            ratios[h][k]=1;
        }
        var room=new double[_nodes];
        var read=Policies();
        for (int d=0;d<_policies.Length;d++)
        {
            token.ThrowIfCancellationRequested();
            if (incoming[d]==null && trips[d].Length==0) continue;
            var (order,offset,edges,_) = read(d);
            bool valid=false;
            var previous=changes?.Read(d,_nodes,out valid,order.Length);
            int reused=0;
            foreach (int i in order)
            {
                if (valid && (!changes!.Any || !Affected(i,offset,edges,changes.Gate,changes.Changed)))
                {
                    room[i]=previous![i];
                    changes.Changed[i]=false;
                    reused++;
                    continue;
                }
                double share=1;
                for (int p=offset[i];p<offset[i+1];p++)
                {
                    int l=edges[p], next=Graph.Links[l].To;
                    share=Math.Min(share,Math.Min(grants[l],room[next]));
                    if (_turnGate[l] is { } gates)
                        for (int q=offset[next];q<offset[next+1];q++)
                            share=Math.Min(share,grants[gates[_turnSlot[edges[q]]]]);
                }
                room[i]=share;
                if (previous!=null)
                {
                    changes!.Changed[i]=previous[i]!=share;
                    previous[i]=share;
                }
            }
            if (previous!=null) changes!.Store(d,reused);
            double Grant(int origin)
            {
                int row=_nodes+origin;
                double available=1;
                for (int p=offset[row];p<offset[row+1];p++)
                    available=Math.Min(available,room[edges[p]]);
                return available;
            }
            if (incoming[d] is {} arrivals)
                foreach (var (h,k) in arrivals) ratios[h][k]=Math.Min(ratios[h][k],Grant(h));
            for (int k=0;k<trips[d].Length;k++)
                ratios[d][k]=Math.Min(ratios[d][k],Grant(trips[d][k].Destination));
        }
        changes?.Report();
    }

    // Preserve the free-flow lower bounds for departure screening and route reuse.
    internal static (TravelTable Out,TravelTable Back) InitialCosts(WorkAccess free,bool shopping,CancellationToken token)
    {
        int n=free.Parcels.Length;
        var a=TravelTable.Create(n);
        var b=TravelTable.Create(n);
        var outward=free.Outward.RowReader();
        var homeward=free.Homeward.RowReader();
        var am=new double[n];
        var pm=new double[n];
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            outward(h).CopyTo(am,0);
            homeward(h).CopyTo(pm,0);
            if (free.Parcels[h].Parking!=null)
                for (int j=0;j<n;j++)
                {
                    var price=BlockParking.Costs(free.Parcels[h].Parking,free.Parcels[j].Parking,shopping);
                    am[j]+=price.Out;
                    pm[j]+=price.Back;
                }
            a.SetRow(h,am);
            b.SetRow(h,pm);
        }
        return (a,b);
    }

    // Opposite sweep to the flow assignment. Average over all legal shortest
    // paths including empty OD pairs. Retain the incoming link for turn costs.
    public (TravelTable Out, TravelTable Back) Costs(WorkAccess free, GateDelay[] delays, CancellationToken token,
        CongestionPrices? prices = null,bool shopping=false,RouteChanges.Track<GateDelay,int>? changes=null)
    {
        if (changes!=null && prices!=null) throw new InvalidOperationException("Price penalties require a full sweep.");
        changes?.Begin(this,delays);
        int n = _policies.Length;
        var (outTime,backTime)=InitialCosts(free,shopping,token);
        var sums = new GateDelay[_nodes];
        var charges = prices == null ? null : new GateDelay[_nodes];
        if (prices!=null)
            for (int h=0;h<n;h++) Array.Clear(prices.ByHome[h]);
        var read=Policies();
        for (int d = 0; d < n; d++)
        {
            token.ThrowIfCancellationRequested();
            var (order, offset, edge, share) = read(d);
            bool valid=false;
            var previous=changes?.Read(d,_nodes,out valid,order.Length);
            int reused=0;
            foreach (int i in order)
            {
                if (valid && (!changes!.Any || !Affected(i,offset,edge,changes.Gate,changes.Changed)))
                {
                    sums[i]=previous![i];
                    changes.Changed[i]=false;
                    reused++;
                    continue;
                }
                GateDelay delay = default;
                GateDelay charge = default;
                for (int p = offset[i]; p < offset[i+1]; p++)
                {
                    int l = edge[p], next = Graph.Links[l].To;
                    var part = delays[l] + sums[next];
                    var fee = prices == null ? default : prices.Gates[l] + charges![next];
                    if (_turnGate[l] is { } gates)
                        for (int q = offset[next]; q < offset[next+1]; q++)
                        {
                            int gate = gates[_turnSlot[edge[q]]];
                            part += delays[gate] * share[q];
                            if (prices != null) fee += prices.Gates[gate] * share[q];
                        }
                    delay += part * share[p];
                    if (prices != null) charge += fee * share[p];
                }
                sums[i] = delay;
                if (charges != null) charges[i] = charge;
                if (previous!=null)
                {
                    changes!.Changed[i]=previous[i]!=delay;
                    previous[i]=delay;
                }
            }
            if (previous!=null) changes!.Store(d,reused);
            for (int h = 0; h < n; h++)
            {
                GateDelay delay = default;
                for (int p = offset[_nodes+h]; p < offset[_nodes+h+1]; p++) delay += sums[edge[p]] * share[p];
                outTime[h][d] += delay.Out;
                backTime[d][h] += delay.Back;
                // A destination can be a workplace, a home or both.
                // Use the very same access ties, including unchosen jobs.
                if (prices != null)
                {
                    GateDelay fee = default;
                    for (int p = offset[_nodes+h]; p < offset[_nodes+h+1]; p++)
                        fee += charges![edge[p]] * share[p];
                    if (free.Workforce[h]>0 && free.Jobs[d]>0) prices.ByHome[h][d] += fee.Out;
                    if (free.Workforce[d]>0 && free.Jobs[h]>0) prices.ByHome[d][h] += fee.Back;
                }
            }
        }
        changes?.Report();
        return (outTime, backTime);
    }
}

public readonly record struct GateDelay(double Out, double Back)
{
    public static GateDelay operator +(GateDelay a, GateDelay b) => new(a.Out+b.Out, a.Back+b.Back);
    public static GateDelay operator *(GateDelay a, double s) => new(a.Out*s, a.Back*s);
}
