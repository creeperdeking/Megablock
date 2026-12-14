using Xunit;

namespace Megablock.Tests;

public class BehaviourTests
{
    [Fact]
    public void Distribution()
    {
        var trips=new CommuteHistogram();
        Assert.Null(trips.Read().Mean);
        trips.Add(600,.5);
        trips.Add(5400,.375);
        trips.Add(20000,.125);
        var a=trips.Read();
        Assert.Equal(600,a.Median);
        Assert.Equal(20000,a.P90);
        Assert.Equal(.5,a.ShareBelow90);
        Assert.Equal(4825,a.Mean);
        trips.Add(5400,1);
        Assert.Equal(5400,trips.Read().Median);
        Assert.Equal(5400,trips.Read().P90);
        Assert.Equal(20000,trips.Read().P95);
    }

    [Fact]
    public void Shopping()
    {
        var city=new CityDocument(512,256) { Year=2020 };
        var session=new EditorSession(city);
        var homes=new BlockTemplate("home","Homes",256,256);
        homes.ApplyStats(new(0,1000,0,0,0,0,Dwellings:400,DwellingsBySize:new HomeMix(120,130,150)));
        var retail=new BlockTemplate("shop","Shops",256,256);
        retail.ApplyStats(new(0,0,500,0,0,500,CommercialFloorM2:10000));
        session.Library.Add(homes);
        session.Library.Add(retail);
        city.Placements.Add(new("home",0,0));
        city.Placements.Add(new("shop",256,0));
        city.Traffic.WorkplaceAttendancePercent=50;
        var turn=new TurnSnapshot(city,session.Library).Calculate(evolve:true,networkMode:NetworkMode.Spillback,fractional:true);
        Verify(turn);
        var b=turn.Behaviour!;
        Assert.True(b.ServedVisits>0);
        var price=turn.Plan.Congestion!;
        var times=price.Routes.Costs(price.Free,turn.Expectations.Shopping!,default,shopping:true);
        Assert.Equal((times.Out[0][1]+times.Back[0][1])*b.ServedVisits,b.ShopSecondsPerDay!.Value,1e-6);
        Assert.Equal(.5*turn.Review!.Filled*turn.Review.MeanSeconds!.Value,b.WorkSecondsPerDay,1e-6);
        Assert.Equal(new HomeMix(120,130,150),b.Housing.Built);
        Assert.Equal(turn.Census![0]!.Rents!.Fit,b.Housing.AffordableFits,1e-6);
        Assert.True(b.Housing.MeanAskAtFit>0);
        city.Traffic.ShoppingCarModePercent=0;
        var missing=new TurnSnapshot(city,session.Library).Calculate(evolve:true).Behaviour!;
        Assert.Null(missing.ShopSecondsPerDay);
        Assert.Null(missing.Trend[^1].DailySeconds);
    }

    internal static void Verify(EmploymentFeedback turn)
    {
        var b=Assert.IsType<BehaviourReport>(turn.Behaviour);
        var review=turn.Review!;
        Assert.Equal(review.Filled,b.Commute.Workers,1e-6);
        Assert.Equal(review.MeanSeconds!.Value,b.Commute.Mean!.Value,1e-6);
        Assert.Equal(review.ShareBelow90!.Value,b.Commute.ShareBelow90!.Value,1e-6);
        foreach (var group in new[] { b.Qualification,b.Income })
        {
            Assert.Equal(review.Filled,group.Sum(x=>x.Workers),1e-6);
            Assert.Equal(review.MeanSeconds.Value,group.Sum(x=>x.Workers*(x.Mean ?? 0))/review.Filled,1e-6);
        }
        for (int q=0;q<Levels.Count;q++)
            Assert.Equal(turn.Plan.Limited.BySkill!.Sum(s=>s.Employed[q]),b.Qualification[q].Workers,1e-6);
        var p=b.Parts!;
        Assert.True(p.Detour>=0 && p.Queues>=-1e-6 && p.Signals>=0);
        Assert.Equal(review.MeanSeconds.Value,p.FreeRoad+p.LocalAccess+p.Detour!.Value+p.Signals!.Value+p.Queues!.Value+
            p.Search+p.Walk+p.ParkingDrive,1e-6);
        Assert.Equal(turn.Plan.Shops!.Demand.Sum(),b.ServedVisits+b.UnservedVisits,1e-6);
        Assert.Equal(review.Filled/b.Workforce,b.Trend[^1].EmploymentRate!.Value,1e-6);
        Assert.Equal((b.WorkSecondsPerDay+b.ShopSecondsPerDay!.Value)/b.Residents,b.Trend[^1].DailySeconds!.Value,1e-6);
    }
}
