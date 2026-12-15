namespace Megablock;

// Linked only into the benchmark and tests. The live plan always uses
// the original unrestricted rows, including for admission and feedback.
internal sealed partial class Market
{
    partial void StudyShopping(RetailPlan plan,double[] eligible,double[] benefit,TurnAccessibility? access,CancellationToken token)
    {
        if (!ShoppingReach.Enabled) return;
        if (Roads==null || access==null) throw new InvalidOperationException("Expected live shopping with access bounds.");
        ShoppingReach.Current=new(eligible,plan.Capacity,benefit,_tauShop,_shopOut,_shopBack,access);
        if (ShoppingReach.Opening) ShoppingReach.Current.Study(plan,token);
    }
}

internal sealed partial class TurnAccessibility
{
    // Share immutable work data only. Copy the exclusion bits before
    // adding a diagnostic restriction, even when a row was already mixed.
    private TurnAccessibility(TurnAccessibility source)
    {
        _highest=source._highest;
        _work=source._work;
        _shops=source._shops.Select(bits=>(ulong[]?)bits?.Clone()).ToArray();
    }

    internal TurnAccessibility ShoppingCopy() => new(this);
    internal void ExcludeShop(int home,int shop) =>
        (_shops[home]??=new ulong[(_shops.Length+63)/64])[shop>>6]|=1UL<<(shop&63);
}

