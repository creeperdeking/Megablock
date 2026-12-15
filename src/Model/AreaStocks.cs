namespace Megablock;

// Quantities add across quarters. Rates are weighted by the population
// exposed to them. Complete economic reports stay in the area ledger.
internal static class AreaStocks
{
    internal static double Share(double part,double total) => total>0 ? Math.Clamp(part/total,0,1) : 0;
    internal static JobSites Sum(IEnumerable<JobSites> values) =>
        values.Aggregate(default(JobSites),(total,value)=>total+value);

    private static SharingResponse Sharing(BlockStock[] members)
    {
        double n=members.Sum(s=>s.Residents);
        double Mean(Func<SharingResponse,double> get) =>
            n>0 ? members.Sum(s=>get(s.Sharing)*s.Residents)/n : 0;
        return new(Mean(r=>r.Children),Mean(r=>r.Roommates),Mean(r=>r.Relatives)){ Trios=Mean(r=>r.Trios) };
    }

    private static RetirementWait Retirees(BlockStock[] members,double f=1) =>
        new(members.Sum(s=>s.RetirementWait.Singles)*f,members.Sum(s=>s.RetirementWait.Partners)*f)
            { Relatives=members.Sum(s=>s.RetirementWait.Relatives)*f };

    private static BusinessWait Businesses(BlockStock[] members,double f=1) =>
        new(Sum(members.Select(s=>s.BusinessWait.Unsupported)).Scale(f),
            Sum(members.Select(s=>s.BusinessWait.Idle)).Scale(f))
            { Loss=Sum(members.Select(s=>s.BusinessWait.Loss)).Scale(f) };

    internal static BlockStock Open(BlockStock stock,SimulationArea area,BlockStock[] original,double f)
    {
        var members=area.Members.Select(i=>original[i]).ToArray();
        // On a changed partition retain observable staffing and sales. Never
        // copy a whole area's census or job preferences to each new site.
        var last=stock.Last;
        if (last==null && members.Any(s=>s.Last!=null))
        {
            var reports=members.Where(s=>s.Last!=null).Select(s=>s.Last!).ToArray();
            last=Combine(reports);
            if (area.Quarter>=0) last=Portion(last,f,f,f,f,f);
        }
        return stock with { Last=last, Sharing=Sharing(members), BusinessWait=Businesses(members,f),
            RetirementWait=Retirees(members,f), Crowding=members.Sum(s=>s.Crowding)*f,
            PendingRemovalCapacity=members.Sum(s=>s.PendingRemovalCapacity)*f };
    }

    internal static BlockEmployment Portion(BlockEmployment r,double home,double worker,double job,double office,double retail)
    {
        var e=r.Economy;
        return new(r.Year,r.Workers*worker,r.Employed*worker,r.Unmatched*worker,r.Unresolved*worker,
            r.Positions*job,r.Filled*job,worker>0 ? r.MeanSeconds : null,r.QualifiedEmployed*worker,
            r.RequiredFilled*job,new(r.Departures.TooFar*worker,r.Departures.NoReturnPath*worker)
                { Children=r.Departures.Children*worker },
            e==null ? null : e with
            {
                OfficeFilled=e.OfficeFilled*office,RetailFilled=e.RetailFilled*retail,ResidentPayTotal=e.ResidentPayTotal*worker,
                VisitCapacity=e.VisitCapacity*retail,Customers=e.Customers*retail,VisitsRequested=e.VisitsRequested*home,
                VisitsServed=e.VisitsServed*home,Unmet=e.Unmet*home,Unresolved=e.Unresolved*home,
                RoadDenied=e.RoadDenied*home,BasketTotal=e.BasketTotal*home,ShopSeconds=e.ShopSeconds*home
            });
    }

