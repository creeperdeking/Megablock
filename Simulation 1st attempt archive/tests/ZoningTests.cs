using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class ZoningTests
{
    // Fixed before comparing outcomes. See the intervention report for selection rules.
    private static readonly (int X,int Y)[] Central =
        [(24576,28928),(26112,30464),(24576,31232),(23296,31744),(24576,30464)];
    private static readonly (int X,int Y)[] South =
        [(24320,40960),(24320,40192),(24320,39424),(24320,38656),(24320,37888)];
    private static readonly (int X,int Y)[] Shops =
        [(23808,40960),(23808,40192),(23808,39424),(23808,38656),(23808,37888)];

    // A statistical overlay on existing blocks. Keep homes and curb spaces, and
    // use exactly the existing sector's floor and off-street parking per job.
    private static void Zone(EditorSession session,(int X,int Y)[] sites,bool retail)
    {
        var city=session.City;
        var library=session.Library;
        var example=city.Placements.First(p=>retail ? p.Stock!.ZonedJobs.Commercial>0 : p.Stock!.ZonedJobs.Office>0);
        var design=library.Find(example.TemplateId)!.Stats;
        double jobs=retail ? 2000 : 10000;
        Assert.Equal(design.Jobs,retail ? design.CommercialJobs : design.OfficeJobs,6);
        double scale=jobs/design.Jobs;
        var parking=new ParkingSupply(0,0,design.Parking.Jobs.Scale(scale),design.Parking.CommercialFloor*scale);
        foreach (var (x,y) in sites)
        {
            int i=city.Placements.FindIndex(p=>p.X==x && p.Y==y);
            Assert.True(i>=0,$"Expected the 2006 Uniform zoning layout at ({x},{y}).");
            var p=city.Placements[i];
            var source=library.Find(p.TemplateId)!;
            var old=source.Stats;
            Assert.True(p.Stock!.Residents>0 && old.Jobs==0);
            var copy=new BlockTemplate($"trial-{i}","Trial",source.Width,source.Height);
            copy.ApplyStats(old with { Jobs=jobs,OfficeJobs=retail ? 0 : jobs,CommercialJobs=retail ? jobs : 0,
                CommercialFloorM2=design.CommercialFloorM2*scale,FloorAreaM2=old.FloorAreaM2+design.FloorAreaM2*scale,
                DesignParking=old.Parking+parking });
            library.Add(copy);
            city.Placements[i]=p with { TemplateId=copy.Id };
        }
    }

    [Fact]
    public void Overlay()
    {
        var city=new CityDocument(1024,256);
        var session=new EditorSession(city);
        void Place(string id,TemplateStats stats,int x)
        {
            var design=new BlockTemplate(id,id,256,256);
            design.ApplyStats(stats);
            session.Library.Add(design);
            city.Placements.Add(new(id,x,0));
        }
        Place("home",new(1000,30,0,0,Dwellings:10,DesignParking:new ParkingSupply(4,10,default)),0);
        city.Placements.Add(new("home",256,0));
        Place("office",new(3000,0,100,0,100),512);
        Place("shop",new(4000,0,100,0,0,100,CommercialFloorM2:4000),768);
        city.Reconcile(session.Library);
        double before=city.Placements.Sum(p=>p.Stock!.Residents);
        Zone(session,[(0,0)],false);
        Zone(session,[(256,0)],true);
        city.Reconcile(session.Library);
        var office=city.Placements[0].Stock!;
        var retail=city.Placements[1].Stock!;
        Assert.Equal(10000,office.ZonedJobs.Office);
        Assert.Equal(2000,retail.ZonedJobs.Commercial);
        Assert.Equal(before,office.Residents+retail.Residents);
        Assert.Equal(0,office.BuiltJobs.Total+retail.BuiltJobs.Total);
        var shop=session.Library.Find(city.Placements[1].TemplateId)!.Stats;
        Assert.Equal(80000,shop.CommercialFloorM2);
        Assert.Equal(14,shop.Parking.Built(retail).Total);
        Assert.Equal(0,session.Library.Find("home")!.Stats.Jobs);
    }

    [TrafficBenchmark]
    public void UniformInterventions()
    {
        string data=Path.Combine(TrafficStudy.ProjectRoot,"data");
        using var catalog=JsonDocument.Parse(File.ReadAllText(Path.Combine(data,"maps.json")));
        var map=catalog.RootElement.GetProperty("maps").EnumerateArray().Single(m=>m.GetProperty("name").GetString()=="Uniform zoning");
        var folder=Path.Combine(data,"maps",map.GetProperty("id").GetString()!);
        string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"city.json"))));
        string hash=Hash();
        var rows=new List<object>();
        Directory.CreateDirectory(TrafficStudy.Folder);
        double? hiring=null,sales=null;
        foreach (char scenario in "ABCDE")
        {
            var session=ProjectStore.Load(data).Session;
            var (city,_,warnings)=ProjectStore.ReadOpenCity(folder,session.Library);
            Assert.Empty(warnings);
            Assert.Equal(2006,city.Year);
            session.AdoptCity(city);
            var opening=city.Placements.Select(p=>p.Stock!).ToArray();
            if (scenario is 'B' or 'E') Zone(session,Central,false);
            if (scenario=='C') Zone(session,South,false);
            if (scenario is 'D' or 'E') Zone(session,Shops,true);
            city.Reconcile(session.Library);
            var sites=city.Placements;
            var south=Enumerable.Range(0,sites.Count).Where(i=>opening[i].Residents>0 &&
                sites[i].Y>=South.Min(s=>s.Y)).ToArray();
            for (int i=0;i<sites.Count;i++)
            {
                var a=opening[i];
                var b=sites[i].Stock!;
                Assert.Equal((a.Residents,a.ZonedHomes,a.BuiltJobs,a.ActiveJobs),(b.Residents,b.ZonedHomes,b.BuiltJobs,b.ActiveJobs));
            }
            for (int step=0;step<8;step++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread();
                var clock=Stopwatch.StartNew();
                var snapshot=new TurnSnapshot(city,session.Library);
                var turn=snapshot.Calculate(networkMode:NetworkMode.Spillback,fractional:true,evolve:true);
                Assert.True(snapshot.Commit(session,turn));
                clock.Stop();
                long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
                var g=turn.Growth!;
                var b=g.Total.Business!;
                var review=turn.Review!;
                var c=turn.Plan.Congestion!;
                var economy=turn.Plan.Economy!;
                if (step==0)
                {
                    hiring??=review.Filled;
                    sales??=b.Visits;
                    Assert.InRange(Math.Abs(review.Filled-hiring.Value),0,1e-5);
                    Assert.InRange(Math.Abs(b.Visits-sales.Value),0,1e-5);
                }
                Assert.InRange(c.MaxServiceExcess,0,1e-7);
                Assert.InRange(Math.Abs(economy.Sum(e=>e.VisitsRequested-e.Unmet-e.Unresolved)-b.Visits),0,1e-5);
                double visits=south.Sum(i=>economy[i].VisitsServed);
                double workers=south.Sum(i=>turn.Plan.Limited.Assigned[i]);
                var district=new
                {
                    blocks=south.Length,workers,
                    residents=south.Sum(i=>sites[i].Stock!.Residents),
                    older=south.Sum(i=>sites[i].Stock!.Residents*(sites[i].Stock!.Population?.Share(65,PopulationProfile.Ages) ?? 0)),
                    retireesLeft=south.Sum(i=>g.Changes[i].Migration.RetireesLeft),
                    shoppingSeconds=visits>0 ? south.Sum(i=>economy[i].ShopSeconds)/visits : (double?)null,
                    assignmentSeconds=workers>0 ? south.Sum(i=>turn.Plan.Limited.OutSeconds[i]+turn.Plan.Limited.BackSeconds[i])/workers : (double?)null
                };
                rows.Add(new { scenario,city.Year,seconds=clock.Elapsed.TotalSeconds,bytes,turn.Settled,
                    district,
                    rounds=turn.Rounds.Length,review,workforce=turn.Plan.Workforce.Sum(),residents=sites.Sum(p=>p.Stock!.Residents),
                    office=sites.Sum(p=>p.Stock!.ActiveJobs.Office),retail=sites.Sum(p=>p.Stock!.ActiveJobs.Commercial),
                    newOffice=sites.Where(p=>Central.Contains((p.X,p.Y))||South.Contains((p.X,p.Y))).Sum(p=>p.Stock!.ActiveJobs.Office),
                    newRetail=sites.Where(p=>Shops.Contains((p.X,p.Y))).Sum(p=>p.Stock!.ActiveJobs.Commercial),
                    shoppingSeconds=b.Visits>0 ? economy.Sum(e=>e.ShopSeconds)/b.Visits : (double?)null,
                    exits=g.Changes.Sum(m=>m.Exits),g.Total,c.Outstanding,c.ResidualOffers,c.MaxServiceExcess });
                File.WriteAllText(Path.Combine(TrafficStudy.Folder,"uniform-interventions.json"),JsonSerializer.Serialize(new{hash,turn.Parameters,rows}));
            }
            Assert.Equal(hash,Hash());
        }
    }
}
