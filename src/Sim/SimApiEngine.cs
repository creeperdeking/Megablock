using System.Collections.Concurrent;
using System.Diagnostics;

namespace Megablock.Sim;

public sealed record ApiHealthDto(string EngineVersion, string DataDir, int MapCount, int RiverEdgeCount);
public sealed record ApiMapSlotDto(string Id, string Name, bool IsCurrent, int Year, double Residents,
    double Homes, double Jobs, int Blocks, double WindDx, double WindDy, string WindLabel);
public sealed record ApiEraCurvesDto(int[] Years, ApiEraChart[] Charts);
public sealed record ApiEraChart(string Title, string Unit, double MinY, double MaxY, int[] Milestones, ApiEraSeries[] Series);
public sealed record ApiEraSeries(string Name, string HexColor, string ValueFormat, int? UnlockYear, double?[] Values);

public sealed record ApiSolveRequest(string? MapId = null, int TargetZones = 400, bool UseLiveCityJson = false,
    int? YearOverride = null, CityPolicy? Policy = null);
public sealed record ApiGrowthStartRequest(string? MapId = null, string Preset = "sandbox",
    CityPolicy? Policy = null, int TargetZones = 256);
public sealed record ApiGrowthStepRequest(string SessionId, int Turns = 1, CityPolicy? Policy = null);
public sealed record ApiGrowthResponse(string SessionId, string Preset, ApiGrowthTurn[] Timeline, ApiSolveResponse Latest);
public sealed record ApiGrowthTurn(int Year, double Population, double Homes, double Jobs, int BuiltBlocks,
    double MeanRent, double Welfare, double CarOwnership, double MeanCommuteMin, double[] ModeShares,
    double OxnardHomes, double OxnardJobs, double PalmdaleHomes, double PalmdaleJobs, double TurnMs);

public sealed partial class SimApiEngine
{
    private readonly string _dataDir;
    private readonly RiverGraph _rivers;
    private readonly ConcurrentDictionary<string, GrowthSession> _sessions = new();
    private long _access;

    public SimApiEngine(string dataDir)
    {
        _dataDir = Path.GetFullPath(dataDir);
        var path = Path.Combine(_dataDir, "terrain", "rivers.json");
        _rivers = File.Exists(path) ? RiverStore.Load(path) : RiverGraph.Empty;
    }

    private MapCatalog Catalog() => MapCatalog.Open(_dataDir, readOnly: true);

    public ApiHealthDto Health() => new("4C", _dataDir, Catalog().Maps.Count, _rivers.Edges.Count);

