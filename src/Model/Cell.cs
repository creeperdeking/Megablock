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
    Workplace = 2,
    Mixed = 3,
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
    public static Cell Empty => new(CellKind.Empty, 0, BuildingUse.None);
    public static Cell Road => new(CellKind.Road, 0, BuildingUse.None);
    public static Cell Intersection => new(CellKind.Intersection, 0, BuildingUse.None);

    public static Cell Building(int floors, BuildingUse use)
    {
        var clamped = Math.Clamp(floors, 1, SimConstants.MaxBuildingFloors);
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
    public static readonly Rgba Intersection = Rgba.Opaque(232, 176, 48);
    public static readonly Rgba Residential = Rgba.Opaque(196, 112, 86);
    public static readonly Rgba Workplace = Rgba.Opaque(76, 126, 176);
    public static readonly Rgba Mixed = Rgba.Opaque(142, 108, 176);
    public static readonly Rgba Grid = Rgba.Opaque(70, 76, 90);

    public static Rgba For(Cell cell) => cell.Kind switch
    {
        CellKind.Road => Road,
        CellKind.Intersection => Intersection,
        CellKind.Building => cell.Use switch
        {
            BuildingUse.Workplace => Workplace,
            BuildingUse.Mixed => Mixed,
            _ => Residential,
        },
        _ => Empty,
    };
}
