using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class AdaptiveGridTests
{
    private static TrafficParcel Tile(int x,int y,double residents,double jobs=0) =>
        new(x*Side,y*Side,Side,Side,residents,jobs,0);
    private static AdaptiveGrid Grid(params TrafficParcel[] sites) => new(sites,new(),null,[],default);

    [Fact]
    public void SparseParentIsTestedFirstAndKeepsTheOriginalStreets()
    {
        TrafficParcel[] sites=[Tile(0,0,500),Tile(1,0,500),Tile(2,0,500)];
        var grid=Grid(sites);
        var a=Assert.Single(grid.Areas);
        Assert.Equal(4*Side,a.Side);
        Assert.Equal(new[]{0,1,2},a.Members);
        var original=BoulevardGraph.FromParcels(sites,new());
        Assert.Equal(original.Nodes,grid.Graph.Nodes);
        Assert.Equal(original.Links,grid.Graph.Links);
        Assert.Contains(original.Gates,g=>g.AccessNodes.SequenceEqual(a.Gate.AccessNodes));
        Assert.True(a.Gate.IntrablockSeconds>ParkingPlan.CirculationSeconds);
        Assert.Equal(2,Grid(Tile(0,0,10),Tile(3,3,10)).Areas.Length);
    }

    [Fact]
    public void ThresholdsAreStrictAndChildrenCanStillMerge()
    {
        Assert.Single(Grid(Tile(0,0,3200,100),Tile(1,0,1,3200)).Areas);
        Assert.Equal(2,Grid(Tile(0,0,3200.01),Tile(1,0,1)).Areas.Length);
        Assert.Equal(2,Grid(Tile(0,0,1,3200.01),Tile(1,0,1)).Areas.Length);
        Assert.Equal(2,Grid(Tile(0,0,3100,2000),Tile(1,0,2000,3100)).Areas.Length);
        Assert.Equal(Side,Assert.Single(Grid(Tile(0,0,5100,5100)).Areas).Side);
        var grid=Grid(Tile(0,0,500),Tile(1,0,500),Tile(2,0,5101,5100));
        Assert.Equal(2*Side,grid.Areas[0].Side);
        Assert.Equal(5,grid.Areas.Length);
        foreach (var a in grid.Areas.Skip(1))
        {
            Assert.Equal(Side/2,a.Side);
            Assert.Equal(4,a.Gate.AccessNodes.Length);
            Assert.Equal(ParkingPlan.CirculationSeconds/2,a.Gate.IntrablockSeconds);
        }
        for (int i=1;i<=4;i++)
        for (int j=1;j<=4;j++)
            Assert.True(double.IsFinite(grid.Graph.TimeTo(grid.Graph.Route(i,false),j)));
    }

    [Theory]
    [InlineData(300,1)]
    [InlineData(300.01,2)]
    public void TenMinuteLimitIncludesBothConnectors(double access,int count)
    {
        var grid=new AdaptiveGrid([Tile(0,0,100),Tile(1,0,500)],
            new(){AccessSeconds=access},null,[],default);
        Assert.Equal(count,grid.Areas.Length);
    }

    [Fact]
    public void ARepresentativeCannotProveForcedDeparturesForItsNeighbours()
    {
        var q=new QualificationPlan(new(1,0,0,0,0),new(1,0,0,0,0),default,default);
        TrafficParcel[] sites=[Tile(0,0,500) with {Qualifications=q},
            Tile(1,0,100,50) with {Qualifications=q},Tile(3,3,100) with {Qualifications=q}];
        var grid=Grid(sites);
        Assert.Equal(2,grid.Areas.Length);
        var cost=TravelTable.Create(2);
        cost[0][0]=cost[0][1]=cost[1][0]=double.PositiveInfinity;
        var areas=new[]{sites[0] with {Jobs=50},sites[2]};
        var (_,exits)=WorkerDeparture.Screen(areas,cost,cost,new(),default,grid);
        Assert.Equal(0,exits[0].Total);
        Assert.True(exits[1].NoReturnPath>0);
    }

    [Fact]
    public void MixedResolutionTurnConservesStocksAndCannotAdvanceThePlayerCity()
    {
        var session=Start(8,4);
        Place(session,0,0,600,0,20,280);
        Place(session,1,0,800,500,40,400);
        Place(session,2,0,200,40,0,100);
        Place(session,4,0,8101,3000,151,3721);
        var snapshot=new TurnSnapshot(session.City,session.Library);
        var original=session.City.Placements.ToArray();
        var reference=snapshot.Calculate(evolve:true);
        var result=snapshot.CalculateAdaptive(cache:reference);
        Assert.False(result.ReusedRoutes);
        Assert.True(result.Fractional && result.NetworkMode==NetworkMode.Spillback && result.Plan.ShoppingFeedback);
        Assert.NotNull(result.Growth);
        Assert.NotNull(result.Behaviour);
        Assert.Equal(5,result.Areas!.Length);
        var inputs=result.OriginalSites!;
        var control=reference.OriginalSites!;
        Assert.Equal(0,TrafficParcel.Find(inputs,2*Side+1,1));
        Assert.Equal(-1,TrafficParcel.Find(inputs,1,Side+1));
        Assert.Equal(1600,inputs[0].Population);
        Assert.Equal(600,inputs[0].Jobs);
        for (int q=0;q<4;q++)
        {
            Assert.Equal(q,result.Areas[q+1].Quarter);
            Assert.Equal(8101d/4,inputs[q+1].Population);
            Assert.Equal(3151d/4,inputs[q+1].Jobs);
            Assert.Equal(control[3].CommercialFloorM2/4,inputs[q+1].CommercialFloorM2);
        }
        Assert.Equal(control.Sum(p=>p.Parking!.Supply.Total),inputs.Sum(p=>p.Parking!.Supply.Total),7);
        Assert.Equal(reference.Behaviour!.Housing.Built.Total,result.Behaviour.Housing.Built.Total,7);
        for (int t=0;t<Levels.Count;t++)
        {
            Assert.Equal(control.Sum(p=>p.Jobs*p.Qualifications!.Required[t]),
                inputs.Sum(p=>p.Jobs*p.Qualifications!.Required[t]),7);
            Assert.Equal(control.Sum(p=>p.Workers(.5)*p.Qualifications!.Workers[t]),
                inputs.Sum(p=>p.Workers(.5)*p.Qualifications!.Workers[t]),7);
        }
        var plan=result.Plan;
        for (int i=0;i<inputs.Length;i++)
        {
            Assert.InRange(plan.Limited.Assigned[i],0,plan.Workforce[i]+1e-7);
            Assert.InRange(plan.Limited.Vacant[i],-1e-7,plan.Jobs[i]+1e-7);
        }
        Assert.False(snapshot.Commit(session,result));
        Assert.Equal(original,session.City.Placements.ToArray());
        Assert.Equal(2020,session.City.Year);
        Assert.True(snapshot.Current(session.City,session.Library));
    }

    [Fact]
    public void LiveTurnPublishesMixedAreasOnlyToTheirOriginalPlacements()
    {
        var session=Start(8,4);
        Place(session,0,0,600,0,20,280);
        Place(session,1,0,800,500,40,400);
        Place(session,2,0,200,40,0,100);
        Place(session,4,0,8101,3000,151,3721);
        var city=session.City;
        var opening=city.Placements.Select(p=>p.Stock!).ToArray();
        for (int step=0;step<2;step++)
        {
            var snapshot=new TurnSnapshot(city,session.Library);
            var turn=snapshot.CalculateTurn();
            Assert.True(turn.Parameters!.Quadtree && turn.Plan.ShoppingFeedback);
            Assert.Equal(TurnSnapshot.DefaultHiring,(turn.NetworkMode,turn.Fractional));
            if (step==0) Assert.Equal(5,turn.Areas!.Length);
            Assert.False(new TurnSnapshot(city,session.Library).Commit(session,turn));
            Assert.True(snapshot.Commit(session,turn));
            Assert.False(snapshot.Commit(session,turn));
            var stocks=city.Placements.Select(p=>p.Stock!).ToArray();
            Assert.Equal(opening.Select(s=>s.Id),stocks.Select(s=>s.Id));
            Assert.Equal(turn.Growth!.Changes.Sum(g=>g.EndResidents),stocks.Sum(s=>s.Residents),6);
            Assert.Equal(turn.Growth.Changes.Sum(g=>g.EndJobs),stocks.Sum(s=>s.ActiveJobs.Total),6);
            Assert.Equal(turn.Plan.Limited.Assigned.Sum(),stocks.Sum(s=>s.Last!.Employed),6);
            Assert.Equal(turn.Plan.Economy!.Sum(e=>e.Customers),stocks.Sum(s=>s.Last!.Economy!.Customers),6);
            foreach (var s in stocks)
            {
                Assert.Equal(s.BuiltJobs.Total,s.BuiltJobs.Within(s.ZonedJobs).Total,6);
                Assert.Equal(s.ActiveJobs.Total,s.ActiveJobs.Within(s.BuiltJobs).Total,6);
                Assert.InRange(s.BuiltResidents,0,s.ZonedResidents+1e-7);
            }
        }
        Assert.Equal(2024,city.Year);
    }

    [Fact]
    public void LocalRemovalHistoryAndStalePreviewsAreProtected()
    {
        var session=Start(4,4);
        Place(session,0,0,500,40,20,280);
        Place(session,1,0,800,500,40,400);
        var city=session.City;
        var snapshot=new TurnSnapshot(city,session.Library);
        var result=snapshot.CalculateTurn();
        Assert.Single(result.Areas!);
        var p=city.Placements[0];
        city.Placements[0]=p with { Stock=p.Stock! with { PendingRemovalCapacity=2 } };
        Assert.False(snapshot.Commit(session,result));
        Assert.Equal(2,new TurnSnapshot(city,session.Library).CalculateTurn().Areas!.Length);
    }

    [Fact]
    public void NonstandardPlacementsKeepTheirOwnGates()
    {
        var rect=Tile(4,0,500) with { Width=2*Side };
        var grid=Grid(rect,Tile(0,0,300),Tile(1,0,400));
        Assert.Equal(2,grid.Areas.Length);
        Assert.Equal(new[]{0},grid.Areas.Single(a=>a.X==rect.X).Members);
    }
}
