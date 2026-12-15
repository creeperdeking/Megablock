using System.Text.Json.Serialization;
using P = Megablock.SimulationParameters;
using Member = Megablock.HouseholdAccounts.Member;

namespace Megablock;

/// <summary>Fractional changes to age-specific sharing rates. These represent
/// housing demand. Only the subsequent size and budget checks grant a fit.</summary>
public readonly record struct SharingResponse(double Children,double Roommates,double Relatives)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Trios { get; init; }
    internal const double MaxChange=P.Housing.MaxChange;
    private const double Adjustment=P.Housing.SharingAdjustment;

    internal static SharingResponse Update(BlockStock stock,HouseholdMix homes,
        ReadOnlySpan<Member> adults,Member senior,BudgetTerms terms,bool equity=false)
    {
        var prior=stock.Sharing;
        var last=stock.Last?.Census;
        if (stock.BuiltBySize is not { Total: >0 } built || last==null) return prior;

        // Only observed asks for sizes still built, including the first
        // quote for newly built homes. Never treat a missing quote as free.
        var first=last.Land?.FirstAsks;
        static double? Ask(double units,RentQuote? quote,double? initial) =>
            units>0 && (quote?.Ask ?? initial) is double value && value>0 && double.IsFinite(value) ? value : null;
        var family=Ask(built.Family,last.Rents?.Family,first?.Family);
        // First quotes for a new size can cross an older price.
        static double? Cheapest(double? a,double? b) =>
            a.HasValue && b.HasValue ? Math.Min(a.Value,b.Value) : a ?? b;
        var pair=Cheapest(Ask(built.Standard,last.Rents?.Standard,first?.Standard),family);
        var single=Cheapest(Ask(built.Compact,last.Rents?.Compact,first?.Compact),pair);
        if (single is not double rent) return prior;

        // Normalised so a price doubling and halving have opposite effects.
        // Apply the comparison before averaging to preserve low incomes.
        double Pressure(double limit)
        {
            double gap=(rent-limit)/Math.Max(rent,limit);
            // Greater sensitivity near the budget threshold, tapering to
            // the same extremes. With sensitivity 1 the slope doubles at 0.
            return gap*(1+P.Housing.SharingSensitivity*(1-Math.Abs(gap)));
        }

        // If neither arrangement is affordable, preserve existing excess
        // sharing without inventing an affordable home or a new tenancy.
        static double Hold(double before) => Math.Max(0,before)/MaxChange;
        double roommates=0,trios=0;
        foreach (var adult in adults)
        {
            double limit=HouseholdOffer.IndividualLimit(adult,terms);
            double pressure=Pressure(limit);
            // A trio needs a family unit. Actual bids recheck every member.
            roommates+=adult.Share*(pressure<=0 || (pair is double ask && ask/2<=limit)
                ? pressure : Hold(prior.Roommates));
            trios+=adult.Share*(pressure<=0 || (family is double large && large/3<=limit)
                ? pressure : Hold(prior.Trios));
        }

        // Test the same family combinations as the budget pass. A positive
        // incentive needs a viable pooled alternative. Anyone able to pay
        // for independent housing can wish to split off, even without one.
        double children=0,older=0;
        if (homes.Hosts>0)
        {
            double dependants=homes.Together>0 ? homes.Youth/(homes.Together+homes.Apart) : 0;
            double Support(Member a,Member b,Member guest,double pressure,double before,double credit=0)
            {
                if (pressure<=0) return pressure;
                double hold=Hold(before);
                if (family is not double ask) return hold;
                var group=new HouseholdOffer(a,b,guest,HousingCredit:credit);
                if (HouseholdAccounts.PooledLimit(group,3,terms)<ask) return hold;
                return HouseholdAccounts.PooledLimit(group,3+dependants,terms)>=ask
                    ? pressure : (pressure*homes.Couples+hold*homes.Together)/homes.Hosts;
            }

            if (homes.Singles>0)
            {
                double start=0;
                while (start<1-1e-13)
                {
                    double share=HouseholdAccounts.NextTriple(adults,start,out var a,out var b,out var guest);
                    children+=share*Support(a,b,guest,Pressure(HouseholdOffer.IndividualLimit(guest,terms)),prior.Children);
                    start+=share;
                }
            }
            if (homes.RetiredSingles>0)
            {
                double limit=HouseholdOffer.IndividualLimit(senior,terms);
                double owners=equity ? HouseholdAccounts.OwnerShare : 0;
                foreach (var a in adults)
                foreach (var b in adults)
                {
                    older+=a.Share*b.Share*(1-owners)*Support(a,b,senior,Pressure(limit),prior.Relatives);
                    if (owners>0)
                        older+=a.Share*b.Share*owners*Support(a,b,senior,
                            Pressure(limit+HouseholdAccounts.OwnerCredit),prior.Relatives,HouseholdAccounts.OwnerCredit);
                }
            }
        }
        static double Step(double before,double pressure) =>
            Math.Clamp(before+Adjustment*(MaxChange*pressure-before),-MaxChange,MaxChange);
        return new SharingResponse(Step(prior.Children,children),Step(prior.Roommates,roommates),
            Step(prior.Relatives,older)) { Trios=Step(prior.Trios,trios) };
    }
}
