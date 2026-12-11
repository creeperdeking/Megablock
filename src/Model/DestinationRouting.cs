namespace Megablock;

/// <summary>
/// One shortest-path policy per destination block. Every origin that reaches a node
/// uses the same continuation: the uniform distribution over equal-cost suffixes.
/// Free-flow link time is the cost. A near-tie of <see cref="TieSeconds"/> matches the
/// existing path DAG. Counts use log-sum-exp so a large grid does not overflow.
/// </summary>
public sealed class DestinationRouting
{
    public const double TieSeconds = 1e-4;

    private readonly Policy[] _policies;
    private readonly Dictionary<int, int> _index;

    private DestinationRouting(Policy[] policies, Dictionary<int, int> index, double maxSplitError)
    {
        _policies = policies;
        _index = index;
        MaxSplitError = maxSplitError;
    }

    public int Destinations => _policies.Length;
    public double MaxSplitError { get; }

    public static DestinationRouting Compile(BoulevardGraph graph, IEnumerable<int> destinations)
    {
        var policies = new List<Policy>();
        var index = new Dictionary<int, int>();
        var error = 0d;
        foreach (var destination in destinations)
        {
            if ((uint)destination >= (uint)graph.Gates.Length || index.ContainsKey(destination))
                continue;
            var policy = CompileOne(graph, destination, ref error);
            index[destination] = policies.Count;
            policies.Add(policy);
        }

        return new DestinationRouting(policies.ToArray(), index, error);
    }

    public bool Serves(int destination) => _index.ContainsKey(destination);

    public double RemainingSeconds(int destination, int node)
    {
        if (!_index.TryGetValue(destination, out var slot))
            return double.PositiveInfinity;
        var distance = _policies[slot].Distance;
        if ((uint)node >= (uint)distance.Length)
            return double.PositiveInfinity;
        return distance[node];
    }

    public ReadOnlySpan<(int Link, double Probability)> Choices(int destination, int node)
    {
        if (!_index.TryGetValue(destination, out var slot))
            return ReadOnlySpan<(int, double)>.Empty;
        var policy = _policies[slot];
        if ((uint)node >= (uint)policy.Offset.Length - 1)
            return ReadOnlySpan<(int, double)>.Empty;
        var start = policy.Offset[node];
        var count = policy.Offset[node + 1] - start;
        if (count <= 0)
            return ReadOnlySpan<(int, double)>.Empty;
        return policy.Transitions.AsSpan(start, count);
    }

    public DeparturePlan Departure(BoulevardGraph graph, int origin, int destination)
    {
        if (origin == destination || !_index.TryGetValue(destination, out var slot) || (uint)origin >= (uint)graph.Gates.Length)
            return DeparturePlan.Unreachable;
        var policy = _policies[slot];
        var best = double.PositiveInfinity;
        foreach (var access in graph.Gates[origin].AccessNodes)
        {
            if ((uint)access >= (uint)policy.Distance.Length)
                continue;
            best = Math.Min(best, policy.Distance[access]);
        }

        if (double.IsPositiveInfinity(best))
            return DeparturePlan.Unreachable;
        var tied = new List<(int Node, double Log)>();
        foreach (var access in graph.Gates[origin].AccessNodes)
        {
            if ((uint)access >= (uint)policy.Distance.Length)
                continue;
            if (Math.Abs(policy.Distance[access] - best) > TieSeconds)
                continue;
            var log = policy.LogCount[access];
            if (double.IsNegativeInfinity(log) || double.IsNaN(log))
                continue;
            tied.Add((access, log));
        }

        if (tied.Count == 0)
            return DeparturePlan.Unreachable;
        var scale = LogSumExp(tied.ConvertAll(static item => item.Log));
        var weight = new Dictionary<int, double>();
        var zeroRoad = 0d;
        foreach (var (node, log) in tied)
        {
            var share = Math.Exp(log - scale);
            foreach (var (link, probability) in Choices(destination, node))
            {
                var part = share * probability;
                if (part <= 0d)
                    continue;
                if (link < 0)
                    zeroRoad += part;
                else
                    weight[link] = weight.GetValueOrDefault(link) + part;
            }
        }

        if (weight.Count == 0 && zeroRoad <= 0d)
            return DeparturePlan.Unreachable;
        var roads = new (int Link, double Fraction)[weight.Count];
        var cursor = 0;
        foreach (var pair in weight)
            roads[cursor++] = (pair.Key, pair.Value);
        Array.Sort(roads, static (left, right) => left.Link.CompareTo(right.Link));
        var sum = zeroRoad;
        foreach (var (_, fraction) in roads)
            sum += fraction;
        if (roads.Length > 0)
            roads[^1].Fraction += 1d - sum;
        else
            zeroRoad += 1d - sum;
        return new DeparturePlan(roads, Math.Max(0d, zeroRoad), 0d);
    }

