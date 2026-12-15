using Xunit;

namespace Megablock.Tests;

public sealed class TurnHistoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
    private readonly MapCatalog _maps;
    private readonly EditorSession _session;
    private readonly TurnHistory _history;

    public TurnHistoryTests()
    {
        var city = new CityDocument(1024, 512) { Year = 1980 };
        _session = new EditorSession(city);
        var zone = new SavedZone("homes", "Homes", ZoneDesign.Residential());
        ZoneStore.Write(Path.Combine(_root, "zones"), zone);
        var block = _session.CreateTemplate("Town", 256);
        block.AddRoad(new RoadLine(0, 128, 256, 128, SimConstants.LaneThicknessMeters));
        _session.UseBlockZone(zone);
        block.AddZoneMark(64, 120, BuildingUse.Residential, 5, zone.Id, zone.Design.PeoplePerSquareMeter);
        block.AddZoneMark(64, 136, BuildingUse.Office, 4, "office", 0, .01f);
        TemplateMath.RecomputeAll(_session.Library);
        for (int i = 0; i < 3; i++)
            Assert.True(StampRules.TryPlaceIntoCity(city, _session.Library, block.Id, 256*i, 0, out _));
        _session.SetStock(city.Placements[0].Stock!.Id, .7, .8, .2, 1);
        _session.SetStock(city.Placements[1].Stock!.Id, 0, 0, .9, 1);
        _session.SetStock(city.Placements[2].Stock!.Id, 0, 0, 0, 0);
        city.HydroPlants.Add(new(0, 0, 35));
        Assert.True(city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 0, 256, 0));
        TrafficSettings.SetShare(city.Traffic.ToWork, 37, 13.7);
        ProjectStore.Save(_session, _root);
        _maps = MapCatalog.Open(_root);
        _history = _maps.History(_root);
    }

    [Fact]
    public async Task QuadtreeHistoryKeepsAreaReportsAndRewindsOriginalBlocks()
    {
        var city=_session.City;
        city.Traffic.AccessSeconds=50;
        foreach (var p in city.Placements.ToArray()) _session.SetStock(p.Stock!.Id,1,.01,1,.01);
        var before=ProjectStore.CityJson(city);
        var snap=new TurnSnapshot(city,_session.Library);
        var live=snap.CalculateTurn();
        Assert.Contains(live.Areas!,a=>a.Members.Length>1);
        Assert.True(await _history.AdvanceAsync(_session,snap,live));
        var loaded=ProjectStore.Load(_root).Session;
        var archived=_history.ReadReport(loaded.City.PreviousTurn!);
        Assert.Equal(live.Areas!.Length,archived.Areas!.Length);
        Assert.Equal(live.Growth!.Changes,archived.Growth!.Changes);
        Assert.Equal(live.Plan.Economy,archived.Plan.Economy);
        Assert.Equal(live.Plan.Parcels[0].Footprint,archived.Plan.Parcels[0].Footprint);
        Assert.Equal(live.Plan.Limited.Assigned,archived.Plan.Limited.Assigned);
        var next=new TurnSnapshot(loaded.City,loaded.Library);
        Assert.False(next.Commit(loaded,archived));
        var repeat=next.CalculateTurn();
        Assert.True(repeat.Parameters!.Quadtree);
        Assert.Equal(before,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
    }

    private async Task<EmploymentFeedback> Advance(NetworkMode mode = NetworkMode.None, bool fractional = false,
        bool pauseDemography=TurnSnapshot.PauseDemography)
    {
        var input = new TurnSnapshot(_session.City, _session.Library,freezeNaturalChange:false,pauseDemography:pauseDemography);
        var result = input.Calculate(networkMode: mode, fractional: fractional, evolve: true);
        Assert.True(await _history.AdvanceAsync(_session, input, result));
        _maps.Store(_root);
        return result;
    }

    [Fact]
    public async Task LabourHistory()
    {
        var city=_session.City;
        int year=city.Year;
        var turn=await Advance(NetworkMode.Spillback,true);
        var report=_history.ReadReport(city.PreviousTurn!);
        Assert.NotNull(turn.Plan.Limited.BelowReservation);
        Assert.Equal(turn.Plan.Limited.BelowReservation,report.Plan.Limited.BelowReservation);
        Assert.NotNull(report.Rounds[^1].DeferredHires);
        Assert.NotNull(turn.Plan.Limited.Corridors);
        Assert.Equal(turn.Plan.Limited.Corridors,report.Plan.Limited.Corridors);
        Assert.Equal(turn.Rounds[^1].Corridors,report.Rounds[^1].Corridors);
        Assert.Equal(turn.Rounds[^1].DeferredHires,report.Rounds[^1].DeferredHires);
        Assert.Equal(turn.Rounds[^1].BelowReservation,report.Rounds[^1].BelowReservation);
        Assert.Equal(.85,report.Parameters!.Values.GetProperty("Labour").GetProperty("ReservationFloor").GetDouble());
        Assert.Equal(year,(await _history.PreviousAsync(_session)).Year);
    }

    [Fact]
    public async Task ParameterHistory()
    {
        var city=_session.City;
        city.Traffic.WorkplaceAttendancePercent=63;
        var turn=await Advance(NetworkMode.Spillback,true);
        var config=turn.Parameters!;
        Assert.Equal(SimulationParameters.Version,config.Version);
        Assert.Equal(SimulationCatalog.Digest,config.ModelHash);
        Assert.True(config.Evolve && config.Fractional && config.BusinessDecisions);
        Assert.Equal(TurnSnapshot.PauseDemography,config.DemographyPaused);
        Assert.Equal("Equity",config.Housing);
        Assert.Equal(30,config.RoundLimit);
        Assert.Equal(63,config.Traffic.GetProperty("WorkplaceAttendancePercent").GetDouble());
        Assert.Equal(city.Traffic.ToWork[37],config.Traffic.GetProperty("ToWork")[37].GetDouble());
        var loaded=ProjectStore.Load(_root).Session;
        var archived=_history.ReadReport(city.PreviousTurn!);
        foreach (var record in new[] { loaded.City.LastTurn!.Parameters!,archived.Parameters! })
        {
            Assert.Equal(config.ModelHash,record.ModelHash);
            Assert.Equal(config.DemographyPaused,record.DemographyPaused);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(config.Traffic),
                System.Text.Json.JsonSerializer.Serialize(record.Traffic));
            Assert.Equal(.35,record.Values.GetProperty("Housing").GetProperty("TimeShare").GetDouble());
        }
        // Earlier city documents have no provenance. Never infer today's set.
        var old=System.Text.Json.Nodes.JsonNode.Parse(ProjectStore.CityJson(city))!;
        Assert.True(old["lastTurn"]!.AsObject().Remove("parameters"));
        var prior=ProjectStore.ParseCity(old.ToJsonString(),[]);
        Assert.Null(prior.LastTurn!.Parameters);
        var clone=new TurnSnapshot(city,_session.Library,freezeNaturalChange:false,
            housing:HousingPolicy.VacancyChains,businessDecisions:false);
        var comparison=clone.Calculate(evolve:true).Parameters!;
        Assert.False(comparison.BusinessDecisions);
        Assert.Equal("VacancyChains",comparison.Housing);
        city.Traffic.WorkplaceAttendancePercent=77;
        Assert.False(clone.Current(city,_session.Library));
        Assert.Equal(63,config.Traffic.GetProperty("WorkplaceAttendancePercent").GetDouble());
        Assert.Null((await _history.PreviousAsync(loaded)).LastTurn);
    }

    [Fact]
    public async Task TurnReport()
    {
        var city=_session.City;
        var snapshot=new TurnSnapshot(city,_session.Library);
        foreach (var mode in new[]{ NetworkMode.Reroute,NetworkMode.QueuedBoth,NetworkMode.Spillback })
        {
            var preview=snapshot.Calculate(networkMode:mode,evolve:true);
            BehaviourTests.Verify(preview);
            Assert.Single(preview.Behaviour!.Trend);
            Assert.Null(city.LastTurn);
        }
        var first=await Advance(NetworkMode.Spillback,true);
        BehaviourTests.Verify(first);
        city.Traffic.EmployedResidentPercent=0;
        var next=await Advance();
        var history=next.Behaviour!.Trend;
        Assert.Equal(2,history.Length);
        Assert.Equal(first.Behaviour!.Trend[0],history[0]);
        Assert.Null(history[1].Mean);
        Assert.Null(history[1].EmploymentRate);
        Assert.Null(next.Behaviour.Parts);
        Assert.Equal(history,_history.ReadReport(city.PreviousTurn!).Behaviour!.Trend);
        var previous=await _history.PreviousAsync(_session);
        Assert.Equal(first.Behaviour.Trend,previous.LastTurn!.Behaviour!.Trend);
    }

    [Fact]
    public async Task LandHistory()
    {
        var city=_session.City;
        var preview=new TurnSnapshot(city,_session.Library).Calculate(evolve:true);
        var first=await Advance();
        Assert.Equal(preview.Census,first.Census);
        var census=first.Census![0]!;
        Assert.Equal(ZoneDesign.Residential().DwellingM2,census.Value!.AreaM2.Family,6);
        Assert.Equal(768*768,census.Land!.LandM2);
        Assert.True(census.Land.After>0);
        Assert.Equal(city.Placements[0].Stock!.OccupiedHomes!.Value,census.Land.Occupied,6);
        var report=_history.ReadReport(city.PreviousTurn!);
        Assert.Equal(census,report.Census![0]);
        Assert.Equal(first.Growth!.Changes,report.Growth!.Changes);
        var choices=Assert.IsType<JointSummary>(first.Growth.Total.Joint);
        Assert.True(choices.NextPriority>0);
        Assert.Equal(choices,report.Growth.Total.Joint);
        var loaded=ProjectStore.Load(_root).Session;
        Assert.Equal(census,loaded.City.Placements[0].Stock!.Last!.Census);
        var next=new TurnSnapshot(loaded.City,loaded.Library).Calculate(evolve:true);
        Assert.Equal(census.Rents!.Family!.Ask,next.Census![0]!.Rents!.Family!.Previous);
        Assert.Equal(choices.NextPriority,next.Growth!.Total.Joint!.Decisions.Requested,7);
        await _history.PreviousAsync(loaded);
        var replay=new TurnSnapshot(loaded.City,loaded.Library).Calculate(evolve:true);
        Assert.Equal(first.Census,replay.Census);
        Assert.Equal(first.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task FractionalSpillbackReport()
    {
        var turn = await Advance(NetworkMode.Spillback, fractional:true);
        var city = ProjectStore.Load(_root).Session.City;
        Assert.True(city.LastTurn!.Fractional);
        Assert.False(city.LastTurn.ShadowPricing);
        Assert.Equal(NetworkMode.Spillback, city.LastTurn.NetworkMode);
        var report = _history.ReadReport(city.PreviousTurn!);
        Assert.True(report.Fractional);
        Assert.Equal(NetworkMode.Spillback, report.NetworkMode);
        Assert.NotNull(report.Review!.Spillback);
        Assert.Equal(turn.Review,report.Review);
        Assert.NotNull(turn.Stability);
        Assert.Equal(turn.Stability,city.LastTurn.Rounds[^1].Outcomes!.Window);
        Assert.Equal(turn.Stability,report.Stability);
        Assert.Equal(turn.Settled,report.Settled);
        Assert.Equal(turn.Behaviour!.Income,report.Behaviour!.Income);
        Assert.Equal(turn.Behaviour.Qualification,report.Behaviour.Qualification);
        Assert.Equal(turn.Behaviour.Housing,city.LastTurn.Behaviour!.Housing);
        Assert.Equal(turn.Rounds, report.Rounds);
    }

    [Fact]
    public async Task SpillbackReport()
    {
        var turn = await Advance(NetworkMode.Spillback);
        var loaded = ProjectStore.Load(_root).Session;
        Assert.Equal(NetworkMode.Spillback, loaded.City.LastTurn!.NetworkMode);
        var report = _history.ReadReport(loaded.City.PreviousTurn!);
        Assert.Equal(NetworkMode.Spillback, report.NetworkMode);
        Assert.NotNull(turn.Review!.Spillback);
        Assert.Equal(turn.Review.Spillback, report.Review!.Spillback);
        Assert.NotNull(turn.Plan.Congestion!.Spillback);
        Assert.Equal(turn.Plan.Congestion.Spillback, report.Plan.Congestion!.Spillback);
        var snapshot = new TurnSnapshot(loaded.City, loaded.Library);
        Assert.True(snapshot.Calculate(networkMode: NetworkMode.Spillback,evolve:true).Warm);
        Assert.False(snapshot.Calculate(networkMode: NetworkMode.Reroute,evolve:true).Warm);
        Assert.False(snapshot.Calculate(networkMode: NetworkMode.Spillback).Warm);
        Assert.Equal(turn.Plan.Parcels.Select(p=>p.Parking),report.Plan.Parcels.Select(p=>p.Parking));
    }

    [Fact]
    public Task SharingHistory() => VerifySharingHistory(NetworkMode.None,false);

    [Fact]
    public Task DevelopingSharingHistory() => VerifySharingHistory(NetworkMode.Spillback,true);

    private async Task VerifySharingHistory(NetworkMode mode,bool fractional)
    {
        var first=await Advance(mode,fractional);
        if (fractional)
            Assert.True(first.Fractional && first.NetworkMode==NetworkMode.Spillback && first.Parameters!.ShoppingFeedback);
        var city=_session.City;
        var opening=city.Placements[0].Stock!;
        Assert.Equal(default,opening.Sharing);
        Assert.NotNull(opening.Last!.Census!.Rents);
        var preview=new TurnSnapshot(city,_session.Library).Calculate(evolve:true);
        var repeated=new TurnSnapshot(city,_session.Library).Calculate(evolve:true);
        var next=preview.Census![0]!.Homes;
        Assert.NotEqual(default,next.Response);
        Assert.Equal(next,repeated.Census![0]!.Homes);
        Assert.Equal(opening,city.Placements[0].Stock);
        var committed=await Advance(mode,fractional);
        Assert.Equal(next,committed.Census![0]!.Homes);
        var loaded=ProjectStore.Load(_root).Session;
        var closing=loaded.City.Placements[0].Stock!;
        Assert.Equal(next.Response,closing.Sharing);
        Assert.Equal(closing.Counts,committed.Growth!.Changes[0].Households);
        Assert.Equal(next,_history.ReadReport(city.PreviousTurn!).Census![0]!.Homes);
        var previous=await _history.PreviousAsync(loaded);
        Assert.Equal(opening,previous.Placements[0].Stock);
        var replay=new TurnSnapshot(previous,loaded.Library).Calculate(evolve:true);
        Assert.Equal(next,replay.Census![0]!.Homes);
        Assert.Equal(committed.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task FamilyWait()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=0;
        var ages=new double[2*PopulationProfile.Ages];
        ages[40]=.8;
        ages[70]=.2;
        var p=city.Placements[0];
        var stock=p.Stock! with { Population=new(city.Year,ages) };
        city.Placements[0]=p with { Stock=stock };
        var first=await Advance();
        var after=city.Placements[0].Stock!;
        Assert.True(after.RetirementWait.Relatives>0);
        Assert.Equal(0,first.Growth!.Total.Migration.RetireesLeft);
        Assert.Equal(after,ProjectStore.Load(_root).Session.City.Placements[0].Stock);
        Assert.Equal(after.Counts,_history.ReadReport(city.PreviousTurn!).Growth!.Changes[0].Households);
        var second=await Advance();
        Assert.True(second.Growth!.Total.Migration.RetireesLeft>0);
        var restored=await _history.PreviousAsync(_session);
        Assert.Equal(after.RetirementWait,restored.Placements[0].Stock!.RetirementWait);
    }

    [Fact]
    public async Task PausedCohorts()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=0;
        var p=city.Placements[0];
        var ages=new double[2*PopulationProfile.Ages];
        ages[17]=.2;
        ages[PopulationProfile.Ages+25]=.6;
        ages[64]=.2;
        var profile=new PopulationProfile(city.Year,ages);
        city.Placements[0]=p with { Stock=p.Stock! with { Population=profile } };
        double opening=p.Stock!.Residents;
        for (int step=1;step<=2;step++)
        {
            var result=await Advance(NetworkMode.Spillback,true,pauseDemography:true);
            var record=result.Parameters!;
            Assert.True(record.DemographyPaused && record.ShoppingFeedback && record.RentResponsive && record.BusinessDecisions);
            Assert.True(record.Fractional && result.NetworkMode==NetworkMode.Spillback);
            Assert.Equal(default,result.Growth!.Total.Vital);
            Assert.Equal(0,result.Growth.Total.Arrivals);
            Assert.Equal(profile.Year+2*step,city.Year);
            Assert.Equal(profile.AtYear(city.Year),city.Placements[0].Stock!.Population);
            Assert.Equal(opening,city.Placements[0].Stock!.Residents,7);
            Assert.True(_history.ReadReport(city.PreviousTurn!).Parameters!.DemographyPaused);
        }
        var loaded=ProjectStore.Load(_root).Session;
        var after=loaded.City.Placements[0].Stock!;
        Assert.Equal(profile.AtYear(city.Year),after.Population);
        var resumed=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false)
            .Calculate(evolve:true);
        Assert.False(resumed.Parameters!.DemographyPaused);
        PopulationStructure.Advance(after.Population!,city.Year+2,opening,out var expected);
        Assert.True(expected.Births>0 && expected.Deaths>0);
        Assert.Equal(expected,resumed.Growth!.Total.Vital);
        var previous=await _history.PreviousAsync(loaded);
        Assert.Equal(profile.AtYear(profile.Year+2),previous.Placements[0].Stock!.Population);
    }

    [Fact]
    public async Task PausedAdmissions()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=50;
        city.Placements.RemoveRange(1,city.Placements.Count-1);
        var p=city.Placements[0];
        var stock=p.Stock!.SetShares(1,1,1,1);
        city.Placements[0]=p with { Stock=stock with { Population=MigrationTests.Age(city.Year,65) } };
        var first=await Advance(NetworkMode.Spillback,true,pauseDemography:true);
        Assert.Equal(0,first.Growth!.Total.Arrivals);
        Assert.True(first.Growth.Total.Migration.RetireesWaiting>0);
        var second=await Advance(NetworkMode.Spillback,true,pauseDemography:true);
        var g=second.Growth!.Total;
        Assert.Equal(default,g.Vital);
        Assert.Equal(default,g.Chain);
        Assert.Equal(0,g.NewWorkers);
        Assert.Equal(0,g.Arrivals);
        Assert.Null(g.EntryBarriers);
        Assert.True(g.Migration.RetireesLeft>0);
        Assert.Equal(stock.Residents-g.Migration.RetireesLeft,city.Placements[0].Stock!.Residents,7);
    }

    [Fact]
    public async Task NaturalChange()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=0;
        _session.SetStock(city.Placements[0].Stock!.Id,1,1,0,0);
        var p=city.Placements[0];
        var mothers=MigrationTests.Age(city.Year,PopulationProfile.Ages+25);
        var start=p.Stock! with { Population=mothers };
        city.Placements[0]=p with { Stock=start };
        city.Traffic.EmployedResidentPercent=50;
        var working=new TurnSnapshot(city,_session.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true);
        var totals=working.Growth!.Total.Vital;
        double adults=(start.Residents+totals.Net)*working.Population![0]!.Share(18,65);
        Assert.Equal(adults*.5,working.Plan.Workforce[0],7);
        Assert.True(working.Plan.Workforce[0]<start.Residents*.5);
        Assert.Equal(0,working.Growth.Changes[0].Arrivals);
        city.Traffic.EmployedResidentPercent=0;
        var snapshot=new TurnSnapshot(city,_session.Library,freezeNaturalChange:false,pauseDemography:false);
        var preview=snapshot.Calculate(evolve:true);
        var events=preview.Growth!.Total.Vital;
        Assert.True(events.Births>events.Deaths && events.Deaths>0);
        Assert.Equal(start,city.Placements[0].Stock);
        var result=await Advance(pauseDemography:false);
        Assert.Equal(preview.Growth.Changes,result.Growth!.Changes);
        Assert.Equal(0,result.Growth.Total.Arrivals+result.Growth.Total.Moved);
        var after=city.Placements[0].Stock!;
        Assert.Equal(start.Residents+events.Net,after.Residents,7);
        Assert.Equal(0,after.Crowding);
        Assert.True(after.Counts.Shared.RoommatePairs>0);
        Assert.Equal(after.Counts,result.Growth.Total.Households);
        Assert.Equal(after.Counts,_history.ReadReport(city.PreviousTurn!).Growth!.Total.Households);
        Assert.Equal(after.Households!.Homes-after.BuiltHomes!.Value,after.Counts.Sharing,7);
        Assert.Equal(start.BuiltHomes,after.OccupiedHomes);
        Assert.Equal(0,result.Growth.Total.HomesBuilt);
        Assert.Equal(events,after.Last!.Growth!.Vital);
        Assert.Equal(events,_history.ReadReport(city.PreviousTurn!).Growth!.Total.Vital);
        var loaded=ProjectStore.Load(_root).Session;
        loaded.City.Reconcile(loaded.Library);
        Assert.Equal(after,loaded.City.Placements[0].Stock);
        Assert.Equal(0,loaded.City.Displaced.People);
        var further=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true).Growth!;
        Assert.Equal(0,further.Total.Crowding);
        Assert.Equal(after.Residents+further.Total.Vital.Net,further.Total.Households!.Value.Residents,7);
        Assert.Equal(after.Residents+further.Total.Vital.Net,further.Changes[0].EndResidents,7);
        Assert.Equal(start,(await _history.PreviousAsync(loaded)).Placements[0].Stock);
        var replay=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true);
        Assert.Equal(result.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task FamilyHistory()
    {
        var city=_session.City;
        // Isolate the residential block from all compatible jobs.
        city.Placements.RemoveAt(2);
        city.Placements[1]=city.Placements[1] with { X=768 };
        city.Traffic.EmployedResidentPercent=30;
        _session.SetStock(city.Placements[0].Stock!.Id,.7,.8,0,0);
        var stock=city.Placements[0].Stock!;
        var ages=PopulationStructure.Advance(stock.Population ?? PopulationStructure.Seed(city.Year)!,city.Year+2);
        var result=await Advance(pauseDemography:false);
        var exits=result.Departures[0];
        Assert.True(exits.NoReturnPath>0);
        double children=exits.Total*ages.Share(0,18)/ages.Share(18,65);
        Assert.True(children>0);
        Assert.Equal(children,exits.Children,7);
        Assert.Equal(children,city.LastTurn!.Departures.Children,7);
        Assert.Equal(children,_history.ReadReport(city.PreviousTurn!).Growth!.Total.Migration.ChildrenLeft,7);
        Assert.Equal(stock.Residents+result.Growth!.Total.Vital.Net-exits.People+result.Growth.Total.Arrivals,
            city.Placements.Sum(p=>p.Stock!.Residents),7);
    }

    [Fact]
    public async Task BusinessHistory()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=0;
        var first=await Advance();
        Assert.True(first.Growth!.Changes.Sum(c=>c.Business!.Next.Loss.Office)>0);
        var saved=ProjectStore.CityJson(city);
        var second=await Advance();
        var decisions=second.Growth!.Total.Business!.Decisions!;
        Assert.True(decisions.LossCuts.Office>0);
        Assert.Equal(decisions,_history.ReadReport(city.PreviousTurn!).Growth!.Total.Business!.Decisions);
        var loaded=ProjectStore.Load(_root).Session;
        Assert.Equal(decisions,loaded.City.LastTurn!.Growth!.Business!.Decisions);
        Assert.Equal(saved,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
        var replay=new TurnSnapshot(loaded.City,loaded.Library).Calculate(evolve:true);
        Assert.Equal(second.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task VacancyChainHistory()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=50;
        city.Placements.RemoveRange(1,city.Placements.Count-1);
        var p=city.Placements[0];
        var stock=p.Stock!.SetShares(1,1,1,1);
        city.Placements[0]=p with { Stock=stock with { Population=MigrationTests.Age(city.Year,72) } };
        var first=await Advance(pauseDemography:false);
        Assert.Equal(0,first.Growth!.Total.Arrivals);
        var saved=ProjectStore.CityJson(city);
        var second=await Advance(pauseDemography:false);
        var chain=second.Growth!.Total.Chain;
        Assert.True(chain.Arrivals>0);
        Assert.Equal(chain.Arrivals,second.Growth.Total.Arrivals,6);
        Assert.Equal(chain,city.Placements[0].Stock!.Last!.Growth!.Chain);
        Assert.Equal(chain,_history.ReadReport(city.PreviousTurn!).Growth!.Total.Chain);
        var loaded=ProjectStore.Load(_root).Session;
        Assert.Equal(chain,loaded.City.LastTurn!.Growth!.Chain);
        Assert.Equal(saved,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
        var replay=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true);
        Assert.Equal(second.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task RetirementHistory()
    {
        var city=_session.City;
        city.Traffic.EmployedResidentPercent=100;
        var p=city.Placements[0];
        city.Placements[0]=p with { Stock=p.Stock! with { Population=MigrationTests.Age(city.Year,72) } };
        var residents=p.Stock!.Residents;
        var high=new TurnSnapshot(city,_session.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true);
        Assert.Equal(0,high.Plan.Workforce[0]);
        Assert.True(high.Growth!.Total.Arrivals>0);
        // Isolate the original retirees during replay. At 100% the open
        // positions also attract a new generation of residents each turn.
        city.Traffic.EmployedResidentPercent=0;
        var first=await Advance(pauseDemography:false);
        Assert.Equal(0,first.Plan.Workforce[0]);
        Assert.True(first.Growth!.Total.Vital.Deaths>0);
        residents-=first.Growth.Total.Vital.Deaths;
        Assert.Equal(residents,first.Growth.Total.Migration.RetireesWaiting,7);
        Assert.Equal(0,first.Growth.Total.Migration.RetireesLeft);
        var saved=ProjectStore.CityJson(city);
        var loaded=ProjectStore.Load(_root).Session;
        var next=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false);
        var second=next.Calculate(evolve:true);
        Assert.True(second.Growth!.Total.Vital.Deaths>0);
        Assert.Equal(residents-second.Growth.Total.Vital.Deaths,second.Growth.Total.Migration.RetireesLeft,7);
        Assert.Equal(second.Growth.Total,next.Calculate(evolve:true).Growth!.Total);
        Assert.Equal(saved,ProjectStore.CityJson(loaded.City));
        Assert.True(await _history.AdvanceAsync(loaded,next,second));
        Assert.Equal(0,loaded.City.Placements[0].Stock!.Residents,7);
        Assert.Equal(second.Growth.Total,_history.ReadReport(loaded.City.PreviousTurn!).Growth!.Total);
        Assert.Equal(saved,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
        var replay=new TurnSnapshot(loaded.City,loaded.Library,freezeNaturalChange:false,pauseDemography:false).Calculate(evolve:true);
        Assert.Equal(second.Growth.Changes,replay.Growth!.Changes);
    }

    [Fact]
    public async Task DivisionHistory()
    {
        var city=_session.City;
        var p=city.Placements[0];
        var stats=_session.Library.Find(p.TemplateId)!.Stats;
        double area=stats.UsableFloorBySize!.Value.Family/stats.DwellingsBySize!.Value.Family;
        Assert.True(HomeDivision.Eligible(area));
        double count=p.Stock!.BuiltHomes!.Value*.04;
        var stock=p.Stock with { Division=new(count,count,area) };
        city.Placements[0]=p with { Stock=stock };
        ProjectStore.Save(_session,_root);
        var saved=ProjectStore.CityJson(city);
        var loaded=ProjectStore.Load(_root).Session;
        Assert.Equal(stock.Division,loaded.City.Placements[0].Stock!.Division);
        var input=new TurnSnapshot(loaded.City,loaded.Library);
        var result=input.Calculate(evolve:true);
        Assert.Equal(stock.BuiltBySize,result.Census![0]!.Housing!.BuiltBySize);
        Assert.Equal(saved,ProjectStore.CityJson(loaded.City));
        Assert.True(await _history.AdvanceAsync(loaded,input,result));
        Assert.Equal(result.Growth!.Changes,_history.ReadReport(loaded.City.PreviousTurn!).Growth!.Changes);
        Assert.Equal(saved,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
    }

    [Fact]
    public async Task VacancyHistory()
    {
        var city = _session.City;
        city.Traffic.EmployedResidentPercent = 0;
        foreach (var id in city.Placements.Select(p=>p.Stock!.Id).ToArray())
            _session.SetStock(id,1,0,1,1);
        var positions = city.Placements.Sum(p=>p.Stock!.ActiveJobs.Total);
        var homes = city.Placements.Sum(p=>p.Stock!.BuiltHomes!.Value);
        Assert.True(homes>0 && positions>0);
        var preview = new TurnSnapshot(city,_session.Library);
        for (int i=0; i<2; i++)
        {
            var g = preview.Calculate(evolve:true).Growth!;
            Assert.Equal(0,g.Total.HomesRemoved);
            Assert.Equal(homes,g.Total.HomesAtRisk,7);
            Assert.All(city.Placements,p=>Assert.Equal(0,p.Stock!.PendingRemovalCapacity));
        }
        await Advance();
        var pending = ProjectStore.CityJson(city);
        var loaded = ProjectStore.Load(_root).Session;
        Assert.Equal(pending,ProjectStore.CityJson(loaded.City));
        var next = new TurnSnapshot(loaded.City,loaded.Library);
        var remove = next.Calculate(evolve:true);
        Assert.Equal(homes,remove.Growth!.Total.HomesRemoved,7);
        Assert.True(await _history.AdvanceAsync(loaded,next,remove));
        // GP-073 still removes housing independently. After two turns with
        // no workforce, GP-095 closes every job but retains its premises.
        Assert.Equal(positions,remove.Growth.Total.Business!.Closed,7);
        Assert.Equal(positions,remove.Growth.Total.Business.OfficeRent!.LossPositions,7);
        Assert.NotNull(loaded.City.Placements[0].Stock!.Last!.Growth!.Business!.OfficeRent);
        Assert.Equal(0,loaded.City.Placements.Sum(p=>p.Stock!.ActiveJobs.Total),7);
        Assert.Equal(positions,loaded.City.Placements.Sum(p=>p.Stock!.BuiltJobs.Total),7);
        Assert.Equal(0,remove.Growth.Total.Business.Removed);
        Assert.All(loaded.City.Placements,p=>Assert.Equal(0,p.Stock!.BuiltResidents));
        Assert.Equal(default,loaded.City.Displaced);
        var report = _history.ReadReport(loaded.City.PreviousTurn!);
        Assert.Equal(remove.Growth.Total,report.Growth!.Total);
        Assert.Equal(remove.Growth.Changes,report.Growth.Changes);
        Assert.Equal(pending,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
        var replay = new TurnSnapshot(loaded.City,loaded.Library).Calculate(evolve:true);
        Assert.Equal(remove.Growth.Changes,replay.Growth!.Changes);

        async Task<BusinessTotal> Next()
        {
            var start=new TurnSnapshot(loaded.City,loaded.Library);
            var result=start.Calculate(evolve:true);
            Assert.True(await _history.AdvanceAsync(loaded,start,result));
            return result.Growth!.Total.Business!;
        }
        Assert.Equal(positions,(await Next()).Closed,7);
        Assert.Equal(0,(await Next()).Removed);
        var idle=ProjectStore.CityJson(loaded.City);
        loaded=ProjectStore.Load(_root).Session;
        Assert.Equal(positions,(await Next()).Removed,7);
        Assert.Equal(0,loaded.City.Placements.Sum(p=>p.Stock!.BuiltJobs.Total),7);
        Assert.Equal(positions,loaded.City.Placements.Sum(p=>p.Stock!.ZonedJobs.Total),7);
        Assert.Equal(idle,ProjectStore.CityJson(await _history.PreviousAsync(loaded)));
        Assert.Equal(positions,(await Next()).Removed,7);
    }

    [Fact]
    public async Task PerimeterWidths()
    {
        _session.SetMode(EditorMode.City);
        var city = _session.City;
        Assert.True(_session.SetPerimeterLanes(new(true,256,0,256,2),1));
        Assert.True(_session.SetPerimeterLanes(new(false,256,0,256,2),3));
        var roads = city.PerimeterRoads.ToArray();
        var input = new TurnSnapshot(city, _session.Library);
        Assert.True(_session.SetPerimeterLanes(new(true,256,0,256,1),2));
        Assert.False(input.Current(city, _session.Library));
        var turn = input.Calculate(evolve:true);
        var links = turn.Plan.Network.Links;
        var storage = turn.Plan.Congestion!.StudyStorage(true);
        foreach (int width in new[] { 1, 3 })
        {
            var indices = Enumerable.Range(0,links.Length)
                .Where(i => links[i].Kind == RoadKind.Boulevard && links[i].Lanes == width).ToArray();
            Assert.Equal(4,indices.Length);
            foreach (int i in indices)
                Assert.Equal(links[i].LengthMeters * width * RoadFlow.JamDensityPerLane, storage.Roads[i].Storage, 6);
        }
        Assert.True(_session.SetPerimeterLanes(new(true,256,0,256,2),1));
        Assert.True(input.Current(city, _session.Library));
        Assert.True(await _history.AdvanceAsync(_session,input,turn));
        _maps.Store(_root);
        Assert.Equal(roads,ProjectStore.Load(_root).Session.City.PerimeterRoads);
        Assert.Equal(links,_history.ReadReport(city.PreviousTurn!).Plan.Network.Links);
        city.PerimeterRoads.Clear();
        Assert.Equal(roads,(await _history.PreviousAsync(_session)).PerimeterRoads);
    }

    [Fact]
    public async Task HighwayCapacities()
    {
        _session.SetMode(EditorMode.City);
        var city = _session.City;
        city.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128,new(4,6));
        city.Infrastructure.TryConnect(InfrastructureKind.Highway,384,0,384,512,new(3,5));
        HighwayTurn[] turns = [new(4,2,3),new(2,4,1)];
        Assert.True(_session.SetHighwayTurns(384,128,turns));
        Assert.True(_session.ToggleHighwayExit(new(256,128,1,0,new(900,3600),new(1800,900))));
        Assert.True(_session.ToggleHighwayExit(new(768,128,1,0)));
        var exits = city.HighwayExits.ToArray();
        var roads = city.Infrastructure.Links();
        var input = new TurnSnapshot(city,_session.Library);
        var result = input.Calculate(evolve:true);
        Assert.True(await _history.AdvanceAsync(_session,input,result));
        var report = _history.ReadReport(city.PreviousTurn!);
        Assert.Equal(result.Plan.Network.Links,report.Plan.Network.Links);
        Assert.Contains(report.Plan.Network.Links,l=>l.Kind==RoadKind.Connector && l.Lanes==3);
        city.HighwayExits.Clear();
        city.HighwayJunctions.Clear();
        var rewind = await _history.PreviousAsync(_session);
        Assert.Equal(roads,rewind.Infrastructure.Links());
        Assert.Equal(exits,rewind.HighwayExits);
        Assert.Equal(turns,rewind.HighwayJunctions.Single().Turns);
    }

    [Fact]
    public async Task Exits()
    {
        _session.SetMode(EditorMode.City);
        var city = _session.City;
        city.Infrastructure.TryConnect(InfrastructureKind.Highway,0,128,1024,128);
        Assert.True(_session.ToggleHighwayExit(new(0,128,1,0)));
        Assert.True(_session.ToggleHighwayExit(new(512,128,1,0)));
        var exits = city.HighwayExits.ToArray();
        var result = await Advance(NetworkMode.Spillback,true);
        var loaded = ProjectStore.Load(_root).Session;
        Assert.Equal(exits,loaded.City.HighwayExits);
        var report = _history.ReadReport(loaded.City.PreviousTurn!);
        Assert.Equal(result.Plan.Network.Links,report.Plan.Network.Links);
        Assert.Equal(4,report.Plan.Network.Links.Count(l => l.Kind==RoadKind.Ramp));
        loaded.City.HighwayExits.Clear();
        Assert.Equal(exits,(await _history.PreviousAsync(loaded)).HighwayExits);
    }

    [Fact]
    public async Task Rewind()
    {
        var original = ProjectStore.CityJson(_session.City);
        Assert.False(_history.Available(_session.City));
        var first = await Advance(NetworkMode.Queued);
        var parent = _session.City.PreviousTurn!;
        Assert.True(_history.Available(_session.City));
        _session.City.HydroPlants.Clear();
        _session.City.Traffic.AccessSeconds = 83;
        _session.SetStock(_session.City.Placements[1].Stock!.Id, .8, .7, .4, .8);
        var edited = ProjectStore.CityJson(_session.City);
        await Advance();
        var last = _session.City.PreviousTurn!;
        var slot = _maps.CurrentId;
        _maps.CreateEmpty(_root, 512, 512);
        Assert.False(_maps.History(_root).Available(_session.City));
        Assert.False(_maps.History(_root).Available(ProjectStore.Load(_root).Session.City));
        _maps.Activate(_root, slot);
        var reloaded = ProjectStore.Load(_root).Session;
        var history = MapCatalog.Open(_root).History(_root);
        Assert.Equal(last, reloaded.City.PreviousTurn);
        Assert.Equal(1984, reloaded.City.Year);

        var restored = await history.PreviousAsync(reloaded);
        Assert.Same(reloaded.City, restored);
        Assert.Equal(edited, ProjectStore.CityJson(restored));
        Assert.Equal(edited, File.ReadAllText(Path.Combine(_root, "city.json")));
        Assert.Equal(parent, restored.PreviousTurn);
        var report = history.ReadReport(parent);
        Assert.Equal(first.Rounds, report.Rounds);
        Assert.Equal(first.Review, report.Review);
        Assert.Equal(first.Settled, report.Settled);
        Assert.Equal(first.Expectations.Delays, report.Expectations.Delays);
        Assert.Equal(first.Growth!.Changes, report.Growth!.Changes);
        Assert.Equal(first.Census, report.Census);
        Assert.Equal(first.ReservedShare, report.ReservedShare);
        Assert.Equal(first.ReservedWait, report.ReservedWait);
        Assert.Equal(first.Plan.Economy, report.Plan.Economy);
        Assert.Equal(first.Plan.Parcels, report.Plan.Parcels);
        Assert.Equal(first.Plan.Network.Links, report.Plan.Network.Links);
        Assert.Equal(restored.Placements.Select(p => p.Stock!.Id), report.ArchivedBlocks);
        Assert.True(first.Plan.Limited.Assigned.Sum() > 0);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(first.Plan.JobsFrom[i].InRange, report.Plan.JobsFrom[i].InRange);
            Assert.Equal(first.Plan.ShoppingAccess(i), report.Plan.ShoppingAccess(i));
            Assert.Equal(first.Plan.Limited.Workplaces[i], report.Plan.Limited.Workplaces[i]);
            Assert.Equal(first.Plan.Shops!.ByOrigin[i], report.Plan.Shops!.ByOrigin[i]);
            Assert.True(report.Parameters!.ShoppingFeedback);
            Assert.Equal(first.Plan.Shops.RoadDenied![i], report.Plan.Shops.RoadDenied![i]);
            Assert.Equal(first.Plan.Shops.RoadTrips?[i], report.Plan.Shops.RoadTrips?[i]);
            Assert.Equal(first.Plan.Economy![i].RoadDenied,report.Plan.Economy![i].RoadDenied);
            for (int j = 0; j < 3; j++)
            {
                Assert.Equal(first.Plan.Cost(i, j), report.Plan.Cost(i, j));
                Assert.Equal(first.Plan.ShopTime(i, j), report.Plan.ShopTime(i, j));
                Assert.Equal(first.Plan.Congestion!.Free.Cost(i, j), report.Plan.Congestion!.Free.Cost(i, j));
            }
        }
        var c = first.Plan.Congestion!;
        var saved = report.Plan.Congestion!;
        Assert.Equal(c.Desired, saved.Desired);
        Assert.Equal(c.Critical, saved.Critical);
        Assert.Equal(c.Resources.Select(p => p.PeakRatio), saved.Resources.Select(p => p.PeakRatio));
        Assert.False(new TurnSnapshot(restored, reloaded.Library).Commit(reloaded, report));

        reloaded = ProjectStore.Load(_root).Session;
        Assert.Equal(original, ProjectStore.CityJson(await history.PreviousAsync(reloaded)));
        Assert.False(history.Available(reloaded.City));
        reloaded.City.Traffic.TauWorkSeconds = 700;
        var branch = new TurnSnapshot(reloaded.City, reloaded.Library);
        Assert.True(await history.AdvanceAsync(reloaded, branch, branch.Calculate(evolve: true)));
        Assert.NotEqual(parent, reloaded.City.PreviousTurn);
        Assert.Equal(first.Rounds, history.ReadReport(parent).Rounds);
        Assert.NotEmpty(history.ReadReport(last).Growth!.Changes);
    }

    // On Unix an open reader does not prevent replacement of the directory entry.
    private sealed class WindowsLockFactAttribute : FactAttribute
    {
        public WindowsLockFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Requires Windows file sharing semantics.";
        }
    }

    [WindowsLockFact]
    public async Task LockedRewind()
    {
        var opening = ProjectStore.CityJson(_session.City);
        await Advance();
        var active = Path.Combine(_root, "city.json");
        var backup = Path.Combine(_root, "maps", _maps.CurrentId, "turns", "city.json");
        File.WriteAllText(backup, "older backup");
        var closing = File.ReadAllText(active);
        using var recoveryReader = File.OpenRead(backup);
        using var activeReader = File.OpenRead(active);
        int waits = 0;
        await _history.PreviousAsync(_session, waiting: () =>
        {
            Assert.Equal(1982, _session.City.Year);
            Assert.Equal(closing, File.ReadAllText(active));
            if (++waits == 1)
            {
                Assert.Equal("older backup", File.ReadAllText(backup));
                recoveryReader.Dispose();
            }
            else
            {
                Assert.Equal(closing, File.ReadAllText(backup));
                activeReader.Dispose();
            }
        });
        Assert.Equal(2, waits);
        Assert.Equal(opening, ProjectStore.CityJson(_session.City));
        Assert.Equal(opening, File.ReadAllText(active));
        Assert.Equal(closing, File.ReadAllText(backup));
    }

    [WindowsLockFact]
    public async Task CancelLockedRewind()
    {
        await Advance();
        var active = Path.Combine(_root, "city.json");
        var closing = File.ReadAllText(active);
        using var request = new CancellationTokenSource();
        using var reader = File.OpenRead(active);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _history.PreviousAsync(_session, request.Token, request.Cancel));
        Assert.Equal(closing, ProjectStore.CityJson(_session.City));
        Assert.Equal(closing, File.ReadAllText(active));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
    }

    [WindowsLockFact]
    public async Task EditDuringRetry()
    {
        await Advance();
        var active = Path.Combine(_root, "city.json");
        var closing = File.ReadAllText(active);
        using var reader = File.OpenRead(active);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _history.PreviousAsync(_session, waiting: () =>
            {
                reader.Dispose();
                _session.City.Traffic.AccessSeconds = 73;
            }));
        Assert.Equal(1982, _session.City.Year);
        Assert.Equal(73, _session.City.Traffic.AccessSeconds);
        Assert.Equal(closing, File.ReadAllText(active));
    }

    [WindowsLockFact]
    public async Task LockedAdvance()
    {
        var active = Path.Combine(_root, "city.json");
        var input = new TurnSnapshot(_session.City, _session.Library);
        var result = input.Calculate(evolve: true);
        using var reader = File.OpenRead(active);
        int waits = 0;
        Assert.True(await _history.AdvanceAsync(_session, input, result, waiting: () =>
        {
            waits++;
            Assert.Equal(1980, _session.City.Year);
            reader.Dispose();
        }));
        Assert.Equal(1, waits);
        Assert.Equal(1982, _session.City.Year);
        Assert.Equal(ProjectStore.CityJson(_session.City), File.ReadAllText(active));
        Assert.Single(Directory.GetFiles(_root, "*.zip", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Failure()
    {
        var input = new TurnSnapshot(_session.City, _session.Library);
        var preview = input.Calculate(evolve: true);
        Assert.Null(_session.City.PreviousTurn);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _history.AdvanceAsync(_session, input, preview, new CancellationToken(true)));
        var directory = Path.Combine(_root, "maps", _maps.CurrentId, "turns");
        File.WriteAllText(directory, "blocked");
        await Assert.ThrowsAnyAsync<IOException>(() => _history.AdvanceAsync(_session, input, preview));
        Assert.Equal(1980, _session.City.Year);
        File.Delete(directory);
        _session.City.Traffic.AccessSeconds++;
        Assert.False(await _history.AdvanceAsync(_session, input, preview));
        Assert.False(Directory.Exists(directory));
        await Advance();
        var original = ProjectStore.CityJson(_session.City);
        var path = Assert.Single(Directory.GetFiles(directory, "*.zip"));
        File.AppendAllText(path, "corruption");
        await Assert.ThrowsAsync<InvalidDataException>(() => _history.PreviousAsync(_session));
        Assert.Equal(original, ProjectStore.CityJson(_session.City));
        Assert.Equal(original, File.ReadAllText(Path.Combine(_root, "city.json")));
        File.Delete(path);
        Assert.False(_history.Available(_session.City));
    }

    [Fact]
    public async Task Designs()
    {
        var initial = _session.City.Placements[0];
        await Advance();
        var shared = _session.Library.Find(initial.TemplateId)!;
        shared.Name = "Edited later";
        ProjectStore.Save(_session, _root);
        var city = await _history.PreviousAsync(_session);
        Assert.Equal("Edited later", shared.Name);
        Assert.NotEqual(initial.TemplateId, city.Placements[0].TemplateId);
        Assert.Equal(initial.Stock, city.Placements[0].Stock);
        var reloaded = ProjectStore.Load(_root).Session;
        Assert.Equal(city.Placements, reloaded.City.Placements);
        Assert.Equal("Edited later", reloaded.Library.Find(initial.TemplateId)!.Name);
    }

    [Fact]
    public void ManualSaveAndDiscard()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        var view = new EditorView(EditorTab.Map, 30, 70, .5f, 19);
        using (var play = new GameSaveSession(_root, _maps))
        {
            _session.CreateTemplate("Temporary", 256);
            _session.City.Traffic.BoulevardSpeedKmh = 41;
            play.MarkChanged();
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        _session.AdoptProject(ProjectStore.Load(_root).Session);
        Assert.DoesNotContain(_session.Library.All, t => t.Name == "Temporary");
        Assert.NotEqual(41, _session.City.Traffic.BoulevardSpeedKmh);
        using var saving = new GameSaveSession(_root, _maps);
        _session.CreateTemplate("Permanent", 256);
        _session.City.Traffic.BoulevardSpeedKmh = 41;
        saving.MarkChanged();
        saving.Save(_session, view);
        Assert.False(saving.Dirty);
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
        var loaded = ProjectStore.Load(_root);
        Assert.Equal(view, loaded.View);
        Assert.Equal(41, loaded.Session.City.Traffic.BoulevardSpeedKmh);
        Assert.Contains(loaded.Session.Library.All, t => t.Name == "Permanent");
        saving.Save(_session, view);
    }

    [Theory]
    [InlineData("city.json")]
    [InlineData("slot")]
    [InlineData("maps.json")]
    [InlineData("templates/another.json")]
    public void ManualSaveRejectsExternalEdits(string target)
    {
        using var play = new GameSaveSession(_root, _maps);
        var active = Path.Combine(_root, "city.json");
        var slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        var path = target == "slot" ? slot : Path.Combine(_root, target);
        File.AppendAllText(path, " ");
        var first = File.ReadAllText(active);
        var second = File.ReadAllText(slot);
        play.MarkChanged();
        Assert.Throws<IOException>(() => play.Save(_session, EditorView.Default));
        Assert.True(play.Dirty);
        Assert.True(File.Exists(path));
        Assert.Equal(first, File.ReadAllText(active));
        Assert.Equal(second, File.ReadAllText(slot));
    }

    [Fact]
    public void ManualSaveRecoversFromLockedSlot()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        using var play = new GameSaveSession(_root, _maps);
        _session.City.Traffic.BoulevardSpeedKmh = 41;
        play.MarkChanged();
        if (OperatingSystem.IsWindows())
        {
            using var locked = new FileStream(slot, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.ThrowsAny<IOException>(() => play.Save(_session, EditorView.Default));
            Assert.True(play.Dirty);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
        }
        play.Save(_session, EditorView.Default);
        Assert.NotEqual(original, File.ReadAllText(active));
        Assert.Equal(File.ReadAllText(active), File.ReadAllText(slot));
    }

    [Fact]
    public async Task ManualTurnHistory()
    {
        string active = Path.Combine(_root, "city.json");
        string slot = Path.Combine(_root, "maps", _maps.CurrentId, "city.json");
        string original = File.ReadAllText(active);
        int year = _session.City.Year;
        using (var play = new GameSaveSession(_root, _maps))
        {
            var input = new TurnSnapshot(_session.City, _session.Library);
            var turn = input.Calculate(evolve: true);
            Assert.True(await play.History.AdvanceAsync(_session, input, turn));
            Assert.True(play.History.Available(_session.City));
            Assert.False(_history.Available(_session.City));
            Assert.Equal(original, File.ReadAllText(active));
            Assert.Equal(original, File.ReadAllText(slot));
            Assert.Equal(year, (await play.History.PreviousAsync(_session)).Year);
            Assert.Equal(original, File.ReadAllText(active));
            Assert.False(Directory.Exists(Path.Combine(_root, "maps", _maps.CurrentId, "turns")));
            input = new TurnSnapshot(_session.City, _session.Library);
            Assert.True(await play.History.AdvanceAsync(_session, input, input.Calculate(evolve: true)));
            play.Save(_session, EditorView.Default);
        }
        var saved = File.ReadAllText(active);
        Assert.Equal(saved, File.ReadAllText(slot));
        Assert.True(_history.Available(_session.City));
        using var reopened = new GameSaveSession(_root, _maps);
        Assert.NotNull(reopened.History.ReadReport(_session.City.PreviousTurn!));
        Assert.Equal(year, (await reopened.History.PreviousAsync(_session)).Year);
        Assert.Equal(saved, File.ReadAllText(active));
        Assert.Equal(saved, File.ReadAllText(slot));
        reopened.Save(_session, EditorView.Default);
        Assert.Equal(year, ProjectStore.Load(_root).Session.City.Year);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