internal sealed record ShoppingReach(double[] Eligible,double[] Slots,double[] Benefit,double Tau,
    TravelTable Out,TravelTable Back,TurnAccessibility Access)
{
    internal static bool Enabled { get; set; }
    internal static bool Opening { get; set; }
    internal static bool Complete { get; set; }
    internal static ShoppingReach? Current { get; set; }
    private static readonly int[] Minutes=[15,30,45,60,90,120];
    private const double Small=SimulationParameters.Solver.Tolerance;

    internal static void Final(WorkAccess plan,CancellationToken token)
    {
        if (!plan.ShoppingFeedback || plan.Shops==null || Current==null ||
            !ReferenceEquals(plan.Shops.Capacity,Current.Slots))
            throw new InvalidOperationException("Expected the latest live retail allocation.");
        if (Opening) Current.Rows(plan.Shops,"opening admitted",token);
        else Current.Study(plan.Shops,token);
    }

    private static void Balance(double expected,double actual)
    {
        if (!double.IsFinite(actual) || Math.Abs(expected-actual)>Math.Max(1e-7,1e-10*expected))
            throw new InvalidDataException("Shopping ledger mismatch.");
    }

    private void Rows(RetailPlan plan,string phase,CancellationToken token)
    {
        var there=Out.RowReader();
        var back=Back.RowReader();
        var retained=new double[Minutes.Length];
        var count=new long[Minutes.Length];
        var customers=new double[Slots.Length];
        long pairs=0;
        double served=0,seconds=0;
        for (int h=0;h<Eligible.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (plan.ByOrigin[h].Length==0)
            {
                Balance(plan.Demand[h],plan.Unmet[h]+plan.Residual[h]);
                continue;
            }
            var a=there(h);
            var b=back(h);
            double home=0;
            foreach (var (j,v) in plan.ByOrigin[h])
            {
                double time=a[j]+b[j];
                if (!Access.ShoppingCandidate(h,j) || !double.IsFinite(time) || a[j]<0 || b[j]<0 || !(v>0))
                    throw new InvalidDataException("Invalid visit.");
                pairs++;
                customers[j]+=v;
                home+=v;
                seconds+=v*time;
                for (int k=Minutes.Length-1;k>=0 && time<=60*Minutes[k];k--)
                {
                    retained[k]+=v;
                    count[k]++;
                }
            }
            served+=home;
            Balance(plan.Demand[h],home+plan.Unmet[h]+plan.Residual[h]);
        }
        for (int j=0;j<Slots.Length;j++) Balance(plan.Customers[j],customers[j]);
        double? mean=served>0 ? seconds/served : null;
        Console.WriteLine($"Shopping {phase}: requests {plan.Demand.Sum():R}, eligible {Eligible.Sum():R}, slots {Slots.Sum():R}, served {served:R}, unmet {plan.Unmet.Sum():R}, residual {plan.Residual.Sum():R}, denied subset {plan.RoadDenied?.Sum():R}, pairs {pairs}, mean seconds {mean:R}.");
        for (int k=0;k<Minutes.Length;k++)
            Console.WriteLine($"Retained {Minutes[k]} min: {count[k]} pairs, {retained[k]:R} visits.");
    }

    internal sealed record Screen(TrafficDemand.VisitAllocation Allocation,long Pairs,int Homes,int Roots,
        double WithoutAccess,double LocalShortfall,long Disconnected,long Unknown);

    internal Screen Replay(double limit,CancellationToken token)
    {
        if (!(limit>=0)) throw new ArgumentOutOfRangeException(nameof(limit));
        var access=Access.ShoppingCopy();
        int n=Eligible.Length;
        int[] stores=Enumerable.Range(0,n).Where(j=>Slots[j]>Small).ToArray();
        var roots=new bool[n];
        int homes=0;
        double without=0,shortfall=0;
        long pairs=0,disconnected=0,unknown=0;
        var there=Out.RowReader();
        var back=Back.RowReader();
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            if (Eligible[h]<=Small) continue;
            var a=there(h);
            var b=back(h);
            double nearby=0;
            foreach (int j in stores)
            {
                if (!Access.ShoppingCandidate(h,j) || double.IsPositiveInfinity(a[j]) || double.IsPositiveInfinity(b[j]))
                {
                    disconnected++;
                    continue;
                }
                double time=a[j]+b[j];
                if (!(a[j]>=0 && b[j]>=0 && double.IsFinite(time))) { unknown++; continue; }
                if (time>limit) { access.ExcludeShop(h,j); continue; }
                pairs++;
                nearby+=Slots[j];
                if (j!=h) roots[h]=roots[j]=true;
            }
            if (nearby>0) homes++;
            else without+=Eligible[h];
            // Before competition. A store can be counted by several homes.
            shortfall+=Math.Max(0,Eligible[h]-nearby);
        }
        var result=TrafficDemand.AllocateVisits(Eligible,Slots,Out,Back,Benefit,Tau,true,token,access);
        for (int i=0;i<n;i++)
        {
            Balance(Eligible[i],result.Served[i]+result.Unmatched[i]+result.Residual[i]);
            Balance(Slots[i],result.Customers[i]+result.Vacant[i]);
        }
        Balance(result.Served.Sum(),result.Customers.Sum());
        return new(result,pairs,homes,roots.Count(x=>x),without,shortfall,disconnected,unknown);
    }

    internal void Study(RetailPlan plan,CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("shopping reach study");
        Rows(plan,Opening ? "opening proposed" : "final admitted",token);
        var reference=Replay(double.PositiveInfinity,token);
        var original=reference.Allocation;
        for (int i=0;i<Eligible.Length;i++)
        {
            double denied=plan.RoadDenied?[i]??0;
            Balance(plan.Demand[i],original.Served[i]-denied+plan.Unmet[i]+plan.Residual[i]);
            Balance(original.Residual[i],plan.Residual[i]);
        }
        Console.WriteLine($"Unrestricted retail: {Eligible.Count(v=>v>Small)} active homes, {Slots.Count(v=>v>Small)} stores, {reference.Pairs} pairs, {reference.Homes} covered homes, {reference.Roots} possible road roots, {reference.Disconnected} disconnected, {reference.Unknown} unknown, without {reference.WithoutAccess:R}, local shortfall {reference.LocalShortfall:R}, served {original.Served.Sum():R}, unmatched {original.Unmatched.Sum():R}, residual {original.Residual.Sum():R}.");
        foreach (int minutes in Minutes)
        {
            var screen=Replay(minutes*60,token);
            var trial=screen.Allocation;
            double lost=0,gained=0,worst=0;
            int worstHome=-1;
            for (int i=0;i<Eligible.Length;i++)
            {
                double gap=original.Served[i]-trial.Served[i];
                if (gap>worst) { worst=gap; worstHome=i; }
                if (gap>0) lost+=gap;
                else gained-=gap;
            }
            Console.WriteLine($"Replay {minutes} min: {screen.Pairs} pairs, {screen.Homes} covered homes, {screen.Roots} possible road roots, without {screen.WithoutAccess:R}, local shortfall {screen.LocalShortfall:R}, served {trial.Served.Sum():R}, unmatched {trial.Unmatched.Sum():R}, residual {trial.Residual.Sum():R}, lost {lost:R}, gained {gained:R}, worst {worst:R} at {worstHome}.");
        }
    }
}
