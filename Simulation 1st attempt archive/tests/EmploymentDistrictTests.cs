using Xunit;

namespace Megablock.Tests;

public sealed class EmploymentDistrictTests
{
    private static TrafficParcel[] Sites() => [
        new(0,0,256,256,10,0,0), new(256,0,256,256,10,0,0),
        new(2048,0,256,256,0,10,0), new(2304,0,256,256,0,10,0)
    ];

    [Fact]
    public void LocalLimits()
    {
        var free=TravelTable.Create(4,false);
        free[1][0]=600;
        free[3][2]=double.PositiveInfinity;
        int Groups()=>new EmploymentDistricts(Sites(),free,[1,1,0,0],1200,1,default).Count;
        Assert.Equal(3,Groups());
        free[1][0]=600.01;
        Assert.Equal(4,Groups());
        free[3][2]=0;
        free[1][0]=600;
        Assert.Equal(2,Groups());
        Assert.Throws<OperationCanceledException>(()=>new EmploymentDistricts(Sites(),free,
            [1,1,0,0],1200,1,new CancellationToken(true)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PriceChangesSplitGroups(bool mapped)
    {
        var sites=Sites();
        var free=TravelTable.Create(4,mapped);
        var bounds=new TurnAccessibility(sites,free,free,default)
            {Districts=new(sites,free,[10,10,0,0],1200,2,default) { WeightsOnly=true }};
        var am=TravelTable.Create(4,mapped);
        var pm=TravelTable.Create(4,mapped);
        am[0][2]=am[0][3]=am[1][2]=am[1][3]=1800;
        pm[0][2]=3300;
        pm[0][3]=3400;
        pm[1][2]=3500;
        pm[1][3]=3600;
        double[] Weights(int home,int expected,double tau=1200)
        {
            var c=new EmploymentCandidates(am,pm,bounds,default,true);
            c.BeginTier(0,[(2,false,10),(3,true,10)],[10,10,0,0],(_,_)=>true,default,premium:[0,200]);
            double[] jobs=[10,10],decay=new double[2];
            c.Open(jobs,0);
            long visited=0,reused=0;
            c.Weigh(home,jobs,tau,default,new int[2],decay,ref visited,ref reused,out int count);
            Assert.Equal(expected,count);
            return decay;
        }
        // 300 seconds inclusive across both dimensions, retaining individual premiums.
        var first=Weights(1,2);
        Assert.Equal(Math.Exp(-5250d/2400),first[0],13);
        Assert.Equal(Math.Exp(-5050d/2400),first[1],13);
        Assert.Equal(Math.Exp(-5300d/1800),Weights(1,2,900)[0],13);
        pm[0][2]=3299;
        Assert.Equal(Math.Exp(-5350d/2400),Weights(1,2)[0],13);
        pm[1][3]=3601;
        Assert.Equal(Math.Exp(-5300d/2400),Weights(1,1)[0],13);
        pm[1][3]=double.NaN;
        Assert.Equal(0,Weights(1,1)[1]);
        pm[1][3]=double.PositiveInfinity;
        Assert.Equal(0,Weights(1,1)[1]);
        // The other home still folds its two jobs independently.
        Assert.Equal(Math.Exp(-5149.5/2400),Weights(0,2)[0],13);
    }
}
