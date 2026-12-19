using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Megablock;
using Megablock.Sim;
using Point = (int X, int Y);

namespace NetworkBench;

internal static class NativeLosAngeles
{
    private const int Block = EditorConstants.BlockCells;
    private const int Half = Block / 2;
    private const double BlockKm = Block * EditorConstants.CellSizeMeters / 1000.0;
    private const string MapDirectory = "data/maps/3ef44815b16b40299bda90a7f9e649d5";

    private const string StarterId = "la186000000000000000000000001860";
    private const string StarterDirectory = "data/maps/" + StarterId;

    public static void Build1860()
    {
        var warnings = new List<string>();
        var source = ProjectStore.ParseCity(File.ReadAllText(MapDirectory + "/city.json"), warnings);
        if (warnings.Count != 0 || source.HalfBlockAltitudes == null || source.Year != 2019)
            throw new InvalidDataException("Expected native 2019 terrain.");
        var city = new CityDocument(source.Width, source.Height)
            { HalfBlockAltitudes = source.HalfBlockAltitudes, Wind = source.Wind };
        city.Gateways.Add(source.Gateways.Single(g => g.Name == "Port of LA/Long Beach") with { CapacityWeight = 0.15 });

        void Seed(int x, int y, int width, int height, double homes, double jobs)
        {
            homes /= width * height;
            jobs /= width * height;
            for (int j = y; j < y + height; j++)
            for (int i = x; i < x + width; i++)
            {
                if (!city.IsLand(i, j)) throw new InvalidDataException($"Ocean at {i},{j}");
                city.Placements.Add(new(i * Block, j * Block)
                {
                    Source = new(homes * 8 / 3, homes, jobs, jobs * 0.24, jobs * 0.34, jobs * 0.42, 0, homes * 3.0)
                });
            }
        }
        Seed(99, 125, 5, 5, 5000, 5800);
        Seed(66, 154, 4, 2, 1000, 1200);
        Seed(115, 137, 2, 2, 500, 500);
        Seed(94, 103, 2, 2, 500, 500);
        city.Infrastructure.AddEdge(InfrastructureKind.SurfaceRoad, 101 * Block, 127 * Block, 96 * Block, 127 * Block, new(2, 2));
        city.Infrastructure.AddEdge(InfrastructureKind.SurfaceRoad, 96 * Block, 127 * Block, 68 * Block, 155 * Block, new(2, 2));
        string json = ProjectStore.CityJson(city);
        var parsed = ProjectStore.ParseCity(json, warnings);
        if (warnings.Count != 0 || !parsed.Placements.SequenceEqual(city.Placements) || parsed.Infrastructure.Edges.Count != 2 ||
            !parsed.Gateways.SequenceEqual(city.Gateways) || !parsed.HalfBlockAltitudes!.Meters.SequenceEqual(source.HalfBlockAltitudes.Meters))
            throw new InvalidDataException("Starter round trip failed. " + string.Join(" ", warnings));
        Directory.CreateDirectory(StarterDirectory);
        File.WriteAllText(StarterDirectory + "/city.json", json);

        var catalog = JsonNode.Parse(File.ReadAllText("data/maps.json"))!;
        var maps = catalog["maps"]!.AsArray();
        if (!maps.Any(m => (string?)m!["id"] == StarterId))
        {
            maps.Add(new JsonObject { ["id"] = StarterId, ["name"] = "Los Angeles 1860" });
            File.WriteAllText("data/maps.json", catalog.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"LA 1860: {city.Placements.Count} blocks, {city.SourceTotals()} residents/homes/jobs");
    }

    // Expect higher 1900 and 1920 populations with the four rail portals.
    // The control retains all domestic tracks, depots, roads and port upgrades.
    public static void TestGrowthCalibration()
    {
        VerifyGrowthSites();
        Build1860();
        var native = ProjectStore.ParseCity(File.ReadAllText(MapDirectory + "/city.json"), []);
        var seed = ProjectStore.ParseCity(File.ReadAllText(StarterDirectory + "/city.json"), []);
        var history = new HistoricalLosAngeles(native);
        var rivers = RiverStore.Load("data/terrain/rivers.json");
        var options = new GrowthOptions();
        int[] censusThousands = [18, 22, 46, 151, 250, 648, 1150, 2597, 3253, 4934,
            7753, 9982, 11497, 14531, 16374, 17877, 18645];
        var full = new Dictionary<int, double>();

        void Run(bool railPortals, int endYear)
        {
            var city = seed.Snapshot();
            GrowthWarmState? warm = null;
            var sim = CitySimulation.Solve(city, new(options.TargetZones));
            double previous = city.SourceTotals().Residents, worstDrop = 0, decadeDrop = 0;
            int worstYear = 0;
            Console.WriteLine(railPortals ? "Full historical LA" : "Without transcontinental portals");
            Console.WriteLine("Year       Sim      Real      Diff     Homes      Jobs Rent/room/mo TradeConn ExtAccess Max2YrPopDrop");
            while (true)
            {
                int year = city.Year;
                var (pop, homes, jobs) = city.SourceTotals();
                double drop = previous - pop;
                if (drop > worstDrop) (worstDrop, worstYear) = (drop, year);
                decadeDrop = Math.Max(decadeDrop, drop);
                previous = pop;
                // Report closing stocks and rent at the census boundary, with
                // connectivity after that year's openings, before the next build.
                history.Open(city, full: true, railPortals: railPortals);
                var step = year < endYear ? CityGrowthEngine.Step(city, options, warm, rivers: rivers) : null;
                var network = step?.Simulation ??
                    CitySimulation.SolveCore(city, new(options.TargetZones), default, true, warm, out _);
                double trade = network.Freight.TradeConnectivityScore;
                double access = CityGrowthEngine.ExternalAccess(trade);
                if (!double.IsFinite(pop + homes + jobs + sim.MeanRent + trade + access))
                    throw new InvalidDataException($"Non-finite growth result in {year}.");
                if (year % 10 == 0)
                {
                    int real = censusThousands[(year - 1860) / 10] * 1000;
                    Console.WriteLine(FormattableString.Invariant(
                        $"{year} {pop,9:F0} {real,9} {pop-real,9:F0} {homes,9:F0} {jobs,9:F0} {sim.MeanRent,12:F2} {trade,9:F5} {access,9:F4} {decadeDrop,13:F0}"));
                    decadeDrop = 0;
                    if (railPortals) full.Add(year, pop);
                    else if (year >= 1880)
                        Console.WriteLine(FormattableString.Invariant(
                            $"  {year} portal effect: {full[year] - pop:F0} residents ({1 - pop / full[year]:P1} of full)"));
                }
                else if (year is 1876 or 1886 or 1914)
                    Console.WriteLine(FormattableString.Invariant($"  {year} TradeConn={trade:F5} ExtAccess={access:F4}"));
                if (step == null) break;
                if (year >= 1950 && year < 1970)
                    Console.WriteLine(FormattableString.Invariant(
                        $"  {step.City.Year} change in homes {step.Summary.Homes - homes:F0}, population {step.Summary.Population - pop:F0}"));
                (city, warm, sim) = (step.City, step.Warm, step.Simulation);
            }
            Console.WriteLine($"Max2YrPopDrop={worstDrop:F0}" + (worstYear > 0 ? $" ending in {worstYear}" : ""));
            if (!railPortals) return;
            var built = city.Infrastructure.Links().ToHashSet();
            if (native.Infrastructure.Links().Any(link => !built.Contains(link)) ||
                city.HighwayJunctions.Count != native.HighwayJunctions.Count)
                throw new InvalidDataException("Incomplete native infrastructure rollout.");
            var grid = ExplorerExport.ReadGrid("block_zones.csv");
            if (grid.Values.Max() + 1 != 351) throw new InvalidDataException("Expected 351 LA zones.");
            var fit = new ExplorerExport.GrowthGrid(grid, native).Correlations(city);
            var turn = SimApiEngine.Turn(city, sim, sim.Housing.MeanWelfare, 0);
            Console.WriteLine(FormattableString.Invariant(
                $"2020 vs 2019 Pearson (351 zones): homes {fit.Homes:F3}, jobs {fit.Jobs:F3}, office {fit.Office:F3}, industrial {fit.Industry:F3}"));
            Console.WriteLine($"Oxnard (10 km) {turn.OxnardHomes:F0} homes, Palmdale (20 km) {turn.PalmdaleHomes:F0} homes");
        }

        // The transit-first variant must retain its early radials and never
        // inherit a freeway, including years shared with surface openings.
        var transit = seed.Snapshot();
        for (; transit.Year <= 2020; transit.Year += 2)
        {
            history.Open(transit, full: true, transitFirst: true);
            if (transit.Year == 1940 && !transit.Infrastructure.Edges.Any(e => e.Rail?.Mode == RailMode.Subway))
                throw new InvalidDataException("Missing transit-first subway.");
        }
        if (transit.Infrastructure.Edges.Any(e => e.Kind == InfrastructureKind.Highway))
            throw new InvalidDataException("Unexpected transit-first freeway.");
        Run(true, 2020);
        Run(false, 1920);
    }

    // Expect earlier processing jobs around Oxnard, then more airport-linked employment at Palmdale.
    // The control measures their joint effect. Both runs keep the US-101 portal and the same roads.
    public static void TestGrowthHistorical()
    {
        var rivers = RiverStore.Load("data/terrain/rivers.json");
        var warnings = new List<string>();
        var native = ProjectStore.ParseCity(File.ReadAllText(MapDirectory + "/city.json"), warnings);
        var start = ProjectStore.ParseCity(File.ReadAllText(StarterDirectory + "/city.json"), warnings);
        if (warnings.Count != 0 || native.Year != 2019 || start.Year != 1860 ||
            !FarmlandMap.ComputeFertileMask(start.HalfBlockAltitudes, rivers).Any(v => v))
            throw new InvalidDataException("Expected 1860 and 2019 LA maps with fertile terrain. " + string.Join(" ", warnings));
        var history = new HistoricalLosAngeles(native);

        static void Print(CityDocument city, CitySimulationResult sim, string label)
        {
            var totals = city.SourceTotals();
            double transit = sim.ModeShares[(int)TravelMode.Bus] + sim.ModeShares[(int)TravelMode.UrbanRail]
                + sim.ModeShares[(int)TravelMode.CommuterRail];
            var homes = new double[5];
            var jobs = new double[5];
            foreach (var p in city.Placements)
            {
                if (p.Source is not { } s) continue;
                double x = p.X + Half, y = p.Y + Half;
                int region = HistoricalLosAngeles.Distance(x / Block, y / Block, 44, 29) <= 10 ? 0 :
                    HistoricalLosAngeles.Distance(x / Block, y / Block, 169, 88) <= 20 ? 1 :
                    Validation.BasinAt(x, y) switch { 5 => 2, 6 => 3, 0 or 1 => 4, _ => -1 };
                if (region < 0) continue;
                homes[region] += s.Homes;
                jobs[region] += s.Jobs;
            }
            int built = city.Placements.Count(p => p.Source is { Homes: > 0 } or { Jobs: > 0 });
            Console.WriteLine($"{city.Year} {label,-7} {totals.Residents,9:F0} {totals.Homes,8:F0} {built,6} " +
                $"{sim.MeanRent,6:F1} {100 * sim.MetroCarOwnership,5:F1} {sim.MeanCommuteMin,5:F1} {100 * transit,5:F1} " +
                string.Join(" ", homes.Select((h, i) => $"{h,7:F0}/{jobs[i],7:F0}")));
        }

        Console.WriteLine("Year Case          Pop    Homes Blocks Rent$/room/mo Car% Min Transit% | Homes/Jobs: Oxnard Palmdale/Lancaster Orange County Inland Empire DTLA/Westside");
        var cities = new[] { start, start.Snapshot() };
        var warm = new GrowthWarmState?[2];
        var initial = CitySimulation.Solve(start, new(256));
        for (int i = 0; i < 2; i++) Print(cities[i], initial, i == 0 ? "Full" : "Control");
        for (int year = 1860; year < 2060; year += 2)
        for (int i = 0; i < cities.Length; i++)
        {
            history.Open(cities[i], i == 0, Console.WriteLine);
            var step = CityGrowthEngine.Step(cities[i], warm: warm[i], rivers: rivers);
            if (step.City.Year != year + 2 ||
                !double.IsFinite(step.Summary.Population + step.Summary.Homes + step.Summary.Jobs +
                    step.Summary.MeanRent + step.Summary.CarOwnership + step.Simulation.MeanCommuteMin +
                    step.Simulation.ModeShares.Sum()) ||
                (cities[i].Year >= 1898 && step.Simulation.Depots.Count != (i == 0 ? 5 : 4)))
                throw new InvalidDataException($"Invalid growth step or missing rail depot at {cities[i].Year}.");
            cities[i] = step.City;
            warm[i] = step.Warm;
            if (step.City.Year is 1900 or 1940 or 1960 or 1980 or 2000 or 2020 or 2060)
                Print(step.City, step.Simulation, i == 0 ? "Full" : "Control");
        }
    }

    public static void TestGrowthWithInfra()
    {
        var la2019 = ProjectStore.ParseCity(File.ReadAllText(MapDirectory + "/city.json"), []);
        var start = ProjectStore.ParseCity(File.ReadAllText(StarterDirectory + "/city.json"), []);
        var links2019 = la2019.Infrastructure.Links();
        var artLinks = links2019.Where(l => l.Kind == InfrastructureKind.SurfaceRoad).ToArray();
        var railLinks = links2019.Where(l => l.Kind == InfrastructureKind.Railway).ToArray();
        var hwLinks = links2019.Where(l => l.Kind == InfrastructureKind.Highway).ToArray();
        var junctions = la2019.HighwayJunctions.ToArray();
        var airports = la2019.Gateways.Where(g => g.Kind == CityGatewayKind.Airport).ToArray();

        void RunCase(string label, bool addArt, bool addHw, bool addRail, bool addAirports, CityPolicy policy)
        {
            var city = start.Snapshot();
            city.Policy = policy;
            GrowthWarmState? warm = null;
            bool addedArt = false, addedHw = false, addedRail = false, addedAir = false;
            var sw = Stopwatch.StartNew();
            Console.WriteLine($"\n--- {label} ---");
            for (int i = 1; i <= 100; i++)
            {
                int yr = city.Year;
                if (addArt && !addedArt && yr >= 1900)
                {
                    foreach (var l in artLinks) city.Infrastructure.AddEdge(l.Kind, l.X0, l.Y0, l.X1, l.Y1, l.Lanes, l.Rail);
                    addedArt = true;
                }
                if (addRail && !addedRail && yr >= 1890)
                {
                    foreach (var l in railLinks) city.Infrastructure.AddEdge(l.Kind, l.X0, l.Y0, l.X1, l.Y1, l.Lanes, l.Rail);
                    addedRail = true;
                }
                if (addHw && !addedHw && yr >= 1946)
                {
                    foreach (var l in hwLinks) city.Infrastructure.AddEdge(l.Kind, l.X0, l.Y0, l.X1, l.Y1, l.Lanes, l.Rail);
                    city.HighwayJunctions.Clear();
                    city.HighwayJunctions.AddRange(junctions.Select(j => j with { Turns = j.Turns?.ToArray() }));
                    addedHw = true;
                }
                if (addAirports && !addedAir && yr >= 1948)
                {
                    foreach (var a in airports) city.Gateways.Add(a with { });
                    // Upgrade Port of LA/LB to modern container capacity
                    for (int g = 0; g < city.Gateways.Count; g++)
                        if (city.Gateways[g].Kind == CityGatewayKind.Seaport)
                            city.Gateways[g] = city.Gateways[g] with { CapacityWeight = 3.0 };
                    addedAir = true;
                }
                var step = CityGrowthEngine.Step(city, warm: warm);
                city = step.City;
                warm = step.Warm;
                var s = step.Summary;
                if (s.Year is 1900 or 1940 or 1970 or 2000 or 2020 or 2060)
                    Console.WriteLine($"  {s.Year} pop={s.Population / 1e6,5:F2}M homes={s.Homes / 1e6,4:F2}M blocks={s.BuiltBlocks,5} rent=${s.MeanRent,5:F0} car={s.CarOwnership * 100,4:F1}% comm={step.Simulation.MeanCommuteMin,4:F1}m tr={(step.Simulation.ModeShares[(int)TravelMode.Bus] + step.Simulation.ModeShares[(int)TravelMode.UrbanRail] + step.Simulation.ModeShares[(int)TravelMode.CommuterRail]) * 100,4:F1}%");
            }
            Console.WriteLine($"  Elapsed: {sw.Elapsed.TotalSeconds:F1}s");
        }

        RunCase("1. No extra infra (baseline Townhouse 42)", false, false, false, false, CityPolicy.Default);
        RunCase("2. LA Arterials + Highways + Rail + Airports (Townhouse 42)", true, true, true, true, CityPolicy.Default);
        RunCase("3. LA Full Infra + Transit-Oriented Upzoning (LowRise 90 + Station Upzoning)", true, true, true, true,
            CityPolicy.Default with { DefaultResidentialTier = ResidentialDensityTier.LowRise90, TransitStationUpzoning = true });
        RunCase("4. LA Full Infra + European Transit Policy + Station Upzoning", true, true, true, true,
            new CityPolicy(0.50, 0.65, 0.90, 3500, 0.55, 0.72, ResidentialDensityTier.LowRise90, true, false));
    }

    public static void TestGrowth()
    {
        VerifyGrowthSites();
        string working = File.ReadAllText("data/city.json");
        string saved = File.ReadAllText(StarterDirectory + "/city.json");
        var start = ProjectStore.ParseCity(saved, []);
        void Run(string label, CityDocument city, int turns)
        {
            GrowthWarmState? warm = null;
            var timer = Stopwatch.StartNew();
            for (int i = 1; i <= turns; i++)
            {
                double before = city.SourceTotals().Homes;
                var step = CityGrowthEngine.Step(city, warm: warm);
                city = step.City;
                warm = step.Warm;
                var s = step.Summary;
                if (s.Year != 1860 + 2 * i || !double.IsFinite(s.Population + s.Jobs + s.Homes + s.Welfare + s.CarOwnership + s.MeanRent)
                    || s.Homes > before + CityGrowthEngine.BuilderCapacity(before) + 1e-5
                    || !double.IsFinite(step.Simulation.MeanCommuteMin + step.Simulation.MeanCommuteKm)
                    || step.Simulation.Housing.Rent.Any(x => !double.IsFinite(x))
                    || step.ZoneDecisions.Any(d => d == null || !double.IsFinite(d.NetLandValuePerHa))
                    || city.Placements.Any(p => p.Source is { Homes: < 0 } or { Residents: < 0 } or { Jobs: < 0 }))
                    throw new InvalidDataException(s.ToString());
                if (i == 1 || i % 10 == 0)
                    Console.WriteLine($"{label} {s.Year} pop {s.Population:N0} homes {s.Homes:N0} jobs {s.Jobs:N0} blocks {s.BuiltBlocks} rent {s.MeanRent:F1} welfare {s.Welfare:F3} cars {s.CarOwnership:P1} {timer.Elapsed.TotalMilliseconds / i:F0} ms/turn");
            }
        }
        Run("Sandbox", start, 100); // Checkpoints at 40 and 80 turns, then verify the 2060 endpoint.
        start.Infrastructure.AddEdge(InfrastructureKind.Railway, 99 * Block, 127 * Block, 106 * Block, 127 * Block,
            rail: new(RailMode.LightRail));
        Run("Default", start, 40);
        var belt = start.Snapshot();
        belt.Policy = belt.Policy with { SeparateHeavyIndustry = true };
        for (int y = 152; y <= 158; y++)
        for (int x = 65; x <= 72; x++)
            if (belt.IsLand(x, y))
                belt.LandZoning[(x, y)] = new(ResidentialDensityTier.None, BlockUses.Industrial);
        for (int y = 124; y <= 130; y++)
        for (int x = 98; x <= 104; x++)
            if ((x is 98 or 104 || y is 124 or 130) && belt.IsLand(x, y))
                belt.LandZoning[(x, y)] = new(ResidentialDensityTier.None, BlockUses.Park);
        Run("Separate+parks", belt, 40);
        var transit = start.Snapshot();
        transit.Policy = transit.Policy with { TransitStationUpzoning = true };
        Run("Station upzoning", transit, 40);
        if (working != File.ReadAllText("data/city.json") || saved != File.ReadAllText(StarterDirectory + "/city.json"))
            throw new InvalidOperationException("Growth modified a save.");
        Console.WriteLine("Working and starter city files unchanged.");
    }

    private static void VerifyGrowthSites()
    {
        var grid = Enumerable.Repeat(10f, 15 * 15).ToArray();
        grid[7 * 15 + 3] = 0;
        grid[11 * 15 + 7] = 250;
        var city = new CityDocument(7 * Block, 7 * Block) { HalfBlockAltitudes = new(Half, 15, 15, grid) };
        city.Placements.Add(new(3 * Block, 3 * Block) { Source = new(2500, 1000, 1400, 400, 400, 600, 0) });
        var session = new EditorSession(city);
        session.SetTool(PaintTool.Zoning);
        session.DrawingZoning = new(ResidentialDensityTier.None, BlockUses.Park);
        if (session.TryPaintZoning(Block, 3 * Block) || !session.TryPaintZoning(3 * Block, 2 * Block))
            throw new InvalidOperationException("Land or ocean brush failure.");
        var housing = new BlockZoning(ResidentialDensityTier.Townhouse42, BlockUses.Residential);
        session.DrawingZoning = housing;
        session.TryPaintZoning(4 * Block, 3 * Block);
        var partial = CityGrowthEngine.EvaluateSite(new(900, 300, 0, 0, 0, 0, 0), housing, 450, 0);
        if (partial.Action != "Build" || partial.ExistingValuePerHa != 0)
            throw new InvalidOperationException("Infill charged for demolition.");
        var step = CityGrowthEngine.Step(city);
        var closing = step.Simulation.Housing;
        if (step.Summary.Homes is <= 1000 or > 1250.00001 ||
            !step.Warm.Rent.SequenceEqual(closing.Rent) || !step.Warm.Wage.SequenceEqual(closing.Wage) ||
            Math.Abs(closing.WorkersHoused.Sum() - step.Summary.Jobs) > 1e-5 ||
            Math.Abs(step.Summary.Welfare - closing.MeanWelfare - Math.Log(step.Warm.AgglomWage)) > 1e-8)
            throw new InvalidOperationException("Closing market or construction capacity failure.");
        var land = step.Simulation.Nuisance;
        if (land.BlockHillBonus[3 * 256 + 4] != 0 || land.BlockHillBonus[4 * 256 + 3] <= 0 ||
            step.City.Placements.Any(p => (p.X / Block, p.Y / Block) is (1, 3) or (3, 5) or (3, 4) or (3, 2)) ||
            !step.City.Placements.Any(p => p.X == 4 * Block && p.Y == 3 * Block && p.Zoning == housing && p.Source!.Homes >= 3))
            throw new InvalidOperationException("Terrain or zoning failure.");
        session.ApplyGrowthStep(step.City);
        if (city.Year != 1862 || city.LandZoning.Count != 1 || !session.TryUndo() || city.Year != 1860 ||
            city.LandZoning.Count != 2 || !session.TryRedo() || city.Year != 1862)
            throw new InvalidOperationException("Growth history failure.");
        var loaded = ProjectStore.ParseCity(ProjectStore.CityJson(city), []);
        if (!loaded.Placements.SequenceEqual(city.Placements) || !loaded.LandZoning.SequenceEqual(city.LandZoning))
            throw new InvalidOperationException("Growth JSON round trip failed.");
        Console.WriteLine("Infill, capacity, closing market, frontier, terrain, zoning, undo/redo and in-memory JSON checks passed.");
    }

    public static void Build()
    {
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText("data/city.json"), warnings);
        if (warnings.Count != 0 || city.Year != 2019 || city.Placements.Count != 12726)
            throw new InvalidDataException("Expected the LA 2019 map. " + string.Join(" ", warnings));
        for (int i = 0; i < city.Placements.Count; i++)
        {
            var p = city.Placements[i];
            if (p.Source != null) city.Placements[i] = p with { Zoning = Zoning(p.Source) };
        }
        AddRailAndGateways(city);
        AddArterials(city);
        var native = ProjectStore.ParseCity(ProjectStore.CityJson(city), warnings);
        if (warnings.Count != 0 || !native.Placements.SequenceEqual(city.Placements)
            || !native.PerimeterRoads.SequenceEqual(city.PerimeterRoads)
            || !native.Infrastructure.Edges.SequenceEqual(city.Infrastructure.Edges)
            || !native.Gateways.SequenceEqual(city.Gateways))
            throw new InvalidDataException("Native round trip failed. " + string.Join(" ", warnings));
        Console.WriteLine($"LA {native.Year}: {native.Placements.Count} blocks, {native.Gateways.Count} gateways, " +
            $"{native.Infrastructure.Edges.Count(e => e.Rail.HasValue)} rail segments");
        Console.WriteLine($"{native.Infrastructure.Edges.Count(e => e.Kind == InfrastructureKind.SurfaceRoad)} native surface edges");
        var exits = HighwayPlan.Capture(native, MapParcels.CaptureParcels(native)).Exits.ToArray();
        Console.WriteLine($"E5 automatic exits: {exits.Length}, " +
            string.Join(", ", exits.GroupBy(e => e.Ramps!.Value).OrderBy(g => g.Key.Entry)
                .Select(g => $"{g.Count()} at {g.Key.Entry}/{g.Key.Exit} veh/h")));
        MeasureEdits(native);
        Score(native, 1199);
        var session = new EditorSession(native);
        ProjectStore.Save(session, MapDirectory);
        ProjectStore.Save(session, "data");
    }

