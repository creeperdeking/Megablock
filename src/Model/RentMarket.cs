using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Asking rents in medium base wages per weekday. Fit is a number
/// of dwellings in the local affordability test, never a signed lease.</summary>
public sealed record RentQuote(double Units, double Target, double? Previous, double Ask, double Fit);

/// <summary>Fractions of co-resident adults able to rent on their own.</summary>
public readonly record struct SoloAffordability(double? WorkingAge,double? Retired);

public sealed record RentReport(RentQuote? Compact, RentQuote? Standard, RentQuote? Family,
    double Demand, double NoType, IncomeClasses PricedOut, double ExtraGap)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public SoloAffordability? SoloRates { get; init; }
    [JsonIgnore] public double Units => (Compact?.Units ?? 0)+(Standard?.Units ?? 0)+(Family?.Units ?? 0);
    [JsonIgnore] public double Fit => (Compact?.Fit ?? 0)+(Standard?.Fit ?? 0)+(Family?.Fit ?? 0);
    [JsonIgnore] public double MeanAsk => (Value(Compact)+Value(Standard)+Value(Family))/Units;
    [JsonIgnore] public double Comparable => Math.Max(0,Demand-NoType);
    private static double Value(RentQuote? q) => q==null ? 0 : q.Ask*q.Units;
}

public sealed class RentSummary
{
    public double Units { get; private set; }
    public double Demand { get; private set; }
    public double NoType { get; private set; }
    public IncomeClasses PricedOut { get; private set; }
    public double Fit { get; private set; }
    public double ExtraGap { get; private set; }
    public double? MeanAsk => Units>0 ? _value/Units : null;
    public double Unassessed { get; private set; }
    private double _value;

    public static RentSummary Sum(IEnumerable<CensusReport?> reports)
    {
        var city = new RentSummary();
        foreach (var report in reports)
        {
            if (report?.Rents is not { } r)
            {
                city.Unassessed += report?.Homes.Homes ?? 0;
                continue;
            }
            city.Units += r.Units;
            city._value += r.MeanAsk*r.Units;
            city.Demand += r.Demand;
            city.NoType += r.NoType;
            city.PricedOut += r.PricedOut;
            city.Fit += r.Fit;
            city.ExtraGap += r.ExtraGap;
        }
        return city;
    }
}

/// <summary>One placement. Retain the joint size, budget and class distribution
/// only for the final census. The amount of work depends on group counts.</summary>
internal sealed class RentMarket
{
    internal const double Adjustment = P.Housing.Adjustment;
    private const double MarginalShare = P.Housing.MarginalShare;
    private const double Epsilon = 1e-12;
    internal static ReadOnlySpan<double> Reserve => [P.Housing.CompactReserve,P.Housing.StandardReserve,P.Housing.FamilyReserve];

    private readonly record struct Bid(int Minimum, int Band, double Count, double Limit,double People,bool Retired,HouseholdOffer Household);
    private readonly List<Bid> _bids = new();

    // Reuse storage between observations, never a previous round's offers.
    internal void ClearBids() => _bids.Clear();

    internal void Offer(HomeSize size,int band,double count,double limit,double people=1,bool retired=false,HouseholdOffer household=default)
    {
        if (!double.IsFinite(count) || count<0 || !double.IsFinite(limit) || limit<0)
            throw new InvalidOperationException("Invalid housing bid.");
        if (count>0) _bids.Add(new((int)size,band,count,limit,people,retired,household));
    }

    // Highest bids take the smallest suitable units first. Only the part
    // left over can bid for the next size. Average the last fifth of each
    // supply curve, filling any unsold portion at the reserve.
    private void Targets(ReadOnlySpan<double> supply,Span<double> target)
    {
        Span<double> left = stackalloc double[3];
        supply.CopyTo(left);
        Reserve.CopyTo(target);
        for (int i=_bids.Count-1;i>=0;i--)
        {
            var bid = _bids[i];
            double wanted = bid.Count;
            for (int j=bid.Minimum;j<3 && wanted>0;j++)
            {
                if (bid.Limit<Reserve[j]) break;
                if (left[j]<=0) continue;
                double amount = Math.Min(wanted,left[j]);
                double window = supply[j]*MarginalShare;
                double before = Math.Min(window,left[j]);
                left[j] -= amount;
                wanted -= amount;
                double weight = (before-Math.Min(window,left[j]))/window;
                target[j] += weight*(bid.Limit-Reserve[j]);
            }
        }
    }

    // The monitor and final census quote the same bids against the same
    // committed asks. Only the census needs the subsequent affordability fit.
    private double Quote(ReadOnlySpan<double> supply,double pressure,RentReport? previous,
        ResidentialValue? value,HomeMix? firstAsks,HousingPolicy policy,
        Span<double> target,Span<double?> prior,Span<double> ask)
    {
        _bids.Sort(static (a,b) =>
        {
            int order = a.Limit.CompareTo(b.Limit);
            return order!=0 ? order : a.Minimum.CompareTo(b.Minimum);
        });
        Targets(supply,target);
        prior[0]=previous?.Compact?.Ask ?? (firstAsks?.Compact>0 ? firstAsks?.Compact : null);
        prior[1]=previous?.Standard?.Ask ?? (firstAsks?.Standard>0 ? firstAsks?.Standard : null);
        prior[2]=previous?.Family?.Ask ?? (firstAsks?.Family>0 ? firstAsks?.Family : null);
        double nextTarget = double.PositiveInfinity, nextAsk = double.PositiveInfinity;
        for (int j=2;j>=0;j--)
        {
            if (supply[j]<=0) continue;
            if (value!=null) target[j]=value.Target(j,target[j],pressure,policy);
            // A larger substitute caps both the target and the adjusted ask.
            target[j] = nextTarget = Math.Min(target[j],nextTarget);
            double speed=value==null || policy==HousingPolicy.Legacy ? .5 : Adjustment;
            double price = prior[j] is double old ? old+speed*(target[j]-old) : target[j];
            ask[j] = nextAsk = Math.Min(price,nextAsk);
        }

        return nextAsk;
    }

