using System.Text.Json.Serialization;

namespace Megablock;

public readonly record struct QualificationMix(double QualifiedShare, double RequiredShare)
{
    public bool Valid() => QualifiedShare is >= 0 and <= 1 && RequiredShare is >= 0 and <= 1;
}

public readonly record struct JobSites(double Office, double Commercial, double Industrial, double Services, double Other)
{
    [JsonIgnore] public double Total => Office + Commercial + Industrial + Services + Other;

    public static JobSites From(TemplateStats stats) => new(stats.OfficeJobs, stats.CommercialJobs,
        stats.IndustrialJobs, stats.ServicesJobs, Math.Max(0, stats.Jobs -
            (stats.OfficeJobs + stats.CommercialJobs + stats.IndustrialJobs + stats.ServicesJobs)));

    public JobSites Scale(double share) => new(Office * share, Commercial * share, Industrial * share,
        Services * share, Other * share);

    public JobSites Within(JobSites cap) => new(Math.Clamp(Office,0,cap.Office),
        Math.Clamp(Commercial,0,cap.Commercial), Math.Clamp(Industrial,0,cap.Industrial),
        Math.Clamp(Services,0,cap.Services), Math.Clamp(Other,0,cap.Other));
}

public sealed record BlockEmployment(int Year, double Workers, double Employed, double Unmatched,
    double Unresolved, double Positions, double Filled, double? MeanSeconds,
    double QualifiedEmployed = 0, double RequiredFilled = 0, WorkerDeparture Departures = default,
    BlockEconomy? Economy = null);

/// <summary>One statistical resident group. Fractions of the design share its
/// household mix. A missing household size leaves dwelling counts unknown.</summary>
public sealed record BlockStock(Guid Id, int SeedYear, double ZonedResidents, double? ZonedHomes, JobSites ZonedJobs,
    double BuiltResidents, double Residents, JobSites BuiltJobs, JobSites ActiveJobs, BlockEmployment? Last = null,
    QualificationMix Skills = default, LocalLabour? Labour = null)
{
    [JsonIgnore] public double? BuiltHomes => ZonedResidents > 0 ? ZonedHomes * (BuiltResidents / ZonedResidents) : 0;
    [JsonIgnore] public double? OccupiedHomes => ZonedResidents > 0 ? ZonedHomes * (Residents / ZonedResidents) : 0;

    public bool TryCohorts(out AgeCohort[] cohorts) =>
        PopulationStructure.TryForYear(SeedYear, (long)Math.Round(Residents, MidpointRounding.AwayFromZero), out cohorts);

    public static BlockStock Full(TemplateStats design, int year)
    {
        var jobs = JobSites.From(design);
        return new(Guid.NewGuid(), year, design.PopulationCapacity, design.Dwellings, jobs,
            design.PopulationCapacity, design.PopulationCapacity, jobs, jobs);
    }

    // Capacity increases do not construct buildings or manufacture occupants.
    public BlockStock Rezone(TemplateStats design)
    {
        var jobs = JobSites.From(design);
        var built = BuiltJobs.Within(jobs);
        var housing = Math.Clamp(BuiltResidents, 0, design.PopulationCapacity);
        return this with { ZonedResidents = design.PopulationCapacity, ZonedHomes = design.Dwellings,
            ZonedJobs = jobs, BuiltResidents = housing, Residents = Math.Clamp(Residents, 0, housing),
            BuiltJobs = built, ActiveJobs = ActiveJobs.Within(built) };
    }

    public BlockStock SetShares(double housing, double occupied, double workplaces, double active)
    {
        foreach (var value in new[] { housing, occupied, workplaces, active })
            if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
        return this with { BuiltResidents = ZonedResidents * housing, Residents = ZonedResidents * housing * occupied,
            BuiltJobs = ZonedJobs.Scale(workplaces), ActiveJobs = ZonedJobs.Scale(workplaces).Scale(active) };
    }
}

public readonly record struct Displacement(double People, double Positions)
{
    public Displacement Removed(BlockStock before, BlockStock? after = null) =>
        new(People + Math.Max(0, before.Residents - (after?.Residents ?? 0)),
            Positions + Math.Max(0, before.ActiveJobs.Total - (after?.ActiveJobs.Total ?? 0)));
}

public sealed record TurnSummary(int Year, bool Settled, bool Warm, FeedbackRound[] Rounds,
    double Pending, double MeterResidual, double Deferred, double UnmetShopping, int SpillbackRisks,
    WorkerDeparture Departures = default, CommuteReview? Review = null, bool Fractional = false,
    bool ShadowPricing = false);

