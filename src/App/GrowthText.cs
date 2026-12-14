namespace Megablock;

internal static class GrowthText
{
    internal static string HouseholdSize(HouseholdCounts h,bool city,bool compact=false)
    {
        if (h.Residents<=0) return "People per household   —";
        string text=HousingText.Indicators(h.OccupiedHouseholds,h.Independence,compact);
        if (h.PeoplePerHousehold is double mean)
            text+=$"\n{mean:N2} people per household" + (city && h.Review ? "  ·  Review" : "");
        if (!compact && city && h.PeoplePerHousehold.HasValue) text+=$"\nReference range   {2.5:N1}–{3.5:N1}";
        if (!compact && h.Unassessed<h.Residents)
        {
            text+=$"\n{h.Demand:N1} current requests  ·  {h.Sharing:N1} beyond local stock";
            if (h.Shared.Combined>1e-7)
                text+=$"\nLiving with relatives  ·  {h.Shared.AdultChildren:N1} adult children  ·  {h.Shared.OlderRelatives:N1} retirees"+
                    $"\n{h.Shared.OtherRelatives:N1} other adult relatives  ·  {h.Shared.TwoGuestHomes:N1} families with two guests"+
                    $"\n{h.Shared.RoommatePairs:N1} roommate pairs  ·  {h.Shared.RoommateTrios:N1} roommate trios";
            if (Math.Abs(h.AdditionalSharing)>1e-7)
                text+=$"\nRent effect vs age alone   {Math.Abs(h.AdditionalSharing):N1} "+
                    (h.AdditionalSharing>0 ? "fewer homes needed" : "more homes needed");
        }
        if (h.UnknownInventory>1e-7) text+="\nDwelling coverage incomplete";
        return text;
    }

    internal static string City(CityGrowth g,bool committed)
    {
        var title=committed ? "Last turn" : "End of turn forecast";
        string text=$"{title}   ·   {g.Changed:N0} blocks changed\n" +
            (g.Households is { } h ? HouseholdSize(h,true)+"\n" : "") +
            VitalDetails(g.Vital,g.Crowding) +
            $"{g.Moved:N1} moved locally   ·   {g.Arrivals:N1} arrived\n" +
            $"{g.HomesBuilt:N1} homes built   ·   {g.JobsBuilt:N1} workplaces built\n" +
            $"{g.Openings:N1} positions opened   ·   {g.NewWorkers:N1} incoming workers\n" +
            (g.UnbuiltHomes is double units ? $"Unbuilt   ·   {units:N0} dwellings   ·   {g.UnbuiltJobs:N0} jobs" :
                $"Unbuilt capacity   ·   {g.UnbuiltCapacity:N0} residents   ·   {g.UnbuiltJobs:N0} jobs");
        text+=Releases(g.Chain);
        if (g.EntryBarriers is { } barriers) text+="\n"+NoEntry(barriers);
        if (g.Business is { } b)
            text+=$"\n{b.Closed:N1} positions closed   ·   {b.AtRisk:N1} at risk\n{b.Vacant:N1} idle spaces   ·   {b.Removed:N1} removed";
        if (g.Business?.Decisions is { LossCuts.Total: >1e-7 } d)
            text+=$"\n{d.MovedIn.Total:N1} relocations included in both openings and closures"+
                $"\n{d.AdditionalCuts.Total:N1} extra cuts beyond staffing and sales shortfalls";
        if (g.HomesSplit>1e-7) text+=$"\n{g.HomesSplit:N1} family homes split into {2*g.HomesSplit:N1} rentals";
        if (g.HomesRemoved>1e-7) text+=$"\n{g.HomesRemoved:N1} homes removed";
        text+=Risk(g.HomesAtRisk)+MigrationDetails(g.Migration,city:true);
        if (g.UnknownHousing>0) text+=$"\n{g.UnknownHousing} blocks lack housing estimates.";
        if (g.UnbuiltCapacity+g.UnbuiltJobs<=1e-7 && g.HomesAtRisk<=1e-7) text+="\nZone more blocks to make room for construction.";
        return text;
    }

    private static string Releases(VacancyChain c) => c.Offered>1e-7
        ? $"\nNewcomers took {c.Taken:N1} of {c.Offered:N1} newly vacated homes" +
            (c.Arrivals>1e-7 ? $"\n{c.Arrivals:N1} arrivals in these homes   ·   {c.Workers:N1} workers" : "")
        : "";

