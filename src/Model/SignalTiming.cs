using P = Megablock.SimulationParameters;
﻿namespace Megablock;

// The first two policies are controls for matched tests. No signal events
// are simulated. Coordination affects expected stops, never available service.
internal enum SignalPolicy { NoStops, Independent, Coordinated }

internal sealed class SignalTiming
{
    private readonly record struct Corridor(int Upstream, int[] Links, double Travel, EdgeVolume Share);
    private struct Phase
    {
        public double Green, Cycle;
        public EdgeVolume Independent, Saved;
    }

    private readonly AccessRoutes _routes;
    private readonly AccessRoutes.Demand _demand;
    private readonly int[] _approaches;
    private readonly Phase[] _phases;
    private readonly Corridor[] _corridors;
    private readonly double[] _load;
    private readonly int[] _blockedBins;
    private readonly double _halfCycle;

    internal SignalTiming(AccessRoutes routes, AccessRoutes.Demand demand, TrafficSettings settings, SignalPolicy policy)
    {
        _routes = routes;
        _demand = demand;
        _approaches = routes.Junctions.SelectMany(j => j.Approaches).Select(a => a.IncomingLink).ToArray();
        _phases = new Phase[routes.Gates];
        _corridors = new Corridor[routes.Links];
        _load = new double[routes.Links];
        _blockedBins = new int[routes.Links];
        double speed = settings.BoulevardSpeedKmh > 0 ? settings.BoulevardSpeedKmh : P.Traffic.BoulevardSpeedKmh;
        double blockSeconds = SimConstants.BlockCells * SimConstants.CellSizeMeters * 3.6 / speed;
        _halfCycle = Math.Clamp(2 * blockSeconds, IntersectionModel.MinimumCycleSeconds,
            IntersectionModel.MaximumCycleSeconds) / 2;
        if (policy != SignalPolicy.Coordinated) return;
        var signals = new bool[routes.Graph.Nodes.Length];
        foreach (var j in routes.Junctions) signals[j.Node] = true;
        foreach (int l in _approaches) _corridors[l] = Trace(l, signals);
    }

    // Follow the same boulevard backwards through mid-block accesses. Only
    // the share that came straight from the preceding light is coordinated.
    private Corridor Trace(int link, bool[] signals)
    {
        var graph = _routes.Graph;
        var segments = new List<int>();
        var share = new EdgeVolume { WorkOut=1, WorkBack=1, ShopOut=1, ShopBack=1 };
        double travel = 0;
        int l = link;
        while (true)
        {
            var edge = graph.Links[l];
            segments.Add(l);
            travel += edge.TimeSeconds;
            var at = graph.Nodes[edge.From];
            var to = graph.Nodes[edge.To];
            double dx = to.XCells - at.XCells, dy = to.YCells - at.YCells;
            int previous = -1;
            foreach (int p in graph.Incoming[edge.From])
            {
                var before = graph.Nodes[graph.Links[p].From];
                double x = at.XCells - before.XCells, y = at.YCells - before.YCells;
                if (x*dx + y*dy <= 0 || Math.Abs(x*dy - y*dx) > 1e-6 || graph.Links[p].CapacityPerHour <= 0) continue;
                if (previous >= 0) return default;
                previous = p;
            }
            if (previous < 0 || segments.Count > graph.Nodes.Length) return default;
            bool signal = signals[edge.From];
            int source = signal ? _routes.Through(previous) : previous;
            EdgeVolume flow = default;
            for (int i = _demand.Offset[source]; i < _demand.Offset[source+1]; i++)
                if (_demand.Arcs[i].To == l) { flow = _demand.Arcs[i].Demand; break; }
            if (flow.Daily <= 0) return default;
            var all = _demand.Desired[l];
            static double Part(double part, double total) => total > 0 ? Math.Min(1, part/total) : 0;
            share.WorkOut *= Part(flow.WorkOut, all.WorkOut);
            share.WorkBack *= Part(flow.WorkBack, all.WorkBack);
            share.ShopOut *= Part(flow.ShopOut, all.ShopOut);
            share.ShopBack *= Part(flow.ShopBack, all.ShopBack);
            if (signal) return new(previous, segments.ToArray(), travel, share);
            l = previous;
        }
    }

    internal static double RedSeconds(double cycle, double green) => .5 * cycle * (1-green) * (1-green);

    // Estimate overlap on the grid's alternating green wave. Narrow receiving
    // greens catch fewer cars. A full cycle of relative drift in one bin
    // removes the advantage of an initially aligned pair of lights.
    internal static double Overlap(double halfCycle, double travel, double upstreamCycle,
        double downstreamCycle, double upstreamGreen, double downstreamGreen)
    {
        if (upstreamCycle <= 0 || downstreamCycle <= 0 || upstreamGreen <= 0 || downstreamGreen <= 0) return 0;
        double drift = TrafficSettings.Minutes * 60 * Math.Abs(1/upstreamCycle - 1/downstreamCycle);
        double mismatch = Math.Abs(travel-halfCycle) / (2*halfCycle);
        double overlap = Math.Clamp((upstreamGreen+downstreamGreen)/2 - mismatch, 0,
            Math.Min(upstreamGreen,downstreamGreen));
        return Math.Max(0,1-drift) * overlap/upstreamGreen;
    }

