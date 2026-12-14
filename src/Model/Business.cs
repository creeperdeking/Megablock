using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Potential markets before competition. Labour is grouped by actual worker skill.
/// Business size is measured in filled positions, including part positions.</summary>
public sealed record BusinessAccess(Levels Labour, double EffectiveLabour, double Customers,
    double Businesses, double Offices, double UnknownLabour, double UnknownVisits);

public readonly record struct BusinessWait(JobSites Unsupported, JobSites Idle)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public JobSites Loss { get; init; }
}

// Transfers are subsets of gross openings and closures. LossCuts includes
// overlap with the existing staffing and sales rule, counted only once.
public sealed record BusinessDecisions(JobSites LossCuts,JobSites AdditionalCuts,JobSites MovedOut,JobSites MovedIn,
    double? OfficeForecast=null,double? RetailForecast=null)
{
    public JobSites WithStaff { get; init; }
}

public sealed record BusinessChange(BusinessAccess Access, JobSites Unsupported, JobSites Closed,
    JobSites Vacant, JobSites Removed, BusinessWait Next, double RetailPositions, double ContestedVisits,
    bool LabourAssessed, bool SalesAssessed)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public BusinessDecisions? Decisions { get; init; }
    public SpaceQuote? OfficeRent { get; init; }
    public SpaceQuote? RetailRent { get; init; }
}

public sealed record BusinessTotal(double AtRisk,double Closed,double Vacant,double Removed,
    double ContestedVisits,double RetailPositions,double RetailStaff,double Visits,double Capacity)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public BusinessDecisions? Decisions { get; init; }
    public SpaceSummary? OfficeRent { get; init; }
    public SpaceSummary? RetailRent { get; init; }
}

public sealed partial class DevelopmentPlan
{
    // One pass over existing cost rows after the final hiring decision. No new
    // searches, destination-by-time arrays or per-round market calculations.
    private static void MeasureAccess(Site[] sites,WorkAccess plan,CancellationToken token)
    {
        var economy=plan.Economy!;
        double work=plan.Settings.TauWorkSeconds>0 ? plan.Settings.TauWorkSeconds : P.Traffic.TauWorkSeconds;
        double shop=plan.Settings.TauShopSeconds>0 ? plan.Settings.TauShopSeconds : P.Traffic.TauShopSeconds;
        for (int h=0;h<sites.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var origin=plan.Parcels[h];
            var labour=sites[h].Workers*(origin.Parking?.WorkerShare ?? 1);
            double visits=economy[h].VisitsRequested*(origin.Parking?.CustomerShare ?? 1);
            for (int j=0;j<sites.Length;j++)
            {
                var site=sites[j];
                var cost=plan.Cost(h,j);
                if (cost.Eligibility==WorkEligibility.Feasible)
                {
                    var available=labour*(plan.Parcels[j].Parking?.JobShare ?? 1);
                    site.LabourPool+=available;
                    site.EffectiveLabour+=available.Total*Math.Exp(-.5*cost.Total/work);
                }
                else if (cost.Eligibility is WorkEligibility.NotMeasured or WorkEligibility.Uncertain)
                    site.UnknownLabour+=labour.Total;

                // Meetings follow the existing office decay, without the work budget.
                if (cost.Eligibility is WorkEligibility.Feasible or WorkEligibility.OverBudget)
                {
                    double weight=Market.BusinessWeight(cost);
                    sites[h].Businesses+=weight*Math.Max(0,plan.Jobs[j]-plan.Limited.Vacant[j]);
                    sites[h].Offices+=weight*economy[j].OfficeFilled;
                }
                if (visits<=0) continue;
                double time=plan.ShopTime(h,j);
                if (time>=0 && double.IsFinite(time)) site.Customers+=visits*Math.Exp(-.5*time/shop);
                else if (!double.IsPositiveInfinity(time)) site.UnknownVisits+=visits;
            }
        }
    }

