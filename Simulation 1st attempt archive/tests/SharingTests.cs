using Xunit;

namespace Megablock.Tests;

public class SharingTests
{
    private static readonly BudgetTerms Terms=new(.15,.05,1);

    // Every working adult has the same wage. Rent is the only intervention.
    private static BlockStock Site()
    {
        var ages=new double[2*PopulationProfile.Ages];
        ages[27]=.2;
        ages[46]=.6;
        ages[72]=.2;
        return BlockStock.Full(new(0,100,0,0,Dwellings:100,DwellingsBySize:new(0,0,100)),2020)
            with { Residents=100,Population=new(2020,ages) };
    }

    private static (HouseholdMix Homes,HouseholdIncome Income) Step(BlockStock site,double? price,
        double? first=null,double wage=1,bool equity=false,double? compact=null)
    {
        var profile=site.Population!;
        var mix=HouseholdMix.Estimate(profile,site.Residents);
        var workers=new Levels(0,0,mix.Adults,0,0);
        var skills=new SkillEmployment(workers,workers,workers,workers,workers*wage);
        var prior=new CensusReport(mix,HouseholdIncome.Estimate(mix,skills,2020,null),skills,
            Rents:price is double rent ? new(null,null,new(100,rent,null,rent,0),0,0,default,0) : null)
        {
            Land=first!=null || compact!=null ? new LandRent(100,0,0,0)
                { FirstAsks=new(compact ?? 0,0,first ?? 0) } : null
        };
        var stock=site with { Last=new(2020,80,80,0,0,0,0,null,Census:prior) };
        var income=HouseholdIncome.Estimate(ref mix,skills,2020,null,Terms,null,null,profile,stock,equity);
        return (mix,income);
    }

    [Fact]
    public void EquitySharing()
    {
        var site=Site();
        var renters=Step(site,.29);
        var mixed=Step(site,.29,equity:true);
        Assert.True(mixed.Homes.Shared.OlderRelatives>0);
        Assert.True(mixed.Homes.Shared.OlderRelatives<renters.Homes.Shared.OlderRelatives);
        Assert.Equal(renters.Income.Current,mixed.Income.Current,6);
        var b=mixed.Income.Budget!.Total;
        Assert.Equal(.58*.18*(mixed.Homes.RetiredSingles+mixed.Homes.RetiredCouples),b.HousingCredit,6);
        Assert.Equal(b.Cash+b.HousingCredit+b.Shortfall,b.Goods+b.Travel+b.HousingLimit+b.Flexible,6);
    }

    [Fact]
    public void PriceShock()
    {
        var site=Site();
        var reference=site.Households!;
        var cheap=Step(site,.16);
        var costly=Step(site,.48);
        Assert.True(cheap.Homes.Homes>reference.Homes && reference.Homes>costly.Homes.Homes);
        Assert.True(costly.Homes.Shared.AdultChildren>reference.Shared.AdultChildren);
        Assert.True(costly.Homes.Shared.RoommatePairs>reference.Shared.RoommatePairs);
        Assert.True(costly.Homes.Shared.OlderRelatives>reference.Shared.OlderRelatives);
        Assert.Equal(cheap.Homes.Potential,costly.Homes.Potential,7);
        Assert.Equal(cheap.Income.Budget!.Total.Cash,costly.Income.Budget!.Total.Cash,7);
        Assert.Equal(80*Terms.CommutePerJob,costly.Income.Budget.Total.Travel,7);
        Assert.Equal(costly.Homes.Homes,costly.Income.Budget.Total.Count,7);
        Assert.Equal(reference.Homes-costly.Homes.Homes,costly.Homes.AdditionalSharing,7);
        var first=costly.Homes.Response;
        double gap=(.48-.3075)/.48;
        Assert.Equal(.25*gap*(2-gap),first.Children,7);
        Assert.True(first.Children>.25*gap);
        for (int i=0;i<12;i++)
        {
            var next=Step(site,.48).Homes;
            Assert.True(next.Homes<site.Households!.Homes);
            Assert.InRange(next.Response.Children,0,SharingResponse.MaxChange);
            site=site with { Sharing=next.Response };
            Assert.Equal(next,site.Households);
        }
        Assert.Equal(2*first.Children*(1-Math.Pow(.5,12)),site.Sharing.Children,10);
        for (int i=0;i<12;i++)
        {
            var next=Step(site,.16).Homes;
            Assert.True(next.Homes>site.Households!.Homes);
            site=site with { Sharing=next.Response };
        }
        Assert.True(site.Households!.Homes>reference.Homes);
        Assert.Equal(40,site.SetShares(1,.4,0,0).OccupiedHomes!.Value,6);
        Assert.Equal(default,site.SetShares(1,0,0,0).Sharing);
    }

    [Fact]
    public void Eligibility()
    {
        var site=Site();
        var rising=Step(site,.48).Homes;
        Assert.Equal(rising,Step(site,null,first:.48).Homes);
        Assert.Equal(site.Households,Step(site,2).Homes);
        Assert.Equal(0,Step(site,.65).Homes.Response.Roommates);
        Assert.True(Step(site,.65).Homes.Response.Trios>0);
        Assert.Equal(0,Step(site,1).Homes.Response.Trios);
        Assert.True(Step(site,.65).Homes.Response.Children>0);
        Assert.True(Step(site,.48,wage:2).Homes.Response.Roommates<0);
        var prior=site with { Sharing=rising.Response };
        Assert.Equal(rising,Step(prior,null).Homes);
        Assert.Equal(rising,Step(prior with { ZonedBySize=new(100,0,0) },.16).Homes);
        Assert.Equal(rising,Step(prior with { BuiltResidents=0 },.16).Homes);
    }

