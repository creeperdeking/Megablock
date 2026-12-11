namespace Megablock;

/// <summary>
/// Homogeneous-link parameters for the experimental triangular link-transmission model.
/// The production cell model keeps its own wave speed; this diagram is not a setting.
/// </summary>
public readonly struct LinkDiagram
{
    public double Length { get; init; }
    public double FreeSpeed { get; init; }
    public double WaveSpeed { get; init; }
    public double JamDensity { get; init; }
    public double Capacity { get; init; }
    public double Storage { get; init; }
    public double ForwardDelay { get; init; }
    public double BackwardDelay { get; init; }
    public bool Closed { get; init; }

    /// <summary>A link whose supplied capacity already matches the triangle. The supplied wave is kept.</summary>
    public static LinkDiagram Triangular(double length, double freeSpeed, double waveSpeed, double jamDensity, double capacityPerSecond)
    {
        if (!TryTriangular(length, freeSpeed, waveSpeed, jamDensity, capacityPerSecond, out var diagram, out var failure))
            throw new ArgumentException(failure);
        return diagram;
    }

    /// <summary>
    /// Keeps free-flow speed, jam density and running capacity, and derives the backward wave.
    /// When the inputs are already triangular, the supplied wave is preserved.
    /// </summary>
    public static LinkDiagram Capped(double length, double freeSpeed, double nominalWave, double jamDensity, double runningCapacity)
    {
        if (!TryCapped(length, freeSpeed, nominalWave, jamDensity, runningCapacity, out var diagram, out var failure))
            throw new ArgumentException(failure);
        return diagram;
    }

    public static LinkDiagram ClosedLink(double length)
    {
        if (!TryClosed(length, out var diagram, out var failure))
            throw new ArgumentException(failure);
        return diagram;
    }

    /// <summary>Standard boulevard prototype: 50 km/h, 0.28 veh/m, 1 veh/s, derived wave.</summary>
    public static LinkDiagram Boulevard(double length = 384d) =>
        Capped(length, 50d / 3.6d, RoadFlow.WaveSpeed, RoadFlow.ThroughLanes * RoadFlow.JamDensityPerLane, 1d);

    public static bool TryTriangular(
        double length, double freeSpeed, double waveSpeed, double jamDensity, double capacityPerSecond,
        out LinkDiagram diagram, out string? failure)
    {
        diagram = default;
        if (!TryOpenGeometry(length, freeSpeed, waveSpeed, jamDensity, capacityPerSecond, out failure))
            return false;
        var peak = freeSpeed * waveSpeed * jamDensity / (freeSpeed + waveSpeed);
        var scale = Math.Max(1d, Math.Max(Math.Abs(peak), Math.Abs(capacityPerSecond)));
        if (Math.Abs(capacityPerSecond - peak) > 1e-8 * scale)
        {
            failure = $"The capacity {capacityPerSecond} veh/s is not the triangle peak {peak} veh/s at wave {waveSpeed} m/s.";
            return false;
        }

        if (!(capacityPerSecond < freeSpeed * jamDensity))
        {
            failure = "Capacity must sit below free-flow speed times jam density.";
            return false;
        }

        diagram = Finish(length, freeSpeed, waveSpeed, jamDensity, capacityPerSecond);
        return true;
    }

    public static bool TryCapped(
        double length, double freeSpeed, double nominalWave, double jamDensity, double runningCapacity,
        out LinkDiagram diagram, out string? failure)
    {
        diagram = default;
        if (!TryOpenGeometry(length, freeSpeed, nominalWave, jamDensity, runningCapacity, out failure))
            return false;
        var peak = freeSpeed * nominalWave * jamDensity / (freeSpeed + nominalWave);
        var capacity = Math.Min(runningCapacity, peak);
        if (!(capacity > 0d) || !(capacity < freeSpeed * jamDensity))
        {
            failure = "The triangular capacity must be positive and below free-flow speed times jam density.";
            return false;
        }

        var critical = capacity / freeSpeed;
        var derived = capacity / (jamDensity - critical);
        var wave = Math.Abs(derived - nominalWave) <= 1e-8 * Math.Max(1d, nominalWave) ? nominalWave : derived;
        diagram = Finish(length, freeSpeed, wave, jamDensity, capacity);
        return true;
    }

    public static bool TryClosed(double length, out LinkDiagram diagram, out string? failure)
    {
        diagram = default;
        if (!double.IsFinite(length) || length <= 1d)
        {
            failure = "A closed link still needs a finite length above 1 m.";
            return false;
        }

        diagram = new LinkDiagram { Length = length, Closed = true };
        failure = null;
        return true;
    }

    private static bool TryOpenGeometry(
        double length, double freeSpeed, double waveSpeed, double jamDensity, double capacity,
        out string? failure)
    {
        if (!double.IsFinite(length) || length <= 1d)
        {
            failure = "Link length must be finite and above 1 m.";
            return false;
        }

        if (!double.IsFinite(freeSpeed) || freeSpeed <= 0d)
        {
            failure = "Free-flow speed must be positive and finite.";
            return false;
        }

        if (!double.IsFinite(waveSpeed) || waveSpeed <= 0d)
        {
            failure = "Backward-wave speed must be positive and finite.";
            return false;
        }

        if (!double.IsFinite(jamDensity) || jamDensity <= 0d)
        {
            failure = "Jam density must be positive and finite.";
            return false;
        }

        if (!double.IsFinite(capacity) || capacity <= 0d)
        {
            failure = "Capacity must be positive and finite.";
            return false;
        }

        failure = null;
        return true;
    }

    private static LinkDiagram Finish(double length, double freeSpeed, double wave, double jamDensity, double capacity) =>
        new()
        {
            Length = length,
            FreeSpeed = freeSpeed,
            WaveSpeed = wave,
            JamDensity = jamDensity,
            Capacity = capacity,
            Storage = length * jamDensity,
            ForwardDelay = length / freeSpeed,
            BackwardDelay = length / wave,
        };
}

