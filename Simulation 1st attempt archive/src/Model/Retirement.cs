using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

// Count retirees only, including both partners of each retired couple.
public readonly record struct RetirementWait(double Singles, double Partners)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double Relatives { get; init; }
    [JsonIgnore] public double Total => Singles+Partners+Relatives;
    // When sharing rates change, move the corresponding proportion of the
    // existing wait with the retirees. Never start the four-year clock over
    // just because someone went from a solo to a family bid, or vice versa.
    internal RetirementWait Regroup(HouseholdMix before,HouseholdMix after)
    {
        if (before.RetiredSingles<=0 || after.RetiredSingles<=0) return this;
        double old=before.Shared.OlderRelatives/before.RetiredSingles;
        double next=after.Shared.OlderRelatives/after.RetiredSingles;
        double joined=next>old ? Singles*(next-old)/(1-old) : 0;
        double split=old>next ? Relatives*(old-next)/old : 0;
        return new(Singles-joined+split,Partners) { Relatives=Relatives-split+joined };
    }

    internal RetirementWait Retain(double before,double after) =>
        before<=0 || after<=0 ? default : after>=before ? this : new(Singles*after/before,Partners*after/before) { Relatives=Relatives*after/before };
}

public readonly record struct Migration(double ChildrenLeft,double RetireesMoved,double RetireesWaiting,
    double RetireesLeft,double RetireesUnassessed)
{
    // Incoming residents are the destination side of RetireesMoved, not arrivals.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double RetireesIn { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double RetireesWithinTenMinutes { get; init; }

    public static Migration operator +(Migration a,Migration b) =>
        new(a.ChildrenLeft+b.ChildrenLeft,a.RetireesMoved+b.RetireesMoved,
            a.RetireesWaiting+b.RetireesWaiting,a.RetireesLeft+b.RetireesLeft,
            a.RetireesUnassessed+b.RetireesUnassessed)
        {
            RetireesIn=a.RetireesIn+b.RetireesIn,
            RetireesWithinTenMinutes=a.RetireesWithinTenMinutes+b.RetireesWithinTenMinutes
        };
}

public sealed partial class DevelopmentPlan
{
    internal const double RetailBudgetSeconds=P.Households.RetailBudgetSeconds;
    // Five minutes of mean one-way travel to the former neighbourhood.
    // Rank by the round trip, with no upper bound for a one-time move.
    private const double NeighbourhoodSeconds=P.Households.NeighbourhoodSeconds;

    // Potential access, not an allocated visit. A known nearby shop is
    // sufficient even if the cost of reaching a different shop is unknown.
    internal static bool? RetailAccess(RetailReach? reach) => reach switch
    {
        { NearestSeconds: >=0 and <=RetailBudgetSeconds } => true,
        null or { Unknown: >0 } => null,
        _ => false
    };

    private const double NearbySeconds=P.Households.NearbySeconds;
    private readonly record struct RetireeRequest(int Home,MoveBid Bid,double Group,double Left);

    // A relative is part of the family's bid. Only count unresolved cases
    // after the joint housing and employment search. Never repeat the prior
    // waiting stock once per income band or treat a move cap as a failed bid.
    private static void WaitWithFamily(Site source,PopulationProfile profile,double waiting,double deferred)
    {
        double prior=source.Stock.Residents*(source.Stock.Population?.Share(65,PopulationProfile.Ages) ?? 0);
        double older=source.Residents*profile.Share(source.PriorRetireeAge,PopulationProfile.Ages);
        double carried=prior>0 ? source.PriorWait.Relatives*Math.Min(1,older/prior) : 0;
        double available=older*Math.Max(0,1-source.RetiredOut/source.Retired)-source.RetiredExits;
        double leave=Math.Min(waiting,Math.Min(carried,Math.Max(0,available)));
        source.RetiredExits+=leave;
        source.Waiting=source.Waiting with { Relatives=waiting+deferred-leave };
    }

    // Independent bids are processed first, but relatives can still move
    // with earners afterwards. Apply the opening-cohort limit only after both passes.
    // WaitWithFamily already respects the remaining allowance, so any
    // excess belongs to independent singles and partners. Keep it waiting.
    private static void FinalizeRetirement(Site source,PopulationProfile profile)
    {
        double old=Math.Min(source.Retired,source.Residents*profile.Share(source.PriorRetireeAge,PopulationProfile.Ages));
        double remaining=old*Math.Max(0,1-source.RetiredOut/source.Retired);
        if (source.RetiredExits>remaining)
        {
            double excess=source.RetiredExits-remaining;
            double single=excess*source.SingleExits/source.RetiredExits;
            var wait=source.Waiting;
            source.Waiting=wait with { Singles=wait.Singles+single,Partners=wait.Partners+(excess-single) };
            source.RetiredExits=remaining;
        }
        // Avoid leaving a rounding remainder with no age distribution.
        if (source.Workers.Total==0 && source.RetiredExits>0 &&
            Math.Abs(source.Residents-source.Out-source.RetiredExits)<1e-9)
            source.RetiredExits=source.Residents-source.Out;
    }

