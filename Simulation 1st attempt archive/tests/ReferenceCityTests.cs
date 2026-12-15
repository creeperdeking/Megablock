using System.Diagnostics;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class ReferenceCityTests(ITestOutputHelper output)
{
    [Fact]
    public void MetropolitanInputs()
    {
        foreach (var layout in Enum.GetValues<Layout>())
        {
            var s=Metro(layout);
            var p=s.City.Placements;
            Assert.Equal(2000,p.Count);
            Assert.Equal(2000,p.Select(b=>(b.X,b.Y)).Distinct().Count());
            Assert.Equal(2000,p.Select(b=>b.Stock!.Id).Distinct().Count());
            Assert.Equal(10000000,p.Sum(b=>b.Stock!.Residents));
            Assert.Equal(4000000,p.Sum(b=>b.Stock!.ZonedHomes ?? 0));
            Assert.Equal(3000000,p.Sum(b=>b.Stock!.ActiveJobs.Office));
            Assert.Equal(2000000,p.Sum(b=>b.Stock!.ActiveJobs.Commercial));
            Assert.Equal(Hash(s),Hash(Metro(layout)));
        }
        var a=Metro(Layout.Central).City;
        var b=Metro(Layout.FourCentres).City;
        for (int i=0;i<a.Placements.Count;i++)
        {
            var x=a.Placements[i];
            var y=b.Placements[i];
            Assert.Equal((x.X,x.Y,x.Stock!.Residents,x.Stock.ActiveJobs.Commercial),
                (y.X,y.Y,y.Stock!.Residents,y.Stock.ActiveJobs.Commercial));
        }
        Assert.False(a.Placements.SequenceEqual(b.Placements));
        foreach (var quadrant in b.Placements.GroupBy(p=>(p.X/(25*Side),p.Y/(20*Side))))
            Assert.Equal(750000,quadrant.Sum(p=>p.Stock!.ActiveJobs.Office));
        var closed=Metro(Layout.Divided);
        var open=Metro(Layout.Connected);
        Assert.Equal(0,closed.City.Placements.Where(p=>p.X<25*Side).Sum(p=>p.Stock!.ActiveJobs.Office));
        Assert.Single(closed.City.HighwayExits);
        Assert.Equal(2,open.City.HighwayExits.Count);
        Assert.True(closed.ToggleHighwayExit(new(28*Side,20*Side+Side/2,1,0)));
        Assert.Equal(Hash(open),Hash(closed));
    }

    private sealed record District(double Workers,double Hired,double CrossBank,double Unmatched,double Unresolved,
        double? HiringSeconds,double? FreeJobsPerWorker,double? JobsWithin30Minutes,double? EstimatedJobsPerWorker,
        double UnservedVisits,double Arrivals,double EndResidents);

    private static District Measure(EmploymentFeedback turn,Func<TrafficParcel,bool> include)
    {
        var a=turn.Plan;
        var free=a.Congestion!.Free;
        var m=a.Limited;
        var indexes=Enumerable.Range(0,a.Parcels.Length).Where(i=>include(a.Parcels[i])).ToArray();
        double workers=indexes.Sum(i=>a.Workforce[i]);
        double hired=indexes.Sum(i=>m.Assigned[i]);
        double close=0,crossing=0;
        foreach (int i in indexes)
        {
            if (a.Workforce[i]<=0) continue;
            for (int j=0;j<a.Jobs.Length;j++)
                if (a.Jobs[j]>0 && free.Cost(i,j).Total<=1800)
                    close+=a.Workforce[i]*a.Jobs[j];
            foreach (var (j,n) in m.Workplaces[i])
                if ((a.Parcels[i].X<25*Side)!=(a.Parcels[j].X<25*Side)) crossing+=n;
        }
        return new(workers,hired,crossing,indexes.Sum(i=>m.Unmatched[i]),indexes.Sum(i=>m.Residual[i]),
            hired>0 ? indexes.Sum(i=>m.OutSeconds[i]+m.BackSeconds[i])/hired : null,
            workers>0 ? indexes.Sum(i=>a.Workforce[i]*free.JobsFrom[i].InRange)/workers : null,
            workers>0 ? close/workers : null,
            workers>0 ? indexes.Sum(i=>a.Workforce[i]*a.JobsFrom[i].InRange)/workers : null,
            indexes.Sum(i=>a.Economy![i].Unmet+a.Economy[i].Unresolved),
            indexes.Sum(i=>turn.Growth!.Changes[i].Arrivals),indexes.Sum(i=>turn.Growth!.Changes[i].EndResidents));
    }

    private sealed record Observation(District All,District West,District East,District Fringe);

    private Observation RunMetro(Layout layout,NetworkMode mode,bool control=false)
    {
        var s=Metro(layout);
        var city=s.City;
        string hash=Hash(s);
        long start=GC.GetAllocatedBytesForCurrentThread();
        var timer=Stopwatch.StartNew();
        var input=new TurnSnapshot(city,s.Library);
        var turn=input.Calculate(networkMode:mode,evolve:true);
        Assert.True(input.Commit(s,turn));
        timer.Stop();
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        var a=turn.Plan;
        var c=a.Congestion!;
        var result=new Observation(Measure(turn,_=>true),Measure(turn,p=>p.X<25*Side),
            Measure(turn,p=>p.X>=25*Side),Measure(turn,p=>p.Y<5*Side || p.Y>=35*Side));
        var growth=turn.Growth!.Total;
        double exits=turn.Departures.Sum(d=>d.People)+growth.Migration.RetireesLeft;
        var report=new { layout=layout.ToString(),hash,turn.Parameters,elapsedSeconds=timer.Elapsed.TotalSeconds,
            bytes,peakProcessBytes=Process.GetCurrentProcess().PeakWorkingSet64,turn.Settled,rounds=turn.Rounds.Length,
            c.Periods,c.MaxServiceExcess,turn.Review,result,exits,growth,
            feedback=turn.Rounds,westToEast=Crossing(a),roadDenied=a.Economy!.Sum(b=>b.RoadDenied),officeFilled=a.Economy!.Sum(b=>b.OfficeFilled),
            retailFilled=a.Economy!.Sum(b=>b.RetailFilled),requested=a.Economy!.Sum(b=>b.VisitsRequested),
            served=a.Economy!.Sum(b=>b.VisitsServed),vacant=a.Limited.Vacant.Sum() };
        string folder=control ? Path.Combine(TrafficStudy.Folder,"control") : TrafficStudy.Folder;
        Directory.CreateDirectory(folder);
        string suffix=mode==NetworkMode.Reroute ? "" : "-"+mode;
        File.WriteAllText(Path.Combine(folder,$"metro-{layout}{suffix}.json"),
            JsonSerializer.Serialize(report,new JsonSerializerOptions { WriteIndented=true }));
        var review=turn.Review!;
        output.WriteLine($"{layout} / {mode} · {timer.Elapsed.TotalSeconds:F1} s · {turn.Rounds.Length} rounds · " +
            (turn.Settled ? "settled" : "UNSETTLED"));
        output.WriteLine($"{review.Filled:N0} hired · {review.MeanSeconds/60:F1} min daily · {review.Above90:N0} over 90 min · " +
            $"{result.All.UnservedVisits:N2} unserved visits · {review.Pending:N0} pending");
        output.WriteLine($"Fringe jobs within 30 min {result.Fringe.JobsWithin30Minutes:N0} · " +
            $"western free access {result.West.FreeJobsPerWorker:N0} · west-to-east hires {result.West.CrossBank:N0}");
        output.WriteLine($"Report folder {folder}");
        Assert.Equal(1e7+growth.Vital.Net+growth.Arrivals,city.Placements.Sum(p=>p.Stock!.Residents)+exits,4);
        Assert.Equal(5e6,result.All.Hired+report.vacant,4);
        Assert.Equal(result.All.Workers,result.All.Hired+result.All.Unmatched+result.All.Unresolved,4);
        Assert.Equal(report.requested,report.served+result.All.UnservedVisits,4);
        Assert.InRange(c.MaxServiceExcess,0,1e-7);
        return result;
    }

    // Distinguish an unusable road, a cost barrier and an allocation
    // shortfall. Costs here are the ones used to hire, before repricing.
    private static object Crossing(WorkAccess a)
    {
        double? bestFree=null,bestHiring=null;
        int feasible=0,unreachable=0,overBudget=0,unknown=0;
        double shopping=0;
        for (int i=0;i<a.Parcels.Length;i++)
        {
            if (a.Parcels[i].X>=25*Side) continue;
            foreach (var (j,n) in a.Shops!.ByOrigin[i])
                if (a.Parcels[j].X>=25*Side) shopping+=n;
            if (a.Workforce[i]<=0) continue;
            for (int j=0;j<a.Jobs.Length;j++)
            {
                if (a.Parcels[j].X<25*Side || a.Jobs[j]<=0 || a.Compatibility(i,j)<=0) continue;
                double free=a.Congestion!.Free.Cost(i,j).Total;
                if (double.IsFinite(free)) bestFree=Math.Min(free,bestFree ?? free);
                var cost=a.Cost(i,j);
                if (double.IsFinite(cost.Total)) bestHiring=Math.Min(cost.Total,bestHiring ?? cost.Total);
                switch (cost.Eligibility)
                {
                    case WorkEligibility.Feasible: feasible++; break;
                    case WorkEligibility.Unreachable: unreachable++; break;
                    case WorkEligibility.OverBudget: overBudget++; break;
                    default: unknown++; break;
                }
            }
        }
        return new { bestFree,bestHiring,feasible,unreachable,overBudget,unknown,shopping };
    }

    [TrafficBenchmark(historical:true)]
    public void CrossingControl()
    {
        var adaptive=RunMetro(Layout.Connected,NetworkMode.Reroute,control:true);
        var queued=RunMetro(Layout.Connected,NetworkMode.QueuedBoth,control:true);
        Assert.Equal(adaptive.West.FreeJobsPerWorker,queued.West.FreeJobsPerWorker);
        Assert.True(queued.West.CrossBank>0,"Queued capacity did not retain any west-to-east workers.");
    }

    [TrafficBenchmark(historical:true)]
    public void MetropolitanDecisions()
    {
        var central=RunMetro(Layout.Central,NetworkMode.Reroute);
        var four=RunMetro(Layout.FourCentres,NetworkMode.Reroute);
        var divided=RunMetro(Layout.Divided,NetworkMode.Reroute);
        var connected=RunMetro(Layout.Connected,NetworkMode.Reroute);
        // Predeclared opportunity checks. Congestion may erase a benefit
        // in the actual hiring round, so keep realised outcomes alongside.
        Assert.True(four.Fringe.JobsWithin30Minutes>central.Fringe.JobsWithin30Minutes);
        Assert.Equal(0,divided.All.CrossBank);
        Assert.True(connected.West.FreeJobsPerWorker>divided.West.FreeJobsPerWorker);
        Assert.True(connected.West.CrossBank>0,
            "The open crossing did not retain any west-to-east workers. Inspect westToEast and feedback in metro-Connected.json.");
    }
}