    private static BlockEmployment Combine(BlockEmployment[] reports)
    {
        double employed=reports.Sum(r=>r.Employed);
        var e=reports.Select(r=>r.Economy).OfType<BlockEconomy>().ToArray();
        return new(reports[0].Year,reports.Sum(r=>r.Workers),employed,reports.Sum(r=>r.Unmatched),
            reports.Sum(r=>r.Unresolved),reports.Sum(r=>r.Positions),reports.Sum(r=>r.Filled),
            employed>0 ? reports.Sum(r=>r.Employed*(r.MeanSeconds??0))/employed : null,
            reports.Sum(r=>r.QualifiedEmployed),reports.Sum(r=>r.RequiredFilled),
            new(reports.Sum(r=>r.Departures.TooFar),reports.Sum(r=>r.Departures.NoReturnPath))
                { Children=reports.Sum(r=>r.Departures.Children) },
            e.Length==0 ? null : new(e.Average(x=>x.EffectiveOffices),e.Average(x=>x.Productivity),
                e.Average(x=>x.OfficePay),e.Sum(x=>x.OfficeFilled),e.Sum(x=>x.ResidentPayTotal),
                e.Sum(x=>x.RetailFilled),e.Average(x=>x.CustomerMarket),e.Average(x=>x.BasketPrice),
                e.Average(x=>x.Variety),e.Sum(x=>x.VisitCapacity),e.Sum(x=>x.Customers),
                e.Sum(x=>x.VisitsRequested),e.Sum(x=>x.VisitsServed),e.Sum(x=>x.Unmet),e.Sum(x=>x.Unresolved),
                e.Sum(x=>x.BasketTotal),e.Sum(x=>x.ShopSeconds))
                { RoadDenied=e.Sum(x=>x.RoadDenied) });
    }

    internal static BlockStock Join(BlockStock parent,BlockStock[] quarters,TrafficParcel site,double percent)
    {
        double people=quarters.Sum(s=>s.Residents);
        var bins=new double[PopulationProfile.Ages*2];
        double workers=0;
        Levels skills=default;
        foreach (var s in quarters)
        {
            if (s.Residents<=0) continue;
            var profile=s.Population ?? throw new InvalidOperationException("Missing quarter population.");
            for (int b=0;b<bins.Length;b++) bins[b]+=s.Residents*profile.Shares.Span[b]/people;
            double n=s.Residents*(s.Labour?.CityPercent==percent ? s.Labour.Share : site.ResidentWorkerShare ?? percent/100);
            workers+=n;
            var retained=s.Labour?.CityPercent==percent ? s.Labour.Remaining : null;
            skills+=(retained ?? site.Qualifications!.Workers)*n;
        }
        var labour=quarters.All(q=>q.Labour==parent.Labour) ? parent.Labour :
            new LocalLabour(Share(workers,people),percent,skills.Valid()?skills.Shares():null);
        return parent with
        {
            BuiltResidents=quarters.Sum(s=>s.BuiltResidents), Residents=people,
            BuiltJobs=Sum(quarters.Select(s=>s.BuiltJobs)),ActiveJobs=Sum(quarters.Select(s=>s.ActiveJobs)),
            Population=people>0 ? new PopulationProfile(quarters.First(s=>s.Residents>0).Population!.Year,bins) : null,
            Labour=labour, Sharing=Sharing(quarters), Crowding=quarters.Sum(s=>s.Crowding),
            PendingRemovalCapacity=quarters.Sum(s=>s.PendingRemovalCapacity),
            Division=new(quarters.Sum(s=>s.Division.Count),quarters.Sum(s=>s.Division.Pending),
                quarters.Max(s=>s.Division.FamilyM2)),
            RetirementWait=Retirees(quarters),BusinessWait=Businesses(quarters),
            Last=Combine(quarters.Select(s=>s.Last!).ToArray())
        };
    }

    // Allocate net changes in each sector. Contraction uses occupied stock
    // first for closures and idle floor first for removals. Expansion uses
    // existing vacancies before construction. Unchanged totals stay put.
    private static JobSites Each(Func<Func<JobSites,double>,double> f) =>
        new(f(j=>j.Office),f(j=>j.Commercial),f(j=>j.Industrial),f(j=>j.Services),f(j=>j.Other));

