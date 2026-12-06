namespace Megablock;

/// <summary>
/// A residential lot beside a road, at most 48 m deep. The building's floor area is the
/// living space of each person, stacked on the maximum number of floors.
/// Setbacks and parcel coverage are the largest footprint allowed.
/// </summary>
public readonly record struct ZoneDesign(
    BuildingUse Use,
    int MaxFloors,
    float LotWidthMeters,
    float Coverage,
    float FrontSetbackMeters,
    float BackSetbackMeters,
    float SideSetbackMeters,
    int Households = 8,
    float PeoplePerHousehold = 2.5f,
    float LivingSpacePerPersonM2 = 36f,
    float ParkingPerHousehold = 1f,
    float LotDepthMeters = 48f,
    float HouseholdWealth = 80_000f,
    float ConstructionDollarsPerHour = 45f,
    float MaterialDollarsPerCubicMeter = 120f,
    float LandDollarsPerSquareMeter = 250f,
    float ElectricityCentsPerKwh = 18f,
    float TransportDollarsPerTon = 30f)
{
    public const float ParcelDepthMeters = 48f;
    public const float FloorHeightMeters = 2.8f;

    public static ZoneDesign Residential() => new(BuildingUse.Residential, 5, 18f, 0.6f, 3f, 3f, 3f, 8, 2.5f, 36f, 1f, ParcelDepthMeters);

    public float ParkingSpaces => Math.Max(Households, 0) * MathF.Max(ParkingPerHousehold, 0f);

    public float DepthMeters => Math.Clamp(LotDepthMeters, 0f, ParcelDepthMeters);

    public float LotAreaM2 => MathF.Max(LotWidthMeters, 0f) * DepthMeters;

    /// <summary>
    /// Footprint, floor area, the yard around the house, and the outside wall of the box.
    /// </summary>
    public (float Footprint, float Floor, float Free, float Wall) House()
    {
        var building = Building();
        var lot = LotAreaM2;
        if (!building.HasBuilding)
            return (0f, 0f, lot, 0f);
        var footprint = building.Width * building.Depth;
        var floor = footprint * building.Floors;
        var free = MathF.Max(0f, lot - footprint);
        var wall = 2f * (building.Width + building.Depth) * building.Height;
        return (footprint, floor, free, wall);
    }

    /// <summary>
    /// Floor area the households need, from the living space of each person.
    /// </summary>
    public float RequestedFloorAreaMeters
    {
        get
        {
            var households = Math.Max(Households, 0);
            var people = MathF.Max(PeoplePerHousehold, 0f);
            var living = MathF.Max(LivingSpacePerPersonM2, 0f);
            return households * people * living;
        }
    }

    public ZoneBuilding Building()
    {
        var lot = MathF.Max(LotWidthMeters, 0f);
        var depth = DepthMeters;
        var front = MathF.Max(FrontSetbackMeters, 0f);
        var back = MathF.Max(BackSetbackMeters, 0f);
        var side = MathF.Max(SideSetbackMeters, 0f);
        var coverage = Math.Clamp(Coverage, 0f, 1f);
        var floors = Math.Clamp(MaxFloors, 1, SimConstants.MaxBuildingFloors);
        var innerWidth = lot - 2f * side;
        var innerDepth = depth - front - back;
        var requested = RequestedFloorAreaMeters / floors;
        var area = MathF.Min(requested, coverage * lot * depth);
        if (innerWidth < 0.05f || innerDepth < 0.05f || area < 0.05f)
            return new ZoneBuilding(false, 0f, 0f, 0f, 0f, floors);

        var width = innerWidth;
        var buildingDepth = area / width;
        if (buildingDepth > innerDepth)
        {
            buildingDepth = innerDepth;
            width = MathF.Min(innerWidth, area / buildingDepth);
        }

        return new ZoneBuilding(
            true,
            side + (innerWidth - width) * 0.5f,
            front + (innerDepth - buildingDepth) * 0.5f,
            width,
            buildingDepth,
            floors);
    }
}

/// <summary>
/// The building rectangle. X and Y are metres from the left and from the road.
/// </summary>
public readonly record struct ZoneBuilding(bool HasBuilding, float X, float Y, float Width, float Depth, int Floors)
{
    public float Height => Floors * ZoneDesign.FloorHeightMeters;
}
