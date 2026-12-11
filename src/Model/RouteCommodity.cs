namespace Megablock;

/// <summary>
/// One committed movement on one link: the next link or a sink, and the remaining
/// split after that. Tours that share this can share a physical stock. The split is
/// the tour's own node choice, so two homes bound for the same block stay apart when
/// their downstream probabilities differ.
/// </summary>
public sealed class RouteCommodity
{
    private readonly BoulevardGraph _graph;
    private readonly RoutePlan _plan;
    private readonly Dictionary<(int Tour, int Leg, int Node), int> _at = new();
    private readonly int[] _terminal;
    private readonly List<Signature> _sigs = new();
    private readonly Dictionary<Signature, int> _intern = new(Signature.Compare);
    private readonly Dictionary<ClassKey, int> _classes = new();
    private readonly int[] _degree;

    private RouteCommodity(BoulevardGraph graph, RoutePlan plan)
    {
        _graph = graph;
        _plan = plan;
        _terminal = new int[plan.Tours.Length * 2];
        _degree = new int[Math.Max(1, graph.Links.Length)];
        Acyclic = true;
        for (var tour = 0; tour < plan.Tours.Length; tour++)
        {
            CompileLeg(tour, 0);
            CompileLeg(tour, 1);
        }

        Continuations = _sigs.Count;
        Classes = _classes.Count;
        var max = 0;
        foreach (var count in _degree)
            if (count > max)
                max = count;
        MaxClassesOnALink = max;
    }

    public bool Acyclic { get; private set; }
    public int CyclicTours { get; private set; }
    public int Continuations { get; }
    public int Classes { get; }
    public int MaxClassesOnALink { get; }
    public double MaxSplitError { get; private set; }

    public static RouteCommodity Compile(BoulevardGraph graph, RoutePlan plan) => new(graph, plan);

    public int ClassOf(int tour, int leg, int link, int next)
    {
        if ((uint)tour >= (uint)_plan.Tours.Length || (uint)link >= (uint)_graph.Links.Length)
            return -1;
        var child = next < 0 ? _terminal[tour * 2 + leg] : ContinuationAt(tour, leg, _graph.Links[next].To);
        return Class(link, next, child);
    }

    /// <summary>
    /// Link volumes from departure fractions and the interned splits. A faithful compile
    /// matches the same walk over the tour's own choice lists.
    /// </summary>
    public double[] Replay(int tour, int leg)
    {
        var flow = new double[_graph.Links.Length];
        var route = _plan.Tours[tour];
        var depart = leg == 0 ? route.Depart : route.ReturnDepart;
        var waiting = new double[_graph.Links.Length];
        var queued = new bool[_graph.Links.Length];
        var queue = new Queue<int>();
        foreach (var (link, fraction) in depart)
        {
            if (fraction <= 0d || (uint)link >= (uint)waiting.Length)
                continue;
            waiting[link] += route.Daily * fraction;
            if (queued[link])
                continue;
            queued[link] = true;
            queue.Enqueue(link);
        }

        var guard = 0;
        var limit = Math.Max(1, _graph.Links.Length * 4);
        while (queue.Count > 0 && guard++ < limit)
        {
            var link = queue.Dequeue();
            queued[link] = false;
            var mass = waiting[link];
            waiting[link] = 0d;
            if (mass <= 0d)
                continue;
            flow[link] += mass;
            var cont = ContinuationAt(tour, leg, _graph.Links[link].To);
            var sig = _sigs[cont];
            for (var index = 0; index < sig.Count; index++)
            {
                var next = sig.Link[index];
                if (next < 0)
                    continue;
                waiting[next] += mass * sig.Probability[index];
                if (queued[next])
                    continue;
                queued[next] = true;
                queue.Enqueue(next);
            }
        }

        return flow;
    }

    public double[] ReplayChoices(int tour, int leg)
    {
        var flow = new double[_graph.Links.Length];
        var route = _plan.Tours[tour];
        var depart = leg == 0 ? route.Depart : route.ReturnDepart;
        var choices = leg == 0 ? route.OutAt : route.BackAt;
        var waiting = new double[_graph.Links.Length];
        var queued = new bool[_graph.Links.Length];
        var queue = new Queue<int>();
        foreach (var (link, fraction) in depart)
        {
            if (fraction <= 0d || (uint)link >= (uint)waiting.Length)
                continue;
            waiting[link] += route.Daily * fraction;
            if (queued[link])
                continue;
            queued[link] = true;
            queue.Enqueue(link);
        }

        var guard = 0;
        var limit = Math.Max(1, _graph.Links.Length * 4);
        while (queue.Count > 0 && guard++ < limit)
        {
            var link = queue.Dequeue();
            queued[link] = false;
            var mass = waiting[link];
            waiting[link] = 0d;
            if (mass <= 0d)
                continue;
            flow[link] += mass;
            if (!choices.TryGetValue(_graph.Links[link].To, out var split))
                continue;
            foreach (var (next, probability) in split)
            {
                if (next < 0 || probability <= 0d)
                    continue;
                waiting[next] += mass * probability;
                if (queued[next])
                    continue;
                queued[next] = true;
                queue.Enqueue(next);
            }
        }

        return flow;
    }

