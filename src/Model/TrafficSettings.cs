namespace Megablock;

/// <summary>
/// Weekday travel assumptions for the city. Each departure curve is the share of that
/// kind of trip that starts in the hour, and the twenty-four hours add up to 100%.
/// </summary>
public sealed class TrafficSettings
{
    public const int Hours = 24;

    public double EmployedResidentPercent { get; set; } = 50;
    public double WorkplaceAttendancePercent { get; set; } = 80;
    public double ShoppingVisitsPercent { get; set; } = 30;
    public double WorkCarModePercent { get; set; } = 80;
    public double ShoppingCarModePercent { get; set; } = 70;
    public double WorkOccupantsPerVehicle { get; set; } = 1.2;
    public double ShoppingOccupantsPerVehicle { get; set; } = 1.5;

    /// <summary>Provisional. How quickly work trips fade with free-flow time. 1,200 s is 20 minutes.</summary>
    public double TauWorkSeconds { get; set; } = 1200;

    /// <summary>Provisional. Shopping fades faster than work. 480 s is 8 minutes.</summary>
    public double TauShopSeconds { get; set; } = 480;

    /// <summary>Provisional. Time to reach the boulevard from inside a block, each way.</summary>
    public double AccessSeconds { get; set; } = 45;

    /// <summary>Provisional. Generalized time of a trip that stays inside one block.</summary>
    public double IntrablockSeconds { get; set; } = 120;

    /// <summary>Provisional free-flow speed of a block-edge boulevard.</summary>
    public double BoulevardSpeedKmh { get; set; } = 50;

    /// <summary>Provisional lanes in one direction. A boulevard is two-way, so the street has twice this.</summary>
    public int BoulevardLanesPerDirection { get; set; } = 2;

    /// <summary>Provisional nominal capacity. Not a measured urban capacity.</summary>
    public double BoulevardVehiclesPerHourPerLane { get; set; } = 1600;

    /// <summary>Shopping returns leave this many hours after the outbound departure. Midnight wraps.</summary>
    public int ShoppingReturnDelayHours { get; set; } = 1;
    public double[] ToWork { get; } = Curve(
        (5, 2), (6, 12), (7, 35), (8, 35), (9, 12), (10, 4));
    public double[] FromWork { get; } = Curve(
        (14, 2), (15, 5), (16, 15), (17, 35), (18, 28), (19, 10), (20, 5));
    public double[] Shopping { get; } = Curve(
        (8, 2), (9, 4), (10, 7), (11, 9), (12, 10), (13, 8),
        (14, 7), (15, 9), (16, 10), (17, 12), (18, 11), (19, 7), (20, 4));

    public double[] CurveFor(int series) => series switch
    {
        0 => ToWork,
        1 => FromWork,
        _ => Shopping,
    };

    /// <summary>
    /// Sets one hour and rescales the other hours of the same curve so the day still totals 100%.
    /// </summary>
    public static void SetShare(double[] hours, int index, double percent)
    {
        if (hours.Length != Hours)
            throw new ArgumentException("A departure curve has one value per hour.", nameof(hours));
        if (index < 0 || index >= Hours)
            throw new ArgumentOutOfRangeException(nameof(index));

        percent = Math.Clamp(percent, 0d, 100d);
        var others = 0d;
        for (var hour = 0; hour < Hours; hour++)
        {
            if (hour == index)
                continue;
            hours[hour] = Math.Max(0d, hours[hour]);
            others += hours[hour];
        }

        var remaining = 100d - percent;
        if (others <= 1e-9)
        {
            var share = remaining / (Hours - 1);
            for (var hour = 0; hour < Hours; hour++)
                hours[hour] = hour == index ? percent : share;
        }
        else
        {
            var scale = remaining / others;
            for (var hour = 0; hour < Hours; hour++)
                hours[hour] = hour == index ? percent : hours[hour] * scale;
        }

        var drift = 100d - hours.Sum();
        if (Math.Abs(drift) < 1e-6)
            return;
        var target = -1;
        var largest = -1d;
        for (var hour = 0; hour < Hours; hour++)
        {
            if (hour == index || hours[hour] <= largest)
                continue;
            largest = hours[hour];
            target = hour;
        }

        if (target >= 0 && hours[target] + drift >= 0d)
            hours[target] += drift;
        else
            hours[index] = Math.Clamp(hours[index] + drift, 0d, 100d);
    }

    /// <summary>Share of a curve that falls in the hour, as a fraction of the day. A zero total contributes nothing.</summary>
    public static double Fraction(double[] hours, int hour)
    {
        if (hours.Length != Hours || hour < 0 || hour >= Hours)
            return 0d;
        var sum = 0d;
        for (var index = 0; index < Hours; index++)
            sum += Math.Max(0d, hours[index]);
        return sum <= 1e-12 ? 0d : Math.Max(0d, hours[hour]) / sum;
    }

    public double ShoppingReturnFraction(int hour)
    {
        var delay = ShoppingReturnDelayHours % Hours;
        if (delay < 0)
            delay += Hours;
        return Fraction(Shopping, (hour - delay + Hours) % Hours);
    }

    private static double[] Curve(params (int Hour, double Percent)[] points)
    {
        var hours = new double[Hours];
        foreach (var point in points)
            hours[point.Hour] = point.Percent;
        return hours;
    }
}
