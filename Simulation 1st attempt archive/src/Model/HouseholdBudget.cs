using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Scenario costs in medium base wages per weekday. Shopping access
/// changes prices, never the number of people who need essential goods.</summary>
internal readonly record struct BudgetTerms(double GoodsPerPerson, double CommutePerJob, double PricedShare)
{
    internal const double BasicGoods = P.Households.BasicGoods, DailyTravel = P.Households.DailyTravel, HousingShare = P.Households.HousingShare;

    internal static BudgetTerms For(BlockEconomy market, double attendancePercent)
    {
        double demand = market.VisitsRequested;
        double priced = demand>0 ? Math.Clamp(market.VisitsServed/demand,0,1) : 0;
        // Reserve the highest reference price for unpriced needs. Never
        // credit a purchase or a saving for a missing shopping opportunity.
        double goods = (demand>0 ? market.BasketTotal/demand : 0) +
            (1-priced)*Market.MaximumBasketPrice;
        return new(BasicGoods*goods,DailyTravel*Math.Clamp(attendancePercent/100,0,1),priced);
    }
}

/// <summary>Totals across households in a permanent income band. Positive
/// balances and shortfalls are kept separate before aggregation.</summary>
public readonly record struct Spending(HomeMix Demand, double Cash, double Goods, double Travel,
    double Shortfall, double InDeficit, double HousingLimit, double Flexible)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double HousingCredit { get; init; }
    [JsonIgnore] public double Count => Demand.Total;
    public static Spending operator +(Spending a,Spending b) =>
        new(a.Demand+b.Demand,a.Cash+b.Cash,a.Goods+b.Goods,a.Travel+b.Travel,
            a.Shortfall+b.Shortfall,a.InDeficit+b.InDeficit,a.HousingLimit+b.HousingLimit,
            a.Flexible+b.Flexible) { HousingCredit=a.HousingCredit+b.HousingCredit };
}

public sealed record HouseholdBudget(Spending Miserable,Spending Poor,Spending Middle,Spending Upper,
    Spending Wealthy,double PricedShare)
{
    [JsonIgnore] public Spending Total => Miserable+Poor+Middle+Upper+Wealthy;
}

/// <summary>One block. The joint distribution exists only during this final
/// census pass. No extra travel matrices or household-to-job searches.</summary>
internal sealed class HouseholdAccounts(BudgetTerms terms,RentMarket? market,double[,]? jobsByBand=null,bool equity=false)
{
    // One portable, noncash allowance per senior household, including a
    // senior living with family. See the Los Angeles anchors in business.md.
    internal const double OwnerShare=P.Households.OwnerShare, OwnerCredit=P.Households.OwnerCredit;
    private readonly Spending[] _groups = new Spending[5];
    private const double Reference = P.Households.Reference;

    internal readonly record struct Member(double Share,double Cash,double Permanent,double Jobs,int Skill=0,
        double Pay=0,double Seeking=0,double Support=0)
    {
        internal double Workers => Jobs+Seeking;
    }

    internal static double PooledLimit(HouseholdOffer offer,double people,BudgetTerms terms)
    {
        double left=offer.Cash-people*terms.GoodsPerPerson-offer.Employed*terms.CommutePerJob;
        return Math.Min(Math.Max(0,left),BudgetTerms.HousingShare*offer.Steady)+offer.HousingCredit;
    }

    private void Add(double count, HomeSize size, double people, Member a, Member b=default,
        Member c=default,Member d=default,bool retired=false,bool roommates=false,bool relative=false)
    {
        if (count<=0) return;
        if (equity && (retired || relative))
        {
            // Keep the renter bid separate through sorting and size matching.
            Bid(count*OwnerShare,size,people,new(a,b,c,roommates,relative,OwnerCredit,d),retired);
            count*=1-OwnerShare;
        }
        Bid(count,size,people,new(a,b,c,roommates,relative,D:d),retired);
    }

    private void Bid(double count,HomeSize size,double people,HouseholdOffer offer,bool retired)
    {
        var a=offer.A;
        var b=offer.B;
        var c=offer.C;
        bool roommates=offer.Roommates;
        int band = (offer.Steady/Math.Sqrt(people)/Reference) switch
        {
            < .4 => 0, < .75 => 1, < 1.5 => 2, < 3 => 3, _ => 4
        };
        if (jobsByBand!=null)
        {
            jobsByBand[a.Skill,band]+=count*a.Jobs;
            jobsByBand[b.Skill,band]+=count*b.Jobs;
            jobsByBand[c.Skill,band]+=count*c.Jobs;
            jobsByBand[offer.D.Skill,band]+=count*offer.D.Jobs;
        }
        double goods=people*terms.GoodsPerPerson;
        double travel=offer.Employed*terms.CommutePerJob;
        double left=offer.Cash-goods-travel;
        double limit=roommates ? offer.SplitLimit(terms) : PooledLimit(offer,people,terms);
        double shortfall=roommates ? Math.Max(0,-HouseholdOffer.Balance(a,terms))+Math.Max(0,-HouseholdOffer.Balance(b,terms))
            +(c.Share>0 ? Math.Max(0,-HouseholdOffer.Balance(c,terms)) : 0)
            : Math.Max(0,-left);
        market?.Offer(size,band,count,limit,people,retired,offer);
        _groups[band]+=new Spending(HomeMix.Units(size,count),offer.Cash*count,goods*count,travel*count,
            shortfall*count,shortfall>1e-10 ? count : 0,limit*count,Math.Max(0,left+shortfall-(limit-offer.HousingCredit))*count)
                { HousingCredit=count*offer.HousingCredit };
    }

