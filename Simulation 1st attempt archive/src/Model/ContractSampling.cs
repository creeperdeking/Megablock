namespace Megablock;

public static partial class TrafficDemand
{
    private static void CompleteSample(double[] workers,double[] jobs,Func<int,int,bool> allowed,
        Func<int,int,double> cost,double tau,CancellationToken token,PayBids bids,
        EmploymentCandidates candidates,AssignmentRows trips,TurnWorkspace.ProposalScratch scratch,
        EmploymentCandidates.Restrictions? restrictions)
    {
        if (candidates.Open(jobs,Tolerance)==0) return;
        using var stage=SimulationProfile.Stage("complete sampled bids");
        double[]? waiting=null;
        for (int h=0;h<workers.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (workers[h]<=Tolerance) continue;
            var scan=new EmploymentCandidates.Scan(candidates,h,null,0);
            while (scan.Next(out int k))
            {
                if (!allowed(h,k) || bids.Room(h,k)<=Tolerance) continue;
                (waiting??=new double[workers.Length])[h]=workers[h];
                break;
            }
        }
        if (waiting==null) return;
        int passes=0;
        // Only the first dense pass pools bids. Charge it to the existing
        // iteration budget and reopen the remaining fine positions below.
        if (restrictions is {} rules && candidates.Priced && candidates.BidPools(jobs) is {} pools)
        {
            int offers=pools.Clear(workers,waiting,jobs,tau,token,bids,candidates,trips,scratch,rules);
            passes=1;
            Proposals(0,offers);
            SimulationProfile.Count("work offers",offers);
            if (!waiting.Any(w=>w>Tolerance) || candidates.Open(jobs,Tolerance)==0) return;
        }
        // The first auction has ended. Reuse its wage bookings, remaining
        // margins and scratch. Rebuild the vacancy mask, keep the full wage
        // index and disable sampling and recursion. Exchanges and road
        // grants still apply only once to the combined assignment.
        var fill=AllocateCapacity(waiting,jobs,allowed,cost,tau,token,false,bids:bids,scratch:scratch,
            candidates:candidates,restrictions:restrictions,completion:true,priorPasses:passes);
        Array.Copy(fill.Vacant,jobs,jobs.Length);
        for (int h=0;h<workers.Length;h++)
        {
            if (waiting[h]==0) continue;
            workers[h]=fill.Unmatched[h]+fill.Residual[h];
            foreach (var (k,w) in fill.ByOrigin[h]) trips.Add(h,k,w);
        }
    }

    // Use the same draw for a pair on every repricing and retry. A change
    // elsewhere in the row cannot shift the sequence for all later slots.
    private static double Draw(int home,int slot)
    {
        unchecked
        {
            uint x=(uint)home*0x9e3779b9u+(uint)slot+1;
            x=(x^(x>>16))*0x7feb352du;
            x=(x^(x>>15))*0x846ca68bu;
            return ((x^(x>>16))+.5)/4294967296.0;
        }
    }

    // The full gravity sum fixes the inclusion threshold. Store only slot
    // IDs and decay while summing, then materialize selected offers in order.
    private static void SampleWork(int home,List<(int Destination,double Weight)> weights,
        double sum,double[] openings,double[] decay,ReadOnlySpan<int> slots,int target)
    {
        bool sample=target>0 && slots.Length>target && double.IsFinite(sum);
        double threshold=sample ? sum/target : 0;
        foreach (int k in slots)
        {
            double w=openings[k]*decay[k];
            if (w<threshold)
            {
                if (w<threshold*Draw(home,k)) continue;
                // Keep the inverse probability correction on repeat passes.
                w=threshold;
                decay[k]=w/openings[k];
            }
            weights.Add((k,w));
        }
        // If every draw missed, no decay has changed. Restore the full row.
        if (weights.Count==0)
            foreach (int k in slots) weights.Add((k,openings[k]*decay[k]));
        if (sample) SimulationProfile.Count("sampled out work offers",slots.Length-weights.Count);
    }
}
