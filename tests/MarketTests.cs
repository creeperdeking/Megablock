using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class MarketTests
{
    private static BlockStock Site(double offices, double shops = 0, double other = 0) =>
        BlockStock.Full(new(0,0,offices+shops+other,0,offices,shops),1980);

    private static BlockStock Prior(BlockStock stock, double office = 0, double retail = 0, double visits = 0)
    {
        var record = new BlockEconomy(0,1,1,office,0,retail,0,1,1,retail*20,visits,0,0,0,0,0,0);
        return stock with { Last=new(1980,0,0,0,0,stock.ActiveJobs.Total,office+retail,null,Economy:record) };
    }

    private static WorkAccess Plan(BlockStock[] sites, double[][] times, double[] population,
        TrafficSettings? settings = null, double[][]? shop = null)
    {
        settings ??= new() { EmployedResidentPercent=100, ShoppingVisitsPercent=100 };
        var parcels = sites.Select((s,i) => new TrafficParcel(i,0,1,1,population[i],s.ActiveJobs.Total,
            s.ActiveJobs.Commercial*20) { Skills=s.Skills }).ToArray();
        double[][] Reverse(double[][] t) => t.Select((_,j) => t.Select(row=>row[j]).ToArray()).ToArray();
        var back = Reverse(times);
        var start = new WorkAccess(parcels, settings, times, back, feedback:true);
        var market = new Market(start,sites,shop??times,shop==null ? back : Reverse(shop),default);
        return new WorkAccess(parcels,settings,times,back,feedback:true,market:market);
    }

    [Fact]
    public void Offices()
    {
        double cut = double.PositiveInfinity;
        BlockStock[] stocks = [Site(0), Site(100), Site(100), Prior(Site(20000),office:20000)];
        double[][] times = [[120,600,600,cut],[600,120,cut,cut],[600,cut,120,600],[cut,cut,cut,120]];
        WorkAccess Run() => Plan(stocks,times,[100,0,0,0]);
        var before = Run();
        Assert.Equal(50,before.Limited.WorkersAt(0,2),7);
        Assert.Equal(1,before.Economy![2].OfficePay);
        times[3][2] = 600;
        var after = Run();
        var e = after.Economy![2];
        Assert.Equal(10000,e.EffectiveOffices,7);
        Assert.Equal(Math.Pow(2,.04),e.OfficePay,10);
        Assert.Equal(Math.Pow(2,.083),e.Productivity,10);
        Assert.True(after.Limited.WorkersAt(0,2)>50);
        Assert.Equal(100 + (e.OfficePay-1)*e.OfficeFilled,after.Economy[0].ResidentPayTotal,7);
        times[0][2] = 1800;
        times[2][0] = 3600;
        Assert.True(Run().Limited.WorkersAt(0,2)>0);
        times[2][0]++;
        Assert.Equal(0,Run().Limited.WorkersAt(0,2));
        stocks[3] = Prior(Site(20000));
        Assert.Equal(1,Run().Economy![2].OfficePay);
        Assert.Equal(0,Run().Economy![2].EffectiveOffices);
        // A shorter return to the ordinary alternative must also matter.
        times[2][0] = 900;
        times[0][2] = 600;
        Assert.True(Run().Limited.WorkersAt(0,2)<50);
    }

    [Fact]
    public void Sectors()
    {
        var stock = Prior(Site(40,20,40),office:40) with { Skills=new(.2,.6) };
        var a = Plan([stock],[[120]],[100]);
        var e = a.Economy![0];
        Assert.Equal(60,a.Limited.Assigned[0],6);
        Assert.Equal(20,a.Limited.Bands!.RequiredFilled[0],6);
        Assert.Equal(20,a.Limited.Bands.QualifiedEmployed[0],6);
        Assert.InRange(e.OfficeFilled,16,40);
        Assert.Equal((60-e.OfficeFilled)/3,e.RetailFilled,6);
        Assert.Equal(60+e.OfficeFilled*(e.OfficePay-1),e.ResidentPayTotal,7);
        Assert.Single(a.Limited.Workplaces[0]);
        Assert.Equal(60,a.Limited.WorkersAt(0,0),6);
        var full = Plan([stock with { Skills=default }],[[120]],[150]);
        Assert.Equal(40,full.Economy![0].OfficeFilled,6);
        Assert.Equal(20,full.Economy[0].RetailFilled,6);
        Assert.Equal(50,full.Limited.Unmatched[0],6);
        Assert.Equal(100+40*(e.OfficePay-1),full.Economy[0].ResidentPayTotal,7);
        var empty = Plan([Site(0)],[[120]],[150]);
        Assert.Equal(150,empty.Economy![0].Unmet);
        Assert.Equal(150,empty.Limited.Unmatched[0]);
    }

    [Fact]
    public void Retail()
    {
        double cut = double.PositiveInfinity;
        var sites = new[]{Site(0),Prior(Site(0,4000),retail:4000,visits:10000),
            Prior(Site(0,4000),retail:4000,visits:40000)};
        double[][] times = [[120,400,400],[400,120,0],[400,0,120]];
        double[][] shop = [[120,3000,3000],[3000,0,0],[3000,0,0]];
        WorkAccess Run() => Plan(sites,times,[5000,0,0],shop:shop);
        var a = Run();
        Assert.Equal(1,a.Economy![1].BasketPrice);
        Assert.Equal(.982,a.Economy[2].BasketPrice,8);
        Assert.Equal(a.Economy[1].Variety,a.Economy[2].Variety);
        Assert.True(a.Economy[2].Customers>2500);
        Assert.Equal(5000,a.Economy[0].VisitsServed,6);
        Assert.Equal(6000,a.Economy[0].ShopSeconds/5000,7);
        Assert.Equal(6000,a.ShoppingAccess(0)!.Value.NearestSeconds);
        Assert.Equal(80000,a.ShoppingAccess(0)!.Value.Capacity,6);
        shop[2][0] += 1200;
        Assert.True(Run().Economy![2].Customers<2500);
        shop[2][0] = cut;
        Assert.Equal(0,Run().Economy![2].Customers);
        shop[1][0] = cut;
        Assert.Equal(5000,Run().Economy![0].Unmet);
        Assert.Equal(new RetailReach(null,0,80000,0),Run().ShoppingAccess(0));
        shop[1][0] = double.NaN;
        Assert.Equal(new RetailReach(null,0,40000,40000),Run().ShoppingAccess(0));
        shop[2][0] = shop[1][0] = 3000;
        sites[1] = sites[2];
        // Same price and staffing. A new customer market helps only the
        // district that can reach it and return.
        double[][] expanded = [[120,400,400,cut],[400,120,cut,cut],[400,cut,120,300],[cut,cut,300,120]];
        var larger = Plan([..sites,sites[2]],expanded,[5000,0,0,0]);
        Assert.Equal(larger.Economy![1].BasketPrice,larger.Economy[2].BasketPrice);
        Assert.True(larger.Economy[2].Variety>larger.Economy[1].Variety);
        Assert.True(larger.Economy[2].Customers>2500);
        Assert.Equal(0,larger.Economy[3].VisitCapacity);
        var small = Plan([Site(0),Site(0,1),Site(0,2)],times,[100,0,0]);
        Assert.Equal(30,small.Economy![0].VisitsServed,7);
        Assert.Equal(70,small.Economy[0].Unmet,7);
        Assert.Equal(0,small.Economy[0].Unresolved,7);
        var scarce = Plan([Site(0), Site(0), Site(0,2)],times,[40,60,0]);
        Assert.Equal(8,scarce.Economy![0].VisitsServed,7);
        Assert.Equal(12,scarce.Economy[1].VisitsServed,7);
        Assert.Equal(20,scarce.Economy[2].Customers,7);
        Assert.Equal(80,scarce.Economy.Sum(b=>b.Unmet),7);
    }

    [Fact]
    public void ShoppingTraffic()
    {
        var graph = BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,300,1,100),(1,0,300,1,100)],[(0,0),(1,1)],2,0,120);
        var s = new TrafficSettings { ShoppingVisitsPercent=100,EmployedResidentPercent=100,
            WorkCarModePercent=0,ShoppingCarModePercent=100,ShoppingOccupantsPerVehicle=1 };
        TrafficParcel[] parcels = [new(0,0,1,1,1000,0,0),new(1,0,1,1,0,20,8000)];
        BlockStock[] stocks = [Site(0),Site(0,20)];
        var r = EmploymentFeedback.Solve(graph,parcels,s,cityTurn:true,stocks:stocks);
        var a = r.Plan;
        var e = a.Economy!;
        Assert.Equal(400,e[1].VisitCapacity,7);
        Assert.Equal(600,r.Review!.UnmetShopping,7);
        var c = a.Congestion!;
        var desired = c.Routes.Aggregate(c.Free,s,default,a.Limited,a.Shops).Desired;
        Assert.Equal(400,desired[0].ShopOut,7);
        Assert.Equal(400,desired[1].ShopBack,7);
        Assert.Equal(0,desired[0].ShopBack);
        Assert.NotNull(r.Expectations.Shopping);
        Assert.Contains(r.Expectations.Shopping,d=>d.Out>0);
        var next = EmploymentFeedback.Solve(graph,parcels,s,r.Expectations,r,cityTurn:true,stocks:stocks);
        Assert.True(next.Plan.Economy![0].ShopSeconds>e[0].ShopSeconds);
        var edited = stocks.Select((b,i) => b with
        {
            Last = new(1982,0,0,0,0,b.ActiveJobs.Total,e[i].RetailFilled,null,Economy:e[i])
        }).ToArray();
        s.ShoppingVisitsPercent = 10;
        var lower = EmploymentFeedback.Solve(graph,parcels,s,r.Expectations,r,cityTurn:true,stocks:edited);
        Assert.False(lower.Warm);
        Assert.Equal(100,lower.Plan.Economy![1].Customers,7);
        Assert.Equal(e[1].BasketPrice,lower.Plan.Economy[1].BasketPrice,9);
        edited[1] = edited[1] with { Last=edited[1].Last! with { Economy=lower.Plan.Economy[1] } };
        var later = EmploymentFeedback.Solve(graph,parcels,s,cityTurn:true,stocks:edited);
        Assert.True(later.Plan.Economy![1].BasketPrice>e[1].BasketPrice);
        s.ShoppingVisitsPercent=100;
        s.EmployedResidentPercent=0;
        var noStaff = EmploymentFeedback.Solve(graph,parcels,s,cityTurn:true,stocks:stocks);
        Assert.Equal(1000,noStaff.Review!.UnmetShopping);
        Assert.Equal(0,noStaff.Plan.Economy![1].Customers);
    }

    [Theory]
    [InlineData(false,false,NetworkMode.None)]
    [InlineData(true,false,NetworkMode.None)]
    [InlineData(true,true,NetworkMode.None)]
    [InlineData(false,false,NetworkMode.Fixed)]
    [InlineData(false,false,NetworkMode.Shared)]
    [InlineData(false,false,NetworkMode.Reroute)]
    [InlineData(false,false,NetworkMode.Both)]
    [InlineData(false,false,NetworkMode.Queued)]
    [InlineData(false,false,NetworkMode.QueuedBoth)]
    [InlineData(false,false,NetworkMode.Spillback)]
    [InlineData(true,false,NetworkMode.Spillback)]
    public void History(bool fractional,bool shadowPricing,NetworkMode networkMode)
    {
        var session = new EditorSession(new CityDocument(512,512));
        var b = session.CreateTemplate("Centre",256);
        b.AddRoad(new RoadLine(0,128,256,128,SimConstants.LaneThicknessMeters));
        b.AddZoneMark(64,120,BuildingUse.Residential,4,"homes",.02f);
        b.AddZoneMark(64,136,BuildingUse.Office,4,"jobs",0,.01f);
        TemplateMath.RecomputeAll(session.Library);
        var city = session.City;
        Assert.True(StampRules.TryPlaceIntoCity(city,session.Library,b.Id,0,0,out _));
        var snap = new TurnSnapshot(city,session.Library);
        var turn = snap.Calculate(fractional:fractional,shadowPricing:shadowPricing,networkMode:networkMode);
        Assert.Throws<OperationCanceledException>(()=>snap.Calculate(token:new(true),networkMode:networkMode));
        var e = turn.Plan.Economy![0];
        Assert.True(e.OfficePay > 1 && e.OfficeFilled > 0);
        Assert.Null(city.Placements[0].Stock!.Last);
        Assert.True(snap.Commit(session,turn));
        Assert.Equal(e,city.Placements[0].Stock!.Last!.Economy);
        string path = Path.Combine(Path.GetTempPath(),"megablock-tests",Guid.NewGuid().ToString("N"));
        try
        {
            ProjectStore.Save(session,path);
            var reloaded = ProjectStore.Load(path).Session;
            Assert.Equal(fractional,reloaded.City.LastTurn!.Fractional);
            Assert.Equal(shadowPricing,reloaded.City.LastTurn.ShadowPricing);
            Assert.Equal(networkMode,reloaded.City.LastTurn.NetworkMode);
            Assert.Equal(e,reloaded.City.Placements[0].Stock!.Last!.Economy);
            var next = new TurnSnapshot(reloaded.City,reloaded.Library).Calculate(fractional:fractional,shadowPricing:shadowPricing,
                networkMode:reloaded.City.LastTurn.NetworkMode);
            Assert.Equal(turn.NetworkMode,next.NetworkMode);
            Assert.True(next.Warm);
            Assert.Equal(shadowPricing,next.ShadowPricing);
            Assert.Equal(turn.Fractional,next.Fractional);
            Assert.Equal(e.OfficePay,next.Plan.Economy![0].OfficePay,7);
            double previousPay = e.ResidentPayTotal/turn.Review!.Filled;
            double nextPay = next.Plan.Economy[0].ResidentPayTotal/next.Review!.Filled;
            Assert.True(Math.Abs(nextPay/previousPay-1)<.005);
            reloaded.SetStock(reloaded.City.Placements[0].Stock!.Id,1,1,1,0);
            var closed = new TurnSnapshot(reloaded.City,reloaded.Library).Calculate(next);
            Assert.Equal(0,closed.Plan.Economy![0].EffectiveOffices);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path,true);
        }
    }

    [TrafficBenchmark]
    public void Metropolis() => Measure(false);

    [TrafficBenchmark]
    public void FractionalMetropolis() => Measure(true);

    [TrafficBenchmark]
    public void ShadowMetropolis() => Measure(true,true);

    [TrafficBenchmark]
    public void StrongPrices() => Measure(true,true,strong:true);

    [TrafficBenchmark]
    public void NetworkMetropolis() => MeasureModes(true,
        NetworkMode.Fixed,NetworkMode.Shared,NetworkMode.Reroute,NetworkMode.Both);

    [TrafficBenchmark]
    public void SpareCapacity() => MeasureModes(false,NetworkMode.Shared,NetworkMode.Both);

    [TrafficBenchmark]
    public void QueuedCapacity() => MeasureModes(false,NetworkMode.QueuedBoth,NetworkMode.Queued);

    private static void MeasureModes(bool proportionalRetry,params NetworkMode[] modes)
    {
        var selected=Environment.GetEnvironmentVariable("MEGABLOCK_NETWORK_MODE");
        var filter=string.IsNullOrEmpty(selected)?NetworkMode.None:Enum.Parse<NetworkMode>(selected,true);
        Assert.True(filter==NetworkMode.None || modes.Contains(filter));
        foreach (var mode in modes)
        {
            if (filter==NetworkMode.None || filter==mode)
                Measure(false,networkMode:mode,proportionalRetry:proportionalRetry);
        }
    }

    private static void Measure(bool fractional, bool shadowPricing = false, bool strong = false,
        NetworkMode networkMode = NetworkMode.None, bool proportionalRetry=false)
    {
        var settings = new TrafficSettings();
        EmploymentFeedback Run(TrafficParcel[] parcels,BlockStock[] stocks)
        {
            if (!strong && !proportionalRetry) return EmploymentFeedback.Run(parcels,settings,cityTurn:true,stocks:stocks,
                fractional:fractional,shadowPricing:shadowPricing,networkMode:networkMode);
            var clock = Stopwatch.StartNew();
            return EmploymentFeedback.Solve(BoulevardGraph.FromParcels(parcels,settings),parcels,settings,
                clock:clock,cityTurn:true,stocks:stocks,shadowPricing:strong,priceGain:4*CongestionPrices.DefaultGain,
                networkMode:networkMode,proportionalRetry:proportionalRetry);
        }
        var small = new TrafficParcel(0,0,256,256,100,50,100);
        Run([small],[Site(40,10)]);
        Directory.CreateDirectory(TrafficStudy.Folder);
        foreach (var layout in new[] { "distributed", "one", "four" })
        {
            if (strong && layout != "one") continue;
            var parcels = new TrafficParcel[2000];
            var stocks = new BlockStock[2000];
            for (int i=0; i<2000; i++)
            {
                int x = i%50, y = i/50;
                bool home = (x+y)%2 == 0;
                bool central = x is >=15 and <35 && y is >=10 and <30;
                bool local = x%25 is >=7 and <17 && y%20 is >=5 and <15;
                int office = home ? 0 : layout == "distributed" ? 4640 :
                    (layout == "one" ? central : local) ? 23200 : 0;
                int shop = !home && x%5 == 2 && y%4 < 2 ? 3600 : 0;
                stocks[i] = Site(office,shop);
                parcels[i] = new(256*x,256*y,256,256,home ? 10000 : 0,office+shop,shop*20);
            }
            Assert.Equal(10000000,parcels.Sum(p => p.Population));
            Assert.Equal(5000000,parcels.Sum(p => p.Jobs));
            Assert.Equal(4640000,stocks.Sum(s => s.ActiveJobs.Office));
            var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { parcels, sectors = stocks.Select(b => b.ActiveJobs), settings })));
            long start = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            var turn = Run(parcels,stocks);
            double elapsed = timer.Elapsed.TotalSeconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread()-start;
            var a = turn.Plan;
            var e = a.Economy!;
            var c = a.Congestion!;
            var result = new { layout, hash, Parameters=TrafficStudy.Inputs(settings), fractional, shadowPricing, strong, proportionalRetry, mode=networkMode.ToString(), elapsed, bytes, peak = Process.GetCurrentProcess().PeakWorkingSet64,
                turn.Settled, turn.PreparationSeconds, c.Periods, c.MaxServiceExcess, c.Overloaded,
                departures=turn.Departures.Sum(d=>d.Total), filled=e.Sum(b=>b.OfficeFilled),
                officePay=e.Sum(b=>b.OfficeFilled*b.OfficePay)/e.Sum(b=>b.OfficeFilled),
                meanPay=e.Sum(b=>b.ResidentPayTotal)/a.Limited.Assigned.Sum(),
                visits=e.Sum(b=>b.VisitsServed), seats=e.Sum(b=>b.VisitCapacity),
                meanBasket=e.Sum(b=>b.BasketTotal)/e.Sum(b=>b.VisitsServed),
                meanVariety=e.Sum(b=>b.Customers*b.Variety)/e.Sum(b=>b.Customers),
                shoppingSeconds=e.Sum(b=>b.ShopSeconds)/e.Sum(b=>b.VisitsServed),
                turn.Rounds, turn.Review };
            string method = strong ? "shadow-strong" : shadowPricing ? "shadow" : fractional ? "fractional" : "market";
            if (networkMode!=NetworkMode.None) method=(proportionalRetry?"network-":"spare-")+networkMode;
            if (networkMode.HasFlag(NetworkMode.Queued)) method="queue-"+networkMode;
            File.WriteAllText(Path.Combine(TrafficStudy.Folder,$"{method}-{layout}.json"),
                JsonSerializer.Serialize(result,new JsonSerializerOptions { WriteIndented=true }));
            Assert.InRange(turn.Rounds.Length,1,networkMode!=NetworkMode.None ? WorkNetwork.Limit : fractional ? 14 : 3);
            Assert.All(turn.Rounds,r=>Assert.InRange(r.ReservationExcess,0,1e-7));
            Assert.True(c.MaxServiceExcess <= 1e-7);
            Assert.Equal(3000000, result.visits + turn.Review!.UnmetShopping, 4);
            Assert.Equal(5000000, turn.Review.Filled+a.Limited.Vacant.Sum(),4);
            Assert.True(a.Limited.AboveBudget.Sum()==0);
            if(networkMode.HasFlag(NetworkMode.Queued))
            {
                var q=Assert.IsType<WorkQueueReview>(turn.Review.Queue);
                Assert.InRange(q.PeakSeconds,0,WorkQueue.Seconds+1e-6);
                Assert.InRange(q.DeadlineExcess,0,1e-7);
                Assert.InRange(q.EndBacklog,0,1e-7);
            }
        }
    }
}