    internal HouseholdBudget Estimate(HouseholdMix homes,ReadOnlySpan<Member> adults,Member retired)
    {
        double families=homes.Together+homes.Apart;
        double children=families>0 ? homes.Youth/families : 0;
        double baseShare=1-homes.ExtendedShare;
        double seniorShare=homes.Hosts>0 ? homes.Shared.OlderRelatives/homes.Hosts : 0;
        foreach (var a in adults)
        {
            if (a.Share<=0) continue;
            Add(a.Share*homes.Solo,HomeSize.Compact,1,a);
            Add(a.Share*homes.Apart,HomeSize.Standard,1,a);
            Add(a.Share*homes.Apart,HomeSize.Family,1+children,a);
            foreach (var b in adults)
            {
                if (b.Share<=0) continue;
                double pair=a.Share*b.Share;
                Add(pair*homes.Couples*baseShare,HomeSize.Standard,2,a,b);
                Add(pair*homes.Together*baseShare,HomeSize.Family,2+children,a,b);
                Add(pair*homes.Shared.RoommatePairs,HomeSize.Standard,2,a,b,roommates:true);
                Add(pair*homes.Couples*seniorShare,HomeSize.Family,3,a,b,retired,relative:true);
                Add(pair*homes.Together*seniorShare,HomeSize.Family,3+children,a,b,retired,relative:true);
            }
        }
        if (homes.Shared.WorkingGuests+homes.Shared.RoommateTrios>0)
            ExtendedFamilies(homes,adults,children);
        Add(homes.SoloRetirees,HomeSize.Compact,1,retired,retired:true);
        Add(homes.RetiredCouples,HomeSize.Standard,2,retired,retired,retired:true);
        return new(_groups[0],_groups[1],_groups[2],_groups[3],_groups[4],terms.PricedShare);
    }

    // Sweep staggered copies of the labour distribution. Each role
    // preserves its marginal shares with at most 4N+1 intervals.
    private void ExtendedFamilies(HouseholdMix homes,ReadOnlySpan<Member> adults,double children)
    {
        double two=homes.Shared.TwoGuestHomes;
        double one=Math.Max(0,homes.Shared.WorkingGuests-2*two);
        double parents=homes.Hosts>0 ? homes.Together/homes.Hosts : 0;
        double start=0;
        while (start<1-1e-13)
        {
            double length=NextTriple(adults,start,out var a,out var b,out var c);
            var d=two>0 ? At(adults,(start+1d/6)%1,ref length) : default;
            Add(length*homes.Shared.RoommateTrios,HomeSize.Family,3,a,b,c,roommates:true);
            Add(length*one*(1-parents),HomeSize.Family,3,a,b,c);
            Add(length*one*parents,HomeSize.Family,3+children,a,b,c);
            Add(length*two*(1-parents),HomeSize.Family,4,a,b,c,d);
            Add(length*two*parents,HomeSize.Family,4+children,a,b,c,d);
            start+=length;
        }
    }

    internal static double NextTriple(ReadOnlySpan<Member> adults,double start,out Member a,out Member b,out Member c)
    {
        double length=1-start;
        a=At(adults,start,ref length);
        b=At(adults,(start+1d/3)%1,ref length);
        c=At(adults,(start+2d/3)%1,ref length);
        return length;
    }

    private static Member At(ReadOnlySpan<Member> members,double offset,ref double length)
    {
        if (offset>1-1e-13) offset=0;
        double end=0;
        foreach (var member in members)
        {
            end+=member.Share;
            if (end<=offset+1e-13) continue;
            length=Math.Min(length,end-offset);
            return member;
        }
        throw new InvalidOperationException("Incomplete working-age household distribution.");
    }

    internal static void Verify(HouseholdBudget budget, HouseholdMix homes, SkillEmployment skills,
        double current, BudgetTerms terms)
    {
        static void Check(double actual,double expected)
        {
            if (!double.IsFinite(actual) || Math.Abs(actual-expected)>Math.Max(1e-7,1e-10*Math.Abs(expected)))
                throw new InvalidOperationException("Household budget does not balance.");
        }
        var totals = budget.Total;
        var demand = HomeMix.Demand(homes);
        Check(totals.Demand.Compact,demand.Compact);
        Check(totals.Demand.Standard,demand.Standard);
        Check(totals.Demand.Family,demand.Family);
        Check(totals.Cash,current);
        Check(totals.Goods,homes.Residents*terms.GoodsPerPerson);
        Check(totals.Travel,skills.Employed.Total*terms.CommutePerJob);
        Check(totals.Cash+totals.Shortfall+totals.HousingCredit,totals.Goods+totals.Travel+totals.HousingLimit+totals.Flexible);
    }
}
