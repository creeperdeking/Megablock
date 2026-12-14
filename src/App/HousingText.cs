namespace Megablock;

internal static class HousingText
{
    internal static string Indicators(double? occupied,IndependentDemand? demand,bool compact=false)
    {
        string Count(double? n) => n?.ToString(compact ? "N0" : "N1") ?? "Unknown";
        string effective=Count(demand?.Effective);
        if (demand is { Unpriced: >1e-7 } d)
        {
            effective=d.Latent-d.Unpriced>1e-7
                ? $"{Count(d.Affordable)} (partial)"
                : "Unmeasured";
            if (!compact) effective+=$"\n{Count(d.Unpriced)} without a rent or budget comparison";
        }
        return $"Occupied households   {Count(occupied)}\n"+
            $"Latent housing demand   {Count(demand?.Latent)}\n"+
            $"Effective housing demand   {effective}";
    }

    private static string Limit(Spending s) => $"{100*s.HousingLimit/s.Count:N1}";

    public static string Describe(AccessLayer layer,int i,CensusReport? report)
    {
        var h = report?.Housing;
        if (layer==AccessLayer.HomeBudget)
            return report?.Income.Budget?.Total is { Count: >0 } b
                ? $"Block {i}   ·   Housing limit {100*b.HousingLimit/b.Count:N1} per housing group\n{b.InDeficit:N1} groups short of essentials"
                : $"Block {i}   ·   No household budget estimate";
        if (layer==AccessLayer.Vacancy)
            return h?.Built is >0 ? $"Block {i}   ·   {h.Vacant:N1} vacant of {h.Built:N1} built\n{h.Occupied:N1} occupied dwellings"
                : $"Block {i}   ·   " + (h?.Built==null ? "Unknown inventory" : "No homes built");
        if (h?.Fit==null) return $"Block {i}   ·   No size estimate";
        return h.Demand.Total>0
            ? $"Block {i}   ·   Supply gap of {h.Fit.Unmet.Total:N1} homes ({h.Fit.Unmet.Total/h.Demand.Total:P1})\n{h.UnitShortage:N1} too few units   ·   {h.SizeShortage:N1} more due to size"
            : $"Block {i}   ·   No household demand";
    }

    public static string City(CensusReport?[] reports, bool settled)
    {
        var city = LivingSummary.Sum(reports);
        var b = city.Budget;
        var lines = new List<string> { settled ? "City households" : "City households   ·   Provisional" };
        lines.Add(Indicators(city.OccupiedHouseholds,city.Independence));
        lines.Add("Effective demand is the affordable part of latent demand.");
        if (b.Count>0)
        {
            lines.Add($"{b.Count:N0} budgets   ·   Mean housing limit {Limit(b)}");
            if (b.HousingCredit>0)
                lines.Add($"Includes {100*b.HousingCredit/b.Count:N2} from retiree home equity per group");
            lines.Add($"{b.InDeficit:N0} short of essentials ({b.InDeficit/b.Count:P1})");
            if (city.UnpricedGoods>1e-7)
                lines.Add($"{city.UnpricedGoods/b.Goods:P1} of goods costs use the reserve price");
            if (city.Demand.Total-b.Count>1e-7)
                lines.Add($"{city.Demand.Total-b.Count:N1} groups without a budget estimate");
        }
        else lines.Add("No household budgets available");
        if (city.UnsupportedYouth>0) lines.Add($"{city.UnsupportedYouth:N1} youth without a carer");
        if (city.Built>0) lines.Add($"{city.Built:N0} built   ·   {city.Vacant:N1} vacant");
        if (city.Assessed>0)
        {
            lines.Add($"Local supply gap   ·   {city.Unmet.Total:N0} of {city.Assessed:N0} requests");
            lines.Add($"{city.Unmet.Total-city.SizeShortage:N1} too few homes   ·   {city.SizeShortage:N1} more due to size");
        }
        if (city.UnknownSize>0)
            lines.Add($"Size unknown in {city.UnknownSize} blocks. Total known unit gap {city.UnitShortage:N1}.");
        if (city.UnknownInventory>0) lines.Add($"Unknown stock in {city.UnknownInventory} blocks");
        if (city.Missing>0) lines.Add($"No housing report for {city.Missing} blocks");
        return string.Join("\n",lines);
    }

    public static string Block(int index,CensusReport? report)
    {
        if (report?.Housing is not { } h) return $"Block {index}   ·   No housing estimate";
        var lines = new List<string> { $"Block {index}   ·   {h.Demand.Total:N1} current requests",
            Indicators(report.Homes.UnsupportedYouth>0 ? null : h.Occupied,report.Independence) };
        if (report.Income.Budget is { } budget && budget.Total is { Count: >0 } b)
        {
            double scale = 100/b.Count;
            lines.Add("Weekday means   ·   Base wage 100");
            lines.Add($"Income {scale*b.Cash:N1}   ·   Goods {scale*b.Goods:N1}   ·   Travel {scale*b.Travel:N1}");
            lines.Add($"Housing limit {Limit(b)}   ·   Flexible {scale*b.Flexible:N1}");
            if (b.HousingCredit>0)
                lines.Add($"Housing limit includes {scale*b.HousingCredit:N2} from retiree home equity");
            if (b.InDeficit>0)
                lines.Add($"{b.InDeficit:N1} short of essentials   ·   Mean gap {100*b.Shortfall/b.InDeficit:N1}");
            if (budget.PricedShare<1-1e-8)
                lines.Add($"{1-budget.PricedShare:P1} of goods priced at the reserve rate");
            lines.Add("\nIncome band   ·   Households   ·   Mean limit");
            void Band(string name,Spending s)
            {
                if (s.Count>0) lines.Add($"{name}   ·   {s.Count:N1}   ·   {Limit(s)}");
            }
            Band("Miserable",budget.Miserable);
            Band("Poor",budget.Poor);
            Band("Middle",budget.Middle);
            Band("Upper",budget.Upper);
            Band("Wealthy",budget.Wealthy);
        }
        else if (report.Homes.Residents>0) lines.Add("Household budget unavailable");
        if (report.Homes.UnsupportedYouth>0) lines.Add($"{report.Homes.UnsupportedYouth:N1} youth without a carer");

        if (h.Built==0 && h.Demand.Total==0)
        {
            lines.Add(h.Zoned>0 ? $"{h.Zoned:N1} zoned   ·   None built" : "No homes built");
            return string.Join("\n",lines);
        }
        lines.Add(h.Built.HasValue
            ? $"\nBuilt {h.Built:N1}   ·   Occupied {h.Occupied:N1}   ·   Vacant {h.Vacant:N1}"
            : "\nDwelling count unknown");
        if (h.UnitShortage.HasValue)
            lines.Add($"{h.UnitShortage:N1} too few units   ·   " +
                (h.SizeShortage.HasValue ? $"{h.SizeShortage:N1} more due to size" : "Size mix unknown"));
        lines.Add("Compact   /   Standard   /   Family");
        void Row(string name,HomeMix units) =>
            lines.Add($"{name}   {units.Compact:N1}  /  {units.Standard:N1}  /  {units.Family:N1}");
        if (h.BuiltBySize is { } built) Row("Built",built);
        if (h.VacantBySize is { } vacant) Row("Vacant",vacant);
        Row("Needed",h.Demand);
        if (h.Fit is { } fit) Row("Unmet",fit.Unmet);
        return string.Join("\n",lines);
    }
}
