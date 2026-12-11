namespace Megablock;

internal readonly record struct PhysicalStepRequest(bool Source, int QueueIndex, int Slot,
    int FromLink, int ToLink, int Group, int Destination, byte Purpose, byte Leg,
    double Available, double BeforeSignal, double AfterSignal, double AfterService,
    double BeforeReceiver, double Actual);

public sealed record TrafficReport
{
    public TrafficTimeAccounting Time { get; init; } = null!;
    public double[] BinArrivals { get; init; } = Array.Empty<double>();
    public double[] EndQueueByLink { get; init; } = Array.Empty<double>();
    public double[] RoadTime { get; init; } = Array.Empty<double>();
    public TrafficStamp Stamp { get; init; }
    public TrafficMode Mode { get; init; }
    public int WarmupDays { get; init; }
    public ActivityReport? Activity { get; init; }
    public double Unserviceable { get; init; }
    public double Intrablock { get; init; }
    public double PolicyRejected { get; init; }
    public bool Failed { get; init; }
    public string Failure { get; init; } = "";
    public bool Cancelled { get; init; }
    public int CompletedBins { get; init; }
    public double StepSeconds { get; init; }
    public int LimitingLink { get; init; }
    public int StepsPerBin { get; init; }
    public int LinkCount { get; init; }
    public int SlotCount { get; init; }
    public int LinkSlots { get; init; }
    public long EstimatedBytes { get; init; }
    public double SetupSeconds { get; init; }
    public double ElapsedSeconds { get; init; }
    public double ScheduleSeconds { get; init; }
    public double PhysicsSeconds { get; init; }
    public double Scheduled { get; init; }
    public double Initial { get; init; }
    public double Arrivals { get; init; }
    public double Road { get; init; }
    public double Queued { get; init; }
    public double Roundoff { get; init; }
    public double QueueVehicleSeconds => Time.Total.QueueVehicleSeconds;
    public double MaxResidual { get; init; }
    public int FallbackSteps { get; init; }
    public int PeakLiveSlots { get; init; }
    public long CommodityVisits { get; init; }
    public long TransitionApplies { get; init; }
    public long NodeRequests { get; init; }
    public int[] LiveAtBin { get; init; } = Array.Empty<int>();
    public double[] Discharge { get; init; } = Array.Empty<double>();
    public double[] Admitted { get; init; } = Array.Empty<double>();
    public double[] EndStock { get; init; } = Array.Empty<double>();
    public double[] Storage { get; init; } = Array.Empty<double>();
    public double[] ArrivalsByKey { get; init; } = Array.Empty<double>();

    public double Residual => Scheduled + Initial - (Road + Queued + Arrivals + Roundoff);

    public double DischargeOf(int link, int bin) => At(Discharge, link, bin);

    public double AdmittedOf(int link, int bin) => At(Admitted, link, bin);

    public double EndStockOf(int link, int bin) => At(EndStock, link, bin);

    public double DischargePerHour(int link, int bin) => DischargeOf(link, bin) * TrafficSettings.StepsPerHour;
    public double MeanOccupancy(int link, int bin) => (uint)link < (uint)Storage.Length && Storage[link] > 0
        ? At(RoadTime, link, bin) / (RoadFlow.BinSeconds * Storage[link]) : double.NaN;

    public double Arrival(int destination, byte purpose, byte leg)
    {
        var index = ((destination * 2 + purpose) * 2) + leg;
        return (uint)index >= (uint)ArrivalsByKey.Length ? 0d : ArrivalsByKey[index];
    }

    private double At(double[] values, int link, int bin)
    {
        if (bin < 0 || bin >= TrafficSettings.Steps || LinkCount <= 0)
            return 0d;
        var index = link * TrafficSettings.Steps + bin;
        return (uint)index >= (uint)values.Length ? 0d : values[index];
    }
}
