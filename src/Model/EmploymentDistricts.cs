namespace Megablock;

// Frozen free-flow districts for one live turn. Recheck individual access at every auction.
internal sealed partial class EmploymentDistricts
{
    internal const double Spread=SimulationParameters.Labour.BidSpreadSeconds;
    internal bool WeightsOnly { get; init; }
    static partial void StudyPolicy(ref int target,ref bool weightsOnly);

    internal static EmploymentDistricts? Build(TrafficParcel[] sites,TravelTable free,double[] available,
        TrafficSettings settings,CancellationToken token)
    {
        int target=SimulationParameters.Labour.DistrictTarget;
        bool weightsOnly=false;
        StudyPolicy(ref target,ref weightsOnly);
        if (sites.Length<=target) return null;
        double tau=settings.TauWorkSeconds>0 ? settings.TauWorkSeconds : SimulationParameters.Traffic.TauWorkSeconds;
        return new(sites,free,available,tau,target,token) { WeightsOnly=weightsOnly };
    }

    internal readonly double Tau;
    private sealed record Group(int[] Members,int Level=0,Group[]? Children=null);
    private readonly Group[] _homes,_jobs;
    internal int Count { get; }
    internal readonly int[] WorkplaceIds;

    internal EmploymentDistricts(TrafficParcel[] sites,TravelTable free,double[] available,
        double tau,int target,CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("employment districts");
        if (target<1) throw new ArgumentOutOfRangeException(nameof(target));
        Tau=tau;
        int n=sites.Length;
        var parts=Enumerable.Range(0,n).ToDictionary(i=>i,i=>new Group([i]));
        if (n>target) Merge(parts,sites,free,target,token);
        Count=parts.Count;
        SimulationProfile.Count("employment districts",Count);

        // Trim inactive leaves independently on each axis. They can neither
        // supply a worker nor receive an offer on this frozen stock snapshot.
        static Group? Trim(Group g,Func<int,bool> active)
        {
            if (g.Children==null) return active(g.Members[0]) ? g : null;
            var children=g.Children.Select(c=>Trim(c,active)).OfType<Group>().ToArray();
            return children.Length switch {
                0=>null,1=>children[0],_=>new Group(children.SelectMany(c=>c.Members).ToArray(),g.Level,children)
            };
        }
        _homes=parts.Values.Select(g=>Trim(g,i=>available[i]>0)).OfType<Group>().ToArray();
        _jobs=parts.Values.Select(g=>Trim(g,i=>sites[i].Jobs>0 && sites[i].Parking?.JobShare!=0))
            .OfType<Group>().ToArray();
        WorkplaceIds=Enumerable.Repeat(-1,n).ToArray();
        for (int i=0;i<_jobs.Length;i++)
            foreach (int j in _jobs[i].Members) WorkplaceIds[j]=i;
    }

    // Same deterministic complete linkage and cut sequence as GP-168.
    private static void Merge(Dictionary<int,Group> parts,TrafficParcel[] sites,TravelTable free,
        int target,CancellationToken token)
    {
        int n=sites.Length,next=n;
        var links=Enumerable.Range(0,2*n).Select(_=>new Dictionary<int,double>()).ToArray();
        var queue=new PriorityQueue<(int,int),(double,int,int,int)>();
        void Link(int a,int b,double seconds)
        {
            links[a][b]=links[b][a]=seconds;
            queue.Enqueue((a,b),(seconds,parts[a].Members.Length+parts[b].Members.Length,a,b));
        }
        var x=sites.Select(s=>s.X+.5*s.Width).ToArray();
        var y=sites.Select(s=>s.Y+.5*s.Height).ToArray();
        const double radius=4*SimConstants.BlockCells;
        for (int i=0;i<n;i++)
        {
            token.ThrowIfCancellationRequested();
            for (int j=0;j<i;j++)
            {
                double dx=x[i]-x[j],dy=y[i]-y[j];
                if (dx*dx+dy*dy>radius*radius) continue;
                double a=free[i][j],b=free[j][i];
                if (a>=0 && b>=0 && Math.Max(a,b)<=AdaptiveGrid.LocalSeconds) Link(j,i,Math.Max(a,b));
            }
        }
        int level=0;
        foreach (int cut in new[]{5000,4000,3500,3000,2500,2000,1750,target}.Where(c=>c>=target).Distinct())
        {
            level++;
            // Within one cut, flatten intermediate merges into a single layer.
            while (parts.Count>cut && queue.TryDequeue(out var pair,out _))
            {
                token.ThrowIfCancellationRequested();
                var (a,b)=pair;
                if (!parts.TryGetValue(a,out var left) || !parts.TryGetValue(b,out var right)) continue;
                parts.Remove(a);
                parts.Remove(b);
                var children=new List<Group>();
                foreach (var g in new[]{left,right})
                    if (g.Level==level) children.AddRange(g.Children!);
                    else children.Add(g);
                parts.Add(next,new Group([..left.Members,..right.Members],level,children.ToArray()));
                foreach (var (k,d) in links[a])
                    if (links[b].TryGetValue(k,out double other)) Link(k,next,Math.Max(d,other));
                foreach (int k in links[a].Keys) if (k!=b) links[k].Remove(a);
                foreach (int k in links[b].Keys) if (k!=a) links[k].Remove(b);
                links[a].Clear();
                links[b].Clear();
                next++;
            }
        }
    }
}
