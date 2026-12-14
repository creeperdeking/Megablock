using P = Megablock.SimulationParameters;
namespace Megablock;

public enum TurnKind
{
    Left,
    Through,
    Right,
    UTurn,
}

/// <summary>
/// One corner where three or more boulevard legs meet. Mid-block access points are not junctions.
/// </summary>
public sealed class Junction
{
    public int Node { get; init; }
    public Approach[] Approaches { get; init; } = Array.Empty<Approach>();
}

public sealed class Approach
{
    public int IncomingLink { get; init; }
    public int ThroughLanes { get; init; } = IntersectionModel.ThroughLanes;
    public double Heading { get; init; }
}

/// <summary>
/// Signal timing for variable-width approaches with a dedicated left-turn lane.
/// Opposing through movements share a phase, and opposing lefts share another. Green follows the
/// busiest lane in each phase, so every branch changes the crossing's saturation.
/// </summary>
public static class IntersectionModel
{
    public const int ThroughLanes = P.Roads.ThroughLanes;
    public const int LeftTurnLanes = P.Roads.LeftTurnLanes;
    public const double SaturationFlowPerLane = P.Roads.SaturationFlowPerLane;
    public const double RunningCapacityPerHour = ThroughLanes * SaturationFlowPerLane;
    public const double LostSecondsPerPhase = P.Roads.LostSecondsPerPhase;
    public const double MinimumCycleSeconds = P.Roads.MinimumCycleSeconds;
    public const double MaximumCycleSeconds = P.Roads.MaximumCycleSeconds;
    private const double WebsterStartupSeconds = P.Roads.WebsterStartupSeconds;
    private const double OppositeTolerance = P.Roads.OppositeTolerance;

    public static Junction[] Build(BoulevardGraph graph)
    {
        var junctions = new List<Junction>();
        for (var node = 0; node < graph.Nodes.Length; node++)
        {
            if (graph.Incoming[node].Length < 3)
                continue;
            var approaches = new List<Approach>();
            foreach (var link in graph.Incoming[node])
            {
                var edge = graph.Links[link];
                if (edge.Kind != RoadKind.Boulevard) continue;
                var from = graph.Nodes[edge.From];
                var at = graph.Nodes[node];
                var dx = at.XCells - from.XCells;
                var dy = at.YCells - from.YCells;
                if (dx * dx + dy * dy < 1e-8)
                    continue;
                approaches.Add(new Approach
                {
                    IncomingLink = link,
                    ThroughLanes = edge.Lanes,
                    Heading = Math.Atan2(dy, dx),
                });
            }

            if (approaches.Count < 3)
                continue;
            approaches.Sort((left, right) => left.Heading.CompareTo(right.Heading));
            junctions.Add(new Junction { Node = node, Approaches = approaches.ToArray() });
        }

        return junctions.ToArray();
    }

    public static TurnKind Classify(double inboundHeading, double outboundHeading)
    {
        var ix = Math.Cos(inboundHeading);
        var iy = Math.Sin(inboundHeading);
        var ox = Math.Cos(outboundHeading);
        var oy = Math.Sin(outboundHeading);
        var angle = Math.Atan2(ix * oy - iy * ox, ix * ox + iy * oy);
        const double through = Math.PI / 4d;
        if (Math.Abs(angle) <= through)
            return TurnKind.Through;
        if (Math.Abs(angle) >= Math.PI - through)
            return TurnKind.UTurn;
        return angle > 0d ? TurnKind.Right : TurnKind.Left;
    }

    /// <summary>
    /// Allocate green time within the cycle limit, including at oversaturated junctions.
    /// </summary>
    public readonly struct ApproachService
    {
        public int IncomingLink { get; init; }
        public int ThroughLanes { get; init; }
        public double CycleSeconds { get; init; }
        public double LeftGreen { get; init; }
        public double ThroughGreen { get; init; }
        public double ThroughCapacity(double perLane) => ThroughGreen * perLane * ThroughLanes;
        public bool Infeasible { get; init; }
    }

