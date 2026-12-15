using P = Megablock.SimulationParameters;
namespace Megablock;

/// <summary>Daily vehicle journeys on one directed boulevard edge. Fractional vehicles are expected.</summary>
public struct EdgeVolume
{
    public double WorkOut;
    public double WorkBack;
    public double ShopOut;
    public double ShopBack;

    public double Daily => WorkOut + WorkBack + ShopOut + ShopBack;
}

public readonly record struct TrafficStamp(int Geometry, int Demand)
{
    public static TrafficStamp Capture(CityDocument city, TemplateLibrary library, TrafficSettings settings) =>
        new(GeometryOf(city, library), DemandOf(settings));

    public static int DemandOf(TrafficSettings settings)
    {
        var hash = 17;
        hash = Mix(hash, settings.EmployedResidentPercent);
        hash = Mix(hash, settings.WorkplaceAttendancePercent);
        hash = Mix(hash, settings.ShoppingVisitsPercent);
        hash = Mix(hash, settings.WorkCarModePercent);
        hash = Mix(hash, settings.ShoppingCarModePercent);
        hash = Mix(hash, settings.WorkOccupantsPerVehicle);
        hash = Mix(hash, settings.ShoppingOccupantsPerVehicle);
        hash = Mix(hash, settings.TauWorkSeconds);
        hash = Mix(hash, settings.TauShopSeconds);
        hash = Mix(hash, settings.AccessSeconds);
        hash = Mix(hash, settings.IntrablockSeconds);
        hash = Mix(hash, settings.BoulevardSpeedKmh);
        hash = Mix(hash, settings.ShoppingReturnDelayHours);
        foreach (var curve in new[] { settings.ToWork, settings.FromWork, settings.Shopping })
            foreach (double value in curve) hash = Mix(hash, value);
        return hash;
    }

    public static int GeometryOf(CityDocument city, TemplateLibrary library)
    {
        var hash = 17;
        foreach (var placement in city.Placements.OrderBy(item => item.X).ThenBy(item => item.Y).ThenBy(item => item.TemplateId, StringComparer.Ordinal))
        {
            hash = Mix(hash, placement.X);
            hash = Mix(hash, placement.Y);
            hash = Mix(hash, placement.Symmetry);
            hash = Mix(hash, placement.TemplateId);
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            hash = Mix(hash, template.Width);
            hash = Mix(hash, template.Height);
            hash = Mix(hash, template.Revision);
            hash = Mix(hash, template.Stats.PopulationCapacity);
            hash = Mix(hash, template.Stats.Jobs);
            hash = Mix(hash, template.Stats.CommercialFloorM2);
            hash = Mix(hash, template.Stats.Parking.GetHashCode());
            if (template.Stats.UsableFloorBySize is { } area)
            {
                hash = Mix(hash,area.Compact);
                hash = Mix(hash,area.Standard);
                hash = Mix(hash,area.Family);
            }
            if (template.Stats.Dwellings is double homes) hash = Mix(hash,homes);
            if (template.Stats.DwellingsBySize is { } dwellings)
            {
                hash = Mix(hash,dwellings.Compact);
                hash = Mix(hash,dwellings.Standard);
                hash = Mix(hash,dwellings.Family);
            }
            if (placement.Stock is { } stock)
            {
                if (stock.Density is { } density)
                {
                    hash = Mix(hash, density.Housing);
                    hash = Mix(hash, density.Employment);
                }
                hash = Mix(hash, stock.BuiltResidents);
                hash = Mix(hash, stock.BuiltJobs.Total);
                hash = Mix(hash, stock.BuiltJobs.GetHashCode());
                hash = Mix(hash, stock.Residents);
                hash = Mix(hash, stock.ActiveJobs.Total);
                hash = Mix(hash, stock.ActiveJobs.Office);
                hash = Mix(hash, stock.ActiveJobs.Commercial);
                hash = Mix(hash, stock.Skills.QualifiedShare);
                hash = Mix(hash, stock.Skills.RequiredShare);
                if (stock.Skills.WorkerWeights.HasValue || stock.Skills.JobWeights.HasValue)
                    hash = Mix(hash,stock.Skills.GetHashCode());
                if (stock.Labour is { } labour)
                {
                    hash = Mix(hash, labour.Share);
                    hash = Mix(hash, labour.CityPercent);
                    if (labour.Remaining.HasValue) hash = Mix(hash,labour.Remaining.GetHashCode());
                }
            }
        }

        foreach (var road in city.PerimeterRoads) hash = Mix(hash, road.GetHashCode());
        if (city.Infrastructure.Edges.Any(e => e.Kind is InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad))
        {
            foreach (var link in city.Infrastructure.Links())
                if (link.Kind is InfrastructureKind.Highway or InfrastructureKind.SurfaceRoad) hash = Mix(hash,link.GetHashCode());
            foreach (var junction in city.HighwayJunctions)
            {
                hash = Mix(hash, (junction.X, junction.Y, junction.Kind).GetHashCode());
                hash = Mix(hash, junction.Turns?.Length ?? -1);
                foreach (var turn in junction.Turns ?? []) hash = Mix(hash, turn.GetHashCode());
            }
            foreach (var exit in city.HighwayExits) hash = Mix(hash,exit.GetHashCode());
        }
        return hash;
    }

    private static int Mix(int hash, int value) => unchecked(hash * 397 ^ value);
    private static int Mix(int hash, double value) => Mix(hash, value.GetHashCode());
    private static int Mix(int hash, string value) => Mix(hash, StringComparer.Ordinal.GetHashCode(value));
}