    internal static BlockStock Distribute(BlockStock member,BlockStock start,BlockStock end,
        double residents,double workerWeight,double familyM2)
    {
        var active=Each(v=>v(member.ActiveJobs)*Math.Min(1, v(start.ActiveJobs)>0 ?
            v(end.ActiveJobs)/v(start.ActiveJobs) : 1));
        var built=Each(v=>
        {
            double change=v(end.BuiltJobs)-v(start.BuiltJobs);
            double retained=Math.Min(v(start.ActiveJobs),v(end.ActiveJobs));
            double fraction=change>0 ?
                Share(v(member.ZonedJobs)-v(member.BuiltJobs),v(start.ZonedJobs)-v(start.BuiltJobs)) :
                Share(v(member.BuiltJobs)-v(active),v(start.BuiltJobs)-retained);
            return Math.Clamp(v(member.BuiltJobs)+change*fraction,v(active),v(member.ZonedJobs));
        });
        var filled=Each(v=>Math.Clamp(v(active)+Math.Max(0,v(end.ActiveJobs)-v(start.ActiveJobs))*
            Share(v(built)-v(active),v(end.BuiltJobs)-v(start.ActiveJobs)),0,v(built)));
        var idle=built-filled;
        var empty=end.BuiltJobs-end.ActiveJobs;
        JobSites Allocate(JobSites value,JobSites part,JobSites total) =>
            Each(v=>v(value)*Share(v(part),v(total)));
        var wait=end.BusinessWait;
        var business=new BusinessWait(Allocate(wait.Unsupported,filled,end.ActiveJobs),Allocate(wait.Idle,idle,empty))
            { Loss=Allocate(wait.Loss,filled,end.ActiveJobs) };
        double housing=member.BuiltResidents+(end.BuiltResidents-start.BuiltResidents)*
            Share(member.ZonedResidents,start.ZonedResidents);
        double family=(member.ZonedBySize?.Family ?? 0)*Share(housing,member.ZonedResidents);
        double pending=end.Division.Pending*Share(member.ZonedBySize?.Family??0,start.ZonedBySize?.Family??0);
        double weight=Share(residents,end.Residents);
        var last=Portion(end.Last!,Share(member.Residents,start.Residents),workerWeight,
            Share(member.ActiveJobs.Total,start.ActiveJobs.Total),Share(member.ActiveJobs.Office,start.ActiveJobs.Office),
            Share(member.ActiveJobs.Commercial,start.ActiveJobs.Commercial));
        bool unchanged=end.Last!.Growth is { Out:0, In:0, Arrivals:0, Exits:0 } && end.Last.Departures.People==0;
        var stock=member with
        {
            BuiltResidents=housing,Residents=residents,ActiveJobs=filled,BuiltJobs=built,BusinessWait=business,
            Sharing=residents>0 ? end.Sharing : default,
            Population=residents<=0 ? null : unchanged && member.Population!=null ?
                member.Population.AtYear(end.Last.Year) : end.Population,
            Labour=unchanged ? member.Labour : end.Labour,
            RetirementWait=Retirees([end],weight),
            Crowding=member.ZonedHomes.HasValue ? 0 : Math.Max(0,residents-housing),
            Division=pending>0 && HomeDivision.Eligible(familyM2) ?
                new(0,Math.Min(family,pending),familyM2) : default,Last=last
        };
        // A pooled vacancy cannot authorize demolition at an occupied member.
        double occupied=stock.BuiltHomes is >0 ? housing*Share(stock.OccupiedHomes??0,stock.BuiltHomes.Value) :
            Math.Min(housing,residents);
        return stock with { PendingRemovalCapacity=Math.Min(Math.Max(0,housing-occupied),
            end.PendingRemovalCapacity*Share(housing,end.BuiltResidents)) };
    }
}
