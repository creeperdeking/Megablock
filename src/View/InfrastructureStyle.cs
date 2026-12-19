using Godot;

namespace Megablock;

internal static class InfrastructureStyle
{
    internal static readonly Color Highway = new("#D26121");
    internal static readonly Color Boulevard = new("#E3AD43");
    internal static readonly Color Local = new("#E2E6EC");
    internal static readonly Color Casing = new("#2D2820");
    internal static readonly Color Hub = new("#FFFFFF");
    internal static readonly Color Outline = new("#101C2B");
    internal const float PreviewAlpha = 0.40f;
    internal const float LocalWidth = 1.4f;
    internal const float BoulevardWidth = 3f;

    internal static float HighwayWidth(HighwayLanes lanes) => 5f + .2f * (lanes.Forward + lanes.Reverse);

    internal readonly record struct RailSymbol(string Label, Color Color, float Width, float Radius, int Shape);
    private static readonly RailSymbol Commuter = new("Commuter rail", new("#7546AC"), 4.2f, 3.4f, 1);
    private static readonly RailSymbol Metro = new("Metro", new("#1264B0"), 3f, 3.4f, 0);
    private static readonly RailSymbol Light = new("Light rail", new("#00846C"), 1.8f, 2.4f, 0);
    private static readonly RailSymbol Freight = new("Freight rail", new("#535964"), 1.8f, 2.6f, 1);

    internal static RailSymbol Rail(RailMode mode) => mode switch
    {
        RailMode.CommuterRail => Commuter,
        RailMode.LightRail => Light,
        RailMode.FreightRail => Freight,
        _ => Metro
    };

    internal static float RailWidth(RailSpec rail) =>
        Rail(rail.Mode).Width + (rail.Mode == RailMode.FreightRail ? 0 : .25f * (rail.LineCount - 1));
}
