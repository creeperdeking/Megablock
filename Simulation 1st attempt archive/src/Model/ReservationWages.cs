using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>Frozen daily pay benchmarks, indexed by home and worker qualification.
/// The reference is independent of who wins a slot in any particular round.</summary>
internal sealed class ReservationWages
{
    internal readonly double[,] Typical;
    private readonly double _attendance;

    internal ReservationWages(WorkAccess start,JobSites[] jobs,double[] officePay,CancellationToken token,
        WorkAccess.MarketOpening? opening=null)
    {
        int n=jobs.Length;
        Typical=new double[n,Levels.Count];
        var commute=opening==null ? start.CostReader() : WorkAccess.CostReader(opening.Out,opening.Back);
        _attendance=Math.Clamp(start.Settings.WorkplaceAttendancePercent/100,0,1);
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            Levels mass=default,premium=default;
            for (int j=0;j<n;j++)
            {
                if (jobs[j].Total<=0) continue;
                var c=commute(h,j);
                if (c.Eligibility!=WorkEligibility.Feasible) continue;
                var requirements=start.Parcels[j].Qualifications!;
                double weight=Market.BusinessWeight(c)*(start.Parcels[j].Parking?.JobShare ?? 1);
                mass+=requirements.Required*(weight*jobs[j].Total);
                premium+=requirements.Office*(weight*jobs[j].Office*(officePay[j]-1));
            }
            for (int t=0;t<Levels.Count;t++)
                Typical[h,t]=QualificationPlan.Pay[t]*(mass[t]>0 ? 1+premium[t]/mass[t] : 1);
        }
    }

    internal double Net(double wage,double seconds) =>
        wage-ResidentialValue.TimeCost(seconds,wage,_attendance);

    internal static double Willing(double net,double typical) =>
        Math.Clamp((net/typical-P.Labour.ReservationFloor)/(1-P.Labour.ReservationFloor),0,1);

    // Per matching round. Within each skill, willing workers form nested
    // intervals. Take the least selective first, so later tiers cannot draw
    // the same people again. No additional home x workplace x skill matrix.
    internal sealed class Pool(ReservationWages reference,TrafficParcel[] parcels,double[] available,double[,] hired)
    {
        private readonly double[,] _best=new double[available.Length,Levels.Count];
        internal readonly double[,] Supply=new double[available.Length,Levels.Count];
        internal readonly double[,] Taken=new double[available.Length,Levels.Count];
        internal readonly double[,] Earnings=new double[available.Length,Levels.Count];
        private readonly double[] _minimum=new double[available.Length];

        private double Stock(int h,int t) => available[h]*parcels[h].Qualifications!.Workers[t];
        private double Remaining(int h,int t,double net) =>
            Math.Max(0,Stock(h,t)*Willing(net,reference.Typical[h,t])-hired[h,t]-Taken[h,t]);

        internal double[] Applicants(int level,double[] workers,double[] capacity,Func<int,int,bool> eligible,
            Func<int,int,double> net,Func<int,double> gross,CancellationToken token)
        {
            Array.Clear(Taken);
            Array.Clear(Earnings);
            Array.Clear(Supply);
            var applicants=new double[workers.Length];
            // Only the maximum net wage is used here. Travel costs are
            // nonnegative for eligible trips, so no remaining opening can
            // improve that maximum once its gross pay falls below it.
            // This order never determines bidding or acceptance order.
            var ranked=Enumerable.Range(0,capacity.Length).Where(k=>capacity[k]>0)
                .Select(k=>(Slot:k,Gross:gross(k))).OrderByDescending(p=>p.Gross).ToArray();
            for (int h=0;h<workers.Length;h++)
            {
                token.ThrowIfCancellationRequested();
                _minimum[h]=double.PositiveInfinity;
                if (workers[h]<=0) continue;
                double best=double.NegativeInfinity;
                foreach (var (k,upper) in ranked)
                {
                    if (best>=upper) break;
                    if (eligible(h,k)) best=Math.Max(best,net(h,k));
                }
                if (!double.IsFinite(best)) continue;
                for (int t=level;t<Levels.Count;t++)
                {
                    _best[h,t]=Math.Max(_best[h,t],best);
                    double count=Supply[h,t]=Remaining(h,t,best);
                    if (count<=0) continue;
                    applicants[h]+=count;
                    double quantile=hired[h,t]/Stock(h,t);
                    _minimum[h]=Math.Min(_minimum[h],reference.Typical[h,t]*
                        (P.Labour.ReservationFloor+(1-P.Labour.ReservationFloor)*quantile));
                }
            }
            return applicants;
        }

        internal double WillingCount(int h,int level,double net)
        {
            double count=0;
            for (int t=level;t<Levels.Count;t++)
                if (Supply[h,t]>0) count+=Remaining(h,t,net);
            return count;
        }

        internal bool CanApply(int h,double net) => net>_minimum[h];

        internal double Outside(int h)
        {
            double count=0;
            for (int t=0;t<Levels.Count;t++)
                if (_best[h,t]>0) count+=Stock(h,t)*(1-Willing(_best[h,t],reference.Typical[h,t]));
            return count;
        }

        // Even a single attractive vacancy must not make all other jobs
        // acceptable. Match cheaper offers first against the nested pools.
        internal void Accept(int level,TrafficDemand.Allocation a,Func<int,int,double> net,
            Func<int,double> gross,Func<int,JobSlot> slot,ChoiceLedger? choices,
            FractionalHiring hiring,CancellationToken token)
        {
            var values=new double[a.Vacant.Length];
            var order=new int[a.Vacant.Length];
            Span<double> left=stackalloc double[Levels.Count];
            for (int h=0;h<a.Assigned.Length;h++)
            {
                token.ThrowIfCancellationRequested();
                var row=a.ByOrigin[h];
                for (int i=0;i<row.Length;i++)
                {
                    values[i]=net(h,row[i].Destination);
                    order[i]=i;
                }
                // Compare one scalar per offer. Restore the original row
                // order within equal wages before consuming willing pools.
                Array.Sort(values,order,0,row.Length);
                for (int i=0;i<row.Length;)
                {
                    int first=i++;
                    while (i<row.Length && values[i].Equals(values[first])) i++;
                    if (i-first>1) Array.Sort(order,first,i-first);
                }
                bool trimmed=false;
                for (int i=0;i<row.Length;i++)
                {
                    double value=values[i];
                    int index=order[i];
                    var (k,w)=row[index];
                    double pool=0;
                    for (int t=level;t<Levels.Count;t++) pool+=left[t]=Remaining(h,t,value);
                    double grant=Math.Min(w,pool);
                    if (grant<w)
                    {
                        row[index]=(k,grant);
                        a.Assigned[h]-=w-grant;
                        a.Vacant[k]+=w-grant;
                        // Willing to work elsewhere, but no second auction here.
                        a.Residual[h]+=w-grant;
                        trimmed=true;
                    }
                    if (grant<=0) continue;
                    double wage=gross(k);
                    for (int t=level;t<Levels.Count;t++)
                    {
                        double share=grant*(left[t]/pool);
                        Taken[h,t]+=share;
                        Earnings[h,t]+=share*wage;
                        if (choices!=null && share>choices.Current[h,t].Workers)
                            choices.Current[h,t]=new(slot(k),share);
                    }
                }
                if (!trimmed) continue;
                hiring.Reconcile(h,row);
                a.ByOrigin[h]=row.Where(p=>p.Workers>0).ToArray();
            }
        }
    }
}
