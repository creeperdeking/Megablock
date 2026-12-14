using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>Voluntary moves from fitted homes, in household equivalents.
/// Changes cover the longer-commute subset, summed as destination minus origin.</summary>
public readonly record struct HomeTrades(double Moved,double Longer,double AreaChange,double RentChange,double TimeChange)
{
    public static HomeTrades operator +(HomeTrades a,HomeTrades b) => new(a.Moved+b.Moved,a.Longer+b.Longer,
        a.AreaChange+b.AreaChange,a.RentChange+b.RentChange,a.TimeChange+b.TimeChange);
}

public sealed partial class DevelopmentPlan
{
    // One row per origin, independent of the number of demographic groups.
    // Log space has diminishing returns. Compare with the actual fitted size,
    // including households which took a larger substitute.
    private readonly record struct HomeOption(int Site,int Size,Homes Supply)
    {
        internal readonly double LogArea=Supply.LogArea(Size);
        internal readonly double NetRent=Supply.Ask(Size)-Supply.ShopValue;
    }

    internal static double HousingBenefit(double limit,double logArea,double netRent,double timeCost) =>
        P.Housing.SpaceWeight*limit*logArea-netRent-timeCost;

    internal static double EntryLimit(BudgetTerms costs,double workers,double wage,double householdSize) =>
        Math.Min(BudgetTerms.HousingShare*workers*wage,
            workers*(wage-costs.CommutePerJob)-householdSize*costs.GoodsPerPerson);

    private readonly record struct Entry(int Home,int Job,int Tier,int Size,double Limit,double Benefit);

    // Keep the bounded employer shortlist for each possible address, then
    // compare all such addresses in daily units per prospective worker.
    private static void OfferEntries(Site[] sites,WorkAccess plan,List<Option> best,double participation,double householdSize,
        bool existing,List<Entry> entries,bool chain)
    {
        if (best.Count==0) return;
        int h=best[0].Home;
        var homes=sites[h].Supply!;
        double workers=participation*householdSize;
        double attendance=Math.Clamp(plan.Settings.WorkplaceAttendancePercent/100,0,1);
        var costs=BudgetTerms.For(plan.Economy![h],plan.Settings.WorkplaceAttendancePercent);
        foreach (var o in best)
        {
            var dest=sites[o.Job];
            var positions=existing ? dest.Vacant : dest.Planned;
            var sectors=existing ? dest.Stock.ActiveJobs : dest.Release;
            double premium=(plan.Economy[o.Job].OfficePay-1)*sectors.Office/sectors.Total;
            for (int q=0;q<Levels.Count;q++)
            {
                if (positions[q]<=Epsilon) continue;
                double wage=QualificationPlan.Pay[q]*(1+premium);
                double limit=EntryLimit(costs,workers,wage,householdSize);
                if (limit<=0) continue;
                double travel=ResidentialValue.TimeCost(o.Seconds,wage*workers,attendance);
                for (int k=0;k<3;k++)
                {
                    if (!(chain ? homes.Released(k)>Epsilon : homes.Available(k)) || homes.Ask(k)>limit+1e-12) continue;
                    double benefit=HousingBenefit(limit,homes.LogArea(k),homes.Ask(k)-homes.ShopValue,
                        travel+MovingCost(homes.Ask(k)));
                    entries.Add(new(h,o.Job,q,k,limit,wage+benefit/workers));
                }
            }
        }
    }

