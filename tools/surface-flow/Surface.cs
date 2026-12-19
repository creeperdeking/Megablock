namespace SurfaceFlow;

/// One state per incoming face, plus a local departure state that through trips
/// cannot enter. Flow into a state is also the flow out of its neighbour.
internal sealed class Surface(int width, int height)
{
    public const int North = 0, East = 1, South = 2, West = 3, Local = 4;
    private const int States = 5;
    private readonly int[] _step = [-width, 1, width, -1];
    private readonly Face[] _faces = new Face[width * height * 4];
    private readonly double[] _seconds = new double[width * height * States * 4];
    private readonly record struct Face(double Boulevard, double Streets, double Seconds)
    {
        public double Permeability => Boulevard + Streets;
    }

    public int Cell(int x, int y)
    {
        if ((uint)x >= width || (uint)y >= height) throw new ArgumentOutOfRangeException();
        return y * width + x;
    }

    // Both sides of a development block boundary refer to the same boulevard.
    // Each contributes its own half-width of local streets to the crossing.
    public void AddBlock(int x, int y, double eastWest, double northSouth, double boulevard)
    {
        Cell(x + 1, y + 1);
        Add(Cell(x, y), East, eastWest);
        Add(Cell(x, y + 1), East, eastWest);
        Add(Cell(x, y), South, northSouth);
        Add(Cell(x + 1, y), South, northSouth);

        void Add(int cell, int side, double local)
        {
            var old = _faces[cell * 4 + side];
            SetFace(cell, side, Math.Max(old.Boulevard, boulevard), old.Streets + local);
        }
    }

    // Symmetric test inputs. Each direction has its own traffic count.
    public void SetFace(int cell, int side, double boulevard, double streets = 0, double seconds = 1)
    {
        if (side is not (East or South) || (side == East && cell % width == width - 1)
            || cell + _step[side] >= width * height || seconds <= 0 || boulevard < 0 || streets < 0)
            throw new ArgumentOutOfRangeException();
        var face = new Face(boulevard, streets, seconds);
        _faces[cell * 4 + side] = face;
        _faces[(cell + _step[side]) * 4 + (side ^ 2)] = face;
    }

    public double Permeability(int cell, int side) => _faces[cell * 4 + side].Permeability;

    public void Compile(Func<int, int, int, bool>? permitted = null)
    {
        Array.Clear(_seconds);
        for (int c = 0; c < width * height; c++)
        for (int exit = 0; exit < 4; exit++)
        {
            var outgoing = _faces[c * 4 + exit];
            if (outgoing.Permeability == 0) continue;
            for (int entry = 0; entry < States; entry++)
            {
                if (entry == exit || permitted?.Invoke(c, entry, exit) == false) continue;
                var incoming = entry == Local ? outgoing : _faces[c * 4 + entry];
                if (incoming.Permeability == 0) continue;
                var time = entry == Local ? outgoing.Seconds / 2 : (incoming.Seconds + outgoing.Seconds) / 2;
                _seconds[(c * States + entry) * 4 + exit] = time;
            }
        }
    }

    internal sealed record Result(double[] Flow, double[] Seconds, double Arrived, double Unreachable)
    {
        public double Entering(int cell, int side) => Flow[cell * States + side];
        public double From(int cell) => Seconds[cell * States + Local];
    }

