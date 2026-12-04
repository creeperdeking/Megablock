namespace Megablock;

/// <summary>
/// Physical constants for the statistical city. People are floor area, not agents.
/// </summary>
public static class SimConstants
{
    public const float CellSizeMeters = 10f;
    public const float SquareMetersPerResident = 30f;
    public const float SquareMetersPerJob = 20f;
    public const float RoadVehiclesPerHourPerCell = 800f;
    public const int MaxTemplateSize = 64;
    public const int DefaultCitySize = 256;
    public const int MaxCitySize = 2048;
    public const int DocumentVersion = 1;
    public const int MaxBuildingFloors = 40;
}
