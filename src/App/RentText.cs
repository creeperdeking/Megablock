namespace Megablock;

internal static class RentText
{
    internal static double? Rate(RentReport? rents,HomeSize? size) => size switch
    {
        HomeSize.Compact => rents?.Compact?.Ask,
        HomeSize.Standard => rents?.Standard?.Ask,
        HomeSize.Family => rents?.Family?.Ask,
        _ => rents?.MeanAsk
    };

    private static string Missing(int index,CensusReport? report)
    {
        string reason = report switch
        {
            { Housing.Built: 0 } => "No built homes",
            { Housing.BuiltBySize: null } => "Unknown dwelling sizes",
            { Income.Budget: null } => "No household budgets",
            _ => "No rent estimate"
        };
        return $"Block {index}   ·   {reason}";
    }

    internal static string Describe(AccessLayer layer,int i,CensusReport? report,HomeSize? size)
    {
        if (report?.Rents is not { } r) return Missing(i,report);
        string block = $"Block {i}   ·   ";
        if (layer==AccessLayer.AskingRent)
            return Rate(r,size) is double price
                ? block + $"{size?.ToString() ?? "Mean"} rent {100*price:N1}\n{r.Fit:N1} of {r.Demand:N1} housing groups could fit within budget"
                : block + $"No {size} homes built";
        if (r.Demand==0) return block + "No local housing groups";
        if (layer==AccessLayer.PricedOut)
            return r.Comparable>1e-8
                ? block + $"{r.PricedOut.Total:N1} of {r.Comparable:N1} priced out\n{r.NoType:N1} have no suitable size locally"
                : block + "No suitable sizes built";
        return block + $"{r.Fit:N1} of {r.Demand:N1} could fit ({r.Fit/r.Demand:P1})\n{r.ExtraGap:N1} additional homes out of reach at these rents";
    }

    internal static string City(CensusReport?[] reports,bool settled)
    {
        var city = RentSummary.Sum(reports);
        var lines = new List<string> { settled ? "City rents" : "City rents   ·   Provisional" };
        if (city.MeanAsk is double mean)
            lines.Add($"Mean ask {100*mean:N1}   ·   {city.Units:N0} built homes");
        else lines.Add("No homes with estimated rents");
        if (city.Demand>0)
        {
            lines.Add($"{city.Fit:N0} of {city.Demand:N0} could fit within budget");
            lines.Add($"{city.PricedOut.Total:N0} priced out   ·   {city.NoType:N0} lack a suitable size");
            lines.Add($"Additional gap due to rent   {city.ExtraGap:N0} homes");
        }
        if (city.Unassessed>0) lines.Add($"{city.Unassessed:N1} housing groups outside rent coverage");
        if (reports.Any(c=>c==null)) lines.Add("Some census estimates are unavailable.");
        return string.Join("\n",lines);
    }

    internal static string Block(int index,CensusReport? report)
    {
        if (report?.Rents is not { } r) return Missing(index,report);
        var lines = new List<string> {
            $"Block {index}   ·   Mean asking rent {100*r.MeanAsk:N1}",
            "Weekday index   ·   Base wage 100",
            "Size   ·   Previous   /   Ask   /   Target"
        };
        void Row(string size,RentQuote? quote)
        {
            if (quote==null) return;
            string previous = quote.Previous is double prior ? $"{100*prior:N1}" : "New";
            lines.Add($"{size}   ·   {previous}  /  {100*quote.Ask:N1}  /  {100*quote.Target:N1}    ({quote.Units:N1} homes)");
        }
        Row("Compact",r.Compact);
        Row("Standard",r.Standard);
        Row("Family",r.Family);
        if (r.Demand==0)
            lines.Add("No local housing groups bidding for these homes.");
        else
        {
            lines.Add($"\n{r.Fit:N1} of {r.Demand:N1} housing groups could fit within budget");
            lines.Add($"Gap before rent   {report.Housing!.Fit!.Unmet.Total:N1}   ·   Extra due to rent   {r.ExtraGap:N1}");
            lines.Add($"{r.NoType:N1} have no suitable size in this block");
            lines.Add("\nPriced out before competition   /   Housing groups");
            var p = r.PricedOut;
            var c = report.Income.Classes;
            void Band(string name,double count,double total)
            {
                if (total>0) lines.Add($"{name}   ·   {count:N1}  /  {total:N1}");
            }
            Band("Miserable",p.Miserable,c.Miserable);
            Band("Poor",p.Poor,c.Poor);
            Band("Middle",p.Middle,c.Middle);
            Band("Upper",p.Upper,c.Upper);
            Band("Wealthy",p.Wealthy,c.Wealthy);
            lines.Add("A household can face both a price barrier and a shortage. The extra gap counts only the loss of fit caused by rent.");
        }
        return string.Join("\n",lines);
    }
}
