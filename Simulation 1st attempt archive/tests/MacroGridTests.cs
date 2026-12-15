using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class MacroGridTests : IDisposable
{
    public MacroGridTests() => MacroGrid.Configure(16,4);
    public void Dispose() => MacroGrid.Configure(0,0);

    private static TrafficParcel Tile(int x,int y) => new(x*Side,y*Side,Side,Side,11000,1500,0);

    [Fact]
    public void DenseMarkets()
    {
        var sites=Enumerable.Range(0,17).Select(x=>Tile(x,0)).ToArray();
        var grid=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(5,grid.Areas.Length); // one tile, then four ordinary quarters across the boundary
        var merged=grid.Areas[0];
        Assert.Equal(16*Side,merged.Side);
        Assert.Equal(Enumerable.Range(0,16),merged.Members);
        Assert.True(merged.Gate.ConnectorSeconds>ParkingPlan.CirculationSeconds);
        Assert.True(merged.Gate.IntrablockSeconds>merged.Gate.ConnectorSeconds);
        Assert.True(double.IsFinite(grid.Graph.TimeTo(grid.Graph.Route(0,false),1)));
        MacroGrid.Configure(0,4);
        var control=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(68,control.Areas.Length);
        Assert.Equal(control.Graph.Links,grid.Graph.Links);
        Assert.Equal(control.Graph.Nodes,grid.Graph.Nodes);
        Assert.Equal(control.Areas.Take(64).SelectMany(a=>a.Gate.AccessNodes).Distinct().Order(),
            merged.Gate.AccessNodes);
    }

    [Fact]
    public void BusyRootsSplitOnce()
    {
        // Two 8x8 roots. Exactly 200,000 residents + jobs on the right.
        // One extra job tips only the left root over the threshold.
        var sites=(from y in new[]{0,1} from x in Enumerable.Range(0,16) select Tile(x,y)).ToArray();
        sites[0]=sites[0] with {Jobs=1501};
        MacroGrid.Configure(8,30);
        var control=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(2,control.Areas.Length);
        MacroGrid.Configure(8,30,200000);
        var grid=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(new[]{4,4,8},grid.Areas.Select(a=>a.Side/Side));
        Assert.Equal(Enumerable.Range(0,sites.Length),grid.Areas.SelectMany(a=>a.Members).Order());
        Assert.Equal(control.Areas[1].Members,grid.Areas[2].Members);
        Assert.Equal(control.Graph.Links,grid.Graph.Links);
        Assert.True(double.IsFinite(grid.Graph.TimeTo(grid.Graph.Route(1,false),2)));
        Assert.True(double.IsFinite(grid.Graph.TimeTo(grid.Graph.Route(1,true),2)));

        // The size rule splits the root only, even when each child is also busy.
        MacroGrid.Configure(8,30,1);
        var busy=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(4,busy.Areas.Length);
        Assert.All(busy.Areas,a=>Assert.Equal(4*Side,a.Side));
    }

    [Fact]
    public void DetailedAreasNestInsideMixedMarkets()
    {
        var sites=(from y in Enumerable.Range(0,8) from x in Enumerable.Range(0,16)
            select x<8 ? Tile(x,y) : Tile(x,y) with {Population=100,Jobs=20}).ToArray();
        MacroGrid.Configure(0,30);
        var detail=new AdaptiveGrid(sites,new(),null,[],default);
        MacroGrid.Configure(8,30,170000);
        var mixed=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(5,mixed.Areas.Length);
        Assert.Contains(detail.Areas,a=>a.Quarter>=0);
        Assert.Contains(detail.Areas,a=>a.Members.Length>1);
        var owner=mixed.Areas.SelectMany((a,h)=>a.Members.Select(i=>(i,h))).ToDictionary(t=>t.i,t=>t.h);
        Assert.Equal(sites.Length,owner.Count);
        foreach (var a in detail.Areas) Assert.Single(a.Members.Select(i=>owner[i]).Distinct());
        Assert.Equal(detail.Graph.Links,mixed.Graph.Links);
    }

    [Fact]
    public void Islands()
    {
        TrafficParcel[] sites=[Tile(0,0),Tile(1,0),Tile(12,12),Tile(13,12)];
        var grid=new AdaptiveGrid(sites,new(),null,[],default);
        Assert.Equal(2,grid.Areas.Length);
        Assert.Equal(new[]{0,1},grid.Areas[0].Members);
        Assert.Equal(new[]{2,3},grid.Areas[1].Members);
        Assert.True(double.IsPositiveInfinity(grid.Graph.TimeTo(grid.Graph.Route(0,false),1)));
    }

    [Theory]
    [InlineData(16,0,1)]
    [InlineData(8,15000,3)]
    public void LiveStocks(int width,int threshold,int expected)
    {
        MacroGrid.Configure(width,4,threshold);
        var session=Start(16,4);
        Place(session,0,0,8101,3000,151,3721);
        Place(session,1,0,800,500,40,400);
        if (threshold>0)
        {
            Place(session,4,0,2200,800,100,900);
            Place(session,5,0,1800,1200,100,800);
            Place(session,8,0,600,500,30,300);
            Place(session,9,0,900,400,40,400);
        }
        var city=session.City;
        var before=city.Placements.Select(p=>p.Stock!).ToArray();
        var snapshot=new TurnSnapshot(city,session.Library);
        var turn=snapshot.CalculateTurn();
        Assert.Equal(expected,turn.Areas!.Length);
        Assert.Equal(TurnSnapshot.DefaultHiring,(turn.NetworkMode,turn.Fractional));
        Assert.True(turn.Plan.ShoppingFeedback);
        Assert.InRange(turn.Rounds.Length,1,4);
        Assert.Equal(before.Sum(s=>s.ActiveJobs.Total),turn.Review!.Positions,6);
        Assert.InRange(turn.Review.Filled,0,Math.Min(turn.Review.Positions,turn.Plan.Workforce.Sum())+1e-7);
        Assert.True(snapshot.Commit(session,turn));
        var after=city.Placements.Select(p=>p.Stock!).ToArray();
        Assert.Equal(before.Select(s=>s.Id),after.Select(s=>s.Id));
        Assert.Equal(turn.Growth!.Changes.Sum(g=>g.EndResidents),after.Sum(s=>s.Residents),6);
        Assert.Equal(turn.Growth.Changes.Sum(g=>g.EndJobs),after.Sum(s=>s.ActiveJobs.Total),6);
        Assert.Equal(turn.Plan.Limited.Assigned.Sum(),after.Sum(s=>s.Last!.Employed),6);
        Assert.Equal(turn.Plan.Economy!.Sum(e=>e.Customers),after.Sum(s=>s.Last!.Economy!.Customers),6);
    }
}
