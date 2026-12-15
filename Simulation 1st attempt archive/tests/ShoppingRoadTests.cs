using Xunit;

namespace Megablock.Tests;

public sealed class ShoppingRoadTests
{
    // One shopping hour with returns during the work return peak.
    // The constrained direction carries 20 workers and has 30 slots left.
    [Fact]
    public void ReturnCapacity()
    {
        var g=BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,500),(1,0,100,10,50)],
            [(0,0),(1,0),(2,1)],3,10,90);
        TrafficParcel[] sites=[new(0,0,1,1,100,0,0),new(0,0,1,1,100,0,0),new(1,0,1,1,0,20,400)];
        var settings=new TrafficSettings { ShoppingCarModePercent=50,ShoppingOccupantsPerVehicle=1,
            WorkCarModePercent=100,WorkplaceAttendancePercent=100,WorkOccupantsPerVehicle=1,ShoppingReturnDelayHours=1 };
        Array.Clear(settings.Shopping);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.Shopping,1,132,6);
        Array.Fill(settings.FromWork,1,138,6);
        var free=WorkAccess.Calculate(g,sites,settings);
        var routes=new AccessRoutes(g,default);
        var roads=new ShoppingRoads(free,routes,null);
        var candidate=new RetailPlan([[(2,100)],[(2,100)],[(2,10)]],[100,100,10],[0,0,210],[0,0,210],new double[3],new double[3]);
        var plan=roads.Admit(candidate,free.Limited,default);
        var pressure=routes.Aggregate(free,settings,default,free.Limited,plan);
        Assert.Equal(20,pressure.Desired[1].WorkBack,6);
        Assert.Equal(30,pressure.Desired[0].ShopOut,6);
        Assert.Equal(30,pressure.Desired[1].ShopBack,6);
        Assert.Equal(70,plan.Unserved,6);
        Assert.Equal(140,plan.Customers[2],6);
        Assert.Equal(10,plan.ByOrigin[2].Single().Visits);
        for (int h=0;h<2;h++)
        {
            Assert.Equal(35,plan.RoadDenied![h],6);
            Assert.Equal(65,plan.ByOrigin[h].Single().Visits,6);
        }
    }

    [Fact]
    public void NearbyShops()
    {
        // Equal-distance stores with enough staff. Only the left road is
        // narrow. Its shopping queue can clear before midnight.
        var graph=BoulevardGraph.FromDirected([(0,0),(-1,0),(1,0)],
            [(0,1,100,10,300),(1,0,100,10,300),(0,2,100,10,3000),(2,0,100,10,3000)],
            [(0,0),(1,1),(2,2)],3,10,90);
        TrafficParcel[] sites=[new(0,0,1,1,1000,0,0),new(-1,0,1,1,0,100,2000),new(1,0,1,1,0,100,2000)];
        var stocks=sites.Select(p=>BlockStock.Full(new(0,p.Population,p.Jobs,0,0,p.Jobs),2020)).ToArray();
        var settings=new TrafficSettings { ShoppingCarModePercent=100,ShoppingOccupantsPerVehicle=1,
            WorkCarModePercent=0,ShoppingVisitsPercent=100,ShoppingReturnDelayHours=1 };
        Array.Clear(settings.Shopping);
        Array.Fill(settings.Shopping,1,60,6);
        WorkAccess Run(bool feedback)=>EmploymentFeedback.Solve(graph,sites,settings,cityTurn:true,
            stocks:stocks,networkMode:NetworkMode.Reroute,shoppingFeedback:feedback).Plan;
        var before=Run(false);
        var after=Run(true);
        Assert.Equal(500,before.Economy![1].Customers,5);
        Assert.True(after.ShopTime(0,1)>after.ShopTime(0,2));
        Assert.True(after.Economy![1].Customers<before.Economy[1].Customers);
        Assert.True(after.Economy[2].Customers>before.Economy[2].Customers);
        Assert.Equal(1000,after.Economy.Sum(b=>b.Customers)+after.Shops!.Unserved,6);
    }

    [Fact]
    public void Reopening()
    {
        // A one-hour pulse could send 10,000 vehicles onto a road with
        // room for 500. Give it time to recover, but never grant that surge.
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,500),(1,0,100,10,500)],
            [(0,0),(1,1)],2,10,90);
        TrafficParcel[] sites=[new(0,0,1,1,10000,0,0),new(1,0,1,1,0,10000,0)];
        var stocks=sites.Select(p=>BlockStock.Full(new(0,p.Population,p.Jobs,0,p.Jobs),2020)).ToArray();
        var s=new TrafficSettings { EmployedResidentPercent=100,WorkCarModePercent=100,
            WorkplaceAttendancePercent=100,WorkOccupantsPerVehicle=1,ShoppingVisitsPercent=0 };
        Array.Clear(s.ToWork);
        Array.Clear(s.FromWork);
        Array.Fill(s.ToWork,1,30,6);
        Array.Fill(s.FromWork,1,90,6);
        var turn=EmploymentFeedback.Solve(graph,sites,s,cityTurn:true,stocks:stocks,
            networkMode:NetworkMode.Reroute,shoppingFeedback:true);
        Assert.True(turn.Rounds[0].Placed<1e-6);
        Assert.Equal(500,turn.Review!.Filled,5);
        Assert.Equal(0,turn.Review.Above90,6);
        Assert.All(turn.Rounds,r=>Assert.InRange(r.Placed,0,500+1e-6));
    }

    [Fact]
    public void ClearQueues()
    {
        var prior=new GateDelay(800,50);
        var now=new GateDelay(0,150);
        Assert.Equal(new GateDelay(400,75),EmploymentFeedback.Recover(prior,now,.25,0));
        Assert.Equal(new GateDelay(600,75),EmploymentFeedback.Recover(prior,now,.25,1));
        Assert.Equal(new GateDelay(280,115),EmploymentFeedback.Recover(prior,now,.65,0));
        Assert.Equal(prior,EmploymentFeedback.Recover(prior,now,0,0));
        Assert.Equal(625,EmploymentFeedback.Recover(prior,new(100,50),.25,0).Out);
    }
}
