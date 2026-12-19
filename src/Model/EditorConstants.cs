namespace Megablock;

/// <summary>
/// Grid dimensions and limits for the city editor.
/// </summary>
public static class EditorConstants
{
    public const float CellSizeMeters = 3f;
    /// <summary>Cells on one side of a block. 256 × 3 m = 768 m, which is one terrain pixel.</summary>
    public const int BlockCells = 256;
    /// <summary>Cells between infrastructure points. Half a block, so the network grid is twice as fine as the block grid.</summary>
    public const int InfrastructureCells = BlockCells / 2;
    /// <summary>Blocks along one side of the regional map, one per terrain pixel.</summary>
    public const int MapBlocks = 256;
    public const int DefaultCitySize = MapBlocks * BlockCells;
    public const int MaxCitySize = DefaultCitySize;
}