    private static void MoveRetirees(Site[] sites,EmploymentFeedback feedback,List<MoveBid>?[] offers,
        CancellationToken token)
    {
        var plan=feedback.Plan;
        // Reuse the turn's shopping times and staffed capacities. One scan
        // per residential site, with a single citywide list of destinations.
        var access=new bool?[sites.Length];
        var destinations=new List<int>();
        var options=new List<(int Home,double Band,double People)>();
        for (int i=0;i<sites.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var s=sites[i];
            if (s.Supply==null) continue;
            var reach=s.Shopping;
            access[i]=RetailAccess(reach);
            if (access[i]!=false && s.Supply.Free>Epsilon)
                destinations.Add(i);
        }

        // Give every neighbourhood a first pass before a distant origin can
        // absorb its vacancies. Only unsatisfied bids need the wider search.
        var requests=new List<RetireeRequest>();
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var source=sites[h];
            if (source.Retired<=Epsilon) continue;
            if (offers[h] is not { } bids || source.Supply==null || feedback.Population![h]==null)
            {
                source.Unassessed=source.Retired;
                continue;
            }
            foreach (var bid in bids)
            {
                if (!bid.Retired) continue;
                double group=(bid.Unmet+bid.Fitted)*bid.People;
                if (source.Supply.Affordable(bid.Minimum,bid.Limit))
                {
                    if (access[h]==true) continue;
                    if (access[h]==null) { source.Unassessed+=group; continue; }
                }

                var request=new RetireeRequest(h,bid,group,group);
                var result=Search(request,nearbyOnly:true);
                if (result.Left>Epsilon) requests.Add(request with { Left=result.Left });
            }
        }

        // Each household type can now have a renter and an owner bid.
        // Overlap prior need once, starting with the lower-budget bid.
        var claimed=new RetirementWait[sites.Length];
        foreach (var request in requests)
        {
            token.ThrowIfCancellationRequested();
            var source=sites[request.Home];
            var (left,uncertain,deferred)=Search(request,nearbyOnly:false);
            if (left<=Epsilon) continue;
            if (uncertain && !deferred) { source.Unassessed+=left; continue; }

            var prior=source.PriorWait;
            double priorRetired=source.Stock.Residents*(source.Stock.Population?.Share(65,PopulationProfile.Ages) ?? 0);
            double cohortScale=priorRetired>0 ? SurvivingRetirees(request.Home)/priorRetired : 0;
            bool single=request.Bid.People==1;
            ref var used=ref claimed[request.Home];
            double waiting=single ? prior.Singles*cohortScale-used.Singles : prior.Partners*cohortScale-used.Partners;
            double overlap=Math.Clamp(waiting,0,request.Group);
            used=single ? used with { Singles=used.Singles+overlap } : used with { Partners=used.Partners+overlap };
            // A transfer allowance alone must never force someone out.
            double leave=deferred ? 0 : overlap*(left/request.Group);
            source.RetiredExits+=leave;
            source.Supply!.RequestSmaller(request.Bid,(left-leave)/request.Bid.People,access[request.Home]);
            if (single) source.SingleExits+=leave;
            var queue=source.Waiting;
            source.Waiting=single ? new(queue.Singles+left-leave,queue.Partners)
                                  : new(queue.Singles,queue.Partners+left-leave);
        }

        // New retirees get their own grace period.
        double SurvivingRetirees(int h) => Math.Min(sites[h].Retired,
            sites[h].Residents*feedback.Population![h]!.Share(sites[h].PriorRetireeAge,PopulationProfile.Ages));

        (double Left,bool Uncertain,bool Deferred) Search(RetireeRequest request,bool nearbyOnly)
        {
            var (h,bid,_,left)=request;
            var source=sites[h];
            var profile=feedback.Population![h]!;
            // Shopping is an eligibility test. Among suitable homes exhaust
            // nearby capacity before widening the search. Equal bands split
            // the cohort by vacancies affordable to this household type.
            options.Clear();
            bool uncertain=false;
            double capacity=0;
            foreach (int d in destinations)
            {
                if (d==h) continue;
                double people=bid.People*sites[d].Supply!.AvailableHomes(bid.Minimum,bid.Limit);
                if (people<=Epsilon) continue;
                var path=plan.Cost(h,d);
                if (path.Eligibility==WorkEligibility.Unreachable) continue;
                if (access[d]==null || path.Eligibility is WorkEligibility.Uncertain or WorkEligibility.NotMeasured)
                {
                    uncertain=true;
                    continue;
                }
                if (nearbyOnly && path.Total>NearbySeconds) continue;
                options.Add((d,Math.Ceiling(path.Total/NeighbourhoodSeconds),people));
                capacity+=people;
            }
            double room=Math.Max(0,MoveRate*source.Residents-source.Out);
            bool deferred=capacity>room+Epsilon;
            if (room>Epsilon) options.Sort(static (a,b)=>a.Band.CompareTo(b.Band));
            int next=0;
            while (next<options.Count && left>Epsilon && room>Epsilon)
            {
                int first=next;
                double available=0;
                while (next<options.Count && options[next].Band==options[first].Band)
                    available+=options[next++].People;
                double fraction=Math.Min(1,Math.Min(room,left)/available);
                for (int j=first;j<next;j++)
                {
                    var option=options[j];
                    var dest=sites[option.Home];
                    double remaining=Math.Min(room,Math.Min(left,source.Retired-source.RetiredOut));
                    if (remaining<=Epsilon) break;
                    double wanted=Math.Min(remaining,fraction*option.People);
                    double moved=bid.People*dest.Supply!.Take(bid.Minimum,bid.Limit,wanted/bid.People);
                    if (moved<=0) continue;
                    source.Out+=moved;
                    source.RetiredOut+=moved;
                    if (nearbyOnly) source.RetiredNearby+=moved;
                    dest.RetiredIn+=moved;
                    dest.Receive(profile,moved,default,retired:true);
                    left-=moved;
                    room-=moved;
                }
            }
            return (left,uncertain,deferred);
        }
    }
}
