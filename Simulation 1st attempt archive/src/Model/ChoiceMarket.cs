using P = Megablock.SimulationParameters;
using Member = Megablock.HouseholdAccounts.Member;

namespace Megablock;

/// <summary>Statistical household members from the budget calculation. Only
/// the current turn uses these offers. A member can represent a fractional job.</summary>
internal readonly record struct HouseholdOffer(Member A,Member B,Member C=default,
    bool Roommates=false,bool HasRetiree=false,double HousingCredit=0,Member D=default)
{
    internal double Seeking => A.Seeking+B.Seeking+C.Seeking+D.Seeking;
    internal double Employed => A.Jobs+B.Jobs+C.Jobs+D.Jobs;
    internal double Cash => A.Cash+B.Cash+C.Cash+D.Cash;
    internal double Steady => A.Permanent+B.Permanent+C.Permanent+D.Permanent;

    internal static double Balance(Member m,BudgetTerms terms) =>
        m.Cash-terms.GoodsPerPerson-m.Jobs*terms.CommutePerJob;

    internal static double IndividualLimit(Member m,BudgetTerms terms,double gain=0,bool changes=false)
    {
        double left=Balance(m,terms)+gain-(changes ? m.Seeking*terms.CommutePerJob : 0);
        return Math.Max(0,Math.Min(left,BudgetTerms.HousingShare*(m.Permanent+P.Households.CurrentWeight*gain)));
    }

    // Equal rent shares. Even a very high wage cannot cover another member's share.
    internal double SplitLimit(BudgetTerms terms,double gainA=0,double gainB=0,bool changeA=false,bool changeB=false,
        double gainC=0,bool changeC=false)
    {
        double weakest=Math.Min(IndividualLimit(A,terms,gainA,changeA),IndividualLimit(B,terms,gainB,changeB));
        return C.Share>0 ? 3*Math.Min(weakest,IndividualLimit(C,terms,gainC,changeC)) : 2*weakest;
    }
}

/// <summary>Workers proposing a different job, including previously unmatched
/// workers, and last turn's preferred hires observed in the final assignment.</summary>
public readonly record struct JointDecisions(double Changes,double FromUnmatched,double WithMove,
    double Requested,double Matched)
{
    public static JointDecisions operator +(JointDecisions a,JointDecisions b) =>
        new(a.Changes+b.Changes,a.FromUnmatched+b.FromUnmatched,a.WithMove+b.WithMove,
            a.Requested+b.Requested,a.Matched+b.Matched);
}

public sealed record JointSummary(double TimeShare,JointDecisions Decisions,double NextPriority);

public sealed partial class DevelopmentPlan
{
    internal static double MovingCost(double destinationAsk) => destinationAsk/P.Housing.MovingMonths;
    internal static double SpaceValue(double limit,double people,int minimum) =>
        limit*(minimum==(int)HomeSize.Family && people>1 ? 1 : P.Housing.SpaceWeight);

    // All addresses refer to the same remaining quantity for an opening.
    // Leaving an employer does not create another opening in the same pass.
    private sealed class Position(JobSlot slot,double count,bool vacancy)
    {
        internal readonly JobSlot Slot=slot;
        internal readonly bool Vacancy=vacancy;
        internal readonly double Offered=count;
        internal double Left=count;
    }

    private readonly record struct Offer(Position Position,double Pay,double Seconds,double Net);
    private sealed class ChoiceMarket
    {
        private readonly WorkAccess _plan;
        private readonly List<Offer>?[,] _offers;
        private readonly Position?[,] _current;
        private readonly Offer?[,] _best;
        private readonly Dictionary<JobSlot,Position> _vacant=new();
        internal readonly BudgetTerms[] Terms;
        internal readonly double Attendance;

