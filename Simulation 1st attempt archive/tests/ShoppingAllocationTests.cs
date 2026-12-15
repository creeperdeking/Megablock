using Xunit;

namespace Megablock.Tests;

public sealed class ShoppingAllocationTests
{
    // Independent scalar reference: the retail call to the shared allocator
    // before streaming. Require exact pair order, both margins and all losses.
    private static TrafficDemand.VisitAllocation Compare(double[] visits,double[] slots,
        TravelTable outward,TravelTable homeward,double[] benefit,double tau=480)
    {
        bool Reach(int h,int j) => outward[h][j]>=0 && homeward[h][j]>=0 &&
            double.IsFinite(outward[h][j]+homeward[h][j]);
        var expected=TrafficDemand.AllocateCapacity(visits,slots,Reach,
            (h,j)=>.5*(outward[h][j]+homeward[h][j])-benefit[j],tau,default,repair:false);
        var customers=new double[slots.Length];
        foreach (var row in expected.ByOrigin)
            foreach (var (j,v) in row) customers[j]+=v;

        TrafficDemand.VisitAllocation Run(bool totalsOnly)
        {
            var actual=TrafficDemand.AllocateVisits(visits,slots,outward,homeward,benefit,
                tau,totalsOnly,default);
            Assert.Equal(customers,actual.Customers);
            Assert.Equal(expected.Assigned,actual.Served);
            Assert.Equal(expected.Unmatched,actual.Unmatched);
            Assert.Equal(expected.Residual,actual.Residual);
            Assert.Equal(expected.Vacant,actual.Vacant);
            if (totalsOnly) Assert.Null(actual.Rows);
            else
            {
                Assert.NotNull(actual.Rows);
                for (int h=0;h<visits.Length;h++)
                    Assert.Equal(expected.ByOrigin[h],actual.Rows[h]);
            }
            return actual;
        }
        Run(true);
        return Run(false);
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void RepeatedOffersMatchBufferedAllocation(bool mapped,bool transpose)
    {
        const int n=131;
        var a=TravelTable.Create(n,mapped);
        var b=transpose ? a.Transpose() : TravelTable.Create(n,mapped);
        var visits=new double[n];
        var slots=new double[n];
        var benefit=new double[n];
        var random=new Random(731);
        for (int i=0;i<n;i++)
        {
            visits[i]=i%9==0 ? 0 : random.NextDouble()*200;
            slots[i]=i%4==0 ? 0 : random.NextDouble()*300;
            benefit[i]=i%7==0 ? 2400 : -i;
            for (int j=0;j<n;j++)
            {
                a[i][j]=(i+j)%11==0 ? double.PositiveInfinity : random.Next(8000);
                if (!transpose) b[i][j]=random.Next(1500);
            }
        }
        Compare(visits,slots,a,b,benefit);
        Compare(visits,slots,a,b,new double[n]);
    }

    [Fact]
    public void ANewReturnConnectionRecoversOnlyTheVisitsThatFit()
    {
        // Eight visits compete for three local slots. Connecting five more
        // slots must eliminate all five unmet visits, even past 90 minutes.
        TravelTable a=[[0,1800],[0,0]];
        TravelTable b=[[0,double.PositiveInfinity],[0,0]];
        var before=Compare([8,0],[3,5],a,b,[0,0]);
        Assert.Equal(5,before.Unmatched[0]);
        Assert.Equal(0,before.Customers[1]);
        b[0][1]=4200;
        var after=Compare([8,0],[3,5],a,b,[0,0]);
        Assert.Equal(0,after.Unmatched[0]);
        Assert.Equal(5,after.Customers[1],12);
        Assert.Equal(3,after.Customers[0],12);
        Assert.Equal(8,after.Served[0],12);
    }

    [Fact]
    public void TinyAndUnderflowingVisitsStayDistinctFromInaccessibleDemand()
    {
        const double inf=double.PositiveInfinity;
        TravelTable a=[[1e8,0,0],[inf,0,0],[0,0,0]];
        TravelTable b=[[0,double.NaN,-1],[0,inf,-1],[0,0,0]];
        var result=Compare([10,8,1e-5],[15,10,5],a,b,[0,0,0]);
        Assert.Equal(new[]{10d,0,1e-5},result.Residual);
        Assert.Equal(new[]{0d,8,0},result.Unmatched);
        Compare([10,8,1e-5],[0,0,0],a,b,[0,0,0]);
        Compare([0,0,0],[15,10,5],a,b,[0,0,0]);
    }

    [Fact]
    public void EqualSharesKeepDestinationOrderThroughSortingAndCancellationIsObserved()
    {
        const int n=40;
        var a=TravelTable.Create(n);
        var slots=Enumerable.Repeat(1d,n).ToArray();
        var visits=new double[n];
        visits[0]=10;
        Compare(visits,slots,a,a,new double[n]);
        Assert.Throws<OperationCanceledException>(()=>TrafficDemand.AllocateVisits(
            visits,slots,a,a,new double[n],480,true,new CancellationToken(true)));
    }
}
