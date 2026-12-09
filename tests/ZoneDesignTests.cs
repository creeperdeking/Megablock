using Xunit;

namespace Megablock.Tests;

public class ZoneDesignTests
{
    private static ZoneDesign Capped(int floors, float coverage) =>
        new(BuildingUse.Residential, floors, coverage, 4, 2f, 15f);

    [Fact]
    public void Coverage_sets_the_depth_and_the_land_sets_the_width()
    {
        var design = Capped(5, 0.4f);
        var building = design.Building();
        var depth = 0.4f * ZoneDesign.ParcelDepthMeters;

        Assert.True(building.HasBuilding);
        Assert.Equal(5, building.Floors);
        Assert.Equal(5f * ZoneDesign.FloorHeightMeters, building.Height);
        Assert.Equal(0f, building.X, 2);
        Assert.Equal(WidthFor(24f, 0.4f), building.Width, 2);
        Assert.Equal(building.Width, design.LotWidthMeters, 2);
        Assert.Equal(depth, building.Depth, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, design.DepthMeters, 2);
        Assert.Equal(design.LotWidthMeters * ZoneDesign.ParcelDepthMeters, design.LotAreaM2, 2);
        Assert.Equal((ZoneDesign.ParcelDepthMeters - depth) * 0.5f, building.Y, 2);
        Assert.Equal(0.4f, building.Width * building.Depth / design.LotAreaM2, 3);
    }

    [Fact]
    public void Full_coverage_fills_the_depth()
    {
        var building = Capped(1, 1f).Building();

        Assert.Equal(0f, building.X, 2);
        Assert.Equal(0f, building.Y, 2);
        Assert.Equal(WidthFor(120f, 1f), building.Width, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, building.Depth, 2);
    }

    [Fact]
    public void No_coverage_leaves_no_building()
    {
        var design = Capped(4, 0f);
        var building = design.Building();

        Assert.False(building.HasBuilding);
        Assert.Equal(0f, design.LotWidthMeters, 2);
        Assert.Equal(0f, design.LotAreaM2, 2);
    }

    [Fact]
    public void Living_space_sets_the_footprint_on_the_maximum_number_of_floors()
    {
        var design = new ZoneDesign(BuildingUse.Residential, 5, 1f, 4, 2f, 15f);
        var building = design.Building();

        Assert.Equal(120f, design.RequestedFloorAreaMeters, 2);
        Assert.Equal(WidthFor(24f, 1f), building.Width, 2);
        Assert.Equal(0f, building.X, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, building.Depth, 2);
        Assert.Equal(0f, building.Y, 2);
        Assert.Equal(5, building.Floors);
        Assert.Equal(120f, ZoneDesign.InhabitableFloor(building.Width, building.Depth, building.Floors), 1);
        Assert.Equal(5f * 2.8f, building.Height, 2);

        var fewerFloors = design with { MaxFloors = 2 };
        var lower = fewerFloors.Building();
        Assert.Equal(WidthFor(60f, 1f), lower.Width, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, lower.Depth, 2);

        var crowded = design with { PeoplePerHousehold = 4f };
        Assert.Equal(WidthFor(48f, 1f), crowded.Building().Width, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, crowded.Building().Depth, 2);
    }

    private static float WidthFor(float netPerFloor, float coverage)
    {
        var walls = 2f * ZoneDesign.WallThicknessMeters;
        var interior = netPerFloor / (1f - ZoneDesign.UninhabitableShare);
        var buildingDepth = coverage * ZoneDesign.ParcelDepthMeters;
        return interior / (buildingDepth - walls) + walls;
    }

    [Fact]
    public void The_house_reports_its_lot_footprint_floor_yard_and_walls()
    {
        var design = ZoneDesign.Residential();
        var house = design.House();

        var building = design.Building();
        Assert.Equal(design.LotWidthMeters * ZoneDesign.ParcelDepthMeters, design.LotAreaM2, 1);
        Assert.Equal(building.Width * building.Depth, house.Footprint, 1);
        Assert.Equal(design.LotAreaM2 - house.Footprint, house.Free, 1);
        Assert.Equal(48f, design.DepthMeters, 2);

        var empty = new ZoneDesign(BuildingUse.Residential, 4, 0f).House();
        Assert.Equal(0f, empty.Footprint, 2);
        Assert.Equal(0f, empty.Free, 1);
    }

    [Fact]
    public void Population_density_is_people_per_square_kilometre_of_the_lot()
    {
        var design = new ZoneDesign(BuildingUse.Residential, 5, 0.6f, 8, 2.5f, 36f);
        Assert.Equal(20f, design.Population);
        Assert.Equal(design.LotWidthMeters * 48f, design.LotAreaM2);
        Assert.Equal(20f / design.LotAreaM2 * 1_000_000f, design.PopulationDensityPerKm2, 3);
        Assert.Equal(0f, (design with { Coverage = 0f }).PopulationDensityPerKm2);
    }

