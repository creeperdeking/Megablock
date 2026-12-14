using P = Megablock.SimulationParameters;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Expected people over the turn, before migration. Includes newborn deaths.</summary>
public readonly record struct VitalChange(double Births, double Deaths)
{
    [JsonIgnore] public double Net => Births-Deaths;
    public static VitalChange operator +(VitalChange a,VitalChange b) =>
        new(a.Births+b.Births,a.Deaths+b.Deaths);
}

/// <summary>
/// One age band of the city, split by sex. Band height in the pyramid is <see cref="Years"/>.
/// </summary>
public readonly record struct AgeCohort(string Range, int Years, long Male, long Female)
{
    public long Total => Male + Female;
}

/// <summary>
/// US age structure for a calendar year, from the same schedules as the age-pyramid web app.
/// Counts are the city's inhabitants spread across that year's structure.
/// </summary>
public static class PopulationStructure
{
    public const int FirstYear = 1860;
    public const int LastYear = 2060;

    private const int MaxAge = 100;
    private const double MaleBirthShare = P.Population.MaleBirthShare;

    private static readonly Band[] Bands =
    [
        new(0, 8, "0–7"),
        new(8, 5, "8–12"),
        new(13, 10, "13–22"),
        new(23, 23, "23–45"),
        new(46, 20, "46–65"),
        new(66, 20, "66–85"),
        new(86, 15, "86+"),
    ];

    private static readonly (int From, int To, double Share, double MaleShare)[] Census1860 =
    [
        (0, 4, 0.154, 0.512),
        (5, 19, 0.358, 0.511),
        (20, 44, 0.357, 0.518),
        (45, 64, 0.104, 0.508),
        (65, 100, 0.027, 0.48),
    ];

    private static readonly object Gate = new();
    private static double[][]? _maleShares;
    private static double[][]? _femaleShares;
    private static PopulationProfile[]? _profiles;
    private static Schedules? _schedules;
    private static bool _missing;

    public static bool TryForYear(int year, long inhabitants, out AgeCohort[] cohorts)
    {
        cohorts = [];
        if (!EnsureLoaded() || _maleShares == null || _femaleShares == null)
            return false;

        var index = Math.Clamp(year, FirstYear, LastYear) - FirstYear;
        var male = _maleShares[index];
        var female = _femaleShares[index];
        cohorts = RoundBands(male,female,inhabitants);
        return true;
    }

    internal static PopulationProfile? Seed(int year) => EnsureLoaded()
        ? _profiles![Math.Clamp(year,FirstYear,LastYear)-FirstYear].AtYear(year) : null;

    internal static PopulationProfile Advance(PopulationProfile start, int year) =>
        Advance(start,year,1,out _);

    internal static PopulationProfile Advance(PopulationProfile start, int year, double residents, out VitalChange change)
    {
        if (year < start.Year) throw new ArgumentOutOfRangeException(nameof(year));
        if (!EnsureLoaded()) throw new InvalidOperationException("Age schedules unavailable.");
        var pop = new Population(start.Male.ToArray(), start.Female.ToArray());
        // Keep both annual steps on the opening scale, including surviving
        // newborns in year two. Normalize only the closing age distribution.
        VitalChange rates=default;
        for (int y=start.Year; y<year; y++)
        {
            int i = Math.Clamp(y,FirstYear,LastYear)-FirstYear;
            pop = Step(pop,_schedules!.Fertility![i],_schedules.QxMale![i],_schedules.QxFemale![i],out var annual);
            rates+=annual;
        }
        change=new(residents*rates.Births,residents*rates.Deaths);
        return PopulationProfile.Normalize(year,pop.Male,pop.Female);
    }

    internal static AgeCohort[] Summarize(PopulationProfile profile,long inhabitants)
    {
        var m = new double[1][];
        var f = new double[1][];
        StoreShares(new(profile.Male.ToArray(),profile.Female.ToArray()),m,f,0);
        return RoundBands(m[0],f[0],inhabitants);
    }

    private static AgeCohort[] RoundBands(double[] male,double[] female,long inhabitants)
    {
        var people = Math.Max(0L, inhabitants);
        var slots = Bands.Length * 2;
        var counts = new long[slots];
        var fraction = new double[slots];
        long assigned = 0;
        for (var band = 0; band < Bands.Length; band++)
        {
            var exactMale = male[band] * people;
            var exactFemale = female[band] * people;
            counts[band * 2] = (long)Math.Floor(exactMale);
            counts[band * 2 + 1] = (long)Math.Floor(exactFemale);
            fraction[band * 2] = exactMale - counts[band * 2];
            fraction[band * 2 + 1] = exactFemale - counts[band * 2 + 1];
            assigned += counts[band * 2] + counts[band * 2 + 1];
        }

        var leftover = people - assigned;
        if (leftover > 0)
        {
            var order = new int[slots];
            for (var slot = 0; slot < slots; slot++)
                order[slot] = slot;
            Array.Sort(order, (a, b) => fraction[b].CompareTo(fraction[a]));
            for (var extra = 0; extra < leftover && extra < order.Length; extra++)
                counts[order[extra]]++;
        }

        var cohorts = new AgeCohort[Bands.Length];
        for (var band = 0; band < Bands.Length; band++)
            cohorts[band] = new AgeCohort(Bands[band].Range, Bands[band].Years, counts[band * 2], counts[band * 2 + 1]);
        return cohorts;
    }

