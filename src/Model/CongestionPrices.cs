using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>One set of choice penalties per solve. Work profiles weight
/// metered overload separately for each direction. Units are utility-equivalent
/// seconds per work trip. No charge enters a journey time or a pay ledger.</summary>
internal sealed class CongestionPrices
{
    internal const double Ceiling = P.Solver.PriceCeiling;
    internal const double DefaultGain = P.Solver.PriceGain;
    internal GateDelay[] Gates { get; }
    internal double[][] ByHome { get; }
    internal int Active { get; private set; }
    internal double MaxChange { get; private set; }
    private readonly double _step;

    internal CongestionPrices(WorkAccess free, int gates, double gain = DefaultGain)
    {
        Gates = new GateDelay[gates];
        ByHome = free.Workforce.Select(w => w > 0 ? new double[free.Jobs.Length] : Array.Empty<double>()).ToArray();
        var s = free.Settings;
        _step = gain * TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
    }

    // A leaky projected update prevents runaway prices on a cut with no
    // alternatives. The shared signal must fade when spare capacity returns.
    internal void Update(Pressure[] resources)
    {
        Active = 0;
        MaxChange = 0;
        for (int i=0; i<Gates.Length; i++)
        {
            var old = Gates[i];
            var excess = resources[i].WorkExcess;
            double Step(double prior, double share) =>
                Math.Clamp(.8*prior + _step*share,0,Ceiling);
            var next = new GateDelay(Step(old.Out,excess.Out),Step(old.Back,excess.Back));
            if (!double.IsFinite(next.Out+next.Back)) throw new InvalidOperationException("Invalid congestion price.");
            if (next.Out+next.Back>0) Active++;
            MaxChange = Math.Max(MaxChange,Math.Max(Math.Abs(next.Out-old.Out),Math.Abs(next.Back-old.Back)));
            Gates[i] = next;
        }
    }

    internal double Mean(Employment assigned)
    {
        double total=0, workers=0;
        for (int h=0; h<ByHome.Length; h++)
            foreach (var (j,w) in assigned.Workplaces[h])
            {
                total += w*ByHome[h][j];
                workers += w;
            }
        return workers > 0 ? total/workers : 0;
    }
}