    internal static string NoEntry(EntryBarriers b)
    {
        if (b.Offered<=1e-7) return "No homes left to offer newcomers";
        var lines=new List<string> { $"Newcomers   ·   {b.Vacant:N1} vacant homes" };
        if (b.Offered-b.Vacant>1e-7) lines.Add($"{b.Offered-b.Vacant:N1} possible new homes");
        if (b.NoJobs>1e-7) lines.Add("No positions left to offer");
        if (b.Unreachable>1e-7) lines.Add($"{b.Unreachable:N1} cut off from open jobs");
        if (b.OverBudget>1e-7) lines.Add($"{b.OverBudget:N1} beyond a 90 min commute");
        if (b.Parking>1e-7) lines.Add($"{b.Parking:N1} without required parking");
        if (b.Uncertain>1e-7) lines.Add($"{b.Uncertain:N1} with unknown access");
        if (b.NoAffordableOffer>1e-7) lines.Add($"{b.NoAffordableOffer:N1} too costly for shortlisted jobs");
        return string.Join("\n",lines);
    }

    private static string VitalDetails(VitalChange vital,double crowding)
    {
        string text=vital==default ? "" :
            $"{vital.Births:N1} births   ·   {vital.Deaths:N1} deaths\n" +
            $"Natural change   {vital.Net:+#,0.0;-#,0.0;0} residents\n";
        if (crowding>1e-7) text+=$"{crowding:N1} residents above built capacity\n";
        return text;
    }

    internal static string Homes(BlockGrowth c) =>
        (c.HomesRemoved>1e-7 ? $"{c.HomesRemoved:N1} homes removed" : $"{c.HomesBuilt:N1} homes built") +
        (c.HomesSplit>1e-7 ? $"   ·   {c.HomesSplit:N1} split into {2*c.HomesSplit:N1} rentals" : "");

    internal static string Risk(double count) =>
        count>1e-7 ? $"\n{count:N1} homes at risk next turn" : "";

    private static string MigrationDetails(Migration m,bool city=false)
    {
        string text="";
        if (m.ChildrenLeft>1e-7) text+=$"\n{m.ChildrenLeft:N1} children left with parents";
        if (city && m.RetireesMoved>1e-7)
        {
            text+=$"\n{m.RetireesMoved:N1} retirees moved to affordable homes near shops";
            // Older reports have no destination counts or proximity breakdown.
            if (m.RetireesIn>0)
                text+=$"\n{m.RetireesWithinTenMinutes/m.RetireesMoved:P1} stayed within 10 min of their former home";
        }
        if (!city && m.RetireesIn>1e-7) text+=$"\n{m.RetireesIn:N1} retirees moved here from other blocks";
        if (!city && m.RetireesMoved>1e-7) text+=$"\n{m.RetireesMoved:N1} retirees moved to other blocks";
        if (m.RetireesLeft>1e-7) text+=$"\n{m.RetireesLeft:N1} retirees left after four years";
        if (m.RetireesWaiting>1e-7) text+=$"\n{m.RetireesWaiting:N1} retirees still need affordable homes near shops";
        if (m.RetireesUnassessed>1e-7) text+=$"\n{m.RetireesUnassessed:N1} retirees lack access or housing estimates";
        return text;
    }

    internal static string Hover(int i,BlockGrowth change) =>
        $"Block {i}   ·   {change.BuiltShare:P0} built   ·   {change.Net:+#,0.0;-#,0.0;0} residents\n" +
        $"{Homes(change)}   ·   {change.NetJobs:+#,0.0;-#,0.0;0} positions" + Risk(change.HomesAtRisk);

    internal static string Block(int i,BlockGrowth c) =>
        $"Block {i}   ·   {c.BuiltShare:P1} built\n" +
        $"Residents   {c.EndResidents-c.Net:N1} → {c.EndResidents:N1}\n" +
        (c.Households is { Residents: >0 } h ? HouseholdSize(h,false)+"\n" : "") +
        VitalDetails(c.Vital,c.Crowding) +
        $"Local moves   ·   {c.In:N1} in   ·   {c.Out:N1} out\n" +
        $"City migration   ·   {c.Arrivals:N1} arrived   ·   {c.Exits:N1} left" + Releases(c.Chain) +
        MigrationDetails(c.Migration) + "\n" +
        Homes(c) +
        Risk(c.HomesAtRisk) + "\n" +
        $"Active jobs   {c.EndJobs-c.NetJobs:N1} → {c.EndJobs:N1}\n" +
        $"{c.JobsBuilt:N1} spaces built   ·   {c.Openings:N1} positions opened" +
        (c.Business is { } b ? $"\n{b.Closed.Total:N1} positions closed   ·   {b.Next.Unsupported.Total:N1} at risk\n"+
            $"{b.Vacant.Total:N1} vacant spaces   ·   {b.Removed.Total:N1} removed" : "");
}
