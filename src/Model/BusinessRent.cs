using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

internal struct SectorPay
{
    internal double Office, Retail;
}

/// <summary>One working day in medium base wages. Value added and payroll are
/// block totals. Ask and operating margin are per active job space.</summary>
public sealed record SpaceQuote(double Ask, double Positions, double ValueAdded, double Payroll)
{
    [JsonIgnore] public double? Margin => Positions>0 ? (ValueAdded-Payroll)/Positions-Ask : null;
}

public sealed record SpaceSummary(double Positions, double MeanAsk, double MeanMargin, double LossPositions)
{
    internal static SpaceSummary? For(IEnumerable<SpaceQuote?> quotes)
    {
        double spaces=0,rent=0,surplus=0,loss=0;
        foreach (var q in quotes)
        {
            if (q?.Margin is not double margin) continue;
            spaces+=q.Positions;
            rent+=q.Ask*q.Positions;
            surplus+=margin*q.Positions;
            if (margin<0) loss+=q.Positions;
        }
        return spaces>0 ? new(spaces,rent/spaces,surplus/spaces,loss) : null;
    }
}

// Quote the opening inventory after matching and sales,
// without including construction, closures or prospective customers.
internal static class BusinessRent
{
    internal const double ReferenceAsk=P.Businesses.ReferenceAsk;
    // The payroll mix in established Uniform zoning shops costs about .85
    // medium wages per employee. Price each visit independently of actual
    // hiring so a site cannot raise its contribution by paying higher wages.
    private const double ReferenceRetailPay=P.Businesses.ReferenceRetailPay;
    private const double RetailContribution=(ReferenceRetailPay+ReferenceAsk)/Market.SustainableVisits;
    private const double OfficeOutput=P.Businesses.OfficeOutput;
    // Rent pressure should still vary between large catchments, where
    // productivity and variety have already captured most scale benefits.
    private const double LabourScale=P.Businesses.LabourScale, OfficeScale=P.Businesses.OfficeScale, CustomerScale=P.Businesses.CustomerScale;

    private static double Access(double quantity,double scale) => quantity/(quantity+scale);

    private static double Ask(double access,double use,SpaceQuote? prior)
    {
        // At reference access and normal use the target equals ReferenceAsk.
        // An unbuilt site has no vacancy observation. Half the change in
        // asking rent is reflected per committed turn after the first quote.
        double target=ReferenceAsk*(.5+2*access*access)*(.5+.5*use);
        return prior?.Ask is >0 and <double.PositiveInfinity ? (prior.Ask+target)*.5 : target;
    }

    // Incremental surplus at full staffing, using the proposed sector's
    // requirements. RetailDemand separately reserves two visits per opening.
    internal static double Forecast(bool office,Levels required,BlockEconomy economy,double ask)
    {
        double wage=0;
        for (int q=0;q<Levels.Count;q++) wage+=QualificationPlan.Pay[q]*required[q];
        return office ? (OfficeOutput*economy.Productivity-economy.OfficePay)*wage-ask
            : Market.VisitsPerEmployee*RetailContribution-wage-ask;
    }

    internal static BusinessChange Report(BusinessChange change,BlockStock stock,BlockEconomy economy,SectorPay pay)
    {
        var access=change.Access;
        var prior=stock.Last?.Growth?.Business;
        var built=stock.BuiltJobs;
        var active=stock.ActiveJobs;
        SpaceQuote? office=null,retail=null;
        if (change.LabourAssessed)
        {
            double location=.5*(Access(access.EffectiveLabour,LabourScale)+Access(access.Offices,OfficeScale));
            double use=built.Office>0 ? economy.OfficeFilled/(built.Office*(1-DevelopmentPlan.NormalVacancy)) : 1;
            // Undo the local pay premium to value the actual qualification mix
            // at base rates, then apply the output multiplier once.
            double output=OfficeOutput*economy.Productivity*pay.Office/economy.OfficePay;
            office=new(Ask(location,use,prior?.OfficeRent),active.Office,output,pay.Office);
        }
        if (change.SalesAssessed && change.LabourAssessed)
        {
            double location=Access(access.Customers,CustomerScale);
            double use=built.Commercial>0 ? economy.Customers/(built.Commercial*Market.SustainableVisits) : 1;
            retail=new(Ask(location,use,prior?.RetailRent),active.Commercial,
                economy.Customers*RetailContribution,pay.Retail);
        }
        return change with { OfficeRent=office,RetailRent=retail };
    }
}
