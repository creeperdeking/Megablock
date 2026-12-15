namespace Megablock;

public sealed partial class TurnSnapshot
{
    private BlockStock[] RestorePlacements(TurnProjection grid,BlockStock[] closed,
        out Dictionary<Guid,BlockEmployment>? history)
    {
        using var stage=SimulationProfile.Stage("restore editable blocks");
        history=null;
        var result=new BlockStock[_stocks.Length];
        double share=Math.Clamp(_settings.EmployedResidentPercent/100,0,1);
        var sites=_evolving.Value.Sites;
        for (int k=0;k<closed.Length;k++)
        {
            var a=grid.Areas[k];
            var ids=a.Members;
            int first=ids[0];
            var end=closed[k];
            if (a.Quarter<0 && ids.Length==1)
            {
                result[first]=end;
                continue;
            }

            (history??=new()).Add(end.Id,end.Last!);
            if (a.Quarter>=0)
            {
                // Depth-first traversal emits each parent's four quarters in order.
                if (a.Quarter==3)
                {
                    for (int q=0;q<4;q++)
                        if (grid.Areas[k-3+q].Quarter!=q || grid.Areas[k-3+q].Members[0]!=first)
                            throw new InvalidOperationException("Incomplete quarter group.");
                    result[first]=AreaStocks.Join(_stocks[first],closed[(k-3)..(k+1)],sites[first],
                        _settings.EmployedResidentPercent);
                }
                continue;
            }

            var start=grid.Stocks[k];
            var growth=end.Last!.Growth!;
            double incoming=growth.In+growth.Arrivals;
            double remaining=Math.Max(0,end.Residents-incoming);
            double retained=AreaStocks.Share(remaining,grid.Sites[k].Population);
            double workers=grid.Sites[k].Workers(share);
            // Keep incumbents in place. Apportion arrivals by free built homes
            // (including construction), never by land area or empty zoning.
            double Space(int i)
            {
                var s=_stocks[i];
                double built=s.BuiltResidents+growth.AddedCapacity*AreaStocks.Share(s.ZonedResidents,start.ZonedResidents);
                double occupants=sites[i].Population*retained;
                if (s.ZonedHomes is >0)
                {
                    double homes=s.ZonedHomes.Value*AreaStocks.Share(built,s.ZonedResidents);
                    return Math.Max(0,homes-(s.OccupiedHomes??0)*retained);
                }
                return Math.Max(0,built-occupants);
            }
            double space=ids.Sum(Space);
            foreach (int i in ids)
            {
                var s=_stocks[i];
                double part=space>0 ? Space(i)/space : AreaStocks.Share(s.ZonedResidents,start.ZonedResidents);
                double residents=sites[i].Population*retained+incoming*part;
                double family=s.ZonedBySize is { Family: >0 } mix && _usableFloor![i] is { } floor ?
                    floor.Family*s.HousingDensity/mix.Family : 0;
                result[i]=AreaStocks.Distribute(s,start,end,residents,
                    AreaStocks.Share(sites[i].Workers(share),workers),family);
            }
        }

        // Fail before mutating the city or writing a checkpoint.
        static void Check(double expected,double actual)
        {
            if (!double.IsFinite(actual) || Math.Abs(expected-actual)>Math.Max(1e-6,1e-10*Math.Abs(expected)))
                throw new InvalidOperationException($"Quadtree balance failed ({expected} versus {actual}).");
        }
        for (int i=0;i<result.Length;i++)
        {
            var s=result[i] ?? throw new InvalidOperationException("Missing block.");
            if (s.Id!=_stocks[i].Id || s.Residents<0 || s.BuiltResidents<0 || s.BuiltResidents>s.ZonedResidents+1e-7 ||
                s.Division.Count+s.Division.Pending>(s.ZonedBySize?.Family??0)*AreaStocks.Share(s.BuiltResidents,s.ZonedResidents)+1e-7)
                throw new InvalidOperationException("Invalid housing after quadtree allocation.");
            static void Within(JobSites jobs,JobSites cap)
            {
                if (!double.IsFinite(jobs.Total) || jobs.Office<0 || jobs.Commercial<0 || jobs.Industrial<0 ||
                    jobs.Services<0 || jobs.Other<0 || (jobs-jobs.Within(cap)).Total>1e-7)
                    throw new InvalidOperationException("Invalid workplace stocks after quadtree allocation.");
            }
            Within(s.BuiltJobs,s.ZonedJobs);
            Within(s.ActiveJobs,s.BuiltJobs);
        }
        void Balance(Func<BlockStock,double> value) => Check(closed.Sum(value),result.Sum(value));
        Balance(s=>s.Residents);
        Balance(s=>s.BuiltResidents);
        Balance(s=>s.BuiltHomes??0);
        Balance(s=>s.Last!.Workers);
        Balance(s=>s.Last!.Employed);
        Balance(s=>s.Last!.Departures.People);
        Balance(s=>s.Last!.Economy?.Customers??0);
        Balance(s=>s.Last!.Filled);
        foreach (var jobs in new Func<BlockStock,JobSites>[] { s=>s.ActiveJobs,s=>s.BuiltJobs })
        {
            Balance(s=>jobs(s).Office);
            Balance(s=>jobs(s).Commercial);
            Balance(s=>jobs(s).Industrial);
            Balance(s=>jobs(s).Services);
            Balance(s=>jobs(s).Other);
        }
        return result;
    }
}
