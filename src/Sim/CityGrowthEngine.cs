namespace Megablock.Sim;

public sealed record GrowthOptions(int TargetZones = 256, int MaxFrontier = 2500, double OutsideWelfare = -2.43);
public sealed record GrowthTurnSummary(int Year, double Population, double Homes, double Jobs, int BuiltBlocks,
    double MeanRent, double Welfare, double CarOwnership);
public sealed record GrowthStepResult(CityDocument City, CitySimulationResult Simulation,
    DevDecision[] ZoneDecisions, GrowthTurnSummary Summary, GrowthWarmState Warm);

public sealed record GrowthWarmState(double[] Rent, double[] Wage, double[] EdgeFlow, double[] CommuteOd,
    double[] PeakCar, double AgglomWage, double TargetWorkers, List<GrowthTurnSummary> History)
{
    internal QuadLeafMeta[] Leaves { get; init; } = [];
    internal int[] From { get; init; } = [];
    internal int[] To { get; init; } = [];

    internal (double[] Rent, double[] Wage, double[]? EdgeFlow, double[]? CommuteOd, double[]? PeakCar)
        Match(QuadLeafMeta[] leaves, UnifiedGraph graph)
    {
        static (int, int, int) Key(QuadLeafMeta l) => (l.X0, l.Y0, l.Size);
        if (Leaves.Select(Key).SequenceEqual(leaves.Select(Key)))
        {
            bool same = From.AsSpan().SequenceEqual(graph.From) && To.AsSpan().SequenceEqual(graph.To);
            return (Rent, Wage, same ? EdgeFlow : null, CommuteOd, PeakCar);
        }
        var previous = Leaves.ToDictionary(Key, l => l.Id);
        var rent = new double[leaves.Length];
        var wage = new double[leaves.Length];
        foreach (var l in leaves)
        {
            bool matched = previous.TryGetValue(Key(l), out int i);
            rent[l.Id] = matched ? Rent[i] : 415;
            wage[l.Id] = matched ? Wage[i] : 1;
        }
        return (rent, wage, null, null, null);
    }
}

public static class CityGrowthEngine
{
    private const int Size = EditorConstants.BlockCells, Side = NuisanceModel.Side;
    private static readonly SourceCounts Empty = new(0, 0, 0, 0, 0, 0, 0, HomeAge: 0);
    private static bool Built(Placement p) => p.Source is { Homes: > 0 } or { Jobs: > 0 };
    private static double Rooms(SourceCounts s) => s.Rooms > 0 ? s.Rooms : s.Homes * 4.5;
    private static double Hectares(double slope) => 58.9824 * 0.52 * Math.Clamp(1 - slope / 180, 0.2, 1);

    internal static double BuilderCapacity(double homes) => Math.Max(250, homes * 0.24);

    private static double LandReserve(double curDuHa) => 100_000 + 250_000 * Math.Clamp(curDuHa / 12, 0, 1);

    // A trade score of 0.10 allows half of potential inflow. Local movement
    // remains possible even in a town without any external gateways.
    public static double ExternalAccess(double trade) => Math.Clamp(trade / (trade + 0.10), 0.25, 1);

    internal static double Unbuilt(SourceCounts? stock, double slope) => stock == null ? 1 :
        1 - Math.Clamp((stock.Homes / 15 + stock.Jobs / 80) / Hectares(slope), 0, 1);

    // Passenger stops affect nearby offices even when the automatic zoning rule is off.
    private static int[] StationLevels(IReadOnlyList<RailStation> stations)
    {
        var levels = new int[Side * Side];
        foreach (var station in stations)
        {
            if (station.Mode == RailMode.FreightRail) continue;
            int x = (int)(station.XCells / Size), y = (int)(station.YCells / Size);
            for (int j = Math.Max(0, y - 1); j <= Math.Min(Side - 1, y + 1); j++)
            for (int i = Math.Max(0, x - 1); i <= Math.Min(Side - 1, x + 1); i++)
                levels[j * Side + i] = Math.Max(levels[j * Side + i], station.IsHub ? 2 : 1);
        }
        return levels;
    }

