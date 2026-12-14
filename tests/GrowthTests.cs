using Xunit;

namespace Megablock.Tests;

public class GrowthTests
{
    private static double EntrySize => HouseholdMix.PeoplePerHome(PopulationStructure.Seed(2022)!);

    private static BlockStock Homes(double residents, HomeSize size=HomeSize.Family) =>
        BlockStock.Full(new(0,residents,0,0,Dwellings:residents/4,
            DwellingsBySize:HomeMix.Units(size,residents/4)),2020) with { Residents=residents, Skills=new(1,1) };

    private static BlockStock Office(double jobs) =>
        BlockStock.Full(new(0,0,jobs,0,jobs),2020) with { Skills=new(1,1) };

    // Sites 0 and 2 can reach workplace 1. Alter the return leg to 2 alone.
    private static EmploymentFeedback Trial(BlockStock start,BlockStock jobs,BlockStock other,
        double back=100,double shopping=30)
    {
        BlockStock[] stocks=[start,jobs,other];
        var settings = new TrafficSettings { EmployedResidentPercent=50,ShoppingVisitsPercent=shopping };
        var road=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,100,1,10000),(1,0,100,1,10000),(2,1,1800,1,10000),
             (1,2,Math.Max(1,back),1,back<0 ? 0 : 10000)],[(0,0),(1,1),(2,2)],3,0,90);
        var sites=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,
            s.ActiveJobs.Commercial*40) { Skills=s.Skills,
                Qualifications=QualificationPlan.For(s,2020,null,50) }).ToArray();
        var placements=stocks.Select((s,i)=>new Placement("p",i,0) { Stock=s }).ToArray();
        var result=EmploymentFeedback.Solve(road,sites,settings,cityTurn:true,stocks:stocks);
        return CensusReport.Project(result,placements,2022,default,evolve:true);
    }

    [Fact]
    public void Moves()
    {
        var source=Homes(100);
        var target=Homes(200).SetShares(1,0,0,0);
        var r=Trial(source,Office(50),target);
        var g=r.Growth!;
        Assert.InRange(g.Total.Moved,.01,10);
        Assert.Equal(0,g.Total.Arrivals,7);
        Assert.Equal(0,g.Total.HomesBuilt,7);
        Assert.Equal(g.Changes[0].Out,g.Changes[2].In,7);
        Assert.Equal(100,g.Changes.Sum(c=>c.EndResidents),7);
        Assert.Equal(100,r.Plan.Parcels[0].Population);
        Assert.Equal(0,r.Plan.Parcels[2].Population);
        var moved=g.Apply(2,target);
        var stayed=g.Apply(0,source);
        Assert.Equal(50,moved.Residents*moved.Labour!.Share+stayed.Residents*stayed.Labour!.Share,7);
        Assert.Equal(1,moved.Labour.Remaining!.Value.VeryHigh,7);
        // Work-related moves now draw only from the non-retired cohort.
        var profile=r.Population![0]!;
        Assert.Equal(profile.Share(0,18)/profile.Share(0,65),moved.Population!.Share(0,18),7);
        Assert.Equal(0,moved.Population.Share(65,101));
        Assert.Equal(100*profile.Share(65,101),stayed.Residents*stayed.Population!.Share(65,101),7);
        Assert.Equal(0,Trial(source,Office(50),target,back:-1).Growth!.Total.Moved);
        var expensive=new RentQuote(50,5,5,5,0);
        var history=r.Census![2]! with { Rents=new(null,null,expensive,0,0,default,0) };
        var priced=target with { Last=new(2020,0,0,0,0,0,0,null,Census:history) };
        Assert.Equal(0,Trial(source,Office(50),priced).Growth!.Total.Moved);
        // All solo households already fit. More studios cannot accommodate
        // the unmet parent and couple households.
        var studios=Homes(100,HomeSize.Compact) with { ZonedHomes=100,ZonedBySize=new(100,0,0) };
        var small=Homes(200,HomeSize.Compact).SetShares(1,0,0,0);
        Assert.Equal(0,Trial(studios,Office(50),small).Growth!.Total.Moved);
        Assert.True(Trial(studios,Office(50),target).Growth!.Total.Moved>0);
    }

    [Fact]
    public void Boundaries()
    {
        var empty=Homes(0);
        var homes=Homes(200).SetShares(0,0,0,0);
        var jobs=Office(100).SetShares(0,0,0,0);
        var edge=Trial(empty,jobs,homes,3600);
        Assert.Equal(5400,edge.Plan.Cost(2,1).Total,7);
        Assert.True(edge.Growth!.Total.Arrivals>0);
        Assert.Null(edge.Growth.Total.EntryBarriers);
        var far=Trial(empty,jobs,homes,3601).Growth!.Total;
        Assert.Equal(0,far.Arrivals);
        Assert.Equal(10,far.EntryBarriers!.OverBudget,7);
        Assert.Equal(0,far.EntryBarriers.Vacant);
        Assert.Equal(50,Trial(empty,jobs,homes.SetShares(1,0,0,0),-1).Growth!.Total.EntryBarriers!.Unreachable,6);
        Assert.Equal(50,Trial(empty,Office(0),homes.SetShares(1,0,0,0)).Growth!.Total.EntryBarriers!.NoJobs,6);
        Assert.Equal(0,Trial(empty,jobs,homes,-1).Growth!.Total.Openings);
        Assert.Equal(0,Trial(empty,jobs,homes,-1).Growth!.Total.HomesBuilt);
    }

    [Fact]
    public void Demand()
    {
        var empty=Homes(0);
        var homes=Homes(200).SetShares(0,0,0,0);
        var jobs=Office(100).SetShares(0,0,0,0);
        Assert.Equal(0,Trial(empty,Office(0),homes).Growth!.Total.Changed);
        Assert.Equal(0,Trial(empty,jobs,empty).Growth!.Total.Changed);
        var seed=Trial(empty,jobs,homes);
        var g=seed.Growth!;
        Assert.Equal(10*EntrySize,g.Total.Arrivals,7);
        Assert.Equal(5*EntrySize,g.Total.NewWorkers,7);
        Assert.Equal(5*EntrySize,g.Total.Openings,7);
        Assert.Equal(10,g.Total.HomesBuilt,7);
        Assert.Equal(0,seed.Review!.Filled);
        Assert.Equal(0,seed.Plan.Jobs.Sum());
        var local=Trial(Homes(100),jobs,empty);
        Assert.Equal(20,local.Growth!.Total.Openings,7);
        Assert.Equal(0,local.Growth.Total.Arrivals);
        var mismatch=Homes(100) with { Skills=new(0,1) };
        Assert.Equal(0,Trial(mismatch,jobs,empty).Growth!.Total.Openings);
        var shops=BlockStock.Full(new(0,0,100,0,0,100),2020).SetShares(0,0,0,0);
        Assert.Equal(0,Trial(Homes(100),shops,empty,shopping:0).Growth!.Total.Openings);
        Assert.Equal(1.5,Trial(Homes(100),shops,empty).Growth!.Total.Openings,6);
    }

    [Fact]
    public void Vacancies()
    {
        var homes=Homes(200).SetShares(.5,0,0,0);
        var jobs=Office(100).SetShares(0,0,1,.05);
        var g=Trial(Homes(0),jobs,homes).Growth!;
        Assert.Equal(0,g.Total.JobsBuilt);
        Assert.Equal(Math.Max(0,50/EntrySize-25),g.Total.HomesBuilt,7);
        var scarce=Trial(Homes(0),jobs,homes.SetShares(.4,0,0,0)).Growth!;
        Assert.Equal(50/EntrySize-20,scarce.Total.HomesBuilt,7);
        Assert.Equal(25,g.Total.NewWorkers,7);
        Assert.Equal(20,g.Total.Openings,7);
        Assert.Equal(50,g.Total.Arrivals,7);
        var unknown=homes with { ZonedBySize=null };
        var lack=Trial(Homes(0),jobs,unknown).Growth!;
        Assert.Equal(1,lack.Total.UnknownHousing);
        Assert.Equal(0,lack.Total.Arrivals);
    }

    [Fact]
    public void PersistentVacancy()
    {
        var empty = Homes(0);
        var design = new TemplateStats(0,100,0,0,Dwellings:100,DwellingsBySize:new(0,0,100));
        // Hold headcount fixed for the demolition control, without retiree migration.
        var adults=MigrationTests.Age(2020,32);
        var block = BlockStock.Full(design,2020) with { Population=adults,
            Residents=45*HouseholdMix.PeoplePerHome(PopulationStructure.Advance(adults,2022)) };
        DevelopmentPlan Close(BlockStock s) => Trial(s,Office(0),empty).Growth!;

        var first = Close(block);
        Assert.Equal(0,first.Total.HomesRemoved);
        Assert.Equal(50,first.Total.HomesAtRisk,7);
        var one = first.Apply(0,block);
        Assert.Equal(100,one.BuiltHomes);
        var second = Close(one);
        var two = second.Apply(0,one);
        Assert.Equal(50,second.Total.HomesRemoved,7);
        Assert.Equal(0,second.Total.HomesBuilt);
        Assert.Equal(1,second.Total.Changed);
        Assert.Equal(50,two.BuiltHomes!.Value,7);
        Assert.Equal(block.Residents,two.Residents);
        Assert.Equal(100,two.ZonedHomes);
        Assert.Equal(.5,second.Changes[0].BuiltShare,7);
        Assert.Equal(0,Close(two).Total.HomesRemoved);
        Assert.Equal(0,Close(block.SetShares(1,.9,0,0)).Total.HomesAtRisk);

        // More vacancy in the second period only ages the original portion.
        var lower = one.SetShares(1,.18,0,0);
        var decline = Close(lower);
        Assert.Equal(50,decline.Total.HomesRemoved,7);
        Assert.Equal(30,decline.Total.HomesAtRisk,7);
        Assert.Equal(30,Close(decline.Apply(0,lower)).Total.HomesRemoved,7);
        var recovered = one.SetShares(1,1,0,0);
        Assert.Equal(0,recovered.PendingRemovalCapacity);
        Assert.Equal(0,Close(recovered).Total.HomesRemoved);
        Assert.Equal(0,one.Rezone(design with { Dwellings=120,DwellingsBySize=new(0,0,120) }).PendingRemovalCapacity);
        Assert.Equal(0,one.SetShares(.7,.4,0,0).PendingRemovalCapacity);

        // A single family home is still needed. The fixed mix cannot
        // shrink compact capacity without losing part of that home.
        var mix = BlockStock.Full(design with { DwellingsBySize=new(99,0,1) },2020).SetShares(1,.45,0,0);
        var constrained = Trial(mix,Office(0),empty);
        Assert.True(constrained.Census![0]!.Housing!.Demand.Family>1);
        Assert.Equal(0,constrained.Growth!.Total.HomesAtRisk);
        var unknown = one with { ZonedBySize=null };
        Assert.Equal(0,Close(unknown).Total.HomesRemoved);
        Assert.Equal(0,Close(unknown).Apply(0,unknown).PendingRemovalCapacity);
    }

    [Fact]
    public void Recovery()
    {
        var empty = Homes(0);
        var block = Homes(200).SetShares(1,0,0,0);
        DevelopmentPlan Close(BlockStock s,double jobs) => Trial(empty,Office(jobs),s).Growth!;
        var pending = Close(block,0).Apply(2,block);
        Assert.Equal(pending.ZonedResidents,pending.PendingRemovalCapacity);
        var refill = Close(pending,100);
        Assert.Equal(50*EntrySize,refill.Total.Arrivals,7);
        Assert.Equal(0,refill.Total.HomesRemoved);
        Assert.Equal(0,refill.Total.HomesAtRisk);
        var partial = Close(pending,25);
        Assert.Equal(50,partial.Total.Arrivals,7);
        Assert.Equal(50-50/EntrySize/.9,partial.Total.HomesRemoved,7);
        Assert.Equal(50/EntrySize/.9,partial.Apply(2,pending).BuiltHomes!.Value,7);
        Assert.Equal(0,partial.Total.HomesBuilt);
        // A grant to a newcomer is additional to the needs of the
        // residents already here, including households priced out.
        var occupied = pending.SetShares(1,.2,0,0);
        var mixed = Trial(empty,Office(35),occupied);
        var change = mixed.Growth!.Changes[2];
        var retained = mixed.Growth.Apply(2,occupied);
        Assert.True(change.Arrivals>0 && change.HomesRemoved>0);
        Assert.True(retained.BuiltHomes+1e-7 >= mixed.Census![2]!.Housing!.Demand.Total+change.Arrivals/EntrySize);
        var removed = Close(pending,0);
        Assert.Equal(50,removed.Total.HomesRemoved,7);
        var site = removed.Apply(2,pending);
        Assert.Equal(0,site.BuiltResidents);
        Assert.Equal(50,site.ZonedHomes);
        var rebuild = Close(site,100);
        Assert.Equal(10,rebuild.Total.HomesBuilt,7);
        Assert.Equal(10*EntrySize,rebuild.Total.Arrivals,7);
        Assert.Equal(0,rebuild.Total.HomesAtRisk);
    }

    [Fact]
    public void Turns()
    {
        string path=Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            var city=new CityDocument(512,512) { Year=2020 };
            var session=new EditorSession(city);
            var zone=new SavedZone("res","Homes",ZoneDesign.Residential());
            ZoneStore.Write(Path.Combine(path,"zones"),zone);
            var block=session.CreateTemplate("Town",256);
            block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
            session.UseBlockZone(zone);
            block.AddZoneMark(64,120,BuildingUse.Residential,5,zone.Id,zone.Design.PeoplePerSquareMeter);
            block.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.01f);
            TemplateMath.RecomputeAll(session.Library);
            Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,block.Id,0,0,out _,zoned:true));
            var original=city.Placements.Single().Stock!;
            Assert.True(original.ZonedResidents>0 && original.ZonedJobs.Total>0);
            Assert.Equal(0,original.Residents+original.BuiltResidents+original.BuiltJobs.Total);
            // This fixture exercises the enabled immigration path explicitly.
            var paused=new TurnSnapshot(city,session.Library,freezeNaturalChange:false,pauseDemography:true)
                .Calculate(evolve:true).Growth!.Total;
            Assert.Equal(0,paused.Arrivals);
            Assert.Equal(0,paused.NewWorkers);
            Assert.Null(paused.EntryBarriers);
            var input=new TurnSnapshot(city,session.Library,freezeNaturalChange:false,pauseDemography:false);
            var first=input.Calculate(evolve:true);
            Assert.Equal(first.Growth!.Changes,input.Calculate(evolve:true).Growth!.Changes);
            Assert.Equal(original,city.Placements[0].Stock);
            Assert.True(first.Growth.Total.Arrivals>0);
            Assert.True(input.Commit(session,first));
            Assert.False(input.Commit(session,first));
            var after=city.Placements[0].Stock!;
            Assert.Equal(0,after.Last!.Filled);
            Assert.Equal(first.Growth.Changes[0],after.Last.Growth);
            Assert.Equal(first.Growth.Total.Arrivals,after.Residents,7);
            Assert.Equal(2022,city.Year);
            ProjectStore.Save(session,path);
            var reload=ProjectStore.Load(path).Session;
            Assert.Equal(after,reload.City.Placements[0].Stock);
            Assert.Equal(first.Growth.Total,reload.City.LastTurn!.Growth);
            var next=new TurnSnapshot(reload.City,reload.Library,freezeNaturalChange:false,pauseDemography:false);
            var second=next.Calculate(evolve:true);
            Assert.True(second.Review!.Filled>0);
            Assert.Equal(after.ActiveJobs.Total,second.Plan.Jobs[0],7);
            Assert.True(next.Commit(reload,second));
            Assert.Equal(2024,reload.City.Year);
            Assert.True(reload.City.Placements[0].Stock!.Residents>after.Residents);
            for (int k=0;k<8;k++)
            {
                var previous=reload.City.Placements[0].Stock!;
                var round=new TurnSnapshot(reload.City,reload.Library,freezeNaturalChange:false,pauseDemography:false);
                var update=round.Calculate(evolve:true);
                Assert.True(round.Commit(reload,update));
                var live=reload.City.Placements[0].Stock!;
                Assert.InRange(live.BuiltResidents,previous.BuiltResidents,live.ZonedResidents);
                Assert.InRange(live.OccupiedHomes!.Value,0,live.BuiltHomes!.Value+1e-7);
                Assert.Equal(live.Counts,update.Growth!.Total.Households);
                Assert.InRange(live.Crowding,0,previous.Crowding+Math.Max(0,update.Growth!.Total.Vital.Net)+1e-7);
                Assert.InRange(live.ActiveJobs.Total,previous.ActiveJobs.Total,live.ZonedJobs.Total);
                Assert.Equal(previous.Residents+update.Growth.Total.Vital.Net+update.Growth.Total.Arrivals-update.Departures[0].People-
                    update.Growth.Total.Migration.RetireesLeft,
                    live.Residents,7);
                Assert.Equal(0,reload.City.Displaced.People,7);
            }
            var stale=new TurnSnapshot(reload.City,reload.Library,freezeNaturalChange:false,pauseDemography:false);
            var future=stale.Calculate(evolve:true);
            reload.SetStock(after.Id,1,1,1,1);
            Assert.False(stale.Commit(reload,future));
            Assert.Throws<OperationCanceledException>(()=>stale.Calculate(token:new(true),evolve:true));
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }
}
