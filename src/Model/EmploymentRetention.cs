namespace Megablock;

/// <summary>Experimental, per-solve inertia on fixed legal routes. Only used
/// by the single-group comparison. Never retain across edits or turns.</summary>
internal sealed class EmploymentRetention(int n)
{
    internal const int Limit = 14;

    public static double Weight(int completed) => completed switch
    {
        0 => 1,
        < 3 => .5,
        < 8 => .125,
        _ => .0625
    };

    // One signed byte per pair. Magnitude tracks a run of alternating
    // changes. Two steps in the same direction release the brake.
    private readonly sbyte[] _history = new sbyte[n*n];
    public double Retained { get; private set; }
    public double Refill { get; private set; }

    public Employment Update(Employment old, WorkAccess plan, CancellationToken token = default)
    {
        if (plan.UsesQualifications) throw new InvalidOperationException("Adaptive averaging currently requires one worker group.");
        var target = plan.Limited;
        var workers = (double[])plan.Workforce.Clone();
        var positions = (double[])plan.Jobs.Clone();
        var kept = new List<(int J,double W)>[n];
        var prior = new double[n];
        var proposed = new double[n];
        var increases = new double[n];
        var requests = new double[n];
        Retained = Refill = 0;
        bool Allowed(int h,int j) => plan.Cost(h,j).Eligibility==WorkEligibility.Feasible;
        void Take(int h,int j,double w)
        {
            if (w<=0) return;
            kept[h].Add((j,w));
            workers[h]=Math.Max(0,workers[h]-w);
            positions[j]=Math.Max(0,positions[j]-w);
        }
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            kept[h]=new();
            if (workers[h]==0) continue;
            foreach (var (j,w) in old.Workplaces[h]) prior[j]=w;
            foreach (var (j,w) in target.Workplaces[h]) proposed[j]=w;
            for (int j=0;j<n;j++)
            {
                var a=prior[j];
                var b=proposed[j];
                prior[j]=proposed[j]=0;
                ref var history=ref _history[h*n+j];
                int direction=Math.Sign(b-a);
                if (Math.Abs(b-a)<1e-8) direction=0;
                int run=history*direction<0 ? Math.Min(5,Math.Abs((int)history)+1) : 1;
                history=(sbyte)(direction*run);
                if (a<=0 && b<=0) continue;
                if (!Allowed(h,j)) continue;
                double extra = a>b && run>1 ? (a-b)*(1-1d/run) : 0;
                Retained+=extra;
                Take(h,j,Math.Min(a,b)+extra);
                increases[h]+=Math.Max(0,b-a);
                requests[j]+=Math.Max(0,b-a);
            }
        }
        if (Retained==0) return target;

        // Limit additions by both remaining margins using frozen shares.
        for (int h=0;h<n;h++) increases[h]=increases[h]>0 ? Math.Min(1,workers[h]/increases[h]) : 0;
        for (int j=0;j<n;j++) requests[j]=requests[j]>0 ? Math.Min(1,positions[j]/requests[j]) : 0;
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in old.Workplaces[h]) prior[j]=w;
            foreach (var (j,w) in target.Workplaces[h]) Take(h,j,Math.Max(0,w-prior[j])*Math.Min(increases[h],requests[j]));
            foreach (var (j,_) in old.Workplaces[h]) prior[j]=0;
        }
        var fill=TrafficDemand.AllocateWorkers(workers,positions,plan.Outward,plan.Homeward,plan.Settings,Allowed,token,repair:true);
        Refill=fill.Assigned.Sum();
        var assigned=new double[n];
        var am=new double[n];
        var pm=new double[n];
        var rows=new (int Destination,double Workers)[n][];
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in kept[h]) prior[j]+=w;
            foreach (var (j,w) in fill.ByOrigin[h]) prior[j]+=w;
            var row=new List<(int,double)>();
            for (int j=0;j<n;j++)
            {
                var w=prior[j];
                if (w<=0) continue;
                row.Add((j,w));
                assigned[h]+=w;
                am[h]+=w*plan.Outward[h][j];
                pm[h]+=w*plan.Homeward[h][j];
                prior[j]=0;
            }
            rows[h]=row.ToArray();
        }
        return new(assigned,fill.Unmatched,fill.Residual,fill.Vacant,rows,am,pm,new double[n],fill.Recovered);
    }
}
