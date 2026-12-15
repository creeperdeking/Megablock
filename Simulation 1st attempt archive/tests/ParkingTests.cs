using Xunit;

namespace Megablock.Tests;

public sealed class ParkingTests
{
    [Fact]
    public void CommercialFloor()
    {
        var commercial=ZoneDesign.For(BuildingUse.Commercial) with { Coverage=.5f, MaxFloors=2 };
        Assert.Equal(50,commercial.CommercialM2PerParkingSpace);
        Assert.Equal(50,30*commercial.ParkingPerJob+commercial.FloorParking(1000));
        Assert.Equal(0,ZoneDesign.For(BuildingUse.Office).FloorParking(1000));
        var library=new TemplateLibrary();
        var block=new BlockTemplate("retail","Retail",256,256);
        library.Add(block);
        library.ZoneDesigns.Add("shop",commercial);
        block.AddRoad(new(0,128,256,128,6));
        block.AddZoneMark(64,120,BuildingUse.Commercial,2,"shop",0,commercial.JobsPerSquareMeter);
        TemplateMath.RecomputeAll(library);
        var stats=block.Stats;
        double gross=block.FilledZones().Single().RealAreaM2*commercial.Coverage*commercial.MaxFloors;
        Assert.True(gross>0);
        Assert.Equal(stats.Jobs+gross/50,stats.Parking.Total,1e-6);
        var stock=BlockStock.Full(stats,2020).SetShares(0,0,.4,0);
        Assert.Equal(.4*stats.Parking.Total,stats.Parking.Built(stock).Total,1e-6);
        var revised=commercial with { ParkingPerJob=.5, CommercialM2PerParkingSpace=100 };
        library.ZoneDesigns["shop"]=revised;
        TemplateMath.RecomputeAll(library);
        Assert.Equal(stats.Jobs*.5+gross/100,block.Stats.Parking.Total,1e-6);
        var root=Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            ZoneStore.Write(root,new("shop","Shop",revised));
            Assert.Equal(revised,ZoneStore.ReadAll(root).Single().Design);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }

    [Fact]
    public void Supply()
    {
        var library=new TemplateLibrary();
        var road=new SavedRoad("road","Road",1,1,[RoadLane.Parking,RoadLane.Travel(3),RoadLane.Parking]);
        library.UpdateRoads([road]);
        var homes=ZoneDesign.Residential() with { ParkingPerHousehold=.75 };
        var office=ZoneDesign.For(BuildingUse.Office) with { ParkingPerJob=.25 };
        library.ZoneDesigns.Add("homes",homes);
        library.ZoneDesigns.Add("office",office);
        var block=new BlockTemplate("block","Block",256,256);
        library.Add(block);
        block.AddRoad(new(0,128,256,128,8,road.Id));
        block.AddZoneMark(64,120,BuildingUse.Residential,5,"homes",homes.PeoplePerSquareMeter);
        block.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.01f);
        var parent=new BlockTemplate("parent","Parent",512,512);
        parent.AddChild(new(block.Id,0,0));
        library.Add(parent);
        TemplateMath.RecomputeAll(library);
        var s=block.Stats;
        Assert.True(s.Jobs>0 && s.Dwellings>0);
        Assert.Equal(306,ParkingSupply.Curbside([new(0,128,256,128,8,road.Id)],library));
        // The block's two six-metre border roads each take three metres off the curb.
        Assert.Equal(304,s.Parking.Street);
        Assert.Equal(s.Dwellings!.Value*.75,s.Parking.Homes,1e-6);
        Assert.Equal(s.Jobs*.25,s.Parking.Jobs.Office,1e-6);
        Assert.Equal(s.Parking,parent.Stats.Parking);
        var built=s.Parking.Built(BlockStock.Full(s,2000).SetShares(.5,0,.2,0));
        Assert.Equal(304+s.Parking.Homes*.5+s.Parking.Jobs.Office*.2,built.Total,1e-6);
        Assert.True(ParkingSupply.Curbside([new(0,128,256,128,8,"road"),new(128,0,128,256,8)],library)<306);

