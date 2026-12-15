using P = Megablock.SimulationParameters;
namespace Megablock;

public sealed partial class DevelopmentPlan
{
    private const double LossCutRate=P.Businesses.LossCutRate;

    private static JobSites Losses(BusinessChange report) => new(
        report.OfficeRent is { Margin: <0 } office ? office.Positions : 0,
        report.RetailRent is { Margin: <0 } retail ? retail.Positions : 0,0,0,0);

    // Price the frozen assignment just once. A missing quote cannot justify
    // either a profitable proposal or a second observation of a loss.
    private static void QuoteBusinesses(Site[] sites,WorkAccess plan,int year,bool decisions)
    {
        bool labourKnown=plan.Limited.Residual.Sum()<=P.Solver.FlowResidual;
        bool salesKnown=plan.Economy!.Sum(e=>e.Unresolved)<=P.Solver.FlowResidual;
        for (int j=0;j<sites.Length;j++)
        {
            var s=sites[j];
            var stock=s.Stock;
            var e=plan.Economy![j];
            var access=new BusinessAccess(s.LabourPool,s.EffectiveLabour,s.Customers,s.Businesses,s.Offices,
                s.UnknownLabour,s.UnknownVisits);
            var report=new BusinessChange(access,default,default,default,default,default,stock.ActiveJobs.Commercial,
                0,labourKnown && s.UnknownLabour<=Epsilon,salesKnown && s.UnknownVisits<=Epsilon);
            report=BusinessRent.Report(report,stock,e,plan.WorkplacePay![j]);
            if (decisions)
            {
                var loss=Losses(report);
                var cuts=loss.Scale(LossCutRate).Within(stock.BusinessWait.Loss);
                var profile=QualificationPlan.For(stock,year,stock.Population,plan.Settings.EmployedResidentPercent);
                double? office=report.OfficeRent is { } o ? BusinessRent.Forecast(true,profile.Office,e,o.Ask) : null;
                double? retail=report.RetailRent is { } r ? BusinessRent.Forecast(false,profile.Retail,e,r.Ask) : null;
                report=report with { Decisions=new(cuts,default,default,default,office,retail) };
                // Screen before allocating scarce labour, visits or arrivals.
                // A vacant site has no realised margin and may still open.
                if (!(office>0) || report.OfficeRent!.Margin<=0) s.Release=s.Release with { Office=0 };
                if (!(retail>0) || report.RetailRent!.Margin<=0) s.Release=s.Release with { Commercial=0 };
            }
            s.Report=report;
        }
    }

    private static bool Connected(WorkAccess plan,int from,int to) => from!=to &&
        plan.Cost(from,to).Eligibility is WorkEligibility.Feasible or WorkEligibility.OverBudget;

