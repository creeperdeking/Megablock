namespace Megablock;

/// <summary>
/// Conditional free-flow profiles on one destination DAG. Capacity is assumed nonbinding.
/// Mass that would exit after the horizon stays in transit. It is not wrapped into the morning.
/// Off-road origin-connector time is not included in these road profiles.
/// </summary>
public static class FreeFlowProfile
{
    public sealed class Result
    {
        public RateInterval[] Sink { get; init; } = Array.Empty<RateInterval>();
        public RateInterval[] Direct { get; init; } = Array.Empty<RateInterval>();
        public RateInterval[][] Entry { get; init; } = Array.Empty<RateInterval[]>();
        public RateInterval[][] Exit { get; init; } = Array.Empty<RateInterval[]>();
        public double[] TransitExposure { get; init; } = Array.Empty<double>();
        public double[] EndTransit { get; init; } = Array.Empty<double>();
        public double Offered { get; init; }
        public double SinkMass { get; init; }
        public double DirectMass { get; init; }
        public double EndTransitMass { get; init; }
        public double Lost { get; init; }
        public double EarliestSeconds { get; init; }
        public bool Early { get; init; }
        public StudyClaim Claim { get; init; } = StudyClaim.ConditionalFreeFlow;
    }

    public static Result Propagate(
        BoulevardGraph graph, int origin, int destination, IReadOnlyList<RateInterval> departure, double horizon) =>
        Propagate(graph, DestinationRouting.Compile(graph, new[] { destination }), origin, destination, departure, horizon);

    public static Result Propagate(
        BoulevardGraph graph, DestinationRouting routing, int origin, int destination,
        IReadOnlyList<RateInterval> departure, double horizon)
    {
        if (!(horizon > 0d))
            throw new ArgumentException("The horizon must be positive.");
        var entry = new List<RateInterval>[graph.Links.Length];
        for (var link = 0; link < entry.Length; link++)
            entry[link] = new List<RateInterval>();
        var offered = RateSegments.Integral(departure, 0d, horizon);
        var plan = routing.Departure(graph, origin, destination);
        if (plan.Unserved > 0d)
        {
            return new Result
            {
                Offered = offered,
                Lost = offered,
                EarliestSeconds = double.PositiveInfinity,
                Entry = Empty(graph.Links.Length),
                Exit = Empty(graph.Links.Length),
                TransitExposure = new double[graph.Links.Length],
                EndTransit = new double[graph.Links.Length],
            };
        }

        foreach (var (link, fraction) in plan.Roads)
        {
            if (fraction > 0d && (uint)link < (uint)entry.Length)
                entry[link].AddRange(RateSegments.Scale(departure, fraction));
        }

        var connector = (uint)destination < (uint)graph.Gates.Length ? graph.Gates[destination].ConnectorSeconds : 0d;
        var direct = plan.ZeroRoad > 0d
            ? RateSegments.Shift(RateSegments.Scale(departure, plan.ZeroRoad), Math.Max(0d, connector))
            : Array.Empty<RateInterval>();
        var earliest = Earliest(graph, routing, origin, destination);
        return Complete(graph, routing, destination, entry, direct, offered, earliest, earliest, horizon);
    }

    public static Result PropagateInjected(
        BoulevardGraph graph, DestinationRouting routing, int destination,
        IReadOnlyList<(int Link, RateInterval[] Profile)> injections, RateInterval[] direct, double horizon)
    {
        if (!(horizon > 0d))
            throw new ArgumentException("The horizon must be positive.");
        var entry = new List<RateInterval>[graph.Links.Length];
        for (var link = 0; link < entry.Length; link++)
            entry[link] = new List<RateInterval>();
        var offered = RateSegments.Integral(direct, 0d, horizon);
        var earliest = double.PositiveInfinity;
        foreach (var (link, profile) in injections)
        {
            if ((uint)link >= (uint)entry.Length || profile.Length == 0)
                continue;
            entry[link].AddRange(profile);
            offered += RateSegments.Integral(profile, 0d, horizon);
            earliest = Math.Min(earliest, routing.RemainingSeconds(destination, graph.Links[link].From));
        }

        if (double.IsPositiveInfinity(earliest))
            earliest = 0d;
        return Complete(graph, routing, destination, entry, direct, offered, earliest, 0d, horizon);
    }