    private static void AdmitEntries(Site[] sites,List<Entry> entries,double workersPerHome,bool existing,ref double entrants,ChoiceMarket market,bool chain,double participation)
    {
        entries.Sort(static (a,b)=>a.Benefit!=b.Benefit ? b.Benefit.CompareTo(a.Benefit) :
            a.Home!=b.Home ? a.Home.CompareTo(b.Home) : a.Job!=b.Job ? a.Job.CompareTo(b.Job) :
            a.Tier!=b.Tier ? a.Tier.CompareTo(b.Tier) : a.Size.CompareTo(b.Size));
        foreach (var e in entries)
        {
            if (entrants<=Epsilon) break;
            var source=sites[e.Home];
            var dest=sites[e.Job];
            var positions=existing ? dest.Vacant : dest.Planned;
            if (positions[e.Tier]<=Epsilon) continue;
            double wanted=Math.Min(entrants,positions[e.Tier])/workersPerHome;
            double taken=chain ? source.Supply!.Replace(e.Size,e.Limit,wanted)
                : source.Supply!.Take(e.Size,e.Limit,wanted,exact:true);
            if (taken<=0) continue;
            double admitted=taken*workersPerHome;
            if (chain) source.Chain+=new VacancyChain(0,taken,admitted/participation,admitted,existing ? 0 : admitted);
            source.Entries[e.Tier]+=admitted;
            entrants-=admitted;
            positions[e.Tier]-=admitted;
            if (existing) market.ClaimEntry(source,e.Job,e.Tier,admitted);
            else
            {
                dest.Opened+=admitted;
                double office=admitted*dest.Release.Office/dest.Release.Total;
                source.Prefer(new(e.Job,e.Tier,true),office);
                source.Prefer(new(e.Job,e.Tier,false),admitted-office);
            }
        }
    }

    private readonly record struct JobOption(Position? Position,double Pay,double Seconds)
    {
        internal bool Change => Position?.Vacancy==true;
        internal double CashGain(HouseholdAccounts.Member m) => Change ? Pay-m.Pay-m.Support : 0;
    }

    private readonly record struct Choice(HomeOption Home,JobOption A,JobOption B,JobOption C,JobOption D,double Limit,double Benefit);

    private static bool WorkAt(int h,int d,HouseholdAccounts.Member member,ChoiceMarket market,
        WorkAccess plan,out JobOption option)
    {
        option=default;
        if (member.Workers<=0) return true;
        var current=market.Retained(h,member);
        double keep=double.NegativeInfinity;
        if (current!=null && (d==h || current.Left>Epsilon))
        {
            var c=plan.Cost(d,current.Slot.Site);
            if (c.Eligibility==WorkEligibility.Feasible)
            {
                option=new(current,member.Pay,c.Total);
                keep=member.Pay-ResidentialValue.TimeCost(c.Total,member.Pay,market.Attendance);
            }
        }
        var offer=market.Best(d,member.Skill,current);
        if (offer.Position!=null && offer.Net*member.Workers>keep &&
            (member.Jobs>0 || (offer.Net-market.Terms[d].CommutePerJob)*member.Seeking>member.Support))
            option=new(offer.Position,offer.Pay*member.Workers,offer.Seconds);
        // Losing a current job is never an implicit way to afford a move.
        return member.Jobs<=0 || option.Position!=null;
    }

    private static double Capacity(Choice choice,HouseholdOffer group,bool move)
    {
        // Several workers can seek the same remaining position. Reserve its
        // capacity against their combined weight before any work is committed.
        double Available(JobOption option)
        {
            if (option.Position is not { } slot || (!move && !option.Change)) return double.PositiveInfinity;
            double workers=(choice.A.Position==slot ? group.A.Workers : 0)
                +(choice.B.Position==slot ? group.B.Workers : 0)+(choice.C.Position==slot ? group.C.Workers : 0)
                +(choice.D.Position==slot ? group.D.Workers : 0);
            return slot.Left/workers;
        }
        return Math.Min(Math.Min(Available(choice.A),Available(choice.B)),Math.Min(Available(choice.C),Available(choice.D)));
    }

