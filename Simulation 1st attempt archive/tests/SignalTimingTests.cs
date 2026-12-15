using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class SignalTimingTests
{
    // West to east: entry, signal, mid-block driveway, signal, exit.
    // Two crossing streets supply matching competing greens.
    private static CongestionEstimate Price(SignalPolicy policy, bool storage, double cars = 60,
        double length = 768, int origin = 0, int destination = 4)
    {
        var edges = new List<(int,int,double,double,double)>();
        void Both(int a, int b, double meters)
        {
            edges.Add((a,b,meters,50/3.6,3600));
            edges.Add((b,a,meters,50/3.6,3600));
        }
        Both(0,1,384);
        Both(1,2,length/2);
        Both(2,3,length/2);
        Both(3,4,384);
        Both(5,1,384);
        Both(1,6,384);
        Both(7,3,384);
        Both(3,8,384);
        var graph = BoulevardGraph.FromDirected(
            [(-1,0),(0,0),(1,0),(2,0),(3,0),(0,-1),(0,1),(2,-1),(2,1)], edges.ToArray(),
            Enumerable.Range(0,9).Select(i => (i,i)).ToArray(),9,0,10);
        var settings = new TrafficSettings { WorkplaceAttendancePercent = 100, WorkCarModePercent = 100,
            WorkOccupantsPerVehicle = 1, ShoppingCarModePercent = 100, ShoppingOccupantsPerVehicle = 1 };
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Clear(settings.Shopping);
        settings.ToWork[12] = settings.FromWork[72] = settings.Shopping[36] = 1;
        var sites = Enumerable.Repeat(new TrafficParcel(0,0,1,1,100,100,0),9).ToArray();
        var free = WorkAccess.Calculate(graph,sites,settings);
        var routes = new AccessRoutes(graph,default);
        var trips = Enumerable.Range(0,9).Select(_ => Array.Empty<(int,double)>()).ToArray();
        trips[origin] = [(destination,cars)];
        trips[5] = [(6,cars)];
        trips[7] = [(8,cars)];
        var retail = new RetailPlan(trips,[],[],[],[],[]);
        var demand = routes.Aggregate(free,settings,default,free.Limited with { Workplaces = trips },retail);
        return CongestionEstimate.PriceFrozen(free,routes,demand,default,storage,policy);
    }

    [Fact]
    public void Waits()
    {
        Assert.Equal(7.5, SignalTiming.RedSeconds(60,.5), 8);
        Assert.Equal(0, SignalTiming.RedSeconds(60,1));
        Assert.Equal(1, SignalTiming.Overlap(55,55,60,60,.4,.4), 8);
        Assert.Equal(.5, SignalTiming.Overlap(55,55,60,60,.4,.2), 8);
        Assert.Equal(0, SignalTiming.Overlap(55,55,60,150,.4,.4));
        Assert.Equal(0, SignalTiming.Benefit(1,0,0));
    }

    [Fact]
    public void GreenWave()
    {
        foreach (bool storage in new[] { false, true })
        {
            var raw = Price(SignalPolicy.NoStops,storage);
            var independent = Price(SignalPolicy.Independent,storage);
            var wave = Price(SignalPolicy.Coordinated,storage);
            var first = wave.Resources[wave.Through(0)];
            var next = wave.Resources[wave.Through(4)];
            var control = independent.Resources[wave.Through(4)];
            Assert.Equal(0, raw.Resources[wave.Through(4)].Delay.Out, 6);
            Assert.Equal(SignalTiming.RedSeconds(60,26d/60), first.Delay.Out, 6);
            Assert.Equal(0,first.GreenSaving.Out);
            Assert.True(next.Delay.Out > 0 && next.Delay.Out < control.Delay.Out);
            Assert.Equal(control.Delay.Out, next.Delay.Out + next.GreenSaving.Out, 6);
            Assert.Equal(next.Delay.Out, wave.Resources[wave.Through(3)].Delay.Back, 6);
            Assert.Equal(next.Delay.Out, next.ShoppingDelay.Out, 6);
            Assert.Equal(next.Delay.Out, wave.Resources[wave.Through(3)].ShoppingDelay.Back, 6);
            Assert.Equal(0, wave.Resources[wave.Through(2)].Delay.Out);
            Assert.Equal(control.ServicePerHour, next.ServicePerHour, 6);
            Assert.Equal(control.MeteredPerHour, next.MeteredPerHour, 6);
            var shortBlock = Price(SignalPolicy.Coordinated,storage,length:384);
            Assert.True(shortBlock.Resources[wave.Through(4)].Delay.Out > next.Delay.Out);
            var local = Price(SignalPolicy.Coordinated,storage,origin:2);
            Assert.Equal(control.Delay.Out, local.Resources[wave.Through(4)].Delay.Out, 6);
            var turn = Price(SignalPolicy.Coordinated,storage,destination:7);
            Assert.True(turn.Resources[wave.Left(4)].RedWait.Out > 0);
            Assert.Equal(0,turn.Resources[wave.Left(4)].GreenSaving.Out);
        }
    }

    [Fact]
    public void Queues()
    {
        foreach (bool storage in new[] { false, true })
        {
            var light = Price(SignalPolicy.Coordinated,storage);
            var busy = Price(SignalPolicy.Coordinated,storage,180);
            var stopped = Price(SignalPolicy.Coordinated,storage,520);
            var baseline = Price(SignalPolicy.NoStops,storage,520);
            int next = light.Through(4), first = light.Through(0);
            Assert.True(busy.Resources[next].GreenSaving.Out < light.Resources[next].GreenSaving.Out);
            Assert.Equal(0,stopped.Resources[next].GreenSaving.Out,6);
            Assert.Equal(baseline.Resources[first].Delay.Out, stopped.Resources[first].Delay.Out,6);
            Assert.Equal(baseline.Resources[0].Delay.Out, stopped.Resources[0].Delay.Out,6);
            Assert.Equal(baseline.Outstanding, stopped.Outstanding,6);
            Assert.Equal(baseline.Spillback, stopped.Spillback);
        }
    }

    [TrafficBenchmark(historical:true)]
    public void SavedLayouts()
    {
        string data = Path.Combine(TrafficStudy.ProjectRoot, "data");
        using var maps = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "maps.json")));
        var library = ProjectStore.Load(data).Session.Library;
        Directory.CreateDirectory(TrafficStudy.Folder);
        var json = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true };
        foreach (var map in maps.RootElement.GetProperty("maps").EnumerateArray())
        {
            string id = map.GetProperty("id").GetString()!;
            var folder = Path.Combine(data,"maps",id);
            var (city, _, warnings) = ProjectStore.ReadOpenCity(folder,library);
            var cityHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"city.json"))));
            var timer = Stopwatch.StartNew();
            var turn = new TurnSnapshot(city,library).Calculate(networkMode:NetworkMode.None,evolve:true);
            var plan = turn.Plan;
            var free = plan.Congestion!.Free;
            var routes = plan.Congestion.Routes;
            var jobs = plan.Limited;
            var demand = routes.Aggregate(free,free.Settings,default,jobs,plan.Shops);
            double preparationMs = timer.Elapsed.TotalMilliseconds;
            var demandHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { demand, free.Settings },json)));
            foreach (bool storage in new[] { false, true })
            {
                var estimates = new CongestionEstimate[3];
                var samples = new List<(double Ms,long Bytes)>[] { new(), new(), new() };
                for (int repeat = -1; repeat < 3; repeat++)
                for (int p = 0; p < 3; p++)
                {
                    int i = (p+repeat+3)%3;
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    timer.Restart();
                    estimates[i] = CongestionEstimate.PriceFrozen(free,routes,demand,default,storage,(SignalPolicy)i);
                    timer.Stop();
                    long bytes = GC.GetAllocatedBytesForCurrentThread()-start;
                    if (repeat >= 0) samples[i].Add((timer.Elapsed.TotalMilliseconds,bytes));
                }
                var times = estimates.Select(e => routes.Costs(free,e.Resources.Select(r => r.Delay).ToArray(),default)).ToArray();
                double[] workerOut = new double[3], workerBack = new double[3], above = new double[3];
                double workers = jobs.Assigned.Sum(), lost = 0, recovered = 0;
                foreach (var estimate in estimates)
                {
                    Assert.Equal(estimates[0].Outstanding, estimate.Outstanding, 6);
                    Assert.Equal(estimates[0].Spillback, estimate.Spillback);
                    for (int g = 0; g < routes.Gates; g++)
                    {
                        Assert.Equal(estimates[0].Resources[g].ServicePerHour, estimate.Resources[g].ServicePerHour, 6);
                        Assert.Equal(estimates[0].Resources[g].MeteredPerHour, estimate.Resources[g].MeteredPerHour, 6);
                    }
                }
                for (int h = 0; h < free.Workforce.Length; h++)
                {
                    for (int j = 0; j < free.Jobs.Length; j++)
                    {
                        if (free.Workforce[h] <= 0 || free.Jobs[j] <= 0 || !double.IsFinite(free.Cost(h,j).Total)) continue;
                        double Total(int i) => times[i].Out[h][j]+times[i].Back[h][j];
                        Assert.True(free.Cost(h,j).Total <= Total(0)+1e-6 && Total(0) <= Total(2)+1e-6 &&
                            Total(2) <= Total(1)+1e-6);
                        if (Total(0) <= Commute.Budget && Total(2) > Commute.Budget) lost += free.Jobs[j];
                        if (Total(1) > Commute.Budget && Total(2) <= Commute.Budget) recovered += free.Jobs[j];
                    }
                    foreach (var (j,w) in jobs.Workplaces[h])
                    for (int i = 0; i < 3; i++)
                    {
                        workerOut[i] += times[i].Out[h][j]*w;
                        workerBack[i] += times[i].Back[h][j]*w;
                        if (times[i].Out[h][j]+times[i].Back[h][j] > Commute.Budget) above[i] += w;
                    }
                }
                var results = estimates.Select((e,i) => new { policy = ((SignalPolicy)i).ToString(),
                    outward = workerOut[i]/workers, back = workerBack[i]/workers, above = above[i],
                    e.Outstanding, e.Spillback, e.Deferred, e.ResidualOffers, e.Periods,
                    ms = samples[i].Select(v => v.Ms), bytes = samples[i].Select(v => v.Bytes) });
                var report = new { name = map.GetProperty("name").GetString(), city.Year, cityHash, turn.Parameters, demandHash,
                    warnings, storage, preparationMs, workers, lost, recovered, results };
                File.WriteAllText(Path.Combine(TrafficStudy.Folder,$"signals-{id}-{storage}.json"),
                    JsonSerializer.Serialize(report,json));
            }
        }
    }
}