public static partial class TrafficDemand
{
    static partial void Proposals(int iteration,int count);
    static partial void AuditWeights(int origin,double[] jobs,Func<int,int,bool> allowed,
        Func<int,int,double> cost,double tau,List<(int Destination,double Weight)> weights);
    private const double Tolerance = P.Solver.Tolerance;
    private const int IterationLimit = P.Solver.IterationLimit;

    public static TrafficParcel[] CaptureParcels(CityDocument city, TemplateLibrary library)
    {
        var parcels = new List<TrafficParcel>(city.Placements.Count);
        foreach (var placement in city.Placements)
        {
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            var (width, height) = BlockSymmetry.OrientedSize(template.Width, template.Height, placement.Symmetry);
            var stats = template.Stats;
            parcels.Add(new TrafficParcel(
                placement.X,
                placement.Y,
                width,
                height,
                placement.Stock?.Residents ?? stats.PopulationCapacity,
                placement.Stock?.ActiveJobs.Total ?? stats.Jobs,
                stats.CommercialFloorM2 * (placement.Stock != null && stats.CommercialJobs > 0
                    ? placement.Stock.ActiveJobs.Commercial / stats.CommercialJobs : 1))
                {
                    Skills = placement.Stock?.Skills ?? default,
                    ResidentWorkerShare = placement.Stock?.Labour is { } local &&
                        local.CityPercent == city.Traffic.EmployedResidentPercent ? local.Share : null
                });
        }

        return parcels.ToArray();
    }

    internal static double WorkTau(TrafficSettings settings) =>
        settings.TauWorkSeconds > 0 ? settings.TauWorkSeconds : 1200d;

    internal static Allocation AllocateWorkers(
        double[] workforce,
        double[] jobs,
        TravelTable outward,
        TrafficSettings settings,
        Func<int, int, bool> eligible,
        CancellationToken cancellation = default, bool repair = false, NeutralOffers? offers=null,bool deferSort=false,
        TurnWorkspace.ProposalScratch? scratch=null)
    {
        var tau = WorkTau(settings);
        return AllocateCapacity(workforce, jobs, eligible,
            (h,j) => outward[h][j], tau, cancellation, repair,offers:offers,deferSort:deferSort,scratch:scratch);
    }

