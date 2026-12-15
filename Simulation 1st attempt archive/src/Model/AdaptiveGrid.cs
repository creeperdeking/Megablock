namespace Megablock;

/// <summary>Indices refer to the unchanged placement list. A quarter has one parent.</summary>
public sealed record SimulationArea(int X,int Y,int Side,int[] Members,int Quarter,ParcelGate Gate);

internal sealed partial class AdaptiveGrid : IMemberAccess
{
    static partial void StudyWidth(ref int blocks);
    partial void StudyGate(int size,int[] members,double[] distance,PriorityQueue<int,double> queue,ref ParcelGate? gate);
    internal const int Side=SimConstants.BlockCells, Half=Side/2, Threshold=10200, LocalLimit=3200;
    internal const double LocalSeconds=600;
    internal readonly SimulationArea[] Areas;
    internal readonly BoulevardGraph Graph;
    private readonly BoulevardGraph _detail;
    private readonly TrafficParcel[] _sites;
    private readonly int[] _first;

    internal AdaptiveGrid(TrafficParcel[] sites,TrafficSettings settings,HighwayPlan? highways,
        PerimeterRoad[] roads,CancellationToken token,BlockStock[]? stocks=null)
    {
        _sites=sites;
        _first=new int[sites.Length];
        var detail=new List<TrafficParcel>();
        var streets=new List<PerimeterRoad>(roads);
        var separate=new List<int>();
        var tiles=new Dictionary<(int,int),int>();
        double Activity(int i) => sites[i].Population+sites[i].Jobs;
        for (int i=0;i<sites.Length;i++)
        {
            var p=sites[i] with {Parking=null};
            if (p.Width!=Side || p.Height!=Side || p.X%Side!=0 || p.Y%Side!=0)
            {
                _first[i]=detail.Count;
                separate.Add(i);
                detail.Add(p);
                continue;
            }
            if (!tiles.TryAdd((p.X,p.Y),i)) throw new InvalidOperationException("Duplicate block.");
            _first[i]=detail.Count;
            if (Activity(i)<=Threshold) { detail.Add(p); continue; }
            streets.Add(new(true,p.X+Half,p.Y,p.Y+Side,1));
            streets.Add(new(false,p.Y+Half,p.X,p.X+Side,1));
            for (int q=0;q<4;q++)
                detail.Add(p with {X=p.X+q%2*Half,Y=p.Y+q/2*Half,Width=Half,Height=Half,
                    Population=p.Population/4, Jobs=p.Jobs/4, CommercialFloorM2=p.CommercialFloorM2/4});
        }
        // The membership test uses the same unparked access costs as the atlas.
        // Build every street first, including internal borders and saved ramps.
        _detail=BoulevardGraph.FromParcels(detail,settings,highways,streets);
        var distance=new double[_detail.Nodes.Length];
        var queue=new PriorityQueue<int,double>();
        var areas=new List<SimulationArea>();
        const double access=ParkingPlan.CirculationSeconds;
        int blocks=0;
        StudyWidth(ref blocks);
        ParcelGate? Merge(int size,int[] members)
        {
            int n=members.Length;
            if (n<2 || blocks==0 && (members.Any(i=>Math.Max(sites[i].Population,sites[i].Jobs)>LocalLimit)
                || members.Sum(Activity)>=Threshold)) return null;
            // One stock has one housing completion ratio. Avoid changing
            // the built inventory by size when adjacent ratios disagree.
            // Keep a second vacancy observation tied to its actual building.
            // A pooled inventory also cannot mix measured and unknown dwelling counts.
            if (stocks!=null && members.Any(i=>stocks[i].Division!=default || stocks[i].PendingRemovalCapacity>0)) return null;
            if (stocks!=null && members.Where(i=>stocks[i].ZonedResidents>0)
                .Select(i=>stocks[i].ZonedHomes.HasValue).Distinct().Skip(1).Any()) return null;
            if (stocks!=null && members.Select(i=>stocks[i]).Where(s=>s.ZonedResidents>0)
                .Select(s=>s.BuiltResidents/s.ZonedResidents).Distinct().Skip(1).Any()) return null;
            if (blocks>0)
            {
                ParcelGate? pooled=null;
                StudyGate(size,members,distance,queue,ref pooled);
                return pooled;
            }
            double total=members.Sum(Activity);
            double Weight(int i) => total>0 ? Activity(members[i])/total : 1d/n;
            double inside=0;
            var detour=new double[n];
            for (int a=0;a<n;a++)
            {
                var origin=_first[members[a]];
                var row=_detail.Route(origin,false,distance,queue,LocalSeconds);
                for (int b=0;b<n;b++)
                {
                    if (a==b) { inside+=Weight(a)*Weight(a)*access; continue; }
                    var target=_first[members[b]];
                    double t=_detail.TimeTo(row,target);
                    if (!double.IsFinite(t) || t>LocalSeconds) return null;
                    double road=Math.Max(0,t-_detail.Gates[origin].ConnectorSeconds-_detail.Gates[target].ConnectorSeconds);
                    inside+=Weight(a)*Weight(b)*(road+2*access);
                    detour[a]+=Weight(b)*road/2;
                    detour[b]+=Weight(a)*road/2;
                }
            }
            // One real member's gates (minimum weighted round trip), never
            // an access point on empty land or a shortcut through the area.
            int best=Array.IndexOf(detour,detour.Min());
            return new(_detail.Gates[_first[members[best]]].AccessNodes,access+detour[best],inside);
        }
        void Visit(int x,int y,int size)
        {
            token.ThrowIfCancellationRequested();
            var cells=new List<int>();
            for (int dy=0;dy<size;dy+=Side)
            for (int dx=0;dx<size;dx+=Side)
                if (tiles.TryGetValue((x+dx,y+dy),out int id)) cells.Add(id);
            if (cells.Count==0) return;
            int[] members=cells.ToArray();
            if (size>Side)
            {
                if (Merge(size,members) is { } gate) areas.Add(new(x,y,size,members,-1,gate));
                else for (int q=0;q<4;q++) Visit(x+q%2*(size/2),y+q/2*(size/2),size/2);
                return;
            }
            int i=members[0], k=_first[i];
            if (Activity(i)<=Threshold)
                areas.Add(new(x,y,Side,members,-1,new(_detail.Gates[k].AccessNodes,access,access)));
            else for (int q=0;q<4;q++)
                areas.Add(new(x+q%2*Half,y+q/2*Half,Half,members,q,
                    new(_detail.Gates[k+q].AccessNodes,access/2,access/2)));
        }
        int span=(blocks>0 ? blocks : 4)*Side;
        int Root(int x) => (int)Math.Floor((double)x/span)*span;
        foreach (var root in tiles.Keys.Select(k=>(X:Root(k.Item1),Y:Root(k.Item2))).Distinct()
                     .OrderBy(k=>k.Y).ThenBy(k=>k.X)) Visit(root.X,root.Y,span);
        // Rectangular and off-grid placements remain independent on the same road graph.
        foreach (int i in separate)
        {
            var p=sites[i];
            areas.Add(new(p.X,p.Y,p.Width,[i],-1,_detail.Gates[_first[i]]));
        }
        Areas=areas.ToArray();
        Graph=_detail.WithGates(Areas.Select(a=>a.Gate).ToArray());
        // Retain original gates for checking any proposed forced departures.
        for (int i=0;i<detail.Count;i++)
        {
            double cost=detail[i].Width==Half ? access/2 : access;
            _detail.Gates[i]=new(_detail.Gates[i].AccessNodes,cost,cost);
        }
    }

    // Only called for a potential exclusion. If even one member can
    // reach a compatible job, retain that tier throughout the area.
    public (int Possible,int Path) CheckExit(int h,int lowest,CancellationToken token)
    {
        int possible=Levels.Count,path=Levels.Count;
        var area=Areas[h];
        foreach (int i in area.Members)
        {
            token.ThrowIfCancellationRequested();
            int origin=_first[i]+Math.Max(0,area.Quarter);
            var outward=_detail.Route(origin,false);
            var back=_detail.Route(origin,true);
            for (int j=0;j<_sites.Length;j++)
            {
                if (_sites[j].Jobs<=0) continue;
                int level=_sites[j].Qualifications!.Required.Lowest();
                for (int k=_first[j]; k<(j+1<_sites.Length ? _first[j+1] : _detail.Gates.Length); k++)
                {
                    var state=new Commute(_detail.TimeTo(outward,k),_detail.TimeTo(back,k)).Eligibility;
                    if (state==WorkEligibility.Unreachable) continue;
                    path=Math.Min(path,level);
                    if (state!=WorkEligibility.OverBudget) possible=Math.Min(possible,level);
                    if (possible==lowest) return (possible,path);
                }
            }
        }
        return (possible,path);
    }
}
