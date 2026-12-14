using Xunit;

namespace Megablock.Tests;

public class RentTests
{
    private const HomeSize C = HomeSize.Compact, S = HomeSize.Standard, F = HomeSize.Family;

    private static RentReport Quote(HomeMix units, RentReport? previous,
        params (HomeSize Size,double Count,double Limit,int Band)[] groups)
    {
        var market = new RentMarket();
        HomeMix needs = default;
        foreach (var g in groups)
        {
            needs += HomeMix.Units(g.Size,g.Count);
            market.Offer(g.Size,g.Band,g.Count,g.Limit);
        }
        var housing = new HousingReport(needs,units.Total,units.Total,units.Total,units,LocalFit.Match(needs,units));
        return market.Estimate(housing,previous)!;
    }

    [Fact]
    public void IndependentHousing()
    {
        var profile=MigrationTests.Age(2020,22);
        var mix=HouseholdMix.Estimate(profile,100);
        var stock=BlockStock.Full(new(0,200,0,0,Dwellings:100,DwellingsBySize:new(0,0,100)),2020)
            with { Residents=100,Population=profile };
        var opening=stock.Counts;
        Assert.Equal(mix.Homes,opening.OccupiedHouseholds!.Value,7);
        Assert.Equal(0,opening.Sharing,7);
        var demand=opening.Independence!.Value;
        Assert.InRange(demand.Latent,.01,mix.Shared.Combined-.01);
        Assert.Null(demand.Effective);
        var terms=new BudgetTerms(.15,.05,1);
        var market=new RentMarket();
        HouseholdAccounts.Member employee=new(1,1,1,1);
        new HouseholdAccounts(terms,market).Estimate(mix,[employee],default);
        var housing=HousingReport.Estimate(stock,100,mix);
        HouseholdCounts At(double prior)
        {
            var quotes=market.Estimate(housing,null,firstAsks:new HomeMix(0,0,prior),costs:terms)!;
            return HouseholdCounts.Count(100,mix,100,profile,quotes);
        }
        var cheap=At(.08);
        var dear=At(2);
        Assert.Equal(cheap.OccupiedHouseholds,dear.OccupiedHouseholds);
        Assert.Equal(demand.Latent,dear.Independence!.Value.Latent,7);
        Assert.Equal(demand.Latent,cheap.Independence!.Value.Effective!.Value,7);
        Assert.Equal(0,dear.Independence.Value.Effective!.Value,7);
        var partial=(cheap+opening).Independence!.Value;
        Assert.Null(partial.Effective);
        Assert.Equal(demand.Latent,partial.Affordable,7);
        Assert.Equal(demand.Latent,partial.Unpriced,7);
        Assert.Equal(cheap,System.Text.Json.JsonSerializer.Deserialize<HouseholdCounts>(
            System.Text.Json.JsonSerializer.Serialize(cheap)));
        Assert.Null((cheap+HouseholdCounts.Count(100,mix,null,profile)).Independence);
    }

    [Fact]
    public void IndividualBudgets()
    {
        // Hosts can easily pay the rent. The other members cannot, except
        // for the senior carrying a portable owner allowance.
        HouseholdAccounts.Member host=new(1,4,4,1),guest=new(1,.5,.5,0);
        var terms=new BudgetTerms(.15,.05,1);
        var market=new RentMarket();
        market.Offer(F,3,1,.4,4,household:new(host,host,guest,D:guest));
        market.Offer(F,3,1,.4,3,household:new(host,host,guest,HasRetiree:true));
        market.Offer(F,3,1,.4,3,household:new(host,host,guest,HasRetiree:true,HousingCredit:.18));
        var units=new HomeMix(0,0,3);
        var h=new HousingReport(units,3,3,3,units,LocalFit.Match(units,units));
        var rents=market.Estimate(h,null,firstAsks:new(0,0,.2),costs:terms)!;
        Assert.Equal(.30,rents.Family!.Ask,7);
        Assert.Equal(0,rents.SoloRates!.Value.WorkingAge);
        Assert.Equal(.5,rents.SoloRates.Value.Retired);
        Assert.Equal(3,rents.Fit,7);
        Assert.Equal(rents,System.Text.Json.JsonSerializer.Deserialize<RentReport>(
            System.Text.Json.JsonSerializer.Serialize(rents)));
    }

    [Fact]
    public void UnitGapAndAffordability()
    {
        var profile=MigrationTests.Age(2020,42);
        var singles=new HouseholdMix(0,0,0,0,100,0,0,0);
        var quotes=Quote(new(80,0,0),null,(C,90,.5,2),(C,10,.01,1));
        var h=HouseholdCounts.Count(100,singles,80,profile,quotes);
        Assert.Equal(80,h.OccupiedHouseholds);
        Assert.Equal(20,h.Independence!.Value.Latent,7);
        Assert.Equal(18,h.Independence.Value.Effective!.Value,7);
        var mismatch=Quote(new(80,0,0),null,(F,100,1,2));
        var families=new HouseholdMix(100,100,0,0,0,0,0,0);
        var unmet=HouseholdCounts.Count(300,families,80,profile,mismatch);
        Assert.Equal(20,unmet.Independence!.Value.Unpriced,7);
        Assert.Null(unmet.Independence.Value.Effective);
        Assert.Equal(0,HouseholdCounts.Count(100,singles,100,profile).Independence!.Value.Latent,7);
    }

