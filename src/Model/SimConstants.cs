namespace Megablock;

/// <summary>
/// Physical constants for the statistical city. People are floor area, not agents.
/// </summary>
public static class SimConstants
{
    public const float CellSizeMeters = 3f;
    public const float LaneThicknessMeters = 3f;
    public const float TwoLaneThicknessMeters = 6f;
    public const float SquareMetersPerResident = 30f;
    public const float SquareMetersPerJob = 20f;
    public const float RoadVehiclesPerHourPerCell = 800f;
    /// <summary>Zoneable cells past the road, after its half-width is rounded up to a whole cell.</summary>
    public const int ZoningDepth = 16;
    public const int MinTemplateSize = 128;
    public const int MaxTemplateSize = 512;
    public const int DefaultTemplateSize = MinTemplateSize;
    public const int DefaultCitySize = 1024;
    public const int MaxCitySize = 2048;
    public const int DocumentVersion = 1;
    public const int MaxBuildingFloors = 40;
}
