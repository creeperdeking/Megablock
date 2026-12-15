using Xunit;

namespace Megablock.Tests;

public sealed class SimulationBoundaryTests
{
    [Fact]
    public void RegularGridUsesStockOrderAndRejectsMismatchedInputs()
    {
        TrafficParcel[] sites=[new(256,0,256,256,100,0,0),new(0,0,256,256,0,100,0)];
        BlockStock[] stocks=[BlockStock.Full(new(0,100,0,0),2020),BlockStock.Full(new(0,0,100,0),2020)];
        SimulationGrid Build(BlockStock[] input) => SimulationGrid.Regular(input,sites,null,null,null,null,new(),null,[]);
        var grid=Build(stocks);
        Assert.Null(grid.Areas);
        Assert.Null(grid.Members);
        Assert.Equal(sites.Length,grid.Graph.Gates.Length);
        Assert.Equal(stocks[0].Id,grid.Stocks[0].Id);
        Assert.Equal(sites[0].X,grid.Sites[0].X);
        Assert.Equal(stocks[1].Id,grid.Stocks[1].Id);
        Assert.Throws<ArgumentException>(()=>Build([stocks[0]]));
    }

    [Fact]
    public void LivePolicyIsIndependentOfComparisonSettings()
    {
        var (mode,fractional)=TurnSnapshot.DefaultHiring;
        var live=FeedbackMethod.Select(fractional,mode,true,true,false,0,false);
        Assert.Same(FeedbackMethod.Live,live);
        Assert.True(live.Coordinated);
        Assert.Equal(SimulationParameters.Solver.NetworkWeight,live.Weight(null,false));
        // Inspect selection only. No comparison forecast runs here.
        Assert.IsType<ComparisonFeedback>(FeedbackMethod.Select(false,NetworkMode.QueuedBoth,true,true,false,0,false));
        Assert.IsType<ComparisonFeedback>(FeedbackMethod.Select(true,mode,true,false,false,0,false));
        Assert.IsType<ComparisonFeedback>(FeedbackMethod.Select(true,NetworkMode.None,false,false,true,1,false));
        Assert.Same(live,FeedbackMethod.Select(fractional,mode,true,true,false,0,false));
    }

    [Fact]
    public void ReturnCapacityReleasesEachRejectedSlotOnce()
    {
        var settings=new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,
            WorkCarModePercent=100,WorkOccupantsPerVehicle=1,ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        settings.ToWork[42]=settings.FromWork[102]=100;
        var graph=BoulevardGraph.FromDirected([(0,0),(2,0),(1,0)],
            [(0,2,100,10,60),(2,0,100,10,600),(1,2,100,10,600),(2,1,100,10,60)],
            [(0,0),(1,1),(2,2)],3,0,0);
        TrafficParcel[] sites=[new(0,0,1,1,100,0,0),new(2,0,1,1,100,5,0),new(1,0,1,1,0,200,0)];
        var pm=TravelTable.Create(3);
        var am=pm.Transpose();
        var routes=new AccessRoutes(graph,default,am,pm);
        var free=WorkAccess.Evaluate(sites,settings,am,pm,default,graph,feedback:true);
        var (network,allocator)=FeedbackMethod.Live.Open(free,routes,default);
        using var hiring=allocator!;
        Assert.Null(network!.Reservations);
        Assert.Null(hiring.Prices);
        var roads=hiring.Corridors!;
        Assert.Throws<InvalidOperationException>(()=>network.CreateCorridors());
        Assert.True(roads.Prepare([[(2,100)],[(2,10)],[]],110,default));
        Assert.Equal(.2,roads.Share(0,2),7);
        Assert.Equal(1,roads.Share(1,2),7);
        Assert.False(roads.Open(0,2));
        Assert.True(roads.Open(1,2));

        (int Destination,double Workers)[][] requests=[[],[(0,30),(1,10)],[]];
        var releases=new Dictionary<(int,int),double>();
        Assert.True(roads.Refill(requests,_=>2,(h,k,w)=>releases.Add((h,k),w),default));
        Assert.Equal(7.5,requests[1][0].Workers,7);
        Assert.Equal(2.5,requests[1][1].Workers,7);
        Assert.Equal(2,releases.Count);
        Assert.Equal(22.5,releases[(1,0)],7);
        Assert.Equal(7.5,releases[(1,1)],7);
        Assert.Equal(30,roads.Report(40).RetryDenied,7);
        Assert.False(roads.Open(1,2));

        // Repeat through the labour market. A separate open local slot
        // changes the status of the released workers, never the road grant.
        foreach (bool alternative in new[]{false,true})
        {
            Assert.True(roads.Prepare([[(2,100)],[(2,10)],[]],110,default));
            var offers=new TrafficDemand.Allocation([0,40,0],[0,0,0],[0,0,0],[0,0,5],
                [[],[(0,30),(1,10)],[]],0);
            var wages=new PayBids(3,3,(_,_)=>40);
            wages.Book(1,0,30);
            wages.Book(1,1,10);
            Assert.Equal(0,wages.Room(1,2),7);
            Assert.True(LabourMarket.Refill(roads,offers,k=>k==2 ? 1 : 2,
                (h,k)=>alternative && k==2 && roads.Open(h,1),wages,default));
            Assert.Equal(10,offers.Assigned[1],7);
            Assert.Equal(30,wages.Room(1,2),7);
            Assert.Equal(22.5,offers.Vacant[0],7);
            Assert.Equal(7.5,offers.Vacant[1],7);
            Assert.Equal(alternative ? 30 : 0,offers.Residual[1],7);
            Assert.Equal(alternative ? 0 : 30,offers.Unmatched[1],7);
        }

        Assert.False(roads.Prepare([[(2,10)],[(2,10)],[]],20,default));
        Assert.Equal(new CorridorReport(0,20,0,0,20),roads.Report(20));
        Assert.Throws<InvalidOperationException>(()=>roads.Refill(requests,_=>2,(_,_,_)=>{},default));
    }
}
