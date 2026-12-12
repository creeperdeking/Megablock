using Xunit;

namespace Megablock.Tests;

public class ShadowTests
{
    private static TrafficSettings Pulse()
    {
        var settings = new TrafficSettings { EmployedResidentPercent=100, WorkplaceAttendancePercent=100,
            WorkCarModePercent=100, WorkOccupantsPerVehicle=1, ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.ToWork,1,0,6);
        Array.Fill(settings.FromWork,1,72,6);
        return settings;
    }

    private static TrafficParcel Site(int people,int jobs) => new(0,0,1,1,people,jobs,0);

    private static EmploymentFeedback Run(BoulevardGraph graph, TrafficParcel[] sites, bool prices,
        TrafficSettings? settings = null)
    {
        var stocks = sites.Select(p => BlockStock.Full(new(0,p.Population,p.Jobs,0,p.Jobs),1980)).ToArray();
        return EmploymentFeedback.Solve(graph,sites,settings ?? Pulse(),cityTurn:true,stocks:stocks,
            fractional:true,shadowPricing:prices);
    }

    // Two homes feed the same bridge. Both have a second equally close employer
    // on their side. The two jobs have identical wage and capacity rules.
    private static BoulevardGraph Bridge(double service) => BoulevardGraph.FromDirected(
        [(0,0),(1,0),(-1,0)],[(0,1,100,10,service),(1,0,100,10,12000),
                              (0,2,100,10,12000),(2,0,100,10,12000)],
        [(0,0),(1,0),(2,1),(3,2)],4,10,90);
    private static TrafficParcel[] Town() => [Site(1800,0),Site(1800,0),Site(0,3600),Site(0,3600)];

    [Fact]
    public void Shared()
    {
        var graph = Bridge(1000);
        var sites = Town();
        var control = Run(graph,sites,false);
        var priced = Run(graph,sites,true);
        var matches = priced.Plan.Limited;
        Assert.True(priced.ShadowPricing && priced.Fractional);
        Assert.True(priced.Rounds[0].MeanPenalty>0);
        Assert.Equal(3600,priced.Review!.Filled,6);
        Assert.Equal(0,priced.Review.Above90);
        Assert.Equal(0,priced.Departures.Sum(d=>d.Total));
        Assert.Equal(matches.WorkersAt(0,2),matches.WorkersAt(1,2),6);
        Assert.True(matches.WorkersAt(0,2)<control.Plan.Limited.WorkersAt(0,2));
        Assert.True(priced.Review.MeanSeconds<control.Review!.MeanSeconds);
        Assert.True(priced.Rounds[^1].RejectedWorkers==0);
        Assert.Equal(control.Plan.Economy![2].OfficePay,priced.Plan.Economy![2].OfficePay);
        var repeat = Run(graph,sites,true);
        Assert.Equal(priced.Review,repeat.Review);
        Assert.Equal(priced.Rounds.Select(r=>r.MeanPenalty),repeat.Rounds.Select(r=>r.MeanPenalty));
    }

    [Fact]
    public void Paths()
    {
        // Equal-cost outbound paths share the first charge 50/50. Only the
        // evening charge on the reverse link applies on the way home.
        var graph = BoulevardGraph.FromDirected([(0,0),(1,1),(1,-1),(2,0)],
            [(0,1,100,10,12000),(1,3,100,10,12000),(0,2,100,10,12000),
             (2,3,100,10,12000),(3,0,150,10,12000)],[(0,0),(1,3)],2,10,90);
        var free = WorkAccess.Calculate(graph,[Site(100,0),Site(0,100)],Pulse());
        var routes = new AccessRoutes(graph,default);
        var prices = new CongestionPrices(free,routes.Gates);
        var resources = Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray();
        resources[0].WorkExcess = new(.5,.8);
        resources[4].WorkExcess = new(.9,.25);
        prices.Update(resources);
        var costs = routes.Costs(free,new GateDelay[routes.Gates],default,prices);
        Assert.Equal(600,prices.ByHome[0][1],6);
        Assert.Equal(free.Cost(0,1).Total,costs.Out[0][1]+costs.Back[0][1]);
        Assert.Equal(0,prices.ByHome[0][0]);
        Assert.Empty(prices.ByHome[1]);
        resources[0].WorkExcess = resources[4].WorkExcess = default;
        prices.Update(resources);
        routes.Costs(free,new GateDelay[routes.Gates],default,prices);
        Assert.Equal(480,prices.ByHome[0][1],6);
        resources[0].WorkExcess = new(1,0);
        for (int k=0;k<14;k++) prices.Update(resources);
        Assert.Equal(CongestionPrices.Ceiling,prices.Gates[0].Out);
    }

