using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Fixed-size vector. The indices are in ascending order of qualification.</summary>
public readonly record struct Levels(double Unskilled, double Low, double Medium, double High, double VeryHigh)
{
    public const int Count = 5;
    public static string Name(int q) => q switch
    {
        0 => "Unskilled", 1 => "Low skill", 2 => "Medium", 3 => "High", 4 => "Very high",
        _ => throw new ArgumentOutOfRangeException(nameof(q))
    };
    public double this[int q] => q switch
    {
        0 => Unskilled, 1 => Low, 2 => Medium, 3 => High, 4 => VeryHigh,
        _ => throw new ArgumentOutOfRangeException(nameof(q))
    };
    [JsonIgnore] public double Total => Unskilled + Low + Medium + High + VeryHigh;
    public bool Valid() => double.IsFinite(Total) && Total > 0 &&
        Unskilled >= 0 && Low >= 0 && Medium >= 0 && High >= 0 && VeryHigh >= 0;
    public Levels Shares() => Valid() ? this * (1 / Total) : throw new ArgumentException("Invalid qualification weights.");
    public static Levels operator *(Levels a, double s) => new(a.Unskilled*s,a.Low*s,a.Medium*s,a.High*s,a.VeryHigh*s);
    public static Levels operator +(Levels a, Levels b) => new(a.Unskilled+b.Unskilled,a.Low+b.Low,
        a.Medium+b.Medium,a.High+b.High,a.VeryHigh+b.VeryHigh);
    internal static Levels From(ReadOnlySpan<double> a) => new(a[0],a[1],a[2],a[3],a[4]);
    internal int Lowest()
    {
        for (int q=0; q<Count; q++) if (this[q]>0) return q;
        return Count;
    }
}

/// <summary>Shares within each sector. Qualifications are general minimum levels,
/// independent of the sector. A future licensing model would need another test.</summary>
public sealed record QualificationPlan(Levels Workers, Levels Required, Levels Office, Levels Retail)
{
    // Provisional game inputs. The earnings index is per filled position.
    internal static readonly Levels Pay = P.Employment.Pay;
    internal static double Era(double year) => Math.Clamp((year-P.Population.EraStart)/P.Population.EraDuration,0,1);
    private static Levels Blend(Levels early, Levels late, double share) =>
        (early * (1-share) + late * share).Shares();

    internal static QualificationPlan For(BlockStock stock, int year, PopulationProfile? population, double participation)
    {
        var mix = stock.Skills;
        if (!mix.Valid()) throw new ArgumentException("Invalid qualification mix.");
        // Preserve the binary scenario editor's two endpoints exactly.
        bool binary = mix.Binary;
        Levels Binary(double fraction) => new(1-fraction,0,0,0,fraction);
        var workers = binary ? Binary(mix.QualifiedShare) : mix.WorkerWeights?.Shares() ??
            Blend(P.Employment.WorkerEarly, P.Employment.WorkerLate, Era((population?.MeanWorkingBirthYear() ?? year-40)+22));
        if (stock.Labour is { Remaining: { } kept } local && local.CityPercent == participation)
            workers = kept.Shares();
        if (binary || mix.JobWeights.HasValue)
        {
            var required = binary ? Binary(mix.RequiredShare) : mix.JobWeights!.Value.Shares();
            return new(workers,required,required,required);
        }
        double t = Era(year);
        var office = Blend(P.Employment.OfficeEarly,P.Employment.OfficeLate,t);
        var retail = Blend(P.Employment.RetailEarly,P.Employment.RetailLate,t);
        var industry = Blend(P.Employment.IndustryEarly,P.Employment.IndustryLate,t);
        var services = Blend(P.Employment.ServicesEarly,P.Employment.ServicesLate,t);
        var other = Blend(P.Employment.OtherEarly,P.Employment.OtherLate,t);
        var j = stock.ActiveJobs;
        var jobs = j.Total > 0 ? (office*j.Office + retail*j.Commercial + industry*j.Industrial +
            services*j.Services + other*j.Other).Shares() : other;
        return new(workers,jobs,office,retail);
    }

    public double Compatible(QualificationPlan job)
    {
        var w = Workers;
        var r = job.Required;
        double top = w.VeryHigh + w.High;
        return Math.Clamp(r.Unskilled + r.Low*(top+w.Medium+w.Low) + r.Medium*(top+w.Medium) +
            r.High*top + r.VeryHigh*w.VeryHigh,0,1);
    }
}

public sealed record SkillEmployment(Levels Workers, Levels Employed, Levels Jobs, Levels Filled, Levels Earnings);

/// <summary>Lower bound on unfillable jobs with these stocks even if every
/// commute were possible. The pools overlap, so use the largest deficit.</summary>
public readonly record struct QualificationGap(int Minimum,double Required,double Available)
{
    public double Vacancies => Math.Max(0,Required-Available);

    public static QualificationGap City(IEnumerable<SkillEmployment> sites)
    {
        Levels workers = default, jobs = default;
        foreach (var site in sites)
        {
            workers += site.Workers;
            jobs += site.Jobs;
        }
        var bound = new QualificationGap(0,jobs.Total,workers.Total);
        double demand = 0, supply = 0;
        for (int q=Levels.Count-1;q>0;q--)
        {
            demand += jobs[q];
            supply += workers[q];
            if (demand-supply > bound.Vacancies+1e-7) bound = new(q,demand,supply);
        }
        return bound;
    }
}
