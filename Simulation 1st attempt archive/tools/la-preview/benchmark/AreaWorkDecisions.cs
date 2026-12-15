namespace Megablock;

// GP-188. Mutate only the benchmark's freshly loaded district before snapshotting.
internal static class DecisionResponse
{
    internal static string? Choice { get; set; }
    private const int Unit=SimConstants.BlockCells;
    private static bool suburban;
    private static double[] seconds=[],above=[];
    private static double outbound,back;
    private static int directions;

    internal static void Prepare(EditorSession session,bool suburb)
    {
        suburban=suburb;
        session.SetMode(EditorMode.City);
        var city=session.City;
        var before=city.Placements.Select(p=>p.Stock!).ToArray();
        if (Choice=="bypass") AddBypass(session,suburb);
        if (Choice=="jobs")
        {
            int Index(int x,int y)=>city.Placements.FindIndex(p=>p.X==x*Unit && p.Y==y*Unit);
            int from=suburb?Index(174,194):Index(100,126);
            int to=suburb?Index(170,203):Index(98,121);
            double moved=SwapEmployment(city,from,to);
            Console.WriteLine($"GP-188 positions moved {moved:R}");
        }
        city.Reconcile(session.Library);
        var after=city.Placements.Select(p=>p.Stock!).ToArray();
        if (!after.Select(p=>(p.Id,p.Residents,p.BuiltResidents,p.ZonedHomes)).SequenceEqual(
            before.Select(p=>(p.Id,p.Residents,p.BuiltResidents,p.ZonedHomes))))
            throw new InvalidDataException("A housing or resident stock changed.");
        foreach (var get in new Func<BlockStock,JobSites>[] {s=>s.ZonedJobs,s=>s.BuiltJobs,s=>s.ActiveJobs})
        {
            var delta=AreaStocks.Sum(before.Select(get))-AreaStocks.Sum(after.Select(get));
            if (!(Math.Abs(delta.Office)+Math.Abs(delta.Commercial)+Math.Abs(delta.Industrial)+
                Math.Abs(delta.Services)+Math.Abs(delta.Other)<1e-6)) throw new InvalidDataException("Job stocks changed.");
        }
    }

    internal static double SwapEmployment(CityDocument city,int from,int to)
    {
        var a=city.Placements[from];
        var b=city.Placements[to];
        var source=a.Stock!;
        var target=b.Stock!;
        double moved=source.ActiveJobs.Total-target.ActiveJobs.Total;
        if (a.TemplateId!=b.TemplateId || !(moved>0)) throw new InvalidDataException("Expected matched templates.");
        BlockStock WithJobs(BlockStock home,BlockStock jobs)=>home with
        {
            Density=new PlacementDensity(home.HousingDensity,jobs.EmploymentDensity),
            ZonedJobs=jobs.ZonedJobs,BuiltJobs=jobs.BuiltJobs,ActiveJobs=jobs.ActiveJobs
        };
        city.Placements[from]=a with {Stock=WithJobs(source,target)};
        city.Placements[to]=b with {Stock=WithJobs(target,source)};
        return moved;
    }

    private static int Row(bool suburb)=>(suburb?197:124)*Unit+Unit/2;
    internal static void AddBypass(EditorSession s,bool suburb)
    {
        int y=Row(suburb);
        int left=suburb?168:92,right=suburb?180:105;
        int exits=s.City.HighwayExits.Count;
        if (!s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,left*Unit,y,right*Unit,y))
            throw new InvalidDataException("Highway rejected.");
        foreach (int x in suburb?new[]{169,172,175,179}:new[]{93,96,100,104})
            if (!s.ToggleHighwayExit(new(x*Unit,y,1,0))) throw new InvalidDataException($"Exit {x} rejected.");
        if (s.City.HighwayExits.Count!=exits+4) throw new InvalidDataException("Missing bypass exits.");
    }

    internal static void Capture(WorkAccess plan,CongestionEstimate pressure,Func<int,int,Commute> read)
    {
        seconds=new double[plan.Parcels.Length];
        above=new double[seconds.Length];
        for (int h=0;h<seconds.Length;h++)
            foreach (var (j,w) in plan.Limited.Workplaces[h])
            {
                var price=read(h,j);
                seconds[h]+=w*price.Total;
                if (price.Total>Commute.Budget) above[h]+=w;
            }
        var graph=pressure.Graph;
        directions=0;
        outbound=back=0;
        for (int i=0;i<graph.Links.Length;i++)
        {
            var edge=graph.Links[i];
            if (edge.Kind!=RoadKind.Highway || graph.Nodes[edge.From].YCells!=Row(suburban) ||
                graph.Nodes[edge.To].YCells!=Row(suburban)) continue;
            directions++;
            outbound+=pressure.Desired[i].WorkOut*edge.LengthMeters/1000;
            back+=pressure.Desired[i].WorkBack*edge.LengthMeters/1000;
        }
    }

    internal static void Report(EmploymentFeedback result)
    {
        var p=result.Plan;
        var r=result.Review!;
        if ((Choice=="bypass")!=(directions>0) || Math.Abs(seconds.Sum()/r.Filled-r.MeanSeconds!.Value)>1e-6 ||
            Math.Abs(above.Sum()-r.Above90)>1e-5) throw new InvalidDataException("Decision review mismatch.");
        Console.WriteLine($"GP-188 case {Choice} directions {directions} bypass estimated work vehicle-km out {outbound:R} back {back:R}");
        // The recipient polygons share boundaries with both partitions.
        foreach (bool local in new[]{false,true})
        {
            var homes=Enumerable.Range(0,p.Parcels.Length).Where(i=>
            {
                int x=p.Parcels[i].X/Unit,y=p.Parcels[i].Y/Unit;
                return !local || (suburban? x>=168 && x<176 && y>=200 : x>=96 && x<100 && y>=120 && y<124);
            }).ToArray();
            double workers=homes.Sum(i=>p.Workforce[i]);
            double assigned=homes.Sum(i=>p.Limited.Assigned[i]);
            double access=homes.Sum(i=>p.Workforce[i]*p.JobsFrom[i].InRange)/workers;
            double unknown=homes.Sum(i=>p.Workforce[i]*p.JobsFrom[i].Unknown)/workers;
            if (!(workers>0 && assigned>0 && access>0)) throw new InvalidDataException("Missing catchment.");
            Console.WriteLine($"GP-188 local {local} workers {workers:R} assigned {assigned:R} within {assigned-homes.Sum(i=>above[i]):R} seconds {homes.Sum(i=>seconds[i])/assigned:R} access {access:R} unknown {unknown:R}");
        }
    }
}

public sealed partial record CommuteReview
{
    static partial void AuditDecision(WorkAccess final,CongestionEstimate pressure,Func<int,int,Commute> read)
    {
        if (DecisionResponse.Choice!=null) DecisionResponse.Capture(final,pressure,read);
    }
}