    // Estimate the market a proposed shop could win. Each visit can back
    // at most one expansion. The current turn's actual allocation stays frozen.
    private static void RetailDemand(Site[] sites,WorkAccess plan,CancellationToken token,ParkingSupply[]? design)
    {
        var economy=plan.Economy!;
        var shops=plan.Shops!;
        double tau=plan.Settings.TauShopSeconds>0 ? plan.Settings.TauShopSeconds : P.Traffic.TauShopSeconds;
        var benefit=economy.Select(e=>Market.ShopBenefit(e.BasketPrice,e.Variety,tau)).ToArray();
        var candidates=Enumerable.Range(0,sites.Length).Where(j=>sites[j].Release.Commercial>Epsilon &&
            sites[j].Stock.ActiveJobs.Commercial<=economy[j].RetailFilled+Epsilon &&
            plan.Parcels[j].Parking?.JobShare!=0).ToArray();
        var best=new List<Option>(Candidates+1);
        var room=new double[sites.Length];
        var settings=plan.Settings;
        double visitor=TrafficDemand.Vehicles(1,100,settings.ShoppingCarModePercent,
            settings.ShoppingOccupantsPerVehicle)*ParkingPlan.PeakVisits(settings);
        double worker=TrafficDemand.Vehicles(1,settings.WorkplaceAttendancePercent,
            settings.WorkCarModePercent,settings.WorkOccupantsPerVehicle);
        foreach (int j in candidates)
        {
            double limit=plan.Parcels[j].Parking?.VisitLimit ?? double.PositiveInfinity;
            // Construction can bring new spaces. Never assume an empty site
            // has unlimited parking. The live allocation still waits until next turn.
            if (design!=null && visitor>0 && double.IsFinite(limit))
            {
                var stock=sites[j].Stock;
                double extra=sites[j].Release.Commercial;
                double idle=stock.BuiltJobs.Commercial-stock.ActiveJobs.Commercial;
                double perJob=(design[j].Jobs.Commercial+design[j].CommercialFloor)*stock.EmploymentDensity/stock.ZonedJobs.Commercial;
                double free=(limit-stock.ActiveJobs.Commercial*plan.RetailRate)*visitor;
                double cost=worker+plan.RetailRate*visitor;
                // Piecewise linear bound. Idle space brings no additional parking.
                if (free+perJob*Math.Max(0,extra-idle)<cost*extra)
                {
                    extra=Math.Max(0,free/cost);
                    if (extra>idle && perJob<cost)
                        extra=idle+(free-cost*idle)/(cost-perJob);
                }
                limit=(stock.ActiveJobs.Commercial+extra)*plan.RetailRate;
            }
            room[j]=Math.Max(0,Math.Min(limit,(sites[j].Release.Commercial+
                sites[j].Stock.ActiveJobs.Commercial)*plan.RetailRate)-economy[j].Customers);
        }

        for (int h=0;h<sites.Length && candidates.Length>0;h++)
        {
            token.ThrowIfCancellationRequested();
            var home=economy[h];
            double eligible=home.VisitsRequested*(plan.Parcels[h].Parking?.CustomerShare ?? 1);
            if (eligible<=Epsilon) continue;
            best.Clear();
            foreach (int j in candidates)
            {
                if (room[j]<=Epsilon) continue;
                double time=plan.ShopTime(h,j);
                if (time>=0 && double.IsFinite(time)) Insert(best,new(h,j,.5*time-benefit[j]));
            }
            if (best.Count==0) continue;
            double unmet=Math.Max(0,eligible-home.VisitsServed-home.Unresolved);
            foreach (var o in best)
            {
                double take=Math.Min(unmet,room[o.Job]);
                room[o.Job]-=take;
                sites[o.Job].ExtraVisits+=take;
                unmet-=take;
                if (unmet<=Epsilon) break;
            }
            foreach (var (old,count) in shops.ByOrigin[h])
            {
                double previous=.5*plan.ShopTime(h,old)-benefit[old];
                double allocated=0;
                foreach (var o in best)
                {
                    if (o.Seconds>=previous || !double.IsFinite(previous)) break;
                    if (room[o.Job]<=Epsilon) continue;
                    // Reuse the shopping choice scale. Only the improvement over
                    // the incumbent can attract a share of already served visits.
                    double willing=count*(1-Math.Exp((o.Seconds-previous)/tau));
                    if (willing<=allocated) break;
                    double take=Math.Min(willing-allocated,room[o.Job]);
                    room[o.Job]-=take;
                    sites[o.Job].ExtraVisits+=take;
                    sites[o.Job].Contested+=take;
                    allocated+=take;
                }
            }
        }
        foreach (var s in sites) s.Release=s.Release with { Commercial=0 };
        foreach (int j in candidates)
        {
            var s=sites[j];
            double needed=(economy[j].Customers+s.ExtraVisits)/plan.RetailRate-s.Stock.ActiveJobs.Commercial;
            s.Release=s.Release with { Commercial=Math.Max(0,needed) };
        }
    }

