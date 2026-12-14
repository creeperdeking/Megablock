using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>
/// Weekday travel assumptions for the city. Each departure curve is the share of that
/// kind of trip that starts in each 10 minutes, and the day adds up to 100%.
/// </summary>
public sealed class TrafficSettings
{
    public const int Minutes = P.Solver.Minutes;
    public const int StepsPerHour = 60 / Minutes;
    public const int Hours = 24;
    public const int Steps = Hours * StepsPerHour;
    public const int GraphMinutes = 30;
    public const int StepsPerKnot = GraphMinutes / Minutes;
    public const int KnotCount = Steps / StepsPerKnot;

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

    public TrafficSettings Snapshot()
    {
        var copy = (TrafficSettings)MemberwiseClone();
        copy.ToWork = (double[])ToWork.Clone();
        copy.FromWork = (double[])FromWork.Clone();
        copy.Shopping = (double[])Shopping.Clone();
        return copy;
    }

    public static int StepOf(int hour) => Math.Clamp(hour, 0, Hours - 1) * StepsPerHour;

    public static string Clock(int step)
    {
        var minutes = ((step % Steps) + Steps) % Steps * Minutes;
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }
    public double[] ToWork { get; private set; } = Curve(
        (5, 2), (6, 12), (7, 35), (8, 35), (9, 12), (10, 4));
    public double[] FromWork { get; private set; } = Curve(
        (14, 2), (15, 5), (16, 15), (17, 35), (18, 28), (19, 10), (20, 5));
    public double[] Shopping { get; private set; } = Curve(
        (8, 2), (9, 4), (10, 7), (11, 9), (12, 10), (13, 8),
        (14, 7), (15, 9), (16, 10), (17, 12), (18, 11), (19, 7), (20, 4));

    public double[] CurveFor(int series) => series switch
    {
        0 => ToWork,
        1 => FromWork,
        _ => Shopping,
    };

    /// <summary>
    /// Sets one sample and rescales the other samples of the same curve so the day still totals 100%.
    /// </summary>
    public static void SetShare(double[] steps, int index, double percent)
    {
        if (steps.Length < 2)
            throw new ArgumentException("A departure curve needs at least two samples.", nameof(steps));
        if (index < 0 || index >= steps.Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        percent = Math.Clamp(percent, 0d, 100d);
        var others = 0d;
        for (var step = 0; step < steps.Length; step++)
        {
            if (step == index)
                continue;
            steps[step] = Math.Max(0d, steps[step]);
            others += steps[step];
        }

        var remaining = 100d - percent;
        if (others <= 1e-9)
        {
            var share = remaining / (steps.Length - 1);
            for (var step = 0; step < steps.Length; step++)
                steps[step] = step == index ? percent : share;
        }
        else
        {
            var scale = remaining / others;
            for (var step = 0; step < steps.Length; step++)
                steps[step] = step == index ? percent : steps[step] * scale;
        }

        var drift = 100d - steps.Sum();
        if (Math.Abs(drift) < 1e-6)
            return;
        var target = -1;
        var largest = -1d;
        for (var step = 0; step < steps.Length; step++)
        {
            if (step == index || steps[step] <= largest)
                continue;
            largest = steps[step];
            target = step;
        }

        if (target >= 0 && steps[target] + drift >= 0d)
            steps[target] += drift;
        else
            steps[index] = Math.Clamp(steps[index] + drift, 0d, 100d);
    }

    /// <summary>Share of the day that starts in the 30 minutes represented by this graph point.</summary>
    public static double KnotShare(double[] steps, int knot)
    {
        if (steps.Length != Steps || knot < 0 || knot >= KnotCount)
            return 0d;
        var start = knot * StepsPerKnot;
        var sum = 0d;
        for (var offset = 0; offset < StepsPerKnot; offset++)
            sum += Math.Max(0d, steps[start + offset]);
        return sum;
    }

    /// <summary>
    /// Sets the 30-minute point and fills the 10-minute steps on either side by linear interpolation.
    /// The other points change so the day still totals 100%.
    /// </summary>
    public static void SetKnot(double[] steps, int knot, double percent)
    {
        if (steps.Length != Steps)
            throw new ArgumentException("A departure curve has one value per 10 minutes.", nameof(steps));
        if (knot < 0 || knot >= KnotCount)
            throw new ArgumentOutOfRangeException(nameof(knot));

        var knots = new double[KnotCount];
        for (var index = 0; index < KnotCount; index++)
            knots[index] = KnotShare(steps, index);
        SetShare(knots, knot, percent);
        WriteKnots(knots, steps);
    }

    /// <summary>Each 30-minute share is spread across its three 10-minute steps, leaning toward the next point.</summary>
    public static void WriteKnots(double[] knots, double[] steps)
    {
        if (knots.Length != KnotCount)
            throw new ArgumentException("A graph curve has one point per 30 minutes.", nameof(knots));
        if (steps.Length != Steps)
            throw new ArgumentException("A departure curve has one value per 10 minutes.", nameof(steps));

        for (var knot = 0; knot < KnotCount; knot++)
        {
            var here = Math.Max(0d, knots[knot]);
            var next = Math.Max(0d, knots[(knot + 1) % KnotCount]);
            var weight = 0d;
            var weights = new double[StepsPerKnot];
            for (var offset = 0; offset < StepsPerKnot; offset++)
            {
                var across = (offset + 0.5d) / StepsPerKnot;
                weights[offset] = (1d - across) * here + across * next;
                weight += weights[offset];
            }

            var start = knot * StepsPerKnot;
            if (weight <= 1e-12)
            {
                var even = here / StepsPerKnot;
                for (var offset = 0; offset < StepsPerKnot; offset++)
                    steps[start + offset] = even;
                continue;
            }

            for (var offset = 0; offset < StepsPerKnot; offset++)
                steps[start + offset] = here * weights[offset] / weight;
        }
    }

    /// <summary>Share of a curve that falls in the 10-minute step, as a fraction of the day. A zero total contributes nothing.</summary>
    public static double Fraction(double[] steps, int step)
    {
        if (steps.Length != Steps || step < 0 || step >= Steps)
            return 0d;
        var sum = 0d;
        for (var index = 0; index < Steps; index++)
            sum += Math.Max(0d, steps[index]);
        return sum <= 1e-12 ? 0d : Math.Max(0d, steps[step]) / sum;
    }

    public double ShoppingReturnFraction(int step)
    {
        var delay = ShoppingReturnDelayHours * StepsPerHour % Steps;
        if (delay < 0)
            delay += Steps;
        return Fraction(Shopping, (step - delay + Steps) % Steps);
    }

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
