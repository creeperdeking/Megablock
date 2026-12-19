using System.Text.Json;
using Megablock;
using Megablock.Sim;

namespace NetworkBench;

/// <summary>Opt-in LA experiment. See thinking about cities/agricultural-settlements.md.</summary>
internal sealed class FarmStudy
{
    private const int Size = 256;
    private const double BlockKm = 0.768;
    private const double RiverRange = 5.0 / BlockKm;
    private const double CollectionRange = 5.0 / BlockKm;
    private readonly string _scenario;
    private readonly string _terrain;
    private double[] _fieldsKm2 = [];
    private int[] _plain = [], _neighbours = [], _antelope = [];
    private int _oxnard;
    private double[] _zoneX = [], _zoneY = [];
    private readonly bool _quiet;
    public double[] JobTargets { get; private set; } = [];
    public bool EnableSharedRailFreight { get; init; }
    public bool EnableLocalOfficeAndWage { get; init; }
    public Dictionary<int, (double OxHomes, double OxOcc, double OxJobs, double OxOff, double OxInd, double OxRent, double RingHomes, double MetroHomes)> Records { get; } = new();

    public FarmStudy(string scenario, string terrain, bool quiet = false)
    {
        if (scenario is not ("baseline" or "fields" or "exclude" or "stop" or "intensive" or "limited" or "limited-exclude" or "local"
            or "hub" or "hub-stop" or "hub-slow" or "hub-rural" or "hub-rural-stop" or "rural-only" or "hub-local-rural"))
            throw new ArgumentException($"Unknown --farm-study scenario: {scenario}");
        _scenario = scenario;
        _terrain = terrain;
        _quiet = quiet;
    }

    public double LandReservePerHa(int zone, double curDuHa)
    {
        if (_scenario is "hub-rural" or "hub-rural-stop" or "rural-only" or "hub-local-rural")
            return 100_000.0 + 250_000.0 * Math.Clamp(curDuHa / 12.0, 0.0, 1.0);
        return 350_000.0;
    }

    public void Prepare(UnifiedGraph graph, Zone[] zones)
    {
        JobTargets = new double[zones.Length];
        _fieldsKm2 = MeasureFields(graph, zones);

        // These coordinates define the reporting areas and the exclusion test only.
        var ids = Enumerable.Range(0, zones.Length).ToArray();
        _zoneX = zones.Select(zn => zn.CenterXCells / 256.0).ToArray();
        _zoneY = zones.Select(zn => zn.CenterYCells / 256.0).ToArray();
        double X(int i) => _zoneX[i];
        double Y(int i) => _zoneY[i];
        int Closest(double x, double y) => ids.MinBy(i => Math.Pow(X(i)-x, 2) + Math.Pow(Y(i)-y, 2));
        double Km(int i, int j) => BlockKm * Math.Sqrt(Math.Pow(X(i)-X(j), 2) + Math.Pow(Y(i)-Y(j), 2));
        _oxnard = Closest(44.2, 28.6);
        int palmdale = Closest(169.0, 88.5);
        _plain = ids.Where(i => Km(i, _oxnard) <= 10).ToArray();
        _neighbours = ids.Where(i => Km(i, _oxnard) is > 10 and <= 20).ToArray();
        _antelope = ids.Where(i => Km(i, palmdale) <= 20).ToArray();
        if (_scenario is "exclude" or "limited-exclude")
            foreach (int i in _plain) _fieldsKm2[i] = 0;
        double refHomes = _plain.Sum(i => zones[i].MemberBlocks.Sum(b => graph.Blocks[b].Homes));
        if (!_quiet)
        {
            Console.WriteLine($"Farm study {_scenario} | land (km²)  LA {_fieldsKm2.Sum():F1}  Oxnard {_plain.Sum(i => _fieldsKm2[i]):F1}  Palmdale {_antelope.Sum(i => _fieldsKm2[i]):F1}");
            Console.WriteLine($"Oxnard zones {string.Join(",", _plain)} within 10 km | {refHomes:F0} reference homes | ring 10–20 km | Palmdale within 20 km");
            Console.WriteLine("Year   Oxnard homes   Occupied    Jobs    Centre $/room/mo   Ring homes   Occupied   Palmdale homes    Metro homes   Metro residents");
        }
    }

