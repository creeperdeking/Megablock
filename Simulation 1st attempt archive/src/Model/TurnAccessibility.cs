namespace Megablock;

// The lower bound is fixed for a solve. A candidate still needs a current
// price, compatible supply, pay acceptance and a grant in both directions.
// A null row has no exclusions. Mixed rows cost one bit per destination,
// shared by every sector, skill tier and round. No copies of travel costs.
internal sealed partial class TurnAccessibility
{
    private readonly ulong[]?[] _work,_shops;
    private readonly int[] _highest;
    internal EmploymentDistricts? Districts { get; set; }
    internal WorkPairs? Pairs { get; set; }

    internal TurnAccessibility(TrafficParcel[] sites,TravelTable outward,TravelTable homeward,
        CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("accessibility bounds");
        int n=sites.Length,words=(n+63)/64;
        _work=new ulong[n][];
        _shops=new ulong[n][];
        _highest=new int[n];
        var am=outward.RowReader();
        var pm=homeward.RowReader();
        double limit=Commute.HiringLimit;
        long disconnected=0,over=0;
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            int highest=Levels.Count-1;
            if (sites[h].Qualifications is { } q)
                while (highest>=0 && q.Workers[highest]<=0) highest--;
            _highest[h]=highest;
            var a=am(h);
            var b=pm(h);
            for (int j=0;j<n;j++)
            {
                // Missing and uncertain lower bounds prove nothing. Always
                // preserve the full travel table for reporting and screening.
                if (double.IsPositiveInfinity(a[j]) || double.IsPositiveInfinity(b[j]))
                {
                    disconnected++;
                    (_shops[h]??=new ulong[words])[j>>6]|=1UL<<(j&63);
                }
                else if (a[j]>=0 && b[j]>=0 && a[j]+b[j]>limit) over++;
                else continue;
                (_work[h]??=new ulong[words])[j>>6]|=1UL<<(j&63);
            }
        }
        SimulationProfile.Count("unreachable round trips",disconnected);
        SimulationProfile.Count("above free flow hiring limit",over);
    }

    internal bool Qualified(int home,int level) => level<=_highest[home];
    // Route trees serve every tier, including opportunities with no bids.
    internal bool WorkRoute(int home,int site) => Possible(_work[home],site);
    internal bool WorkCandidate(int home,int site,int level) =>
        Qualified(home,level) && WorkRoute(home,site);

    internal bool ShoppingCandidate(int home,int site) => Possible(_shops[home],site);
    private static bool Possible(ulong[]? excluded,int site) =>
        excluded==null || (excluded[site>>6] & (1UL<<(site&63)))==0;

    // Accessibility includes unfilled opportunities. Use current prices and
    // retain unreachable and over-budget mass even for excluded candidates.
    internal static bool MeasureCatchments(WorkAccess plan,CancellationToken cancellation)
    {
        using var stage=SimulationProfile.Stage("accessibility catchments");
        int n=plan.Parcels.Length;
        SimulationProfile.Count("catchment pairs",(long)n*n);
        var readOut=plan.Outward.RowReader();
        var readBack=plan.Homeward.RowReader();
        bool binds = false;
        for (int h = 0; h < n; h++)
        {
            cancellation.ThrowIfCancellationRequested();
            var am=readOut(h);
            var pm=readBack(h);
            for (int j = 0; j < n; j++)
            {
                var cost = new Commute(am[j],pm[j]);
                // Mean compatible openings per resident worker and compatible
                // workers per position, before competition for those positions.
                double compatible = plan.Compatibility(h,j);
                double access=(plan.Parcels[h].Parking?.WorkerShare ?? 1)*(plan.Parcels[j].Parking?.JobShare ?? 1);
                plan.JobsFrom[h].Include(cost, plan.Jobs[j] * compatible * access);
                plan.WorkersFor[j].Include(cost, plan.Workforce[h] * compatible * access);
                if (plan.Workforce[h] > 0 && plan.Jobs[j] > 0 && cost.Eligibility == WorkEligibility.OverBudget)
                    binds = true;
            }
        }
        return binds;
    }
}
