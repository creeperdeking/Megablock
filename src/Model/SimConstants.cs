namespace Megablock;

/// <summary>
/// Physical constants for the statistical city. People are floor area, not agents.
/// </summary>
public static class SimConstants
{
    public const float CellSizeMeters = 3f;
    /// <summary>Metres between the points where a block road may meet the outside. 96 / 3 m = 32 cells.</summary>
    public const int ExternalConnectionMeters = 96;
    /// <summary>Cells on one side of a block. 256 × 3 m = 768 m, which is one terrain pixel.</summary>
    public const int BlockCells = 256;
    /// <summary>Cells between infrastructure points. Half a block, so the network grid is twice as fine as the block grid.</summary>
    public const int InfrastructureCells = BlockCells / 2;
    /// <summary>Blocks along one side of the regional map, one per terrain pixel.</summary>
    public const int MapBlocks = 256;
    public const float LaneThicknessMeters = 3f;
    public const float TwoLaneThicknessMeters = 6f;
    public const float SquareMetersPerResident = 30f;
    public const float SquareMetersPerJob = 20f;
    public const float RoadVehiclesPerHourPerCell = 800f;
    /// <summary>Zoneable cells past the road, after its half-width is rounded up to a whole cell.</summary>
    public const int ZoningDepth = 16;
    public const int MinTemplateSize = 128;
    public const int MaxTemplateSize = 512;
    public const int DefaultTemplateSize = BlockCells;
    public const int DefaultCitySize = MapBlocks * BlockCells;
    public const int MaxCitySize = DefaultCitySize;
    public const int DocumentVersion = 1;
    public const int MaxBuildingFloors = 40;
}
