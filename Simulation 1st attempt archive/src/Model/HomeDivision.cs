using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Counts original family dwellings, not the two rentals each
/// produces. Physical construction and parking keep the template scale.</summary>
public readonly record struct HomeDivision(double Count,double Pending,double FamilyM2)
{
    internal static bool Eligible(double m2) => double.IsFinite(m2) && HomeMix.Size(m2)==HomeSize.Family &&
        m2/2>=P.Housing.SplitMinimum && HomeMix.Size(m2/2)!=HomeSize.Family;

    internal static double InitialRent(double m2,double familyAsk) =>
        Math.Max(RentMarket.Reserve[(int)HomeMix.Size(m2/2)],familyAsk/Math.Sqrt(2));

    [JsonIgnore] internal HomeSize Size => HomeMix.Size(FamilyM2/2);
    [JsonIgnore] internal HomeMix Change => HomeMix.Units(Size,2*Count)+new HomeMix(0,0,-Count);

    internal HomeMix Floor(HomeMix floor)
    {
        double area=FamilyM2*Count;
        return floor+HomeMix.Units(Size,area)+new HomeMix(0,0,-area);
    }

    internal HomeDivision AtShare(double share) => share<=0 || Count<=0 ? default : new(Count*share,0,FamilyM2);

    internal HomeDivision Reconcile(TemplateStats design,bool same)
    {
        if (!same || design.DwellingsBySize is not { Family: >0 } mix ||
            design.UsableFloorBySize is not { } floor || !Eligible(FamilyM2) ||
            Math.Abs(FamilyM2-floor.Family/mix.Family)>1e-6) return default;
        return this;
    }
}
