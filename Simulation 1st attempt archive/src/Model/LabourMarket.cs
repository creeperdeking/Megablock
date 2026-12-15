using P = Megablock.SimulationParameters;

namespace Megablock;

// One assignment at frozen prices and route shares. Only the returned
// payroll, choices and employment can supply trade or the final census.
internal static class LabourMarket
{
    internal static (Employment Jobs,Payroll Pay) Clear(int sites,bool tiers,FractionalHiring? hiring,
        Func<Payroll,Employment> match,CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("labour market");
        Payroll NewPay() => new(sites) { Choices=tiers ? new ChoiceLedger(sites) : null };
        var pay=NewPay();
        Employment jobs;
        using (SimulationProfile.Stage("employment matching"))
            jobs=match(pay);
        if (!tiers || hiring?.Corridors is not { } roads) return (jobs,pay);

        // Secure all tiers together before offering spare capacity. At most
        // one additional matching pass, with a fresh ledger for all tiers.
        using var clearance=SimulationProfile.Stage("road capacity");
        SimulationProfile.Count("joint road checks");
        if (roads.Prepare(jobs.Workplaces,jobs.Assigned.Sum(),token))
        {
            token.ThrowIfCancellationRequested();
            SimulationProfile.Count("constrained markets");
            hiring.BeginClearing();
            pay=NewPay();
            clearance.Next("cleared employment matching");
            jobs=match(pay);
        }
        return (jobs with { Corridors=roads.Report(jobs.Assigned.Sum()) },pay);
    }

    // One simultaneous batch for a single qualification tier. Release each
    // rejection to the same wage pool, home and slot before checking whether
    // another bid is still possible. The caller allows one retry at most.
    internal static bool Refill(CorridorBudget roads,TrafficDemand.Allocation offers,
        Func<int,int> site,Func<int,int,bool> open,PayBids? bids,CancellationToken token,
        EmploymentCandidates? candidates=null)
    {
        if (!offers.Assigned.Any(x=>x>0)) return false;
        void Release(int h,int k,double cut)
        {
            bids?.Book(h,k,-cut);
            offers.Assigned[h]-=cut;
            offers.Unmatched[h]+=cut;
            offers.Vacant[k]+=cut;
        }
        if (!roads.Refill(offers.ByOrigin,site,Release,token)) return false;
        candidates?.Open(offers.Vacant,P.Solver.Tolerance);
        for (int h=0;h<offers.Unmatched.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (offers.Unmatched[h]<=P.Solver.Tolerance) continue;
            var scan=new EmploymentCandidates.Scan(candidates,h,null,offers.Vacant.Length);
            while (scan.Next(out int k))
            {
                if (offers.Vacant[k]<=P.Solver.Tolerance || !open(h,k) ||
                    bids!=null && bids.Room(h,k)<=P.Solver.Tolerance) continue;
                offers.Residual[h]+=offers.Unmatched[h];
                offers.Unmatched[h]=0;
                break;
            }
        }
        return true;
    }
}
