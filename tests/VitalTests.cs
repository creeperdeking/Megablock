using Xunit;

namespace Megablock.Tests;

public class VitalTests
{
    // project(100000) in tools/age-pyramid/src/simulate.ts. Add frames y
    // and y+1, then scale by 100000 / population alive at the start of y.
    [Theory]
    [InlineData(1860,7812.602479643112,5801.1516107031475)]
    [InlineData(1918,5019.55184951625,3295.107356669314)]
    [InlineData(1960,4665.533194896195,1991.7394054705208)]
    [InlineData(2020,2064.882423333495,2360.016502318194)]
    public void Reference(int year,double births,double deaths)
    {
        var next=PopulationStructure.Advance(PopulationStructure.Seed(year)!,year+2,100000,out var change);
        Assert.Equal(births,change.Births,7);
        Assert.Equal(deaths,change.Deaths,7);
        var expected=PopulationStructure.Seed(year+2)!;
        for (int i=0;i<2*PopulationProfile.Ages;i++)
            Assert.Equal(expected.Shares.Span[i],next.Shares.Span[i],10);
    }

    [Fact]
    public void Cohorts()
    {
        var men=MigrationTests.Age(1960,25);
        var women=MigrationTests.Age(1960,PopulationProfile.Ages+25);
        PopulationStructure.Advance(men,1962,1000,out var male);
        var next=PopulationStructure.Advance(women,1962,1000,out var female);
        Assert.Equal(0,male.Births);
        Assert.True(female.Births>0);
        Assert.True(next.Share(0,2)*(1000+female.Net)<female.Births);
        var oldest=PopulationStructure.Advance(MigrationTests.Age(1960,100),1962,1000,out var old);
        Assert.True(old.Deaths>male.Deaths && old.Deaths<1000);
        Assert.Equal(1,oldest.Share(100,101),10);
        var mid=PopulationStructure.Advance(women,1961,1000,out var first);
        PopulationStructure.Advance(mid,1962,1000+first.Net,out var second);
        Assert.Equal(female.Births,first.Births+second.Births,7);
        Assert.Equal(female.Deaths,first.Deaths+second.Deaths,7);
    }
}
