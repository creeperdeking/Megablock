using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class TurnTests
{
    [Fact]
    public void Qualifications()
    {
        var s = new TrafficSettings { EmployedResidentPercent = 100 };
        TrafficParcel[] sites = [new(0,0,256,256,100,100,0) { Skills = new(.2,.6) }];
        var plan = EmploymentFeedback.Run(sites,s).Plan;
        var a = plan.Limited;
        Assert.Equal(60,a.Assigned[0],7);
        Assert.Equal(40,a.Unmatched[0],7);
        Assert.Equal(40,a.Vacant[0],7);
        Assert.Equal(52,plan.JobsFrom[0].InRange,7);
        Assert.Equal(20,a.Bands!.RequiredFilled[0],7);
        Assert.Equal(20,a.Bands.QualifiedEmployed[0],7);
        Assert.Single(a.Workplaces[0]);
        var more = EmploymentFeedback.Run([sites[0] with { Skills = new(.8,.6) }],s).Plan.Limited;
        Assert.Equal(100,more.Assigned[0],7);
        Assert.Equal(60,more.Bands!.RequiredFilled[0],7);
        Assert.Equal(80,more.Bands.QualifiedEmployed[0],7);
        Assert.Equal(0,more.Vacant[0],7);
        var empty = EmploymentFeedback.Run([],s);
        Assert.True(empty.Settled);
        Assert.Empty(empty.Plan.Jobs);
    }

    [Fact]
    public void Feedback()
    {
        var settings = new TrafficSettings { EmployedResidentPercent = 100, WorkplaceAttendancePercent = 100,
            WorkCarModePercent = 100, WorkOccupantsPerVehicle = 1, ShoppingVisitsPercent = 0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.ToWork, 1, 0, 6);
        Array.Fill(settings.FromWork, 1, 72, 6);
        TrafficParcel[] sites = [new(0,0,1,1,3600,0,0), new(1,0,1,1,0,3600,0)];
        BoulevardGraph Road(double cap) => BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,384,50/3.6,cap),(1,0,3900,1,20000)], [(0,0),(1,1)], 2,10,90);
        var a = EmploymentFeedback.Solve(Road(1800), sites, settings);
        Assert.False(a.Settled);
        Assert.Equal(3, a.Rounds.Length);
        Assert.Equal(3600, a.Rounds[0].RejectedWorkers, 6);
        Assert.Equal(1, a.Rounds[0].LostPairs);
        Assert.Equal(1, a.Rounds[1].RestoredPairs);
        Assert.Equal(3600, a.Rounds[1].Placed, 6);
        Assert.Equal(1, a.Rounds[1].ChangedShare, 7);
        Assert.Equal(0, a.Rounds[1].OutChange);
        Assert.Equal(1350, a.Plan.Cost(0,1).Out - a.Plan.Congestion!.Free.Cost(0,1).Out, 5);
        Assert.Equal(3600, a.Rounds[2].RawOverBudget, 6);
        Assert.Equal(3600, a.Plan.Workforce.Sum());
        Assert.True(a.Plan.Cost(0,1).Total <= Commute.Budget);
        Assert.Equal(a.Rounds.Select(r => r.Placed),
            EmploymentFeedback.Solve(Road(1800), sites, settings).Rounds.Select(r => r.Placed));
        var relief = EmploymentFeedback.Solve(Road(2700), sites, settings, a.Expectations, a);
        Assert.False(relief.Warm);
        Assert.False(relief.ReusedRoutes);
        Assert.True(relief.Settled);
        Assert.Equal(3600, relief.Plan.Limited.Assigned.Sum(), 7);
        var closed = EmploymentFeedback.Solve(Road(0), sites, settings, a.Expectations, a);
        Assert.False(closed.Warm);
        Assert.Equal(0, closed.Plan.Limited.Assigned.Sum());
        Assert.Equal(3600, closed.Plan.Limited.Unmatched.Sum());
        Assert.Equal(WorkEligibility.Unreachable, closed.Plan.Cost(0,1).Eligibility);
        sites[0] = sites[0] with { Population = 900 };
        var warm = EmploymentFeedback.Solve(Road(2700), sites, settings, relief.Expectations, relief);
        Assert.True(warm.Warm && warm.ReusedRoutes);
        Assert.Equal(900, warm.Plan.Limited.Assigned.Sum(), 7);
        Assert.Throws<OperationCanceledException>(() => EmploymentFeedback.Run(sites,settings,token:new(true)));
    }

    [Fact]
    public void History()
    {
        string path = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(512,512));
            var block = session.CreateTemplate("Houses",256);
            block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
            block.AddZoneMark(64,120,BuildingUse.Residential,4,"houses",.01f);
            block.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.01f);
            TemplateMath.RecomputeAll(session.Library);
            ProjectStore.Save(session,path);
            File.WriteAllText(Path.Combine(path,"city.json"),JsonSerializer.Serialize(new {
                version = 1, width = 512, height = 512,
                placements = new[] { new { templateId = block.Id, x=0, y=0 }, new { templateId = block.Id, x=256, y=0 } }
            }));
            session = ProjectStore.Load(path).Session;
            var city = session.City;
            var first = city.Placements[0].Stock!;
            var second = city.Placements[1].Stock!;
            Assert.True(first.Residents > 0 && first.ActiveJobs.Total > 0);
            Assert.Null(first.OccupiedHomes);
            Assert.Equal(2*block.Stats.PopulationCapacity, city.SumPlacements(session.Library).PopulationCapacity, 6);
            Assert.NotEqual(first.Id, second.Id);
            var stale = new TurnSnapshot(city,session.Library);
            var old = stale.Calculate();
            session.SetStock(first.Id,.8,.5,.75,.6,new(.25,.5));
            Assert.False(stale.Commit(session,old));
            var partial = city.Placements[0].Stock!;
            Assert.Equal(.4*first.Residents,partial.Residents,6);
            Assert.Equal(.45*first.ActiveJobs.Total,partial.ActiveJobs.Total,6);
            Assert.Equal(second,city.Placements[1].Stock);
            Assert.True(partial.TryCohorts(out var cohorts));
            Assert.Equal((long)Math.Round(partial.Residents),cohorts.Sum(c => c.Total));
            var snapshot = new TurnSnapshot(city,session.Library);
            var result = snapshot.Calculate();
            Assert.True(snapshot.Commit(session,result));
            Assert.False(snapshot.Commit(session,result));
            Assert.False(session.TryUndo());
            Assert.Equal(1868,city.Year);
            Assert.Equal(result.Plan.Limited.Assigned.Sum(),city.Placements.Sum(p => p.Stock!.Last!.Filled),6);
            ProjectStore.Save(session,path);
            var saved = city.Placements.ToArray();
            session = ProjectStore.Load(path).Session;
            city = session.City;
            Assert.Equal(saved, city.Placements);
            Assert.Equal(new QualificationMix(.25,.5),city.Placements[0].Stock!.Skills);
            Assert.Equal(1868, city.LastTurn!.Year);
            Assert.True(new TurnSnapshot(city,session.Library).Calculate().Warm);
            var template = session.Library.Find(block.Id)!;
            template.ApplyStats(template.Stats with { PopulationCapacity = first.Residents * .5 });
            city.Reconcile(session.Library);
            Assert.Equal(.5*first.Residents,city.Displaced.People,6);
            Assert.Equal(partial.Residents,city.Placements[0].Stock!.Residents,6);
            session.SetMode(EditorMode.City);
            session.UseStamp(block.Id);
            Assert.True(session.TryRemoveCityBlock(1,1));
            Assert.Equal(.9*first.Residents,city.Displaced.People,6);
            Assert.Equal(partial.ActiveJobs.Total,city.Displaced.Positions,6);
            ProjectStore.Save(session,path);
            var reloaded = ProjectStore.Load(path).Session.City;
            Assert.Equal(city.Displaced,reloaded.Displaced);
            Assert.True(session.TryUndo());
            Assert.Equal(.5*first.Residents,city.Displaced.People,6);
            Assert.Equal(first.Id,city.Placements[0].Stock!.Id);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }

    [Fact]
    public void Homes()
    {
        var s = new EditorSession(new CityDocument(512,512));
        var block = s.CreateTemplate("Houses",256);
        block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
        s.UseBlockZone(new SavedZone("houses","Houses",ZoneDesign.Residential()));
        block.AddZoneMark(64,120,BuildingUse.Residential,4,"houses",.01f);
        TemplateMath.RecomputeAll(s.Library);
        var full = BlockStock.Full(block.Stats,1866);
        Assert.True(full.ZonedHomes > 0);
        Assert.Equal(HouseholdMix.Estimate(PopulationStructure.Seed(1866)!,full.Residents).Homes,full.ZonedHomes!.Value,6);
        var part = full.SetShares(.5,.4,0,0);
        Assert.Equal(.5*full.ZonedHomes.Value,part.BuiltHomes!.Value,6);
        Assert.Equal(.2*full.ZonedHomes.Value,part.OccupiedHomes!.Value,6);
        Assert.Equal(0,full.SetShares(0,0,0,0).BuiltHomes);
        Assert.True(full.SetShares(1,0,0,0).BuiltHomes > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => full.SetShares(1,2,1,1));
    }

    [TrafficBenchmark]
    public void Metropolis()
    {
        EmploymentFeedback.Run([new(0,0,256,256,100,100,0)],new());
        foreach (bool east in new[]{ false,true })
        {
            var session = new EditorSession(new CityDocument(12800,10240));
            for (int i = 0; i < 2000; i++)
            {
                int x = i%50, y = i/50;
                bool home = (x+y)%2 == 0;
                int jobs = home ? 0 : !east ? 5000 : x>=25 ? 10000 : 0;
                int floor = x%10 == 1 && y%10 == 0 ? 20000 : 0;
                string id = $"b{home}-{jobs}-{floor}";
                if (session.Library.Find(id) == null)
                {
                    var design = new BlockTemplate(id,id,256,256);
                    design.ApplyStats(new(0, home ? 10000 : 0, jobs, 0, CommercialFloorM2:floor));
                    session.Library.Add(design);
                }
                session.City.Placements.Add(new(id,256*x,256*y));
            }
            Measure(session, east ? "east" : "distributed");
        }
    }

    [TrafficBenchmark]
    public void SavedCity() => Measure(ProjectStore.Load(Path.Combine(TrafficStudy.ProjectRoot,"data")).Session,"saved");

    private static void Measure(EditorSession session, string name)
    {
        var city = session.City;
        var path = Path.Combine(TrafficStudy.Folder, name+"-"+Guid.NewGuid().ToString("N"));
        EmploymentFeedback? cache = null;
        for (int run = 0; run < 2; run++)
        {
            if (run == 1)
            {
                var home = city.Placements.First(p => p.Stock!.Residents > 0).Stock!;
                session.SetStock(home.Id,1,.95,1,1);
            }
            var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { Parcels = TrafficDemand.CaptureParcels(city,session.Library), Traffic = city.Traffic })));
            long start = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            var input = new TurnSnapshot(city,session.Library);
            var result = name == "saved" ? input.Calculate(cache) : input.FixedShoppingControl(cache);
            double solve = clock.Elapsed.TotalSeconds;
            Assert.True(input.Commit(session,result));
            ProjectStore.Save(session,path);
            double total = clock.Elapsed.TotalSeconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread()-start;
            var c = result.Plan.Congestion!;
            var summary = new { hash, name, run, Parameters=(object?)result.Parameters ?? TrafficStudy.Inputs(city.Traffic), blocks = city.Placements.Count, solve, total, bytes,
                peak = Process.GetCurrentProcess().PeakWorkingSet64, result.PreparationSeconds, result.Settled,
                result.ReusedRoutes, result.Warm, c.Periods, c.SpillbackRisks, c.Deferred, c.UnmetShopping,
                result.Rounds };
            File.WriteAllText(Path.Combine(path,$"run-{run}.json"),JsonSerializer.Serialize(summary));
            Assert.True(result.Rounds.Length <= 3);
            Assert.Equal(run == 1,result.ReusedRoutes);
            Assert.Equal(run == 1,result.Warm);
            Assert.True(c.MaxServiceExcess <= 1e-7);
            cache = result;
        }
    }
}