/// <summary>Capture mutable editor state on the main thread. The worker only
/// reads these values. Validate before publishing any employment or advancing time.</summary>
public sealed class TurnSnapshot
{
    private readonly CityDocument _owner;
    private readonly int _year;
    private readonly Placement[] _placements;
    private readonly TrafficParcel[] _parcels;
    private readonly TrafficSettings _settings;
    private readonly TravelExpectations? _previous;
    private readonly TrafficStamp _stamp;

    public TurnSnapshot(CityDocument city, TemplateLibrary library)
    {
        city.Reconcile(library);
        _owner = city;
        _year = city.Year;
        _placements = city.Placements.ToArray();
        _parcels = TrafficDemand.CaptureParcels(city, library);
        if (_parcels.Length != _placements.Length) throw new InvalidOperationException("Missing block design.");
        _settings = city.Traffic.Snapshot();
        _previous = city.Expectations;
        _stamp = TrafficStamp.Capture(city, library, _settings);
    }

    public bool Current(CityDocument city, TemplateLibrary library) =>
        city == _owner && _year == city.Year && _placements.SequenceEqual(city.Placements) &&
        _stamp == TrafficStamp.Capture(city, library, city.Traffic);

    public EmploymentFeedback Calculate(EmploymentFeedback? cache = null, CancellationToken token = default,
        bool fractional = false, bool shadowPricing = false) =>
        EmploymentFeedback.Run(_parcels, _settings, _previous, cache, token, cityTurn:true,
            stocks:_placements.Select(p => p.Stock!).ToArray(),fractional:fractional,shadowPricing:shadowPricing);

    // GP-039 supplies shopping floor without a retail labour market.
    internal EmploymentFeedback FixedShoppingControl(EmploymentFeedback? cache) =>
        EmploymentFeedback.Run(_parcels, _settings, _previous, cache, cityTurn:true);

    public EmploymentFeedback TestAveraging(EmploymentFeedback? cache = null, CancellationToken token = default) =>
        EmploymentFeedback.Run(_parcels, _settings, null, cache, token, cityTurn:true, adaptive:true);

    public bool Commit(EditorSession session, EmploymentFeedback result)
    {
        var city = session.City;
        if (result.Experimental || !Current(city, session.Library) || result.OriginalSites != _parcels) return false;
        int year = checked(_year + 2);
        var a = result.Plan;
        var m = a.Limited;
        var next = new Placement[_placements.Length];
        for (int i = 0; i < next.Length; i++)
        {
            var exit = result.Departures[i];
            var site = a.Parcels[i];
            var p = _placements[i];
            var stock = p.Stock!;
            if (Math.Abs(site.Population+exit.Total-stock.Residents)>1e-7)
                throw new InvalidOperationException("Population does not balance.");
            double startingWorkers = _parcels[i].Workers(Math.Clamp(_settings.EmployedResidentPercent,0,100)/100);
            if (Math.Abs(a.Workforce[i]+exit.Total-startingWorkers) > Math.Max(1e-7,1e-10*startingWorkers))
                throw new InvalidOperationException("Departures do not balance the workforce.");
            if (exit.Total > 0)
                stock = stock with { Residents = site.Population, Skills = site.Skills,
                    Labour = new LocalLabour(site.ResidentWorkerShare!.Value,_settings.EmployedResidentPercent) };
            var last = new BlockEmployment(year, a.Workforce[i], m.Assigned[i], m.Unmatched[i], m.Residual[i],
                a.Jobs[i], Math.Clamp(a.Jobs[i] - m.Vacant[i], 0, a.Jobs[i]),
                m.Assigned[i] > 0 ? m.MeanSeconds(i) : null,
                m.Bands?.QualifiedEmployed[i] ?? 0, m.Bands?.RequiredFilled[i] ?? 0, exit, a.Economy?[i]);
            next[i] = p with { Stock = stock with { Last = last } };
        }
        var c = a.Congestion!;
        city.LastTurn = new(year, result.Settled, result.Warm, result.Rounds, c.Outstanding,
            c.ResidualOffers, c.Deferred, result.Review?.UnmetShopping ?? c.UnmetShopping, c.SpillbackRisks,
            new(result.Departures.Sum(d => d.TooFar),result.Departures.Sum(d => d.NoReturnPath)),result.Review,
            result.Fractional,result.ShadowPricing);
        city.Expectations = result.Expectations;
        city.Placements.Clear();
        city.Placements.AddRange(next);
        city.Year = year;
        session.FinishTurn();
        return true;
    }
}