    public static ApproachService[] SignalService(Junction junction,
        Func<int, (double Left, double Through)> demandPerHour)
    {
        var count = junction.Approaches.Length;
        var yLeft = new double[count];
        var yThrough = new double[count];
        for (var index = 0; index < count; index++)
        {
            var (left, moving) = demandPerHour(junction.Approaches[index].IncomingLink);
            yLeft[index] = left / (LeftTurnLanes * SaturationFlowPerLane);
            yThrough[index] = moving / (junction.Approaches[index].ThroughLanes * SaturationFlowPerLane);
        }

        var used = new bool[count];
        var leftPhase = new int[count];
        var throughPhase = new int[count];
        Array.Fill(leftPhase, -1);
        Array.Fill(throughPhase, -1);
        var phaseFlow = new List<double>();
        for (var index = 0; index < count; index++)
        {
            if (used[index])
                continue;
            var pair = -1;
            var best = OppositeTolerance;
            for (var other = index + 1; other < count; other++)
            {
                if (used[other])
                    continue;
                var deviation = Math.Abs(Separation(junction.Approaches[index].Heading, junction.Approaches[other].Heading) - Math.PI);
                if (deviation >= best)
                    continue;
                best = deviation;
                pair = other;
            }

            used[index] = true;
            if (pair >= 0)
                used[pair] = true;
            var criticalLeft = pair >= 0 ? Math.Max(yLeft[index], yLeft[pair]) : yLeft[index];
            var criticalThrough = pair >= 0 ? Math.Max(yThrough[index], yThrough[pair]) : yThrough[index];
            if (criticalLeft > 1e-8)
            {
                leftPhase[index] = phaseFlow.Count;
                if (pair >= 0)
                    leftPhase[pair] = phaseFlow.Count;
                phaseFlow.Add(criticalLeft);
            }

            if (criticalThrough > 1e-8)
            {
                throughPhase[index] = phaseFlow.Count;
                if (pair >= 0)
                    throughPhase[pair] = phaseFlow.Count;
                phaseFlow.Add(criticalThrough);
            }
        }

        var critical = 0d;
        foreach (var flow in phaseFlow)
            critical += flow;
        var phases = phaseFlow.Count;
        var lost = phases * LostSecondsPerPhase;
        double available, cycle = MaximumCycleSeconds;
        var infeasible = false;
        if (phases == 0 || critical <= 1e-12)
        {
            available = 0d;
        }
        else if (lost >= MaximumCycleSeconds - 1e-6)
        {
            available = 0d;
            infeasible = true;
        }
        else if (critical >= 1d)
        {
            available = 1d - lost / MaximumCycleSeconds;
        }
        else
        {
            var unconstrained = (1.5d * lost + WebsterStartupSeconds) / (1d - critical);
            cycle = Math.Clamp(unconstrained, MinimumCycleSeconds, MaximumCycleSeconds);
            if (lost >= cycle - 1e-6)
                cycle = MaximumCycleSeconds;
            available = lost >= cycle - 1e-6 ? 0d : 1d - lost / cycle;
            if (available <= 0d)
                infeasible = true;
        }

        var service = new ApproachService[count];
        for (var index = 0; index < count; index++)
        {
            service[index] = new ApproachService
            {
                IncomingLink = junction.Approaches[index].IncomingLink,
                ThroughLanes = junction.Approaches[index].ThroughLanes,
                CycleSeconds = phases > 0 ? cycle : 0,
                LeftGreen = Share(leftPhase[index], phaseFlow, critical, available),
                ThroughGreen = Share(throughPhase[index], phaseFlow, critical, available),
                Infeasible = infeasible,
            };
        }

        return service;
    }

    private static double Share(int phase, List<double> phaseFlow, double critical, double available)
    {
        if (phase < 0 || critical <= 1e-12 || available <= 0d)
            return 0d;
        return available * phaseFlow[phase] / critical;
    }

    private static double Separation(double left, double right)
    {
        var turn = Math.Abs(left - right) % (Math.PI * 2d);
        return turn > Math.PI ? Math.PI * 2d - turn : turn;
    }
}
