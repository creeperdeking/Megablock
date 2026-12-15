using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

public enum HomeSize { Compact, Standard, Family }

/// <summary>Fractional dwelling counts, classified by usable floor per dwelling.</summary>
public readonly record struct HomeMix(double Compact, double Standard, double Family)
{
    [JsonIgnore] public double Total => Compact + Standard + Family;

    public static HomeSize Size(double areaM2) => areaM2 switch
    {
        < P.Housing.CompactBelow => HomeSize.Compact,
        < P.Housing.FamilyFrom => HomeSize.Standard,
        _ => HomeSize.Family
    };

    public static HomeMix Units(HomeSize size, double count) => size switch
    {
        HomeSize.Compact => new(count,0,0),
        HomeSize.Standard => new(0,count,0),
        HomeSize.Family => new(0,0,count),
        _ => throw new ArgumentOutOfRangeException(nameof(size))
    };

    public static HomeMix operator +(HomeMix a, HomeMix b) =>
        new(a.Compact+b.Compact,a.Standard+b.Standard,a.Family+b.Family);

    public HomeMix Scale(double fraction) => new(Compact*fraction,Standard*fraction,Family*fraction);

    // One resident child group, one family dwelling. A co-parent living
    // elsewhere also needs space for visits, without a second child count.
    internal static HomeMix Demand(HouseholdMix h) => new(h.Solo+h.SoloRetirees,
        h.Couples*(1-h.ExtendedShare)+h.RetiredCouples+h.Apart+h.Shared.RoommatePairs,
        h.Together+h.Apart+h.Couples*h.ExtendedShare+h.Shared.RoommateTrios);
}

/// <summary>Best local size fit, independent of price or tenure. Only built
/// units participate. A larger home can substitute for a smaller one.</summary>
public sealed record LocalFit(HomeMix Unmet, HomeMix Spare)
{
    internal static LocalFit Match(HomeMix demand, HomeMix built)
    {
        double compact = built.Compact, standard = built.Standard, family = built.Family;
        static double Take(double wanted, ref double available)
        {
            double take = Math.Min(available,wanted);
            available -= take;
            return wanted-take;
        }
        double largeNeed = Take(demand.Family,ref family);
        double mediumNeed = Take(Take(demand.Standard,ref standard),ref family);
        double smallNeed = Take(Take(Take(demand.Compact,ref compact),ref standard),ref family);
        var fit = new LocalFit(new(smallNeed,mediumNeed,largeNeed),new(compact,standard,family));
        if (Math.Abs(demand.Total-fit.Unmet.Total-built.Total+fit.Spare.Total)>1e-7)
            throw new InvalidOperationException("Housing allocation does not balance.");
        return fit;
    }
}

/// <summary>Additional dwellings relative to occupied stock. Affordable is
/// the measured subset. Never extrapolate it to unquoted households.</summary>
public readonly record struct IndependentDemand(double Latent,double Affordable,double Unpriced)
{
    [JsonIgnore] public double? Effective => Unpriced>1e-7 ? null : Affordable;
    public static IndependentDemand operator +(IndependentDemand a,IndependentDemand b) =>
        new(a.Latent+b.Latent,a.Affordable+b.Affordable,a.Unpriced+b.Unpriced);

    internal static IndependentDemand Estimate(HouseholdMix homes,PopulationProfile profile,double gap,RentReport? rents)
    {
        // Use the existing long-run low-rent limit at fixed population.
        // Count net additional homes, allowing people to regroup.
        const double low=-SharingResponse.MaxChange;
        var favourable=SharedLiving.Estimate(profile,homes,new SharingResponse(low,low,low) { Trios=low });
        double splits=Math.Max(0,homes.Shared.Combined-favourable.Combined);
        double seniors=Math.Clamp(homes.Shared.OlderRelatives-favourable.OlderRelatives,0,splits);
        double affordable=0,unknown=0;
        // We cannot identify which groups occupy the stock. Apply the local
        // bid distribution proportionally to groups lacking a separate unit.
        if (rents is { Demand: >0 } r)
        {
            unknown=gap*Math.Clamp(r.NoType/r.Demand,0,1);
            affordable=gap*Math.Clamp((r.Comparable-r.PricedOut.Total)/r.Demand,0,1);
        }
        else unknown=gap;

        void Screen(double candidates,double? rate)
        {
            if (rate is double share) affordable+=candidates*share;
            else unknown+=candidates;
        }
        Screen(splits-seniors,rents?.SoloRates?.WorkingAge);
        Screen(seniors,rents?.SoloRates?.Retired);
        return new(gap+splits,affordable,unknown);
    }
}

