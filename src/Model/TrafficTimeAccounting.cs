namespace Megablock;

/// <summary>Discrete vehicle-seconds. Endpoints exclude parking and zero-road trips.</summary>
public struct TrafficTime
{
    public double LegacyRawQueueSeconds { get; private set; }
    public double HeldEndQueueSeconds { get; private set; }
    public double QueueVehicleSeconds { get; private set; }
    public double LegacyRoadSeconds { get; private set; }
    public double RoadVehicleSeconds { get; private set; }
    public double TotalSeconds => RoadVehicleSeconds + QueueVehicleSeconds;

    public void AddQueue(double h, double before, double offeredStock, double after)
    {
        LegacyRawQueueSeconds += h * offeredStock;
        HeldEndQueueSeconds += h * after;
        QueueVehicleSeconds += h * 0.5 * (before + after);
    }

    public void AddRoad(double h, double before, double after)
    {
        LegacyRoadSeconds += h * before;
        RoadVehicleSeconds += h * 0.5 * (before + after);
    }
}

/// <summary>One accumulator per cold run. Record each live source, including its last draining step.</summary>
public sealed class TrafficTimeAccounting
{
    private readonly double[] _previous;
    private double _road;
    public TrafficTime Total;
    public readonly TrafficTime[] BySource;
    public readonly TrafficTime[] Bins;
    public readonly double[] EndQueue;
    public readonly double[] EndRoad;
    public readonly double[] PeakQueue;
    public double Direct { get; internal set; }
    public double SourceAdmitted { get; internal set; }
    public double QueueCleanup { get; internal set; }

    public TrafficTimeAccounting(int sources, int bins, double initialRoad = 0)
    {
        _previous = new double[sources];
        BySource = new TrafficTime[sources];
        Bins = new TrafficTime[bins];
        EndQueue = new double[bins];
        EndRoad = new double[bins];
        PeakQueue = new double[bins];
        _road = initialRoad;
    }

    internal void BeginWindow()
    {
        Total = default;
        Direct = SourceAdmitted = QueueCleanup = 0;
        Array.Clear(BySource);
        Array.Clear(Bins);
        Array.Clear(PeakQueue);
        Array.Clear(EndRoad);
        Array.Clear(EndQueue);
        // Keep _previous and _road for the first trapezoid after midnight.
    }

    public void Queue(int bin, int source, double h, double available, double held)
    {
        var before = _previous[source];
        BySource[source].AddQueue(h, before, available, held);
        Bins[bin].AddQueue(h, before, available, held);
        Total.AddQueue(h, before, available, held);
        _previous[source] = held;
    }

    public void Commit(int bin, double h, double road, double held)
    {
        Total.AddRoad(h, _road, road);
        Bins[bin].AddRoad(h, _road, road);
        EndRoad[bin] = _road = road;
        EndQueue[bin] = held;
        PeakQueue[bin] = Math.Max(PeakQueue[bin], held);
    }

    // With a fixed grid the interior endpoints cancel, leaving this exact bin correction.
    public static double Trapezoid(double preStepSeconds, double h, double start, double end) =>
        preStepSeconds + 0.5 * h * (end - start);
}
