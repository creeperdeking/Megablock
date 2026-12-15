namespace Megablock;

public enum CellKind : byte
{
    Empty = 0,
    Road = 1,
    Intersection = 2,
    Building = 3,
}

public enum BuildingUse : byte
{
    None = 0,
    Residential = 1,
    Office = 2, // Existing workplace cells use this value.
    Mixed = 3, // Retained for saved blocks.
    Commercial = 4,
    Industrial = 5,
    Services = 6,
}

public readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    public static Rgba Opaque(byte r, byte g, byte b) => new(r, g, b, 255);
}

/// <summary>
/// One cell of a block template. Packed into a single int for the JSON files.
/// </summary>
public readonly record struct Cell(CellKind Kind, byte Floors, BuildingUse Use)
{
    public bool IsRoad => Kind is CellKind.Road or CellKind.Intersection;

    public static Cell Empty => new(CellKind.Empty, 0, BuildingUse.None);
    public static Cell Road => new(CellKind.Road, 0, BuildingUse.None);
    public static Cell Intersection => new(CellKind.Intersection, 0, BuildingUse.None);

    public static Cell Building(int floors, BuildingUse use)
    {
        var clamped = Math.Clamp(floors, 1, EditorConstants.MaxBuildingFloors);
        if (use == BuildingUse.None)
            use = BuildingUse.Residential;
        return new Cell(CellKind.Building, (byte)clamped, use);
    }

    public int Pack() => (int)Kind | (Floors << 8) | ((int)Use << 16);

    public static Cell Unpack(int packed)
    {
        var kind = (CellKind)(packed & 0xFF);
        if (!Enum.IsDefined(kind))
            kind = CellKind.Empty;

        var floors = (byte)((packed >> 8) & 0xFF);
        var use = (BuildingUse)((packed >> 16) & 0xFF);
        if (!Enum.IsDefined(use))
            use = BuildingUse.None;

        if (kind != CellKind.Building)
            return new Cell(kind, 0, BuildingUse.None);

        if (floors == 0)
            floors = 1;
        return new Cell(CellKind.Building, floors, use);
    }
}

public static class CellPalette
{
    public static readonly Rgba Background = Rgba.Opaque(28, 30, 36);
    public static readonly Rgba Empty = Rgba.Opaque(42, 45, 52);
    public static readonly Rgba Road = Rgba.Opaque(90, 98, 112);
    public static readonly Rgba Sidewalk = Rgba.Opaque(204, 199, 189);
    public static readonly Rgba Intersection = Rgba.Opaque(232, 176, 48);
    public static readonly Rgba Entry = Rgba.Opaque(86, 168, 132);
    public static readonly Rgba BorderLink = Rgba.Opaque(64, 148, 232);
    public static readonly Rgba Residential = Rgba.Opaque(86, 168, 96);
    public static readonly Rgba Office = Rgba.Opaque(150, 110, 196);
    public static readonly Rgba Commercial = Rgba.Opaque(72, 132, 204);
    public static readonly Rgba Industrial = Rgba.Opaque(220, 196, 72);
    public static readonly Rgba Services = Rgba.Opaque(236, 238, 240);
    public static readonly Rgba Mixed = Rgba.Opaque(142, 108, 176);
    public static readonly Rgba Grid = new(70, 76, 90, 90);
    public static readonly Rgba Zoning = new(136, 157, 145, 145);

    public static Rgba For(Cell cell) => cell.Kind switch
    {
        CellKind.Road => Road,
        CellKind.Intersection => Intersection,
        CellKind.Building => cell.Use switch
        {
            BuildingUse.Office => Office,
            BuildingUse.Commercial => Commercial,
            BuildingUse.Industrial => Industrial,
            BuildingUse.Services => Services,
            BuildingUse.Mixed => Mixed,
            _ => Residential,
        },
        _ => Empty,
    };
}