        internal ChoiceMarket(WorkAccess plan,Site[] sites,CancellationToken token)
        {
            _plan=plan;
            int n=sites.Length;
            Attendance=Math.Clamp(plan.Settings.WorkplaceAttendancePercent/100,0,1);
            Terms=plan.Economy!.Select(e=>BudgetTerms.For(e,plan.Settings.WorkplaceAttendancePercent)).ToArray();
            _offers=new List<Offer>?[n,Levels.Count];
            _current=new Position?[n,Levels.Count];
            _best=new Offer?[n,Levels.Count];
            var ledger=plan.Choices ?? throw new InvalidOperationException("Housing needs the final hiring ledger.");
            for (int h=0;h<n;h++)
            {
                var s=sites[h];
                s.Decisions=new(0,0,0,s.Stock.Last?.Growth?.Choices?.Workers ?? 0,ledger.Matched[h]);
                // Jobs withheld for parking cannot attract new residents.
                Array.Clear(s.Vacant);
                for (int t=0;t<Levels.Count;t++)
                    if (ledger.Current[h,t] is { Workers: >Epsilon } c)
                        _current[h,t]=new(c.Job,c.Workers,false);
            }
            foreach (var (slot,count) in ledger.Vacant)
            {
                var site=sites[slot.Site];
                double offered=count;
                if (site.Report?.Decisions is { LossCuts.Total: >0 } decision)
                {
                    // Withdraw vacant positions before displacing incumbents.
                    var jobs=site.Stock.ActiveJobs;
                    var e=plan.Economy![slot.Site];
                    double empty=slot.Office ? jobs.Office-e.OfficeFilled : jobs.Commercial-e.RetailFilled;
                    double vacant=slot.Office ? empty : plan.Limited.Vacant[slot.Site]-(jobs.Office-e.OfficeFilled);
                    double cuts=slot.Office ? decision.LossCuts.Office : decision.LossCuts.Commercial;
                    if (vacant>Epsilon) offered*=Math.Clamp(1-Math.Min(cuts,Math.Max(0,empty))/vacant,0,1);
                }
                if (offered<=Epsilon) continue;
                _vacant.Add(slot,new(slot,offered,true));
                site.Vacant[slot.Level]+=offered;
            }

            // Index once per address, never once per household. Keep a bounded
            // set per requirement, including less demanding jobs a worker can do.
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                if (sites[h].Supply==null || plan.Parcels[h].Parking?.WorkerShare==0) continue;
                foreach (var (slot,position) in _vacant)
                {
                    var c=plan.Cost(h,slot.Site);
                    if (c.Eligibility!=WorkEligibility.Feasible) continue;
                    double wage=QualificationPlan.Pay[slot.Level]*(slot.Office ? plan.Economy![slot.Site].OfficePay : 1);
                    double net=wage-ResidentialValue.TimeCost(c.Total,wage,Attendance);
                    var row=_offers[h,slot.Level]??=new(Candidates+1);
                    if (row.Count==Candidates && row[^1].Net>=net) continue;
                    int k=row.Count;
                    while (k>0 && row[k-1].Net<net) k--;
                    row.Insert(k,new(position,wage,c.Total,net));
                    if (row.Count>Candidates) row.RemoveAt(Candidates);
                }
            }
        }

        internal Position? Retained(int h,Member m) => m.Jobs>0 ? _current[h,m.Skill] : null;
        internal double OldSeconds(int h,Member m) =>
            Retained(h,m) is { } p ? _plan.Cost(h,p.Slot.Site).Total : 0;

        internal Offer Best(int h,int skill,Position? incumbent)
        {
            // The vacancy list can only shrink. Reuse its head until a
            // household consumes it, including a cached empty result.
            if (_best[h,skill] is { } cached &&
                (cached.Position==null || cached.Position.Left>Epsilon))
            {
                if (cached.Position==null || cached.Position.Slot!=incumbent?.Slot) return cached;
                return Find(h,skill,incumbent);
            }
            var top=Find(h,skill,null);
            _best[h,skill]=top;
            return top.Position!=null && top.Position.Slot==incumbent?.Slot ? Find(h,skill,incumbent) : top;
        }

        private Offer Find(int h,int skill,Position? incumbent)
        {
            Offer best=default;
            for (int q=skill;q>=0;q--)
            {
                if (_offers[h,q] is not { } row) continue;
                foreach (var o in row)
                {
                    if (o.Position.Left<=Epsilon || o.Position.Slot==incumbent?.Slot) continue;
                    if (o.Net>best.Net) best=o;
                    break;
                }
            }
            return best;
        }

        internal void CountClaims(Site[] sites)
        {
            foreach (var (slot,position) in _vacant)
            {
                double claimed=position.Offered-position.Left;
                if (slot.Office) sites[slot.Site].OfficeClaims+=claimed;
                else sites[slot.Site].OrdinaryClaims+=claimed;
            }
        }

        internal void ClaimEntry(Site home,int job,int tier,double workers)
        {
            ReadOnlySpan<bool> sectors=[true,false];
            foreach (bool office in sectors)
            {
                if (!_vacant.TryGetValue(new(job,tier,office),out var position)) continue;
                double taken=Math.Min(workers,position.Left);
                home.Prefer(position.Slot,taken);
                position.Left-=taken;
                workers-=taken;
                if (workers<=Epsilon) return;
            }
            if (workers>1e-7) throw new InvalidOperationException("Entry exceeds open jobs.");
        }
    }
}