    [Fact]
    public void Competition()
    {
        RentReport Price(double units,double medium) => Quote(new(units,0,0),null,
            (C,60,.55,4),(C,30,medium,2),(C,10,.10,1));
        var tight = Price(80,.30);
        Assert.Equal(.30,tight.Compact!.Ask,7);
        Assert.Null(tight.Compact.Previous);
        Assert.Equal(80,tight.Fit,7);
        Assert.Equal(10,tight.PricedOut.Poor,7);
        Assert.Equal(0,tight.ExtraGap,7);
        var balanced = Price(100,.30);
        Assert.Equal(.20,balanced.Compact!.Ask,7);
        Assert.Equal(.25,Price(100,.40).Compact!.Ask,7);
        Assert.Equal(90,balanced.Fit,7);
        Assert.Equal(10,balanced.ExtraGap,7);
        Assert.Equal(.08,Price(130,.30).Compact!.Ask,7);
        Assert.Equal(100,Price(130,.30).Fit,7);
        var fractional = Quote(new(1,0,0),null,(C,.9,.30,2),(C,.1,.10,1));
        Assert.Equal(balanced.MeanAsk,fractional.MeanAsk,7);
        Assert.Equal(.9,fractional.Fit,7);
        Assert.Equal(.1,fractional.ExtraGap,7);
    }

    [Fact]
    public void Substitution()
    {
        // Only the leftover quarter of the bid can enter the second size.
        var r = Quote(new(.75,.25,0),null,(C,1,.4,2));
        Assert.Equal(.4,r.Compact!.Ask,7);
        Assert.Equal(.4,r.Standard!.Ask,7);
        Assert.Equal(.75,r.Compact.Fit,7);
        Assert.Equal(.25,r.Standard.Fit,7);
        var more = Quote(new(.75,1,0),null,(C,1,.4,2));
        Assert.Equal(.12,more.Standard!.Ask,7);
        Assert.Equal(more.Standard.Ask,more.Compact!.Ask,7);
        Assert.Equal(1,more.Fit,7);
        var mismatch = Quote(new(10,0,0),null,(F,5,1.50,4));
        Assert.Equal(5,mismatch.NoType);
        Assert.Equal(0,mismatch.PricedOut.Total);
        Assert.Equal(0,mismatch.Fit);
        Assert.Equal(0,mismatch.ExtraGap);
        Assert.Equal(.08,mismatch.Compact!.Ask,7);
        Assert.Null(mismatch.Family);
    }

    [Fact]
    public void Affordability()
    {
        // Even within one income band, losing a job can eliminate the bid.
        var people = new HouseholdMix(0,0,0,0,100,0,0,0);
        Levels workers = new(0,0,100,0,0);
        var skills = new SkillEmployment(workers,workers*.5,workers,workers*.5,workers*.5);
        var market = new RentMarket();
        var income = HouseholdIncome.Estimate(people,skills,2020,null,new(.15,.05,1),market);
        var stock = BlockStock.Full(new(0,100,0,0,Dwellings:100,DwellingsBySize:new(100,0,0)),2020);
        var report = HousingReport.Estimate(stock,100,people);
        var rents = market.Estimate(report,null)!;
        Assert.Equal(50,rents.PricedOut.Total,7);
        Assert.Equal(50,rents.Fit,7);
        Assert.Equal(50,rents.ExtraGap,7);
        Assert.Equal(100,income.Budget!.Total.Count,7);
        Assert.Equal(0,report.Vacant);
        var bid = Quote(new(3,0,0),null,(C,5,.25,2));
        Assert.Equal(3,bid.Fit);
        Assert.Equal(0,bid.PricedOut.Total);
        Assert.Equal(0,bid.ExtraGap);
    }

    [Fact]
    public void BestFit()
    {
        // Compare the two-pass estimator with exhaustive assignments on
        // small markets. A household may also go without a unit.
        var random = new Random(7066);
        for (int trial=0;trial<180;trial++)
        {
            int[] supply = [random.Next(3),random.Next(3),random.Next(3)];
            if (supply.Sum()==0) supply[trial%3]++;
            var groups = Enumerable.Range(0,6).Select(_=>
                (Size:(HomeSize)random.Next(3),Count:1.0,Limit:.04*random.Next(11),Band:2)).ToArray();
            var rents = Quote(new(supply[0],supply[1],supply[2]),null,groups);
            RentQuote?[] quotes = [rents.Compact,rents.Standard,rents.Family];
            int Search(int i)
            {
                if (i==groups.Length) return 0;
                int best = Search(i+1);
                for (int j=(int)groups[i].Size;j<3;j++)
                {
                    if (supply[j]==0 || quotes[j]!.Ask>groups[i].Limit+1e-12) continue;
                    supply[j]--;
                    best = Math.Max(best,1+Search(i+1));
                    supply[j]++;
                }
                return best;
            }
            Assert.Equal(Search(0),rents.Fit,7);
        }
    }