    public void Report(GrowthSnapshot snap, double[] homes, double[] jobs, double[] occupancy, double[] rent,
        int market, double[] roadSeconds)
    {
        double Occupied(int[] area) => area.Sum(i => homes[i] * occupancy[i]);
        Records[snap.Year] = (_plain.Sum(i => homes[i]), Occupied(_plain), _plain.Sum(i => jobs[i]),
            snap.ZoneOffice.Length > 0 ? _plain.Sum(i => snap.ZoneOffice[i]) : 0,
            snap.ZoneInd.Length > 0 ? _plain.Sum(i => snap.ZoneInd[i]) : 0,
            rent[_oxnard], _neighbours.Sum(i => homes[i]), snap.Homes);
        if (_quiet) return;
        Console.WriteLine($"{snap.Year,4} {_plain.Sum(i => homes[i]),14:F0} {Occupied(_plain),10:F0} " +
            $"{_plain.Sum(i => jobs[i]),7:F0} {rent[_oxnard],17:F1} {_neighbours.Sum(i => homes[i]),12:F0} " +
            $"{Occupied(_neighbours),10:F0} {_antelope.Sum(i => homes[i]),16:F0} {snap.Homes,14:F0} {snap.Residents,17:F0}");
        if (_scenario == "local")
        {
            int connected = _antelope.Count(i => double.IsFinite(roadSeconds[i * homes.Length + market]));
            Console.WriteLine($"      Palmdale | {connected}/{_antelope.Length} zones connected by road to DTLA | " +
                $"{_antelope.Sum(i => jobs[i]):F0} jobs | highest rent ${_antelope.Max(i => rent[i]):F1}/room/month");
        }
    }

    // Reserve jobs before firm adjustment. Existing firms still move at the normal rate.
    public double Allocate(int year, int market, double[] roadSeconds, double[] homes, double[] jobs,
        double[] landHa, double industrialTarget, double[]? freightAccess = null, bool[]? hasCommRail = null)
    {
        Array.Clear(JobTargets);
        if (_scenario is "baseline" or "rural-only") return 0;
        if (_scenario is "stop" or "hub-stop" or "hub-rural-stop" && year >= 1950) return 0;

        bool isHub = _scenario is "hub" or "hub-stop" or "hub-slow" or "hub-rural" or "hub-rural-stop" or "hub-local-rural";
        bool allowLocal = _scenario is "local" or "hub-local-rural";
        double jobsPerKm2 = _scenario == "intensive" ? 50 : 20;
        int n = JobTargets.Length;

        if (!isHub)
        {
            for (int i = 0; i < n; i++)
            {
                if (!allowLocal && !double.IsFinite(roadSeconds[i * n + market])) continue;
                double built = (homes[i] / 15 + jobs[i] / 80) / landHa[i];
                JobTargets[i] = jobsPerKm2 * _fieldsKm2[i] * Math.Max(0, 1 - built);
            }
        }
        else
        {
            // Collection-point hub rule: 30% of farm jobs stay in the fields; 70% concentrate at the
            // cheapest freight-connected processing site within 12 km (rail station / fastest route to market).
            const double HubRadiusKm = 12.0;
            const double HubShare = 0.70;
            var oxSet = _scenario == "hub-slow" ? _plain.ToHashSet() : null;

            for (int i = 0; i < n; i++)
            {
                if (_fieldsKm2[i] <= 0) continue;
                bool iConn = double.IsFinite(roadSeconds[i * n + market]);
                if (!allowLocal && !iConn) continue;
                double built = (homes[i] / 15 + jobs[i] / 80) / landHa[i];
                double rawJobs = jobsPerKm2 * _fieldsKm2[i] * Math.Max(0, 1 - built);
                if (rawJobs <= 0) continue;

                // Pick cheapest reachable processing hub within 12 km of field zone i
                int bestHub = i;
                double bestCost = double.PositiveInfinity;
                for (int j = 0; j < n; j++)
                {
                    double dx = (_zoneX[i] - _zoneX[j]) * BlockKm;
                    double dy = (_zoneY[i] - _zoneY[j]) * BlockKm;
                    double dKm = Math.Sqrt(dx * dx + dy * dy);
                    if (dKm > HubRadiusKm) continue;
                    double tMkt = roadSeconds[j * n + market];
                    if (!allowLocal && !double.IsFinite(tMkt)) continue;
                    double effectiveTime = double.IsFinite(tMkt) ? tMkt : 7200.0;
                    // Rail depot bonus & freight access bonus (suppressed in Oxnard for hub-slow control!)
                    bool railHere = hasCommRail != null && hasCommRail[j] && (oxSet == null || !oxSet.Contains(j));
                    double frMult = freightAccess != null ? Math.Pow(Math.Clamp(freightAccess[j], 0.2, 4.0), -0.35) : 1.0;
                    if (oxSet != null && oxSet.Contains(j)) effectiveTime *= 1.8;
                    double cost = effectiveTime * (railHere ? 0.65 : 1.0) * frMult + dKm * 45.0;
                    if (cost < bestCost) { bestCost = cost; bestHub = j; }
                }

                // If Oxnard has degraded freight in hub-slow, valley exports also shrink 35% (higher shipping cost)
                double exportScale = (oxSet != null && oxSet.Contains(bestHub)) ? 0.65 : 1.0;
                JobTargets[i] += rawJobs * (1.0 - HubShare) * exportScale;
                JobTargets[bestHub] += rawJobs * HubShare * exportScale;
            }
        }

        double demand = JobTargets.Sum();
        if (demand <= 0) return 0;
        double budgetFrac = _scenario is "fields" or "exclude" or "stop" or "intensive" ? 0.50 : 0.10;
        double budget = industrialTarget * budgetFrac;
        double scale = Math.Min(1, budget / demand);
        for (int i = 0; i < n; i++) JobTargets[i] *= scale;
        return demand * scale;
    }