    [Fact]
    public void Metering()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,300,10,1200),(1,2,300,10,1800),(2,0,600,10,5000)],[(0,0),(1,2)],2,0,10);
        var free = WorkAccess.Calculate(graph,[Site(3600,0),Site(0,3600)],Pulse());
        var routes = new AccessRoutes(graph,default);
        var raw = CongestionEstimate.Price(free,routes,free.Limited,default);
        var prices = new CongestionPrices(free,routes.Gates);
        prices.Update(raw.Resources);
        Assert.Equal(800,prices.Gates[0].Out,6);
        Assert.Equal(0,prices.Gates[0].Back);
        Assert.Equal(3600,raw.Resources[1].DesiredPerHour,6);
        Assert.Equal(1200,raw.Resources[1].MeteredPerHour,6);
        Assert.Equal(0,prices.Gates[1].Out);
        Assert.Equal(1,prices.Active);
    }

    [Fact]
    public void Signals()
    {
        var (graph,incoming,_,_) = TrafficFixtures.SignalArms();
        var free = WorkAccess.Calculate(graph,[Site(3000,0),Site(0,1500),Site(0,1500)],Pulse());
        var routes = new AccessRoutes(graph,default);
        var prices = new CongestionPrices(free,routes.Gates);
        var raw = CongestionEstimate.Price(free,routes,free.Limited,default);
        prices.Update(raw.Resources);
        Assert.Equal(0,prices.Gates[incoming].Out);
        Assert.True(prices.Gates[routes.Left(incoming)].Out>0);
        Assert.True(prices.Gates[routes.Through(incoming)].Out>0);
        // A charge on one turn must spare traffic using the other phase.
        Array.Clear(prices.Gates);
        prices.Gates[routes.Left(incoming)] = new(400,0);
        routes.Costs(free,new GateDelay[routes.Gates],default,prices);
        var fees = prices.ByHome[0];
        Assert.Equal(400,Math.Max(fees[1],fees[2]),6);
        Assert.Equal(0,Math.Min(fees[1],fees[2]),6);
    }

    [Fact]
    public void Corridor()
    {
        var road = BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,384,50/3.6,1800),(1,0,3900,1,20000)],[(0,0),(1,1)],2,10,90);
        TrafficParcel[] sites = [Site(3600,0),Site(0,3600)];
        var f = Run(road,sites,true);
        Assert.True(f.Settled);
        Assert.Equal(600,f.Rounds[0].MeanPenalty,6);
        Assert.InRange(f.Review!.Filled,3231,3232);
        Assert.Equal(0,f.Review.Above90);
        Assert.True(f.Plan.Cost(0,1).Total<=Commute.Budget);
        Assert.True(f.Plan.Cost(0,1).Total+f.Rounds[^1].MeanPenalty>Commute.Budget);
        Assert.Equal(0,f.Departures[0].Total);
        var closed = BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,384,50/3.6,1800),(1,0,3900,1,0)],[(0,0),(1,1)],2,10,90);
        var cut = Run(closed,sites,true);
        Assert.Equal(3600,cut.Departures[0].NoReturnPath);
        Assert.Equal(0,cut.Review!.Filled);
    }

    [Fact]
    public void Relief()
    {
        var graph = Bridge(12000);
        var sites = Town();
        var a = Run(graph,sites,true);
        Assert.Equal(Run(graph,sites,false).Review,a.Review);
        Assert.All(a.Rounds,r=>Assert.Equal(0,r.PricedGates));
        var s = Pulse();
        s.WorkCarModePercent=0;
        var empty = Run(Bridge(100),sites,true,s);
        Assert.All(empty.Rounds,r=>Assert.Equal(0,r.MeanPenalty));
        Assert.Throws<InvalidOperationException>(()=>EmploymentFeedback.Solve(graph,sites,s,shadowPricing:true));
    }
}