    // Same frozen proposal / acceptance rule for rectangular markets. The unit
    // of both margins must agree (workers for employment, visits for retail).
    internal static Allocation AllocateCapacity(double[] workforce, double[] jobs,
        Func<int,int,bool> allowed, Func<int,int,double> cost, double tau,
        CancellationToken cancellation, bool repair, List<PriorityBid>? priority=null, PayBids? bids=null,
        NeutralOffers? offers=null,bool deferSort=false,
        TurnWorkspace.ProposalScratch? scratch=null,EmploymentCandidates? candidates=null,
        EmploymentCandidates.Restrictions? restrictions=null,bool completion=false,int priorPasses=0)
    {
        var count = workforce.Length;
        var remainingWorkers = (double[])workforce.Clone();
        var remainingJobs = (double[])jobs.Clone();
        // Debits precede open competition. Protect them from the optional
        // repair exchange, then return them through the ordinary trip ledger.
        List<PriorityBid>? granted=null;
        if (priority!=null)
            foreach (var (h,k,w) in priority)
            {
                double take=Math.Min(w,Math.Min(remainingWorkers[h],remainingJobs[k]));
                if (take<=Tolerance || !allowed(h,k)) continue;
                if (bids!=null)
                {
                    take=Math.Min(take,bids.Room(h,k));
                    if (take<=Tolerance) continue;
                    bids.Book(h,k,take);
                }
                remainingWorkers[h]-=take;
                remainingJobs[k]-=take;
                (granted??=new()).Add(new(h,k,take));
            }
        var trips = new AssignmentRows(count,jobs.Length);
        // A qualification pass can visit the same search margins many times.
        // Reuse scratch, preserving proposal order and the frozen job snapshot.
        using var proposals = new ProposalBuffer();
        scratch??=new TurnWorkspace.ProposalScratch();
        scratch.Prepare(count,jobs.Length,bids!=null);
        var weights=scratch.Weights;
        var demand=scratch.Demand;
        var factors=scratch.Factors;
        var open=scratch.Open;
        var decay=bids==null ? null : scratch.Decay;
        var proposed=bids==null ? null : scratch.Proposed;
        int OpenJobs()
        {
            if (candidates!=null) return candidates.Open(remainingJobs,Tolerance);
            int n=0;
            for (int j=0;j<remainingJobs.Length;j++)
                if (remainingJobs[j]>Tolerance) open[n++]=j;
            return n;
        }
        for (var iteration = 0; iteration < IterationLimit-priorPasses; iteration++)
        {
            using var pass=SimulationProfile.Stage("work proposals");
            proposals.Start();
            bool direct=iteration==0 && (offers!=null || bids!=null);
            bool repeat=bids!=null && iteration>0;
            if (repeat) bids!.BeginRepeat(remainingJobs);
            int initialCount=0;
            int vacancies=OpenJobs();
            long potential=0,visited=0,reused=0;
            Array.Clear(demand,0,jobs.Length);
            for (var origin = 0; origin < count; origin++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (remainingWorkers[origin] <= Tolerance)
                    continue;
                if (bids!=null && iteration>0)
                {
                    if (!proposed![origin] || vacancies==0) continue;
                    initialCount=checked(initialCount+bids.Repeat(origin,remainingWorkers[origin],demand));
                    continue;
                }
                weights.Clear();
                var sum = 0d;
                bool sample=!completion && candidates is { Target:>0 } && bids!=null && offers==null;
                int weighted=0;
                if (offers!=null && vacancies>0)
                {
                    foreach (var offer in offers.For(origin))
                    {
                        double available=remainingJobs[offer.Job];
                        if (available<=Tolerance) continue;
                        if (decay!=null) decay[offer.Job]=offer.Decay;
                        double weight=available*offer.Decay;
                        if (weight<=0) continue;
                        weights.Add((offer.Job,weight));
                        sum+=weight;
                    }
                }
                else if (candidates is { Priced:true } && restrictions is {} rules && bids!=null)
                {
                    potential+=vacancies;
                    sum=candidates.Weigh(origin,remainingJobs,tau,rules,open,decay!,ref visited,ref reused,out weighted);
                }
                else
                {
                    var scan=new EmploymentCandidates.Scan(candidates,origin,open,vacancies);
                    potential+=vacancies;
                    while (scan.Next(out int destination))
                    {
                        visited++;
                        if (!allowed(origin,destination)) continue;
                        double factor=Gravity(1,cost(origin,destination),tau);
                        var weight=remainingJobs[destination]*factor;
                        if (decay!=null) decay[destination]=factor;
                        if (weight <= 0d) continue;
                        if (sample) open[weighted++]=destination;
                        else weights.Add((destination, weight));
                        sum += weight;
                    }
                }

                if (iteration==0 && offers!=null) AuditWeights(origin,remainingJobs,allowed,cost,tau,weights);
                if (sum <= 0d)
                    continue;
                if (direct)
                {
                    if (bids==null)
                    {
                        trips.Propose(origin,weights,remainingWorkers[origin],sum,demand);
                        initialCount=checked(initialCount+weights.Count);
                    }
                    else
                    {
                        if (weighted>0)
                            SampleWork(origin,weights,sum,remainingJobs,decay!,open.AsSpan(0,weighted),
                                sample ? candidates!.Target : 0);
                        bids.Propose(origin,weights,remainingWorkers[origin],proposals.Pending,decay);
                        proposed![origin]=true;
                        trips.ProposeBids(origin,proposals.Pending,demand);
                        initialCount=checked(initialCount+proposals.Pending.Count);
                        proposals.Pending.Clear();
                    }
                    continue;
                }
                int first=proposals.Pending.Count;
                foreach (var (destination, weight) in weights)
                    proposals.Pending.Add((origin, destination, remainingWorkers[origin] * weight / sum));
                for (int k=first;k<proposals.Pending.Count;k++)
                {
                    var p=proposals.Pending[k];
                    demand[p.Destination]+=p.Amount;
                }
                if (iteration==0) trips.Expect(origin,proposals.Pending.Count-first);
                proposals.FlushIfFull();
            }

            int proposalCount=direct || repeat ? initialCount : proposals.Count;
            if (repeat) SimulationProfile.Count("grouped repeat bids",proposalCount);
            if (candidates!=null && iteration==0)
            {
                SimulationProfile.Count("open worker slot pairs",potential);
                SimulationProfile.Count("indexed proposal candidates",visited);
                SimulationProfile.Count("reused work gravity factors",reused);
            }
            SimulationProfile.Count("work offers",proposalCount);
            Proposals(iteration,proposalCount);
            if (proposalCount==0) break;
            pass.Next("work acceptance");
            for (int j=0;j<jobs.Length;j++)
                factors[j]=demand[j]>0 ? Math.Min(1d,remainingJobs[j]/demand[j]) : 0;
            var accepted = 0d;
            if (direct) accepted=trips.AcceptFirst(factors,remainingWorkers,remainingJobs,cancellation,bids);
            else if (repeat) accepted=bids!.AcceptRepeat(factors,remainingWorkers,remainingJobs,trips,cancellation);
            else proposals.Accept((h,j,amount) =>
            {
                var take = amount * factors[j];
                if (take <= 0d) return;
                bids?.Book(h,j,take);
                accepted += take;
                trips.Add(h,j,take);
                remainingWorkers[h] = Math.Max(0d, remainingWorkers[h] - take);
                remainingJobs[j] = Math.Max(0d, remainingJobs[j] - take);
            },cancellation);

            if (accepted <= Tolerance)
                break;
        }

        if (!completion && bids!=null && candidates is { Complete:true })
            CompleteSample(remainingWorkers,remainingJobs,allowed,cost,tau,cancellation,bids,candidates,trips,scratch,restrictions);
        using var finish=SimulationProfile.Stage("job exchanges");
        var recovered = repair
            ? WorkAccess.Exchange(trips, remainingWorkers, remainingJobs, allowed, cost, cancellation,bids,offers,candidates)
            : 0;
        finish.Next("work rows");
        if (granted!=null)
            foreach (var (h,k,w) in granted)
                trips.Add(h,k,w);
        var assigned = new double[count];
        var unmatched = new double[count];
        var residual = new double[count];
        int stillOpen=OpenJobs();
        var byOrigin = new (int Destination, double Workers)[count][];
        for (var origin = 0; origin < count; origin++)
        {
            byOrigin[origin] = trips.Finish(origin,out assigned[origin],deferSort);
            var left = remainingWorkers[origin];
            if (left <= Tolerance)
            {
                residual[origin] = left;
                continue;
            }
            var reachable = false;
            var scan=new EmploymentCandidates.Scan(candidates,origin,open,stillOpen);
            while (scan.Next(out int destination))
            {
                if (allowed(origin, destination) &&
                    (bids==null || bids.Room(origin,destination)>Tolerance))
                {
                    reachable = true;
                    break;
                }
            }

            if (reachable)
                residual[origin] = left;
            else
                unmatched[origin] = left;
        }

        return new Allocation(assigned, unmatched, residual, remainingJobs, byOrigin, recovered);
    }

