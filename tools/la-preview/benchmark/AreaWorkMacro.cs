namespace Megablock;

// GP-185. Only compiled in the single-threaded benchmark and its tests.
internal static class MacroGrid
{
    [ThreadStatic] internal static int Blocks;
    [ThreadStatic] internal static int Rounds;
    [ThreadStatic] internal static int SplitAbove;
    internal static bool Enabled => Rounds>0;
    internal static void Configure(int blocks,int rounds,int splitAbove=0) =>
        (Blocks,Rounds,SplitAbove)=(blocks,rounds,splitAbove);
}

public sealed partial record EmploymentFeedback
{
    static partial void StudyRounds(ref int limit)
    {
        if (MacroGrid.Enabled) limit=MacroGrid.Rounds;
    }
}

internal sealed partial class AdaptiveGrid
{
    static partial void StudyWidth(ref int blocks) => blocks=MacroGrid.Blocks;

    // Keep the quarter streets and the original departure checks. Pool all real
    // entrances for external trips. Two trees price a typical internal radius.
    partial void StudyGate(int size,int[] members,double[] distance,PriorityQueue<int,double> queue,ref ParcelGate? gate)
    {
        double Activity(int i) => _sites[i].Population+_sites[i].Jobs;
        double total=members.Sum(Activity);
        // GP-186. Split busy roots once, before paying for either route tree.
        // Existing connectivity and housing tests can still force smaller cells.
        if (MacroGrid.SplitAbove>0 && size==8*Side && total>MacroGrid.SplitAbove) return;
        double Weight(int i) => total>0 ? Activity(i)/total : 1d/members.Length;
        double x=members.Sum(i=>Weight(i)*_sites[i].X), y=members.Sum(i=>Weight(i)*_sites[i].Y);
        int centre=members.MinBy(i=>Math.Pow(_sites[i].X-x,2)+Math.Pow(_sites[i].Y-y,2));
        int root=_first[centre];
        var nodes=new HashSet<int>();
        double radius=0;
        for (int direction=0;direction<2;direction++)
        {
            var search=_detail.Route(root,direction==1,distance,queue);
            foreach (int i in members)
            {
                int end=i+1<_first.Length ? _first[i+1] : _detail.Gates.Length;
                double share=Weight(i)/(end-_first[i]);
                for (int j=_first[i];j<end;j++)
                {
                    if (direction==0) nodes.UnionWith(_detail.Gates[j].AccessNodes);
                    if (j==root) continue;
                    double time=_detail.TimeTo(search,j);
                    if (!double.IsFinite(time)) return;
                    radius+=share*.5*Math.Max(0,time-_detail.Gates[root].ConnectorSeconds-_detail.Gates[j].ConnectorSeconds);
                }
            }
        }
        const double access=ParkingPlan.CirculationSeconds;
        gate=new(nodes.Order().ToArray(),access+radius,access+radius*1.33);
    }
}
