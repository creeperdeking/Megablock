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
        var design = new ZoneDesign(BuildingUse.Residential, 5, 18f, 1f, 3f, 3f, 3f, 4, 2f, 15f, GarageM2: 0f);
        var building = design.Building();

        Assert.Equal(120f, design.RequestedFloorAreaMeters, 2);
        Assert.Equal(12f, building.Width, 2);
        Assert.Equal(DepthFor(24f, 12f), building.Depth, 2);
        Assert.Equal(5, building.Floors);
        Assert.Equal(120f, ZoneDesign.InhabitableFloor(building.Width, building.Depth, building.Floors), 1);
        Assert.True(building.Width * building.Depth > 24f);
        Assert.Equal(5f * 2.8f, building.Height, 2);

        var fewerFloors = design with { MaxFloors = 2 };
        var lower = fewerFloors.Building();
        Assert.Equal(12f, lower.Width, 2);
        Assert.Equal(DepthFor(60f, 12f), lower.Depth, 2);

        var crowded = design with { PeoplePerHousehold = 4f };
        Assert.Equal(12f, crowded.Building().Width, 2);
        Assert.Equal(DepthFor(48f, 12f), crowded.Building().Depth, 2);
    }

    private static float DepthFor(float netPerFloor, float width)
    {
        var walls = 2f * ZoneDesign.WallThicknessMeters;
        var interior = netPerFloor / (1f - ZoneDesign.UninhabitableShare);
        return interior / (width - walls) + walls;
    }

    [Fact]
    public void The_house_reports_its_lot_footprint_floor_yard_and_walls()
    {
        var design = ZoneDesign.Residential();
        var house = design.House();

        var building = design.Building();
        var inside = (building.Width - 0.6f) * (building.Depth - 0.6f);
        Assert.Equal(18f * 48f, design.LotAreaM2, 1);
        Assert.Equal(building.Width * building.Depth, house.Footprint, 1);
        Assert.Equal(inside * 0.85f * building.Floors - design.GarageM2, house.Floor, 1);
        Assert.Equal(720f, house.Floor, 1);
        Assert.Equal(design.LotAreaM2 - house.Footprint, house.Free, 1);
        Assert.Equal(2f * (building.Width + building.Depth) * building.Height, house.Wall, 1);

        var bill = design.Cost();
        var gross = house.Footprint * building.Floors;
        Assert.Equal(gross, bill.GrossFloorArea, 1);
        Assert.Equal(gross * 2.8f * 220f, bill.Materials, 0);
        Assert.Equal(gross * 12.44f * 50f, bill.Labor, 0);
        Assert.Equal(bill.Materials + bill.Labor, bill.Building, 0);
        Assert.Equal(bill.Building * 0.15f, bill.Additional, 0);
        Assert.Equal(864f * 690f, bill.Land, 0);
        Assert.Equal(bill.Building + bill.Additional + bill.Land, bill.Total, 0);
        Assert.Equal(bill.Total * 0.25f, bill.DownPayment, 0);
        Assert.Equal(bill.Total - bill.DownPayment, bill.Loan, 0);
        Assert.Equal(bill.MonthlyPayment * 12f, bill.AnnualPayment, 0);
        Assert.Equal(bill.AnnualPayment / MathF.Pow(1.03f, 30), bill.RealAnnualPayment, 0);
        Assert.Equal(bill.AnnualPayment / 80_000f, bill.DebtToIncome, 4);

        var box = new ZoneDesign(BuildingUse.Residential, 1, 10f, 1f, 0f, 0f, 0f, 1, 1f, 1_000_000f, LotDepthMeters: 8f, GarageM2: 0f);
        var filled = box.House();
        Assert.Equal((10f - 0.6f) * (8f - 0.6f) * 0.85f, filled.Floor, 2);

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

    [Fact]
    public void The_garage_is_taken_out_of_the_livable_floor()
    {
        var rooms = new ZoneDesign(BuildingUse.Residential, 5, 18f, 1f, 3f, 3f, 3f, 4, 2f, 15f, GarageM2: 0f);
        var withGarage = rooms with { GarageM2 = 50f };

        Assert.Equal(50f, ZoneDesign.Residential().GarageM2);
        Assert.Equal(10.13f, ZoneDesign.Residential().MortgagePercent, 3);
        Assert.Equal(3f, ZoneDesign.Residential().InflationPercent, 3);
        Assert.Equal(120f, withGarage.House().Floor, 1);
        Assert.True(withGarage.House().Footprint > rooms.House().Footprint);
        var building = withGarage.Building();
        Assert.Equal(
            ZoneDesign.InhabitableFloor(building.Width, building.Depth, building.Floors) - 50f,
            withGarage.House().Floor,
            1);

        var tight = new ZoneDesign(BuildingUse.Residential, 1, 10f, 1f, 0f, 0f, 0f, 1, 1f, 10f, LotDepthMeters: 8f, GarageM2: 1_000_000f);
        Assert.Equal(0f, tight.House().Floor, 2);
    }

    [Fact]
    public void Property_cost_uses_enclosed_volume_and_a_nominal_mortgage()
    {
        var design = new ZoneDesign(
            BuildingUse.Residential, 1, 10f, 1f, 0f, 0f, 0f, 1, 1f, 1_000_000f,
            LotDepthMeters: 10f, GarageM2: 0f);
        var bill = design.Cost();

        Assert.Equal(100f, bill.GrossFloorArea, 1);
        Assert.Equal(100f * 2.8f * 220f, bill.Materials, 0);
        Assert.Equal(100f * 12.44f * 50f, bill.Labor, 0);
        Assert.Equal(bill.Building * 0.15f, bill.Additional, 0);
        Assert.Equal(100f * 690f, bill.Land, 0);
        Assert.Equal(bill.Building + bill.Additional + bill.Land, bill.Total, 0);

        var monthly = ZoneDesign.MonthlyMortgage(bill.Loan, 10.13f, 30);
        Assert.Equal(monthly, bill.MonthlyPayment, 2);
        var free = design with { MortgagePercent = 0f };
        Assert.Equal(free.Cost().Loan / 360f, free.Cost().MonthlyPayment, 0);

        var bare = new ZoneDesign(BuildingUse.Residential, 4, 10f, 0.5f, 6f, 6f, 6f).Cost();
        Assert.Equal(0f, bare.GrossFloorArea, 2);
        Assert.Equal(0f, bare.Building, 2);
        Assert.Equal(10f * 48f * 690f, bare.Land, 0);
        Assert.Equal(bare.Land, bare.Total, 0);
    }

    [Fact]
    public void Population_density_is_people_per_square_kilometre_of_the_lot()
    {
        var design = new ZoneDesign(BuildingUse.Residential, 5, 18f, 0.6f, 3f, 3f, 3f, 8, 2.5f, 36f, LotDepthMeters: 30f);
        Assert.Equal(20f, design.Population);
        Assert.Equal(18f * 30f, design.LotAreaM2);
        Assert.Equal(20f / (18f * 30f) * 1_000_000f, design.PopulationDensityPerKm2, 3);
        Assert.Equal(0f, (design with { LotWidthMeters = 0f }).PopulationDensityPerKm2);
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
        new(BuildingUse.Residential, 1, 15f, 0.6f, 3f, 4.5f, 1.5f, 1, 3f, 53f, 1f, 38f);
}
