namespace Megablock;

/// <summary>Direction of transport in map coordinates, with positive Y down the screen.</summary>
public readonly record struct PrevailingWind(double Dx, double Dy)
{
    public static PrevailingWind Default => new(0.895, 0.446);

    public string CompassLabel(double northClockwiseDegrees)
    {
        if (Dx == 0 && Dy == 0) return "Calm";
        string[] names = ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE",
            "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];
        double bearing = Math.Atan2(Dx, -Dy) * 180 / Math.PI - northClockwiseDegrees;
        int to = (int)Math.Round(bearing / 22.5) & 15;
        return $"{names[(to + 8) & 15]} → {names[to]}";
    }
}

/// <summary>
/// The city is a grid of uniform blocks.
/// </summary>
public sealed class CityDocument
{
    public CityDocument(int width, int height)
    {
        if (width < 1 || height < 1 || width > EditorConstants.MaxCitySize || height > EditorConstants.MaxCitySize)
            throw new ArgumentOutOfRangeException(nameof(width), "City size is out of range.");

        Width = width;
        Height = height;
        Infrastructure = new(width, height);
    }

    public const int StartYear = 1860;

    public int Width { get; }
    public int Height { get; }
    public int Year { get; set; } = StartYear;
    public PrevailingWind Wind { get; set; } = PrevailingWind.Default;
    public List<CityGateway> Gateways { get; } = new();
    public CityPolicy Policy { get; set; } = CityPolicy.Default;
    public List<Placement> Placements { get; } = new();
    public Dictionary<(int Bx, int By), BlockZoning> LandZoning { get; } = new();

    public bool IsLand(int bx, int by)
    {
        const int size = EditorConstants.BlockCells;
        if ((uint)bx >= Width / size || (uint)by >= Height / size) return false;
        return HalfBlockAltitudes is not { } alt ||
            (alt.TryAt((bx * size + size / 2) / alt.Step, (by * size + size / 2) / alt.Step, out float m) && m > 0.5);
    }

    public InfrastructureNetwork Infrastructure { get; }
    public List<HighwayJunction> HighwayJunctions { get; } = new();
    public List<PerimeterRoad> PerimeterRoads { get; } = new();

    internal void PruneHighways()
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
    }

    internal void PrunePerimeterRoads(IReadOnlyList<Placement> removed)
    {
        if (PerimeterRoads.Count == 0) return;
        var edges = PerimeterRoad.Edges(MapParcels.CaptureParcels(this), PerimeterRoads, removed: removed);
        PerimeterRoad.Store(PerimeterRoads, edges);
    }

    public List<HydroPlant> HydroPlants { get; } = new();
    public List<HydroVertex> HydroConduits { get; } = new();
    public HalfBlockAltitudes? HalfBlockAltitudes { get; set; }

    /// <summary>Capture on the editor thread before handing the city to a worker.</summary>
    public CityDocument Snapshot()
    {
        var copy = new CityDocument(Width, Height) { Year = Year, Wind = Wind, Policy = Policy with { } };
        foreach (var p in Placements)
            copy.Placements.Add(p with { Source = p.Source is { } source ? source with { } : null });
        foreach (var (key, value) in LandZoning) copy.LandZoning.Add(key, value);
        copy.Infrastructure.Restore(Infrastructure.Nodes, Infrastructure.Edges);
        foreach (var j in HighwayJunctions)
            copy.HighwayJunctions.Add(j with { Turns = j.Turns?.ToArray() });
        copy.PerimeterRoads.AddRange(PerimeterRoads);
        copy.Gateways.AddRange(Gateways.Select(g => g with { }));
        copy.HydroPlants.AddRange(HydroPlants);
        copy.HydroConduits.AddRange(HydroConduits);
        if (HalfBlockAltitudes is { } grid)
            copy.HalfBlockAltitudes = new(grid.Step, grid.Columns, grid.Rows, grid.Meters.ToArray());
        return copy;
    }

    internal bool RemoveAt(int x, int y, List<Placement> removed)
    {
        const int size = EditorConstants.BlockCells;
        int index = Placements.FindLastIndex(p => x >= p.X && x < p.X + size && y >= p.Y && y < p.Y + size);
        if (index < 0) return false;
        removed.Add(Placements[index]);
        Placements.RemoveAt(index);
        return true;
    }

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