    private static Result Complete(
        BoulevardGraph graph, DestinationRouting routing, int destination,
        List<RateInterval>[] entry, RateInterval[] direct, double offered, double earliest, double directEarliest, double horizon)
    {
        var connector = (uint)destination < (uint)graph.Gates.Length ? graph.Gates[destination].ConnectorSeconds : 0d;
        var sink = new List<RateInterval>();
        var lost = 0d;
        var order = Enumerable.Range(0, graph.Links.Length)
            .Where(link => !double.IsPositiveInfinity(routing.RemainingSeconds(destination, graph.Links[link].From)))
            .OrderByDescending(link => routing.RemainingSeconds(destination, graph.Links[link].From))
            .ThenBy(link => link)
            .ToArray();
        var exit = new RateInterval[graph.Links.Length][];
        for (var index = 0; index < order.Length; index++)
        {
            var link = order[index];
            var incoming = RateSegments.Normalize(entry[link]);
            entry[link].Clear();
            entry[link].AddRange(incoming);
            var tau = graph.Links[link].TimeSeconds;
            if (!(tau > 0d) || incoming.Length == 0)
            {
                exit[link] = Array.Empty<RateInterval>();
                continue;
            }

            var departed = RateSegments.Shift(incoming, tau);
            exit[link] = departed;
            var node = graph.Links[link].To;
            var choices = routing.Choices(destination, node).ToArray();
            if (choices.Length == 0)
            {
                lost += RateSegments.Cumulative(departed, horizon);
                continue;
            }

            var consumed = Array.Empty<RateInterval>();
            for (var choice = 0; choice < choices.Length; choice++)
            {
                var part = choice == choices.Length - 1
                    ? RateSegments.Subtract(departed, consumed)
                    : RateSegments.Scale(departed, choices[choice].Probability);
                if (choice < choices.Length - 1)
                    consumed = RateSegments.Sum(consumed, part);
                var next = choices[choice].Link;
                if (next < 0)
                    sink.AddRange(RateSegments.Shift(part, Math.Max(0d, connector)));
                else if ((uint)next < (uint)entry.Length)
                    entry[next].AddRange(part);
                else
                    lost += RateSegments.Cumulative(part, horizon);
            }
        }

        for (var link = 0; link < exit.Length; link++)
            exit[link] ??= Array.Empty<RateInterval>();
        var entries = new RateInterval[graph.Links.Length][];
        var exposure = new double[graph.Links.Length];
        var resident = new double[graph.Links.Length];
        for (var link = 0; link < graph.Links.Length; link++)
        {
            entries[link] = RateSegments.Normalize(entry[link]);
            var transit = RateSegments.Transit(entries[link], exit[link], horizon);
            exposure[link] = transit.Exposure;
            resident[link] = transit.EndStock;
        }

        var sinkProfile = RateSegments.Normalize(sink);
        var early = sinkProfile.Any(piece => piece.Rate > 0d && piece.Start < earliest - 1e-6)
            || direct.Any(piece => piece.Rate > 0d && piece.Start < directEarliest - 1e-6);
        return new Result
        {
            Sink = sinkProfile,
            Direct = direct,
            Entry = entries,
            Exit = exit,
            TransitExposure = exposure,
            EndTransit = resident,
            Offered = offered,
            SinkMass = RateSegments.Integral(sinkProfile, 0d, horizon),
            DirectMass = RateSegments.Integral(direct, 0d, horizon),
            EndTransitMass = resident.Sum(),
            Lost = lost,
            EarliestSeconds = earliest,
            Early = early,
        };
    }

    private static double Earliest(BoulevardGraph graph, DestinationRouting routing, int origin, int destination)
    {
        if ((uint)origin >= (uint)graph.Gates.Length)
            return double.PositiveInfinity;
        var best = double.PositiveInfinity;
        foreach (var access in graph.Gates[origin].AccessNodes)
            best = Math.Min(best, routing.RemainingSeconds(destination, access));
        return best;
    }

    private static RateInterval[][] Empty(int count)
    {
        var profiles = new RateInterval[count][];
        for (var index = 0; index < count; index++)
            profiles[index] = Array.Empty<RateInterval>();
        return profiles;
    }
}

public sealed class ServiceResource
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public int Owner { get; init; }
    public string Units { get; init; } = "veh/s";
    public double Rate { get; init; }
    public int[] Incidents { get; init; } = Array.Empty<int>();
}

/// <summary>
/// Shared service resources. Opposing approaches stay separate even when a phase plan gives them green together.
/// Rates are nominal screening capacities. They are not measured LTM grants.
/// </summary>
public static class ResourceCatalog
{
    public static ServiceResource[] Compile(
        BoulevardGraph graph, Junction[] junctions, double[]? leftGreen, double[]? throughGreen)
    {
        var list = new List<ServiceResource>(graph.Links.Length * 2);
        for (var link = 0; link < graph.Links.Length; link++)
        {
            var rate = graph.Links[link].CapacityPerHour / 3600d;
            list.Add(Resource("link-send:" + link, "link-discharge", link, rate, link));
            list.Add(Resource("link-recv:" + link, "link-entrance", link, rate, link));
        }

        if (junctions != null && leftGreen != null && throughGreen != null)
        {
            foreach (var junction in junctions)
            {
                foreach (var approach in junction.Approaches)
                {
                    var link = approach.IncomingLink;
                    if ((uint)link >= (uint)leftGreen.Length || (uint)link >= (uint)throughGreen.Length)
                        continue;
                    var leftTargets = approach.Movements
                        .Where(move => move.Kind is TurnKind.Left or TurnKind.UTurn)
                        .Select(move => move.ToLink).ToArray();
                    var throughTargets = approach.Movements
                        .Where(move => move.Kind is TurnKind.Through or TurnKind.Right)
                        .Select(move => move.ToLink).ToArray();
                    list.Add(new ServiceResource
                    {
                        Id = "left:" + link,
                        Kind = "approach-left",
                        Owner = link,
                        Rate = Math.Max(0d, leftGreen[link]) * IntersectionModel.LeftTurnLanes
                            * IntersectionModel.SaturationFlowPerLane / 3600d,
                        Incidents = leftTargets,
                    });
                    list.Add(new ServiceResource
                    {
                        Id = "through:" + link,
                        Kind = "approach-through",
                        Owner = link,
                        Rate = Math.Max(0d, throughGreen[link]) * IntersectionModel.ThroughLanes
                            * IntersectionModel.SaturationFlowPerLane / 3600d,
                        Incidents = throughTargets,
                    });
                }
            }
        }

        return list.OrderBy(resource => resource.Id, StringComparer.Ordinal).ToArray();
    }

    private static ServiceResource Resource(string id, string kind, int owner, double rate, int incident) =>
        new() { Id = id, Kind = kind, Owner = owner, Rate = rate, Incidents = new[] { incident } };
}
