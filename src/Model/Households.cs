using P = Megablock.EditorDefaults;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Guest counts are people. Roommate and two-guest counts are households.</summary>
public readonly record struct SharedLiving(double AdultChildren,double RoommatePairs,double OlderRelatives)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double OtherRelatives { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double TwoGuestHomes { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double RoommateTrios { get; init; }
    [JsonIgnore] internal double WorkingGuests => AdultChildren+OtherRelatives;
    [JsonIgnore] internal double HostHomes => WorkingGuests-TwoGuestHomes+OlderRelatives;
    [JsonIgnore] public double Combined => WorkingGuests+OlderRelatives+RoommatePairs+2*RoommateTrios;
    public static SharedLiving operator +(SharedLiving a,SharedLiving b) =>
        new(a.AdultChildren+b.AdultChildren,a.RoommatePairs+b.RoommatePairs,a.OlderRelatives+b.OlderRelatives)
        {
            OtherRelatives=a.OtherRelatives+b.OtherRelatives, TwoGuestHomes=a.TwoGuestHomes+b.TwoGuestHomes,
            RoommateTrios=a.RoommateTrios+b.RoommateTrios
        };

    internal static SharedLiving Estimate(PopulationProfile p,HouseholdMix potential,SharingResponse response=default)
    {
        double n=potential.Residents;
        double youngest=n*p.Share(18,25), young=n*p.Share(25,30), early=n*p.Share(30,35);
        double mature=n*p.Share(35,65);
        double seniors=Math.Min(Math.Min(P.Population.OlderRelativeShare*(1+response.Relatives)*potential.Retirees,potential.RetiredSingles),
            Math.Min(potential.Hosts,n*p.Share(25,55)));
        double hosts=potential.Hosts-seniors;
        // Reserve older hosts for older children. These are aggregate age
        // proxies, since we have no parent-child links within a placement.
        double Rate(double rate) => Math.Clamp(rate*(1+response.Children),0,1);
        double late=Math.Min(mature*Rate(P.Population.Family35),Math.Min(n*p.Share(35,47),n*p.Share(53,65)));
        double w18=youngest*Rate(P.Population.Family18), w25=young*Rate(P.Population.Family25);
        double w30=early*Rate(P.Population.Family30);
        double wanted=w18+w25+w30+late;
        double home=Math.Min(Math.Min(wanted,potential.Singles),Math.Min(mature,2*hosts));
        double left=potential.Singles-home;
        double kin=Math.Min(2*hosts-home,left*Rate(P.Population.OtherKin));
        double guests=home+kin;
        // Pack extra guests together if distinct host couples run out.
        double doubles=Math.Max(guests-hosts,guests*P.Population.PairedGuests/2);

        double fraction=wanted>0 ? home/wanted : 0;
        // Young adults are overrepresented among remaining singles. Weight
        // their age mix only after removing those already at home.
        double a=youngest-w18*fraction, b=(young-w25*fraction)*P.Population.SingleWeight25;
        double c=(early-w30*fraction)*P.Population.SingleWeight30, d=(mature-late*fraction)*P.Population.SingleWeight35;
        double candidates=P.Population.Roommates18*a+P.Population.Roommates25*b
            +P.Population.Roommates30*c+P.Population.Roommates35*d;
        double rate=a+b+c+d>0 ? candidates/(a+b+c+d) : 0;
        double pool=left-kin;
        double pairs=pool*(1-P.Population.TripleShare)*Math.Clamp(rate*(1+response.Roommates),0,1)/2;
        double triples=pool*P.Population.TripleShare*Math.Clamp(rate*(1+response.Trios),0,1)/3;
        return new(home,pairs,seniors)
            { OtherRelatives=kin,TwoGuestHomes=doubles,RoommateTrios=triples };
    }
}

/// <summary>Potential separate households. Youth are people within families,
/// separated parents generate two households but only one set of children.</summary>
public sealed record HouseholdMix(double Youth, double Together, double Apart, double Couples,
    double Singles, double RetiredSingles, double RetiredCouples, double UnsupportedYouth)
{
    [JsonIgnore] public double Retirees => RetiredSingles + 2*RetiredCouples;
    [JsonIgnore] public double Adults => 2*(Together+Apart+Couples) + Singles;
    [JsonIgnore] public double Residents => Youth + Adults + Retirees;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public SharedLiving Shared { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public SharingResponse Response { get; init; }
    // Positive when prices combine more groups than the age-only schedule.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double AdditionalSharing { get; init; }
    [JsonIgnore] public double Potential => Together + 2*Apart + Couples + Singles + RetiredSingles + RetiredCouples;
    [JsonIgnore] public double Homes => Potential-Shared.Combined;
    [JsonIgnore] internal double Solo => Math.Max(0,Singles-Shared.WorkingGuests-2*Shared.RoommatePairs-3*Shared.RoommateTrios);
    [JsonIgnore] internal double SoloRetirees => Math.Max(0,RetiredSingles-Shared.OlderRelatives);
    [JsonIgnore] internal double Hosts => Couples+Together;
    [JsonIgnore] internal double ExtendedShare => Hosts>0 ? Math.Min(1,Shared.HostHomes/Hosts) : 0;

    internal HouseholdMix WithResponse(PopulationProfile p,SharingResponse response)
    {
        if (response==Response) return this;
        var adjusted=SharedLiving.Estimate(p,this,response);
        return this with { Response=response, Shared=adjusted,
            AdditionalSharing=adjusted.Combined-(Shared.Combined-AdditionalSharing) };
    }

    // The same age and household schedules seed fully occupied placements
    // and convert incoming workers into reference-year household demand.
    internal static double PeoplePerHome(PopulationProfile p) => 1 / Estimate(p,1).Homes;

    internal static HouseholdMix Estimate(PopulationProfile p,double residents,double? separatedShare=null,bool sharedLiving=true)
    {
        double youth = residents*p.Share(0,18);
        double retired = residents*p.Share(65,PopulationProfile.Ages);
        double adults = Math.Max(0,residents-youth-retired);
        // Initial scenario assumptions. A younger birth cohort can have a
        // different family pattern in the same year as an older cohort.
        double period = QualificationPlan.Era(p.Year);
        double cohort = QualificationPlan.Era(p.MeanWorkingBirthYear()+28);
        double separated = separatedShare ?? (P.Population.SeparationBase+P.Population.SeparationIncrease*period);
        double families = Math.Min(adults/2,youth/(P.Population.ChildrenBase-P.Population.ChildrenDecrease*cohort));
        double others = Math.Max(0,adults-2*families);
        double couples = others*(P.Population.CoupleBase-P.Population.CoupleDecrease*cohort)/2;
        double olderCouples = retired*P.Population.RetiredPartnerShare/2;
        var potential=new HouseholdMix(youth,families*(1-separated),families*separated,couples,others-2*couples,
            retired-2*olderCouples,olderCouples,families>0 ? 0 : youth);
        return sharedLiving ? potential with { Shared=SharedLiving.Estimate(p,potential) } : potential;
    }
}