    public static void RunHubComparison(string terrainDir)
    {
        var city = ProjectStore.ParseCity(File.ReadAllText("data/city.json"), []);
        string[] runs = ["baseline", "limited", "hub", "hub-slow", "hub-stop", "rural-only", "hub-rural", "hub-rural-stop", "hub-local-rural"];
        Console.WriteLine("==============================================================================================================");
        Console.WriteLine("  AGRICULTURAL COLLECTION HUB & RURAL LAND-RESERVE CONTROLLED EXPERIMENT (LA 1860 -> 2020, 10% FARM BUDGET)");
        Console.WriteLine("==============================================================================================================");
        Console.WriteLine($"  {"Scenario",-16} | {"Ox 1900",7} {"Ox 1970",7} {"Ox 2020",7} {"OxOcc20",7} {"OxRent00",8} | {"Ring20",7} {"Palm20",7} | {"Met1900",8} {"Met2020",8}");
        Console.WriteLine(new string('-', 110));
        foreach (var name in runs)
        {
            var study = new FarmStudy(name, terrainDir, quiet: true);
            GrowthLoop.Run(city, GrowthPolicy.HistoricalLA, verbose: false, farmStudy: study);
            var r00 = study.Records[1900];
            var r70 = study.Records[1970];
            var r20 = study.Records[2020];
            Console.WriteLine($"  {name,-16} | {r00.OxHomes,7:N0} {r70.OxHomes,7:N0} {r20.OxHomes,7:N0} {r20.OxOcc,7:N0} ${r00.OxRent,7:F0} | {r20.RingHomes,7:N0} {0,7:N0} | {r00.MetroHomes,8:N0} {r20.MetroHomes,8:N0}");
        }
    }

    public static void RunSecondaryGrowthVerify(string terrainDir)
    {
        var city = ProjectStore.ParseCity(File.ReadAllText("data/city.json"), []);
        var cases = new (string Name, string Scenario, bool SharedRail, bool LocalOffWage)[]
        {
            ("A. hub-rural (prev)",            "hub-rural",      false, false),
            ("B. + Shared CommRail Freight",   "hub-rural",      true,  false),
            ("C. + Local Office/Civic & Wage", "hub-rural",      false, true),
            ("D. Full Combo (Rail+LocalOff)",  "hub-rural",      true,  true),
            ("E. Full Combo + Stop Farm 1950", "hub-rural-stop", true,  true),
        };
        Console.WriteLine("===========================================================================================================================");
        Console.WriteLine("  SECONDARY GROWTH VERIFICATION: SHARED MAINLINE RAIL FREIGHT + LOCAL OFFICE/CIVIC SPLIT + WAGE COMPETITIVENESS");
        Console.WriteLine("===========================================================================================================================");
        Console.WriteLine($"  {"Case",-30} | {"Ox1900",6} {"Ox1970",6} {"Ox2020",6} {"OxOcc20",7} | {"OxOff20",7} {"OxInd20",7} | {"Ring20",6} | {"Metro r(H/J/O/I)",19}");
        Console.WriteLine(new string('-', 123));
        foreach (var c in cases)
        {
            var study = new FarmStudy(c.Scenario, terrainDir, quiet: true)
            {
                EnableSharedRailFreight = c.SharedRail,
                EnableLocalOfficeAndWage = c.LocalOffWage,
            };
            var res = GrowthLoop.Run(city, GrowthPolicy.HistoricalLA, verbose: false, farmStudy: study);
            var r00 = study.Records[1900];
            var r70 = study.Records[1970];
            var r20 = study.Records[2020];
            Console.WriteLine($"  {c.Name,-30} | {r00.OxHomes,6:N0} {r70.OxHomes,6:N0} {r20.OxHomes,6:N0} {r20.OxOcc,7:N0} | {r20.OxOff,7:N0} {r20.OxInd,7:N0} | {r20.RingHomes,6:N0} | {res.HomesCorr2019:F2}/{res.JobsCorr2019:F2}/{res.OfficeCorr2019:F2}/{res.IndCorr2019:F2}");
        }
    }

