using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class CorridorTests
{
    // One directed pair. With one concentrated departure bin and one
    // extra service bin a 60 veh/h link admits 20 daily car commuters.
    private static Employment MarketAt(double outward,double back,int locals=0,double car=100)
    {
        var mix=new Levels(.75,0,0,0,.25);
        var skills=new QualificationPlan(mix,mix,mix,mix);
        TrafficParcel[] sites=[new(0,0,1,1,100,0,0) { Qualifications=skills },
            new(1,0,1,1,locals,100,0) { Qualifications=skills }];
        BlockStock[] stocks=[BlockStock.Full(new(0,0,0,0),2020),BlockStock.Full(new(0,0,100,0),2020)];
        var settings=new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,
            WorkCarModePercent=car,WorkOccupantsPerVehicle=1,ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        settings.ToWork[42]=settings.FromWork[102]=100;
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,100,10,outward),(1,0,100,10,back)],[(0,0),(1,1)],2,0,0);
        double[][] am=[[0,0],[0,0]],pm=[[0,0],[0,0]];
        var routes=new AccessRoutes(graph,default,am,pm);
        var free=new WorkAccess(sites,settings,am,pm,graph:graph,feedback:true);
        var network=new WorkNetwork(free,routes,NetworkMode.Spillback,default,false) { Coordinate=true };
        var market=new Market(free,stocks,am,pm,default,businessDynamics:true,reservations:true);
        var hiring=new FractionalHiring { Corridors=network.CreateCorridors() };
        var plan=new WorkAccess(sites,settings,am,pm,graph:graph,feedback:true,market:market,hiring:hiring);
        var m=plan.Limited;
        Assert.Equal(100,m.Assigned.Sum()+m.Vacant.Sum(),7);
        Assert.Equal(100+locals,m.Assigned.Sum()+m.Unmatched.Sum()+m.Residual.Sum(),7);
        Assert.Equal(m.Assigned.Sum(),m.Corridors!.Accepted,7);
        var demand=new EdgeVolume[routes.Gates];
        network.Load(m,demand,(_,_,_)=>{},default);
        network.Verify(demand);
        return m;
    }

    [Fact]
    public void Proportional()
    {
        var plenty=MarketAt(600,600);
        Assert.True(plenty.Assigned[0]>99);
        foreach (var m in new[] {MarketAt(60,600),MarketAt(600,60),MarketAt(60,60)})
        {
            Assert.Equal(20,m.Assigned[0],7);
            Assert.Equal(15,m.BySkill![0].Employed[0],7);
            Assert.Equal(5,m.BySkill[0].Employed[4],7);
            Assert.Equal(80,m.Vacant[1],7);
            Assert.Equal(0,m.Residual[0],7);
            Assert.Equal(plenty.Assigned[0]-20,m.Corridors!.Withheld,7);
        }
        Assert.Equal(plenty.Assigned[0],MarketAt(60,60,car:0).Assigned[0],7);
    }

    [Fact]
    public void LocalRefill()
    {
        var m=MarketAt(60,60,100);
        Assert.Equal(20,m.Assigned[0],7);
        Assert.Equal(80,m.Assigned[1],7);
        Assert.Equal(0,m.Vacant[1],7);
        Assert.True(m.Corridors!.Withheld>20);
        Assert.Equal(100,m.BySkill!.Sum(b=>b.Filled.Total),7);
    }

    [Fact]
    public void Overlap()
    {
        // Both directions use the same directed approach in this window.
        // Never lend the next bin twice or borrow tomorrow's capacity.
        var s=new TrafficSettings();
        Array.Clear(s.ToWork);
        Array.Clear(s.FromWork);
        s.ToWork[60]=s.FromWork[60]=100;
        double Room() => CorridorBudget.Windows(s).Min(w=>10*w.Room/(w.Out+w.Back));
        Assert.Equal(10,Room(),8);
        s.ToWork[60]=s.FromWork[60]=0;
        s.ToWork[^1]=s.FromWork[^1]=100;
        Assert.Equal(5,Room(),8);
    }

    [Fact]
    public void Bridge()
    {
        var s=Start(7,1);
        Place(s,0,0,residents:140000,homes:56000);
        Place(s,1,0,shops:1200);
        Place(s,5,0,offices:80000);
        Place(s,6,0,shops:1600);
        ReferenceCities.Bridge(s,1,5,0,true);
        s.City.Reconcile(s.Library);
        var turn=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
        Assert.Contains("-corridors-v1",turn.Expectations.Network);
        Assert.Equal(0,turn.Departures.Sum(d=>d.Total));
        Assert.All(turn.Rounds,r=>Assert.Equal(r.Placed,r.Corridors!.Accepted,6));
        Assert.Contains(turn.Rounds,r=>r.Corridors!.Withheld>0);
        Assert.InRange(turn.Plan.Limited.WorkersAt(0,2),1,10446.429);
    }
}