/// <summary>Format 2 stores current requests as Households and additional
/// unmet units as Sharing. One occupied dwelling is one census household.</summary>
public readonly record struct HouseholdCounts(double Residents, [property:JsonPropertyName("households")] double Demand, double Occupied,
    double Sharing, double UnknownInventory, double Unassessed)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public SharedLiving Shared { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double AdditionalSharing { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public IndependentDemand? Independence { get; init; }
    [JsonIgnore] public double? OccupiedHouseholds => UnknownInventory>0 || Unassessed>0 ? null : Occupied;
    [JsonIgnore] public double Households => Occupied;
    [JsonIgnore] public double Potential => Demand+Shared.Combined;
    [JsonIgnore] public double? PeoplePerHousehold => OccupiedHouseholds is >0 ? Residents/Occupied : null;
    [JsonIgnore] public bool Review => PeoplePerHousehold is <P.Review.MinimumHousehold or >P.Review.MaximumHousehold;

    internal static HouseholdCounts Count(double residents,HouseholdMix? mix,double? built,
        PopulationProfile? profile=null,RentReport? rents=null)
    {
        if (residents<=0) return default;
        if (mix==null || mix.UnsupportedYouth>0) return new(residents,0,0,0,residents,residents);
        double used=Math.Min(mix.Homes,built ?? 0);
        return new(residents,mix.Homes,used,built.HasValue ? mix.Homes-used : 0,built.HasValue ? 0 : residents,0)
        {
            Shared=mix.Shared, AdditionalSharing=mix.AdditionalSharing,
            Independence=built.HasValue && profile!=null ? IndependentDemand.Estimate(mix,profile,Math.Max(0,mix.Homes-used),rents) : null
        };
    }

    public static HouseholdCounts operator +(HouseholdCounts a,HouseholdCounts b) =>
        new(a.Residents+b.Residents,a.Demand+b.Demand,a.Occupied+b.Occupied,
            a.Sharing+b.Sharing,a.UnknownInventory+b.UnknownInventory,a.Unassessed+b.Unassessed)
        {
            Shared=a.Shared+b.Shared, AdditionalSharing=a.AdditionalSharing+b.AdditionalSharing,
            Independence=a.Residents==0 ? b.Independence : b.Residents==0 ? a.Independence : a.Independence+b.Independence
        };
}

/// <summary>Each household takes one dwelling if possible. Unsuitable homes
/// can still be occupied by incumbents. Keep their size deficit visible.</summary>
public sealed record HousingReport(HomeMix Demand, double? Zoned, double? Built, double? Occupied,
    HomeMix? BuiltBySize, LocalFit? Fit)
{
    [JsonIgnore] public double? Vacant => Built is double built && Occupied is double used
        ? Math.Max(0,built-used) : null;
    [JsonIgnore] public double? UnitShortage => Built is double units ? Math.Max(0,Demand.Total-units) : null;
    [JsonIgnore] public double? SizeShortage => Fit!=null && UnitShortage is double shortfall
        ? Math.Max(0,Fit.Unmet.Total-shortfall) : null;
    [JsonIgnore] public HomeMix? OccupiedBySize => BuiltBySize is { } units && Occupied is double count
        ? Allocate(units,Fit,count) : null;
    [JsonIgnore] public HomeMix? VacantBySize => BuiltBySize + OccupiedBySize?.Scale(-1);

    internal static HomeMix Allocate(HomeMix built,LocalFit? fit,double count)
    {
        // Keep the historical proportional estimate for archived reports
        // whose legacy occupied count differs from the household balance.
        if (fit==null || count+1e-7<built.Total-fit.Spare.Total)
            return built.Scale(built.Total>0 ? count/built.Total : 0);
        var spare=fit.Spare;
        double left=Math.Max(0,count-(built.Total-spare.Total));
        double family=Math.Min(left,spare.Family);
        double standard=Math.Min(left-family,spare.Standard);
        double compact=Math.Min(Math.Max(0,left-family-standard),spare.Compact);
        return new(built.Compact-spare.Compact+compact,built.Standard-spare.Standard+standard,
            built.Family-spare.Family+family);
    }

    internal static HousingReport Estimate(BlockStock stock,double remaining,HouseholdMix households,double natural=0)
    {
        var demand = HomeMix.Demand(households);
        var built = stock.BuiltHomes;
        var mix = stock.BuiltBySize;
        if (Math.Abs(demand.Total-households.Homes)>1e-7 ||
            (stock.ZonedHomes==null && remaining>stock.BuiltResidents+stock.Crowding+Math.Max(0,natural)+1e-7) ||
            remaining<0 || (mix is { } known && (built==null || Math.Abs(known.Total-built.Value)>1e-7)))
            throw new InvalidOperationException("Invalid housing inventory.");
        double? occupied=built is double n ? Math.Min(n,households.Homes) : null;
        return new(demand,stock.PotentialHomes,built,occupied,mix,
            mix is { } units ? LocalFit.Match(demand,units) : null);
    }
}

/// <summary>Sum local outcomes. An unused home in one block cannot cover
/// another block's shortage until a household relocation model exists.</summary>
public sealed class LivingSummary
{
    public IndependentDemand? Independence { get; private set; } = new IndependentDemand();
    public double? OccupiedHouseholds => Missing+UnknownInventory==0 && UnsupportedYouth==0 ? Built-Vacant : null;
    public Spending Budget { get; private set; }
    public HomeMix Demand { get; private set; }
    public HomeMix Unmet { get; private set; }
    public double Built { get; private set; }
    public double Vacant { get; private set; }
    public double UnitShortage { get; private set; }
    public double SizeShortage { get; private set; }
    public double Assessed { get; private set; }
    public double UnpricedGoods { get; private set; }
    public double UnsupportedYouth { get; private set; }
    public int UnknownInventory { get; private set; }
    public int UnknownSize { get; private set; }
    public int Missing { get; private set; }

    public static LivingSummary Sum(IEnumerable<CensusReport?> reports)
    {
        var summary = new LivingSummary();
        foreach (var report in reports)
        {
            if (report==null) { summary.Missing++; continue; }
            summary.UnsupportedYouth += report.Homes.UnsupportedYouth;
            if (report.Income.Budget is { } budget)
            {
                var totals = budget.Total;
                summary.Budget += totals;
                summary.UnpricedGoods += report.Homes.Residents*BudgetTerms.BasicGoods*
                    (1-budget.PricedShare)*Market.MaximumBasketPrice;
            }
            if (report.Housing is not { } h) { summary.Missing++; continue; }
            if (report.Homes.Residents>0) summary.Independence+=report.Independence;
            summary.Demand += h.Demand;
            if (h.Built==null) { summary.UnknownInventory++; continue; }
            summary.Built += h.Built.Value;
            summary.Vacant += h.Vacant!.Value;
            summary.UnitShortage += h.UnitShortage!.Value;
            if (h.Fit==null) { summary.UnknownSize++; continue; }
            summary.Assessed += h.Demand.Total;
            summary.Unmet += h.Fit.Unmet;
            summary.SizeShortage += h.SizeShortage!.Value;
        }
        if (!summary.OccupiedHouseholds.HasValue) summary.Independence=null;
        return summary;
    }
}
