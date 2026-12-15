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
}
