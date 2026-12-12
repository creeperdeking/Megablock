using Xunit;

namespace Megablock.Tests;

public class DepartureTests
{
    [Fact]
    public void AveragingChecksTheActualFinalDistribution()
    {
        var s = new TrafficSettings { ShoppingVisitsPercent = 0 };
        TrafficParcel[] sites = [new(0,0,256,256,2000,0,0), new(256,0,256,256,0,500,0),
            new(512,0,256,256,0,500,0)];
        var test = EmploymentFeedback.Run(sites,s,cityTurn:true,adaptive:true);
        Assert.Equal(14,test.Rounds.Length);
        Assert.Equal(1000,test.Review!.Filled,5);
        Assert.True(test.Review.Reaches90Percent);
        Assert.NotNull(test.Review.Response);
        Assert.Equal(1000,test.Review.Response.Placed,5);
        Assert.Equal(0,test.Departures.Sum(d => d.Total));
        Assert.Throws<InvalidOperationException>(() => EmploymentFeedback.Run(
            [sites[0] with { Skills=new(.25,0) },sites[1]],s,cityTurn:true,adaptive:true));
    }

    private static EmploymentFeedback Pair(double back, double jobs = 20, double capacity = 3600, double population = 100)
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,1800,1,capacity),(1,0,Math.Max(1,back),1,back <= 0 ? 0 : capacity)],
            [(0,0),(1,1)],2,0,120);
        var settings = new TrafficSettings { ShoppingVisitsPercent=0, WorkCarModePercent=0 };
        return EmploymentFeedback.Solve(graph,[new(0,0,1,1,population,0,0),new(1,0,1,1,0,jobs,0)],
            settings,cityTurn:true);
    }

    [Fact]
    public void Distance()
    {
        var edge = Pair(3600);
        Assert.Equal(0,edge.Departures[0].Total);
        Assert.Equal(20,edge.Plan.Limited.Assigned[0],7);
        Assert.Equal(30,edge.Plan.Limited.Unmatched[0],7);
        Assert.Equal(5400,edge.Review!.MeanSeconds);
        Assert.Equal(0,edge.Review.ShareBelow90);
        Assert.Equal(0,edge.Review.Above90);
        Assert.False(edge.Review.Reaches90Percent);
        Assert.False(edge.Review.NearHour);

        var hour = Pair(1800,100);
        Assert.True(hour.Review!.Reaches90Percent);
        Assert.True(hour.Review.NearHour);
        Assert.Equal(1,hour.Review.ShareBelow90);
        Assert.Equal(.5,hour.Review.PositionCoverage);

        var far = Pair(3601);
        Assert.Equal(new WorkerDeparture(50,0),far.Departures[0]);
        Assert.Equal(50,far.Plan.Parcels[0].Population);
        Assert.Equal(0,far.Plan.Workforce[0]);
        Assert.Equal(0,far.Plan.Limited.Unmatched[0]);
        Assert.Equal(20,far.Plan.Limited.Vacant[1]);
        Assert.Null(far.Review!.MeanSeconds);
        Assert.Null(far.Review.Reaches90Percent);
        Assert.Equal(0,far.Review.PositionCoverage);
        Assert.Equal(new WorkerDeparture(0,50),Pair(0).Departures[0]);
        Assert.Equal(0,Pair(3601,0).Departures[0].Total);
        Assert.Equal(0,Pair(0,population:0).Departures[0].Total);
    }

    [Fact]
    public void NoMigrationOnVolatilePricesOrMissingData()
    {
        var settings = new TrafficSettings { EmployedResidentPercent=100, WorkplaceAttendancePercent=100,
            WorkCarModePercent=100, WorkOccupantsPerVehicle=1, ShoppingVisitsPercent=0 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Fill(settings.ToWork,1,0,6);
        Array.Fill(settings.FromWork,1,72,6);
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,384,50/3.6,1800),(1,0,3900,1,20000)],
            [(0,0),(1,1)],2,10,90);
        TrafficParcel[] sites = [new(0,0,1,1,3600,0,0),new(1,0,1,1,0,3600,0)];
        var feedback = EmploymentFeedback.Solve(graph,sites,settings,cityTurn:true);
        Assert.False(feedback.Settled);
        Assert.Equal(3600,feedback.Review!.Above90,6);
        Assert.Equal(3600,feedback.Plan.Parcels[0].Population);
        Assert.Equal(0,feedback.Departures[0].Total);
        var unknown = WorkerDeparture.Screen(sites,[[0,double.NaN],[0,0]],[[0,120],[0,0]],settings,default);
        Assert.Equal(0,unknown.Exits[0].Total);
    }

    [Fact]
    public void PartialExitLeavesOtherWorkersAndNonWorkers()
    {
        var settings = new TrafficSettings();
        TrafficParcel[] sites = [new(0,0,1,1,100,0,0) { Skills=new(.25,0) },
            new(1,0,1,1,0,20,0) { Skills=new(0,1) },new(2,0,1,1,0,40,0)];
        double[][] times = [[0,600,3000],[600,0,900],[3000,900,0]];
        var screen = WorkerDeparture.Screen(sites,times,times,settings,default);
        var home = screen.Remaining[0];
        Assert.Equal(37.5,screen.Exits[0].TooFar);
        Assert.Equal(62.5,home.Population);
        Assert.Equal(12.5,home.Workers(.5));
        Assert.Equal(1,home.Skills.QualifiedShare);
        Assert.Equal(100,sites[0].Population);
        Assert.Equal(0,WorkerDeparture.Screen(screen.Remaining,times,times,settings,default).Exits[0].Total);
        sites[2]=sites[2] with { Jobs=0 };
        Assert.Equal(0,WorkerDeparture.Screen(sites,times,times,settings,default).Exits[0].Total);
    }

    [Fact]
    public void PreviewCommitReloadAndNewOccupants()
    {
        string path=Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            var city = new CityDocument(512,512);
            city.Traffic.IntrablockSeconds=5401;
            var session = new EditorSession(city);
            var template = session.CreateTemplate("Homes",256);
            template.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
            var zone = new SavedZone("homes","Houses",ZoneDesign.Residential());
            session.UseBlockZone(zone);
            ZoneStore.Write(Path.Combine(path,"zones"),zone);
            template.AddZoneMark(64,120,BuildingUse.Residential,4,zone.Id,zone.Design.PeoplePerSquareMeter);
            template.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.01f);
            TemplateMath.RecomputeAll(session.Library);
            Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,template.Id,0,0,out _));
            var before = city.Placements.Single().Stock!;
            Assert.True(before.OccupiedHomes>0 && before.ActiveJobs.Total>0);
            var snapshot = new TurnSnapshot(city,session.Library);
            var comparison = snapshot.TestAveraging();
            Assert.True(comparison.Experimental);
            Assert.Equal(14,comparison.Rounds.Length);
            Assert.NotNull(comparison.Review!.Response);
            Assert.False(snapshot.Commit(session,comparison));
            var result = snapshot.Calculate();
            Assert.Equal(before,city.Placements.Single().Stock);
            Assert.Equal(before.Residents/2,result.Departures[0].TooFar,6);
            Assert.True(snapshot.Commit(session,result));
            Assert.False(snapshot.Commit(session,result));
            var after = city.Placements.Single().Stock!;
            Assert.Equal(before.Residents/2,after.Residents,6);
            Assert.Equal(before.OccupiedHomes/2,after.OccupiedHomes);
            Assert.Equal(before.BuiltHomes,after.BuiltHomes);
            Assert.Equal(before.ActiveJobs,after.ActiveJobs);
            Assert.Equal(after.Last!.Departures,city.LastTurn!.Departures);
            Assert.Equal(0,city.Displaced.People);
            ProjectStore.Save(session,path);
            session=ProjectStore.Load(path).Session;
            city=session.City;
            Assert.Equal(after.Residents,city.Placements[0].Stock!.Residents,6);
            Assert.Equal(result.Review,city.LastTurn!.Review);
            Assert.Equal(after.Residents,city.LastTurn.Departures.Total,6);
            Assert.Equal(0,TrafficDemand.Compile(city,session.Library).Blocks[0].Workforce);
            var next=new TurnSnapshot(city,session.Library);
            var repeated=next.Calculate();
            Assert.Equal(0,repeated.Departures[0].Total);
            Assert.Equal(0,repeated.Plan.Workforce[0]);
            Assert.True(next.Commit(session,repeated));
            city.Traffic.IntrablockSeconds=900;
            session.SetStock(before.Id,1,1,1,1);
            var restored=new TurnSnapshot(city,session.Library).Calculate();
            Assert.Equal(before.Residents/4,restored.Plan.Workforce[0],6);
            Assert.Equal(0,restored.Departures[0].Total);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }
}
