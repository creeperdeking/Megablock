using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class LabourTests
{
    [Fact]
    public void SharedDelay()
    {
        // Two homes see the same shock. A quarter step on growth from
        // 40 to 100 retains 40 and adds 15. A reduction applies in full.
        TrafficParcel[] sites=[new(0,0,256,256,100,0,0),new(256,0,256,256,100,0,0),
            new(768,0,256,256,0,200,0),new(512,0,256,256,0,0,0)];
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=0 };
        var graph=BoulevardGraph.FromParcels(sites,settings);
        double[][] Rows() => sites.Select(_=>new double[sites.Length]).ToArray();
        var am=Rows();
        var pm=Rows();
        var routes=new AccessRoutes(graph,default,am,pm);
        var plan=new WorkAccess(sites,settings,am,pm,graph:graph,feedback:true);
        var network=new WorkNetwork(plan,routes,NetworkMode.Spillback,default,false) { Coordinate=true };
        var pressure=CongestionEstimate.Price(plan,routes,plan.Limited,default,network:network);
        var raw=network.Observe(pressure,default);
        var expected=new GateDelay[raw.Length];
        Array.Fill(raw,new GateDelay(0,240));
        network.Begin(pressure,raw,expected,default);
        Assert.Equal(.25,network.HiringStep(0,2),8);
        Assert.Equal(.25,network.HiringStep(1,2),8);
        var hiring=new FractionalHiring();
        TrafficDemand.Allocation Allocate(double first,double second) =>
            hiring.Allocate(plan,[first,second,0,0],[200],_=>2,(h,_)=>h<2,(_,_)=>0,480,default,network);
        Allocate(40,40);
        hiring.Begin(plan,.25);
        var next=Allocate(100,20);
        Assert.Equal(55,next.Assigned[0],8);
        Assert.Equal(20,next.Assigned[1],8);
        Assert.Equal(45,next.Residual[0],8);
        Assert.Equal(45,hiring.Deferred,8);
        Assert.Equal(125,next.Vacant[0],8);
        Assert.Equal(1,WorkDirection.Response(0));
        Assert.Equal(WorkDirection.Response(-240),WorkDirection.Response(240));
        Array.Clear(raw);
        network.Begin(pressure,raw,expected,default);
        Assert.InRange(network.HiringStep(0,2),.251,.999);
    }

    private static readonly Levels Medium=new(0,0,1,0,0);
    private static WorkAccess Offer(double outward,double back,double jobs=100,
        Levels? workers=null,double attendance=80,double offices=0)
    {
        BlockStock[] stocks=[BlockStock.Full(new(0,0,0,0),2020),
            BlockStock.Full(new(0,0,jobs,0,offices,0),2020)];
        var skills=new QualificationPlan(workers??Medium,Medium,Medium,Medium);
        TrafficParcel[] sites=[new(0,0,256,256,100,0,0) { Qualifications=skills },
            new(256,0,256,256,0,jobs,0) { Qualifications=skills }];
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=0,
            WorkplaceAttendancePercent=attendance };
        double[][] am=[[0,outward],[back,0]],pm=[[0,back],[outward,0]];
        var start=new WorkAccess(sites,settings,am,pm,feedback:true);
        var market=new Market(start,stocks,am,pm,default,businessDynamics:true,reservations:true);
        return new WorkAccess(sites,settings,am,pm,feedback:true,market:market,hiring:new FractionalHiring());
    }

    [Fact]
    public void Reservation()
    {
        var local=Offer(0,0);
        Assert.Equal(100,local.Limited.Assigned[0],8);
        var far=Offer(1800,3600).Limited;
        Assert.Equal(65,far.Assigned[0],8);
        Assert.Equal(35,far.BelowReservation![0],8);
        Assert.Equal(35,far.Unmatched[0],8);
        Assert.Equal(35,far.Vacant[1],8);
        Assert.Equal(0,far.Residual[0],8);
        Assert.Equal(65,far.BySkill![0].Earnings.Medium,8);
        Assert.Equal(100,Offer(1800,3600,attendance:0).Limited.Assigned[0],8);
        Assert.Equal(0,Offer(1800,3601).Limited.Assigned[0]);
        Assert.Equal(0,Offer(1800,3601).Limited.BelowReservation![0]);
        var competition=Offer(1800,3600,jobs:20).Limited;
        Assert.Equal(20,competition.Assigned[0],8);
        Assert.Equal(80,competition.Unmatched[0],8);
        Assert.Equal(35,competition.BelowReservation![0],8);
        var office=Offer(1800,3600,offices:100);
        Assert.True(office.Economy![1].OfficePay>1);
        Assert.Equal(65,office.Limited.Assigned[0],8);
        Assert.Equal(65*office.Economy[1].OfficePay,office.Limited.BySkill![0].Earnings.Total,8);
        var mixed=Offer(0,0,workers:new Levels(0,0,.4,.6,0)).Limited;
        Assert.Equal(40,mixed.BySkill![0].Employed.Medium,8);
        Assert.Equal(0,mixed.BySkill[0].Employed.High);
        Assert.Equal(60,mixed.BelowReservation![0],8);
    }

    [Fact]
    public void CompetingOffers()
    {
        // A single short commute cannot unlock every far-away job.
        // Two identical distant employers share one pool of 65.
        var skills=new QualificationPlan(Medium,Medium,Medium,Medium);
        int[] positions=[0,1,100,100];
        var sites=positions.Select((jobs,i)=>new TrafficParcel(i,0,1,1,i==0?100:0,jobs,0)
            { Qualifications=skills }).ToArray();
        var stocks=positions.Select(jobs=>BlockStock.Full(new(0,0,jobs,0),2020)).ToArray();
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=0 };
        double[][] times=[[0,0,2700,2700],[0,0,0,0],[2700,0,0,0],[2700,0,0,0]];
        var start=new WorkAccess(sites,settings,times,times,feedback:true);
        var market=new Market(start,stocks,times,times,default,businessDynamics:true,reservations:true);
        var hiring=new FractionalHiring();
        var m=new WorkAccess(sites,settings,times,times,feedback:true,market:market,hiring:hiring).Limited;
        Assert.Equal(1,m.WorkersAt(0,1),7);
        Assert.Equal(65,m.WorkersAt(0,2)+m.WorkersAt(0,3),7);
        Assert.Equal(66,m.BySkill![0].Earnings.Total,7);
        Assert.Equal(135,m.Vacant.Sum(),7);
        Assert.Equal(34,m.Unmatched[0]+m.Residual[0],7);
        Assert.Equal(0,m.BelowReservation![0]);
    }

    [Fact]
    public void Search()
    {
        var s=Start(2,1);
        Place(s,0,0,residents:1000,homes:400);
        Place(s,1,0,shops:500);
        for (int i=0;i<s.City.Placements.Count;i++)
        {
            var p=s.City.Placements[i];
            s.City.Placements[i]=p with { Stock=p.Stock! with {
                Skills=new(0,0,new Levels(0,0,0,0,1),Medium) } };
        }
        var turn=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
        Assert.Equal(0,turn.Departures.Sum(d=>d.Total));
        var m=turn.Plan.Limited;
        Assert.True(m.BelowReservation![0]>0);
        Assert.Equal(0,m.Assigned[0]);
        Assert.Equal(turn.Plan.Workforce[0],m.Unmatched[0],7);
        Assert.Equal(m.BelowReservation.Sum(),turn.Rounds[^1].BelowReservation!.Value,7);
    }
}
