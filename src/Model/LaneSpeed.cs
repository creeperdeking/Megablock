using System.Globalization;

namespace Megablock;

/// <summary>
/// Nominal lane width for a maximum speed.
/// At 90 km/h and above, the lane farthest from the divider is wider than the others.
/// </summary>
public readonly record struct LaneSpeedChoice(string Label, float WidthMeters, float OuterMeters);

public static class LaneSpeed
{
    public static readonly LaneSpeedChoice[] Choices =
    {
        new("30 km/h", 2.5f, 2.5f),
        new("50 km/h", 3f, 3f),
        new("70 km/h", 3.2f, 3.2f),
        new("90+ km/h", 3.25f, 3.5f),
    };

    public const int DefaultIndex = 1;

    public static string Format(float meters) =>
        meters.ToString("0.00", CultureInfo.InvariantCulture) + " m";
}
