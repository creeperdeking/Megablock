using Xunit;

namespace Megablock.Tests;

public class PlacementDensityTests
{
    [Fact]
    public void BandsAndInventory()
    {
        var design=new TemplateStats(10000,250,80,0,40,40,Dwellings:100,DwellingsBySize:new(20,40,40),
            DesignParking:new(15,100,new(40,40,0,0,0),20),UsableFloorBySize:new(800,2400,4000));
        var regular=BlockStock.Full(design,2019);
        var capped=BlockStock.Full(design,2019,new(.5,.25));
        var previous=regular.SetShares(.5,1,.25,1);
        Assert.Equal(previous.BuiltBySize,capped.BuiltBySize);
        Assert.Equal(previous.FloorAt(design.UsableFloorBySize,.5),capped.FloorAt(design.UsableFloorBySize,1));
        Assert.Equal(design.Parking.Built(previous),design.Parking.Built(capped));
        Assert.Equal((.375,1d),previous.DevelopmentBands(design));
        Assert.Equal((.375,.375),capped.DevelopmentBands(design));
        var partial=capped.SetShares(.5,1,.25,1).Rezone(design);
        Assert.Equal((.15625,.375),partial.DevelopmentBands(design));
        Assert.Equal(25,partial.BuiltHomes);
        Assert.Equal(5,partial.BuiltJobs.Total);
        Assert.Equal((.25,.25),BlockStock.Full(design,2019,new(.5,0)).DevelopmentBands(design));
        Assert.Equal((0d,0d),BlockStock.Full(design,2019,new(0,0)).Rezone(design).DevelopmentBands(design));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new PlacementDensity(double.NaN,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>new PlacementDensity(1,1.1));
    }

    [Fact]
    public void CappedOpening()
    {
        var s=ReferenceCities.Start(2,1);
        for (int i=0;i<2;i++) ReferenceCities.Place(s,i,0,residents:120,offices:80,shops:20,homes:100);
        var p=s.City.Placements[0];
        var stats=s.Library.Find(p.TemplateId)!.Stats;
        s.City.Placements[0]=p with {Stock=BlockStock.Full(stats,2020,new(.5,.25)) with {Residents=120}};
        var warnings=new List<string>();
        var city=ProjectStore.ParseCity(ProjectStore.CityJson(s.City),warnings);
        Assert.Empty(warnings);
        city.Reconcile(s.Library);
        var capped=city.Placements[0].Stock!;
        Assert.Equal(s.City.Placements[0].Stock,capped);
        Assert.Equal(50,capped.BuiltHomes);
        Assert.Equal(25,capped.ZonedJobs.Total);
        Assert.Null(city.Placements[1].Stock!.Density);
        Assert.Equal(100,city.Placements[1].Stock!.ZonedHomes);
        var turn=new TurnSnapshot(city,s.Library).Calculate(evolve:true);
        Assert.True(turn.Fractional && turn.NetworkMode==NetworkMode.Spillback && turn.Parameters!.ShoppingFeedback);
        Assert.Equal(0,turn.Growth!.Total.HomesBuilt);
        Assert.Equal(0,turn.Growth.Changes[0].JobsBuilt);
    }
}
