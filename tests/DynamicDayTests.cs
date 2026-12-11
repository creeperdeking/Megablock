using Xunit;

namespace Megablock.Tests;

public class DynamicDayTests
{
    [Fact]
    public void Compiled_routes_match_link_flows_and_a_diamond_splits_by_path_count()
    {
        var settings = Open();
        var corridor = Solve(Line(), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        var plan = TrafficDemand.CompileRoutes(corridor, settings);
        Assert.Equal(100d, Assert.Single(plan.Tours).Daily, 6);
        AssertLinkParity(corridor, plan);

        var even = Solve(Diamond(equal: true), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        var evenPlan = TrafficDemand.CompileRoutes(even, settings);
        AssertLinkParity(even, evenPlan);
        Assert.Equal(50d, FlowFrom(even, evenPlan, 0, 1), 3);
        Assert.Equal(50d, FlowFrom(even, evenPlan, 0, 2), 3);

        var skewed = Solve(Diamond(equal: false), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        var skewedPlan = TrafficDemand.CompileRoutes(skewed, settings);
        AssertLinkParity(skewed, skewedPlan);
        Assert.Equal(75d, FlowInto(skewed, skewedPlan, 1), 3);
        Assert.Equal(25d, FlowInto(skewed, skewedPlan, 2), 3);
    }

    [Fact]
    public void Oversaturated_static_saturation_stays_infinite_while_green_stays_finite()
    {
        var junction = Assert.Single(IntersectionModel.Build(Plus()));
        double Volume(Movement movement) =>
            On(junction, movement, 0d, TurnKind.Through, 2880d)
            + On(junction, movement, -Math.PI / 2d, TurnKind.Through, 1440d);
        var timing = IntersectionModel.Evaluate(junction, Volume);
        Assert.True(double.IsPositiveInfinity(timing.Saturation));
        var service = IntersectionModel.PhysicalService(junction, Volume);
        var east = service.Single(approach => Math.Abs(Heading(junction, approach.IncomingLink)) < 0.05);
        var north = service.Single(approach => Math.Abs(Heading(junction, approach.IncomingLink) - (-Math.PI / 2d)) < 0.05);
        Assert.Equal(0.631111d, east.ThroughGreen, 4);
        Assert.Equal(0.315556d, north.ThroughGreen, 4);
        Assert.Equal(2272d, 3600d * east.ThroughGreen, 1);
        Assert.Equal(1136d, 3600d * north.ThroughGreen, 1);
        Assert.False(east.Infeasible);

        var alone = IntersectionModel.PhysicalService(junction, movement => On(junction, movement, 0d, TurnKind.Through, 1800d));
        var both = IntersectionModel.PhysicalService(junction, movement =>
            On(junction, movement, 0d, TurnKind.Through, 1800d)
            + On(junction, movement, Math.PI, TurnKind.Through, 1800d));
        Assert.Equal(Through(junction, alone, 0d), Through(junction, both, 0d), 5);
        Assert.Equal(Through(junction, alone, 0d), Through(junction, both, Math.PI), 5);
    }

    [Fact]
    public void Fallback_counts_each_approach_group_once_across_shared_movements()
    {
        var junction = Assert.Single(IntersectionModel.Build(Plus()));
        var incoming = junction.Approaches.Single(a => Math.Abs(a.Heading) < 0.05d).IncomingLink;
        double Scheduled(Movement movement) => On(junction, movement, -Math.PI / 2d, TurnKind.Through, 900d);
        var expected = IntersectionModel.PhysicalService(junction, movement => Scheduled(movement)
            + On(junction, movement, 0d, TurnKind.Left, 300d)
            + On(junction, movement, 0d, TurnKind.Through, 1200d));
        var actual = IntersectionModel.PhysicalService(junction, Scheduled,
            link => link == incoming ? (300d, 1200d) : (0d, 0d));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void An_uncongested_round_trip_comes_home_and_an_early_return_waits()
    {
        var settings = Open();
        Pin(settings.ToWork, 0);
        Pin(settings.FromWork, 12);
        var demand = Solve(Line(), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        Assert.Empty(demand.Junctions);
        var report = DynamicDay.Run(demand, settings);
        AssertFinished(report, 100d);
        Assert.Equal(100d, report.HomeArrivals, 2);
        Assert.Equal(0d, report.Parked, 2);
        Assert.Equal(0d, report.HomeByBin[0], 2);
        Assert.True(report.HomeByBin[12] > 50d);

        Pin(settings.ToWork, 12);
        Pin(settings.FromWork, 0);
        var early = DynamicDay.Run(Solve(Line(), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings), settings);
        AssertFinished(early, 100d);
        Assert.Equal(0d, early.HomeByBin.Take(12).Sum(), 2);
        Assert.Equal(100d, early.HomeArrivals, 2);
        Assert.Equal(report.StepsPerBin * 2L, report.TourVisits);
    }

    [Fact]
    public void Same_day_work_departures_share_a_return_and_idle_bins_are_not_scanned()
    {
        var settings = Open();
        Array.Clear(settings.ToWork);
        settings.ToWork[0] = 40;
        settings.ToWork[1] = 60;
        Array.Clear(settings.FromWork);
        settings.FromWork[8] = 100;
        var demand = Solve(Line(), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        var report = DynamicDay.Run(demand, settings);
        AssertFinished(report, 100d);
        Assert.Equal(100d, report.HomeArrivals, 2);
        Assert.Equal(0d, report.Parked, 2);
        Assert.Equal(report.StepsPerBin * 3L, report.TourVisits);
    }

    [Fact]
    public void Reported_progress_covers_every_step()
    {
        var settings = Open();
        Pin(settings.ToWork, 0);
        Pin(settings.FromWork, 6);
        var demand = Solve(Line(), new[] { Parcel(0, 20, 0), Parcel(1, 0, 20) }, settings);
        var progress = new DynamicProgress();
        var report = DynamicDay.Run(demand, settings, progress: progress);
        Assert.False(report.Failed);
        Assert.Equal(TrafficSettings.Steps * report.StepsPerBin, progress.TotalSteps);
        Assert.Equal(progress.TotalSteps, progress.Completed);
        Assert.Equal(report.StepsPerBin, progress.StepsPerBin);
        Assert.Equal(0, progress.WarmupBins);
    }

    [Fact]
    public void Shopping_uses_the_shifted_profile_and_midnight_keeps_the_cohort()
    {
        var settings = Open();
        settings.ShoppingVisitsPercent = 100;
        settings.ShoppingCarModePercent = 100;
        settings.ShoppingOccupantsPerVehicle = 1;
        settings.ShoppingReturnDelayHours = 1;
        Pin(settings.Shopping, 0);
        var parcels = new[]
        {
            new TrafficParcel(0, 0, 1, 1, 100, 0, 0),
            new TrafficParcel(1, 0, 1, 1, 0, 0, 100),
        };
        var cold = DynamicDay.Run(Solve(Line(), parcels, settings), settings);
        AssertFinished(cold, 100d);
        Assert.Equal(0d, cold.HomeByBin.Take(6).Sum(), 2);
        Assert.True(cold.HomeByBin[6] > 50d);

        settings.ShoppingReturnDelayHours = 0;
        Pin(settings.Shopping, 6);
        var late = DynamicDay.Run(Solve(Line(), parcels, settings), settings);
        AssertFinished(late, 100d);
        Assert.Equal(0d, late.HomeByBin.Take(6).Sum(), 2);
        Assert.True(late.HomeByBin[6] + late.HomeByBin[7] > 90d);

        settings.ShoppingReturnDelayHours = 1;
        Pin(settings.Shopping, 141);
        var wrapped = DynamicDay.Run(Solve(Line(), parcels, settings), settings);
        Assert.Equal(100d, wrapped.Scheduled, 2);
        Assert.Equal(0d, wrapped.HomeArrivals, 2);
        Assert.Equal(100d, wrapped.Parked, 2);
        Assert.Equal(100d, wrapped.PriorDayRequests, 2);
        Assert.Equal(wrapped.ReturnRequests, wrapped.ReturnReleased + wrapped.ReturnDue + wrapped.PriorDayRequests, 2);

        var warmed = DynamicDay.Run(Solve(Line(), parcels, settings), settings, warmupDays: 1);
        Assert.True(warmed.WarmStarted);
        Assert.Equal(200d, warmed.Scheduled, 2);
        Assert.Equal(100d, warmed.HomeArrivals, 2);
        Assert.Equal(100d, warmed.Parked, 2);
        Assert.True(warmed.HomeByBin[3] > 50d);
        Assert.Equal(warmed.Scheduled, warmed.Active, 2);
    }

    [Fact]
    public void A_blocked_branch_keeps_its_queue_and_a_residual_signal_still_clears()
    {
        var settings = Open();
        Pin(settings.ToWork, 0);
        Pin(settings.FromWork, 30);
        var blocked = Solve(Diamond(equal: true, blockFirst: true), new[] { Parcel(0, 100, 0), Parcel(1, 0, 100) }, settings);
        var held = DynamicDay.Run(blocked, settings);
        Assert.False(held.Failed, held.Failure);
        Assert.Equal(100d, held.Scheduled, 2);
        Assert.Equal(held.Scheduled, held.Active, 2);
        Assert.Equal(50d, held.HomeArrivals, 2);
        Assert.Equal(50d, held.Queued, 2);
        Assert.Equal(50d, Discharge(blocked, held, 0, 2), 2);
        Assert.Equal(0d, Discharge(blocked, held, 0, 1), 2);

        Pin(settings.FromWork, 40);
        var crossing = Solve(Plus(), new[] { Parcel(0, 400, 0), new TrafficParcel(1, -1, 1, 1, 0, 400, 0) }, settings);
        var residual = DynamicDay.Run(crossing, settings);
        Assert.False(residual.Failed, residual.Failure);
        Assert.Equal(residual.Scheduled, residual.Active, 1);
        Assert.True(residual.FallbackSteps > 0);
        var approach = Link(crossing.Graph, 0, 1);
        Assert.True(residual.DischargeRate(approach, 1) > 1d);
    }

    [Fact]
    public void Local_and_disconnected_blocks_do_not_load_the_roads()
    {
        var settings = Open();
        var alone = Solve(
            BoulevardGraph.FromDirected(new[] { (0d, 0d) }, Array.Empty<(int, int, double, double, double)>(), new[] { (0, 0) }, 1, 10, 30),
            new[] { new TrafficParcel(0, 0, 1, 1, 80, 80, 0) },
            settings);
        Assert.Empty(TrafficDemand.CompileRoutes(alone, settings).Tours);
        var quiet = DynamicDay.Run(alone, settings);
        Assert.Equal(0d, quiet.Scheduled, 9);
        Assert.Equal(0d, quiet.Active, 9);

        var apart = Solve(
            BoulevardGraph.FromDirected(new[] { (0d, 0d), (5d, 0d) }, Array.Empty<(int, int, double, double, double)>(), new[] { (0, 0), (1, 1) }, 2, 10, 30),
            new[] { Parcel(0, 50, 0), Parcel(1, 0, 50) },
            settings);
        Assert.True(apart.Blocks[0].UnmatchedWorkers > 0d);
        Assert.Empty(TrafficDemand.CompileRoutes(apart, settings).Tours);
    }

    [Fact]
    public void Five_by_five_cold_day_benchmark()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var parcels = new TrafficParcel[25];
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 5; x++)
            {
                var homes = (x + y) % 2 == 0 ? 400d : 0d;
                var jobs = (x + y) % 2 == 1 ? 400d : 0d;
                var shops = x == 2 && y == 2 ? 2000d : 0d;
                parcels[y * 5 + x] = new TrafficParcel(x * 256, y * 256, 256, 256, homes, jobs, shops);
            }
        }

        var settings = new TrafficSettings();
        var demand = TrafficDemand.Solve(BoulevardGraph.FromParcels(parcels, settings), parcels, settings);
        var report = DynamicDay.Run(demand, settings);
        var note = $"cells {report.CellCount}, links {demand.Graph.Links.Length}, dt {report.StepSeconds:0.00}s, steps/bin {report.StepsPerBin}, setup {report.SetupSeconds:0.00}s, run {report.ElapsedSeconds:0.00}s, schedule {report.ScheduleSeconds:0.00}s, release {report.ReleaseSeconds:0.00}s, physics {report.PhysicsSeconds:0.00}s, visits {report.TourVisits}, peakRoad {report.PeakRoadPackets}, peakQueue {report.PeakQueuePackets}, peakParked {report.PeakParkedEntries}, scheduled {report.Scheduled:0}, active {report.Active:0}, home {report.HomeArrivals:0}, parked {report.Parked:0}";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-5x5.txt"), note);
        Assert.Equal(report.Scheduled, report.Active, 6);
        Assert.True(report.ElapsedSeconds < 90d, note);
    }

    [Fact]
    public void Saved_city_day_benchmark()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data"));
        var loaded = ProjectStore.Load(data);
        var city = loaded.Session.City;
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        var trace = Path.Combine(Path.GetTempPath(), "megablock-day-trace.txt");
        if (File.Exists(trace))
            File.Delete(trace);
        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
        var report = DynamicDay.Run(demand, city.Traffic);
        var allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
        var gap = Math.Abs(report.Scheduled - report.Active);
        var note = $"blocks {demand.Blocks.Length} links {demand.Graph.Links.Length} cells {report.CellCount} tours {TrafficDemand.CompileRoutes(demand, city.Traffic).Tours.Length} setup {report.SetupSeconds:0.00}s run {report.ElapsedSeconds:0.00}s schedule {report.ScheduleSeconds:0.00}s release {report.ReleaseSeconds:0.00}s physics {report.PhysicsSeconds:0.00}s visits {report.TourVisits} peakRoad {report.PeakRoadPackets} peakQueue {report.PeakQueuePackets} peakParked {report.PeakParkedEntries} scheduled {report.Scheduled:0.0} active {report.Active:0.0} gap {gap:0.000} alloc {allocated}";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-city-day.txt"), note);
        Assert.False(report.Failed, report.Failure);
        Assert.True(gap <= 1e-2 + 1e-6 * Math.Abs(report.Scheduled), note);
    }

    [Fact]
    public void Saved_city_commodity_prefix()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data"));
        var loaded = ProjectStore.Load(data);
        var city = loaded.Session.City;
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        var routes = System.Diagnostics.Stopwatch.StartNew();
        var plan = TrafficDemand.CompileRoutes(demand, city.Traffic);
        routes.Stop();
        var commodities = System.Diagnostics.Stopwatch.StartNew();
        var commodity = RouteCommodity.Compile(demand.Graph, plan);
        commodities.Stop();
        var daily = 0d;
        foreach (var tour in plan.Tours)
            daily += tour.Daily;
        var probe = DynamicDay.Run(demand, city.Traffic, stepCount: 1);
        var bins = new BinSample[2];
        for (var index = 0; index < bins.Length; index++)
            bins[index] = new BinSample();
        void Take(int bin, int cell, int link, int tour, int leg, int next, int cohort, double amount)
        {
            if (amount <= 0d || cell < 0 || bin < 30 || bin > 31)
                return;
            var sample = bins[bin - 30];
            sample.Packets++;
            var route = plan.Tours[tour];
            var destination = leg == 0 ? route.Activity : route.Home;
            var purpose = route.Work ? 1 : 0;
            sample.Dest.Add(((long)cell << 32) | (uint)destination);
            sample.Commit.Add(((long)cell << 40) | ((long)destination << 24) | ((long)purpose << 22) | ((long)leg << 20) | (uint)(next + 1));
            var cls = commodity.ClassOf(tour, leg, link, next);
            sample.Class.Add(((long)cell << 32) | (uint)cls);
            sample.Cohort.Add(((long)cell << 42) | ((long)(uint)cls << 21) | (uint)(cohort + 1));
            sample.PerCell[cell] = sample.PerCell.GetValueOrDefault(cell) + 1;
        }

        var report = DynamicDay.Run(demand, city.Traffic, stepCount: 32 * probe.StepsPerBin, observe: Take);
        static int Percentile(BinSample sample, double p)
        {
            var ranked = sample.PerCell.Values.OrderBy(static value => value).ToArray();
            return ranked.Length == 0 ? 0 : ranked[Math.Clamp((int)(p * (ranked.Length - 1)), 0, ranked.Length - 1)];
        }

        static string Line(string name, BinSample sample) =>
            $"{name} packets {sample.Packets} cellDest {sample.Dest.Count} cellCommit {sample.Commit.Count} cellClass {sample.Class.Count} cellClassCohort {sample.Cohort.Count} classRatio {(sample.Class.Count == 0 ? 0 : sample.Packets / (double)sample.Class.Count):0.00} p50 {Percentile(sample, 0.50)} p95 {Percentile(sample, 0.95)} maxCell {Percentile(sample, 1)}";
        var revision = "unknown";
        try
        {
            var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "rev-parse --short HEAD")
            {
                WorkingDirectory = Path.GetFullPath(Path.Combine(data, "..")),
                RedirectStandardOutput = true,
                UseShellExecute = false,
            });
            if (git != null)
            {
                revision = git.StandardOutput.ReadToEnd().Trim();
                git.WaitForExit(5000);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            revision = "unknown";
        }

        var note = $"rev {revision} tours {plan.Tours.Length} unserviceableVehicles {plan.Unserviceable:0.0} loadedVehicles {daily:0.0} continuations {commodity.Continuations} classes {commodity.Classes} maxClassesOnLink {commodity.MaxClassesOnALink} cyclicTours {commodity.CyclicTours} acyclic {commodity.Acyclic} splitError {commodity.MaxSplitError:0.000e0} routeCompile {routes.Elapsed.TotalSeconds:0.00}s commodityCompile {commodities.Elapsed.TotalSeconds:0.00}s prefix {report.ElapsedSeconds:0.00}s | {Line("bin30", bins[0])} | {Line("bin31", bins[1])}";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-commodity.txt"), note);
        Assert.True(commodity.Classes > 0, note);
        Assert.False(report.Failed, report.Failure);
    }