/// <summary>
/// One fixed step for every link. dt divides 600 s. A near-integer quotient is snapped
/// before the ceiling, then the step is shortened until it is at or below every link delay.
/// </summary>
public readonly struct TimeGrid
{
    public const double QuotientSnap = 1e-9;
    public const double MinimumCharacteristic = 1e-4;
    public const int MaximumStepsPerBin = 1_000_000;

    public double RequestedSeconds { get; init; }
    public double StepSeconds { get; init; }
    public int StepsPerBin { get; init; }
    public double ShortestSeconds { get; init; }
    public int ShortestLink { get; init; }

    public static bool TryCompile(ReadOnlySpan<LinkDiagram> links, double requestedSeconds, out TimeGrid grid, out string? failure)
    {
        grid = default;
        if (links.Length == 0)
        {
            failure = "A run needs at least one link.";
            return false;
        }

        if (!double.IsFinite(requestedSeconds) || requestedSeconds <= 0d)
        {
            failure = "The requested time step must be positive and finite.";
            return false;
        }

        var shortest = double.PositiveInfinity;
        var shortestLink = -1;
        for (var index = 0; index < links.Length; index++)
        {
            var link = links[index];
            if (link.Closed)
                continue;
            if (!(link.ForwardDelay > 0d) || !(link.BackwardDelay > 0d) || !double.IsFinite(link.ForwardDelay) || !double.IsFinite(link.BackwardDelay))
            {
                failure = $"Link {index} has a non-finite travel delay.";
                return false;
            }

            var characteristic = Math.Min(link.ForwardDelay, link.BackwardDelay);
            if (characteristic < shortest)
            {
                shortest = characteristic;
                shortestLink = index;
            }
        }

        if (shortestLink < 0)
            shortest = requestedSeconds;

        if (shortest < MinimumCharacteristic)
        {
            failure = $"Link {shortestLink} has a characteristic time of {shortest} s. That step is too small to allocate, and the link was not dropped.";
            return false;
        }

        var limit = Math.Min(requestedSeconds, shortest);
        var quotient = RoadFlow.BinSeconds / limit;
        var nearest = Math.Round(quotient);
        if (Math.Abs(quotient - nearest) <= QuotientSnap * Math.Max(1d, nearest))
            quotient = nearest;
        var steps = Math.Max(1, (int)Math.Ceiling(quotient - 1e-15));
        if (steps > MaximumStepsPerBin)
        {
            failure = $"Link {shortestLink} would need {steps} steps per 10 minutes. That step is too small to allocate, and the link was not dropped.";
            return false;
        }

        var dt = RoadFlow.BinSeconds / steps;
        var guard = 0;
        while (dt > requestedSeconds * (1d + 1e-9) + 1e-12 || (shortestLink >= 0 && dt > shortest * (1d + 1e-9) + 1e-12))
        {
            steps++;
            dt = RoadFlow.BinSeconds / steps;
            if (++guard > 8 || steps > MaximumStepsPerBin)
            {
                failure = $"No causal step at or below {requestedSeconds} s fits the shortest delay of {shortest} s.";
                return false;
            }
        }

        grid = new TimeGrid
        {
            RequestedSeconds = requestedSeconds,
            StepSeconds = dt,
            StepsPerBin = steps,
            ShortestSeconds = shortestLink < 0 ? 0d : shortest,
            ShortestLink = shortestLink,
        };
        failure = null;
        return true;
    }
}

