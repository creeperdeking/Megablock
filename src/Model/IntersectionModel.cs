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
    public double Heading { get; init; }
    public Movement[] Movements { get; set; } = Array.Empty<Movement>();
}

public sealed class Movement
{
    public int ToLink { get; init; }
    public TurnKind Kind { get; init; }
    public EdgeVolume Daily;
}

public readonly struct ApproachResult
{
    public int IncomingLink { get; init; }
    public double Heading { get; init; }
    public double LeftPerHour { get; init; }
    public double ThroughPerHour { get; init; }
    public double RightPerHour { get; init; }
    public double LeftSaturation { get; init; }
    public double ThroughSaturation { get; init; }
}

public sealed class JunctionResult
{
    public double Saturation { get; init; }
    public double CriticalRatio { get; init; }
    public double CycleSeconds { get; init; }
    public int Phases { get; init; }
    public ApproachResult[] Approaches { get; init; } = Array.Empty<ApproachResult>();
}

/// <summary>
/// Signal timing for a 4-lane boulevard (two through lanes each way) with a dedicated left-turn lane.
/// Opposing through movements share a phase, and opposing lefts share another. Green follows the
/// busiest lane in each phase, so every branch changes the crossing's saturation.
/// </summary>
public static class IntersectionModel
{
    public const int ThroughLanes = 2;
    public const int LeftTurnLanes = 1;
    public const double SaturationFlowPerLane = 1800d;
    public const double RunningCapacityPerHour = ThroughLanes * SaturationFlowPerLane;
    public const double LostSecondsPerPhase = 4d;
    public const double MinimumCycleSeconds = 60d;
    public const double MaximumCycleSeconds = 150d;
    private const double WebsterStartupSeconds = 5d;
    private const double OppositeTolerance = 0.6d;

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
                var from = graph.Nodes[edge.From];
                var at = graph.Nodes[node];
                var dx = at.XCells - from.XCells;
                var dy = at.YCells - from.YCells;
                if (dx * dx + dy * dy < 1e-8)
                    continue;
                approaches.Add(new Approach
                {
                    IncomingLink = link,
                    Heading = Math.Atan2(dy, dx),
                });
            }

            if (approaches.Count < 3)
                continue;
            approaches.Sort((left, right) => left.Heading.CompareTo(right.Heading));
            foreach (var approach in approaches)
                approach.Movements = MovementsFrom(graph, node, approach, approaches);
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

    public static JunctionResult Evaluate(Junction junction, Func<Movement, double> vehiclesPerHour)
    {
        var count = junction.Approaches.Length;
        var left = new double[count];
        var through = new double[count];
        var right = new double[count];
        var yLeft = new double[count];
        var yThrough = new double[count];
        for (var index = 0; index < count; index++)
        {
            foreach (var movement in junction.Approaches[index].Movements)
            {
                var volume = Math.Max(0d, vehiclesPerHour(movement));
                switch (movement.Kind)
                {
                    case TurnKind.Left:
                    case TurnKind.UTurn:
                        left[index] += volume;
                        break;
                    case TurnKind.Through:
                        through[index] += volume;
                        break;
                    default:
                        right[index] += volume;
                        break;
                }
            }

            yLeft[index] = left[index] / (LeftTurnLanes * SaturationFlowPerLane);
            yThrough[index] = (through[index] + right[index]) / (ThroughLanes * SaturationFlowPerLane);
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
            var criticalLeft = yLeft[index];
            var criticalThrough = yThrough[index];
            if (pair >= 0)
            {
                criticalLeft = Math.Max(criticalLeft, yLeft[pair]);
                criticalThrough = Math.Max(criticalThrough, yThrough[pair]);
            }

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
        double saturation;
        double cycle;
        double available;
        if (phases == 0 || critical <= 1e-12)
        {
            saturation = 0d;
            cycle = 0d;
            available = 1d;
        }
        else if (critical >= 1d)
        {
            saturation = double.PositiveInfinity;
            cycle = MaximumCycleSeconds;
            available = 0d;
        }
        else
        {
            var lost = phases * LostSecondsPerPhase;
            var unconstrained = (1.5d * lost + WebsterStartupSeconds) / (1d - critical);
            cycle = Math.Clamp(unconstrained, MinimumCycleSeconds, MaximumCycleSeconds);
            if (lost >= cycle - 1e-6)
            {
                saturation = double.PositiveInfinity;
                available = 0d;
            }
            else
            {
                available = 1d - lost / cycle;
                saturation = critical / available;
            }
        }

        var approaches = new ApproachResult[count];
        for (var index = 0; index < count; index++)
        {
            var approach = junction.Approaches[index];
            approaches[index] = new ApproachResult
            {
                IncomingLink = approach.IncomingLink,
                Heading = approach.Heading,
                LeftPerHour = left[index],
                ThroughPerHour = through[index],
                RightPerHour = right[index],
                LeftSaturation = Ratio(left[index], LeftTurnLanes, Green(leftPhase[index], phaseFlow, critical, available), saturation),
                ThroughSaturation = Ratio(through[index] + right[index], ThroughLanes, Green(throughPhase[index], phaseFlow, critical, available), saturation),
            };
        }

        return new JunctionResult
        {
            Saturation = saturation,
            CriticalRatio = critical,
            CycleSeconds = cycle,
            Phases = phases,
            Approaches = approaches,
        };
    }

    /// <summary>
    /// Green fractions for stop-line discharge. When the static degree of saturation is infinite,
    /// the dots stay infinite and this still hands out the green that fits in a 150 s cycle.
    /// </summary>
    public readonly struct ApproachService
    {
        public int IncomingLink { get; init; }
        public double LeftGreen { get; init; }
        public double ThroughGreen { get; init; }
        public bool Infeasible { get; init; }
    }

    public static ApproachService[] PhysicalService(Junction junction, Func<Movement, double> vehiclesPerHour,
        Func<int, (double Left, double Through)>? extraPerHour = null)
    {
        var count = junction.Approaches.Length;
        var yLeft = new double[count];
        var yThrough = new double[count];
        for (var index = 0; index < count; index++)
        {
            var left = 0d;
            var moving = 0d;
            foreach (var movement in junction.Approaches[index].Movements)
            {
                var volume = Math.Max(0d, vehiclesPerHour(movement));
                if (movement.Kind is TurnKind.Left or TurnKind.UTurn)
                    left += volume;
                else
                    moving += volume;
            }

            // Fallback demand is already grouped by incoming link and signal phase.
            // Add it once even if several movements share the same phase.
            if (extraPerHour != null)
            {
                var extra = extraPerHour(junction.Approaches[index].IncomingLink);
                left += extra.Left;
                moving += extra.Through;
            }

            yLeft[index] = left / (LeftTurnLanes * SaturationFlowPerLane);
            yThrough[index] = moving / (ThroughLanes * SaturationFlowPerLane);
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
        double available;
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
            var cycle = Math.Clamp(unconstrained, MinimumCycleSeconds, MaximumCycleSeconds);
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

    private static Movement[] MovementsFrom(BoulevardGraph graph, int node, Approach approach, List<Approach> approaches)
    {
        var inbound = graph.Links[approach.IncomingLink];
        var movements = new List<Movement>();
        foreach (var other in approaches)
        {
            if (other.IncomingLink == approach.IncomingLink)
                continue;
            var destination = graph.Links[other.IncomingLink].From;
            var outgoing = LinkTo(graph, node, destination);
            if (outgoing < 0)
                continue;
            var edge = graph.Links[outgoing];
            var from = graph.Nodes[edge.From];
            var to = graph.Nodes[edge.To];
            var heading = Math.Atan2(to.YCells - from.YCells, to.XCells - from.XCells);
            movements.Add(new Movement
            {
                ToLink = outgoing,
                Kind = Classify(approach.Heading, heading),
            });
        }

        if (inbound.Opposite >= 0)
        {
            movements.Add(new Movement
            {
                ToLink = inbound.Opposite,
                Kind = TurnKind.UTurn,
            });
        }

        return movements.ToArray();
    }

    private static int LinkTo(BoulevardGraph graph, int from, int to)
    {
        foreach (var index in graph.Outgoing[from])
        {
            if (graph.Links[index].To == to)
                return index;
        }

        return -1;
    }

    private static double Green(int phase, List<double> phaseFlow, double critical, double available)
    {
        if (phase < 0 || critical <= 1e-12 || available <= 0d)
            return 0d;
        return available * phaseFlow[phase] / critical;
    }

    private static double Ratio(double volume, int lanes, double green, double saturation)
    {
        if (volume <= 1e-8)
            return 0d;
        if (double.IsPositiveInfinity(saturation) || green <= 1e-12)
            return double.PositiveInfinity;
        var capacity = lanes * SaturationFlowPerLane * green;
        return capacity <= 1e-9 ? double.PositiveInfinity : volume / capacity;
    }

    private static double Separation(double left, double right)
    {
        var turn = Math.Abs(left - right) % (Math.PI * 2d);
        return turn > Math.PI ? Math.PI * 2d - turn : turn;
    }
}