    internal HomeMix ObserveAsks(HousingReport housing,CensusReport? previous,
        ResidentialValue value,HousingPolicy policy)
    {
        if (housing.BuiltBySize is not { Total: >0 } built || housing.Fit==null) return value.Asks(null);
        ReadOnlySpan<double> supply=[built.Compact,built.Standard,built.Family];
        Span<double> ask=stackalloc double[3];
        Quote(supply,housing.Demand.Total/built.Total,previous?.Rents,value,previous?.Land?.FirstAsks,policy,
            stackalloc double[3],stackalloc double?[3],ask);
        // Preserve the same missing-size defaults as the full rent report.
        return value.Asks(supply[0]>0 ? ask[0] : null,supply[1]>0 ? ask[1] : null,
            supply[2]>0 ? ask[2] : null);
    }

    internal RentReport? Estimate(HousingReport housing,RentReport? previous,List<MoveBid>? bids=null,
        ResidentialValue? value=null,HomeMix? firstAsks=null,HousingPolicy policy=HousingPolicy.Legacy,
        BudgetTerms? costs=null)
    {
        if (housing.BuiltBySize is not { Total: >0 } built || housing.Fit==null) return null;
        ReadOnlySpan<double> supply=[built.Compact,built.Standard,built.Family];
        Span<double> target=stackalloc double[3],ask=stackalloc double[3];
        Span<double?> prior=stackalloc double?[3];
        double nextAsk=Quote(supply,housing.Demand.Total/built.Total,previous,value,firstAsks,policy,target,prior,ask);

        // Separate best fit at these quotes. A bid can use a contiguous
        // range from its minimum size through the largest affordable size.
        // Earliest upper bound first, then take the smallest available unit.
        Span<double> used = stackalloc double[3];
        Span<double> excluded = stackalloc double[5];
        used.Clear();
        excluded.Clear();
        double noType = 0, demand = 0;
        double working=0,senior=0,workingFit=0,seniorFit=0;
        double soloAsk=nextAsk; // Smallest quoted dwelling, including larger substitutes.
        void Screen(HouseholdAccounts.Member member,double count,BudgetTerms terms)
        {
            if (member.Share<=0) return;
            working+=count;
            if (HouseholdOffer.IndividualLimit(member,terms)+Epsilon>=soloAsk) workingFit+=count;
        }
        foreach (var bid in _bids)
        {
            demand += bid.Count;
            if (costs is { } terms)
            {
                var group=bid.Household;
                // Keep one occupant in the original home. A trio can yield
                // two new households. A family guest cannot use the hosts' pay.
                if (group.HasRetiree)
                {
                    senior+=bid.Count;
                    if (HouseholdOffer.IndividualLimit(group.C,terms)+group.HousingCredit+Epsilon>=soloAsk)
                        seniorFit+=bid.Count;
                }
                else
                {
                    if (group.Roommates) Screen(group.B,bid.Count,terms);
                    Screen(group.C,bid.Count,terms);
                    Screen(group.D,bid.Count,terms);
                }
            }
            int first = bid.Minimum;
            while (first<3 && supply[first]<=0) first++;
            double wanted = bid.Count;
            if (first==3) noType += bid.Count;
            else if (ask[first]>bid.Limit+Epsilon) excluded[bid.Band] += bid.Count;
            else for (int j=first;j<3 && wanted>0;j++)
            {
                if (supply[j]<=0) continue;
                if (ask[j]>bid.Limit+Epsilon) break;
                double amount = Math.Min(wanted,Math.Max(0,supply[j]-used[j]));
                if (amount>0 && !bid.Retired)
                    bids?.Add(new(bid.Minimum,bid.People,bid.Limit,0,amount,false,j,bid.Household));
                used[j] += amount;
                wanted -= amount;
            }
            if (bid.Retired || (wanted>0 && (bid.Limit>0 || bid.Household.Seeking>0 || bid.Household.HasRetiree)))
                bids?.Add(new(bid.Minimum,bid.People,bid.Limit,wanted,bid.Retired ? bid.Count-wanted : 0,
                    bid.Retired,Household:bid.Household));
        }
        var pricedOut = new IncomeClasses(excluded[0],excluded[1],excluded[2],excluded[3],excluded[4]);
        double fit = used[0]+used[1]+used[2];
        double extra = housing.Demand.Total-housing.Fit.Unmet.Total-fit;
        if (Math.Abs(demand-housing.Demand.Total)>1e-7 || extra < -1e-7 ||
            fit+noType+pricedOut.Total>demand+1e-7 || fit>built.Total+1e-7)
            throw new InvalidOperationException("Rent estimates do not balance.");
        return new(
            supply[0]>0 ? new(supply[0],target[0],prior[0],ask[0],used[0]) : null,
            supply[1]>0 ? new(supply[1],target[1],prior[1],ask[1],used[1]) : null,
            supply[2]>0 ? new(supply[2],target[2],prior[2],ask[2],used[2]) : null,
            housing.Demand.Total,noType,pricedOut,Math.Max(0,extra))
        {
            SoloRates=costs.HasValue ? new SoloAffordability(
                working>0 ? workingFit/working : null,senior>0 ? seniorFit/senior : null) : null
        };
    }
}
