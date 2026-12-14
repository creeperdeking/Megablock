namespace Megablock;

/// <summary>How highways meet at one node. Separated is the default: they cross and do not connect.</summary>
public enum HighwayJunctionKind
{
    GradeSeparated,
    Connected,
}

/// <summary>Null turns preserve the original connected node on old maps. Explicit lists
/// contain only permitted directed turns. Straight continuations never need a turn.</summary>
public readonly record struct HighwayJunction(int X, int Y, HighwayJunctionKind Kind, HighwayTurn[]? Turns = null);

public readonly record struct HighwayLanes(int Forward, int Reverse)
{
    public static readonly HighwayLanes Standard = new(HighwayPlan.Lanes, HighwayPlan.Lanes);
    internal bool Valid => Forward is >= 2 and <= 7 && Reverse is >= 2 and <= 7;
    internal HighwayLanes? Override => this == Standard ? null : this;
    internal HighwayLanes Reversed() => new(Reverse, Forward);
}

public readonly record struct RampPair(int Entry, int Exit)
{
    public static readonly RampPair Standard = new(1800, 1800);
    internal bool Valid => Entry is 900 or 1800 or 3600 && Exit is 900 or 1800 or 3600;
}

// Arm numbers point outwards from the junction, clockwise from screen right.
// They survive edge reversal, splitting, and renumbering.
public readonly record struct HighwayTurn(int From, int To, int Lanes)
{
    public static int Arm(double dx, double dy) => ((int)Math.Round(Math.Atan2(dy, dx) * 4 / Math.PI) + 8) % 8;
    public static int Opposite(int arm) => (arm + 4) % 8;
    public static string Arrow(int arm) => "→↘↓↙←↖↑↗"[arm].ToString();
    public static bool IsTurn(int from, int to) => from != to && Opposite(from) != to;
    internal bool Valid => From is >= 0 and < 8 && To is >= 0 and < 8 && IsTurn(From, To) && Lanes is >= 1 and <= 3;

    public static int[] Arms(InfrastructureNetwork network, int x, int y) => network.Links()
        .Where(l => l.Kind == InfrastructureKind.Highway && (l.X0 == x && l.Y0 == y || l.X1 == x && l.Y1 == y))
        .Select(l => Arm(l.X0 == x && l.Y0 == y ? l.X1 - x : l.X0 - x, l.X0 == x && l.Y0 == y ? l.Y1 - y : l.Y0 - y))
        .Distinct().Order().ToArray();
}

public static class HighwayJunctions
{
    public static string Label(HighwayJunctionKind kind) =>
        kind == HighwayJunctionKind.Connected ? "Connected" : "Separated";

    /// <summary>
    /// Side of the square that reserves the junction, in cells.
    /// Separated is the overpass only, about 192 m.
    /// Connected reserves one interchange, about 768 m, without a named layout.
    /// </summary>
    public static int FootprintCells(HighwayJunctionKind kind) =>
        kind == HighwayJunctionKind.Connected ? 256 : 64;

    public static int FootprintMeters(HighwayJunctionKind kind) =>
        (int)MathF.Round(FootprintCells(kind) * SimConstants.CellSizeMeters);

    public static bool IsIntersection(int legs) => legs >= 3;

    public static HighwayJunctionKind[] Choices() =>
        [HighwayJunctionKind.GradeSeparated, HighwayJunctionKind.Connected];

    /// <summary>Older saves named a layout. Those are the same choice: the roads connect.</summary>
    public static bool TryParse(string? text, out HighwayJunctionKind kind)
    {
        switch (text)
        {
            case "GradeSeparated":
                kind = HighwayJunctionKind.GradeSeparated;
                return true;
            case "Connected":
            case "Stack":
            case "Cloverleaf":
            case "Trumpet":
                kind = HighwayJunctionKind.Connected;
                return true;
            default:
                kind = HighwayJunctionKind.GradeSeparated;
                return false;
        }
    }

    public static int Legs(InfrastructureNetwork network, int x, int y) => Legs(network.Links(), x, y);

    /// <summary>
    /// Highway approaches at a point. An edge that ends there is one leg.
    /// An edge that passes through the point counts as two, because that road continues without joining.
    /// </summary>
    public static int Legs(IReadOnlyList<InfrastructureLink> links, int x, int y)
    {
        var count = 0;
        foreach (var link in links)
        {
            if (link.Kind != InfrastructureKind.Highway)
                continue;
            if ((link.X0 == x && link.Y0 == y) || (link.X1 == x && link.Y1 == y))
            {
                count++;
                continue;
            }

            if (PassesThrough(link, x, y))
                count += 2;
        }

        return count;
    }

    private static bool PassesThrough(InfrastructureLink link, int x, int y)
    {
        var dx = (long)link.X1 - link.X0;
        var dy = (long)link.Y1 - link.Y0;
        var px = (long)x - link.X0;
        var py = (long)y - link.Y0;
        if (dx * py != dy * px)
            return false;
        var minX = Math.Min(link.X0, link.X1);
        var maxX = Math.Max(link.X0, link.X1);
        var minY = Math.Min(link.Y0, link.Y1);
        var maxY = Math.Max(link.Y0, link.Y1);
        if (x < minX || x > maxX || y < minY || y > maxY)
            return false;
        return (x != link.X0 || y != link.Y0) && (x != link.X1 || y != link.Y1);
    }
}
