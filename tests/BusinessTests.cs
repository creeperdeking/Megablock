using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class BusinessTests
{
    private static BlockStock Site(double retail,double office=0) =>
        BlockStock.Full(new(0,0,retail+office,0,office,retail),2020) with { Skills=new(1,1) };

    private static EmploymentFeedback Trial(BlockStock[] jobs,double visits=30,double outward=100,
        double back=100,double shopping=100,double incumbent=1200,bool decisions=false,double skilled=1)
    {
        // Only the first block supplies workers. It has no spare housing,
        // so an outside entrant cannot mask a labour shortage.
        var home=BlockStock.Full(new(0,100,0,0),2020) with
            { Population=MigrationTests.Age(2020,32),Skills=new(skilled,1) };
        BlockStock[] stocks=[home,..jobs];
        var settings=new TrafficSettings { EmployedResidentPercent=100,ShoppingVisitsPercent=visits };
        var parcels=stocks.Select((s,i)=>new TrafficParcel(i,0,1,1,s.Residents,s.ActiveJobs.Total,
            s.ActiveJobs.Commercial*40) { Qualifications=QualificationPlan.For(s,2020,s.Population,100),Skills=s.Skills }).ToArray();
        int n=stocks.Length;
        double[][] Matrix(double leg) => Enumerable.Range(0,n).Select(_=>Enumerable.Repeat(leg,n).ToArray()).ToArray();
        var go=Matrix(100);
        var ret=Matrix(100);
        var shops=Matrix(shopping);
        shops[0][1]=incumbent;
        for (int j=2;j<n;j++)
        {
            go[0][j]=go[j][1]=outward;
            ret[0][j]=ret[j][1]=back;
        }
        var start=new WorkAccess(parcels,settings,go,ret,feedback:true);
        var market=new Market(start,stocks,shops,shops,default,businessDynamics:true);
        var plan=new WorkAccess(parcels,settings,go,ret,feedback:true,market:market);
        var result=new EmploymentFeedback(plan,new("",[]),[],false,false,0) { Departures=new WorkerDeparture[n] };
        return CensusReport.Project(result,stocks.Select((s,i)=>new Placement("p",i,0){Stock=s}).ToArray(),
            2022,default,evolve:true,businessDecisions:decisions);
    }

    [Fact]
    public void Markets()
    {
        BusinessAccess Read(double back,double shopping=300)
        {
            var turn=Trial([Site(0,10),Site(0)],outward:1800,back:back,shopping:shopping);
            Assert.Equal(0,turn.Plan.Economy![2].Customers);
            Assert.Equal(0,turn.Plan.Jobs[2]);
            return turn.Growth!.Changes[2].Business!.Access;
        }
        var edge=Read(3600);
        Assert.Equal(100,edge.Labour.VeryHigh,6);
        Assert.Equal(100*Math.Exp(-2700d/1200),edge.EffectiveLabour,6);
        Assert.Equal(30*Math.Exp(-300d/480),edge.Customers,6);
        Assert.Equal(10*Math.Pow(.5,2700d/600),edge.Offices,6);
        Assert.Equal(edge.Offices,edge.Businesses,6);
        Assert.Equal(0,Read(3601).Labour.Total);
        Assert.True(Read(3300).EffectiveLabour>edge.EffectiveLabour);
        var cut=Read(double.PositiveInfinity,double.PositiveInfinity);
        Assert.Equal(0,cut.Customers+cut.Businesses+cut.Labour.Total);
        var unknown=Read(double.NaN,double.NaN);
        Assert.Equal(100,unknown.UnknownLabour,6);
        Assert.Equal(30,unknown.UnknownVisits,6);
    }

    [Fact]
    public void Sales()
    {
        var shop=Site(40);
        var first=Trial([shop]);
        var b=first.Growth!.Total.Business!;
        Assert.Equal(80,b.Capacity,6);
        Assert.Equal(30,b.Visits,6);
        Assert.Equal(20,b.AtRisk,6);
        Assert.Equal(0,b.Closed);
        var pending=first.Growth.Apply(1,shop);
        var recover=Trial([pending],visits:60).Growth!;
        Assert.Equal(0,recover.Total.Business!.Closed+recover.Total.Business.AtRisk,6);
        var high=Trial([pending],visits:100);
        Assert.Equal(80,high.Plan.Economy![1].Customers,6);
        Assert.Equal(20,high.Plan.Economy[0].Unmet,6);
        var second=Trial([pending]).Growth!;
        var reduced=second.Apply(1,pending);
        Assert.Equal(20,second.Total.Business!.Closed,6);
        Assert.Equal(20,reduced.ActiveJobs.Commercial,6);
        Assert.Equal(40,reduced.BuiltJobs.Commercial,6);
        var third=Trial([reduced]).Growth!;
        var vacant=third.Apply(1,reduced);
        Assert.Equal(0,third.Total.Business!.Removed);
        var fourth=Trial([vacant]).Growth!;
        Assert.Equal(20,fourth.Total.Business!.Removed,6);
        Assert.Equal(20,fourth.Apply(1,vacant).BuiltJobs.Commercial,6);
        Assert.Equal(40,fourth.Apply(1,vacant).ZonedJobs.Commercial,6);
    }

    [Fact]
    public void Competition()
    {
        var empty=Site(100).SetShares(0,0,0,0);
        var baseShop=Site(20);
        var small=Trial([baseShop,empty,empty],shopping:1800);
        Assert.Equal(0,small.Growth!.Total.Openings);
        var better=Trial([baseShop,empty,empty]);
        var g=better.Growth!;
        Assert.Equal(0,better.Plan.Economy![0].Unmet,6);
        Assert.Equal(30,better.Plan.Economy[1].Customers,6);
        Assert.InRange(g.Total.Openings,.01,15);
        Assert.Equal(g.Total.Openings*2,g.Total.Business!.ContestedVisits,6);
        Assert.Equal(0,better.Plan.Economy[2].Customers);
        var after=Trial([baseShop,g.Apply(2,empty),g.Apply(3,empty)]);
        Assert.True(after.Plan.Economy![1].Customers<30);
        Assert.Equal(30,after.Plan.Economy.Sum(e=>e.Customers),6);
        Assert.True(after.Growth!.Changes[1].Business!.Next.Unsupported.Commercial>0);
        Assert.Equal(0,Trial([baseShop,empty],back:5400).Growth!.Total.Openings);
    }

    [Fact]
    public void Reuse()
    {
        var vacant=Site(50).SetShares(0,0,1,0) with
            { BusinessWait=new(default,new(0,50,0,0,0)) };
        var g=Trial([vacant]).Growth!;
        Assert.Equal(10,g.Total.Openings,6);
        Assert.Equal(0,g.Total.JobsBuilt,6);
        Assert.Equal(40,g.Total.Business!.Removed,6);
        Assert.Equal(10,g.Apply(1,vacant).BuiltJobs.Commercial,6);
        var mixed=Site(40,20);
        var pending=Trial([mixed],visits:0).Growth!.Apply(1,mixed);
        var closed=Trial([pending],visits:0).Growth!.Apply(1,pending);
        Assert.Equal(0,closed.ActiveJobs.Commercial,6);
        Assert.Equal(20,closed.ActiveJobs.Office,6);
    }

    [Fact]
    public void Parking()
    {
        double Potential(double stalls)
        {
            var city=new CityDocument(512,256) { Year=2020 };
            var session=new EditorSession(city);
            city.Traffic.WorkCarModePercent=0;
            city.Traffic.ShoppingCarModePercent=100;
            var home=new BlockTemplate("home","Home",256,256);
            home.ApplyStats(new(0,100,0,0,DesignParking:new ParkingSupply(0,100,default)));
            session.Library.Add(home);
            city.Placements.Add(new("home",0,0));
            var job=new BlockTemplate("shop","Shop",256,256);
            job.ApplyStats(new(0,0,100,0,0,100,CommercialFloorM2:4000,
                DesignParking:new ParkingSupply(0,0,new(0,stalls,0,0,0))));
            session.Library.Add(job);
            city.Placements.Add(new("shop",256,0) { Stock=BlockStock.Full(job.Stats,2020).SetShares(0,0,0,0) });
            var r=new TurnSnapshot(city,session.Library).Calculate(evolve:true);
            Assert.Equal(0,r.Plan.Economy![1].Customers);
            return r.Growth!.Total.Openings;
        }
        Assert.Equal(0,Potential(0));
        Assert.True(Potential(100)>0);
    }

    [Fact]
    public void Rents()
    {
        BusinessChange Prospect(double time) => Trial([Site(0,10),Site(0)],outward:time,back:time,shopping:time)
            .Growth!.Changes[2].Business!;
        var near=Prospect(100);
        var far=Prospect(1200);
        Assert.True(near.OfficeRent!.Ask>far.OfficeRent!.Ask);
        Assert.True(near.RetailRent!.Ask>far.RetailRent!.Ask);
        Assert.Null(near.OfficeRent.Margin);
        Assert.Null(near.RetailRent.Margin);
        Assert.Null(Prospect(double.NaN).OfficeRent);
        Assert.Null(Prospect(double.NaN).RetailRent);

        var mixed=Site(20,20);
        var turn=Trial([mixed]);
        var g=turn.Growth!;
        var business=g.Changes[1].Business!;
        var office=business.OfficeRent!;
        var retail=business.RetailRent!;
        var e=turn.Plan.Economy![1];
        Assert.Equal(20,office.Positions,6);
        Assert.Equal(20,retail.Positions,6);
        Assert.Equal(turn.Plan.Economy.Sum(x=>x.ResidentPayTotal),office.Payroll+retail.Payroll,6);
        Assert.Equal(1.09*e.Productivity*office.Payroll/e.OfficePay,office.ValueAdded,6);
        Assert.Equal(30*(.85+BusinessRent.ReferenceAsk)/1.5,retail.ValueAdded,6);
        Assert.Equal((retail.ValueAdded-retail.Payroll)/20-retail.Ask,retail.Margin!.Value,6);
        Assert.Equal(office.Margin!.Value,g.Total.Business!.OfficeRent!.MeanMargin,6);
        var spare=Trial([Site(40,40).SetShares(0,0,1,.5)]).Growth!.Changes[1].Business!;
        Assert.True(spare.OfficeRent!.Ask<office.Ask);
        Assert.True(spare.RetailRent!.Ask<retail.Ask);
        Assert.True(Trial([mixed],visits:0).Growth!.Changes[1].Business!.RetailRent!.Margin<retail.Margin);
        var average=SpaceSummary.For([new(.2,10,5,2),new(.1,30,3,6),near.RetailRent,null])!;
        Assert.Equal(.125,average.MeanAsk,6);
        Assert.Equal(-.125,average.MeanMargin,6);
        Assert.Equal(30,average.LossPositions);
    }

    [Fact]
    public void Calibration()
    {
        // A staffed district in the range of the 2022 Uniform zoning
        // observations. Each sector leases 100 spaces. Money is per workday.
        var site=Site(100,100);
        var access=new BusinessAccess(default,100000,32000,80000,60000,0,0);
        var change=new BusinessChange(access,default,default,default,default,default,100,0,true,true);
        var market=new BlockEconomy(0,1.18,1.085,100,0,100,0,1,1,200,170,0,0,0,0,0,0);
        var pay=new SectorPay { Office=128*market.OfficePay,Retail=85 };
        var healthy=BusinessRent.Report(change,site,market,pay);
        Assert.InRange(healthy.OfficeRent!.Margin!.Value,.05,.10);
        Assert.InRange(healthy.RetailRent!.Margin!.Value,.05,.10);
        var edge=BusinessRent.Report(change with { Access=access with
            { EffectiveLabour=50000,Offices=10000,Customers=10000 } },site,market,pay);
        Assert.True(healthy.OfficeRent.Ask>edge.OfficeRent!.Ask);
        Assert.True(healthy.RetailRent.Ask>edge.RetailRent!.Ask);
        var strong=BusinessRent.Report(change,site,market with { Customers=200 },pay);
        Assert.True(strong.RetailRent!.Margin>.10);
        var weak=BusinessRent.Report(change,site,market with { Customers=100,OfficeFilled=0 },
            new SectorPay { Retail=85 });
        Assert.True(weak.OfficeRent!.Margin<0);
        Assert.True(weak.RetailRent!.Margin<0);
        var reference=BusinessRent.Report(change with { Access=access with { Customers=20000 } },
            site,market with { Customers=150 },pay);
        Assert.Equal(0,reference.RetailRent!.Margin!.Value,7);
    }

    [Fact]
    public void RentHistory()
    {
        var site=Site(40,20);
        var first=Trial([site]).Growth!;
        var change=first.Changes[1];
        var b=change.Business!;
        var pending=first.Apply(1,site);
        EmploymentFeedback Preview(double previousAsk)
        {
            var history=b with { OfficeRent=b.OfficeRent! with { Ask=previousAsk },
                RetailRent=b.RetailRent! with { Ask=previousAsk } };
            var prior=new BlockEmployment(2020,0,0,0,0,60,60,null,Growth:change with { Business=history });
            return Trial([pending with { Last=prior },Site(10,10).SetShares(0,0,0,0)]);
        }
        var low=Preview(.1);
        var high=Preview(.5);
        var a=low.Growth!.Changes[1].Business!;
        var z=high.Growth!.Changes[1].Business!;
        Assert.Equal(.2,z.OfficeRent!.Ask-a.OfficeRent!.Ask,6);
        Assert.Equal(.2,a.RetailRent!.Margin!.Value-z.RetailRent!.Margin!.Value,6);
        Assert.Equal(z,Preview(.5).Growth!.Changes[1].Business);
        Assert.Equal(low.Plan.Economy,high.Plan.Economy);
        Assert.Equal(low.Plan.Limited.Assigned,high.Plan.Limited.Assigned);
        Assert.True(low.Growth.Total.Openings>0);
        Assert.True(a.Closed.Commercial>0);
        Assert.Equal(low.Growth.Total.Openings,high.Growth.Total.Openings);
        Assert.Equal(a with { OfficeRent=z.OfficeRent,RetailRent=z.RetailRent },z);
        Assert.Equal(low.Growth.Apply(1,pending),high.Growth.Apply(1,pending));
    }

    [Fact]
    public void Decisions()
    {
        // Hold all 100 employees and their qualifications fixed. A high
        // committed ask makes this fully staffed office lose money.
        BlockStock Expensive(BlockStock stock)
        {
            var change=Trial([stock]).Growth!.Changes[1];
            var prior=change.Business! with { OfficeRent=new(1,100,0,0),RetailRent=new(1,100,0,0) };
            return stock with { Last=new(2020,0,0,0,0,100,100,null,Growth:change with { Business=prior }) };
        }
        var source=Expensive(Site(0,100));
        var target=Site(0,100).SetShares(0,0,0,0);
        var first=Trial([source,target],decisions:true).Growth!;
        Assert.Equal(0,first.Total.Business!.Closed);
        Assert.Equal(0,first.Total.Openings);
        var pending=first.Apply(1,source);
        Assert.Equal(100,pending.BusinessWait.Loss.Office,6);
        Assert.Equal(0,pending.BusinessWait.Unsupported.Total,6);
        var recovered=Trial([pending with { Last=null },target],decisions:true).Growth!;
        Assert.Equal(0,recovered.Total.Business!.Closed,6);
        Assert.Equal(0,recovered.Apply(1,pending).BusinessWait.Loss.Total);
        var cut=Trial([pending],decisions:true).Growth!;
        Assert.Equal(50,cut.Total.Business!.Closed,6);
        Assert.Equal(0,cut.Total.Business.Decisions!.MovedIn.Total);
        var second=Trial([pending,target],outward:1800,back:3600,decisions:true);
        var growth=second.Growth!;
        var report=growth.Total.Business!;
        Assert.Equal(50,report.Closed,6);
        Assert.Equal(50,report.Decisions!.AdditionalCuts.Office,6);
        Assert.Equal(20,report.Decisions.MovedIn.Office,6);
        Assert.Equal(20,report.Decisions.MovedOut.Office,6);
        Assert.Equal(20,report.Decisions.WithStaff.Office,6);
        Assert.Equal(20,growth.Total.Openings,6);
        Assert.Equal(0,second.Plan.Jobs[2]);
        Assert.Equal(100,second.Plan.Limited.Assigned.Sum(),6);
        Assert.Equal(50,growth.Apply(1,pending).ActiveJobs.Office,6);
        Assert.Equal(20,growth.Apply(2,target).ActiveJobs.Office,6);
        Assert.Equal(50,report.Vacant,6);
        Assert.Equal(0,Trial([pending,target],outward:1800,back:3601,decisions:true).Growth!.Total.Openings);
        Assert.Equal(0,Trial([pending,Expensive(target)],decisions:true).Growth!.Total.Openings);
        var unknown=Trial([Site(0),target],outward:double.NaN,decisions:true).Growth!;
        Assert.Null(unknown.Changes[2].Business!.Decisions!.OfficeForecast);
        Assert.Equal(0,unknown.Total.Openings);

        // Only ten slots accept unskilled workers. A retained cohort
        // using them must leave zero such positions for the unemployed.
        var basic=Site(0,90) with { Skills=new(1,0) };
        var firstBasic=Trial([basic],skilled:0,decisions:true).Growth!.Apply(1,basic);
        var half=target with { Skills=new(1,.5) };
        var mixed=Trial([firstBasic,half],skilled:0,decisions:true).Growth!;
        Assert.Equal(10,mixed.Total.Business!.Decisions!.WithStaff.Office,6);
        Assert.Equal(10,mixed.Total.Openings,6);
        Assert.Equal(0,mixed.EntryMarket[2].Planned.Unskilled,6);
        Assert.Equal(10,mixed.EntryMarket[2].Planned.VeryHigh,6);

        // A high-wage retail opening loses money even with two visits.
        var shop=Site(100).SetShares(0,0,0,0);
        var low=shop with { Skills=new(0,0,JobWeights:new(0,1,0,0,0)) };
        Assert.Equal(0,Trial([shop],decisions:true).Growth!.Total.Openings);
        var opened=Trial([low],decisions:true).Growth!;
        Assert.Equal(15,opened.Total.Openings,6);
        Assert.Equal(0,Trial([low],visits:0,decisions:true).Growth!.Total.Openings);
        var old=Site(40);
        var waiting=Trial([old],decisions:true).Growth!.Apply(1,old);
        var retail=Trial([waiting,low],decisions:true).Growth!.Total.Business!;
        Assert.Equal(20,retail.Closed,6);
        Assert.Equal(20,retail.Decisions!.LossCuts.Commercial,6);
        Assert.Equal(0,retail.Decisions.AdditionalCuts.Commercial,6);
        Assert.InRange(retail.Decisions.MovedIn.Commercial,.01,15);
        Assert.Equal(0,retail.Decisions.MovedIn.Office);
    }

    [TrafficBenchmark]
    public void Uniform()
    {
        string data=Path.Combine(TrafficStudy.ProjectRoot,"data");
        using var catalog=JsonDocument.Parse(File.ReadAllText(Path.Combine(data,"maps.json")));
        var map=catalog.RootElement.GetProperty("maps").EnumerateArray().Single(m=>m.GetProperty("name").GetString()=="Uniform zoning");
        var dir=Path.Combine(data,"maps",map.GetProperty("id").GetString()!);
        string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dir,"city.json"))));
        string hash=Hash();
        var library=ProjectStore.Load(data).Session.Library;
        var (city,_,warnings)=ProjectStore.ReadOpenCity(dir,library);
        long initial=GC.GetAllocatedBytesForCurrentThread();
        var clock=Stopwatch.StartNew();
        var result=new TurnSnapshot(city,library).Calculate(networkMode:NetworkMode.Spillback,fractional:true,evolve:true);
        clock.Stop();
        long bytes=GC.GetAllocatedBytesForCurrentThread()-initial;
        var g=result.Growth!.Total;
        var b=g.Business!;
        var c=result.Plan.Congestion!;
        var e=result.Plan.Economy!;
        double requested=e.Sum(x=>x.VisitsRequested), unmet=e.Sum(x=>x.Unmet), unknown=e.Sum(x=>x.Unresolved);
        var report=new {hash,result.Parameters,warnings,city.Year,blocks=city.Placements.Count,seconds=clock.Elapsed.TotalSeconds,
            bytes,result.GrowthSeconds,rounds=result.Rounds.Length,result.Settled,result.Review,
            c.MaxServiceExcess,c.Outstanding,c.ResidualOffers,c.Deferred,c.Spillback,requested,unmet,unknown,
            g.Openings,g.JobsBuilt,b,utilisation=b.Capacity>0 ? b.Visits/b.Capacity : 0,
            retailAtRisk=result.Growth.Changes.Sum(r=>r.Business!.Next.Unsupported.Commercial),
            officeAtRisk=result.Growth.Changes.Sum(r=>r.Business!.Next.Unsupported.Office),
            unassessed=result.Growth.Changes.Count(r=>!r.Business!.LabourAssessed || !r.Business.SalesAssessed)};
        Directory.CreateDirectory(TrafficStudy.Folder);
        File.WriteAllText(Path.Combine(TrafficStudy.Folder,"business.json"),JsonSerializer.Serialize(report));
        Assert.Equal(hash,Hash());
        Assert.InRange(Math.Abs(requested-b.Visits-unmet-unknown),0,1e-5);
        Assert.InRange(b.Capacity,0,b.RetailStaff*2+1e-6);
        Assert.InRange(c.MaxServiceExcess,0,1e-7);
    }
}
