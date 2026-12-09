namespace Megablock;

/// <summary>
/// A residential lot beside a road. The drawing is always 48 m deep. Parcel coverage
/// is the share of that lot the building covers, so the land required is the building
/// footprint divided by the coverage, and the width is that land divided by 48 m.
/// The building uses the full width and is centered along the depth. External walls
/// (30 cm) come off the footprint and 15% of the inside is left out.
/// </summary>
public readonly record struct ZoneDesign(
    BuildingUse Use,
    int MaxFloors,
    float Coverage,
    int Households = 8,
    float PeoplePerHousehold = 2.5f,
    float LivingSpacePerPersonM2 = 36f,
    float SquareMetersPerJob = SimConstants.SquareMetersPerJob)
{
    public const float ParcelDepthMeters = 48f;
    public const float FloorHeightMeters = 2.8f;
    public const float WallThicknessMeters = 0.3f;
    public const float UninhabitableShare = 0.15f;

    public static ZoneDesign Residential() => new(BuildingUse.Residential, 5, 0.6f, 8, 2.5f, 36f);

    public static ZoneDesign For(BuildingUse use) =>
        use is BuildingUse.None ? Residential() : Residential() with { Use = use };

    public float DepthMeters => ParcelDepthMeters;

    /// <summary>Lot width for a 48 m depth. Zero when the coverage leaves no building.</summary>
    public float LotWidthMeters => Building().Width;

    public float LotAreaM2 => LotWidthMeters * DepthMeters;

    public float Population => Math.Max(Households, 0) * MathF.Max(PeoplePerHousehold, 0f);

    /// <summary>
    /// People per square metre of lot. The road drawn in front of the lot is not part of this area.
    /// </summary>
    public bool CountsJobs =>
        Use is BuildingUse.Office or BuildingUse.Commercial or BuildingUse.Industrial or BuildingUse.Services;

    public float PeoplePerSquareMeter => CountsJobs || LotAreaM2 <= 0f ? 0f : Population / LotAreaM2;

    /// <summary>
    /// People per square kilometre on the lot. The road drawn in front of the lot is not part of this area.
    /// </summary>
    public float PopulationDensityPerKm2 => PeoplePerSquareMeter * 1_000_000f;

    /// <summary>Jobs the gross floor holds at the square metres allowed for each job.</summary>
    public float Jobs
    {
        get
        {
            var building = Building();
            if (!building.HasBuilding || SquareMetersPerJob <= 0f)
                return 0f;
            return building.Width * building.Depth * building.Floors / SquareMetersPerJob;
        }
    }

    /// <summary>Jobs per square kilometre of the lot.</summary>
    public float JobDensityPerKm2 => JobsPerSquareMeter * 1_000_000f;

    /// <summary>Jobs per square metre of the lot. Residential land has none.</summary>
    public float JobsPerSquareMeter
    {
        get
        {
            var building = Building();
            if (!CountsJobs || !building.HasBuilding || LotAreaM2 <= 0f || SquareMetersPerJob <= 0f)
                return 0f;
            return building.Width * building.Depth * building.Floors / SquareMetersPerJob / LotAreaM2;
        }
    }

    /// <summary>Footprint of the box, and the yard around it.</summary>
    public (float Footprint, float Free) House()
    {
        var building = Building();
        var lot = LotAreaM2;
        if (!building.HasBuilding)
            return (0f, lot);
        var footprint = building.Width * building.Depth;
        return (footprint, MathF.Max(0f, lot - footprint));
    }

    /// <summary>
    /// Floor area inside the external walls, less the share that is not lived in.
    /// </summary>
    public static float InhabitableFloor(float width, float depth, int floors)
    {
        var innerWidth = MathF.Max(0f, width - 2f * WallThicknessMeters);
        var innerDepth = MathF.Max(0f, depth - 2f * WallThicknessMeters);
        var livedIn = 1f - UninhabitableShare;
        return innerWidth * innerDepth * livedIn * Math.Max(floors, 0);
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
        var coverage = Math.Clamp(Coverage, 0f, 1f);
        var floors = Math.Clamp(MaxFloors, 1, SimConstants.MaxBuildingFloors);
        var walls = 2f * WallThicknessMeters;
        var buildingDepth = coverage * ParcelDepthMeters;
        var clearDepth = buildingDepth - walls;
        if (coverage <= 0f || clearDepth <= 0.05f || RequestedFloorAreaMeters <= 0f)
            return new ZoneBuilding(false, 0f, 0f, 0f, 0f, floors);

        var livedIn = 1f - UninhabitableShare;
        var interior = RequestedFloorAreaMeters / floors / (livedIn > 0f ? livedIn : 1f);
        var width = interior / clearDepth + walls;
        return new ZoneBuilding(true, 0f, (ParcelDepthMeters - buildingDepth) * 0.5f, width, buildingDepth, floors);
    }
}

/// <summary>
/// The building rectangle. X and Y are metres from the left and from the road.
/// </summary>
public readonly record struct ZoneBuilding(bool HasBuilding, float X, float Y, float Width, float Depth, int Floors)
{
    public float Height => Floors * ZoneDesign.FloorHeightMeters;
}
