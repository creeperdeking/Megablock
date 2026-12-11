namespace Megablock;

public sealed class TourRoute
{
    public int Home { get; init; }
    public int Activity { get; init; }
    public bool Work { get; init; }
    public double Daily { get; init; }
    public (int Link, double Fraction)[] Depart { get; init; } = Array.Empty<(int, double)>();
    public (int Link, double Fraction)[] ReturnDepart { get; init; } = Array.Empty<(int, double)>();
    public Dictionary<int, (int Link, double Fraction)[]> OutAt { get; init; } = new();
    public Dictionary<int, (int Link, double Fraction)[]> BackAt { get; init; } = new();
}

/// <summary>
/// Fixed equal-time routes for one static assignment. Link totals match the static pour.
/// Turn totals at a fork that mixes several destinations can differ from Movement.Daily,
/// which attributes the mixed stream by the product of its marginals.
/// </summary>
public sealed class RoutePlan
{
    public TourRoute[] Tours { get; init; } = Array.Empty<TourRoute>();
    public double[] WorkOut { get; init; } = Array.Empty<double>();
    public double[] WorkBack { get; init; } = Array.Empty<double>();
    public double[] ShopOut { get; init; } = Array.Empty<double>();
    public double[] ShopBack { get; init; } = Array.Empty<double>();
    public double Unserviceable { get; init; }
}

public sealed class DynamicProgress
{
    private int _total;
    private int _completed;
    public int TotalSteps => Volatile.Read(ref _total);
    public int Completed => Volatile.Read(ref _completed);
    public int StepsPerBin { get; private set; }
    private volatile bool _cancelled;
    public bool Cancelled => _cancelled;
    public void Cancel() => _cancelled = true;

    public void Prepare(int totalSteps, int stepsPerBin)
    {
        StepsPerBin = stepsPerBin;
        Volatile.Write(ref _total, totalSteps);
    }

    public void AdvanceTo(int completed) => Volatile.Write(ref _completed, completed);
}

public enum TrafficMode { OutboundOnly, ActivityDay }

public enum BoundaryKind { Admission, Arrival, DirectArrival }

public readonly record struct BoundaryEvent(BoundaryKind Kind, double EndSeconds, int AccessLink,
    int Destination, byte Purpose, byte Leg, double Vehicles, int Slot = -1, int Step = -1, int Tour = -1);

public static class TrafficSimulation
{
    public static double ThroughBudget(double green, double dt) => Math.Max(0d, green) * Math.Max(0d, dt);

    public static double LeftBudget(double green, double dt) => 0.5d * ThroughBudget(green, dt);

    public static TrafficReport Run(TrafficDemandResult demand, TrafficSettings settings,
        DynamicProgress? progress = null, Action<BoundaryEvent>? observe = null,
        TrafficMode mode = TrafficMode.OutboundOnly, int warmupDays = 0)
    {
        if (warmupDays is < 0 or > 1 || (mode != TrafficMode.ActivityDay && warmupDays != 0))
            throw new ArgumentOutOfRangeException(nameof(warmupDays));
        var input = PhysicalRunInput.Compile(demand, settings.Snapshot(),
            new PhysicalOptions { ActivityDay = mode == TrafficMode.ActivityDay });
        if (input.Failure != null)
            return new TrafficReport { Mode = mode, WarmupDays = warmupDays, Stamp = demand.Stamp, Failed = true, Failure = input.Failure };
        var run = new MulticommodityLtmRun(input, new LtmOptions { Observe = observe, WarmupDays = warmupDays });
        progress?.Prepare((1 + warmupDays) * TrafficSettings.Steps * run.Grid.StepsPerBin, run.Grid.StepsPerBin);
        int step = 0;
        while (true)
        {
            if (progress?.Cancelled == true)
                return new TrafficReport { Mode = mode, WarmupDays = warmupDays, Stamp = demand.Stamp, Cancelled = true };
            if (!run.Advance()) return run.Finish();
            progress?.AdvanceTo(++step);
        }
    }
}