/// <summary>Vehicles that may enter or leave one link during a single step.</summary>
public readonly struct LinkBudget
{
    public double Sending { get; init; }
    public double Receiving { get; init; }

    /// <summary>
    /// Classical triangular budgets. A raw value below minus the link tolerance fails.
    /// A smaller negative value is clamped and counted as a guard hit.
    /// </summary>
    public static bool TryCompute(
        double admittedDelayed, double dischargedNow, double dischargedDelayed, double admittedNow,
        double capacityStep, double storage, double tolerance,
        out LinkBudget budget, out bool guard, out string? failure)
    {
        budget = default;
        guard = false;
        var sendingRaw = admittedDelayed - dischargedNow;
        var receivingRaw = dischargedDelayed + storage - admittedNow;
        if (sendingRaw < -tolerance || receivingRaw < -tolerance)
        {
            failure = $"A raw budget is negative (sending {sendingRaw}, receiving {receivingRaw}).";
            return false;
        }

        if (sendingRaw < 0d)
        {
            sendingRaw = 0d;
            guard = true;
        }

        if (receivingRaw < 0d)
        {
            receivingRaw = 0d;
            guard = true;
        }

        var sending = Math.Min(capacityStep, sendingRaw);
        var receiving = Math.Min(capacityStep, receivingRaw);
        var inventory = admittedNow - dischargedNow;
        var room = storage - inventory;
        if (sending > inventory + tolerance || receiving > room + tolerance)
        {
            failure = $"A budget exceeds the physical stock (sending {sending} of {inventory}, receiving {receiving} of {room}).";
            return false;
        }

        if (sending > inventory)
        {
            sending = Math.Max(0d, inventory);
            guard = true;
        }

        if (receiving > room)
        {
            receiving = Math.Max(0d, room);
            guard = true;
        }

        budget = new LinkBudget { Sending = sending, Receiving = receiving };
        failure = null;
        return true;
    }
}

/// <summary>Tolerances for the scalar link-transmission checks. Machine epsilon is the binary64 unit roundoff.</summary>
public static class LinkTolerance
{
    public const double MachineEpsilon = 2.2204460492503131e-16;

    public static double Link(double admitted, double discharged, double storage)
    {
        var scale = 1d;
        if (admitted > scale)
            scale = admitted;
        if (discharged > scale)
            scale = discharged;
        if (storage > scale)
            scale = storage;
        return Math.Max(1e-9, 32d * MachineEpsilon * scale);
    }

    public static double Network(double offered) => Math.Max(1e-7, 1e-10 * Math.Abs(offered));
}
