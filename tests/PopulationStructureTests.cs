using Xunit;

namespace Megablock.Tests;

public class PopulationStructureTests
{
    [Fact]
    public void A_year_spreads_the_city_across_the_age_bands()
    {
        const long people = 1_000_000;
        Assert.True(PopulationStructure.TryForYear(1866, people, out var cohorts));
        Assert.Equal(7, cohorts.Length);
        Assert.Equal(people, cohorts.Sum(cohort => cohort.Total));
        Assert.Contains(cohorts, cohort => cohort.Range == "0–7");
        Assert.Contains(cohorts, cohort => cohort.Range == "86+");
    }

    [Fact]
    public void Eighteen_sixty_is_younger_than_twenty_sixty()
    {
        Assert.True(PopulationStructure.TryForYear(1860, 1_000_000, out var young));
        Assert.True(PopulationStructure.TryForYear(2060, 1_000_000, out var old));

        var youngChildren = Share(young, "0–7") + Share(young, "8–12");
        var oldChildren = Share(old, "0–7") + Share(old, "8–12");
        var youngElders = Share(young, "66–85") + Share(young, "86+");
        var oldElders = Share(old, "66–85") + Share(old, "86+");

        Assert.True(youngChildren > oldChildren);
        Assert.True(oldElders > youngElders);
        Assert.True(youngChildren > youngElders);
        Assert.Equal(0.3481, youngChildren, 3);
        Assert.Equal(0.0869, oldChildren, 3);
        Assert.Equal(0.2993, oldElders, 3);
    }

    [Fact]
    public void An_empty_city_has_an_empty_pyramid()
    {
        Assert.True(PopulationStructure.TryForYear(2000, 0, out var cohorts));
        Assert.All(cohorts, cohort => Assert.Equal(0, cohort.Total));
    }

    [Fact]
    public void Years_outside_the_schedules_use_the_nearest_structure()
    {
        Assert.True(PopulationStructure.TryForYear(PopulationStructure.FirstYear, 10_000, out var first));
        Assert.True(PopulationStructure.TryForYear(1600, 10_000, out var before));
        Assert.True(PopulationStructure.TryForYear(PopulationStructure.LastYear, 10_000, out var last));
        Assert.True(PopulationStructure.TryForYear(2400, 10_000, out var after));
        Assert.Equal(first, before);
        Assert.Equal(last, after);
    }

    private static double Share(AgeCohort[] cohorts, string range)
    {
        var total = cohorts.Sum(cohort => cohort.Total);
        var band = cohorts.Single(cohort => cohort.Range == range);
        return band.Total / (double)total;
    }
}
