namespace Megablock;

/// <summary>
/// The city is a grid of placed templates, plus an idle intersection lattice.
/// </summary>
public sealed class CityDocument
{
    public CityDocument(int width, int height)
    {
        if (width < 1 || height < 1 || width > SimConstants.MaxCitySize || height > SimConstants.MaxCitySize)
            throw new ArgumentOutOfRangeException(nameof(width), "City size is out of range.");

        Width = width;
        Height = height;
        Lattice = new IntersectionLattice(width, height);
    }

    public int Width { get; }
    public int Height { get; }
    public List<Placement> Placements { get; } = new();
    public IntersectionLattice Lattice { get; }

    public TemplateStats SumPlacements(TemplateLibrary library)
    {
        var sum = TemplateStats.Zero;
        foreach (var placement in Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template != null)
                sum += template.Stats;
        }

        return sum;
    }
}
