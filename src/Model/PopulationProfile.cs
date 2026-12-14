using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Single-year ages 0 through 99 and 100+, by sex. Shares, never
/// independent population stocks. Turn accounting owns the number of people.</summary>
public sealed class PopulationProfile : IEquatable<PopulationProfile>
{
    public const int Ages = 101;
    public int Year { get; }
    private readonly double[] _shares;
    public ReadOnlyMemory<double> Shares => _shares;
    internal ReadOnlySpan<double> Male => _shares.AsSpan(0,Ages);
    internal ReadOnlySpan<double> Female => _shares.AsSpan(Ages,Ages);

    [JsonConstructor]
    public PopulationProfile(int year, ReadOnlyMemory<double> shares)
    {
        Year = year;
        _shares = shares.ToArray();
        if (_shares.Length != 2*Ages || _shares.Any(x => !double.IsFinite(x) || x<0) ||
            Math.Abs(_shares.Sum()-1)>1e-8) throw new JsonException("Invalid age distribution.");
    }

    public bool Equals(PopulationProfile? other) => other != null && Year == other.Year &&
        _shares.AsSpan().SequenceEqual(other._shares);
    public override bool Equals(object? obj) => obj is PopulationProfile other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Year,_shares[0],_shares[Ages]);

    internal PopulationProfile AtYear(int year) => Year == year ? this : new(year,_shares);

    internal static PopulationProfile Normalize(int year,double[] male,double[] female)
    {
        var values = new double[Ages*2];
        double sum = male.Sum()+female.Sum();
        for (int a=0; a<Ages; a++)
        {
            values[a] = male[a]/sum;
            values[a+Ages] = female[a]/sum;
        }
        return new(year,values);
    }

    public double Share(int first,int end)
    {
        double sum = 0;
        for (int i=first;i<end;i++) sum += Male[i]+Female[i];
        return sum;
    }

    internal double MeanWorkingBirthYear()
    {
        double count = 0, years = 0;
        for (int i=18;i<65;i++)
        {
            count += Male[i]+Female[i];
            years += (Male[i]+Female[i])*(Year-i);
        }
        return count>0 ? years/count : Year-40;
    }

    // Ordinary edits and rezoning remove residents proportionally. Entrants
    // have the current year's profile, preserving the incumbent distribution.
    internal PopulationProfile AddResidents(double oldCount, double newCount)
    {
        if (newCount<=oldCount) return this;
        var seed = PopulationStructure.Seed(Year);
        if (seed == null) return this;
        double retained = oldCount/newCount;
        var shares = new double[_shares.Length];
        for (int i=0; i<shares.Length; i++)
            shares[i] = retained*_shares[i] + (1-retained)*seed._shares[i];
        return new(Year,shares);
    }

    internal PopulationProfile AfterFamilyExits(double residents,WorkerDeparture exits)
    {
        if (exits.Total<=0) return this;
        double adults=residents*Share(18,65);
        double keep=Math.Max(0,adults-exits.Total)/adults;
        var counts=_shares.ToArray();
        for (int i=0;i<counts.Length;i++)
            if (i%Ages<65) counts[i]*=keep;
        double total=counts.Sum();
        if (total<=0) throw new InvalidOperationException("No remaining age groups.");
        for (int i=0;i<counts.Length;i++) counts[i]/=total;
        return new(Year,counts);
    }

    internal PopulationProfile AfterExits(double residents,double exits)
    {
        if (exits<=0 || residents<=exits || exits/residents>=1) return this;
        // Match exits to adults first. A participation override may designate
        // more workers than adults. Any excess draws proportionally from the rest.
        double adults = Share(18,65);
        if (adults<=0 || adults>=1) return this;
        double loss = exits/residents;
        double keep = Math.Max(0,adults-loss)/adults;
        double others = Math.Min(1,(1-loss)/(1-adults));
        var shares = new double[_shares.Length];
        for (int i=0; i<shares.Length; i++)
            shares[i] = _shares[i] * ((i%Ages is >=18 and <65) ? keep : others)/(1-loss);
        return new(Year,shares);
    }

    public static bool TryCity(CityDocument city,long inhabitants,out AgeCohort[] bands)
    {
        var counts = new double[Ages*2];
        double total = 0;
        foreach (var placement in city.Placements)
        {
            if (placement.Stock is not { Residents: >0 } s) continue;
            var profile = s.Population ?? PopulationStructure.Seed(city.Year);
            if (profile == null) { bands=[]; return false; }
            for (int i=0; i<counts.Length; i++) counts[i] += s.Residents*profile._shares[i];
            total += s.Residents;
        }
        if (total==0) return PopulationStructure.TryForYear(city.Year,inhabitants,out bands);
        for (int i=0; i<counts.Length; i++) counts[i] /= total;
        bands = PopulationStructure.Summarize(new(city.Year,counts),inhabitants);
        return true;
    }
}
