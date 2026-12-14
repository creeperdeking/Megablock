using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

// Statistical templates only. Keep the same placement order, IDs, streets,
// population and shops when redistributing offices across reserve sites.
internal static class ReferenceCities
{
    internal const int Side = 256;
    internal enum Layout { Central, FourCentres, Divided, Connected }

    internal static EditorSession Start(int width, int height)
    {
        var s = new EditorSession(new CityDocument(Math.Max(2048,width*Side),Math.Max(2048,height*Side)) { Year=2020 });
        s.SetMode(EditorMode.City);
        return s;
    }

    internal static void Place(EditorSession s, int x, int y, int residents=0, int offices=0,
        int shops=0, int homes=0, double built=1)
    {
        string id=$"r{residents}-o{offices}-s{shops}-h{homes}";
        var t=s.Library.Find(id);
        if (t==null)
        {
            t=new BlockTemplate(id,id,Side,Side);
            HomeMix? mix=homes>0 ? new HomeMix(homes*.4,homes*.35,homes*.25) : null;
            HomeMix? area=homes>0 ? new HomeMix(homes*.4*40,homes*.35*65,homes*.25*100) : null;
            t.ApplyStats(new(homes*63.75+offices*20+shops*20,homes*2.5,offices+shops,0,offices,shops,
                CommercialFloorM2:shops*20,Dwellings:homes,DwellingsBySize:mix,UsableFloorBySize:area));
            s.Library.Add(t);
        }
        var placements=s.City.Placements;
        var stock=BlockStock.Full(t.Stats,s.City.Year).SetShares(built,1,built,1);
        placements.Add(new(id,x*Side,y*Side) { Stock=stock with {
            Id=new Guid(placements.Count+1,0,0,new byte[8]),Residents=residents } });
    }

    internal static void Bridge(EditorSession s,int west,int east,int row,bool connected)
    {
        int y=row*Side+Side/2;
        Assert.True(s.City.Infrastructure.TryConnect(InfrastructureKind.Highway,(west-1)*Side,y,(east+1)*Side,y));
        Assert.True(s.ToggleHighwayExit(new(west*Side,y,1,0)));
        if (connected) Assert.True(s.ToggleHighwayExit(new(east*Side,y,1,0)));
    }

    internal static EditorSession Metro(Layout layout)
    {
        bool gap=layout is Layout.Divided or Layout.Connected;
        var s=Start(gap ? 52 : 50,40);
        var cells=(from y in Enumerable.Range(0,40) from x in Enumerable.Range(0,50) select (x,y)).ToArray();
        var reserves=cells.Where(c=>(c.x+c.y)%2==1 && c.x%5!=2);
        // Twice the coordinates to place centres between cells without rounding.
        int Distance((int x,int y) c)
        {
            int dx=2*c.x-(gap ? 74 : layout==Layout.Central ? 49 : c.x<25 ? 24 : 74);
            int dy=2*c.y-(layout==Layout.FourCentres ? c.y<20 ? 19 : 59 : 39);
            return dx*dx+dy*dy;
        }
        var offices=reserves.Where(c=>!gap || c.x>=25).GroupBy(c=>layout==Layout.FourCentres ? (c.x/25,c.y/20) : (0,0))
            .SelectMany(group=>group.OrderBy(Distance).Take(layout==Layout.FourCentres ? 50 : 200)).ToHashSet();
        foreach (var c in cells)
        {
            bool home=(c.x+c.y)%2==0;
            Place(s,c.x+(gap && c.x>=25 ? 2 : 0),c.y,home ? 10000 : 0,offices.Contains(c) ? 15000 : 0,
                !home && c.x%5==2 ? 10000 : 0,home ? 4000 : 0);
        }
        if (gap) Bridge(s,24,28,20,layout==Layout.Connected);
        s.City.Reconcile(s.Library);
        return s;
    }

    internal static string Hash(EditorSession s)
    {
        var c=s.City;
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            c.Year,c.Width,c.Height,c.Traffic,c.Placements,c.Infrastructure.Nodes,c.Infrastructure.Edges,c.HighwayExits,
            designs=c.Placements.Select(p=>p.TemplateId).Distinct().Select(id=>s.Library.Find(id)!.Stats)
        })));
    }
}
