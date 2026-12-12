namespace Megablock;

/// <summary>State local to one economic solve. Each tier uses Market.Hire's
/// fixed office / ordinary slot order, before merging sites for road demand.</summary>
internal sealed class FractionalHiring
{
    internal CongestionPrices? Prices { get; init; }
    internal const int Limit = 14;
    private readonly Tier[] _tiers = [new(),new()];
    private int _tier;
    private WorkAccess? _before;
    private double _weight;
    internal double LimitedWorkers { get; private set; }
    internal double Retained { get; private set; }

    internal void Begin(WorkAccess current, double weight)
    {
        _before = current;
        _weight = weight;
        _tier = 0;
        LimitedWorkers = Retained = 0;
    }

    // Only constrained slots need a bracket. Costs are observations, not
    // permanent capacities. Rows are scratch and never escape this solver.
    private sealed class Bracket
    {
        internal double Low, High, Affordable, Excessive;
    }
    private readonly record struct Flow(int Slot, double Amount, Bracket? Range = null);
    private sealed class Tier
    {
        internal Flow[][]? Rows;
    }

    private static Flow Trial(Flow prior, double raw)
    {
        const double budget = Commute.Budget;
        double x = prior.Amount;
        var b = prior.Range;
        // A lost match has no workers, but its last overload still matters.
        // Reopening at full demand can immediately close the same corridor.
        if (x == 0 && b != null)
            return raw > budget ? prior : new(prior.Slot,b.High*.5,b);
        if (raw > budget)
        {
            if (b == null || b.Low >= x) b = new Bracket();
            b.High = x;
            b.Excessive = raw;
            // A legal minimum alone does not establish a safe quantity.
            if (b.Affordable == 0) return new(prior.Slot,x*.5,b);
        }
        else
        {
            // Release stale bounds when traffic has moved elsewhere.
            if (b == null || b.High <= x ||
                (b.High-x < .01*Math.Max(1,x) && budget-raw > 30))
                return new(prior.Slot,x*.8);
            b.Low = x;
            b.Affordable = raw;
            if (b.High-x <= .001 || budget-raw <= .001) return prior;
        }
        // Safeguarded interpolation. Always test the resulting quantity
        // against the whole network, including other origins and shopping.
        double fraction = Math.Clamp((budget-b.Affordable)/(b.Excessive-b.Affordable),.05,.95);
        return new(prior.Slot,b.Low+(b.High-b.Low)*fraction,b);
    }

    internal TrafficDemand.Allocation Allocate(WorkAccess plan, double[] workers, double[] capacities,
        Func<int,int> site, Func<int,int,bool> eligible, Func<int,int,double> cost,
        double tau, CancellationToken token)
    {
        var tier = _tiers[_tier++];
        int n = workers.Length, m = capacities.Length;
        var rows = tier.Rows;
        if (rows == null)
        {
            var initial = TrafficDemand.AllocateCapacity(workers,capacities,eligible,cost,tau,token,repair:true);
            tier.Rows = initial.ByOrigin.Select(row => row.Select(p => new Flow(p.Destination,p.Workers)).ToArray()).ToArray();
            return initial;
        }

        // Reserve only still-eligible contracts. Track the changing worker
        // margin of the general tier after restricted jobs have been filled.
        var byHome = new double[n];
        var bySlot = new double[m];
        var bound = new bool[n][];
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[h];
            for (int i=0; i<row.Length; i++)
            {
                var old = row[i];
                int k = old.Slot;
                int j = site(k);
                double previous = _before!.Cost(h,j).Total;
                double raw = previous + (plan.Cost(h,j).Total-previous)/_weight;
                if (!eligible(h,k))
                {
                    if (old.Amount > 0)
                        row[i] = new(k,0,new Bracket { High=old.Amount, Excessive=raw });
                    continue;
                }
                var trial = Trial(old,raw);
                if (trial.Range != null)
                {
                    // This slot is under test. Never fill it again in the
                    // residual market or via a job exchange this pass.
                    (bound[h] ??= new bool[m])[k] = true;
                    LimitedWorkers += Math.Max(0,old.Amount-trial.Amount);
                }
                row[i] = trial;
                byHome[h] += trial.Amount;
                bySlot[k] += trial.Amount;
            }
        }

        static double Scale(double stock, double wanted) => wanted > stock ? stock/wanted : 1;
        var remaining = (double[])workers.Clone();
        var openings = (double[])capacities.Clone();
        for (int h=0; h<n; h++)
        {
            double scale = Scale(workers[h],byHome[h]);
            var row = rows[h];
            for (int i=0; i<row.Length; i++)
            {
                var p = row[i];
                int k = p.Slot;
                if (p.Amount <= 0) continue;
                double amount = p.Amount * Math.Min(scale,Scale(capacities[k],bySlot[k]));
                row[i] = p with { Amount=amount };
                remaining[h] = Math.Max(0,remaining[h]-amount);
                openings[k] = Math.Max(0,openings[k]-amount);
                Retained += amount;
            }
        }

        bool Open(int h,int k) => (bound[h] == null || !bound[h][k]) && eligible(h,k);
        var fill = TrafficDemand.AllocateCapacity(remaining,openings,Open,cost,tau,token,repair:true);
        var counts = new double[m];
        var bounds = new Bracket?[m];
        var columns = new double[m];
        var active = new List<int>();
        var dormant = new List<Flow>();
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var p in rows[h])
            {
                if (p.Amount <= 0)
                {
                    if (p.Range != null) dormant.Add(p);
                    continue;
                }
                active.Add(p.Slot);
                counts[p.Slot] = p.Amount;
                bounds[p.Slot] = p.Range;
            }
            foreach (var (k,w) in fill.ByOrigin[h])
            {
                if (counts[k] == 0) active.Add(k);
                counts[k] += w;
            }
            var output = new (int,double)[active.Count];
            var history = new Flow[active.Count+dormant.Count];
            double hired=0;
            for (int i=0; i<active.Count; i++)
            {
                int k = active[i];
                double w = counts[k];
                if (!eligible(h,k) || !(w > 0)) throw new InvalidOperationException("Invalid fractional hire.");
                output[i] = (k,w);
                history[i] = new Flow(k,w,bounds[k]);
                columns[k] += w;
                hired += w;
                counts[k] = 0;
                bounds[k] = null;
            }
            dormant.CopyTo(history,active.Count);
            dormant.Clear();
            active.Clear();
            rows[h] = history;
            fill.ByOrigin[h] = output;
            fill.Assigned[h] = hired;
            Check(workers[h],hired+fill.Residual[h]+fill.Unmatched[h]);
        }
        for (int k=0; k<m; k++) Check(capacities[k],columns[k]+fill.Vacant[k]);
        return fill;
    }

    private static void Check(double stock,double total)
    {
        if (!double.IsFinite(total) || Math.Abs(stock-total)>Math.Max(1e-7,1e-10*stock))
            throw new InvalidOperationException("Fractional hiring exceeds a tier margin.");
    }
}