    private static BlockZoning Zoning(SourceCounts s)
    {
        double density = s.Homes / (BlockKm * BlockKm * 100);
        var tier = ResidentialDensityTier.None;
        BlockUses uses = BlockUses.None;
        if (s.Homes > 0 || s.Residents > 0)
        {
            uses |= BlockUses.Residential;
            tier = ResidentialDensityTier.Detached15;
            while (tier < ResidentialDensityTier.HighRise360 && tier.MaxDuPerHa() < density) tier++;
        }
        if (s.Commercial > 0 || s.Services > 0) uses |= BlockUses.Commercial;
        if (s.Office > 0) uses |= BlockUses.Office;
        if (s.Industrial > 0) uses |= BlockUses.Industrial;
        return new(tier, uses);
    }

    private readonly record struct Arterial(int Lanes, bool IsTrunk);

    private static void AddArterials(CityDocument city)
    {
        city.PerimeterRoads.Clear();
        var net = city.Infrastructure;
        const InfrastructureKind kind = InfrastructureKind.SurfaceRoad;
        var blocks = city.Placements.Select(p => (p.X / Block, p.Y / Block)).ToHashSet();
        bool Built(int x, int y)
        {
            // A half-block midpoint can lie on a boundary, but never at a corner.
            int i = x / Block, j = y / Block;
            return blocks.Contains((i, j)) ||
                (x % Block == 0 && blocks.Contains((i - 1, j))) ||
                (y % Block == 0 && blocks.Contains((i, j - 1)));
        }

        var nodes = net.Nodes.ToDictionary(n => n.Id);
        var protectedPoints = city.Gateways.Select(g => (g.X, g.Y)).ToHashSet();
        bool Keep(InfrastructureEdge edge)
        {
            if (edge.Kind != kind) return true;
            var a = nodes[edge.From];
            var b = nodes[edge.To];
            int dx = Math.Sign(b.X - a.X) * Half, dy = Math.Sign(b.Y - a.Y) * Half;
            int steps = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)) / Half;
            // Each straight half-block interval is entirely inside/on a block
            // or entirely in a gap. Keep the whole bridge at its original width.
            for (int i = 0; i < steps; i++)
            {
                if (Built(a.X + i * dx + dx / 2, a.Y + i * dy + dy / 2)) continue;
                for (int j = 0; j <= steps; j++)
                    protectedPoints.Add((a.X + j * dx, a.Y + j * dy));
                return true;
            }
            return false;
        }
        var retained = net.Edges.Where(Keep).ToArray();
        // Reuse node IDs at unchanged coordinates until all layers are rebuilt.
        net.Restore(net.Nodes.ToArray(), retained);

        using var source = JsonDocument.Parse(File.ReadAllBytes("tools/sim-explorer/public/la-data.json"));
        var roads = source.RootElement.GetProperty("arterialRoads");
        var graph = new Dictionary<(Point A, Point B), Arterial>();
        foreach (var road in roads.EnumerateArray())
        {
            int Coord(int i) => checked((int)Math.Round(road[i].GetDouble()));
            Point a = (Coord(0), Coord(1)), b = (Coord(2), Coord(3));
            if (!SurfaceRoad.Straight(a.X, a.Y, b.X, b.Y) ||
                Math.Min(a.X, b.X) < 0 || Math.Min(a.Y, b.Y) < 0 ||
                Math.Max(a.X, b.X) > city.Width / Block || Math.Max(a.Y, b.Y) > city.Height / Block)
                throw new InvalidDataException(road.ToString());

            int count = (int)Math.Round(road[4].GetDouble());
            bool trunk = road[5].GetInt32() != 0;
            int lanes = count >= 4 && trunk ? 4 : Math.Clamp(count, 2, 3);
            var key = Edge(a, b);
            var old = graph.GetValueOrDefault(key);
            graph[key] = new(Math.Max(old.Lanes, lanes), old.IsTrunk || trunk);
        }

        Prune(graph, protectedPoints);
        Console.WriteLine($"LA arterials: {roads.GetArrayLength()} raw -> {graph.Count} cleaned segments");
        foreach (var ((a, b), road) in graph)
        {
            int x = a.X * Block, y = a.Y * Block;
            int dx = Math.Sign(b.X - a.X) * Half, dy = Math.Sign(b.Y - a.Y) * Half;
            while (x != b.X * Block || y != b.Y * Block)
            {
                if (!net.OverlapsRoad(new(kind, x, y, x + dx, y + dy)))
                    net.AddEdge(kind, x, y, x + dx, y + dy, new(road.Lanes, road.Lanes));
                x += dx;
                y += dy;
            }
        }
        net.SplitCrossings();
        net.MergeStraightRuns();

        // Merging swaps edges and can flip symmetric roads. Stabilize the save
        // order and discard nodes left behind by the previous import.
        var edges = net.Edges.Select(e => e.Kind == kind && e.From > e.To
                ? e with { From = e.To, To = e.From } : e)
            .OrderBy(e => e.Kind).ThenBy(e => e.From).ThenBy(e => e.To).ThenBy(e => e.Rail?.Mode).ToArray();
        var used = edges.SelectMany(e => new[] { e.From, e.To }).ToHashSet();
        net.Restore(net.Nodes.Where(n => used.Contains(n.Id)).ToArray(), edges);
    }

    private static (Point A, Point B) Edge(Point a, Point b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

    private static void Prune(Dictionary<(Point A, Point B), Arterial> graph, HashSet<Point> protectedCells)
    {
        var neighbors = new Dictionary<Point, HashSet<Point>>();
        void Connect(Point a, Point b)
        {
            if (!neighbors.TryGetValue(a, out var adjacent)) neighbors[a] = adjacent = [];
            adjacent.Add(b);
        }
        foreach (var (a, b) in graph.Keys)
        {
            Connect(a, b);
            Connect(b, a);
        }
        void Remove(Point a, Point b)
        {
            graph.Remove(Edge(a, b));
            neighbors[a].Remove(b);
            neighbors[b].Remove(a);
        }

        bool Protected(Point p) => protectedCells.Contains((p.X * Block, p.Y * Block));
        bool Stub(Point p) => neighbors[p].Count == 1 && !Protected(p);
        // Snapshot each pass to bound trimming to two blocks per exposed end.
        for (int pass = 0; pass < 2; pass++)
        {
            var stubs = graph.Keys.Where(e => Math.Max(Math.Abs(e.A.X - e.B.X), Math.Abs(e.A.Y - e.B.Y)) <= 1
                && (Stub(e.A) || Stub(e.B))).ToArray();
            foreach (var (a, b) in stubs) Remove(a, b);
        }

        bool Continues(Point a, Point b) =>
            neighbors[a].Contains((2 * a.X - b.X, 2 * a.Y - b.Y)) ||
            neighbors[b].Contains((2 * b.X - a.X, 2 * b.Y - a.Y));
        foreach (var (a, b) in graph.Keys.ToArray())
        {
            if (Math.Abs(a.X - b.X) != 1 || Math.Abs(a.Y - b.Y) != 1) continue;
            foreach (Point c in new Point[] { (a.X, b.Y), (b.X, a.Y) })
            {
                if (!graph.TryGetValue(Edge(a, c), out var ac) || !graph.TryGetValue(Edge(c, b), out var cb))
                    continue;
                if (neighbors[c].Count == 2 && !Protected(c))
                {
                    var diagonal = graph[(a, b)];
                    graph[(a, b)] = new(Math.Max(diagonal.Lanes, Math.Min(ac.Lanes, cb.Lanes)),
                        diagonal.IsTrunk || (ac.IsTrunk && cb.IsTrunk));
                    Remove(a, c);
                    Remove(c, b);
                }
                else if (!Continues(a, b))
                {
                    Remove(a, b);
                    break;
                }
                else if (!Continues(a, c)) Remove(a, c);
                else if (!Continues(c, b)) Remove(c, b);
            }
        }

        var seen = new HashSet<Point>();
        foreach (var start in neighbors.Keys)
        {
            if (!seen.Add(start)) continue;
            var component = new List<Point> { start };
            int degree = 0;
            for (int i = 0; i < component.Count; i++)
            {
                var adjacent = neighbors[component[i]];
                degree += adjacent.Count;
                foreach (var next in adjacent)
                    if (seen.Add(next)) component.Add(next);
            }
            if (degree / 2 > 2 || component.Any(Protected)) continue;
            foreach (var a in component)
                foreach (var b in neighbors[a]) graph.Remove(Edge(a, b));
        }
    }

    private static void AddRailAndGateways(CityDocument city)
    {
        var net = city.Infrastructure;
        // Re-importing replaces the generated rail layer, retaining shared road nodes.
        var other = net.Edges.Where(e => e.Kind != InfrastructureKind.Railway).ToArray();
        net.Restore(net.Nodes.ToArray(), other);
        foreach (var line in File.ReadLines("tools/network-bench/out/la_rail.csv").Skip(1))
        {
            var f = line.Split(',');
            var mode = f[0] switch
            {
                "subway" => RailMode.Subway, "light_rail" => RailMode.LightRail,
                "commuter" => RailMode.CommuterRail, _ => throw new InvalidDataException(line)
            };
            int Cell(int i) => int.Parse(f[i]) * Block + Half;
            net.AddEdge(InfrastructureKind.Railway, Cell(1), Cell(2), Cell(3), Cell(4), rail: new(mode, int.Parse(f[^1])));
        }

        // Explorer's LA coordinates are in blocks. Keep exact gateway locations
        // and snap only the track geometry to the half-block lattice.
        (double X, double Y) port = (68.9, 157.2), hobart = (100.2, 135.9), industry = (126, 152),
            ontario = (152.7, 185.1), yard = (181.1, 206.7), i15 = (206.6, 167), i10 = (195, 245), north = (124.7, 25);
        city.Gateways.Clear();
        void Gateway(string name, CityGatewayKind kind, (double X, double Y) p, double weight) =>
            city.Gateways.Add(new(name, kind, (int)Math.Round(p.X * Block), (int)Math.Round(p.Y * Block), weight));
        Gateway("Port of LA/Long Beach", CityGatewayKind.Seaport, port, 3.0);
        Gateway("LAX Airport", CityGatewayKind.Airport, (76.8, 122.9), 1);
        Gateway("Ontario Airport", CityGatewayKind.Airport, ontario, 0.30);
        Gateway("I-10 East Portal", CityGatewayKind.BorderPortal, i10, 1.2);
        Gateway("I-15 NE Portal", CityGatewayKind.BorderPortal, i15, 1.1);
        Gateway("I-5 North Portal", CityGatewayKind.BorderPortal, north, 0.9);
        Gateway("I-5 South Portal", CityGatewayKind.BorderPortal, (90, 248), 0.6);

        void Route((double X, double Y) a, (double X, double Y) b)
        {
            int Snap(double d) => (int)Math.Round(d * 2);
            int x = Snap(a.X), y = Snap(a.Y), dx = Snap(b.X) - x, dy = Snap(b.Y) - y;
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int px = x, py = y;
            for (int i = 1; i <= steps; i++)
            {
                int nx = x + (int)Math.Round(dx * i / (double)steps);
                int ny = y + (int)Math.Round(dy * i / (double)steps);
                net.AddEdge(InfrastructureKind.Railway, px * Half, py * Half, nx * Half, ny * Half,
                    rail: new(RailMode.FreightRail));
                (px, py) = (nx, ny);
            }
        }
        Route(port, hobart);
        Route(hobart, industry);
        Route(industry, ontario);
        Route(ontario, yard);
        Route(yard, i15);
        Route(yard, i10);
        Route(hobart, north);
    }

    private static double Median(Action action, int samples = 7)
    {
        action();
        double[] times = new double[samples];
        for (int i = 0; i < times.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            action();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(times);
        return times[times.Length / 2];
    }

    private static void MeasureEdits(CityDocument city)
    {
        const int area = AutoHighwayExits.BufferSize;
        var grid = new double[area];
        var scratch = new double[area];
        double density = Median(() => AutoHighwayExits.CatchmentDensity(city, grid, scratch));
        double capture = Median(() => HighwayPlan.Capture(city, MapParcels.CaptureParcels(city)));
        double offsets = Median(() => InfrastructureOffset.PrepareAll(city.Infrastructure.Links()));
        var copy = new InfrastructureNetwork();
        copy.Restore(city.Infrastructure.Nodes, city.Infrastructure.Edges);
        int y = 110 * Block;
        double connect = Median(() =>
        {
            y += Half;
            if (!copy.TryConnect(InfrastructureKind.Highway, 70 * Block, y, 130 * Block, y))
                throw new InvalidOperationException("Benchmark highway already present.");
        });
        Console.WriteLine($"Warm medians (ms): catchment {density:F3}, TryConnect {connect:F3}, HighwayPlan.Capture {capture:F3}, InfrastructureOffset.PrepareAll {offsets:F3}");
    }

    public static void Score(CityDocument city, int target)
    {
        var r = CitySimulation.Solve(city, new(TargetZones: target));
        Console.WriteLine($"Native zero-sidecar LA, {r.Zones.Length} zones (target {target}), {r.SolveMs:F0} ms");
        Console.WriteLine($"Commute {r.MeanCommuteMin:F2} min / {r.MeanCommuteKm:F2} km, ownership {r.MetroCarOwnership:P2}, mean rent {r.MeanRent:F2} USD/room/month");
        Console.WriteLine($"VMT highway {r.HighwayVmtShare:P2}, arterial {r.ArterialVmtShare:P2}, local {r.LocalVmtShare:P2}");
        Console.WriteLine(string.Join(", ", Enum.GetValues<TravelMode>().Select(m => $"{m} {r.ModeShares[(int)m]:P2}")));
        Console.WriteLine(string.Join(", ", r.Stations.GroupBy(s => s.Mode).Select(g => $"{g.Key} stations {g.Count()}")));
        Console.WriteLine($"Heavy truck trips {r.Freight.HeavyTruckTrips:F1}, freight rail trips {r.Freight.HeavyRailTrips:F1}");
        var model = new NuisanceModel(city, r.Graph, r.Zones);
        NuisanceResult? final = null;
        void Full() => final = NuisanceModel.Compute(city, r.Graph, r.Zones, r.Assignment.EdgeFlow);
        double uncached = Median(() => { NuisanceModel.ClearTerrainCache(); Full(); }, 15);
        double full = Median(Full, 15);
        double update = Median(() => model.UpdateTraffic(r.Assignment.EdgeFlow), 15);
        if (!final!.BlockTotalNuisance.SequenceEqual(r.Nuisance.BlockTotalNuisance) ||
            !final.BlockDesirability.SequenceEqual(r.Nuisance.BlockDesirability) ||
            !model.Result.ZoneDesirability.SequenceEqual(r.Nuisance.ZoneDesirability))
            throw new InvalidOperationException("Final flow and incremental nuisance results differ.");
        Console.WriteLine($"NuisanceModel medians: new terrain {uncached:F3} ms, same terrain {full:F3} ms, traffic update {update:F3} ms");
    }
}