    // First try to carry staff to profitable locations. Only a recorded
    // incumbent can support this extra opening. Later, firms recruiting
    // locally can take over supported proposals from the ordinary passes.
    private static void MoveBusinesses(Site[] sites,WorkAccess plan,int year,bool retain,CancellationToken token)
    {
        foreach (bool office in new[]{true,false})
        {
            double Count(JobSites j)=>office ? j.Office : j.Commercial;
            JobSites Units(double n)=>office ? new(n,0,0,0,0) : new(0,n,0,0,0);
            double Forecast(Site s)=>(office ? s.Report!.Decisions!.OfficeForecast : s.Report!.Decisions!.RetailForecast)!.Value;
            double Remaining(Site s)=>Count(s.Report!.Decisions!.LossCuts-s.MovedOut);
            double Room(Site s)=>Count(retain ? s.Release : s.Openings-s.MovedIn);
            var targets=Enumerable.Range(0,sites.Length).Where(j=>Room(sites[j])>Epsilon)
                .OrderByDescending(j=>Forecast(sites[j])).ToArray();
            if (targets.Length==0) continue;
            if (retain)
            {
                // Use the largest known assignment per skill. Exclude movers
                // and job switches conservatively. Never reuse an unemployed
                // worker or count ordinary non-retail staff as shopkeepers.
                var capacity=new double[sites.Length][];
                foreach (int j in targets)
                {
                    var stock=sites[j].Stock;
                    var mix=QualificationPlan.For(stock,year,stock.Population,plan.Settings.EmployedResidentPercent);
                    var required=office ? mix.Office : mix.Retail;
                    var tiers=capacity[j]=new double[Levels.Count];
                    for (int q=0;q<Levels.Count;q++) tiers[q]=Room(sites[j])*required[q];
                }
                var displaced=new double[sites.Length];
                for (int i=0;i<sites.Length;i++)
                {
                    var e=plan.Economy![i];
                    double filled=office ? e.OfficeFilled : e.RetailFilled;
                    displaced[i]=Math.Max(0,Remaining(sites[i])+filled-Count(sites[i].Stock.ActiveJobs));
                }
                for (int h=0;h<sites.Length;h++)
                {
                    token.ThrowIfCancellationRequested();
                    if (plan.Parcels[h].Parking?.WorkerShare==0) continue;
                    for (int t=0;t<Levels.Count;t++)
                    {
                        var contract=plan.Choices!.Current[h,t];
                        int i=contract.Job.Site;
                        if (contract.Job.Office!=office || displaced[i]<=Epsilon || contract.Workers<=Epsilon) continue;
                        var jobs=sites[i].Stock.ActiveJobs;
                        double fraction=office ? 1 : jobs.Commercial/(jobs.Total-jobs.Office);
                        double staff=(contract.Workers-sites[h].OutgoingWorkers[t]-sites[h].Decisions.Changes)*fraction;
                        if (!(staff>Epsilon)) continue;
                        foreach (int j in targets)
                        {
                            if (staff<=Epsilon || displaced[i]<=Epsilon) break;
                            if (Room(sites[j])<=Epsilon || !Connected(plan,i,j) || plan.Parcels[j].Parking?.JobShare==0 ||
                                plan.Cost(h,j).Eligibility!=WorkEligibility.Feasible) continue;
                            for (int q=t;q>=0;q--)
                            {
                                double take=Math.Min(Math.Min(staff,displaced[i]),capacity[j][q]);
                                if (take<=Epsilon) continue;
                                capacity[j][q]-=take;
                                // Debit the exact tier before the remaining
                                // slots are offered to locals and newcomers.
                                var dest=sites[j];
                                if (take>dest.Planned[q]+Epsilon)
                                    throw new InvalidOperationException("Transfer exceeds planned qualifications.");
                                dest.Planned[q]=Math.Max(0,dest.Planned[q]-take);
                                displaced[i]-=take;
                                staff-=take;
                                dest.Release=(dest.Release-Units(take)).Within(dest.Stock.ZonedJobs);
                                sites[i].MovedOut+=Units(take);
                                dest.MovedIn+=Units(take);
                                dest.WithStaff+=Units(take);
                            }
                        }
                    }
                }
            }
            else
            {
                // Pair the remaining outgoing stock once with actual proposals
                // in the same sector. These openings already have labour.
                for (int i=0;i<sites.Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (Remaining(sites[i])<=Epsilon) continue;
                    foreach (int j in targets)
                    {
                        double take=Math.Min(Remaining(sites[i]),Room(sites[j]));
                        if (take<=Epsilon || !Connected(plan,i,j)) continue;
                        sites[i].MovedOut+=Units(take);
                        sites[j].MovedIn+=Units(take);
                        if (Remaining(sites[i])<=Epsilon) break;
                    }
                }
            }
        }
    }

    private static BusinessDecisions? SummarizeDecisions(BlockGrowth[] changes)
    {
        JobSites cuts=default,extra=default,sent=default,received=default,staffed=default;
        foreach (var c in changes)
        {
            if (c.Business?.Decisions is not { } d) return null;
            if (d.MovedIn.Total>c.Openings+1e-7 || d.MovedOut.Total>d.LossCuts.Total+1e-7 ||
                d.LossCuts.Total>c.Business.Closed.Total+1e-7)
                throw new InvalidOperationException("Business moves exceed position changes.");
            cuts+=d.LossCuts;
            extra+=d.AdditionalCuts;
            sent+=d.MovedOut;
            received+=d.MovedIn;
            staffed+=d.WithStaff;
        }
        if (Math.Abs(sent.Office-received.Office)>1e-6 || Math.Abs(sent.Commercial-received.Commercial)>1e-6)
            throw new InvalidOperationException("Business transfers do not balance.");
        return new(cuts,extra,sent,received) { WithStaff=staffed };
    }
}
