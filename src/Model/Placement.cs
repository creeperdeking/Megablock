namespace Megablock;

/// <summary>
/// A reference to a template, placed by its top-left cell. The child is not copied.
/// </summary>
public sealed record Placement(string TemplateId, int X, int Y, int Symmetry = 0)
{
    // Template children are design references. Only city copies have stocks.
    public BlockStock? Stock { get; init; }
}
