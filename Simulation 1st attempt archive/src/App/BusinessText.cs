namespace Megablock;

internal static class BusinessText
{
    private static bool Office(AccessLayer layer) => layer is AccessLayer.OfficeRent or AccessLayer.OfficeMargin;
    private static bool Prices(AccessLayer layer) => layer is >= AccessLayer.OfficeRent and <= AccessLayer.RetailMargin;
    private static string Sector(AccessLayer layer) => Office(layer) ? "Office" : "Retail";
    private static string Signed(double value) => value.ToString("+0.000;−0.000;0.000");

    internal static double Value(AccessLayer layer,WorkAccess plan,int i,BlockGrowth? change)
    {
        if (change?.Business is not { } b) return double.NaN;
        var e=plan.Economy![i];
        double jobs=plan.Jobs[i];
        return layer switch
        {
            AccessLayer.Labour => b.Access.EffectiveLabour,
            AccessLayer.Customers => b.Access.Customers,
            AccessLayer.Businesses => b.Access.Businesses,
            AccessLayer.RetailUse when e.VisitCapacity>0 => 100*e.Customers/e.VisitCapacity,
            AccessLayer.Viability when jobs>0 && b.LabourAssessed && (b.RetailPositions==0 || b.SalesAssessed) =>
                100*Math.Clamp(1-b.Unsupported.Total/jobs,0,1),
            AccessLayer.Idle when change.EndJobs+b.Vacant.Total>0 => b.Vacant.Total,
            AccessLayer.OfficeRent => b.OfficeRent?.Ask ?? double.NaN,
            AccessLayer.RetailRent => b.RetailRent?.Ask ?? double.NaN,
            AccessLayer.OfficeMargin => b.OfficeRent?.Margin ?? double.NaN,
            AccessLayer.RetailMargin => b.RetailRent?.Margin ?? double.NaN,
            _ => double.NaN
        };
    }

    internal static string City(BusinessTotal b,AccessLayer layer)
    {
        if (Prices(layer))
        {
            var market=Office(layer) ? b.OfficeRent : b.RetailRent;
            string summary=market==null ? "No active positions with a complete estimate." :
                $"Mean rent   {market.MeanAsk:N3}    ·    Mean margin   {Signed(market.MeanMargin)}\n"+
                $"{market.LossPositions:N0} of {market.Positions:N0} positions in loss-making blocks";
            return $"{Sector(layer)}   ·   Daily wage units per active job space\n{summary}\n"+
                (b.Decisions is { } d ? Actions(d,layer,true) : "Rents were diagnostic for this estimate.");
        }
        string use=b.Capacity>0 ? $"{b.Visits/b.Capacity:P1}" : "—";
        string rate=b.RetailStaff>0 ? $"{b.Visits/b.RetailStaff:N2}" : "—";
        return $"Retail   ·   {b.Visits:N0} visits   ·   {use} of capacity\n"+
            $"{b.RetailStaff:N0} staff   ·   {rate} visits per employee\n"+
            $"Positions   ·   {b.AtRisk:N1} at risk   ·   {b.Closed:N1} closed\n"+
            $"Workspaces   ·   {b.Vacant:N1} idle   ·   {b.Removed:N1} removed";
    }

    private static string Actions(BusinessDecisions d,AccessLayer layer,bool city)
    {
        double Count(JobSites jobs)=>Office(layer) ? jobs.Office : jobs.Commercial;
        double cuts=Count(d.LossCuts),moved=Count(d.MovedOut);
        if (city)
            return $"After repeated losses   ·   {moved:N1} relocated   ·   {cuts-moved:N1} closed";
        var forecast=Office(layer) ? d.OfficeForecast : d.RetailForecast;
        string text=forecast is double margin ? $"Potential margin at full use   {Signed(margin)}" : "Potential margin unknown";
        return text+$"\n{Count(d.MovedIn):N1} moved in   ·   {moved:N1} moved out   ·   {cuts-moved:N1} closed after losses";
    }