    [Fact]
    public void Coverage()
    {
        var market = new RentMarket();
        var old = BlockStock.Full(new(0,100,0,0,Dwellings:30),2020);
        var people = new HouseholdMix(0,0,0,0,100,0,0,0);
        Assert.Null(market.Estimate(HousingReport.Estimate(old,100,people),null));
        var zero = new HomeMix();
        Assert.Null(market.Estimate(new(zero,10,0,0,zero,LocalFit.Match(zero,zero)),null));
        var vacant = Quote(new(1,0,2),null);
        Assert.Equal(.08,vacant.Compact!.Ask,7);
        Assert.Null(vacant.Standard);
        Assert.Equal(.16,vacant.Family!.Ask,7);
        Assert.Equal(.4/3,vacant.MeanAsk,7);
        Assert.Equal(0,vacant.Fit);
        Assert.Null(RentSummary.Sum([null]).MeanAsk);
    }

    [Fact]
    public void Adjustment()
    {
        var old = Quote(new(1,0,0),null,(C,2,.48,4));
        var next = Quote(new(1,0,0),old,(C,2,.24,2));
        Assert.Equal(.48,next.Compact!.Previous!.Value,7);
        Assert.Equal(.24,next.Compact.Target,7);
        Assert.Equal(.36,next.Compact.Ask,7);
        Assert.Equal(2,next.PricedOut.Total,7);
        Assert.Equal(1,next.ExtraGap,7);
        Assert.Equal(.30,Quote(new(1,0,0),next,(C,2,.24,2)).Compact!.Ask,7);
        var larger = Quote(new(1,0,2),old,(C,2,.24,2));
        Assert.Null(larger.Family!.Previous);
        Assert.Equal(.16,larger.Compact!.Ask,7);
        Assert.Equal(2,larger.Fit);
    }

    [Fact]
    public void Turns()
    {
        string path = Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            var city = new CityDocument(512,512) { Year=2020 };
            var session = new EditorSession(city);
            var zone = new SavedZone("house","House",ZoneDesign.Residential() with { DwellingM2=144 });
            ZoneStore.Write(Path.Combine(path,"zones"),zone);
            var block = session.CreateTemplate("Homes",256);
            block.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
            session.UseBlockZone(zone);
            block.AddZoneMark(64,120,BuildingUse.Residential,5,zone.Id,zone.Design.PeoplePerSquareMeter);
            block.AddZoneMark(64,136,BuildingUse.Office,4,"office",0,.1f);
            TemplateMath.RecomputeAll(session.Library);
            Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,block.Id,0,0,out _));
            var first = new TurnSnapshot(city,session.Library);
            var preview = first.Calculate();
            var initial = preview.Census![0]!.Rents!.Family!;
            Assert.Null(initial.Previous);
            Assert.Equal(initial.Target,initial.Ask);
            Assert.Null(city.Placements.Single().Stock!.Last);
            Assert.True(first.Commit(session,preview));

            var old = city.Placements[0].Stock!;
            session.SetStock(old.Id,1,.20,1,1);
            var saved = city.Placements[0].Stock!;
            var second = new TurnSnapshot(city,session.Library);
            var next = second.Calculate();
            var rents = next.Census![0]!.Rents!;
            Assert.Equal(rents,second.Calculate().Census![0]!.Rents);
            Assert.Equal(saved,city.Placements[0].Stock);
            Assert.Equal(initial.Ask,rents.Family!.Previous);
            Assert.True(rents.Family.Target < initial.Ask);
            Assert.Equal(.5*(initial.Ask+rents.Family.Target),rents.Family.Ask,7);
            Assert.True(second.Commit(session,next));
            Assert.False(second.Commit(session,next));
            ProjectStore.Save(session,path);
            var reload = ProjectStore.Load(path).Session;
            var copy = reload.City.Placements[0].Stock!;
            Assert.Equal(rents,copy.Last!.Census!.Rents);
            Assert.Equal(saved.Residents,copy.Residents,7);
            Assert.Equal(next.Census[0]!.Housing!.Occupied,copy.OccupiedHomes);
            var again = new TurnSnapshot(reload.City,reload.Library).Calculate();
            Assert.Equal(rents.Family.Ask,again.Census![0]!.Rents!.Family!.Previous);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }
}
