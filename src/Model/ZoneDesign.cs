namespace Megablock;

/// <summary>
/// A residential lot beside a road, at most 48 m deep. Living space is livable floor
/// area: the external walls (30 cm) come off the footprint, 15% of the inside is left
/// out, and the garage is subtracted. The box grows, on the maximum number of floors,
/// until that livable area is met. Setbacks and parcel coverage limit the footprint.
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
    float HouseholdIncome = 80_000f,
    float ConstructionDollarsPerHour = 50f,
    float MaterialDollarsPerCubicMeter = 220f,
    float LandDollarsPerSquareMeter = 690f,
    float LaborHoursPerSquareMeter = 12.44f,
    float AdditionalPercent = 15f,
    float DownPaymentPercent = 25f,
    float MortgagePercent = 10.13f,
    float InflationPercent = 3f,
    float GarageM2 = 50f)
{
    public const float ParcelDepthMeters = 48f;
    public const float FloorHeightMeters = 2.8f;
    public const float WallThicknessMeters = 0.3f;
    public const float UninhabitableShare = 0.15f;
    public const int MortgageYears = 30;

    public static ZoneDesign Residential() => new(BuildingUse.Residential, 5, 18f, 0.6f, 3f, 3f, 3f, 8, 2.5f, 36f, 1f, ParcelDepthMeters);

    public float ParkingSpaces => Math.Max(Households, 0) * MathF.Max(ParkingPerHousehold, 0f);

    public float DepthMeters => Math.Clamp(LotDepthMeters, 0f, ParcelDepthMeters);

    public float LotAreaM2 => MathF.Max(LotWidthMeters, 0f) * DepthMeters;

    public float Population => Math.Max(Households, 0) * MathF.Max(PeoplePerHousehold, 0f);

    /// <summary>
    /// People per square metre of lot. The road drawn in front of the lot is not part of this area.
    /// </summary>
    public float PeoplePerSquareMeter => LotAreaM2 <= 0f ? 0f : Population / LotAreaM2;

    /// <summary>
    /// People per square kilometre on the lot. The road drawn in front of the lot is not part of this area.
    /// </summary>
    public float PopulationDensityPerKm2 => PeoplePerSquareMeter * 1_000_000f;

    /// <summary>
    /// Footprint, livable floor area, the yard around the house, and the outside wall of the box.
    /// </summary>
    public (float Footprint, float Floor, float Free, float Wall) House()
    {
        var building = Building();
        var lot = LotAreaM2;
        if (!building.HasBuilding)
            return (0f, 0f, lot, 0f);
        var footprint = building.Width * building.Depth;
        var garage = MathF.Max(GarageM2, 0f);
        var floor = MathF.Max(0f, InhabitableFloor(building.Width, building.Depth, building.Floors) - garage);
        var free = MathF.Max(0f, lot - footprint);
        var wall = 2f * (building.Width + building.Depth) * building.Height;
        return (footprint, floor, free, wall);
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
    /// Property cost from the enclosed volume, then a nominal 30-year mortgage.
    /// Gross floor area is the footprint times the floors. Inflation is applied
    /// after the payment, not inside the interest rate.
    /// </summary>
    public HouseCost Cost()
    {
        var house = House();
        var building = Building();
        var gross = building.HasBuilding ? house.Footprint * building.Floors : 0f;
        var materialRate = MathF.Max(MaterialDollarsPerCubicMeter, 0f);
        var laborRate = MathF.Max(ConstructionDollarsPerHour, 0f);
        var hoursPerMeter = MathF.Max(LaborHoursPerSquareMeter, 0f);
        var landRate = MathF.Max(LandDollarsPerSquareMeter, 0f);
        var extra = MathF.Max(AdditionalPercent, 0f) / 100f;
        var downShare = Math.Clamp(DownPaymentPercent, 0f, 100f) / 100f;
        var materials = gross * FloorHeightMeters * materialRate;
        var labor = gross * hoursPerMeter * laborRate;
        var buildingCost = materials + labor;
        var additional = buildingCost * extra;
        var land = LotAreaM2 * landRate;
        var total = buildingCost + additional + land;
        var down = total * downShare;
        var loan = total - down;
        var monthly = MonthlyMortgage(loan, MathF.Max(MortgagePercent, 0f), MortgageYears);
        var annual = monthly * 12f;
        var inflation = MathF.Max(InflationPercent, 0f) / 100.0;
        var real = annual / Math.Pow(1.0 + inflation, MortgageYears);
        var income = MathF.Max(HouseholdIncome, 0f);
        var ratio = income > 0f ? annual / income : 0f;
        return new HouseCost(
            LotAreaM2,
            gross,
            materials,
            labor,
            buildingCost,
            additional,
            land,
            down,
            loan,
            monthly,
            annual,
            (float)real,
            ratio);
    }

    /// <summary>
    /// Level payment on a fully amortizing loan. A zero rate splits the principal evenly.
    /// </summary>
    public static float MonthlyMortgage(float principal, float annualPercent, int years)
    {
        var payments = 12 * Math.Max(years, 0);
        if (principal <= 0f || payments == 0)
            return 0f;
        var monthly = annualPercent / 100.0 / 12.0;
        if (monthly <= 0)
            return (float)(principal / payments);
        var discount = Math.Pow(1.0 + monthly, -payments);
        return (float)(principal * monthly / (1.0 - discount));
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
        var walls = 2f * WallThicknessMeters;
        var livedIn = 1f - UninhabitableShare;
        var perFloor = (RequestedFloorAreaMeters + MathF.Max(GarageM2, 0f)) / floors;
        var interior = livedIn > 0f ? perFloor / livedIn : perFloor;
        var maxGross = coverage * lot * depth;
        if (innerWidth < walls + 0.05f || innerDepth < walls + 0.05f || interior < 0.05f || maxGross < 0.05f)
            return new ZoneBuilding(false, 0f, 0f, 0f, 0f, floors);

        var width = innerWidth;
        var buildingDepth = interior / (innerWidth - walls) + walls;
        if (buildingDepth > innerDepth)
        {
            buildingDepth = innerDepth;
            width = interior / (innerDepth - walls) + walls;
            if (width > innerWidth)
                width = innerWidth;
        }

        if (width * buildingDepth > maxGross)
        {
            width = innerWidth;
            buildingDepth = maxGross / width;
            if (buildingDepth > innerDepth)
            {
                buildingDepth = innerDepth;
                width = MathF.Min(innerWidth, maxGross / buildingDepth);
            }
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

/// <summary>The bill for one house, from enclosed volume through the mortgage.</summary>
public readonly record struct HouseCost(
    float LotArea,
    float GrossFloorArea,
    float Materials,
    float Labor,
    float Building,
    float Additional,
    float Land,
    float DownPayment,
    float Loan,
    float MonthlyPayment,
    float AnnualPayment,
    float RealAnnualPayment,
    float DebtToIncome)
{
    public float Total => Building + Additional + Land;
}

/// <summary>
/// The building rectangle. X and Y are metres from the left and from the road.
/// </summary>
public readonly record struct ZoneBuilding(bool HasBuilding, float X, float Y, float Width, float Depth, int Floors)
{
    public float Height => Floors * ZoneDesign.FloorHeightMeters;
}
