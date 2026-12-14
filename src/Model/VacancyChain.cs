namespace Megablock;

/// <summary>Second-pass grants only. Arrivals and workers are already
/// included in growth. NewPositions is the subset using planned jobs.</summary>
public readonly record struct VacancyChain(double Offered,double Taken,double Arrivals,double Workers,double NewPositions)
{
    public static VacancyChain operator +(VacancyChain a,VacancyChain b) => new(a.Offered+b.Offered,
        a.Taken+b.Taken,a.Arrivals+b.Arrivals,a.Workers+b.Workers,a.NewPositions+b.NewPositions);
}

public sealed partial class DevelopmentPlan
{
    // One census after local moves, retirement exits and ordinary admissions.
    // No new rent step, second move, or release of a worker's former job.
    private static bool ReleaseHomes(Site[] sites,EmploymentFeedback feedback,PopulationProfile seed,
        double participation,double householdSize,CancellationToken token)
    {
        bool any=false;
        for (int i=0;i<sites.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var site=sites[i];
            double departed=site.Out+site.RetiredExits;
            if (departed<=Epsilon || site.Supply is not { } supply ||
                feedback.Census![i] is not { } census || feedback.Population![i] is not { } before) continue;
            double admitted=Levels.From(site.Entries).Total/participation;
            double residents=site.Residents-site.Out-site.RetiredExits+site.In+admitted;
            var profile=site.Blend(before,seed,admitted);
            double available=supply.Release(profile,seed,residents,departed,census.Homes.Response,householdSize);
            if (available<=Epsilon) continue;
            site.Chain=new(available,0,0,0,0);
            any=true;
        }
        return any;
    }

    private sealed partial class Homes
    {
        internal double Release(PopulationProfile? profile,PopulationProfile seed,double residents,
            double departed,SharingResponse sharing,double householdSize)
        {
            var supply=Supply;
            var mix=profile==null ? null : HouseholdMix.Estimate(profile,residents).WithResponse(profile,sharing);
            if (mix is { UnsupportedYouth: >0 }) return 0;
            var demand=mix==null ? default : HomeMix.Demand(mix);
            double limit=Math.Min(departed,_used.Sum()-demand.Total);
            if (limit<=Epsilon) return 0;

            // Intersect the vacant inventory with the original incumbent
            // reservations by size. Subtract vacancies already on offer.
            var spare=LocalFit.Match(demand,supply).Spare;
            double Free(int k,double vacant,double held) =>
                Math.Min(held,Math.Max(0,vacant-Math.Max(0,Inventory(k)-_used[k])));
            double small=Free(0,spare.Compact,_incumbents.Compact);
            double medium=Free(1,spare.Standard,_incumbents.Standard);
            double large=Free(2,spare.Family,_incumbents.Family);
            double total=small+medium+large;
            if (total<=Epsilon) return 0;
            limit=Math.Min(limit,total);

            // Blending cohorts can change sharing rates. Respect the final
            // census as well as one home per incoming reference household.
            bool Fits(double units)
            {
                double people=residents+units*householdSize;
                var ages=profile?.AddResidents(residents,people) ?? seed;
                var next=HouseholdMix.Estimate(ages,people).WithResponse(ages,sharing);
                return next.Homes<=supply.Total;
            }
            // With no remaining households or price response the entrant
            // conversion already uses exactly this seed. Avoid a second
            // round trip through floating-point household counts.
            if ((profile!=null || sharing!=default) && !Fits(limit))
            {
                double low=0,high=limit;
                for (int step=0;step<24;step++)
                {
                    double mid=(low+high)/2;
                    if (Fits(mid)) low=mid;
                    else high=mid;
                }
                limit=low;
            }
            if (limit<=Epsilon) return 0;
            double share=limit/total;
            _released=[small*share,medium*share,large*share];
            return limit;
        }

        // A replacement consumes an already reserved home. Keep the
        // reservation in _used for demolition and subdivision protection.
        internal double Released(int size) => _released?[size] ?? 0;
        internal double Replace(int size,double bid,double wanted)
        {
            if (_released==null || _ask[size]>bid+1e-12 || wanted<=Epsilon) return 0;
            double taken=Math.Min(wanted,_released[size]);
            _released[size]-=taken;
            return taken;
        }
    }
}
