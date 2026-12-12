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
    public Displacement Displaced { get; internal set; }
    public TravelExpectations? Expectations { get; internal set; }
    public TurnSummary? LastTurn { get; internal set; }

    public void Reconcile(TemplateLibrary library)
    {
        var ids = new HashSet<Guid>();
        for (int i = 0; i < Placements.Count; i++)
        {
            var p = Placements[i];
            if (library.Find(p.TemplateId) is not { } template) continue;
            var old = p.Stock;
            var stock = old?.Rezone(template.Stats) ?? BlockStock.Full(template.Stats, Year);
            if (stock.Id == Guid.Empty || !ids.Add(stock.Id))
            {
                stock = stock with { Id = Guid.NewGuid() };
                ids.Add(stock.Id);
            }
            if (stock == old) continue;
            if (old != null) Displaced = Displaced.Removed(old, stock);
            Placements[i] = p with { Stock = stock };
        }
    }

    internal bool RemoveAt(TemplateLibrary library, int x, int y)
    {
        if (!StampRules.TryRemoveTop(Placements, library, x, y, out var removed)) return false;
        if (removed?.Stock is { } stock) Displaced = Displaced.Removed(stock);
        return true;
    }

    public TemplateStats SumPlacements(TemplateLibrary library)
    {
        var sum = TemplateStats.Zero;
        foreach (var placement in Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template == null) continue;
            var stats = template.Stats;
            if (placement.Stock is { } stock)
            {
                var jobs = stock.ActiveJobs;
                stats = stats with { PopulationCapacity = stock.Residents, Jobs = jobs.Total,
                    OfficeJobs = jobs.Office, IndustrialJobs = jobs.Industrial, CommercialJobs = jobs.Commercial,
                    ServicesJobs = jobs.Services, Dwellings = stock.OccupiedHomes };
            }
            sum += stats;
        }

        return sum;
    }
}