    public static BlockZoning EffectiveZoning(CityDocument city, int bx, int by, BlockZoning? placement, int stationLevel)
    {
        if (placement.HasValue) return placement.Value;
        if (city.LandZoning.TryGetValue((bx, by), out var land)) return land;
        var policy = city.Policy;
        var tier = policy.DefaultResidentialTier;
        var uses = BlockUses.Residential | BlockUses.Commercial | BlockUses.Office;
        if (!policy.SeparateHeavyIndustry) uses |= BlockUses.Industrial;
        if (policy.TransitStationUpzoning && stationLevel > 0)
        {
            var bonus = stationLevel > 1 ? ResidentialDensityTier.HighRise360 : ResidentialDensityTier.MidRise180;
            if (tier < bonus) tier = bonus;
        }
        return new(tier, uses);
    }

    private static CityDocument Frontier(CityDocument city, int limit)
    {
        var eval = city.Snapshot();
        var slopes = NuisanceModel.BlockSlopes(city.HalfBlockAltitudes);
        var occupied = city.Placements.Select(p => (p.X / Size, p.Y / Size)).ToHashSet();
        var scores = new Dictionary<(int X, int Y), int>();
        void Visit(int x, int y, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int i = x + dx, j = y + dy;
                if (!city.IsLand(i, j) || occupied.Contains((i, j)) || slopes[j * Side + i] >= 160) continue;
                if (city.LandZoning.TryGetValue((i, j), out var zoning) &&
                    (zoning.AllowedUses == BlockUses.None || zoning.AllowedUses.HasFlag(BlockUses.Park))) continue;
                scores[(i, j)] = scores.GetValueOrDefault((i, j)) + 3 - Math.Max(Math.Abs(dx), Math.Abs(dy));
            }
        }
        foreach (var g in city.Gateways) Visit(g.X / Size, g.Y / Size, 2);
        var gatewaySites = scores.Keys.ToHashSet();
        foreach (var p in city.Placements)
            if (Built(p)) Visit(p.X / Size, p.Y / Size, 2);
        var nodes = city.Infrastructure.Nodes.ToDictionary(n => n.Id);
        foreach (var edge in city.Infrastructure.Edges)
        {
            if (edge.Kind is not (InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad or InfrastructureKind.Railway)) continue;
            var a = nodes[edge.From];
            var b = nodes[edge.To];
            int steps = Math.Max(1, Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) / (Size / 2));
            for (int k = 0; k <= steps; k++)
                Visit((a.X + (b.X - a.X) * k / steps) / Size, (a.Y + (b.Y - a.Y) * k / steps) / Size, 1);
        }
        foreach (var (key, _) in scores.OrderByDescending(s => gatewaySites.Contains(s.Key)).ThenByDescending(s => s.Value).ThenBy(s => s.Key).Take(limit))
            eval.Placements.Add(new(key.X * Size, key.Y * Size) { Source = Empty });
        return eval;
    }

    public static DevDecision EvaluateSite(SourceCounts stock, BlockZoning zoning, double rent, double slope) =>
        EvaluateSite(stock, zoning, rent, slope, new Site());

    private static DevDecision EvaluateSite(SourceCounts stock, BlockZoning zoning, double rent, double slope,
        Site site, double reachableJobs = double.PositiveInfinity)
    {
        double ha = Hectares(slope), mult = 1 + slope / 100;
        int cap = zoning.MaxResidential.MaxDuPerHa();
        if (!zoning.AllowedUses.HasFlag(BlockUses.Residential) || zoning.AllowedUses.HasFlag(BlockUses.Park) || cap == 0)
            return new("Wait", "None", 0, 0, 0, "Zoning excludes housing.");
        if (stock.Homes >= cap * ha)
            return new("Wait", "None", 0, 0, 0, $"At the zoning limit of {cap} homes/ha.");
        // Both parcels have the same permitted building types and grading costs.
        // Only a replacement has to buy out the existing income and clear the site.
        double curDu = stock.Homes / ha, reserve = LandReserve(curDu);
        DevDecision Bid(double income, double demo) => HousingMarket.EvaluateSite(rent, cap, 0,
            income, demo, capRate: 0.055, vacantLandReservePerHa: reserve, constructionMultiplier: mult);
        var infill = Bid(0, 0);
        var type = HousingMarket.Typologies.First(t => t.Name == infill.ChosenTypology);
        double gap = type.DwellingsPerHa * ha - stock.Homes;
        if (gap <= 0)
            return infill with { Action = "Wait", Reason = "The preferred building adds no homes." };

        double occupied = curDu / type.DwellingsPerHa;
        var decision = infill;
        if (infill.Action == "Build")
        {
            double margin = Math.Clamp((infill.NetLandValuePerHa - reserve) / 6000000, 0, 1);
            site.Add = gap * (1 - occupied) * (0.04 + 0.22 * margin);
            // A handful of distant jobs can bid up shadow rents. New subdivisions
            // can attract up to 4% of jobs within a 45-minute commute each turn.
            if (stock.Homes == 0) site.Add = Math.Min(site.Add, 0.04 * reachableJobs / 1.18);
        }
        if (occupied > 0)
        {
            double depreciation = 1 - 0.4 * Math.Min(1, stock.HomeAge / 65);
            double income = Rooms(stock) / ha * Math.Max(0, 12 * rent - 1150) * depreciation;
            var replacement = Bid(income, curDu * 32000 * mult);
            if (replacement.Action == "Redevelop")
            {
                double margin = (replacement.NetLandValuePerHa - replacement.ExistingValuePerHa) / 10000000;
                double fraction = occupied * (0.02 + 0.12 * Math.Clamp(margin, 0, 1));
                site.Add += gap * fraction;
                site.Demolish = stock.Homes * fraction;
            }
            if (infill.Action == "Wait") decision = replacement;
        }
        site.NewRooms = type.RoomsPerDwelling;
        return slope < 5 ? decision : decision with { Reason = $"{decision.Reason}. Grading raises costs by {slope:F0}%." };
    }

    // The inspector represents the centroid block. Each lot gets its own legal and terrain test.
    internal static DevDecision[] Decisions(CityDocument city, CitySimulationResult sim)
    {
        var stations = StationLevels(sim.Stations);
        return sim.Zones.Select(z =>
        {
            var b = sim.Graph.Blocks[z.CentroidBlock];
            var p = city.Placements[z.CentroidBlock];
            int index = b.By * Side + b.Bx;
            return EvaluateSite(p.Source ?? Empty, EffectiveZoning(city, b.Bx, b.By, p.Zoning, stations[index]),
                sim.Housing.Rent[z.Id], sim.Nuisance.BlockSlope[index]);
        }).ToArray();
    }

    private static double PeoplePerHome(double rooms, double rent, double wage, int year)
    {
        double burden = Math.Clamp(rent / (300 * wage), 0.55, 2.8);
        return Math.Clamp(Math.Pow(Math.Clamp(rooms, 2, 6.2), 0.75) * EraCurves.BasePeoplePerRoom(year)
            * Math.Pow(burden, 0.34), 1.35, 5.8);
    }

    private sealed class Site
    {
        public double Add, Demolish, NewRooms, Retail, Office, Industry, Farm;
        public bool CanProcess;
        public int PlacementIndex = -1;
        public double Kept, Built;
    }

    // A field can supply a nearby processor even outside the limited construction frontier.
    private static double Collect(CityDocument city, CitySimulationResult sim, Site[] sites, RiverGraph rivers)
    {
        if (city.HalfBlockAltitudes == null || rivers.Edges.Count == 0) return 0;
        var raw = FarmlandMap.RemainingKm2(city, rivers);
        for (int i = 0; i < raw.Length; i++) raw[i] *= 20;
        var stops = sim.Stations.Select(s => ((int)(s.XCells / Size), (int)(s.YCells / Size))).ToHashSet();
        var depots = sim.Depots.ToLookup(p => (p.X / Size, p.Y / Size));
        var cost = new double[raw.Length];
        var hub = new int[raw.Length];
        Array.Fill(cost, double.PositiveInfinity);
        const double radius = 12 / FarmlandMap.BlockKm;
        foreach (var b in sim.Graph.Blocks)
        {
            int k = b.Index, index = b.By * Side + b.Bx;
            if (!sites[k].CanProcess) continue;
            sites[k].Farm = 0.30 * raw[index];

            int z = b.NodeId;
            double minutes = sim.Freight.MarketMinutes[z];
            if (!double.IsFinite(minutes)) continue;
            double score = minutes * (stops.Contains((b.Bx, b.By)) ? 0.65 : 1)
                * Math.Pow(Math.Max(1e-6, sim.Freight.FreightAccess[z]), -0.35);
            Route(b.Bx + 0.5, b.By + 0.5, false);
            foreach (var point in depots[(b.Bx, b.By)])
                Route((double)point.X / Size, (double)point.Y / Size, true);

            void Route(double cx, double cy, bool depot)
            {
                for (int y = Math.Max(0, b.By - 16); y <= Math.Min(Side - 1, b.By + 16); y++)
                for (int x = Math.Max(0, b.Bx - 16); x <= Math.Min(Side - 1, b.Bx + 16); x++)
                {
                    int i = y * Side + x;
                    if (raw[i] == 0 || (!depot && score >= cost[i])) continue;
                    double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                    double d2 = dx * dx + dy * dy;
                    if (d2 > radius * radius) continue;
                    // Depots rank first, ordered by squared distance. Other costs are positive.
                    double rank = depot ? d2 - radius * radius : score;
                    if (rank >= cost[i]) continue;
                    cost[i] = rank;
                    hub[i] = k;
                }
            }
        }
        for (int i = 0; i < raw.Length; i++)
            if (double.IsFinite(cost[i])) sites[hub[i]].Farm += 0.70 * raw[i];
        return sites.Sum(s => s.Farm);
    }

    public static GrowthStepResult Step(CityDocument city, GrowthOptions? options = null,
        GrowthWarmState? warm = null, CancellationToken ct = default, RiverGraph? rivers = null)
    {
        ct.ThrowIfCancellationRequested();
        if (city.Year >= EraCurves.MaxYear) throw new InvalidOperationException("The city has reached 2060.");
        options ??= new();
        var eval = Frontier(city, options.MaxFrontier);
        int year = city.Year;
        var sim = CitySimulation.SolveCore(eval, new(options.TargetZones), ct, true, warm, out var peak);
        var eq = sim.Housing;
        int n = sim.Zones.Length;
        var stations = StationLevels(sim.Stations);
        var sites = new Site[eval.Placements.Count];
        var decisions = new DevDecision[n];
        double totalBuild = 0, retailSum = 0, officeSum = 0, industrySum = 0, cluster = 0;
        var totals = city.SourceTotals();
        bool hasFreight = sim.Freight.FreightAccess.Any(a => a > 0);
        var offices = sim.Zones.Select(z => z.MemberBlocks.Sum(i => sim.Graph.Blocks[i].Office)).ToArray();
        foreach (var zone in sim.Zones)
        {
            ct.ThrowIfCancellationRequested();
            int i = zone.Id;
            double workers = 0, reachableJobs = 0, residents = 0, nearbyOffice = 0;
            foreach (var from in sim.Zones)
            {
                double access = Math.Exp(-sim.MultiMode.CompositeImpedance[from.Id * n + i]);
                workers += eq.WorkersHoused[from.Id] * access;
                int od = i * n + from.Id;
                for (int mode = 0; mode < MultiMode.ModeCount; mode++)
                    if (sim.MultiMode.ModeDoorMin[mode][od] <= 45)
                        reachableJobs += from.Jobs * sim.MultiMode.ModeShares[mode][od];
                double km = sim.Assignment.OdDistMeters[from.Id * n + i] / 1000;
                if (km > 4.5) continue;
                double proximity = Math.Exp(-km / 1.8);
                residents += from.Residents * proximity;
                nearbyOffice += offices[from.Id] * proximity;
            }
            cluster += offices[i] * nearbyOffice;
            foreach (int k in zone.MemberBlocks)
            {
                var b = sim.Graph.Blocks[k];
                var p = eval.Placements[k];
                var stock = p.Source ?? Empty;
                var site = sites[k] = new();
                int index = b.By * Side + b.Bx;
                double slope = sim.Nuisance.BlockSlope[index], ha = Hectares(slope);
                int station = stations[index];
                var zoning = EffectiveZoning(city, b.Bx, b.By, p.Zoning, station);
                var uses = zoning.AllowedUses;
                double rent = eq.Rent[i];
                bool eligible = Built(p) || (city.IsLand(b.Bx, b.By) && slope < 160);
                var decision = eligible ? EvaluateSite(stock, zoning, rent, slope, site, reachableJobs)
                    : new DevDecision("Wait", "None", 0, 0, 0, "Unsuitable terrain.");
                if (k == zone.CentroidBlock) decisions[i] = decision;
                site.Kept = stock.Homes * (1 - 0.06 * Math.Max(0, 1 - rent / 220));
                if (!eligible || uses.HasFlag(BlockUses.Park)) continue;
                totalBuild += site.Add + site.Demolish;

                double r = Math.Clamp(rent / 415, 0.3, 5);
                // Firms prefer serviced sites. A virgin lot has no local suppliers or customers yet.
                double serviced = Built(p) ? 1 : 0.10;
                if (uses.HasFlag(BlockUses.Commercial))
                    retailSum += site.Retail = serviced * (0.6 * stock.Residents + 0.4 * residents / zone.BlockCount);
                if (uses.HasFlag(BlockUses.Office))
                    officeSum += site.Office = serviced * Math.Pow(ha, 0.72) * Math.Pow(workers, 1.05)
                        * Math.Pow(1 + nearbyOffice / 25000, 0.26) * (1 + 0.4 * station)
                        * (1 + 0.25 * sim.Freight.AirportAccess[i]) * (1 + zoning.MaxResidential.MaxDuPerHa() / 360.0)
                        * Math.Pow(r, -0.85) * (1 - 0.5 * sim.Nuisance.BlockIndPenalty[index]);
                site.CanProcess = uses.HasFlag(BlockUses.Industrial);
                if (site.CanProcess)
                    industrySum += site.Industry = serviced * ha * Math.Pow(hasFreight ? sim.Freight.FreightAccess[i] : 1, 1.65)
                        * Math.Clamp(1 - slope / 70, 0, 1) * Math.Pow(r, -1.65) * Math.Pow(workers, 0.35);
            }
        }
        double wage = 1 + 0.048 * Math.Log(1 + cluster / Math.Max(1, offices.Sum()) / 25000)
            + 0.08 * Math.Log(1 + sim.Freight.TradeConnectivityScore);
        if (warm != null) wage = (wage + warm.AgglomWage) / 2;
        double welfare = eq.MeanWelfare + Math.Log(wage);
        double outside = options.OutsideWelfare + 0.24 * (year - EraCurves.MinYear) / 160.0;
        double previous = warm?.TargetWorkers ?? totals.Jobs;
        double sizeDamp = 1.0 / (1.0 + Math.Pow(previous / 6_500_000.0, 1.3));
        double maxRate = (0.04 + 0.27 * sizeDamp) * ExternalAccess(sim.Freight.TradeConnectivityScore);
        double rate = Math.Clamp(1.15 * (welfare - outside), -0.06, maxRate);
        // A replacement uses a construction slot, but the demolished home
        // cannot house a second household. Count only viable completions.
        double scale = Math.Min(1, BuilderCapacity(totals.Homes) / Math.Max(1, totalBuild));
        double nextHomesEst = 0;
        foreach (var site in sites)
        {
            site.Kept -= site.Demolish * scale;
            site.Built = (site.Add + site.Demolish) * scale;
            if (site.Kept == 0 && site.Built < 3) site.Built = 0;
            nextHomesEst += site.Kept + site.Built;
        }

        // Firms adjust only partway to their target each turn. Apply the housing
        // constraint to expected employment, allowing some vacant homes.
        const double adjustment = 0.24, retained = 1 - adjustment;
        double maxTarget = Math.Max(previous * 0.94, (nextHomesEst * 1.17 - retained * totals.Jobs) / adjustment);
        double target = Math.Clamp(previous * (1 + rate), previous * 0.94, maxTarget);
        double Adjust(double stock, double share, double score, double sum) =>
            retained * stock + (sum > 0 ? adjustment * target * share * score / sum : 0);

        double industrial = target * EraCurves.IndustrialShare(year);
        double farms = Collect(eval, sim, sites, rivers ?? RiverCourse.Graph);
        double farmBudget = Math.Min(farms, industrial * 0.10);
        double farmScale = farms > 0 ? farmBudget / farms : 0;
        var next = city.Snapshot();
        next.Year = Math.Min(EraCurves.MaxYear, year + 2);
        next.Placements.Clear();
        var zoneHomes = new double[n];
        var zoneJobs = new double[n];
        foreach (var b in sim.Graph.Blocks)
        {
            int k = b.Index, i = b.NodeId;
            var site = sites[k];
            var p = eval.Placements[k];
            var s = p.Source ?? Empty;
            double kept = site.Kept, built = site.Built;
            double homes = kept + built;
            double rooms = (s.Homes > 0 ? Rooms(s) * kept / s.Homes : 0) + built * site.NewRooms;
            double age = homes > 0 ? (kept * (s.HomeAge + 2) + built) / homes : 0;
            double retail = Adjust(s.Commercial + s.Services, EraCurves.RetailShare(year), site.Retail, retailSum);
            double office = Adjust(s.Office, EraCurves.OfficeShare(year), site.Office, officeSum);
            double normal = industrySum > 0 ? (industrial - farmBudget) * site.Industry / industrySum : 0;
            double industry = retained * s.Industrial + adjustment * (normal + site.Farm * farmScale);
            double jobs = retail + office + industry;
            bool belowThreshold = !Built(p) && homes < 3 && jobs < 3;
            if (sim.Zones[i].CentroidBlock == k && decisions[i].Action != "Wait" && (belowThreshold || built == 0))
                decisions[i] = decisions[i] with { Action = "Wait", Reason = "Regional demand and construction capacity cannot support this project yet." };
            if (belowThreshold)
            {
                if (k < city.Placements.Count) next.Placements.Add(p);
                continue;
            }
            var zoning = next.LandZoning.Remove((b.Bx, b.By), out var land) ? land : p.Zoning;
            zoneHomes[i] += homes;
            zoneJobs[i] += jobs;
            site.PlacementIndex = next.Placements.Count;
            var counts = new SourceCounts(0, homes, jobs, office, retail, industry, 0, rooms, age);
            next.Placements.Add(p with { Source = counts, Zoning = zoning });
            sim.Graph.Blocks[k] = b with { Homes = homes, Jobs = jobs, Commercial = retail,
                Office = office, Industrial = industry, Services = 0 };
        }
        // Re-clear housing against actual completions and jobs. Trips, access and
        // shopping amenities remain fixed until the next transport assignment.
        var amenity = ShoppingModel.CombineAmenity(sim.Nuisance.ZoneDesirability, sim.Shopping.ShopAccess,
            new ShoppingParams().ShopUtilityWeight);
        var closing = HousingMarket.SolveWithImpedance(sim.Zones, zoneHomes, zoneJobs,
            sim.MultiMode.CompositeImpedance, amenity, new HousingParams(TasteDispersionEps: 6),
            maxIters: 16, computeShadowRents: true, warmRent: eq.Rent, warmWage: eq.Wage, ct: ct);
        double meanRent = 0;
        foreach (var b in sim.Graph.Blocks)
        {
            int index = sites[b.Index].PlacementIndex, i = b.NodeId;
            if (index < 0 || b.Homes == 0) continue;
            var p = next.Placements[index];
            var s = p.Source!;
            double pop = s.Homes * closing.Occupancy[i] * PeoplePerHome(s.Rooms / s.Homes, closing.Rent[i], wage, next.Year);
            next.Placements[index] = p with { Source = s with { Residents = pop } };
            sim.Graph.Blocks[b.Index] = b with { Residents = pop };
            meanRent += s.Homes * closing.Rent[i];
        }
        foreach (var z in sim.Zones)
        {
            var members = z.MemberBlocks.Select(k => sim.Graph.Blocks[k]);
            sim.Zones[z.Id] = z with { Residents = members.Sum(b => b.Residents), Jobs = members.Sum(b => b.Jobs),
                Commercial = members.Sum(b => b.Commercial), Services = 0 };
        }
        ct.ThrowIfCancellationRequested();
        var end = next.SourceTotals();
        meanRent /= Math.Max(1, end.Homes);
        sim = sim with { Housing = closing, MeanRent = meanRent, ZoneDecisions = decisions };
        var summary = new GrowthTurnSummary(next.Year, end.Residents, end.Homes, end.Jobs, next.Placements.Count(Built),
            meanRent, closing.MeanWelfare + Math.Log(wage), sim.MetroCarOwnership);
        var state = new GrowthWarmState(closing.Rent, closing.Wage, sim.Assignment.EdgeFlow, closing.CommuteOd, peak, wage, target,
            [.. warm?.History ?? [], summary]) { Leaves = sim.Leaves, From = sim.Graph.From, To = sim.Graph.To };
        return new(next, sim, decisions, summary, state);
    }
}
