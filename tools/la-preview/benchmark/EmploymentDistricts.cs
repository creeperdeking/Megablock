namespace Megablock;

// GP-169 weight-only comparison, never linked into the game.
internal sealed partial class EmploymentCandidates
{
    private double[][]? _grouped;
    private double[]? _lastPremium,_multipliers;

    partial void StudyGroups(CancellationToken token)
    {
        if (_bounds?.Districts is { WeightsOnly:true } districts)
            _grouped=districts.Price(_am,_pm,_reachable,token);
    }

    partial void StudyPremium(double tau,int home,ref double[]? grouped,ref double[]? multipliers)
    {
        if (_grouped?[home]==null || _bounds!.Districts!.Tau!=tau) return;
        // A slot's wage benefit is independent of the home. Keep the actual
        // wage and tier, factoring exp(-(time - premium)/(2*tau)).
        if (_lastPremium!=_premium)
        {
            _lastPremium=_premium!;
            _multipliers=new double[_lastPremium.Length];
            for (int k=0;k<_multipliers.Length;k++)
            {
                double x=.5*_lastPremium[k]/tau;
                if (!double.IsFinite(x) || Math.Abs(x)>300) { _multipliers=null; break; }
                _multipliers[k]=x==0 ? 1 : Math.Exp(x);
            }
        }
        if (_multipliers==null) return;
        grouped=_grouped[home];
        multipliers=_multipliers;
    }
}

internal sealed partial class EmploymentDistricts
{
    [ThreadStatic] internal static int? Target=null;
    [ThreadStatic] internal static bool StudyWeights;
    static partial void StudyPolicy(ref int target,ref bool weightsOnly)
    {
        target=Target??target;
        weightsOnly=StudyWeights;
    }

    // Build the factor rows a district at a time. Use each row as scratch for
    // raw daily seconds, then overwrite disjoint rectangles with their decay.
    internal double[][]? Price(Func<int,double[]> am,Func<int,double[]> pm,ulong[][] reachable,
        CancellationToken token)
    {
        if (Count==reachable.Length || !(Tau>=10 && double.IsFinite(Tau))) return null;
        using var stage=SimulationProfile.Stage("hierarchical work weights");
        int n=reachable.Length;
        var rows=new double[n][];
        long pairs=0,groups=0,split=0;
        foreach (var homes in _homes)
        {
            token.ThrowIfCancellationRequested();
            foreach (int h in homes.Members)
            {
                var a=am(h);
                var b=pm(h);
                var row=rows[h]=new double[n];
                for (int j=0;j<n;j++)
                    row[j]=(reachable[h][j>>6]&(1UL<<(j&63)))==0 ? double.PositiveInfinity : a[j]+b[j];
            }
            foreach (var jobs in _jobs) Fold(homes,jobs);
        }
        SimulationProfile.Count("hierarchical active pairs",pairs);
        SimulationProfile.Count("hierarchical factors",groups);
        SimulationProfile.Count("hierarchical splits",split);
        return rows;

        void Fold(Group homes,Group jobs)
        {
            double low=double.PositiveInfinity,high=0;
            foreach (int h in homes.Members)
            {
                var row=rows[h];
                foreach (int j in jobs.Members)
                {
                    low=Math.Min(low,row[j]);
                    high=Math.Max(high,row[j]);
                }
            }
            if (double.IsPositiveInfinity(low)) return;
            if (high<=low+Spread)
            {
                // Both extrema are individually eligible. Never substitute
                // this midpoint into eligibility, willingness, routes or pay.
                double decay=TrafficDemand.Gravity(1,.25*(low+high),Tau);
                foreach (int h in homes.Members)
                {
                    var row=rows[h];
                    foreach (int j in jobs.Members) row[j]=decay;
                }
                groups++;
                pairs+=(long)homes.Members.Length*jobs.Members.Length;
                return;
            }
            // Reverse the study's workplace-then-home bottom-up folds.
            split++;
            if (homes.Level>=jobs.Level)
                foreach (var child in homes.Children!) Fold(child,jobs);
            else
                foreach (var child in jobs.Children!) Fold(homes,child);
        }
    }
}
