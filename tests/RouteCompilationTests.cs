using Xunit;

namespace Megablock.Tests;

public sealed class RouteCompilationTests
{
    [Fact]
    public void UniqueLinksAgreeWithFullScanOnImprovementsAndTies()
    {
        const double tie=SimulationParameters.Solver.TieSeconds;
        // The second candidate can fall just inside or outside the tie window.
        // Include stale queue entries, a late same-bin improvement and a closure.
        var graph=BoulevardGraph.FromDirected(
            [(0,0),(1,0),(1,1),(2,0),(3,0),(4,0),(5,0),(6,0)],
            [(1,0,1,1,1),(2,0,2,1,1),(3,1,2+tie*.9,1,1),(3,2,1,1,1),
             (4,1,2+tie*1.1,1,1),(4,2,1,1,1),(4,0,1,1,0),
             (5,0,70,1,1),(5,1,4,1,1),(5,2,1,1,1),(6,5,3,1,1),(6,0,87,1,1)],
            Enumerable.Range(0,8).Select(i=>(i,i)).ToArray(),8,0,5);
        var search=new DestinationSearch(graph);
        foreach (int d in new[]{0,7,5,3,1,2,0})
        {
            var distance=search.To(graph.Gates[d]);
            Assert.Equal(graph.Route(d,true).Distance,distance);
            for (int i=0;i<distance.Length;i++)
            {
                if (!double.IsFinite(distance[i]) || search.Unique[i]<0) continue;
                var choices=graph.Outgoing[i].Where(l=>{
                    var edge=graph.Links[l];
                    return edge.CapacityPerHour>0 && distance[edge.To]<distance[i] &&
                        Math.Abs(distance[i]-(edge.TimeSeconds+distance[edge.To]))<=tie;
                });
                Assert.Equal(search.Unique[i],Assert.Single(choices));
            }
            if (d==0)
            {
                Assert.Equal(-1,search.Unique[3]);
                Assert.Equal(5,search.Unique[4]);
            }
        }
    }

    [Fact]
    public void CompiledTreesMatchDecodedPoliciesIncludingNewlyActiveDestinations()
    {
        // Equal-cost paths with unequal numbers of downstream alternatives,
        // access ties, a closed shortcut, an island and a site without access.
        const int n=10;
        var graph=BoulevardGraph.FromDirected(
            [(0,0),(1,1),(1,-1),(2,1),(2,0),(2,-1),(3,0),(4,0),(0,3)],
            [(0,1,1,1,10),(0,2,1,1,10),(1,3,1,1,10),(1,4,1,1,10),
             (2,5,1,1,10),(3,6,1,1,10),(4,6,1,1,10),(5,6,1,1,10),
             (6,7,1,1,10),(7,0,4,1,10),(0,6,1,1,0),(0,7,4.00005,1,10)],
            Enumerable.Range(0,9).Select(i=>(i,i)).Append((1,2)).ToArray(),n,7,5);
        var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i,0,1,1,
            i==5 ? 0 : 20,0,0)).ToArray();
        var reference=new AccessRoutes(graph,default).WorkTrees(null);
        AccessRoutes routes;
        TravelTable.ForceMapped=true;
        try { routes=new AccessRoutes(graph,default,workSites:sites); }
        finally { TravelTable.ForceMapped=false; }
        Assert.Null(routes.Direct(5));
        sites[5]=sites[5] with { Jobs=100 };
        var cache=new WorkTree?[n];
        int[] all=Enumerable.Range(0,n).ToArray();
        _=new WorkDirection(routes,all,all,false,default,sites,cache,false);
        var first=cache.ToArray();
        _=new WorkDirection(routes,all,all,true,default,sites,cache,false);

        var costs=Enumerable.Range(0,routes.Gates).Select(i=>i*.123+1).ToArray();
        var spare=Enumerable.Repeat(1d,routes.Gates).ToArray();
        for (int d=0;d<n;d++)
        {
            var expected=reference(d);
            var actual=Assert.IsType<WorkTree>(cache[d]);
            if (d!=5) Assert.Same(routes.Direct(d),actual);
            Assert.Same(first[d],actual);
            var x=new double[routes.Links];
            var y=new double[routes.Links];
            expected.Fold(costs,x,false);
            actual.Fold(costs,y,false);
            Assert.Equal(x,y);
            for (int h=0;h<n;h++)
            {
                var a=new List<int>();
                var b=new List<int>();
                Assert.Equal(expected.Entry(h),actual.Entry(h));
                Assert.Equal(expected.Path(h,spare,a),actual.Path(h,spare,b));
                Assert.Equal(a,b);
                Assert.DoesNotContain(10,b);
                if (h>=8 || d>=8 || h==d) Assert.Empty(b);
            }
            var left=new double[routes.Gates];
            var right=new double[routes.Gates];
            expected.Push(x,left,null);
            actual.Push(y,right,null);
            Assert.Equal(left,right);
        }
    }
}
