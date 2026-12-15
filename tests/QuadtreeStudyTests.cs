using Xunit;

namespace Megablock.Tests;

public sealed class QuadtreeStudyTests
{
    [Fact]
    public void InternalDelays()
    {
        // Two crossings of the tile edge, two local links and a sole exit.
        var graph=BoulevardGraph.FromDirected([(10,10),(520,10),(520,20),(10,20),(10,30)],
            [(0,1,10,1,100),(1,2,10,1,100),(2,3,10,1,100),(3,0,10,1,100),(3,4,10,1,100)],
            [(0,0),(1,4)],2,0,1);
        var routes=new AccessRoutes(graph,default);
        var prices=new GateDelay[routes.Gates];
        prices[0]=new(30,0);
        prices[routes.Left(0)]=new(0,60);
        prices[routes.Through(0)]=new(40,0);
        prices[4]=new(120,0);
        var study=new QuadtreeStudy(graph,prices,default);
        var fine=study.Measure(_=>512,default).Single(row=>row.Seconds==60);
        Assert.Equal(new QuadtreeStudy.Counts(60,2,2,1,3,2,0,0,3,3),fine);
        var coarse=study.Measure(_=>1024,default).ToArray();
        Assert.Equal(new QuadtreeStudy.Counts(60,1,1,1,1,2,1,1,2,5),coarse.Single(r=>r.Seconds==60));
        Assert.Equal(new QuadtreeStudy.Counts(120,1,1,1,1,1,0,0,1,1),coarse.Single(r=>r.Seconds==120));
        Assert.All(coarse,r=>Assert.InRange(r.KeepRoads,r.Explicit,r.KeepTiles));
        Assert.Equal(2,coarse.Single(r=>r.Seconds==0).Flagged);
        var refined=study.Measure(null,default).ToArray();
        Assert.Equal(fine,refined.Single(r=>r.Seconds==60));
        Assert.Equal(coarse.Single(r=>r.Seconds==120),refined.Single(r=>r.Seconds==120));
        Assert.Equal(1,coarse.Single(r=>r.Seconds==30).InsideRoadDelay);
        prices[1]=new(0,60);
        var local=new QuadtreeStudy(graph,prices,default).Measure(null,default).Single(r=>r.Seconds==60);
        Assert.Equal(new QuadtreeStudy.Counts(60,2,2,1,3,3,1,1,4,4,1),local);
        prices[1]=new(double.NaN,0);
        Assert.Throws<InvalidDataException>(()=>new QuadtreeStudy(graph,prices,default));
    }
}
