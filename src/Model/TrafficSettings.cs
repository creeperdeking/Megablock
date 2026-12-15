using P = Megablock.EditorDefaults;
namespace Megablock;

/// <summary>Road settings and legacy curve data retained for format 2 saves.</summary>
public sealed class TrafficSettings
{
    public const int Minutes = 10;
    public const int StepsPerHour = 60 / Minutes;
    public const int Hours = 24;
    public const int Steps = Hours * StepsPerHour;

    public double EmployedResidentPercent { get; set; } = P.Traffic.EmployedResidentPercent;
    public double WorkplaceAttendancePercent { get; set; } = P.Traffic.WorkplaceAttendancePercent;
    public double ShoppingVisitsPercent { get; set; } = P.Traffic.ShoppingVisitsPercent;
    public double WorkCarModePercent { get; set; } = P.Traffic.WorkCarModePercent;
    public double ShoppingCarModePercent { get; set; } = P.Traffic.ShoppingCarModePercent;
    public double WorkOccupantsPerVehicle { get; set; } = P.Traffic.WorkOccupantsPerVehicle;
    public double ShoppingOccupantsPerVehicle { get; set; } = P.Traffic.ShoppingOccupantsPerVehicle;

    /// <summary>Provisional. How quickly work trips fade with free-flow time. 1,200 s is 20 minutes.</summary>
    public double TauWorkSeconds { get; set; } = P.Traffic.TauWorkSeconds;

    /// <summary>Provisional. Shopping fades faster than work. 480 s is 8 minutes.</summary>
    public double TauShopSeconds { get; set; } = P.Traffic.TauShopSeconds;

    /// <summary>Provisional. Time to reach the boulevard from inside a block, each way.</summary>
    public double AccessSeconds { get; set; } = P.Traffic.AccessSeconds;

    /// <summary>Provisional. Generalized time of a trip that stays inside one block.</summary>
    public double IntrablockSeconds { get; set; } = P.Traffic.IntrablockSeconds;

    /// <summary>Provisional free-flow speed of a block-edge boulevard.</summary>
    public double BoulevardSpeedKmh { get; set; } = P.Traffic.BoulevardSpeedKmh;

    /// <summary>Shopping returns leave this many hours after the outbound departure. Midnight wraps. Each hour is six 10-minute steps.</summary>
    public int ShoppingReturnDelayHours { get; set; } = P.Traffic.ShoppingReturnDelayHours;

    public static int StepOf(int hour) => Math.Clamp(hour, 0, Hours - 1) * StepsPerHour;

    public double[] ToWork { get; } = Curve(
        (5, 2), (6, 12), (7, 35), (8, 35), (9, 12), (10, 4));
    public double[] FromWork { get; } = Curve(
        (14, 2), (15, 5), (16, 15), (17, 35), (18, 28), (19, 10), (20, 5));
    public double[] Shopping { get; } = Curve(
        (8, 2), (9, 4), (10, 7), (11, 9), (12, 10), (13, 8),
        (14, 7), (15, 9), (16, 10), (17, 12), (18, 11), (19, 7), (20, 4));

    /// <summary>An hourly percent is spread evenly across the six 10-minute steps of that hour.</summary>
    private static double[] Curve(params (int Hour, double Percent)[] points)
    {
        var steps = new double[Steps];
        foreach (var point in points)
        {
            var share = point.Percent / StepsPerHour;
            var start = StepOf(point.Hour);
            for (var offset = 0; offset < StepsPerHour; offset++)
                steps[start + offset] = share;
        }

        return steps;
    }
}
