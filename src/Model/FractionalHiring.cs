using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>State local to one economic solve. Each tier uses Market.Hire's
/// fixed office / ordinary slot order, before merging sites for road demand.</summary>
internal sealed partial class FractionalHiring : IDisposable
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void Checkpoint(string stage);
    static partial void Hold(int home,int site,double proposed,double held);
    static partial void AllocationStep(double[] residual,double[]? retryHires);

    internal CorridorBudget? Corridors { get; init; }
    internal bool Clearing { get; private set; }

    internal void BeginClearing()
    {
        _tier=0;
        Clearing=true;
        Checkpoint("corridor grants");
    }

    internal CongestionPrices? Prices { get; init; }
    internal const int Limit = P.Solver.FractionalRounds;
    internal const int SpillbackLimit = P.Solver.SpillbackLimit;
    private readonly Tier[] _tiers = [new(),new(),new(),new(),new()];
    private int _tier;
    private WorkAccess? _before;
    private double _weight;
    internal double LimitedWorkers { get; private set; }
    internal double Retained { get; private set; }
    internal double Deferred { get; private set; }

    internal void Begin(WorkAccess current, double weight)
    {
        Clearing=false;
        _before = current;
        _weight = weight;
        _tier = 0;
        LimitedWorkers = Retained = Deferred = 0;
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
        internal (int Destination,double Workers)[][]? Initial;
        internal WorkRowFile? File;
        private readonly List<(int Home,int Index,Bracket Range)> _ranges=new();

        internal void Save(int n,CancellationToken token)
        {
            File??=new WorkRowFile(n);
            File.Reset();
            _ranges.Clear();
            (int,double)[] buffer=[];
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                if (Initial!=null)
                {
                    File.Append(h,Initial[h]);
                    continue;
                }
                var row=Rows![h];
                if (buffer.Length<row.Length) buffer=new (int,double)[Math.Max(row.Length,2*buffer.Length)];
                for (int i=0;i<row.Length;i++)
                {
                    buffer[i]=(row[i].Slot,row[i].Amount);
                    if (row[i].Range is {} range) _ranges.Add((h,i,range));
                }
                File.Append(h,buffer.AsSpan(0,row.Length));
                Rows[h]=[];
            }
            Initial=null;
            Rows=null;
        }

        internal void Restore(int n,CancellationToken token)
        {
            if (File==null) return;
            Rows=new Flow[n][];
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                var input=File.Read(h);
                var row=Rows[h]=new Flow[input.Length];
                for (int i=0;i<row.Length;i++) row[i]=new(input[i].Destination,input[i].Workers);
            }
            foreach (var (h,i,range) in _ranges) Rows[h][i]=Rows[h][i] with { Range=range };
            _ranges.Clear();
        }
    }

    // Only the active tier needs editable history. The opening can write
    // directly from the pay-adjusted offer rows before Market merges sites.
    internal void FinishTier(int n,CancellationToken token)
    {
        if (Corridors!=null && TravelTable.Large(n)) _tiers[_tier-1].Save(n,token);
    }

    public void Dispose()
    {
        foreach (var tier in _tiers) tier.File?.Dispose();
    }

    private static Flow Trial(Flow prior, double raw, double step)
    {
        double budget = Commute.HiringLimit;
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
                return new(prior.Slot,x*(1-.2*step));
            b.Low = x;
            b.Affordable = raw;
            if (b.High-x <= .001 || budget-raw <= .001) return prior;
        }
        // Safeguarded interpolation. Always test the resulting quantity
        // against the whole network, including other origins and shopping.
        double fraction = Math.Clamp((budget-b.Affordable)/(b.Excessive-b.Affordable),.05,.95);
        return new(prior.Slot,b.Low+(b.High-b.Low)*fraction,b);
    }

    // Before Market collapses office and ordinary slots, keep only the
    // accepted quantities in next round's history. Dormant brackets follow.
    internal void Reconcile(int h,(int Destination,double Workers)[] accepted)
    {
        var tier=_tiers[_tier-1];
        if (tier.Initial!=null)
        {
            // Accept updates the original array before filtering zero grants.
            if (!ReferenceEquals(tier.Initial[h],accepted)) throw new InvalidOperationException("Hiring history mismatch.");
            return;
        }
        var row=tier.Rows![h];
        for (int i=0;i<accepted.Length;i++)
        {
            if (row[i].Slot!=accepted[i].Destination) throw new InvalidOperationException("Hiring history mismatch.");
            row[i]=row[i] with { Amount=accepted[i].Workers };
        }
    }

    internal TrafficDemand.Allocation Allocate(WorkAccess plan, double[] workers, double[] capacities,
        Func<int,int> site, Func<int,int,bool> eligible, Func<int,int,double> cost,
        double tau, CancellationToken token, WorkNetwork? network = null, List<PriorityBid>? priority=null, PayBids? bids=null)
    {
        var tier = _tiers[_tier++];
        int n = workers.Length, m = capacities.Length;
        tier.Restore(n,token);
        var rows = tier.Rows;
        if (rows == null)
        {
            // Priority seeds the initial assignment. Later rounds must still
            // cut quantities whose own demand made the commute infeasible.
            var initial = TrafficDemand.AllocateCapacity(workers,capacities,eligible,cost,tau,token,repair:true,priority,bids);
            AllocationStep(initial.Residual,null);
            if (Corridors!=null && TravelTable.Large(n))
                tier.Initial=((int,double)[][])initial.ByOrigin.Clone();
            else tier.Rows = initial.ByOrigin.Select(row => row.Select(p => new Flow(p.Destination,p.Workers)).ToArray()).ToArray();
            return initial;
        }

        // Reserve only still-eligible contracts. Track the changing worker
        // margin of the general tier after restricted jobs have been filled.
        var priorRows = network?.Coordinate==true && Corridors==null ? new double[n][] : null;
        var byHome = new double[n];
        var bySlot = new double[m];
        var bound = new bool[n][];
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[h];
            if (priorRows!=null) priorRows[h]=new double[row.Length];
            for (int i=0; i<row.Length; i++)
            {
                var old = row[i];
                if (priorRows!=null) priorRows[h][i]=old.Amount;
                int k = old.Slot;
                int j = site(k);
                if (Clearing)
                {
                    // History here contains the pay-accepted bids across
                    // all skill groups, not the preceding feedback round.
                    double secured=old.Amount>0 && eligible(h,k) ? old.Amount*Corridors!.Share(h,j) : 0;
                    row[i]=old with { Amount=secured };
                    byHome[h]+=secured;
                    bySlot[k]+=secured;
                    if (old.Range!=null) (bound[h] ??= new bool[m])[k]=true;
                    continue;
                }
                double previous = _before!.Cost(h,j).Total;
                // Trial quantities generated the prior route split. Observe
                // its price before rerouting. Inverting smoothed OD times
                // would mistake a change of path for a change in delay.
                double raw = network?.Raw(h,j,previous:true) ??
                    (previous + (plan.Cost(h,j).Total-previous)/_weight);
                if (!eligible(h,k))
                {
                    if (old.Amount > 0)
                        row[i] = network?.Coordinate==true && raw<=Commute.HiringLimit
                            ? new(k,0) : new(k,0,new Bracket { High=old.Amount, Excessive=raw });
                    continue;
                }
                var trial = Trial(old,raw,network?.HiringStep(h,j) ?? 1);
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
            bids?.Reserve(h,row.Length);
            for (int i=0; i<row.Length; i++)
            {
                var p = row[i];
                int k = p.Slot;
                if (p.Amount <= 0) continue;
                double amount = p.Amount * Math.Min(scale,Scale(capacities[k],bySlot[k]));
                row[i] = p with { Amount=amount };
                bids?.Book(h,k,amount);
            }
            bids?.Secure(h);
            for (int i=0;i<row.Length;i++)
            {
                var p=row[i];
                if (p.Amount<=0) continue;
                int k=p.Slot;
                double amount=bids?.Secured(h,k) ?? p.Amount;
                row[i]=p with { Amount=amount };
                remaining[h] = Math.Max(0,remaining[h]-amount);
                openings[k] = Math.Max(0,openings[k]-amount);
                if (!Clearing) Retained += amount;
            }
        }

        bool Open(int h,int k) => (bound[h] == null || !bound[h][k]) && eligible(h,k)
            && (!Clearing || Corridors!.Open(h,site(k)));
        Checkpoint("retention");
        var fill = TrafficDemand.AllocateCapacity(remaining,openings,Open,cost,tau,token,repair:!Clearing,bids:bids);
        bool retryRoads=Clearing && Corridors!.Refill(fill,site,token,bids);
        void Review(TrafficDemand.Allocation offers)
        {
            // A simultaneous cut can leave another feasible opening.
            // Keep those workers unresolved rather than declaring a shortage.
            for (int h=0;h<n;h++)
            {
                if (offers.Unmatched[h]<=P.Solver.Tolerance) continue;
                for (int k=0;k<m;k++)
                {
                    if (offers.Vacant[k]<=P.Solver.Tolerance || !Open(h,k) ||
                        bids!=null && bids.Room(h,k)<=P.Solver.Tolerance) continue;
                    offers.Residual[h]+=offers.Unmatched[h];
                    offers.Unmatched[h]=0;
                    break;
                }
            }
        }
        if (retryRoads) Review(fill);
        if (Clearing) Checkpoint("corridor refill");
        Checkpoint("residual allocation");
        AllocationStep(fill.Residual,null);
        double before=Deferred;
        var prior = new double[m];
        var counts = new double[m];
        var bounds = new Bracket?[m];
        var columns = new double[m];
        var active = new List<int>();
        var dormant = new List<Flow>();
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            if (priorRows!=null)
                for (int i=0;i<rows[h].Length;i++) prior[rows[h][i].Slot]=priorRows[h][i];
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
                if (priorRows!=null && w>prior[k])
                {
                    double held=(w-prior[k])*(1-network!.HiringStep(h,site(k)));
                    // Leave the opening vacant and the worker unresolved.
                    // Never scale a mandatory reduction back up.
                    w-=held;
                    fill.Vacant[k]+=held;
                    fill.Residual[h]+=held;
                    Deferred+=held;
                    Hold(h,site(k),counts[k]-prior[k],held);
                }
                output[i] = (k,w);
                history[i] = new Flow(k,w,bounds[k]);
                columns[k] += w;
                hired += w;
                counts[k] = 0;
                bounds[k] = null;
            }
            if (priorRows!=null)
                foreach (var p in rows[h]) prior[p.Slot]=0;
            dormant.CopyTo(history,active.Count);
            dormant.Clear();
            active.Clear();
            rows[h] = history;
            fill.ByOrigin[h] = output;
            fill.Assigned[h] = hired;
            Check(workers[h],hired+fill.Residual[h]+fill.Unmatched[h]);
        }
        // A simultaneous road cut can return jobs after the first
        // refill. Give remaining workers one last pass on open routes.
        // The earlier delay-only control still retries stable routes.
        Checkpoint("coordinate growth");
        if (Deferred-before>1e-7 || retryRoads && fill.Residual.Any(w=>w>P.Solver.Tolerance))
        {
            for (int h=0;h<n;h++) remaining[h]=fill.Unmatched[h]+fill.Residual[h];
            bool Stable(int h,int k) => Open(h,k) && (Clearing || network!.HiringStep(h,site(k))==1);
            var retry=TrafficDemand.AllocateCapacity(remaining,fill.Vacant,Stable,cost,tau,token,repair:false,bids:bids);
            if (Clearing && Corridors!.Refill(retry,site,token,bids)) Review(retry);
            AllocationStep(retry.Residual,retry.Assigned);
            MergeRetry(fill,retry,workers,rows,columns,Clearing);
            Checkpoint(Clearing ? "second corridor refill" : "stable refill");
            fill=fill with { Vacant=retry.Vacant };
        }
        for (int k=0; k<m; k++) Check(capacities[k],columns[k]+fill.Vacant[k]);
        return fill;
    }

    // Keep positive slots first and dormant price brackets last. This
    // order is also used to reconcile the worker's pay decision.
    private static void MergeRetry(TrafficDemand.Allocation fill,TrafficDemand.Allocation retry,
        double[] workers,Flow[][] rows,double[] columns,bool clearing)
    {
        var index=new int[columns.Length];
        var extra=new List<Flow>();
        for (int h=0;h<rows.Length;h++)
        {
            if (retry.Assigned[h]<=0 && !clearing) continue;
            var row=rows[h];
            int used=fill.ByOrigin[h].Length;
            for (int i=0;i<used;i++) index[row[i].Slot]=i+1;
            foreach (var (k,w) in retry.ByOrigin[h])
            {
                if (index[k]>0)
                {
                    int i=index[k]-1;
                    row[i]=row[i] with { Amount=row[i].Amount+w };
                }
                else extra.Add(new(k,w));
                columns[k]+=w;
            }
            if (extra.Count>0)
            {
                var merged=new Flow[row.Length+extra.Count];
                Array.Copy(row,merged,used);
                extra.CopyTo(merged,used);
                Array.Copy(row,used,merged,used+extra.Count,row.Length-used);
                used+=extra.Count;
                extra.Clear();
                row=rows[h]=merged;
                fill.ByOrigin[h]=new (int,double)[used];
            }
            for (int i=0;i<used;i++)
            {
                fill.ByOrigin[h][i]=(row[i].Slot,row[i].Amount);
                index[row[i].Slot]=0;
            }
            fill.Assigned[h]+=retry.Assigned[h];
            double left=retry.Unmatched[h]+retry.Residual[h];
            fill.Residual[h]=clearing ? retry.Residual[h] : Math.Min(left,fill.Residual[h]+retry.Residual[h]);
            fill.Unmatched[h]=left-fill.Residual[h];
            Check(workers[h],fill.Assigned[h]+left);
        }
    }

    private static void Check(double stock,double total)
    {
        if (!double.IsFinite(total) || Math.Abs(stock-total)>Math.Max(1e-7,1e-10*stock))
            throw new InvalidOperationException("Fractional hiring exceeds a tier margin.");
    }
}
