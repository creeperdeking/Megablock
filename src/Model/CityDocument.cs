namespace Megablock;

/// <summary>
/// The city is a grid of placed templates.
/// </summary>
public sealed class CityDocument
{
    public CityDocument(int width, int height)
    {
        if (width < 1 || height < 1 || width > EditorConstants.MaxCitySize || height > EditorConstants.MaxCitySize)
            throw new ArgumentOutOfRangeException(nameof(width), "City size is out of range.");

        Width = width;
        Height = height;
    }

    public const int StartYear = 1860;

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
        var edges = PerimeterRoad.Edges(MapParcels.CaptureParcels(this, library), PerimeterRoads);
        PerimeterRoad.Store(PerimeterRoads, edges);
    }

    internal int PruneHighwayExits(TemplateLibrary library)
    {
        if (HighwayExits.Count == 0) return 0;
        var valid = HighwayPlan.Capture(this, MapParcels.CaptureParcels(this, library)).Exits;
        int previous = HighwayExits.Count;
        HighwayExits.Clear();
        HighwayExits.AddRange(valid);
        return previous - HighwayExits.Count;
    }
    public List<HydroPlant> HydroPlants { get; } = new();
    public List<HydroVertex> HydroConduits { get; } = new();
    public HalfBlockAltitudes? HalfBlockAltitudes { get; set; }

    internal bool RemoveAt(TemplateLibrary library, int x, int y) =>
        StampRules.TryRemoveTop(Placements, library, x, y, out _);

    public (double Residents, double Homes, double Jobs) SourceTotals()
    {
        double residents = 0, homes = 0, jobs = 0;
        foreach (var placement in Placements)
        {
            if (placement.Source is not { } counts) continue;
            residents += counts.Residents;
            homes += counts.Homes;
            jobs += counts.Jobs;
        }
        return (residents, homes, jobs);
    }
}
