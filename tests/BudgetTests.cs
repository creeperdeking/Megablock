using Xunit;

namespace Megablock.Tests;

public class BudgetTests
{
    private static readonly HouseholdMix Singles = new(0,0,0,0,100,0,0,0);
    private static readonly BudgetTerms Terms = new(.15,.05,1);
    private static Levels Medium(double x) => new(0,0,x,0,0);
    private static SkillEmployment Workers(double jobs) =>
        new(Medium(100),Medium(jobs),Medium(100),Medium(jobs),Medium(jobs));

    private static HouseholdIncome Income(HouseholdMix homes,double employed,BudgetTerms terms) =>
        HouseholdIncome.Estimate(homes,Workers(employed),2020,null,terms);

    [Fact]
    public void Balances()
    {
        var income = Income(Singles,50,Terms);
        var budget = income.Budget!.Total;
        Assert.Equal(100,budget.Count,7);
        Assert.Equal(50,budget.InDeficit,7);
        Assert.Equal(50*(.15-.12-.025),budget.Shortfall,7);
        Assert.Equal(15,budget.Goods,7);
        Assert.Equal(2.5,budget.Travel,7);
        Assert.Equal(income.Current,budget.Cash,7);
        Assert.Equal(budget.Cash+budget.Shortfall,budget.Goods+budget.Travel+
            budget.HousingLimit+budget.Flexible,7);
        // Only the hired half have cash to put towards housing.
        Assert.Equal(.30*income.Permanent/2,budget.HousingLimit,7);
        var rich = Income(Singles,100,Terms);
        var loss = HouseholdIncome.Estimate(Singles,Workers(0),2020,rich.Memory,Terms);
        Assert.True(loss.Permanent>loss.Current);
        Assert.Equal(0,loss.Budget!.Total.HousingLimit);
        Assert.Equal(0,loss.Budget.Total.Travel);
        Assert.Equal(100,loss.Budget.Total.InDeficit,7);
        var tighter = HouseholdIncome.Estimate(Singles,Workers(100),2020,rich.Memory,new(.9,.05,1));
        Assert.Equal(7.5,tighter.Budget!.Total.HousingLimit,7);
        Assert.Equal(0,tighter.Budget.Total.Flexible,7);
    }

    [Fact]
    public void Pooling()
    {
        var couples = new HouseholdMix(0,0,0,50,0,0,0,0);
        var together = Income(couples,50,Terms).Budget!.Total;
        var apart = Income(Singles,50,Terms).Budget!.Total;
        Assert.Equal(apart.Cash,together.Cash,7);
        Assert.Equal(apart.Goods,together.Goods,7);
        Assert.Equal(apart.Travel,together.Travel,7);
        Assert.Equal(12.5,together.InDeficit,7);
        Assert.True(together.Shortfall<apart.Shortfall);
        var homes = new HouseholdMix(60,20,10,10,20,10,5,0);
        var income = Income(homes,75,Terms);
        var groups = income.Budget!;
        var b = groups.Total;
        Assert.Equal(180*.15,b.Goods,7);
        Assert.Equal(30,b.Demand.Compact,7);
        Assert.Equal(25,b.Demand.Standard,7);
        Assert.Equal(30,b.Demand.Family,7);
        Assert.Equal(income.Classes.Middle,groups.Middle.Count,7);
        Assert.Equal(income.Classes.Upper,groups.Upper.Count,7);
        Assert.Equal(income.Current,b.Cash,7);
    }

    [Fact]
    public void Participation()
    {
        // The workforce override represents more workers than working-age
        // adults. Each wage and commuting allowance still enters only once.
        var homes = Singles with { Singles=40, RetiredCouples=30 };
        var income = Income(homes,70,Terms);
        var total = income.Budget!.Total;
        Assert.Equal(70,total.Count,7);
        Assert.Equal(income.Current,total.Cash,7);
        Assert.Equal(70*Terms.CommutePerJob,total.Travel,7);
        Assert.Equal(100*Terms.GoodsPerPerson,total.Goods,7);
        var youth = new HouseholdMix(20,0,0,0,0,0,0,20);
        var none = new SkillEmployment(default,default,default,default,default);
        Assert.Null(HouseholdIncome.Estimate(youth,none,2020,null,Terms).Budget);
        var old = new HouseholdMix(0,0,0,0,0,100,0,0);
        Assert.Null(Income(old,50,Terms).Budget);
        var pension = HouseholdIncome.Estimate(old,none,2020,null,Terms);
        Assert.Equal(100,pension.Budget!.Total.Count,7);
        Assert.Equal(0,pension.Budget.Total.Travel);
        Assert.Equal(pension.Current,pension.Budget.Total.Cash,7);
    }