    [Fact]
    public void Saved_city_step_probe()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            return;
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data"));
        var loaded = ProjectStore.Load(data);
        var city = loaded.Session.City;
        var compile = System.Diagnostics.Stopwatch.StartNew();
        var demand = TrafficDemand.Compile(city, loaded.Session.Library);
        compile.Stop();
        var routes = System.Diagnostics.Stopwatch.StartNew();
        var plan = TrafficDemand.CompileRoutes(demand, city.Traffic);
        routes.Stop();
        var night = DynamicDay.Run(demand, city.Traffic, stepCount: 120, firstStep: 0);
        var peak = DynamicDay.Run(demand, city.Traffic, stepCount: 120, firstStep: 7 * 6 * night.StepsPerBin);
        var evening = DynamicDay.Run(demand, city.Traffic, stepCount: 120, firstStep: 17 * 6 * night.StepsPerBin);
        var note = $"blocks {demand.Blocks.Length} links {demand.Graph.Links.Length} junctions {demand.Junctions.Length} cells {night.CellCount} dt {night.StepSeconds:0.00} steps/bin {night.StepsPerBin} tours {plan.Tours.Length} unserviceable {plan.Unserviceable:0} compile {compile.Elapsed.TotalSeconds:0.00}s routes {routes.Elapsed.TotalSeconds:0.00}s nightBin {night.ElapsedSeconds:0.00}s peakBin {peak.ElapsedSeconds:0.00}s eveningBin {evening.ElapsedSeconds:0.00}s";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "megablock-city-probe.txt"), note);
        Assert.True(night.CellCount >= 0, note);
    }

    [Fact]
    public void Repeating_a_run_matches_and_zero_demand_stays_empty()
    {
        var settings = Open();
        Pin(settings.ToWork, 0);
        Pin(settings.FromWork, 6);
        var demand = Solve(Line(), new[] { Parcel(0, 40, 0), Parcel(1, 0, 40) }, settings);
        var first = DynamicDay.Run(demand, settings);
        var second = DynamicDay.Run(demand, settings);
        Assert.Equal(first.HomeArrivals, second.HomeArrivals, 9);
        Assert.Equal(first.Discharge, second.Discharge);

        var empty = Solve(Line(), new[] { Parcel(0, 0, 0), Parcel(1, 0, 0) }, settings);
        var none = DynamicDay.Run(empty, settings);
        Assert.Equal(0d, none.Scheduled, 9);
        Assert.Equal(0d, none.Road, 9);
        Assert.False(none.Failed);
    }

    private sealed class BinSample
    {
        public int Packets;
        public readonly HashSet<long> Dest = new();
        public readonly HashSet<long> Commit = new();
        public readonly HashSet<long> Class = new();
        public readonly HashSet<long> Cohort = new();
        public readonly Dictionary<int, int> PerCell = new();
    }

    private static void AssertFinished(DynamicReport report, double vehicles)
    {
        Assert.False(report.Failed, report.Failure);
        Assert.Equal(vehicles, report.Scheduled, 2);
        Assert.Equal(report.Scheduled, report.Active, 2);
        Assert.Equal(report.ReturnRequests, report.ReturnReleased + report.ReturnDue + report.PriorDayRequests, 2);
        for (var link = 0; link < report.LinkCount; link++)
        {
            for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            {
                var occupancy = report.EndOccupancy(link, bin);
                if (!double.IsNaN(occupancy))
                    Assert.True(occupancy <= 1.001d, $"link {link} bin {bin} occupancy {occupancy}");
            }
        }
    }

    private static void AssertLinkParity(TrafficDemandResult demand, RoutePlan plan)
    {
        for (var link = 0; link < demand.Volumes.Length; link++)
        {
            Assert.Equal(demand.Volumes[link].WorkOut, plan.WorkOut[link], 3);
            Assert.Equal(demand.Volumes[link].WorkBack, plan.WorkBack[link], 3);
            Assert.Equal(demand.Volumes[link].ShopOut, plan.ShopOut[link], 3);
            Assert.Equal(demand.Volumes[link].ShopBack, plan.ShopBack[link], 3);
        }
    }

    private static double FlowFrom(TrafficDemandResult demand, RoutePlan plan, int from, int to)
    {
        var total = 0d;
        for (var link = 0; link < demand.Graph.Links.Length; link++)
        {
            if (demand.Graph.Links[link].From == from && demand.Graph.Links[link].To == to)
                total += plan.WorkOut[link];
        }

        return total;
    }

    private static double FlowInto(TrafficDemandResult demand, RoutePlan plan, int node)
    {
        var total = 0d;
        for (var link = 0; link < demand.Graph.Links.Length; link++)
        {
            if (demand.Graph.Links[link].To == node)
                total += plan.WorkOut[link];
        }

        return total;
    }

    private static double Discharge(TrafficDemandResult demand, DynamicReport report, int from, int to)
    {
        var link = Link(demand.Graph, from, to);
        var total = 0d;
        for (var bin = 0; bin < TrafficSettings.Steps; bin++)
            total += report.Discharge[link * TrafficSettings.Steps + bin];
        return total;
    }

    private static int Link(BoulevardGraph graph, int from, int to)
    {
        for (var index = 0; index < graph.Links.Length; index++)
        {
            if (graph.Links[index].From == from && graph.Links[index].To == to)
                return index;
        }

        throw new InvalidOperationException($"No link {from}->{to}");
    }

    private static void Pin(double[] steps, int bin)
    {
        Array.Clear(steps, 0, steps.Length);
        steps[bin] = 100d;
    }

    private static TrafficSettings Open() => new()
    {
        EmployedResidentPercent = 100,
        WorkplaceAttendancePercent = 100,
        ShoppingVisitsPercent = 0,
        WorkCarModePercent = 100,
        ShoppingCarModePercent = 100,
        WorkOccupantsPerVehicle = 1,
        ShoppingOccupantsPerVehicle = 1,
        TauWorkSeconds = 100000,
        TauShopSeconds = 100000,
    };

    private static TrafficParcel Parcel(int x, double population, double jobs, double shops = 0) =>
        new(x, 0, 1, 1, population, jobs, shops);

    private static TrafficDemandResult Solve(BoulevardGraph graph, TrafficParcel[] parcels, TrafficSettings settings) =>
        TrafficDemand.Solve(graph, parcels, settings);

    private static BoulevardGraph Line() => BoulevardGraph.FromDirected(
        new[] { (0d, 0d), (1d, 0d) },
        new[] { (0, 1, 200d, 20d, 3600d), (1, 0, 200d, 20d, 3600d) },
        new[] { (0, 0), (1, 1) },
        2,
        10,
        30);

    private static BoulevardGraph Diamond(bool equal, bool blockFirst = false)
    {
        var edges = new List<(int, int, double, double, double)>();
        void Add(int from, int to, double capacity) 
        {
            edges.Add((from, to, 200d, 20d, capacity));
            edges.Add((to, from, 200d, 20d, 3600d));
        }

        if (equal)
        {
            Add(0, 1, blockFirst ? 0d : 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }
        else
        {
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(0, 1, 3600d);
            Add(1, 3, 3600d);
            Add(0, 2, 3600d);
            Add(2, 3, 3600d);
        }

        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, -1d), (1d, 1d), (2d, 0d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2,
            10,
            30);
    }

    private static BoulevardGraph Plus()
    {
        var edges = new List<(int, int, double, double, double)>();
        void Both(int from, int to)
        {
            edges.Add((from, to, 100d, 10d, 1600d));
            edges.Add((to, from, 100d, 10d, 1600d));
        }

        Both(0, 1);
        Both(1, 2);
        Both(1, 3);
        Both(1, 4);
        return BoulevardGraph.FromDirected(
            new[] { (0d, 0d), (1d, 0d), (2d, 0d), (1d, -1d), (1d, 1d) },
            edges.ToArray(),
            new[] { (0, 0), (1, 3) },
            2,
            10,
            30);
    }

    private static double On(Junction junction, Movement movement, double heading, TurnKind kind, double vehicles)
    {
        foreach (var approach in junction.Approaches)
        {
            if (Math.Abs(Norm(approach.Heading) - Norm(heading)) > 0.05)
                continue;
            if (approach.Movements.Contains(movement) && movement.Kind == kind)
                return vehicles;
        }

        return 0d;
    }

    private static double Heading(Junction junction, int link)
    {
        foreach (var approach in junction.Approaches)
        {
            if (approach.IncomingLink == link)
                return Norm(approach.Heading);
        }

        return 99d;
    }

    private static double Through(Junction junction, IntersectionModel.ApproachService[] service, double heading) =>
        service.Single(approach => Math.Abs(Norm(Heading(junction, approach.IncomingLink)) - Norm(heading)) < 0.05).ThroughGreen;

    private static double Norm(double heading)
    {
        var turn = heading % (Math.PI * 2d);
        if (turn > Math.PI)
            turn -= Math.PI * 2d;
        if (turn <= -Math.PI)
            turn += Math.PI * 2d;
        return turn;
    }
}
