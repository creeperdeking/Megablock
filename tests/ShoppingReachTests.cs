using Xunit;

namespace Megablock.Tests;

public sealed class ShoppingReachTests
{
    private static ShoppingReach Fixture(TravelTable outward,TravelTable homeward,double[] visits,double[] slots)
    {
        var sites=Enumerable.Range(0,visits.Length).Select(i=>new TrafficParcel(i,0,1,1,100,20,1)).ToArray();
        return new(visits,slots,new double[slots.Length],480,outward,homeward,
            new TurnAccessibility(sites,outward,homeward,default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullNeighbourhood(bool mapped)
    {
        var a=TravelTable.Create(3,mapped);
        var b=a.Transpose();
        a[0][1]=200;
        b[0][1]=300;
        a[0][2]=2300;
        b[0][2]=3200;
        var market=Fixture(a,b,[10,0,0],[0,4,10]);
        var full=market.Replay(double.PositiveInfinity,default);
        Assert.False(market.Access.WorkRoute(0,2));
        Assert.True(market.Access.ShoppingCandidate(0,2));
        Assert.Equal(10,full.Allocation.Served[0],7);
        Assert.Equal(4,full.Allocation.Customers[1],7);
        Assert.Equal(6,full.Allocation.Customers[2],7);
        var local=market.Replay(1800,default);
        Assert.Equal(1,local.Homes);
        Assert.Equal(2,local.Roots);
        Assert.Equal(0,local.WithoutAccess);
        Assert.Equal(6,local.LocalShortfall);
        Assert.Equal(4,local.Allocation.Served[0],7);
        Assert.Equal(6,local.Allocation.Unmatched[0],7);
        Assert.Equal(0,local.Allocation.Residual[0]);
        Assert.Equal(10,local.Allocation.Vacant[2]);
        var expanded=market with { Slots=[0,10,10] };
        Assert.Equal(10,expanded.Replay(1800,default).Allocation.Served[0],7);
        Assert.Equal(full.Allocation.Customers,market.Replay(double.PositiveInfinity,default).Allocation.Customers);
    }

    [Fact]
    public void DirectionalAccess()
    {
        const int n=67;
        var a=TravelTable.Create(n);
        var b=a.Transpose();
        var visits=new double[n];
        visits[0]=10;
        var slots=new double[n];
        slots[62]=slots[63]=slots[64]=slots[65]=slots[66]=10;
        a[0][62]=double.NaN;
        b[0][63]=double.PositiveInfinity;
        b[0][64]=-1;
        a[0][65]=a[0][66]=1200;
        b[0][65]=600;
        b[0][66]=600.0001;
        var market=Fixture(a,b,visits,slots);
        var narrow=market.Replay(1799,default);
        Assert.Equal(0,narrow.Homes);
        Assert.Equal(10,narrow.WithoutAccess);
        Assert.Equal(10,narrow.Allocation.Unmatched[0]);
        Assert.True(market.Access.ShoppingCandidate(0,65));
        Assert.False(market.Access.ShoppingCandidate(0,63));
        var exact=market.Replay(1800,default);
        Assert.Equal(1,exact.Pairs);
        Assert.Equal(1,exact.Disconnected);
        Assert.Equal(2,exact.Unknown);
        Assert.Equal(10,exact.Allocation.Customers[65],7);
        Assert.Equal(0,exact.Allocation.Customers[66]);
        Assert.Equal(2,market.Replay(double.PositiveInfinity,default).Pairs);
        Assert.Throws<OperationCanceledException>(()=>market.Replay(1800,new(true)));
        Assert.Throws<ArgumentOutOfRangeException>(()=>market.Replay(double.NaN,default));
    }

    [Fact]
    public void TwoHomesCompeteForTheSameNearbyStore()
    {
        var a=TravelTable.Create(4);
        var b=a.Transpose();
        a[0][2]=a[1][2]=300;
        a[0][3]=a[1][3]=2200;
        var market=Fixture(a,b,[10,10,0,0],[0,0,10,10]);
        var local=market.Replay(1800,default);
        Assert.Equal(0,local.LocalShortfall);
        Assert.Equal(10,local.Allocation.Unmatched.Sum(),7);
        Assert.Equal(5,local.Allocation.Served[0],7);
        Assert.Equal(5,local.Allocation.Served[1],7);
        Assert.Equal(20,market.Replay(double.PositiveInfinity,default).Allocation.Served.Sum(),7);
    }
}
