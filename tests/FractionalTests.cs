using Xunit;

namespace Megablock.Tests;

public class FractionalTests
{
    private static TrafficSettings Settings()
    {
        var settings = new TrafficSettings { EmployedResidentPercent=100, WorkplaceAttendancePercent=100,
            WorkCarModePercent=100, WorkOccupantsPerVehicle=1, ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.ToWork,1,0,6);
        Array.Fill(settings.FromWork,1,72,6);
        return settings;
    }

    private static BoulevardGraph Road(double capacity = 1800, double back = 20000, bool split = false) =>
        BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,384,50/3.6,capacity),(1,0,3900,1,back)],
            split ? [(0,0),(1,1),(2,0)] : [(0,0),(1,1)],split ? 3 : 2,10,90);

    private static EmploymentFeedback Run(BoulevardGraph road, TrafficParcel[] sites, bool fractional=true)
    {
        var stocks = sites.Select(p => BlockStock.Full(new(0,p.Population,p.Jobs,0,p.Jobs),1980)).ToArray();
        return EmploymentFeedback.Solve(road,sites,Settings(),cityTurn:true,stocks:stocks,fractional:fractional);
    }

    private static TrafficParcel[] Pair() => [new(0,0,1,1,3600,0,0),new(1,0,1,1,0,3600,0)];

    [Fact]
    public void Corridor()
    {
        var sites = Pair();
        var road = Road();
        var settings = Settings();
        var free = WorkAccess.Calculate(road,sites,settings);
        var routes = new AccessRoutes(road,default);

        // Independent, frozen-flow sweep. The one hour queue at rate x
        // has mean wait x-1800 s near the budget, plus return running delay.
        double Seconds(double x)
        {
            var flow = free.Limited with
            {
                Workplaces=[[(1,x)],[]], Assigned=[x,0], Unmatched=[3600-x,0], Vacant=[0,3600-x]
            };
            var price = CongestionEstimate.Price(free,routes,flow,default);
            Assert.False(price.Unsettled);
            var cost = routes.Costs(free,price.Resources.Select(p=>p.Delay).ToArray(),default);
            double expected = 40+384/(50/3.6)+x-1800+3900*(1+.15*Math.Pow(x/20000,4));
            Assert.Equal(expected,cost.Out[0][1]+cost.Back[0][1],7);
            return cost.Out[0][1]+cost.Back[0][1];
        }
        double low=Seconds(3231), high=Seconds(3232);
        Assert.True(low<5400 && high>5400);
        Assert.InRange(high-low,.99,1.01);

        var control=Run(road,sites,false);
        Assert.Equal(3600,control.Rounds[0].RejectedWorkers,6);
        Assert.Equal(0,control.Rounds[0].OtherChanges,6);
        Assert.Equal(3600,control.Rounds[1].ReturningWorkers,6);
        Assert.Equal(3600,control.Rounds[1].OtherChanges,6);
        Assert.Equal(3600,control.Review!.Above90,6);

        var f=Run(road,sites);
        Assert.True(f.Fractional);
        Assert.InRange(f.Rounds.Length,1,14);
        Assert.True(f.Rounds[0].QuantityCut>0);
        Assert.Equal(3600,f.Rounds[0].RawRejected,6);
        Assert.Equal(0,f.Departures[0].Total);
        double placed=f.Plan.Limited.Assigned[0];
        Assert.True(placed>=3231 && placed<3232,$"Unexpected staffing {placed}");
        Assert.Equal(3600-placed,f.Plan.Limited.Unmatched[0],7);
        Assert.Equal(3600-placed,f.Plan.Limited.Vacant[1],7);
        Assert.True(f.Plan.Cost(0,1).Total<=5400);
        Assert.Equal(Seconds(placed),f.Review!.MeanSeconds!.Value,7);
        Assert.Equal(0,f.Review.Above90);
        Assert.True(f.Settled);
        Assert.True(f.Rounds.Length<FractionalHiring.Limit);
        Assert.False((f.Review with { MeanAbsoluteError=30.01 }).Consistent(true));
        Assert.True((f.Review with { MeanAbsoluteError=30 }).Consistent(true));
        var stocks = sites.Select(p => BlockStock.Full(new(0,p.Population,p.Jobs,0,p.Jobs),1980)).ToArray();
        var warm = EmploymentFeedback.Solve(road,sites,settings,f.Expectations,f,cityTurn:true,
            stocks:stocks,fractional:true);
        Assert.True(warm.Warm && warm.ReusedRoutes);
        Assert.Equal(3600,warm.Rounds[0].RejectedWorkers,6);
        Assert.InRange(warm.Review!.Filled,3231,3232);
        Assert.Equal(0,warm.Review.Above90);
        Assert.True(warm.Settled);
        Assert.InRange(warm.Review.MeanAbsoluteError!.Value,0,30);
        Assert.Contains(warm.Rounds,r=>r.Stable && !r.FractionalStable);
        Assert.Equal(0,warm.Rounds[^1].MeanPayChange!.Value,7);
        var relief=Run(Road(2700),sites);
        Assert.Equal(3600,relief.Review!.Filled,7);
        Assert.True(relief.Settled);
        Assert.True(relief.Review.MeanSeconds<f.Review.MeanSeconds);
        var cut=Run(Road(back:0),sites);
        Assert.Equal(0,cut.Review!.Filled);
        Assert.Equal(3600,cut.Departures[0].NoReturnPath);
    }

    [Fact]
    public void Shared()
    {
        var sites=Pair();
        sites[0]=sites[0] with { Population=1800 };
        var road=Road(split:true);
        var a=Run(road,[..sites,sites[0]]);
        Assert.Equal(a.Plan.Limited.Assigned[0],a.Plan.Limited.Assigned[2],7);
        Assert.InRange(a.Review!.Filled,3231,3232);
        Assert.Equal(0,a.Review.Above90);
        var repeat=Run(road,[..sites,sites[0]]);
        Assert.Equal(a.Review,repeat.Review);
        Assert.Equal(a.Rounds.Select(r=>r.Placed),repeat.Rounds.Select(r=>r.Placed));
    }

    [Fact]
    public void Alternative()
    {
        var sites=Pair();
        var a=Run(Road(),sites);
        sites[0]=sites[0] with { Jobs=400 };
        var b=Run(Road(),sites);
        Assert.True(b.Review!.Filled>a.Review!.Filled);
        Assert.True(b.Plan.Limited.WorkersAt(0,0)>0);
        Assert.Equal(3600,b.Review.Filled,7);
        Assert.Equal(0,b.Review.Above90);
        Assert.Equal(3600,b.Plan.Workforce[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tiers(bool shadowPricing)
    {
        var s=Settings();
        s.ShoppingVisitsPercent=100;
        s.ShoppingCarModePercent=0;
        var sites=Pair();
        sites[0]=sites[0] with { Skills=new(.6,0) };
        sites[1]=sites[1] with { Skills=new(0,.5), CommercialFloorM2=3000 };
        BlockStock[] stocks = [BlockStock.Full(new(0,3600,0,0),1980),
            BlockStock.Full(new(0,0,3600,0,3000,600),1980)];
        var a=EmploymentFeedback.Solve(Road(),sites,s,cityTurn:true,stocks:stocks,fractional:true,shadowPricing:shadowPricing);
        var m=a.Plan.Limited;
        var e=a.Plan.Economy!;
        Assert.Contains(a.Rounds,r=>r.QuantityCut>0);
        Assert.InRange(m.Bands!.RequiredFilled[1],0,1800);
        Assert.InRange(m.Bands.QualifiedEmployed[0],m.Bands.RequiredFilled[1],2160);
        Assert.InRange(m.Assigned[0]-m.Bands.RequiredFilled[1],0,1800);
        Assert.InRange(e[1].OfficeFilled,0,3000);
        Assert.InRange(e[1].RetailFilled,0,600);
        Assert.Equal(m.Assigned[0],e[1].OfficeFilled+e[1].RetailFilled,7);
        Assert.Equal(m.Assigned[0]+e[1].OfficeFilled*(e[1].OfficePay-1),e[0].ResidentPayTotal,7);
        Assert.Equal(3600,e[0].VisitsServed+a.Review!.UnmetShopping,7);
        Assert.Equal(e[1].Customers,e[0].VisitsServed,7);
        Assert.True(e[1].Customers<=Math.Min(1500,e[1].RetailFilled*20)+1e-7);
        Assert.Equal(0,m.AboveBudget.Sum());
    }

    [Fact]
    public void Preview()
    {
        var session = new EditorSession(new CityDocument(512,512));
        var b = session.CreateTemplate("Centre",256);
        b.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
        b.AddZoneMark(64,120,BuildingUse.Residential,4,"homes",.02f);
        b.AddZoneMark(64,136,BuildingUse.Office,4,"jobs",0,.01f);
        TemplateMath.RecomputeAll(session.Library);
        var city = session.City;
        Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,b.Id,0,0,out _));
        var snap = new TurnSnapshot(city,session.Library);
        var old = city.Placements[0];
        Assert.Throws<OperationCanceledException>(()=>snap.Calculate(token:new(true),fractional:true));
        var f=snap.Calculate(fractional:true);
        Assert.Equal(old,city.Placements[0]);
        Assert.Null(city.LastTurn);
        Assert.True(f.Fractional);
        Assert.NotNull(f.Plan.Economy);
        Assert.False(snap.Calculate().Fractional);
        Assert.True(snap.Commit(session,f));
        Assert.True(city.LastTurn!.Fractional);
        Assert.False(snap.Commit(session,f));
        Assert.True(new TurnSnapshot(city,session.Library).Calculate(f,fractional:true).Warm);
    }
}