    // One interchangeable set of destinations. The backward pass computes the
    // least remaining time per entry face. The forward pass splits actual demand.
    public Result Send(IReadOnlyList<int> destinations, IReadOnlyList<(int Cell, double Trips)> origins,
        bool includeDownstream = true)
    {
        int size = width * height * States;
        var time = new double[size];
        Array.Fill(time, double.PositiveInfinity);
        var order = new int[size];
        var queue = new PriorityQueue<int, double>();
        void Offer(int state, double cost)
        {
            if (cost >= time[state]) return;
            time[state] = cost;
            queue.Enqueue(state, cost);
        }

        // Arrival at the destination's centre consumes the incoming half crossing.
        var sink = new bool[width * height];
        foreach (var c in destinations)
        {
            sink[c] = true;
            Offer(c * States + Local, 0);
            for (int side = 0; side < 4; side++)
                if (Permeability(c, side) > 0) Offer(c * States + side, _faces[c * 4 + side].Seconds / 2);
        }

        int count = 0;
        while (queue.TryDequeue(out int state, out double cost))
        {
            if (cost > time[state]) continue;
            order[count++] = state;
            int entry = state % States;
            if (entry == Local) continue;
            int previous = state / States + _step[entry];
            for (int i = previous * States; i < (previous + 1) * States; i++)
            {
                double seconds = _seconds[i * 4 + (entry ^ 2)];
                if (seconds > 0) Offer(i, cost + seconds);
            }
        }

        // parent[s] is the first subsequent entry that every downhill path
        // from s must visit (its immediate postdominator). -1 joins all sinks.
        // These chains are already known for states closer to the destination.
        var parent = new int[size];
        int FirstCommon(int a, int b)
        {
            while (a != b && a >= 0 && b >= 0)
            {
                if (time[a] >= time[b]) a = parent[a];
                else b = parent[b];
            }
            return a == b ? a : -1;
        }

        var resistance = new double[size];
        var share = new double[size * 4];
        Span<int> exits = stackalloc int[4];
        for (int i = 0; i < count; i++)
        {
            int state = order[i], c = state / States, entry = state % States;
            // Charge the full shared crossing once, at its receiving face.
            if (entry != Local)
            {
                var face = _faces[c * 4 + entry];
                resistance[state] = face.Seconds / face.Permeability;
            }
            parent[state] = -1;
            if (sink[c]) continue;

            int n = 0;
            for (int side = 0; side < 4; side++)
            {
                if (_seconds[state * 4 + side] == 0) continue;
                int next = (c + _step[side]) * States + (side ^ 2);
                if (time[next] >= time[state]) continue;
                if (includeDownstream)
                    parent[state] = n == 0 ? next : FirstCommon(parent[state], next);
                exits[n++] = side;
            }
            if (n == 0) throw new InvalidOperationException("Reachable state has no downhill outlet.");

            // Compare only the portions before the common outlet. Reattach
            // its resistance once, in series, for decisions farther upstream.
            double common = parent[state] < 0 ? 0 : resistance[parent[state]];
            double total = 0;
            for (int j = 0; j < n; j++)
            {
                int side = exits[j];
                int next = (c + _step[side]) * States + (side ^ 2);
                if (next == parent[state])
                {
                    // A direct path to the common outlet, including a sole exit.
                    Array.Clear(share, state * 4, 4);
                    share[state * 4 + side] = 1;
                    total = double.PositiveInfinity;
                    break;
                }
                double g = 1 / (resistance[next] - common);
                share[state * 4 + side] = g;
                total += g;
            }
            if (double.IsFinite(total))
                for (int j = 0; j < n; j++) share[state * 4 + exits[j]] /= total;
            if (includeDownstream) resistance[state] += common + 1 / total;
        }

        var flow = new double[size];
        double arrived = 0, unreachable = 0;
        foreach (var (c, trips) in origins)
        {
            int local = c * States + Local;
            if (double.IsFinite(time[local])) flow[local] += trips;
            else unreachable += trips;
        }
        while (count > 0)
        {
            int state = order[--count];
            if (flow[state] == 0) continue;
            int c = state / States;
            if (sink[c])
            {
                arrived += flow[state];
                continue;
            }

            for (int side = 0; side < 4; side++)
            {
                double fraction = share[state * 4 + side];
                if (fraction == 0) continue;
                int next = (c + _step[side]) * States + (side ^ 2);
                flow[next] += flow[state] * fraction;
            }
        }
        return new(flow, time, arrived, unreachable);
    }
}