    internal static string Hover(int i,BlockGrowth c,AccessLayer layer)
    {
        var b=c.Business!;
        if (Prices(layer))
        {
            var q=Office(layer) ? b.OfficeRent : b.RetailRent;
            string title=$"Block {i}   ·   {Sector(layer)}";
            if (q==null) return title+"   ·   Incomplete estimate";
            string margin=q.Margin is double m ? $"Margin   {Signed(m)}" : "No active positions";
            return $"{title} rent   {q.Ask:N3}   ·   {margin}";
        }
        return $"Block {i}   ·   {b.Access.EffectiveLabour:N0} effective workers   ·   {b.Access.Customers:N0} potential visits\n"+
            $"{b.Access.Businesses:N0} nearby filled positions   ·   {b.Next.Unsupported.Total:N1} at risk here";
    }

    internal static string Block(int i,WorkAccess plan,BlockGrowth c,AccessLayer layer)
    {
        var b=c.Business!;
        var a=b.Access;
        var e=plan.Economy![i];
        if (Prices(layer))
        {
            var q=Office(layer) ? b.OfficeRent : b.RetailRent;
            string access=Office(layer)
                ? $"{a.EffectiveLabour:N0} effective workers   ·   {a.Offices:N0} nearby office staff"
                : $"{a.Customers:N0} potential visits   ·   {e.Customers:N0} served here";
            string detail=Hover(i,c,layer)+"\n"+access;
            if (q?.Margin!=null)
                detail+=$"\n{q.Positions:N1} active positions before development\n"+
                    $"Value added   {q.ValueAdded/q.Positions:N3}   ·   Payroll   {q.Payroll/q.Positions:N3} per space";
            if (b.Decisions is { } d) detail+="\n"+Actions(d,layer,false);
            return detail;
        }
        var w=a.Labour;
        string text=$"Block {i}   ·   {w.Total:N0} workers within 90 min\n"+
            $"Unskilled {w.Unskilled:N0}   ·   Low {w.Low:N0}   ·   Medium {w.Medium:N0}\n"+
            $"High {w.High:N0}   ·   Very high {w.VeryHigh:N0}\n"+
            $"Time-weighted   ·   {a.EffectiveLabour:N0} workers   ·   {a.Customers:N0} visits\n"+
            $"{a.Businesses:N0} nearby filled jobs   ·   {a.Offices:N0} in offices";
        if (plan.Jobs[i]>0)
            text+=$"\nHiring   ·   {plan.Jobs[i]-plan.Limited.Vacant[i]:N1} of {plan.Jobs[i]:N1} positions filled";
        if (b.RetailPositions>0)
            text+=$"\nRetail   ·   {e.RetailFilled:N1} of {b.RetailPositions:N1} staffed\n"+
                $"{e.Customers:N1} visits   ·   {b.RetailPositions*Market.SustainableVisits:N1} needed to sustain all positions";
        if (b.ContestedVisits>1e-7) text+=$"\n{b.ContestedVisits:N1} visits could switch to a better local offer";
        if (c.EndJobs+b.Vacant.Total+b.Removed.Total>0)
            text+=$"\nPositions   ·   {c.Openings:N1} opened   ·   {b.Closed.Total:N1} closed\n"+
                $"{b.Next.Unsupported.Total:N1} at risk   ·   {b.Vacant.Total:N1} idle spaces   ·   {b.Removed.Total:N1} removed";
        if (!b.LabourAssessed || !b.SalesAssessed) text+="\nIncomplete estimates. Affected closures were deferred.";
        if (b.Next.Unsupported.Total>1e-7)
        {
            var risk=b.Next.Unsupported;
            text+=$"\nAt risk   ·   {risk.Office:N1} office   ·   {risk.Commercial:N1} retail   ·   {risk.Total-risk.Office-risk.Commercial:N1} other";
        }
        return text;
    }
}