    [Fact]
    public void ShopAccess()
    {
        BlockEconomy MarketAt(double requested,double served,double price) =>
            new(0,1,1,0,0,0,0,price,1,0,0,requested,served,requested-served,0,served*price,0);
        var full = BudgetTerms.For(MarketAt(10,10,.97),100);
        var partial = BudgetTerms.For(MarketAt(10,5,.97),100);
        var closed = BudgetTerms.For(MarketAt(10,0,.97),100);
        var off = BudgetTerms.For(MarketAt(0,0,0),0);
        Assert.Equal(.5,partial.PricedShare);
        Assert.Equal(0,closed.PricedShare);
        Assert.Equal(.15,partial.GoodsPerPerson,7);
        Assert.Equal(closed.GoodsPerPerson,off.GoodsPerPerson);
        Assert.True(full.GoodsPerPerson<partial.GoodsPerPerson);
        Assert.True(partial.GoodsPerPerson<closed.GoodsPerPerson);
        Assert.Equal(0,Income(Singles,100,off).Budget!.Total.Travel,7);
        Assert.True(Income(Singles,100,full).Budget!.Total.Flexible >
            Income(Singles,100,closed).Budget!.Total.Flexible);
    }

    private static BlockStock Stock(HomeMix sizes,double residents) =>
        BlockStock.Full(new(0,residents,0,0,Dwellings:sizes.Total,DwellingsBySize:sizes),2020);

    [Fact]
    public void Suitability()
    {
        var family = new HouseholdMix(1,1,0,0,0,0,0,0);
        var small = HousingReport.Estimate(Stock(new(1,0,0),3),3,family);
        Assert.Equal(0,small.UnitShortage);
        Assert.Equal(1,small.SizeShortage);
        Assert.Equal(1,small.Fit!.Unmet.Family);
        Assert.Equal(1,small.Fit.Spare.Compact);
        Assert.Equal(0,small.Vacant);
        var upgraded = HousingReport.Estimate(Stock(new(0,0,1),3),3,family);
        Assert.Equal(0,upgraded.Fit!.Unmet.Total);
        Assert.Equal(0,upgraded.Fit.Spare.Total);
        var apart = family with { Together=0,Apart=1 };
        var split = HousingReport.Estimate(Stock(new(0,0,1),3),3,apart);
        Assert.Equal(1,split.UnitShortage);
        Assert.Equal(1,split.Fit!.Unmet.Standard);
        Assert.Equal(0,split.Fit.Unmet.Family);
        var vacancies = HousingReport.Estimate(Stock(new(0,0,2),6).SetShares(.5,0,0,0),0,
            new(0,0,0,0,0,0,0,0));
        Assert.Equal(1,vacancies.Vacant);
        Assert.Equal(1,vacancies.VacantBySize!.Value.Family);
        var skills = new SkillEmployment(default,default,default,default,default);
        var empty = HouseholdIncome.Estimate(family,skills,2020,null,Terms);
        var city = LivingSummary.Sum([new(family,empty,skills,small),
            new(new(0,0,0,0,0,0,0,0),HouseholdIncome.Estimate(new(0,0,0,0,0,0,0,0),skills,2020,null,Terms),
                skills,vacancies)]);
        Assert.Equal(1,city.Unmet.Family);
        Assert.Equal(1,city.Vacant);
        var cascading = LocalFit.Match(new(30,40,30),new(10,30,60));
        Assert.Equal(0,cascading.Unmet.Total);
        Assert.Equal(0,cascading.Spare.Total);
        var loss = HousingReport.Estimate(Stock(new(3,4,3),20),12,
            new(3,3,0,0,3,0,0,0));
        Assert.Equal(10,loss.Built);
        Assert.Equal(6,loss.Occupied);
        Assert.Equal(4,loss.Vacant);
        Assert.Equal(0,loss.VacantBySize!.Value.Family,7);
        Assert.Equal(4,loss.VacantBySize!.Value.Standard,7);
        Assert.Equal(0,loss.Fit!.Unmet.Total);
    }

    [Fact]
    public void Unknown()
    {
        var old = BlockStock.Full(new(0,100,0,0),1980);
        var unknown = HousingReport.Estimate(old,100,Singles);
        Assert.Null(unknown.Vacant);
        Assert.Null(unknown.Fit);
        Assert.Null(unknown.UnitShortage);
        var countOnly = HousingReport.Estimate(old with { ZonedHomes=40 },100,Singles);
        Assert.Equal(60,countOnly.UnitShortage);
        Assert.Null(countOnly.SizeShortage);
        Assert.Null(countOnly.Fit);
        var vacantLot = HousingReport.Estimate(old.SetShares(0,0,0,0),0,new(0,0,0,0,0,0,0,0));
        Assert.Equal(0,vacantLot.Vacant);
        Assert.Equal(0,vacantLot.Fit!.Unmet.Total);
        Assert.Equal(HomeSize.Compact,HomeMix.Size(49.99));
        Assert.Equal(HomeSize.Standard,HomeMix.Size(50));
        Assert.Equal(HomeSize.Family,HomeMix.Size(80));
    }

    private static SavedZone Zone(string id,float people,float m2) =>
        new(id,id,ZoneDesign.Residential() with { DwellingM2=people*m2 });

