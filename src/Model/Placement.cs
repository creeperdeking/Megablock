namespace Megablock;

/// <summary>
/// A reference to a template, placed by its top-left cell. The child is not copied.
/// </summary>
public sealed record Placement(string TemplateId, int X, int Y, int Symmetry = 0)
{
    public SourceCounts? Source { get; init; }
}
