using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class DwellingTests
{
    [Fact]
    public void Sharing()
    {
        // Same 200 residents, same 100 family homes. Alter household mix
        // without changing headcount, then add 100 more dwellings.
        var stock=BlockStock.Full(new(0,300,0,0,Dwellings:100,DwellingsBySize:new(0,0,100)),2020);
        var couples=new HouseholdMix(0,0,0,100,0,0,0,0);
        var singles=couples with { Couples=0,Singles=200 };
        var baseline=HousingReport.Estimate(stock,200,couples);
        var shared=HousingReport.Estimate(stock,200,singles);
        Assert.Equal(100,baseline.Occupied);
        Assert.Equal(100,shared.Occupied);
        Assert.Equal(0,baseline.UnitShortage);
        Assert.Equal(100,shared.UnitShortage);
        var counts=HouseholdCounts.Count(200,singles,100);
        Assert.Equal(100,counts.Sharing);
        Assert.Equal(100,counts.Households);
        Assert.Equal(200,counts.Potential);
        Assert.Equal(2,counts.PeoplePerHousehold);
        Assert.True(counts.Review);
        var more=HouseholdCounts.Count(200,singles,200);
        Assert.Equal(0,more.Sharing);
        Assert.Equal(1,more.PeoplePerHousehold);
        Assert.Equal(counts.Potential,more.Potential);
        var families=new HouseholdMix(60,20,0,0,0,0,0,0);
        var combined=counts+HouseholdCounts.Count(100,families,20);
        Assert.False(combined.Review);
        Assert.Equal(2.5,combined.PeoplePerHousehold);
        Assert.Null(default(HouseholdCounts).PeoplePerHousehold);
        Assert.False(new HouseholdCounts(5,2,2,0,0,0).Review);
        Assert.False(new HouseholdCounts(7,2,2,0,0,0).Review);
        Assert.True(new HouseholdCounts(8,2,2,0,0,0).Review);
        Assert.Null(HouseholdCounts.Count(200,singles,null).PeoplePerHousehold);
    }

    [Fact]
    public void Formation()
    {
        var ages=new double[2*PopulationProfile.Ages];
        ages[27]=.2;
        ages[46]=.6;
        ages[72]=.2;
        var p=new PopulationProfile(2020,ages);
        var separate=HouseholdMix.Estimate(p,100,sharedLiving:false);
        var h=HouseholdMix.Estimate(p,100);
        Assert.Equal(20*.395,h.Shared.AdultChildren,7);
        Assert.Equal(2.8,h.Shared.OlderRelatives,7);
        Assert.True(h.Shared.RoommatePairs>0);
        Assert.Equal(separate.Homes,h.Potential,7);
        Assert.Equal(h.Potential-h.Shared.Combined,HomeMix.Demand(h).Total,7);
        var counts=HouseholdCounts.Count(100,h,h.Homes);
        Assert.Equal(0,counts.Sharing,7);
        Assert.Equal(h.Potential,counts.Potential,7);
        Assert.Equal(100/h.Homes,counts.PeoplePerHousehold!.Value,7);
        var young=HouseholdMix.Estimate(MigrationTests.Age(2020,22),100);
        var old=HouseholdMix.Estimate(MigrationTests.Age(2020,42),100);
        Assert.Equal(0,young.Shared.AdultChildren);
        Assert.True(young.Shared.RoommatePairs>old.Shared.RoommatePairs);
        Assert.Equal(0,HouseholdMix.Estimate(MigrationTests.Age(2020,72),100).Shared.Combined);
        for (int year=1860;year<=2020;year+=20)
        {
            var mix=HouseholdMix.Estimate(PopulationStructure.Seed(year)!,10000);
            Assert.InRange(mix.Shared.HostHomes,0,mix.Hosts+1e-8);
            Assert.InRange(mix.Shared.WorkingGuests+2*mix.Shared.RoommatePairs+3*mix.Shared.RoommateTrios,0,mix.Singles+1e-8);
            Assert.Equal(10000,mix.Residents,6);
        }
    }

    [Fact]
    public void LargerGroups()
    {
        var ages=new double[2*PopulationProfile.Ages];
        ages[38]=.6;
        ages[60]=.4;
        var profile=new PopulationProfile(2019,ages);
        var mix=HouseholdMix.Estimate(profile,100);
        Assert.Equal(6.6,mix.Shared.AdultChildren,7);
        Assert.True(mix.Shared.OtherRelatives>0 && mix.Shared.TwoGuestHomes>0 && mix.Shared.RoommateTrios>0);
        Assert.Equal(mix,JsonSerializer.Deserialize<HouseholdMix>(JsonSerializer.Serialize(mix)));
        var scarce=new HouseholdMix(0,0,0,1,98,0,0,0);
        var capped=SharedLiving.Estimate(profile,scarce);
        Assert.Equal(1,capped.TwoGuestHomes,7);
        Assert.Equal(2,capped.WorkingGuests,7);
        Assert.Equal(1,capped.HostHomes,7);
        var young=HouseholdMix.Estimate(MigrationTests.Age(2020,22),100);
        Assert.Equal(.70*(young.Singles-young.Shared.OtherRelatives),
            2*young.Shared.RoommatePairs+3*young.Shared.RoommateTrios,7);

        var terms=new BudgetTerms(.15,.05,1);
        HouseholdAccounts.Member rich=new(.7,2,2,1,2),poor=new(.3,.2,.2,0);
        var trio=new HouseholdOffer(rich,rich,poor,Roommates:true);
        Assert.Equal(.15,trio.SplitLimit(terms),7);
        var jobs=new double[5,5];
        var groups=new HouseholdMix(2,1,0,0,5,0,0,0)
            { Shared=new(1,0,0) { OtherRelatives=1,TwoGuestHomes=1,RoommateTrios=1 } };
        var budget=new HouseholdAccounts(terms,null,jobs).Estimate(groups,[rich,poor],default).Total;
        Assert.Equal(2,groups.Homes,7);
        Assert.Equal(2,budget.Demand.Family,7);
        Assert.Equal(7*(.7*2+.3*.2),budget.Cash,7);
        Assert.Equal(9*.15,budget.Goods,7);
        Assert.Equal(7*.7*.05,budget.Travel,7);
        Assert.Equal(7*.7,jobs.Cast<double>().Sum(),7);
    }

    [Fact]
    public void BudgetSharing()
    {
        var terms=new BudgetTerms(.15,.05,1);
        HouseholdAccounts.Member rich=new(.5,2,2,1),poor=new(.5,.2,.2,0),senior=new(1,.6,.6,0);
        var couple=new HouseholdMix(0,0,0,1,0,0,0,0);
        var roommates=couple with { Couples=0,Singles=2,Shared=new(0,1,0) };
        Spending Budget(HouseholdMix h) => new HouseholdAccounts(terms,null).Estimate(h,[rich,poor],senior).Total;
        Assert.Equal(.10,new HouseholdOffer(rich,poor,Roommates:true).SplitLimit(terms),7);
        // Four equally likely pairings. The two low earners can pay
        // only .10 after essentials, even though their income cap is .12.
        Assert.Equal((1.2+2*.66+.1)/4,Budget(couple).HousingLimit,7);
        Assert.Equal(.375,Budget(roommates).HousingLimit,7);
        Assert.Equal(Budget(couple).Cash,Budget(roommates).Cash,7);
        var extended=couple with { RetiredSingles=1,Shared=new(0,0,1) };
        var pooled=Budget(extended);
        Assert.Equal(1,pooled.Demand.Family,7);
        Assert.Equal(2.8,pooled.Cash,7);
        Assert.Equal(.45,pooled.Goods,7);
        Assert.Equal(.05,pooled.Travel,7);
        var child=Budget(couple with { Singles=1,Shared=new(1,0,0) });
        Assert.Equal(3.3,child.Cash,7);
        Assert.Equal(.075,child.Travel,7);
        Assert.Equal(1,child.Count,7);
    }

    [Fact]
    public void Vintage()
    {
        var design=new TemplateStats(0,300,0,0,Dwellings:100,DwellingsBySize:new(0,0,100));
        var early=BlockStock.Full(design,1860);
        var late=BlockStock.Full(design,2020);
        Assert.True(early.Residents>late.Residents);
        Assert.Equal(100,early.Counts.Households,7);
        Assert.Equal(100,late.Counts.Households,7);
        // Old format with more inhabitants than the new full-placement estimate.
        // Fix the incumbent profile so 65 homes still leave unmet demand.
        var saved=late with { ZonedResidents=300,BuiltResidents=150,Residents=150,
            Population=MigrationTests.Age(2020,42) };
        var loaded=saved.Rezone(design with { PopulationCapacity=175 });
        Assert.Equal(150,loaded.Residents);
        Assert.Equal(50,loaded.BuiltHomes);
        Assert.Equal(50,loaded.OccupiedHomes);
        Assert.Equal(loaded,loaded.SetShares(.5,1,1,1));
        Assert.True(loaded.Counts.Sharing>0);
        var expanded=loaded.SetShares(.65,1,1,1);
        Assert.Equal(loaded.Residents,expanded.Residents);
        Assert.Equal(65,expanded.OccupiedHomes);
        Assert.Equal(75,loaded.SetShares(.75,1,1,1).OccupiedHomes!.Value,7);
        Assert.Equal(25,loaded.SetShares(.5,.5,1,1).OccupiedHomes!.Value,7);
    }

    [Fact]
    public void LegacyZone()
    {
        string path=Directory.CreateTempSubdirectory("dwelling-").FullName;
        try
        {
            string file=Path.Combine(path,"house.json");
            File.WriteAllText(file,"""{"id":"house","name":"House","use":1,"floors":1,"coverage":0.4,"households":1,"people":3,"perPerson":53}""");
            var zone=Assert.Single(ZoneStore.ReadAll(path));
            Assert.Equal(159,zone.Design.DwellingM2);
            Assert.Equal(1,zone.Design.Dwellings);
            Assert.Equal(159,zone.Design.RequestedFloorAreaMeters);
            ZoneStore.Write(path,zone);
            using var json=JsonDocument.Parse(File.ReadAllText(file));
            Assert.False(json.RootElement.TryGetProperty("people",out _));
            Assert.False(json.RootElement.TryGetProperty("perPerson",out _));
            Assert.Equal(159,json.RootElement.GetProperty("dwellingM2").GetDouble());
            Assert.Equal(zone.Design,Assert.Single(ZoneStore.ReadAll(path)).Design);
        }
        finally { Directory.Delete(path,true); }
    }

    [TrafficBenchmark]
    public void UniformHouseholds()
    {
        string data=Path.Combine(TrafficStudy.ProjectRoot,"data");
        using var catalog=JsonDocument.Parse(File.ReadAllText(Path.Combine(data,"maps.json")));
        var map=catalog.RootElement.GetProperty("maps").EnumerateArray().Single(m=>m.GetProperty("name").GetString()=="Uniform zoning");
        var folder=Path.Combine(data,"maps",map.GetProperty("id").GetString()!);
        string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"city.json"))));
        string hash=Hash();
        var session=ProjectStore.Load(data).Session;
        var (city,_,warnings)=ProjectStore.ReadOpenCity(folder,session.Library);
        Assert.Empty(warnings);
        session.AdoptCity(city);
        HouseholdCounts Counts()=>city.Placements.Aggregate(default(HouseholdCounts),(sum,p)=>sum+p.Stock!.Counts);
        var opening=Counts();
        long before=GC.GetAllocatedBytesForCurrentThread();
        var clock=Stopwatch.StartNew();
        var snapshot=new TurnSnapshot(city,session.Library);
        var turn=snapshot.Calculate(networkMode:NetworkMode.Spillback,fractional:true,evolve:true);
        Assert.True(snapshot.Commit(session,turn));
        clock.Stop();
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        var closing=Counts();
        var g=turn.Growth!;
        var c=turn.Plan.Congestion!;
        Assert.Equal(closing,g.Total.Households);
        Assert.Equal(opening.Residents+g.Changes.Sum(b=>b.Net),closing.Residents,5);
        Assert.Equal(closing.Demand,closing.Occupied+closing.Sharing,5);
        Assert.Equal(closing.Potential,city.Placements.Sum(p=>p.Stock!.Households?.Potential ?? 0),5);
        Assert.Equal(hash,Hash());
        Assert.InRange(c.MaxServiceExcess,0,1e-7);
        Directory.CreateDirectory(TrafficStudy.Folder);
        static object Summary(HouseholdCounts h) => new { h.Residents,h.Households,h.PeoplePerHousehold,
            h.Potential,h.Shared,h.AdditionalSharing,h.Demand,shortage=h.Sharing,h.Unassessed,h.UnknownInventory,h.Review };
        var report=new { hash,turn.Parameters,city.Year,blocks=city.Placements.Count,opening=Summary(opening),closing=Summary(closing),
            seconds=clock.Elapsed.TotalSeconds,bytes,turn.Settled,
            rounds=turn.Rounds.Length,turn.GrowthSeconds,travel=turn.Review,c.Outstanding,c.Deferred,c.ResidualOffers,
            c.MaxServiceExcess,c.Periods,g.Total };
        File.WriteAllText(Path.Combine(TrafficStudy.Folder,"rent-sharing.json"),
            JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
    }
}
