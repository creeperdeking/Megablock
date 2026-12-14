using Xunit;

namespace Megablock.Tests;

public sealed class PayBidTests
{
    [Fact]
    public void Redirect()
    {
        // Many low offers would consume almost every gravity bid. Only
        // 65 workers would accept them, 35 need the higher offer.
        var bids=new PayBids(1,3,(_,k)=>k==2 ? 100 : 65);
        var a=TrafficDemand.AllocateCapacity([100],[200,200,40],(_,_)=>true,(_,_)=>0,1200,
            default,true,bids:bids);
        Assert.Equal(100,a.Assigned[0],8);
        Assert.Equal(32.5,200-a.Vacant[0],8);
        Assert.Equal(32.5,200-a.Vacant[1],8);
        Assert.Equal(35,40-a.Vacant[2],8);
        Assert.Equal(0,a.Residual[0],8);
    }

    [Fact]
    public void Payroll()
    {
        var mix=new Levels(0,0,1,0,0);
        var skills=new QualificationPlan(mix,mix,mix,mix);
        int[] jobs=[0,2000,40];
        var sites=jobs.Select((n,i)=>new TrafficParcel(i,0,1,1,i==0?100:0,n,0)
            { Qualifications=skills }).ToArray();
        var stocks=jobs.Select(n=>BlockStock.Full(new(0,0,n,0),2020)).ToArray();
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=0 };
        double[][] times=[[0,2700,0],[2700,0,0],[0,0,0]];
        var start=new WorkAccess(sites,settings,times,times,feedback:true);
        var market=new Market(start,stocks,times,times,default,businessDynamics:true,reservations:true);
        var m=new WorkAccess(sites,settings,times,times,feedback:true,market:market,hiring:new FractionalHiring()).Limited;
        Assert.Equal(65,m.WorkersAt(0,1),7);
        Assert.Equal(35,m.WorkersAt(0,2),7);
        Assert.Equal(0,m.Residual[0],7);
        Assert.Equal(100,m.BySkill![0].Earnings.Total,7);
    }

    [Fact]
    public void Competition()
    {
        // Only 20 people in A like the low offer. B accepts only that
        // offer. A's more selective workers cannot crowd B out of it.
        var bids=new PayBids(2,2,(h,k)=>h==1 ? 80 : k==0 ? 20 : 100);
        var a=TrafficDemand.AllocateCapacity([100,80],[100,80],(h,k)=>h==0 || k==0,
            (_,k)=>k*5000,1200,default,true,bids:bids);
        Assert.Equal(100,a.Assigned[0],7);
        Assert.Equal(80,a.Assigned[1],7);
        Assert.Equal(0,a.Vacant.Sum(),7);
    }

    [Fact]
    public void Bookings()
    {
        var bids=new PayBids(1,4,(_,k)=>new double[] {25,25,60,100}[k]);
        bids.Book(0,0,20);
        bids.Book(0,1,30);
        bids.Book(0,2,40);
        bids.Secure(0);
        Assert.Equal(10,bids.Secured(0,0),8);
        Assert.Equal(15,bids.Secured(0,1),8);
        Assert.Equal(35,bids.Secured(0,2),8);
        Assert.Equal(0,bids.Room(0,0),8);
        Assert.Equal(0,bids.Room(0,1,2),8);
        Assert.Equal(40,bids.Room(0,3),8);
        bids.Book(0,0,-10);
        Assert.Equal(10,bids.Room(0,0),8);
        Assert.Equal(10,bids.Room(0,1,2),8);
        bids.Book(0,3,45);
        Assert.Equal(5,bids.Room(0,0),8);
        Assert.Equal(10,bids.Room(0,1,2),8);
    }

    [Fact]
    public void NestedOffers()
    {
        var random=new Random(4711);
        for (int n=1;n<=40;n++)
        {
            var limit=Enumerable.Range(0,n).Select(_=>random.Next(1,101)).ToArray();
            limit[^1]=100;
            var bids=new PayBids(1,n,(_,k)=>limit[k]);
            var proposals=new List<(int Origin,int Destination,double Amount)>();
            double left=100;
            var taken=new double[n];
            for (int pass=0;pass<6;pass++)
            {
                proposals.Clear();
                bids.Propose(0,Enumerable.Range(0,n).Select(k=>(k,random.NextDouble()+.01)).ToList(),
                    left,proposals);
                Assert.Equal(left,proposals.Sum(p=>p.Amount),7);
                foreach (var cap in limit)
                    Assert.True(Enumerable.Range(0,n).Where(k=>limit[k]<=cap).Sum(k=>taken[k])+
                        proposals.Where(p=>limit[p.Destination]<=cap).Sum(p=>p.Amount)<=cap+1e-8);
                foreach (var (_,k,w) in proposals)
                {
                    double grant=w*random.NextDouble();
                    bids.Book(0,k,grant);
                    taken[k]+=grant;
                    left-=grant;
                }
            }
        }
    }
}
