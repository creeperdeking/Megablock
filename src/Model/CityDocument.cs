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

    public const int StartYear = 1950;

    public int Width { get; }
    public int Height { get; }
    public int Year { get; set; } = StartYear;
    public List<Placement> Placements { get; } = new();
    public List<CityZone> Zones { get; } = new();
    public InfrastructureNetwork Infrastructure { get; } = new();
    public List<HighwayJunction> HighwayJunctions { get; } = new();
    public List<PerimeterRoad> PerimeterRoads { get; } = new();
    public List<HighwayExit> HighwayExits { get; } = new();

    internal void PruneHighways(TemplateLibrary library)
    {
        for (int i = HighwayJunctions.Count - 1; i >= 0; i--)
        {
            var j = HighwayJunctions[i];
            var arms = HighwayTurn.Arms(Infrastructure,j.X,j.Y);
            if (arms.Length < 3)
            {
                HighwayJunctions.RemoveAt(i);
                continue;
            }
            if (j.Turns == null) continue;
            var kept = j.Turns.Where(t => arms.Contains(t.From) && arms.Contains(t.To)).ToArray();
            if (kept.Length == j.Turns.Length) continue;
            HighwayJunctions[i] = kept.Length == 0 ? new(j.X,j.Y,HighwayJunctionKind.GradeSeparated)
                : j with { Turns = kept };
        }
        PruneHighwayExits(library);
    }

    internal void PrunePerimeterRoads(TemplateLibrary library)
    {
        if (PerimeterRoads.Count == 0) return;
        var edges = PerimeterRoad.Edges(TrafficDemand.CaptureParcels(this, library), PerimeterRoads);
        PerimeterRoad.Store(PerimeterRoads, edges);
    }

    internal int PruneHighwayExits(TemplateLibrary library)
    {
        if (HighwayExits.Count == 0) return 0;
        var valid = HighwayPlan.Capture(this, TrafficDemand.CaptureParcels(this, library)).Exits;
        int previous = HighwayExits.Count;
        HighwayExits.Clear();
        HighwayExits.AddRange(valid);
        return previous - HighwayExits.Count;
    }
    public List<HydroPlant> HydroPlants { get; } = new();
    public List<HydroVertex> HydroConduits { get; } = new();
    public HalfBlockAltitudes? HalfBlockAltitudes { get; set; }
    public TrafficSettings Traffic { get; } = new();
    public IntersectionLattice Lattice { get; }
    public Displacement Displaced { get; internal set; }
    public TravelExpectations? Expectations { get; internal set; }
    public TurnSummary? LastTurn { get; internal set; }
    public TurnLink? PreviousTurn { get; internal set; }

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
                var occupied=stock.OccupiedBySize;
                HomeMix? usable=null;
                if (occupied is { } used && stock.BuiltBySize is { Total: >0 } units &&
                    stock.FloorAt(stats.UsableFloorBySize,stock.BuiltResidents/stock.ZonedResidents) is { } floor)
                {
                    static double Area(double m2,double count,double total) => total>0 ? m2*(count/total) : 0;
                    usable=new(Area(floor.Compact,used.Compact,units.Compact),Area(floor.Standard,used.Standard,units.Standard),
                        Area(floor.Family,used.Family,units.Family));
                }
                stats = stats with { PopulationCapacity = stock.Residents, Jobs = jobs.Total,
                    DesignParking=stats.Parking.Built(stock),
                    OfficeJobs = jobs.Office, IndustrialJobs = jobs.Industrial, CommercialJobs = jobs.Commercial,
                    ServicesJobs = jobs.Services, Dwellings = occupied?.Total ?? stock.OccupiedHomes,
                    DwellingsBySize = occupied, UsableFloorBySize=usable };
            }
            sum += stats;
        }

        return sum;
    }
}