    [Fact]
    public void Templates()
    {
        var library = new TemplateLibrary();
        var small = Zone("studio",1,35);
        var large = Zone("house",3,40);
        var parent = new BlockTemplate("parent","parent",32,32);
        var child = new BlockTemplate("child","child",8,8);
        var second = new BlockTemplate("second","second",8,8);
        library.Add(parent);
        library.Add(child);
        library.Add(second);
        child.AddZoneMark(4,4,BuildingUse.Residential,5,small.Id);
        second.AddZoneMark(4,4,BuildingUse.Residential,5,large.Id);
        parent.AddChild(new(child.Id,0,0));
        parent.AddChild(new(second.Id,8,0));
        Assert.True(ZonePopulation.Apply(library,[small,large]));
        TemplateMath.RecomputeAll(library);
        var sizes = parent.Stats.DwellingsBySize!.Value;
        Assert.True(sizes.Compact>0 && sizes.Family>0);
        Assert.Equal(child.Stats.Dwellings!.Value,sizes.Compact,5);
        Assert.Equal(second.Stats.Dwellings!.Value,sizes.Family,5);
        Assert.Equal(parent.Stats.Dwellings!.Value,sizes.Total,5);
        var stock = BlockStock.Full(parent.Stats,2020).SetShares(.5,.4,0,0);
        Assert.Equal(.5*sizes.Family,stock.BuiltBySize!.Value.Family,6);
        Assert.Equal(.2*sizes.Total,stock.OccupiedBySize!.Value.Total,6);
        // Even unsuitable units can have occupants once all larger units are used.
        double compact=Math.Min(.5*sizes.Compact,HomeMix.Demand(stock.Households!).Compact);
        Assert.Equal(Math.Max(compact,.2*sizes.Total-.5*sizes.Family),stock.OccupiedBySize.Value.Compact,6);
        Assert.True(ZonePopulation.Apply(library,[Zone("studio",1,60),large]));
        TemplateMath.RecomputeAll(library);
        Assert.Equal(0,parent.Stats.DwellingsBySize!.Value.Compact);
        Assert.True(parent.Stats.DwellingsBySize!.Value.Standard>0);
    }

    [Fact]
    public void PreviewAndSave()
    {
        var path = Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            var city = new CityDocument(512,512) { Year=2020 };
            var session = new EditorSession(city);
            var zone = Zone("studio",1,40);
            ZoneStore.Write(Path.Combine(path,"zones"),zone);
            var block = session.CreateTemplate("Homes",256);
            block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
            session.UseBlockZone(zone);
            block.AddZoneMark(64,120,BuildingUse.Residential,5,zone.Id,zone.Design.PeoplePerSquareMeter);
            block.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.01f);
            TemplateMath.RecomputeAll(session.Library);
            Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,block.Id,0,0,out _));
            var id = city.Placements.Single().Stock!.Id;
            session.SetStock(id,.75,.6,1,1);
            var start = city.Placements.Single().Stock!;
            var snapshot = new TurnSnapshot(city,session.Library);
            var turn = snapshot.Calculate();
            var preview = turn.Census![0]!;
            Assert.Equal(start,city.Placements[0].Stock);
            Assert.Equal(start.BuiltHomes!.Value-preview.Homes.Homes,preview.Housing!.Vacant!.Value,6);
            Assert.Equal(0,preview.Income.Budget!.PricedShare);
            Assert.True(preview.Income.Budget.Total.Goods>0);
            Assert.True(preview.Housing.SizeShortage>0);
            Assert.True(snapshot.Commit(session,turn));
            Assert.Equal(preview,city.Placements[0].Stock!.Last!.Census);
            ProjectStore.Save(session,path);
            var reload = ProjectStore.Load(path).Session;
            var saved = reload.City.Placements[0].Stock!;
            Assert.Equal(preview,saved.Last!.Census);
            Assert.Equal(start.ZonedBySize,saved.ZonedBySize);
            Assert.Equal(start.Residents,saved.Residents,6);
            Assert.Equal(start.BuiltHomes,saved.BuiltHomes);
            Assert.Equal(preview.Housing.Occupied,saved.OccupiedHomes);
            var input = new TurnSnapshot(reload.City,reload.Library);
            var next = input.Calculate();
            Assert.Equal(saved.BuiltHomes,next.Census![0]!.Housing!.Built);
            Assert.Equal(0,next.Departures[0].Total);
            // More built homes with the same headcount must invalidate a
            // vacancy map and reject a pending commit.
            int before = TrafficStamp.GeometryOf(reload.City,reload.Library);
            reload.SetStock(saved.Id,1,saved.OccupiedHomes!.Value/saved.ZonedHomes!.Value,1,1);
            Assert.Equal(saved.Residents,reload.City.Placements[0].Stock!.Residents,7);
            Assert.NotEqual(before,TrafficStamp.GeometryOf(reload.City,reload.Library));
            Assert.False(input.Commit(reload,next));
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }
}
