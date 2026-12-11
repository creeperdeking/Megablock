namespace Megablock;

/// <summary>A constant vehicle rate on a half-open time interval, in veh/s.</summary>
public readonly struct RatePiece
{
    public double StartSeconds { get; init; }
    public double EndSeconds { get; init; }
    public double VehiclesPerSecond { get; init; }
}

internal static class RateSchedule
{
    internal static bool TryPieces(RatePiece[][] schedules, string name, out string? failure)
    {
        for (var index = 0; index < schedules.Length; index++)
        {
            var pieces = schedules[index] ?? Array.Empty<RatePiece>();
            schedules[index] = pieces;
            var previous = double.NegativeInfinity;
            for (var piece = 0; piece < pieces.Length; piece++)
            {
                var item = pieces[piece];
                if (!double.IsFinite(item.StartSeconds) || !double.IsFinite(item.EndSeconds) || !double.IsFinite(item.VehiclesPerSecond))
                {
                    failure = $"A {name} on node {index} is not finite.";
                    return false;
                }

                if (item.EndSeconds <= item.StartSeconds)
                {
                    failure = $"A {name} on node {index} ends before it starts.";
                    return false;
                }

                if (item.VehiclesPerSecond < 0d)
                {
                    failure = $"A {name} on node {index} is negative.";
                    return false;
                }

                if (item.StartSeconds < previous)
                {
                    failure = $"The {name} pieces on node {index} overlap or are out of order.";
                    return false;
                }

                previous = item.EndSeconds;
            }
        }

        failure = null;
        return true;
    }

    internal static double Integral(RatePiece[] pieces, double start, double end)
    {
        var sum = 0d;
        for (var index = 0; index < pieces.Length; index++)
        {
            var piece = pieces[index];
            var from = start > piece.StartSeconds ? start : piece.StartSeconds;
            var to = end < piece.EndSeconds ? end : piece.EndSeconds;
            if (to > from)
                sum += (to - from) * piece.VehiclesPerSecond;
        }

        return sum;
    }

    internal static double ServiceAllowance(double capacity, RatePiece[] pieces, double start, double end)
    {
        var covered = 0d;
        var allowance = 0d;
        var span = end - start;
        for (var index = 0; index < pieces.Length; index++)
        {
            var piece = pieces[index];
            var from = start > piece.StartSeconds ? start : piece.StartSeconds;
            var to = end < piece.EndSeconds ? end : piece.EndSeconds;
            if (to <= from)
                continue;
            covered += to - from;
            allowance += (to - from) * Math.Min(capacity, piece.VehiclesPerSecond);
        }

        return allowance + Math.Max(0d, span - covered) * capacity;
    }
}
