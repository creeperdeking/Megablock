namespace Megablock;

/// <summary>
/// Static Bureau of Public Roads estimate. It does not change free-flow time, routes, or the signal.
/// </summary>
public readonly struct LinkEstimate
{
    public bool Available { get; init; }
    public double Ratio { get; init; }
    public double TimeSeconds { get; init; }
    public double SpeedMetersPerSecond { get; init; }
    public double RelativeSpeed { get; init; }
    public double ExtraDelaySeconds { get; init; }
}

public static class VolumeDelay
{
    public const double Alpha = 0.15;
    public const double Beta = 4;

    public static LinkEstimate Estimate(TrafficLink link, double vehiclesPerHour) =>
        Estimate(link.LengthMeters, link.TimeSeconds, link.CapacityPerHour, vehiclesPerHour);

    public static LinkEstimate Estimate(double lengthMeters, double freeFlowSeconds, double capacityPerHour, double vehiclesPerHour)
    {
        if (lengthMeters <= 0d || freeFlowSeconds <= 0d || !double.IsFinite(lengthMeters) || !double.IsFinite(freeFlowSeconds))
            return default;
        if (!double.IsFinite(vehiclesPerHour) || vehiclesPerHour < 0d)
            return default;
        if (!(capacityPerHour > 0d) || !double.IsFinite(capacityPerHour))
            return new LinkEstimate { Available = false };

        var ratio = vehiclesPerHour / capacityPerHour;
        var time = freeFlowSeconds * (1d + Alpha * Math.Pow(ratio, Beta));
        return new LinkEstimate
        {
            Available = true,
            Ratio = ratio,
            TimeSeconds = time,
            SpeedMetersPerSecond = lengthMeters / time,
            RelativeSpeed = freeFlowSeconds / time,
            ExtraDelaySeconds = time - freeFlowSeconds,
        };
    }
}

public enum TrafficOverlay
{
    Demand,
    Saturation,
    EstimatedSpeed,
    DynamicFlow,
    DynamicSpeed,
    DynamicOccupancy,
}