    private void CompileLeg(int tour, int leg)
    {
        var route = _plan.Tours[tour];
        var choices = leg == 0 ? route.OutAt : route.BackAt;
        var destination = leg == 0 ? route.Activity : route.Home;
        var terminal = Terminal(destination, route.Work, leg);
        _terminal[tour * 2 + leg] = terminal;
        var present = new HashSet<int>(choices.Keys);
        var waiting = new Dictionary<int, int>(choices.Count);
        var upstream = new Dictionary<int, List<int>>();
        foreach (var (node, split) in choices)
        {
            var degree = 0;
            foreach (var (link, probability) in split)
            {
                if (probability <= 0d || link < 0 || (uint)link >= (uint)_graph.Links.Length)
                    continue;
                var to = _graph.Links[link].To;
                if (to == node)
                {
                    degree = -1;
                    break;
                }

                if (!present.Contains(to))
                    continue;
                degree++;
                if (!upstream.TryGetValue(to, out var froms))
                {
                    froms = new List<int>();
                    upstream[to] = froms;
                }

                froms.Add(node);
            }

            waiting[node] = degree;
        }

        var ready = new Queue<int>();
        foreach (var (node, degree) in waiting)
        {
            if (degree == 0)
                ready.Enqueue(node);
        }

        var seen = new HashSet<int>();
        var order = new List<int>(choices.Count);
        while (ready.Count > 0)
        {
            var node = ready.Dequeue();
            if (!seen.Add(node))
                continue;
            order.Add(node);
            if (!upstream.TryGetValue(node, out var froms))
                continue;
            foreach (var from in froms)
            {
                if (!waiting.TryGetValue(from, out var left) || left <= 0)
                    continue;
                waiting[from] = left - 1;
                if (left - 1 == 0)
                    ready.Enqueue(from);
            }
        }

        var cyclic = order.Count < choices.Count || waiting.Values.Any(static degree => degree < 0);
        if (cyclic)
        {
            Acyclic = false;
            CyclicTours++;
        }

        var salt = cyclic ? tour : -1;
        foreach (var node in order)
            _at[(tour, leg, node)] = Intern(SignatureOf(tour, leg, node, choices[node], terminal, salt));
        if (cyclic)
        {
            foreach (var node in choices.Keys)
            {
                if (seen.Contains(node))
                    continue;
                _at[(tour, leg, node)] = Intern(SignatureOf(tour, leg, node, choices[node], terminal, salt));
            }
        }

        var depart = leg == 0 ? route.Depart : route.ReturnDepart;
        var seenLink = new bool[_graph.Links.Length];
        var pending = new Queue<int>();
        foreach (var (link, fraction) in depart)
        {
            if (fraction <= 0d || (uint)link >= (uint)seenLink.Length || seenLink[link])
                continue;
            seenLink[link] = true;
            pending.Enqueue(link);
        }

        var guard = 0;
        while (pending.Count > 0 && guard++ < seenLink.Length * 4)
        {
            var link = pending.Dequeue();
            Touch(tour, leg, link, choices, terminal);
            var node = _graph.Links[link].To;
            if (!choices.TryGetValue(node, out var split))
                continue;
            foreach (var (next, probability) in split)
            {
                if (probability <= 0d || next < 0 || seenLink[next])
                    continue;
                seenLink[next] = true;
                pending.Enqueue(next);
            }
        }
    }

    private void Touch(int tour, int leg, int link, Dictionary<int, (int Link, double Fraction)[]> choices, int terminal)
    {
        var node = _graph.Links[link].To;
        if (!choices.TryGetValue(node, out var split) || split.Length == 0)
        {
            Class(link, -1, terminal);
            return;
        }

        foreach (var (next, probability) in split)
        {
            if (probability <= 0d)
                continue;
            var child = next < 0 || (uint)next >= (uint)_graph.Links.Length
                ? terminal
                : ContinuationAt(tour, leg, _graph.Links[next].To);
            Class(link, next, child);
        }
    }