    [Fact]
    public void Job_density_is_jobs_per_square_kilometre_of_the_lot()
    {
        var design = new ZoneDesign(BuildingUse.Office, 4, 0.6f, SquareMetersPerJob: 20f);
        var building = design.Building();
        var jobs = building.Width * building.Depth * building.Floors / 20f;
        Assert.Equal(jobs, design.Jobs, 3);
        Assert.Equal(jobs / design.LotAreaM2 * 1_000_000f, design.JobDensityPerKm2, 3);
        Assert.Equal(0f, (design with { Coverage = 0f }).JobDensityPerKm2);
    }

    [Fact]
    public void A_saved_zone_counts_its_households_across_the_filled_land()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        session.AdoptLoaded(block, select: true);
        var design = SingleFamily();
        session.UseBlockZone(new SavedZone("single", "Single family", design));
        Assert.True(session.TryFillZone(4f, 4f));

        var filled = Assert.Single(block.FilledZones());
        Assert.Equal("single", filled.ZoneId);
        Assert.Equal(filled.RealAreaM2 * design.PeoplePerSquareMeter, block.Stats.PopulationCapacity, 3);
        Assert.NotEqual(filled.RealAreaM2 / SimConstants.SquareMetersPerResident, block.Stats.PopulationCapacity, 1);
    }

    [Fact]
    public void A_job_zone_counts_its_job_density_across_the_filled_land()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        session.AdoptLoaded(block, select: true);
        var design = new ZoneDesign(BuildingUse.Office, 4, 0.6f, SquareMetersPerJob: 20f);
        session.UseBlockZone(new SavedZone("office", "Office", design));
        Assert.True(session.TryFillZone(4f, 4f));

        var filled = Assert.Single(block.FilledZones());
        Assert.Equal(design.JobsPerSquareMeter, filled.JobsPerSquareMeter);
        Assert.Equal(0f, filled.PeoplePerSquareMeter);
        Assert.Equal(0d, block.Stats.PopulationCapacity, 3);
        Assert.Equal(filled.RealAreaM2 * design.JobsPerSquareMeter, block.Stats.Jobs, 3);
        Assert.Equal(block.Stats.Jobs, block.Stats.OfficeJobs, 3);
        Assert.Equal(0d, block.Stats.CommercialJobs, 3);
        Assert.Equal(0d, block.Stats.ServicesJobs, 3);
        Assert.Equal(0d, block.Stats.IndustrialJobs, 3);
    }

    [Fact]
    public void An_old_job_fill_takes_the_saved_zone_density()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Industrial, 4, peoplePerSquareMeter: 0.01f);
        library.Add(block);
        var design = new ZoneDesign(BuildingUse.Industrial, 4, 0.6f, SquareMetersPerJob: 25f);

        Assert.True(ZonePopulation.Apply(library, new[] { new SavedZone("plant", "Plant", design) }));
        TemplateMath.Recompute(block, library);

        var filled = Assert.Single(block.FilledZones());
        Assert.Equal(0f, filled.PeoplePerSquareMeter);
        Assert.Equal(0d, block.Stats.PopulationCapacity, 3);
        Assert.Equal(filled.RealAreaM2 * design.JobsPerSquareMeter, block.Stats.Jobs, 3);
    }

    [Fact]
    public void An_old_fill_takes_the_only_saved_zone_with_the_same_use_and_floors()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 1);
        library.Add(block);
        var design = SingleFamily();

        Assert.True(ZonePopulation.Apply(library, new[] { new SavedZone("single", "Single family", design) }));
        TemplateMath.Recompute(block, library);

        var filled = Assert.Single(block.FilledZones());
        Assert.Equal("single", filled.ZoneId);
        Assert.Equal(filled.RealAreaM2 * design.PeoplePerSquareMeter, block.Stats.PopulationCapacity, 3);
    }

    [Fact]
    public void Two_saved_zones_with_the_same_floors_leave_an_old_fill_unchanged()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 1);
        library.Add(block);
        var zones = new[]
        {
            new SavedZone("single", "Single family", SingleFamily()),
            new SavedZone("other", "Other", SingleFamily()),
        };

        Assert.False(ZonePopulation.Apply(library, zones));
        TemplateMath.Recompute(block, library);

        var filled = Assert.Single(block.FilledZones());
        Assert.Null(filled.ZoneId);
        Assert.Equal(filled.RealAreaM2 / SimConstants.SquareMetersPerResident, block.Stats.PopulationCapacity, 3);
    }

    [Fact]
    public void A_zone_fill_without_a_saved_design_still_uses_floor_area()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 2);
        library.Add(block);
        TemplateMath.Recompute(block, library);

        var filled = Assert.Single(block.FilledZones());
        Assert.Equal(filled.RealAreaM2 * 2 / SimConstants.SquareMetersPerResident, block.Stats.PopulationCapacity, 3);
    }

    private static ZoneDesign SingleFamily() =>
        new(BuildingUse.Residential, 1, 0.6f, 1, 3f, 53f);
}
