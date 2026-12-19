using System.Diagnostics;

namespace Megablock.Sim;

public sealed record CitySimOptions(int TargetZones = 1200);

public sealed record CitySimulationResult(
    UnifiedGraph Graph, Zone[] Zones, QuadLeafMeta[] Leaves, AssignmentResult Assignment,
    MultiModeResult MultiMode, MarketEquilibrium Housing, ShoppingResult Shopping, FreightResult Freight,
    IReadOnlyList<RailStation> Stations, double MeanCommuteMin, double MeanCommuteKm, double MetroCarOwnership,
    double[] ModeShares, double HighwayVmtShare, double ArterialVmtShare, double LocalVmtShare,
    double MeanRent, double SolveMs, NuisanceResult Nuisance,
    DevDecision[]? ZoneDecisions = null)
{
    internal IReadOnlyCollection<CityGateway> Depots { get; init; } = [];
}

public static class CitySimulation
{
    public static CitySimulationResult Solve(CityDocument city, CitySimOptions? options = null, CancellationToken ct = default) =>
        SolveCore(city, options, ct, false, null, out _);

    internal static CitySimulationResult SolveCore(CityDocument city, CitySimOptions? options, CancellationToken ct,
        bool growth, GrowthWarmState? warm, out double[] peak)
    {
        ct.ThrowIfCancellationRequested();
        var timer = Stopwatch.StartNew();
        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.TargetZones);
        if (!city.Placements.Any(p => p.Source is { Residents: > 0 } or { Jobs: > 0 } || growth && p.Source is { Homes: > 0 }))
            throw new ArgumentException("Simulation requires populated blocks.", nameof(city));

