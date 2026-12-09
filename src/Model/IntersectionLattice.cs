namespace Megablock;

/// <summary>
/// Intersection corners and the links between them, on the city cell grid.
/// Arrays stay zero until a flow solve writes them. Nothing here is a vehicle.
/// Density, production, and attraction: index = cornerY * CornerWidth + cornerX.
/// FlowX (east of a corner): index = cornerY * CellWidth + x, x in [0, CellWidth).
/// FlowY (south of a corner): index = y * CornerWidth + cornerX, y in [0, CellHeight).
/// </summary>
public sealed class IntersectionLattice
{
    public IntersectionLattice(int cellWidth, int cellHeight)
    {
        if (cellWidth < 1 || cellHeight < 1)
            throw new ArgumentOutOfRangeException(nameof(cellWidth));

        CellWidth = cellWidth;
        CellHeight = cellHeight;
        // A full cell lattice for the regional map is tens of gigabytes. Flows stay idle until a solve needs them.
        if ((long)cellWidth * cellHeight > 2048L * 2048L)
        {
            Density = [];
            Production = [];
            Attraction = [];
            FlowX = [];
            FlowY = [];
            return;
        }

        Density = new float[CornerWidth * CornerHeight];
        Production = new float[CornerWidth * CornerHeight];
        Attraction = new float[CornerWidth * CornerHeight];
        FlowX = new float[CellWidth * CornerHeight];
        FlowY = new float[CornerWidth * CellHeight];
    }

    public int CellWidth { get; }
    public int CellHeight { get; }
    public int CornerWidth => CellWidth + 1;
    public int CornerHeight => CellHeight + 1;

    public float[] Density { get; }
    public float[] Production { get; }
    public float[] Attraction { get; }
    public float[] FlowX { get; }
    public float[] FlowY { get; }

    public int DensityIndex(int cornerX, int cornerY) => cornerY * CornerWidth + cornerX;

    public int FlowXIndex(int x, int cornerY) => cornerY * CellWidth + x;

    public int FlowYIndex(int cornerX, int y) => y * CornerWidth + cornerX;
}