    // Hiring distinguishes office and retail staff. Other ordinary hires are
    // pooled, so distribute those proportionally over the remaining sectors.
    private static JobSites Unsupported(Site s, BlockEconomy e,double filled,bool labourKnown,bool salesKnown)
    {
        var active=s.Stock.ActiveJobs;
        var other=active with { Office=0,Commercial=0 };
        double unfilledOther=Math.Max(0,other.Total-Math.Max(0,filled-e.OfficeFilled-e.RetailFilled));
        double unfilledRetail=Math.Max(0,active.Commercial-e.RetailFilled);
        double unfilled=unfilledOther+unfilledRetail;
        double share=labourKnown && unfilled>Epsilon ? Math.Clamp(1-s.OrdinaryClaims/unfilled,0,1) : 0;
        double office=labourKnown ? Math.Max(0,active.Office-e.OfficeFilled-s.OfficeClaims) : 0;
        double retail=unfilledRetail*share;
        if (salesKnown) retail=Math.Max(retail,active.Commercial-e.Customers/Market.SustainableVisits);
        var result=other.Scale(other.Total>0 ? share*unfilledOther/other.Total : 0) with
            { Office=office, Commercial=retail };
        return result.Within(active);
    }

    private static BusinessChange ReviewBusiness(Site s,BlockEconomy e,double filled,JobSites openings)
    {
        var stock=s.Stock;
        var report=s.Report!;
        var unsupported=Unsupported(s,e,filled,report.LabourAssessed,report.SalesAssessed);
        var closed=unsupported.Within(stock.BusinessWait.Unsupported);
        var loss=default(JobSites);
        var decisions=report.Decisions;
        if (decisions!=null)
        {
            // Remove the overlapping slice first. An independent staffing or
            // sales failure still retires its own persistent surplus.
            var extra=decisions.LossCuts-decisions.LossCuts.Within(closed);
            closed+=extra;
            decisions=decisions with { AdditionalCuts=extra,MovedIn=s.MovedIn,MovedOut=s.MovedOut,WithStaff=s.WithStaff };
            loss=Losses(report);
            loss-=closed.Within(loss);
        }
        // Only premises already vacant on opening day can age this turn.
        // Reoccupation uses vacant capacity in the same sector before construction.
        var idle=(stock.BuiltJobs-stock.ActiveJobs-openings).Within(stock.BuiltJobs);
        var removed=idle.Within(stock.BusinessWait.Idle);
        var next=new BusinessWait(unsupported-closed.Within(unsupported),idle-removed) { Loss=loss };
        var vacant=(stock.BuiltJobs-stock.ActiveJobs+closed-openings).Within(stock.BuiltJobs)-removed;
        return report with { Unsupported=unsupported,Closed=closed,Vacant=vacant,Removed=removed,Next=next,
            ContestedVisits=s.Contested,Decisions=decisions };
    }
}
