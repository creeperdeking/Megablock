namespace Megablock;

/// <summary>A city block located by its top-left cell.</summary>
public sealed record Placement(int X, int Y)
{
    public BlockZoning? Zoning { get; init; }
    public SourceCounts? Source { get; init; }
}