    private static double Choose(int h,PopulationProfile profile,Site[] sites,List<HomeOption> options,MoveBid bid,
        WorkAccess plan,ChoiceMarket market,ref double remaining,bool needsRetailMove=false)
    {
        var source=sites[h];
        var home=source.Supply!;
        var group=bid.Household;
        bool fitted=bid.Occupied>=0;
        double count=fitted ? bid.Fitted : bid.Unmet;
        double oldA=market.OldSeconds(h,group.A), oldB=market.OldSeconds(h,group.B), oldC=market.OldSeconds(h,group.C), oldD=market.OldSeconds(h,group.D);
        double oldTravel=ResidentialValue.TimeCost(1,group.A.Pay*oldA+group.B.Pay*oldB+group.C.Pay*oldC+group.D.Pay*oldD,market.Attendance);
        double cash=group.Cash-market.Terms[h].GoodsPerPerson*bid.People-market.Terms[h].CommutePerJob*group.Employed;
        double stay=fitted && !needsRetailMove ? cash+SpaceValue(bid.Limit,bid.People,bid.Minimum)*home.LogArea(bid.Occupied)
            -home.Ask(bid.Occupied)+home.ShopValue-oldTravel : double.NegativeInfinity;
        double decided=0;
        Span<double> workers=stackalloc double[Levels.Count];
        for (int retry=0;retry<Candidates && count-decided>Epsilon;retry++)
        {
            var best=new Choice(default,default,default,default,default,0,stay);
            // Compare a switch while staying with packages requiring a move.
            // Reuse all earners' job choices across sizes at one address.
            int last=-1;
            JobOption a=default,b=default,c=default,d=default;
            double net=0,limit=0;
            bool available=false;
            for (int i=-1;i<options.Count;i++)
            {
                if (i<0 && (!fitted || needsRetailMove)) continue;
                if (i>=0 && remaining<=Epsilon) break;
                var o=i<0 ? new HomeOption(h,bid.Occupied,home) : options[i];
                bool move=o.Site!=h;
                if (move && (o.Size<bid.Minimum || !o.Supply.Available(o.Size))) continue;
                if (last!=o.Site)
                {
                    last=o.Site;
                    available=false;
                    if (move && group.HasRetiree && RetailAccess(sites[last].Shopping)!=true) continue;
                    if (move && plan.Parcels[last].Parking?.WorkerShare==0 && group.Employed>0) continue;
                    if (!WorkAt(h,last,group.A,market,plan,out a) || !WorkAt(h,last,group.B,market,plan,out b) ||
                        !WorkAt(h,last,group.C,market,plan,out c) || !WorkAt(h,last,group.D,market,plan,out d)) continue;
                    if (!move && !a.Change && !b.Change && !c.Change && !d.Change) continue;
                    if (move && !needsRetailMove && group.Employed==0 && source.Workers.Total>0 && !a.Change && !b.Change && !c.Change && !d.Change &&
                        plan.Limited.Assigned[h]<=Epsilon) continue;
                    var terms=market.Terms[last];
                    double delta=a.CashGain(group.A)+b.CashGain(group.B)+c.CashGain(group.C)+d.CashGain(group.D);
                    double jobs=group.Employed+(a.Change ? group.A.Seeking : 0)+(b.Change ? group.B.Seeking : 0)+(c.Change ? group.C.Seeking : 0)
                        +(d.Change ? group.D.Seeking : 0);
                    double left=group.Cash+delta-terms.GoodsPerPerson*bid.People-terms.CommutePerJob*jobs;
                    // Apply the same 40% income update as next turn's census.
                    limit=group.Roommates ? group.SplitLimit(terms,a.CashGain(group.A),b.CashGain(group.B),a.Change,b.Change,c.CashGain(group.C),c.Change)
                        : Math.Max(0,Math.Min(left,BudgetTerms.HousingShare*(group.Steady+P.Households.CurrentWeight*delta)))+group.HousingCredit;
                    net=left-ResidentialValue.TimeCost(1,a.Seconds*a.Pay+b.Seconds*b.Pay+c.Seconds*c.Pay+d.Seconds*d.Pay,market.Attendance);
                    available=true;
                }
                double ask=o.Supply.Ask(o.Size);
                if (!available || ask>limit+1e-12) continue;
                double benefit=net+SpaceValue(limit,bid.People,bid.Minimum)*o.LogArea-o.NetRent-(move ? MovingCost(ask) : 0);
                if (needsRetailMove && best.Home.Supply!=null)
                {
                    double band=Math.Ceiling(plan.Cost(h,o.Site).Total/NeighbourhoodSeconds);
                    double prior=Math.Ceiling(plan.Cost(h,best.Home.Site).Total/NeighbourhoodSeconds);
                    if (band>prior || (band==prior && benefit<=best.Benefit+1e-12)) continue;
                }
                else if (benefit<=best.Benefit+1e-12) continue;
                best=new(o,a,b,c,d,limit,benefit);
            }
            if (best.Home.Supply==null) break;
            bool moving=best.Home.Site!=h;
            double gain=best.Benefit-stay;
            double willing=fitted && moving && !needsRetailMove ? count*gain/(gain+P.Housing.MoveResistance*bid.Limit) : count;
            double wanted=Math.Min(willing-decided,Capacity(best,group,moving));
            if (moving) wanted=Math.Min(wanted,remaining/bid.People);
            if (wanted<=Epsilon) break;
            int k=best.Home.Size;
            double taken=moving ? best.Home.Supply.Take(k,best.Limit,wanted,exact:true) : wanted;
            if (taken<=0) break;
            var dest=sites[best.Home.Site];
            ApplyJob(source,dest,best.A,group.A,taken,moving,sites);
            ApplyJob(source,dest,best.B,group.B,taken,moving,sites);
            ApplyJob(source,dest,best.C,group.C,taken,moving,sites);
            ApplyJob(source,dest,best.D,group.D,taken,moving,sites);
            if (moving)
            {
                double people=taken*bid.People;
                source.Out+=people;
                remaining-=people;
                workers.Clear();
                workers[group.A.Skill]+=group.A.Workers*taken;
                workers[group.B.Skill]+=group.B.Workers*taken;
                workers[group.C.Skill]+=group.C.Workers*taken;
                workers[group.D.Skill]+=group.D.Workers*taken;
                var labour=Levels.From(workers);
                source.OutgoingWorkers+=labour;
                double seniors=group.HasRetiree ? taken : 0;
                dest.Receive(profile,people-seniors,labour);
                if (seniors>0)
                {
                    dest.Receive(profile,seniors,default,retired:true);
                    source.RetiredOut+=seniors;
                    dest.RetiredIn+=seniors;
                    if (plan.Cost(h,best.Home.Site).Total<=NearbySeconds) source.RetiredNearby+=seniors;
                }
                if (fitted && !needsRetailMove)
                {
                    double change=group.Employed>0 ? ((best.A.Seconds-oldA)*group.A.Jobs+
                        (best.B.Seconds-oldB)*group.B.Jobs+(best.C.Seconds-oldC)*group.C.Jobs+
                        (best.D.Seconds-oldD)*group.D.Jobs)/group.Employed : 0;
                    double longer=change>0 ? taken : 0;
                    source.Trades+=new HomeTrades(taken,longer,longer*(best.Home.Supply.Area(k)-home.Area(bid.Occupied)),
                        longer*(best.Home.Supply.Ask(k)-home.Ask(bid.Occupied)),longer*change);
                }
            }
            decided+=taken;
        }
        return count-decided;
    }

    private static void ApplyJob(Site source,Site dest,JobOption option,HouseholdAccounts.Member member,
        double taken,bool moving,Site[] sites)
    {
        if (member.Seeking>0 && (moving || option.Change))
            source.Unmatched[member.Skill]=Math.Max(0,source.Unmatched[member.Skill]-taken*member.Seeking);
        if (option.Position is not { } position || (!moving && !option.Change)) return;
        double workers=member.Workers*taken;
        position.Left-=workers;
        if (position.Left < -1e-7) throw new InvalidOperationException("Job offered twice.");
        dest.Prefer(position.Slot,workers);
        if (!option.Change) return;
        var slot=position.Slot;
        sites[slot.Site].Vacant[slot.Level]=Math.Max(0,sites[slot.Site].Vacant[slot.Level]-workers);
        source.Decisions+=new JointDecisions(workers,taken*member.Seeking,moving ? workers : 0,0,0);
    }
}