    internal void Plan(in IntersectionModel.ApproachService service)
    {
        int left = _routes.Left(service.IncomingLink);
        _phases[left].Cycle = _phases[left+1].Cycle = service.CycleSeconds;
        _phases[left].Green = service.LeftGreen;
        _phases[left+1].Green = service.ThroughGreen;
    }

    internal void ResetPlan()
    {
        foreach (int l in _approaches)
        {
            int left = _routes.Left(l);
            _phases[left].Cycle = _phases[left+1].Cycle = 0;
        }
    }

    internal void Road(int link, int blockedBins, double ratio)
    {
        _blockedBins[link] = blockedBins;
        _load[link] = Math.Clamp(ratio,0,1);
    }

    internal static double Benefit(double load, double upstream, double downstream) =>
        Math.Max(0, 1 - Math.Max(load, Math.Max(upstream, downstream)));

    internal void Accumulate(in EdgeVolume weights, double[] demand, double[] capacity, int bins = 1)
    {
        double Ratio(int g) => capacity[g] > 0 ? demand[g]/capacity[g] : 1;
        foreach (int l in _approaches)
        {
            int through = _routes.Through(l);
            ref var phase = ref _phases[through];
            if (phase.Cycle <= 0) continue;
            ref var left = ref _phases[through-1];
            Add(ref left.Independent, weights, bins * RedSeconds(left.Cycle,left.Green));
            double red = RedSeconds(phase.Cycle,phase.Green);
            Add(ref phase.Independent, weights, bins * red);
            ref readonly var path = ref _corridors[l];
            if (path.Links == null || red <= 0) continue;
            int from = _routes.Through(path.Upstream);
            ref var previous = ref _phases[from];
            double load = _load[path.Upstream];
            int blocked = _blockedBins[path.Upstream];
            foreach (int segment in path.Links)
            {
                load = Math.Max(load,_load[segment]);
                blocked = Math.Max(blocked,_blockedBins[segment]);
            }
            if (blocked >= bins) continue;
            double available = Benefit(load, Ratio(from), Ratio(through));
            if (available <= 0) continue;
            double saved = red * available * Overlap(_halfCycle,path.Travel,previous.Cycle,phase.Cycle,
                previous.Green,phase.Green);
            Add(ref phase.Saved, weights, (bins-blocked)*saved);
        }
    }

    private static void Add(ref EdgeVolume total, in EdgeVolume weights, double seconds)
    {
        total.WorkOut += weights.WorkOut*seconds;
        total.WorkBack += weights.WorkBack*seconds;
        total.ShopOut += weights.ShopOut*seconds;
        total.ShopBack += weights.ShopBack*seconds;
    }

    // Keep the larger of the existing queue cost and the stop estimate.
    // In storage mode waiting is attributed to the approach, not the turn.
    internal void Apply(Pressure[] resources, Func<int,EdgeVolume>? approachWait = null)
    {
        foreach (int l in _approaches)
        for (int g = _routes.Left(l); g <= _routes.Through(l); g++)
        {
            ref var p = ref _phases[g];
            var a = p.Independent;
            var b = p.Saved;
            var share = _corridors[l].Share;
            var movement = resources[g];
            var queue = approachWait?.Invoke(l) ?? new EdgeVolume {
                WorkOut = movement.Delay.Out, WorkBack = movement.Delay.Back,
                ShopOut = movement.ShoppingDelay.Out, ShopBack = movement.ShoppingDelay.Back
            };
            static double Extra(double red, double saved, double existing) => Math.Max(0,red-saved-existing);
            var work = new GateDelay(Extra(a.WorkOut,b.WorkOut*share.WorkOut,queue.WorkOut),
                Extra(a.WorkBack,b.WorkBack*share.WorkBack,queue.WorkBack));
            var shop = new GateDelay(Extra(a.ShopOut,b.ShopOut*share.ShopOut,queue.ShopOut),
                Extra(a.ShopBack,b.ShopBack*share.ShopBack,queue.ShopBack));
            movement.RedWait = work;
            movement.GreenSaving = new(Math.Max(0,a.WorkOut-queue.WorkOut-work.Out),
                Math.Max(0,a.WorkBack-queue.WorkBack-work.Back));
            movement.Delay += work;
            movement.ShoppingDelay += shop;
            var v = _demand.Desired[g];
            movement.ExposureHours += (work.Out*v.WorkOut + work.Back*v.WorkBack +
                shop.Out*v.ShopOut + shop.Back*v.ShopBack)/3600;
        }
    }
}
