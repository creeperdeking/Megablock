using P = Megablock.EditorDefaults;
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
