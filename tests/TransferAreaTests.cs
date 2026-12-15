using Xunit;

namespace Megablock.Tests;

public sealed class TransferAreaTests
{
    [Fact]
    public void MixedLevels()
    {
        // A sparse ring spans four base tiles. Across the map, two
        // connected neighbourhoods each have eight independent exits.
        // Joining those neighbourhoods would multiply their transfer cells.
        var nodes=new List<(double,double)>();
        var roads=new List<(int,int,double,double,double)>();
        void Street(int a,int b)
        {
            roads.Add((a,b,10,1,1000));
            roads.Add((b,a,15,1,1000));
        }
        for (int i=0;i<8;i++)
        {
            nodes.Add((10+512*(i<4 ? i : 7-i),i<4 ? 10 : 20));
            Street(i,(i+1)%8);
        }
        nodes.AddRange([(4100,10),(4630,10),(4630,20),(4100,20)]);
        for (int i=0;i<4;i++) Street(8+i,8+(i+1)%4);
        for (int i=0;i<16;i++)
        {
            Street(i<8 ? 8 : 9,nodes.Count);
            nodes.Add((i<8 ? 4101 : 4631,30+i));
        }
        var graph=BoulevardGraph.FromDirected(nodes.ToArray(),roads.ToArray(),[(0,0),(1,3),(2,8),(3,9)],4,0,1);
        var profile=new SimulationProfile();
        var areas=profile.Measure(()=>new TransferAreas(graph,1000,default));
        Assert.Equal(2048,areas.SideAt(0));
        Assert.Equal(2048,areas.SideAt(3));
        Assert.Equal(512,areas.SideAt(8));
        Assert.Equal(512,areas.SideAt(9));
        Assert.False(areas.Explicit(0));
        Assert.True(areas.Explicit(16));
        Assert.True(profile.Counts["transport merges rejected by cell count"]>0);
        Assert.True(profile.Counts["base transport cell estimate"]>profile.Counts["selected transport cell estimate"]);
        var routes=new AccessRoutes(graph,default);
        var cost=Prices(routes);
        var compiled=new SimulationProfile();
        var matrix=compiled.Measure(()=>new DirectionalTransfers(routes,cost,default,areas:areas));
        Assert.Equal(profile.Counts["selected transport cell estimate"],
            compiled.Counts["merged crossing cells"]+compiled.Counts["merged origin cells"]);
        var tree=matrix.Search(1,default);
        Assert.Equal(0,tree.Entry(0));
        Assert.Equal(-1,tree.Entry(2));
        Assert.Throws<OperationCanceledException>(()=>new TransferAreas(graph,1000,new(true)));
        var edited=new AccessRoutes(graph.WithGates(graph.Gates[..3]),default);
        Assert.Throws<ArgumentException>(()=>new DirectionalTransfers(edited,cost,default,areas:areas));
    }

    private static double[] Prices(AccessRoutes routes)
    {
        var prices=new double[routes.Gates];
        for (int l=0;l<routes.Links;l++) prices[l]=routes.Graph.Links[l].TimeSeconds;
        return prices;
    }

    [Fact]
    public void SharedAndProtected()
    {
        var graph=BoulevardGraph.FromDirected([(1,1),(3,1),(3,3),(1,3),(1,5)],
            [(0,1,10,1,100),(1,2,10,1,100),(2,3,10,1,100),(3,0,10,1,100),(3,4,10,1,100)],
            [(0,0),(1,1),(2,4)],3,1,1);
        graph.Links[0]=graph.Links[0] with { Kind=RoadKind.Highway };
        graph.Links[1]=graph.Links[1] with { Kind=RoadKind.Ramp };
        graph.Links[2]=graph.Links[2] with { Kind=RoadKind.Connector };
        graph.Links[3]=graph.Links[3] with { BoulevardLanes=3 };
        var areas=new TransferAreas(graph,6,default);
        // The last link is the only bridge to the destination.
        for (int l=0;l<5;l++) Assert.True(areas.Explicit(l));
        var routes=new AccessRoutes(graph,default);
        var matrix=new DirectionalTransfers(routes,Prices(routes),default,areas:areas);
        var tree=matrix.Search(2,default);
        var demand=new double[routes.Links];
        demand[tree.Entry(0)]=11;
        demand[tree.Entry(1)]=7;
        var total=new double[routes.Gates];
        tree.Push(demand,total,null);
        Assert.Equal(new double[]{11,18,18,0,18},total[..5]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectedPrices(bool mapped)
    {
        // Asymmetric round trips across several levels, real signal phases,
        // a closed one-way return, an isolated job and a second entrance.
        var nodes=Enumerable.Range(0,12).Select(i=>(10d+512*(i%6),10d+200*(i/6))).ToArray();
        var edges=new List<(int,int,double,double,double)>();
        void Join(int a,int b)
        {
            edges.Add((a,b,100+a,1,1000));
            edges.Add((b,a,140+b,1,a==0 ? 0 : 1000));
        }
        for (int i=0;i<5;i++) { Join(i,i+1); Join(i+6,i+7); }
        for (int i=0;i<6;i++) Join(i,i+6);
        var gates=Enumerable.Range(0,12).Select(i=>(i,i)).Append((12,0)).Append((12,6)).ToArray();
        var g=BoulevardGraph.FromDirected(nodes,edges.ToArray(),gates,14,10,2);
        var routes=new AccessRoutes(g,default);
        var areas=new TransferAreas(g,2000,default);
        Assert.True(areas.SideAt(0)>512);
        WorkTree.Storage? storage=mapped ? new() : null;
        foreach (int peak in new[]{0,1,2})
        {
            var cost=Prices(routes);
            for (int l=0;l<cost.Length;l++) cost[l]+=peak*(l%17)*.37;
            if (peak==2) cost[routes.Through(0)]=double.PositiveInfinity;
            var matrix=new DirectionalTransfers(routes,cost,default,areas:areas);
            for (int d=0;d<14;d++)
            {
                var full=WorkTree.Detour(routes,d,cost,default);
                var chosen=matrix.Search(d,default,storage);
                var a=new double[routes.Links];
                var b=new double[routes.Links];
                full.Fold(cost,a,false);
                chosen.Fold(cost,b,false);
                for (int h=0;h<14;h++)
                {
                    int l=full.Entry(h),r=chosen.Entry(h);
                    Assert.Equal(l<0,r<0);
                    if (l>=0) Assert.InRange(Math.Abs(a[l]-b[r]),0,1e-6);
                }
            }
        }
    }
}
