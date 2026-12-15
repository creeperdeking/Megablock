using Xunit;

namespace Megablock.Tests;

public class ZoningTests
{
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
}