    [Fact]
    public void CompactConstruction()
    {
        // Keep population, earnings and existing family rents fixed.
        var site=Site();
        var opening=Step(site,.48).Homes;
        var built=site with { Sharing=opening.Response,ZonedHomes=120,ZonedBySize=new(20,0,100) };
        var baseline=Step(site with { Sharing=opening.Response },.48);
        var expensive=Step(built,.48,compact:.48);
        var cheap=Step(built,.48,compact:.16);
        Assert.Equal(baseline.Homes,expensive.Homes);
        Assert.Equal(expensive.Homes,Step(built,.48,compact:.60).Homes);
        Assert.Equal(cheap,Step(built,.48,compact:.16));
        Assert.Equal(opening.Response,built.Sharing);
        Assert.Equal(100,cheap.Homes.Residents,7);
        Assert.Equal(expensive.Income.Current,cheap.Income.Current,7);
        Assert.True(cheap.Homes.Solo>expensive.Homes.Solo);
        Assert.True(cheap.Homes.Shared.WorkingGuests<expensive.Homes.Shared.WorkingGuests);
        Assert.True(cheap.Homes.Homes>opening.Homes);
        var more=cheap.Homes.Homes-expensive.Homes.Homes;
        Assert.InRange(more,1,20);
        Assert.Equal(more,cheap.Income.Budget!.Total.Count-expensive.Income.Budget!.Total.Count,7);
        var closed=built with { Sharing=cheap.Homes.Response };
        var control=built with { Sharing=expensive.Homes.Response };
        Assert.Equal(more,closed.Counts.Occupied-control.Counts.Occupied,7);
        Assert.Equal(more,control.Counts.Independence!.Value.Latent-closed.Counts.Independence!.Value.Latent,7);
        Console.WriteLine($"100 residents, opening {opening.Homes:F4}, high {expensive.Homes.Homes:F4}, low {cheap.Homes.Homes:F4}, difference {more:F4}");
    }

    [Fact]
    public void SupplySetsRent()
    {
        var site=Site();
        var mix=site.Households!;
        var workers=new Levels(0,0,mix.Adults,0,0);
        var skills=new SkillEmployment(workers,workers,workers,workers,workers);
        var value=new ResidentialValue(new(30,60,100),0,.45);
        (double Ask,HouseholdMix Next) Price(int compact)
        {
            // Supply is the only intervention. Use actual bids, marginal
            // pricing and next-turn formation, without specifying any ask.
            var stock=site with { ZonedHomes=48+compact,ZonedBySize=new(compact,0,48) };
            var market=new RentMarket();
            var income=HouseholdIncome.Estimate(mix,skills,2020,null,Terms,market);
            var housing=HousingReport.Estimate(stock,100,mix);
            var rents=market.Estimate(housing,null,value:value,policy:HousingPolicy.Equity,costs:Terms)!;
            var census=new CensusReport(mix,income,skills,housing,rents);
            var prior=stock with { Last=new(2020,80,80,0,0,0,0,null,Census:census) };
            var next=mix;
            HouseholdIncome.Estimate(ref next,skills,2020,null,Terms,null,null,stock.Population,prior,true);
            return (rents.Compact?.Ask ?? rents.Family!.Ask,next);
        }

        var scarce=Price(0);
        var abundant=Price(30);
        Assert.True(abundant.Ask<scarce.Ask);
        Assert.True(abundant.Next.Homes>scarce.Next.Homes);
        Assert.Equal(scarce.Next.Residents,abundant.Next.Residents,7);
        Assert.Equal(scarce.Next.Potential,abundant.Next.Potential,7);
        Console.WriteLine($"Supply test: rent {scarce.Ask:F4} to {abundant.Ask:F4}, requests {scarce.Next.Homes:F4} to {abundant.Next.Homes:F4}");
    }

    [Fact]
    public void NoAffordableAlternative()
    {
        var site=Site();
        var costly=Step(site,.48).Homes;
        var stuck=site with { Sharing=costly.Response };
        var impossible=Step(stuck,2).Homes;
        Assert.Equal(costly.Homes,impossible.Homes,7);
        Assert.Equal(costly.Shared.OlderRelatives,impossible.Shared.OlderRelatives,7);
        Assert.Equal(costly.Shared.RoommatePairs,impossible.Shared.RoommatePairs,7);
        Assert.True(Step(stuck,.15).Homes.Homes>impossible.Homes);
    }

    [Fact]
    public void RetirementClock()
    {
        var site=Site();
        var cheap=Step(site,.16).Homes;
        var costly=Step(site,.48).Homes;
        var wait=new RetirementWait(cheap.SoloRetirees,2) { Relatives=cheap.Shared.OlderRelatives };
        var regrouped=wait.Regroup(cheap,costly);
        Assert.Equal(wait.Total,regrouped.Total,7);
        Assert.Equal(costly.Shared.OlderRelatives,regrouped.Relatives,7);
        Assert.Equal(wait.Partners,regrouped.Partners);
        Assert.Equal(wait.Singles,regrouped.Regroup(costly,cheap).Singles,7);
    }
}