    private double[] MeasureFields(UnifiedGraph graph, Zone[] zones)
    {
        const int stride = Size * 2 + 1;
        byte[] mesh = File.ReadAllBytes(Path.Combine(_terrain, "elevation-half.bin"));
        if (mesh.Length != stride * stride * sizeof(short))
            throw new InvalidDataException("Expected the LA 513 × 513 half-block elevation mesh.");
        int Height(int k) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(mesh.AsSpan(k * 2));
        var wet = NearRivers(Path.Combine(_terrain, "rivers.json"));
        var owner = Enumerable.Repeat(-1, Size * Size).ToArray();
        for (int i = 0; i < zones.Length; i++)
            foreach (int index in zones[i].MemberBlocks)
            {
                var cell = graph.Blocks[index];
                owner[cell.By * Size + cell.Bx] = i;
            }

        var area = new double[zones.Length];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            if (!wet[y * Size + x]) continue;
            int k = (y * stride + x) * 2;
            int centre = Height(k + stride + 1);
            if (centre <= 0) continue;
            int[] heights = [Height(k), Height(k + 2), centre, Height(k + 2 * stride), Height(k + 2 * stride + 2)];
            if (heights.Max() - heights.Min() > 20) continue;

            // Include fields outside the placed blocks. Each can supply just one zone.
            int dest = owner[y * Size + x];
            if (dest < 0)
            {
                double best = CollectionRange * CollectionRange;
                int radius = (int)CollectionRange;
                for (int v = Math.Max(0, y-radius); v <= Math.Min(Size-1, y+radius); v++)
                for (int u = Math.Max(0, x-radius); u <= Math.Min(Size-1, x+radius); u++)
                {
                    int d = (u-x)*(u-x) + (v-y)*(v-y);
                    int candidate = owner[v * Size + u];
                    if (candidate < 0 || d >= best) continue;
                    dest = candidate;
                    best = d;
                }
            }
            if (dest >= 0) area[dest] += BlockKm * BlockKm;
        }
        return area;
    }

    private static bool[] NearRivers(string path)
    {
        var wet = new bool[Size * Size];
        using var rivers = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var edge in rivers.RootElement.GetProperty("edges").EnumerateArray())
        {
            var line = edge.GetProperty("points");
            for (int j = 1; j < line.GetArrayLength(); j++)
            {
                double x0 = line[j-1][0].GetDouble(), y0 = line[j-1][1].GetDouble();
                double x1 = line[j][0].GetDouble(), y1 = line[j][1].GetDouble();
                double dx = x1 - x0, dy = y1 - y0;
                double lengthSquared = Math.Max(1e-10, dx*dx + dy*dy);
                for (int y = Math.Max(0, (int)(Math.Min(y0, y1) - RiverRange)); y < Size && y <= Math.Max(y0, y1) + RiverRange; y++)
                for (int x = Math.Max(0, (int)(Math.Min(x0, x1) - RiverRange)); x < Size && x <= Math.Max(x0, x1) + RiverRange; x++)
                {
                    if (wet[y * Size + x]) continue;
                    double u = x + 0.5 - x0, v = y + 0.5 - y0;
                    double t = Math.Clamp((u * dx + v * dy) / lengthSquared, 0, 1);
                    u -= t * dx;
                    v -= t * dy;
                    if (u*u + v*v <= RiverRange*RiverRange) wet[y * Size + x] = true;
                }
            }
        }
        return wet;
    }
}
