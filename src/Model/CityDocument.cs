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

    public const int StartYear = 1866;

    public int Width { get; }
    public int Height { get; }
    public int Year { get; set; } = StartYear;
    public List<Placement> Placements { get; } = new();
    public List<CityZone> Zones { get; } = new();
    public InfrastructureNetwork Infrastructure { get; } = new();
    public List<HighwayJunction> HighwayJunctions { get; } = new();
    public List<HydroPlant> HydroPlants { get; } = new();
    public List<HydroVertex> HydroConduits { get; } = new();
    public HalfBlockAltitudes? HalfBlockAltitudes { get; set; }
    public TrafficSettings Traffic { get; } = new();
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