        var root=Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            var zones=Path.Combine(root,"zones");
            ZoneStore.Write(zones,new("homes","Homes",homes));
            ZoneStore.Write(zones,new("office","Office",office));
            Assert.Equal(.25,ZoneStore.ReadAll(zones).Single(z=>z.Id=="office").Design.ParkingPerJob);
            Assert.Equal(.75,ZoneStore.ReadAll(zones).Single(z=>z.Id=="homes").Design.ParkingPerHousehold);
            var city=new CityDocument(512,512);
            city.Placements.Add(new(block.Id,0,0));
            city.Reconcile(library);
            string archive=ProjectStore.CaptureDesigns(city,library);
            library.UpdateRoads([]);
            library.ZoneDesigns.Clear();
            TemplateMath.RecomputeAll(library);
            ProjectStore.RestoreDesigns(city,library,archive,root);
            Assert.Equal(s.Parking,library.Find(city.Placements[0].TemplateId)!.Stats.Parking);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }

    [Fact]
    public void Overflow()
    {
        TrafficParcel[] sites=Enumerable.Range(0,4).Select(i=>new TrafficParcel(i*256,0,256,256,0,0,0)).ToArray();
        List<int>[] near=[[1],[0,2],[1],[]];
        ParkingPeriod[] Price(double[] spaces,double[] demand) =>
            ParkingPlan.Reserve(sites,near,spaces,demand,default);
        var low=Price([10,0,0,0],[1,0,0,0])[0];
        var high=Price([10,0,0,0],[9,0,0,0])[0];
        Assert.True(low.SearchSeconds<high.SearchSeconds && low.WalkSeconds<high.WalkSeconds);
        var direct=Price([0,5,0,0],[5,0,0,0]);
        var farther=Price([0,5,5,0],[5,5,0,0]);
        Assert.Equal(5,farther[0].Elsewhere);
        Assert.Equal(5,farther[2].Used);
        Assert.True(farther[0].WalkSeconds>direct[0].WalkSeconds);
        Assert.Equal(2*direct[0].DriveSeconds,farther[0].DriveSeconds,1e-6);
        var limited=Price([0,3,0,100],[4,0,8,0]);
        Assert.Equal(1,limited[0].Reserved,1e-6);
        Assert.Equal(2,limited[2].Reserved,1e-6);
        Assert.Equal(9,limited.Sum(p=>p.Shortage),1e-6);
        Assert.Equal(0,limited[3].Used);
        Assert.Equal(limited.Sum(p=>p.Reserved),limited.Sum(p=>p.Used),1e-6);
        var choice=Price([10,0,10,0],[9,1,1,0]);
        Assert.Equal(9,choice[0].Used);
        Assert.Equal(2,choice[2].Used);
    }

    private static EmploymentFeedback Run(double spaces,bool shopping=false,bool carFree=false,bool remote=false,
        NetworkMode method=NetworkMode.Spillback)
    {
        var city=new CityDocument(1536,256) { Year=2020 };
        var session=new EditorSession(city);
        var t=city.Traffic;
        t.ShoppingVisitsPercent=shopping ? 50 : 0;
        t.WorkplaceAttendancePercent=100;
        t.WorkCarModePercent=carFree || shopping ? 0 : 100;
        t.ShoppingCarModePercent=carFree ? 0 : 100;
        t.WorkOccupantsPerVehicle=t.ShoppingOccupantsPerVehicle=1;
        void Add(string id,int x,TemplateStats stats)
        {
            var template=new BlockTemplate(id,id,256,256);
            template.ApplyStats(stats);
            session.Library.Add(template);
            city.Placements.Add(new(id,x,0));
        }
        Add("home",0,new(0,1000,0,0,Dwellings:400,DwellingsBySize:new HomeMix(120,130,150),DesignParking:default(ParkingSupply)));
        Add("jobs",256,new(0,0,300,0,shopping ? 0 : 300,shopping ? 300 : 0,CommercialFloorM2:shopping ? 5000 : 0,
            DesignParking:new ParkingSupply(remote ? 0 : spaces,0,default)));
        if (remote)
        {
            Add("middle",512,TemplateStats.Zero);
            Add("parking",768,new(0,0,0,0,DesignParking:new ParkingSupply(spaces,0,default)));
        }
        return new TurnSnapshot(city,session.Library).Calculate(networkMode:method,
            fractional:method==NetworkMode.Spillback,evolve:true);
    }

    [Fact]
    public void Employment()
    {
        var denied=Run(0);
        Assert.Equal(0,denied.Review!.Filled);
        Assert.Equal(300,denied.Plan.Limited.Vacant.Sum(),1e-6);
        Assert.Equal(0,denied.Departures.Sum(d=>d.Total));
        Assert.Equal(0,denied.Plan.JobsFrom[0].InRange);
        Assert.True(Run(0,carFree:true).Review!.Filled>0);
        var limited=Run(100);
        Assert.InRange(limited.Review!.Filled,1,100+1e-6);
        foreach (var method in new[]{ NetworkMode.None,NetworkMode.Reroute,NetworkMode.Spillback,NetworkMode.QueuedBoth })
        {
            var ample=Run(1000,method:method);
            BehaviourTests.Verify(ample);
            var free=ample.Plan.Congestion!.Free;
            Assert.Equal(50,free.Outward[0][0]);
            Assert.Equal(100,free.Outward[0][1]);
            var p=ample.Behaviour!.Parts!;
            Assert.Equal(200,p.LocalAccess,1e-6);
            Assert.True(p.Search>0 && p.Walk>0 && p.ParkingDrive>0);
            Assert.True(ample.Review!.Filled>limited.Review.Filled);
            var price=BlockParking.Costs(ample.Plan.Parcels[0].Parking,ample.Plan.Parcels[1].Parking);
            Assert.Equal(100+price.Out,ample.Review.OutSeconds!.Value,1e-6);
            Assert.Equal(100+price.Back,ample.Review.BackSeconds!.Value,1e-6);
        }
        var remote=Run(1000,remote:true);
        Assert.True(remote.Plan.Parcels[1].Parking!.Day.Elsewhere>0);
        // The only spaces are three blocks from home and two from work.
        // Both long walks and their return legs put the job over budget.
        Assert.True(remote.Plan.Cost(0,1).Total>Commute.Budget);
        Assert.Equal(0,remote.Review!.Filled);
        Assert.Equal(0,remote.Departures.Sum(d=>d.Total));
    }

    [Fact]
    public void Shopping()
    {
        var denied=Run(0,shopping:true);
        Assert.True(denied.Review!.Filled>0);
        Assert.Equal(0,denied.Behaviour!.ServedVisits);
        Assert.True(denied.Review.UnmetShopping>0);
        var shortfall=Run(10,shopping:true);
        Assert.True(shortfall.Behaviour!.ServedVisits>0 && shortfall.Review!.UnmetShopping>0);
        var served=Run(1000,shopping:true);
        Assert.True(served.Behaviour!.ServedVisits>shortfall.Behaviour.ServedVisits);
        Assert.True(Run(0,shopping:true,carFree:true).Behaviour!.ServedVisits>0);
    }
}