    private Signature SignatureOf(int tour, int leg, int node, (int Link, double Fraction)[] split, int terminal, int salt)
    {
        var rows = new List<(int Link, long Bits, int Child, double Probability)>(split.Length);
        var sum = 0d;
        foreach (var (link, probability) in split)
        {
            if (probability <= 0d)
                continue;
            sum += probability;
            var child = link < 0 || (uint)link >= (uint)_graph.Links.Length
                ? terminal
                : ContinuationAt(tour, leg, _graph.Links[link].To);
            rows.Add((link, BitConverter.DoubleToInt64Bits(probability), child, probability));
        }

        if (rows.Count > 0)
            MaxSplitError = Math.Max(MaxSplitError, Math.Abs(sum - 1d));
        rows.Sort(static (left, right) =>
        {
            var link = left.Link.CompareTo(right.Link);
            if (link != 0)
                return link;
            var child = left.Child.CompareTo(right.Child);
            return child != 0 ? child : left.Bits.CompareTo(right.Bits);
        });
        var sig = new Signature
        {
            Salt = salt,
            Terminal = terminal,
            Count = rows.Count,
            Link = new int[rows.Count],
            Bits = new long[rows.Count],
            Child = new int[rows.Count],
            Probability = new double[rows.Count],
        };
        for (var index = 0; index < rows.Count; index++)
        {
            sig.Link[index] = rows[index].Link;
            sig.Bits[index] = rows[index].Bits;
            sig.Child[index] = rows[index].Child;
            sig.Probability[index] = rows[index].Probability;
        }

        return sig;
    }

    private int Terminal(int destination, bool work, int leg)
    {
        var sig = new Signature
        {
            Salt = -1,
            Terminal = (destination << 2) | (work ? 2 : 0) | leg,
            Count = 0,
            Link = Array.Empty<int>(),
            Bits = Array.Empty<long>(),
            Child = Array.Empty<int>(),
            Probability = Array.Empty<double>(),
        };
        return Intern(sig);
    }

    private int ContinuationAt(int tour, int leg, int node) =>
        _at.TryGetValue((tour, leg, node), out var found) ? found : _terminal[tour * 2 + leg];

    private int Intern(Signature sig)
    {
        if (_intern.TryGetValue(sig, out var found))
            return found;
        var id = _sigs.Count;
        _sigs.Add(sig);
        _intern[sig] = id;
        return id;
    }

    private int Class(int link, int next, int child)
    {
        var key = new ClassKey(link, next, child);
        if (_classes.TryGetValue(key, out var found))
            return found;
        var id = _classes.Count;
        _classes[key] = id;
        if ((uint)link < (uint)_degree.Length)
            _degree[link]++;
        return id;
    }

    private readonly struct ClassKey : IEquatable<ClassKey>
    {
        public ClassKey(int link, int next, int child)
        {
            Link = link;
            Next = next;
            Child = child;
        }

        private int Link { get; }
        private int Next { get; }
        private int Child { get; }

        public bool Equals(ClassKey other) => Link == other.Link && Next == other.Next && Child == other.Child;

        public override bool Equals(object? obj) => obj is ClassKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Link, Next, Child);
    }

    private sealed class Signature
    {
        public static readonly IEqualityComparer<Signature> Compare = new Comparer();
        public int Salt;
        public int Terminal;
        public int Count;
        public int[] Link = Array.Empty<int>();
        public long[] Bits = Array.Empty<long>();
        public int[] Child = Array.Empty<int>();
        public double[] Probability = Array.Empty<double>();

        private sealed class Comparer : IEqualityComparer<Signature>
        {
            public bool Equals(Signature? left, Signature? right)
            {
                if (ReferenceEquals(left, right))
                    return true;
                if (left == null || right == null || left.Salt != right.Salt || left.Terminal != right.Terminal || left.Count != right.Count)
                    return false;
                for (var index = 0; index < left.Count; index++)
                {
                    if (left.Link[index] != right.Link[index] || left.Bits[index] != right.Bits[index] || left.Child[index] != right.Child[index])
                        return false;
                }

                return true;
            }

            public int GetHashCode(Signature sig)
            {
                var hash = new HashCode();
                hash.Add(sig.Salt);
                hash.Add(sig.Terminal);
                hash.Add(sig.Count);
                for (var index = 0; index < sig.Count; index++)
                {
                    hash.Add(sig.Link[index]);
                    hash.Add(sig.Bits[index]);
                    hash.Add(sig.Child[index]);
                }

                return hash.ToHashCode();
            }
        }
    }
}