        int year = city.Year;
        bool arterials = city.PerimeterRoads.Any(r => r.Lanes >= 2) ||
            city.Infrastructure.Edges.Any(e => e.Kind == InfrastructureKind.SurfaceRoad && (e.Lanes?.Forward ?? 1) >= 2);
        var np = new NetworkParams(SurfaceSpeedKmh: EraCurves.SurfaceSpeedKmh(year),
            HighwaySpeedKmh: EraCurves.CarAvailable(year) ? EraCurves.HighwaySpeedKmh(year) : 110,
            SurfaceCapacityPerFace: arterials ? 1800 : 3600,
            ArterialSpeedScale: EraCurves.ArterialSpeedFactor(year));
        var (graph, zones, leaves) = QuadGraphBuilder.Build(city, np, options.TargetZones, includeFrontier: growth);
        var mp = EraCurves.ForYear(year, city.Policy);
        var rail = RailStations.Build(city, graph, zones, mp);
        var gateways = city.Gateways.Where(g => g.Kind != CityGatewayKind.RailDepot).Select(g => new FreightGateway(g.Name, (GatewayKind)g.Kind,
            RailStations.Nearest(zones, g.X, g.Y), g.CapacityWeight)).ToList();
        var result = SolveNetwork(graph, zones, np, mp, rail, gateways, new NuisanceModel(city, graph, zones),
            out peak, out _, leaves, growth, warm, ct, timer);
        return growth ? result : result with { ZoneDecisions = CityGrowthEngine.Decisions(city, result) };
    }

    // CSV benchmarks supply their own network and landscape but use the live demand and assignment passes.
    internal static CitySimulationResult SolveNetwork(UnifiedGraph graph, Zone[] zones, NetworkParams np,
        MultiModeParams mp, RailNetwork rail, List<FreightGateway> gateways, NuisanceModel nuisance,
        out double[] peak, out double[] damped, QuadLeafMeta[]? leaves = null, bool growth = false,
        GrowthWarmState? warm = null, CancellationToken ct = default, Stopwatch? timer = null,
        double[]? scenarioHomes = null)
    {
        timer ??= Stopwatch.StartNew();
        leaves ??= [];
        // The largest yard in a zone sets the local transfer bonus. Yards create no external demand.
        var yardBonus = rail.DepotZones.GroupBy(p => p.Value)
            .Select(g => (Zone: g.Key, Bonus: 1 + 0.25 * g.Max(p => p.Key.CapacityWeight))).ToArray();
        var homes = scenarioHomes ?? zones.Select(z => z.MemberBlocks.Sum(b => graph.Blocks[b].Homes)).ToArray();
        var jobs = zones.Select(z => z.Jobs).ToArray();
        var hp = new HousingParams(TasteDispersionEps: 6);
        var sp = new ShoppingParams();
        var fp = new FreightParams();
        int n = zones.Length, pairs = n * n;
        var surfaceTime = new double[pairs];
        var surfaceDist = new double[pairs];
        var surfaceCosts = new double[graph.EdgeCount];

        // Zone indices change as the quadtree splits. Match by geography before reusing arrays.
        var prior = warm?.Match(leaves, graph);
        double[]? rent = prior?.Rent, wage = prior?.Wage;
        (MultiModeResult, ShoppingResult, FreightResult, MarketEquilibrium) Demand(
            double[] edgeTimes, double[] carTime, double[] carDist)
        {
            ct.ThrowIfCancellationRequested();
            for (int e = 0; e < graph.EdgeCount; e++)
                surfaceCosts[e] = graph.Layer[e] is EdgeLayer.Highway or EdgeLayer.Ramp or EdgeLayer.Connector
                    ? double.PositiveInfinity : edgeTimes[e];
            TrafficAssignment.AllOrNothing(graph, zones, surfaceCosts, null, null, surfaceTime, surfaceDist);
            var modes = MultiMode.Compute(zones, carTime, carDist, surfaceTime, surfaceDist,
                rail.UrbanLinks, rail.CommuterLinks, rail.HasUrbanStation, rail.HasCommuterStation, np, mp);
            var shop = ShoppingModel.Solve(zones, carTime, carDist, np.SurfaceSpeedKmh, sp);
            var freight = FreightModel.Solve(graph, zones, carTime, carDist, np.SurfaceSpeedKmh, gateways, rail.FreightLinks, fp);
            foreach (var (zone, bonus) in yardBonus)
                freight.FreightAccess[zone] *= bonus;
            var effective = ShoppingModel.CombineAmenity(nuisance.Result.ZoneDesirability, shop.ShopAccess, sp.ShopUtilityWeight);
            var market = HousingMarket.SolveWithImpedance(zones, homes, jobs, modes.CompositeImpedance, effective, hp,
                maxIters: growth ? 18 : 120, computeShadowRents: growth, warmRent: rent, warmWage: wage, ct: ct);
            if (growth) (rent, wage) = (market.Rent, market.Wage);
            return (modes, shop, freight, market);
        }

        ct.ThrowIfCancellationRequested();
        var free = new double[graph.EdgeCount];
        var emptyFlow = new double[graph.EdgeCount];
        var lastFlow = prior?.EdgeFlow;
        TrafficAssignment.ComputeEdgeTimes(graph, lastFlow ?? emptyFlow, free, np);
        if (lastFlow != null) nuisance.UpdateTraffic(lastFlow);
        var time = new double[pairs];
        var dist = new double[pairs];
        TrafficAssignment.AllOrNothing(graph, zones, free, null, null, time, dist);
        var (mm, shopping, fr, housing) = Demand(free, time, dist);
        damped = (double[])housing.CommuteOd.Clone();
        if (prior?.CommuteOd is { } od)
            for (int k = 0; k < pairs; k++) damped[k] = 0.75 * damped[k] + 0.25 * od[k];
        peak = new double[pairs];
        AssignmentResult assignment = new(emptyFlow, free, time, dist, 0, 0, 0, 0);
        int passes = !mp.EnableCar ? 0 : !growth ? 3 : warm == null ? 2 : 1;
        for (int pass = 0; pass < passes; pass++)
        {
            ct.ThrowIfCancellationRequested();
            var car = mm.ModeShares[(int)TravelMode.Car];
            for (int k = 0; k < pairs; k++)
                peak[k] = damped[k] * car[k] * 0.225 + shopping.PeakShopOd[k] * (0.15 + 0.85 * car[k])
                    + fr.TotalFreightPceOd[k];
            if (prior?.PeakCar is { } previous && previous.Any(v => v > 0))
                for (int k = 0; k < pairs; k++) peak[k] = 0.8 * peak[k] + 0.2 * previous[k];
            assignment = TrafficAssignment.SolveFrankWolfe(graph, zones, peak, np, maxIters: growth ? 6 : 14,
                targetRelGap: 0.010, warmEdgeFlow: lastFlow);
            if (growth) lastFlow = assignment.EdgeFlow;
            nuisance.UpdateTraffic(assignment.EdgeFlow);
            (mm, shopping, fr, housing) = Demand(assignment.EdgeTimeSec, assignment.OdTimeSec, assignment.OdDistMeters);
            for (int k = 0; k < pairs; k++) damped[k] = (damped[k] + housing.CommuteOd[k]) * 0.5;
        }

        ct.ThrowIfCancellationRequested();
        MultiMode.SummarizeModes(mm, zones, housing.CommuteOd, assignment.OdDistMeters, surfaceDist);
        double total = Math.Max(1, mm.ModeTotalCommuters.Sum());
        var shares = mm.ModeTotalCommuters.Select(t => t / total).ToArray();
        double Mean(double[] values) => shares.Select((s, i) => s * values[i]).Sum();
        double HomeMean(double[] values) => homes.Select((h, i) => h * values[i]).Sum() / Math.Max(1, homes.Sum());

        // Explorer counts intrazonal trips and ramps as local, and freeway connectors as highway.
        double highway = 0, arterial = 0, local = 0;
        for (int i = 0; i < n; i++) local += peak[i * n + i] * zones[i].IntraDistanceMeters;
        for (int e = 0; e < graph.EdgeCount; e++)
        {
            if (graph.Layer[e] == EdgeLayer.ZoneConnector || !double.IsFinite(assignment.EdgeTimeSec[e])) continue;
            double meters = assignment.EdgeFlow[e] * graph.LengthMeters[e];
            if (graph.Layer[e] is EdgeLayer.Highway or EdgeLayer.Connector) highway += meters;
            else if (graph.Layer[e] == EdgeLayer.MajorArterial) arterial += meters;
            else local += meters;
        }
        double vmt = Math.Max(1, highway + arterial + local);
        return new CitySimulationResult(graph, zones, leaves, assignment, mm, housing, shopping, fr, rail.Stations,
            Mean(mm.ModeMeanMin), Mean(mm.ModeMeanDistKm), HomeMean(mm.CarOwnership), shares,
            highway / vmt, arterial / vmt, local / vmt, HomeMean(housing.Rent), timer.Elapsed.TotalMilliseconds, nuisance.Result)
            { Depots = rail.DepotZones.Keys };
    }
}
