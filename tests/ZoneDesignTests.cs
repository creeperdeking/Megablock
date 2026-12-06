using Xunit;

namespace Megablock.Tests;

public class ZoneDesignTests
{
    private static ZoneDesign Capped(int floors, float width, float coverage, float front, float back, float side) =>
        new(BuildingUse.Residential, floors, width, coverage, front, back, side, 1, 2.5f, 1_000_000f);

    [Fact]
    public void The_building_stays_inside_the_setback_and_the_coverage()
    {
        var building = Capped(5, 24f, 0.4f, 3f, 3f, 3f).Building();

        Assert.True(building.HasBuilding);
        Assert.Equal(5, building.Floors);
        Assert.Equal(5f * ZoneDesign.FloorHeightMeters, building.Height);
        Assert.Equal(18f, building.Width, 2);
        Assert.Equal(25.6f, building.Depth, 2);
        Assert.True(building.X >= 3f - 0.01f);
        Assert.True(building.Y >= 3f - 0.01f);
        Assert.True(building.X + building.Width <= 24f - 3f + 0.01f);
        Assert.True(building.Y + building.Depth <= ZoneDesign.ParcelDepthMeters - 3f + 0.01f);
        Assert.True(building.Width * building.Depth <= 0.4f * 24f * ZoneDesign.ParcelDepthMeters + 0.05f);
    }

    [Fact]
    public void Full_coverage_and_no_setback_fills_the_parcel()
    {
        var building = Capped(1, 18f, 1f, 0f, 0f, 0f).Building();

        Assert.Equal(0f, building.X, 2);
        Assert.Equal(0f, building.Y, 2);
        Assert.Equal(18f, building.Width, 2);
        Assert.Equal(ZoneDesign.ParcelDepthMeters, building.Depth, 2);
    }

    [Fact]
    public void Coverage_cannot_cross_the_setback()
    {
        var building = Capped(4, 20f, 1f, 3f, 3f, 3f).Building();

        Assert.Equal(3f, building.X, 2);
        Assert.Equal(3f, building.Y, 2);
        Assert.Equal(14f, building.Width, 2);
        Assert.Equal(42f, building.Depth, 2);
    }

    [Fact]
    public void A_setback_that_swallows_the_lot_leaves_no_building()
    {
        var building = Capped(4, 10f, 0.5f, 6f, 6f, 6f).Building();

        Assert.False(building.HasBuilding);
    }

    [Fact]
    public void Front_back_and_side_setbacks_are_kept_apart()
    {
        var filled = Capped(4, 24f, 1f, 2f, 8f, 1f).Building();

        Assert.Equal(1f, filled.X, 2);
        Assert.Equal(2f, filled.Y, 2);
        Assert.Equal(22f, filled.Width, 2);
        Assert.Equal(38f, filled.Depth, 2);

        var shorter = Capped(4, 24f, 0.4f, 2f, 8f, 3f).Building();

        Assert.Equal(3f, shorter.X, 2);
        Assert.Equal(8.2f, shorter.Y, 2);
        Assert.Equal(18f, shorter.Width, 2);
        Assert.Equal(25.6f, shorter.Depth, 2);
        Assert.True(shorter.Y + shorter.Depth <= ZoneDesign.ParcelDepthMeters - 8f + 0.01f);
    }

    [Fact]
    public void Living_space_sets_the_footprint_on_the_maximum_number_of_floors()
    {
        var design = new ZoneDesign(BuildingUse.Residential, 5, 18f, 1f, 3f, 3f, 3f, 4, 2f, 15f);
        var building = design.Building();

        Assert.Equal(120f, design.RequestedFloorAreaMeters, 2);
        Assert.Equal(12f, building.Width, 2);
        Assert.Equal(2f, building.Depth, 2);
        Assert.Equal(5, building.Floors);
        Assert.Equal(24f, building.Width * building.Depth, 2);
        Assert.Equal(5f * 2.8f, building.Height, 2);

        var fewerFloors = design with { MaxFloors = 2 };
        var lower = fewerFloors.Building();
        Assert.Equal(12f, lower.Width, 2);
        Assert.Equal(5f, lower.Depth, 2);

        var crowded = design with { PeoplePerHousehold = 4f };
        Assert.Equal(12f, crowded.Building().Width, 2);
        Assert.Equal(4f, crowded.Building().Depth, 2);
    }

    [Fact]
    public void The_house_reports_its_lot_footprint_floor_yard_and_walls()
    {
        var design = ZoneDesign.Residential();
        var house = design.House();

        Assert.Equal(18f * 48f, design.LotAreaM2, 1);
        Assert.Equal(144f, house.Footprint, 1);
        Assert.Equal(720f, house.Floor, 1);
        Assert.Equal(720f, house.Free, 1);
        Assert.Equal(672f, house.Wall, 1);

        var empty = new ZoneDesign(BuildingUse.Residential, 4, 10f, 0.5f, 6f, 6f, 6f).House();
        Assert.Equal(0f, empty.Footprint, 2);
        Assert.Equal(0f, empty.Wall, 2);
        Assert.Equal(10f * 48f, empty.Free, 1);
    }

    [Fact]
    public void Lot_depth_cannot_pass_48_metres()
    {
        var building = new ZoneDesign(BuildingUse.Residential, 1, 18f, 1f, 0f, 0f, 0f, 1, 2.5f, 1_000_000f, 1f, 20f).Building();

        Assert.Equal(18f, building.Width, 2);
        Assert.Equal(20f, building.Depth, 2);
        var capped = new ZoneDesign(BuildingUse.Residential, 1, 18f, 1f, 0f, 0f, 0f, LotDepthMeters: 60f);
        Assert.Equal(48f, capped.DepthMeters, 2);
        Assert.Equal(18f * 48f, capped.LotAreaM2, 1);
    }
}