    public FlowReplay Replay(BoulevardGraph graph, int origin, int destination, double mass)
    {
        var flow = new double[graph.Links.Length];
        if (mass <= 0d)
            return new FlowReplay(flow, 0d, 0d, 0d);
        var depart = Departure(graph, origin, destination);
        if (depart.Unserved > 0d)
            return new FlowReplay(flow, 0d, 0d, mass);
        var arrived = mass * depart.ZeroRoad;
        var waiting = new double[flow.Length];
        var queued = new bool[flow.Length];
        var queue = new Queue<int>();
        foreach (var (link, fraction) in depart.Roads)
        {
            if (fraction <= 0d || (uint)link >= (uint)flow.Length)
                continue;
            waiting[link] += mass * fraction;
            if (queued[link])
                continue;
            queued[link] = true;
            queue.Enqueue(link);
        }

        var lost = 0d;
        var guard = 0;
        var limit = Math.Max(1, flow.Length * 4);
        while (queue.Count > 0 && guard++ < limit)
        {
            var link = queue.Dequeue();
            queued[link] = false;
            var moving = waiting[link];
            waiting[link] = 0d;
            if (moving <= 0d)
                continue;
            flow[link] += moving;
            var node = graph.Links[link].To;
            var choices = Choices(destination, node);
            if (choices.IsEmpty)
            {
                lost += moving;
                continue;
            }

            foreach (var (next, probability) in choices)
            {
                var part = moving * probability;
                if (part <= 0d)
                    continue;
                if (next < 0)
                {
                    arrived += part;
                    continue;
                }

                if ((uint)next >= (uint)waiting.Length)
                {
                    lost += part;
                    continue;
                }

                waiting[next] += part;
                if (queued[next])
                    continue;
                queued[next] = true;
                queue.Enqueue(next);
            }
        }

        while (queue.Count > 0)
        {
            var link = queue.Dequeue();
            lost += waiting[link];
            waiting[link] = 0d;
        }

        return new FlowReplay(flow, arrived, mass * depart.ZeroRoad, lost);
    }

    private static Policy CompileOne(BoulevardGraph graph, int destination, ref double error)
    {
        var search = graph.Route(destination, towardOrigin: true);
        var count = graph.Nodes.Length;
        var order = new List<int>(count);
        for (var node = 0; node < count; node++)
        {
            if (!double.IsPositiveInfinity(search.Distance[node]))
                order.Add(node);
        }

        order.Sort((left, right) =>
        {
            var compare = search.Distance[left].CompareTo(search.Distance[right]);
            return compare != 0 ? compare : left.CompareTo(right);
        });

        var logCount = new double[count];
        Array.Fill(logCount, double.NegativeInfinity);
        var buckets = new List<(int Link, double Log)>[count];
        var access = new bool[count];
        var connector = graph.Gates[destination].ConnectorSeconds;
        foreach (var node in graph.Gates[destination].AccessNodes)
        {
            if ((uint)node < (uint)count)
                access[node] = true;
        }

        foreach (var node in order)
        {
            var rows = new List<(int Link, double Log)>();
            if (access[node] && Math.Abs(search.Distance[node] - connector) <= TieSeconds)
                rows.Add((-1, 0d));
            foreach (var link in graph.Outgoing[node])
            {
                var edge = graph.Links[link];
                if (edge.TimeSeconds <= 1e-9)
                    continue;
                var next = edge.To;
                var remain = search.Distance[next];
                if ((uint)next >= (uint)count || double.IsPositiveInfinity(remain) || !(search.Distance[node] > remain))
                    continue;
                if (Math.Abs(search.Distance[node] - (edge.TimeSeconds + remain)) > TieSeconds)
                    continue;
                if (double.IsNegativeInfinity(logCount[next]))
                    continue;
                rows.Add((link, logCount[next]));
            }

            if (rows.Count == 0)
                continue;
            rows.Sort(static (left, right) => left.Link.CompareTo(right.Link));
            var logs = new double[rows.Count];
            for (var index = 0; index < rows.Count; index++)
                logs[index] = rows[index].Log;
            var log = LogSumExp(logs);
            logCount[node] = log;
            var raw = 0d;
            for (var index = 0; index < rows.Count; index++)
                raw += Math.Exp(rows[index].Log - log);
            error = Math.Max(error, Math.Abs(raw - 1d));
            buckets[node] = rows;
        }

        var offset = new int[count + 1];
        var total = 0;
        for (var node = 0; node < count; node++)
        {
            offset[node] = total;
            total += buckets[node]?.Count ?? 0;
        }

        offset[count] = total;
        var transitions = new (int Link, double Probability)[total];
        for (var node = 0; node < count; node++)
        {
            var rows = buckets[node];
            if (rows == null)
                continue;
            var cursor = offset[node];
            var sum = 0d;
            for (var index = 0; index < rows.Count; index++)
            {
                var probability = Math.Exp(rows[index].Log - logCount[node]);
                if (index == rows.Count - 1)
                    probability = 1d - sum;
                else
                    sum += probability;
                transitions[cursor++] = (rows[index].Link, probability);
            }
        }

        return new Policy(search.Distance, logCount, offset, transitions);
    }

    private static double LogSumExp(IReadOnlyList<double> logs)
    {
        var max = double.NegativeInfinity;
        foreach (var value in logs)
        {
            if (value > max)
                max = value;
        }

        if (double.IsNegativeInfinity(max))
            return max;
        var sum = 0d;
        foreach (var value in logs)
            sum += Math.Exp(value - max);
        return max + Math.Log(sum);
    }

    private sealed class Policy
    {
        public Policy(double[] distance, double[] logCount, int[] offset, (int Link, double Probability)[] transitions)
        {
            Distance = distance;
            LogCount = logCount;
            Offset = offset;
            Transitions = transitions;
        }

        public double[] Distance { get; }
        public double[] LogCount { get; }
        public int[] Offset { get; }
        public (int Link, double Probability)[] Transitions { get; }
    }
}

public readonly record struct DeparturePlan((int Link, double Fraction)[] Roads, double ZeroRoad, double Unserved)
{
    public static DeparturePlan Unreachable => new(Array.Empty<(int, double)>(), 0d, 1d);
}

public readonly record struct FlowReplay(double[] Flow, double Arrived, double ZeroRoad, double Lost);