    internal static ShoppingPlan AllocateShopping(
        double[] demand,
        IReadOnlyList<TrafficParcel> parcels,
        TravelTable outward,
        TravelTable homeward,
        TrafficSettings settings)
    {
        var count = demand.Length;
        var tau = settings.TauShopSeconds > 0 ? settings.TauShopSeconds : 480d;
        var unmet = new double[count];
        var byOrigin = new (int Destination, double Visits)[count][];
        for (var origin = 0; origin < count; origin++)
        {
            var list = new List<(int Destination, double Visits)>();
            if (demand[origin] <= Tolerance)
            {
                byOrigin[origin] = Array.Empty<(int, double)>();
                continue;
            }

            var weights = new List<(int Destination, double Weight)>();
            var sum = 0d;
            for (var destination = 0; destination < count; destination++)
            {
                var floor = parcels[destination].CommercialFloorM2;
                if (floor <= Tolerance || !RoundTrip(outward, homeward, origin, destination))
                    continue;
                var weight = Gravity(floor, outward[origin][destination], tau);
                if (weight <= 0d)
                    continue;
                weights.Add((destination, weight));
                sum += weight;
            }

            if (sum <= 0d)
            {
                unmet[origin] = demand[origin];
                byOrigin[origin] = Array.Empty<(int, double)>();
                continue;
            }

            foreach (var (destination, weight) in weights)
            {
                var visits = demand[origin] * weight / sum;
                if (visits <= Tolerance)
                    continue;
                list.Add((destination, visits));
            }

            list.Sort((left, right) => right.Visits.CompareTo(left.Visits));
            byOrigin[origin] = list.ToArray();
        }

        return new ShoppingPlan(unmet, byOrigin);
    }

    internal static double Vehicles(double people, double firstPercent, double carPercent, double occupancy)
    {
        if (people <= 0d || occupancy <= 0d)
            return 0d;
        return people
            * Math.Clamp(firstPercent, 0d, 100d) / 100d
            * Math.Clamp(carPercent, 0d, 100d) / 100d
            / occupancy;
    }

    private static bool RoundTrip(TravelTable outward, TravelTable homeward, int origin, int destination) =>
        !double.IsPositiveInfinity(outward[origin][destination]) && !double.IsPositiveInfinity(homeward[origin][destination]);

    internal static double Gravity(double attraction, double seconds, double tau)
    {
        if (attraction <= 0d || tau <= 0d || double.IsInfinity(seconds))
            return 0d;
        var decay = Math.Exp(-seconds / tau);
        return double.IsFinite(decay) ? attraction * decay : 0d;
    }

    internal readonly record struct Allocation(
        double[] Assigned,
        double[] Unmatched,
        double[] Residual,
        double[] Vacant,
        (int Destination, double Workers)[][] ByOrigin,
        double Recovered);

    internal readonly record struct ShoppingPlan(
        double[] Unmet,
        (int Destination, double Visits)[][] ByOrigin);
}
