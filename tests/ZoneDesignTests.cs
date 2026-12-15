using Xunit;

namespace Megablock.Tests;

public class ZoneDesignTests
{
    private static ZoneDesign Capped(int floors, float coverage) =>
        new(BuildingUse.Residential, floors, coverage, 4, 120f);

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
        var design = new ZoneDesign(BuildingUse.Residential, 5, 1f, 4, 120f);
        var building = design.Building();

        Assert.Equal(120f, design.UsableAreaM2, 2);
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

        var crowded = design with { UsableAreaM2 = 240f };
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

        var empty = Capped(4, 0f).House();
        Assert.Equal(0f, empty.Footprint, 2);
        Assert.Equal(0f, empty.Free, 1);
    }

    [Fact]
    public void Dwelling_density_is_homes_per_square_kilometre_of_the_lot()
    {
        var design = new ZoneDesign(BuildingUse.Residential, 5, 0.6f, 8, 720f);
        Assert.Equal(8, design.Dwellings);
        Assert.Equal(design.LotWidthMeters * 48f, design.LotAreaM2);
        Assert.Equal(8f / design.LotAreaM2 * 1_000_000f, design.DwellingDensityPerKm2, 3);
        Assert.Equal(0f, (design with { Coverage = 0f }).DwellingDensityPerKm2);
    }

    [Fact]
    public void LinkedDesignAppliesCoverageAndDwellingDensityToLand()
    {
        var session = new EditorSession(new CityDocument(32, 32));
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        session.AdoptLoaded(block, select: true);
        var design = ZoneDesign.Residential();
        session.UseBlockZone(new SavedZone("homes", "Homes", design));
        Assert.True(session.TryFillZone(4f, 4f));
        var filled = Assert.Single(block.FilledZones());
        Assert.Equal("homes", filled.ZoneId);
        Assert.Equal(filled.RealAreaM2 * design.DwellingsPerSquareMeter, block.Stats.Dwellings, 3);
        Assert.Equal(filled.RealAreaM2 * design.Coverage * design.MaxFloors, block.Stats.FloorAreaM2, 3);
        Assert.Equal(0, block.Stats.UnspecifiedLandM2);
    }

    [Fact]
    public void ChangingLinkedDesignUpdatesPhysicalTotals()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        library.Add(block);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 1, "center");
        var office = new ZoneDesign(BuildingUse.Office, 10, 0.6f, 0, 720f);
        Assert.True(library.UpdateZones([new SavedZone("center", "Office", office)]));
        TemplateMath.Recompute(block, library);
        var fill = Assert.Single(block.FilledZones());
        Assert.Equal(BuildingUse.Office, fill.Use);
        Assert.Equal(10, fill.Floors);
        Assert.Equal(fill.RealAreaM2 * office.Coverage * 10, block.Stats.FloorAreaM2, 3);
        Assert.Equal(0, block.Stats.Dwellings);
        Assert.Equal(0, office.DwellingDensityPerKm2);
        Assert.True(library.UpdateZones([]));
        TemplateMath.Recompute(block, library);
        Assert.Equal(fill.RealAreaM2, block.Stats.UnspecifiedLandM2);
        Assert.Equal(0, block.Stats.FloorAreaM2);
    }

    [Fact]
    public void UnlinkedLandDoesNotInheritAnUnrelatedDesign()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("zoning", "Zoning", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 5);
        library.Add(block);
        library.UpdateZones([new SavedZone("similar", "Similar", ZoneDesign.Residential())]);
        TemplateMath.Recompute(block, library);
        var fill = Assert.Single(block.FilledZones());
        Assert.Null(fill.ZoneId);
        Assert.Equal(fill.RealAreaM2, block.Stats.UnspecifiedLandM2);
        Assert.Equal(0, block.Stats.Dwellings);
    }
}