    // Every parse gives this operation its own snapshot. Never activate a slot or repair a save.
    private CityDocument Read(MapSlot? slot)
    {
        string dir = slot == null ? _dataDir : Path.Combine(_dataDir, "maps", slot.Id);
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText(Path.Combine(dir, "city.json")), warnings);
        if (warnings.Count != 0) throw new InvalidDataException(warnings[0]);
        return city;
    }

    private static MapSlot Find(MapCatalog catalog, string id) =>
        catalog.Maps.FirstOrDefault(m => m.Id == id) ?? throw new KeyNotFoundException("Unknown map ID.");

    public ApiMapSlotDto[] ListMaps()
    {
        var catalog = Catalog();
        return catalog.Maps.Select(slot =>
        {
            var city = Read(slot);
            var (people, homes, jobs) = city.SourceTotals();
            return new ApiMapSlotDto(slot.Id, slot.Name, slot.Id == catalog.CurrentId, city.Year,
                people, homes, jobs, city.Placements.Count, city.Wind.Dx, city.Wind.Dy, city.Wind.CompassLabel(49));
        }).ToArray();
    }

    public ApiEraCurvesDto GetEraCurves()
    {
        int[] years = Enumerable.Range(0, (EraCurves.MaxYear - EraCurves.MinYear) / 2 + 1)
            .Select(i => EraCurves.MinYear + 2 * i).ToArray();
        static double? Sample(double v) => double.IsFinite(v) ? v : null;
        return new(years, EraCurves.Charts.Select(c => new ApiEraChart(c.Title, c.Unit, c.MinY, c.MaxY,
            [.. c.Milestones], c.Series.Select(s => new ApiEraSeries(s.Name, s.HexColor, s.ValueFormat,
                s.UnlockYear, years.Select(y => Sample(s.Value(y))).ToArray())).ToArray())).ToArray());
    }

    private static void Validate(int targetZones, CityPolicy? policy)
    {
        // OD matrices are quadratic. Bound memory per local request.
        if (targetZones is < 1 or > 1600) throw new ArgumentException("targetZones must be 1..1600.");
        if (policy != null && !Enum.IsDefined(policy.DefaultResidentialTier))
            throw new ArgumentException("Invalid residential tier.");
    }

    public ApiSolveResponse Solve(ApiSolveRequest req, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Validate(req.TargetZones, req.Policy);
        var catalog = Catalog();
        var slot = req.UseLiveCityJson || req.MapId == null ? null : Find(catalog, req.MapId);
        var city = Read(slot);
        if (req.YearOverride is < EraCurves.MinYear or > EraCurves.MaxYear)
            throw new ArgumentException("yearOverride must be 1860..2060.");
        city.Year = req.YearOverride ?? city.Year;
        city.Policy = req.Policy ?? city.Policy;
        var sim = CitySimulation.Solve(city, new(req.TargetZones), ct);
        var source = slot ?? catalog.Maps.FirstOrDefault(m => m.Id == catalog.CurrentId);
        return Payload(city, sim, source, city.Year == 2019 && source?.Name == "Los Angeles 2019");
    }

    private sealed class GrowthSession(CityDocument city, MapSlot? slot, string preset, GrowthOptions options,
        HistoricalLosAngeles? history)
    {
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly MapSlot? Slot = slot;
        public readonly string Preset = preset;
        public readonly GrowthOptions Options = options;
        public readonly HistoricalLosAngeles? History = history;
        public CityDocument City = city;
        public GrowthWarmState? Warm;
        public long Access;
        public readonly List<ApiGrowthTurn> Timeline = [];
        public readonly Dictionary<int, ApiSolveResponse> Snapshots = [];
        public ApiGrowthResponse Response() => new(Id, Preset, [.. Timeline], Snapshots[City.Year]);
    }

    private GrowthSession Session(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("sessionId is required.");
        lock (_sessions)
        {
            if (!_sessions.TryGetValue(id, out var session)) throw new KeyNotFoundException("Unknown or expired session.");
            session.Access = ++_access;
            return session;
        }
    }

    public ApiGrowthResponse StartGrowth(ApiGrowthStartRequest req, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Validate(req.TargetZones, req.Policy);
        if (req.Preset is not ("sandbox" or "historical_la" or "historical_control" or "transit_first"))
            throw new ArgumentException("Unknown growth preset.");
        var catalog = Catalog();
        var slot = req.MapId != null ? Find(catalog, req.MapId) :
            catalog.Maps.FirstOrDefault(m => m.Name == "Los Angeles 1860") ??
            catalog.Maps.FirstOrDefault(m => m.Id == catalog.CurrentId);
        var city = Read(slot);
        HistoricalLosAngeles? history = null;
        if (req.Preset != "sandbox")
        {
            var native = catalog.Maps.FirstOrDefault(m => m.Name == "Los Angeles 2019")
                ?? throw new KeyNotFoundException("Historical presets require Los Angeles 2019.");
            history = new(Read(native));
        }
        if (req.Preset == "transit_first") city.Policy = city.Policy with { TransitStationUpzoning = true };
        city.Policy = req.Policy ?? city.Policy;
        var session = new GrowthSession(city, slot, req.Preset, new(req.TargetZones), history);
        var sim = CitySimulation.Solve(city, new(req.TargetZones), ct);
        session.Snapshots.Add(city.Year, Payload(city, sim, slot));
        session.Timeline.Add(Turn(city, sim, sim.Housing.MeanWelfare, sim.SolveMs));
        ct.ThrowIfCancellationRequested();
        var response = session.Response();
        lock (_sessions)
        {
            if (_sessions.Count >= 8) _sessions.TryRemove(_sessions.Values.MinBy(s => s.Access)!.Id, out _);
            session.Access = ++_access;
            _sessions[session.Id] = session;
        }
        return response;
    }

    public ApiGrowthResponse StepGrowth(ApiGrowthStepRequest req, CancellationToken ct = default)
    {
        if (req.Turns is < 1 or > 100) throw new ArgumentException("turns must be 1..100.");
        var session = Session(req.SessionId);
        lock (session)
        {
            ct.ThrowIfCancellationRequested();
            Validate(session.Options.TargetZones, req.Policy);
            if (session.City.Year + (req.Turns - 1) * 2 >= EraCurves.MaxYear)
                throw new ArgumentException("Requested turns exceed 2060.");

            // Stage the batch so cancellation never leaves a half-opened milestone or partial history.
            var city = session.City.Snapshot();
            city.Policy = req.Policy ?? city.Policy;
            var warm = session.Warm;
            var timeline = new List<ApiGrowthTurn>();
            var snapshots = new Dictionary<int, ApiSolveResponse>();
            for (int i = 1; i <= req.Turns; i++)
            {
                var timer = Stopwatch.StartNew();
                session.History?.Open(city, session.Preset != "historical_control",
                    transitFirst: session.Preset == "transit_first");
                var step = CityGrowthEngine.Step(city, session.Options, warm, rivers: _rivers, ct: ct);
                city = step.City;
                warm = step.Warm;
                timeline.Add(Turn(city, step.Simulation, step.Summary.Welfare, timer.Elapsed.TotalMilliseconds));
                if (city.Year % 10 == 0 || i == req.Turns)
                    snapshots.Add(city.Year, Payload(city, step.Simulation, session.Slot));
            }
            ct.ThrowIfCancellationRequested();
            if (session.Timeline.Count > 1 && session.City.Year % 10 != 0) session.Snapshots.Remove(session.City.Year);
            session.City = city;
            session.Warm = warm;
            session.Timeline.AddRange(timeline);
            foreach (var (year, snapshot) in snapshots) session.Snapshots.Add(year, snapshot);
            return session.Response();
        }
    }

    public ApiSolveResponse GetGrowthSnapshot(string sessionId, int year)
    {
        var session = Session(sessionId);
        lock (session)
            return session.Snapshots.TryGetValue(year, out var result) ? result :
                throw new KeyNotFoundException("No snapshot for that year.");
    }

    internal static ApiGrowthTurn Turn(CityDocument city, CitySimulationResult sim, double welfare, double ms)
    {
        double oh = 0, oj = 0, ph = 0, pj = 0;
        int built = 0;
        foreach (var p in city.Placements)
        {
            if (p.Source is not { } s) continue;
            if (s.Homes > 0 || s.Jobs > 0) built++;
            double x = (double)p.X / EditorConstants.BlockCells + 0.5, y = (double)p.Y / EditorConstants.BlockCells + 0.5;
            if (HistoricalLosAngeles.Distance(x, y, 44, 29) <= 10) { oh += s.Homes; oj += s.Jobs; }
            if (HistoricalLosAngeles.Distance(x, y, 169, 88) <= 20) { ph += s.Homes; pj += s.Jobs; }
        }
        var totals = city.SourceTotals();
        return new(city.Year, totals.Residents, totals.Homes, totals.Jobs, built, sim.MeanRent, welfare,
            sim.MetroCarOwnership, sim.MeanCommuteMin, sim.ModeShares, oh, oj, ph, pj, ms);
    }
}