    private static bool EnsureLoaded()
    {
        lock (Gate)
        {
            if (_maleShares != null)
                return true;
            if (_missing)
                return false;
            var path = FindSchedules();
            if (path == null)
            {
                _missing = true;
                return false;
            }

            var schedules = JsonSerializer.Deserialize<Schedules>(File.ReadAllText(path), JsonOptions);
            if (schedules?.Fertility == null || schedules.QxMale == null || schedules.QxFemale == null
                || schedules.Fertility.Length == 0)
            {
                _missing = true;
                return false;
            }

            Project(schedules);
            return _maleShares != null;
        }
    }

    private static void Project(Schedules schedules)
    {
        var fertility = schedules.Fertility ?? [];
        var qxMales = schedules.QxMale ?? [];
        var qxFemales = schedules.QxFemale ?? [];
        var years = fertility.Length;
        _profiles = new PopulationProfile[years];
        _schedules = schedules;
        var maleShares = new double[years][];
        var femaleShares = new double[years][];
        var pop = Census1860Population(qxFemales.Length > 0 ? qxFemales[0] : []);
        for (var index = 0; index < years; index++)
        {
            var rates = fertility[index] ?? [];
            var qxMale = index < qxMales.Length ? qxMales[index] : [];
            var qxFemale = index < qxFemales.Length ? qxFemales[index] : [];
            StoreShares(pop, maleShares, femaleShares, index);
            _profiles[index] = PopulationProfile.Normalize(FirstYear+index,pop.Male,pop.Female);
            if (index + 1 < years)
                pop = Step(pop, rates, qxMale, qxFemale,out _);
        }

        _maleShares = maleShares;
        _femaleShares = femaleShares;
    }

    private static void StoreShares(Population pop, double[][] maleShares, double[][] femaleShares, int index)
    {
        var male = new double[Bands.Length];
        var female = new double[Bands.Length];
        double total = 0;
        for (var band = 0; band < Bands.Length; band++)
        {
            var last = Math.Min(MaxAge, Bands[band].Start + Bands[band].Years - 1);
            for (var age = Bands[band].Start; age <= last; age++)
            {
                male[band] += pop.Male[age];
                female[band] += pop.Female[age];
            }

            total += male[band] + female[band];
        }

        if (total > 0)
        {
            for (var band = 0; band < Bands.Length; band++)
            {
                male[band] /= total;
                female[band] /= total;
            }
        }

        maleShares[index] = male;
        femaleShares[index] = female;
    }

    private static Population Census1860Population(double[] qx)
    {
        var male = new double[MaxAge + 1];
        var female = new double[MaxAge + 1];
        var pop = new Population(male, female);
        foreach (var (from, to, share, maleShare) in Census1860)
        {
            var span = to - from + 1;
            var weights = new double[span];
            double survival = 1;
            double weightSum = 0;
            for (var age = from; age <= to; age++)
            {
                weights[age - from] = survival;
                weightSum += survival;
                survival *= 1 - At(qx, age);
            }

            for (var offset = 0; offset < span; offset++)
            {
                var people = weightSum == 0 ? 0 : share * weights[offset] / weightSum;
                male[from + offset] = people * maleShare;
                female[from + offset] = people * (1 - maleShare);
            }
        }

        double total = 0;
        for (var age = 0; age <= MaxAge; age++)
            total += male[age] + female[age];
        male[0] += (1 - total) * MaleBirthShare;
        female[0] += (1 - total) * (1 - MaleBirthShare);
        return pop;
    }

    private static Population Step(Population pop, double[] rates, double[] qxMale, double[] qxFemale,
        out VitalChange change)
    {
        double births = 0;
        for (var age = 15; age <= 49; age++)
            births += pop.Female[age] * (1 - At(qxFemale, age) / 2) * At(rates, age - 10);

        // Match measure() in tools/age-pyramid/src/simulate.ts, including
        // mortality among births this year and the open-ended 100+ group.
        double deaths=births*MaleBirthShare*At(qxMale,0)+births*(1-MaleBirthShare)*At(qxFemale,0);
        for (int age=0;age<=MaxAge;age++)
            deaths+=pop.Male[age]*At(qxMale,age)+pop.Female[age]*At(qxFemale,age);
        change=new(births,deaths);

        var male = new double[MaxAge + 1];
        var female = new double[MaxAge + 1];
        male[0] = births * MaleBirthShare * (1 - At(qxMale, 0));
        female[0] = births * (1 - MaleBirthShare) * (1 - At(qxFemale, 0));
        for (var age = 0; age < MaxAge - 1; age++)
        {
            male[age + 1] = pop.Male[age] * (1 - At(qxMale, age));
            female[age + 1] = pop.Female[age] * (1 - At(qxFemale, age));
        }

        male[MaxAge] =
            pop.Male[MaxAge - 1] * (1 - At(qxMale, MaxAge - 1)) +
            pop.Male[MaxAge] * (1 - At(qxMale, MaxAge));
        female[MaxAge] =
            pop.Female[MaxAge - 1] * (1 - At(qxFemale, MaxAge - 1)) +
            pop.Female[MaxAge] * (1 - At(qxFemale, MaxAge));
        return new Population(male, female);
    }

    private static double At(double[] values, int index) =>
        (uint)index < (uint)values.Length ? values[index] : 0;

    private static string? FindSchedules()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "age-pyramid", "src", "usSchedules.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly record struct Band(int Start, int Years, string Range);

    private readonly record struct Population(double[] Male, double[] Female);

    private sealed class Schedules
    {
        public double[][]? Fertility { get; set; }
        public double[][]? QxMale { get; set; }
        public double[][]? QxFemale { get; set; }
    }
}
