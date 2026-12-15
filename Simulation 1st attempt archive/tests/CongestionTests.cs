using Xunit;

namespace Megablock.Tests;

public class CongestionTests
{
    private static TrafficSettings Pulse()
    {
        var s = new TrafficSettings { EmployedResidentPercent = 100, WorkplaceAttendancePercent = 100,
            WorkCarModePercent = 100, WorkOccupantsPerVehicle = 1, ShoppingVisitsPercent = 0,
            ShoppingCarModePercent = 100, ShoppingOccupantsPerVehicle = 1 };
        Array.Clear(s.ToWork);
        Array.Clear(s.FromWork);
        Array.Clear(s.Shopping);
        Array.Fill(s.ToWork, 1, 0, 6);
        Array.Fill(s.Shopping, 1, 0, 6);
        Array.Fill(s.FromWork, 1, 72, 6);
        return s;
    }

    private static TrafficParcel Site(double workers, double jobs, double floor = 0) =>
        new(0,0,1,1,workers,jobs,floor);

    private static WorkAccess Pair(double cap, TrafficSettings? s = null)
    {
        var g = BoulevardGraph.FromDirected([(0,0),(1,0)], [(0,1,384,50/3.6,cap),(1,0,3900,1,20000)],
            [(0,0),(1,1),(2,0)], 3, 10, 90);
        return WorkAccess.Calculate(g, [Site(3600,0),Site(0,3600,100),Site(0,0)], s ?? Pulse());
    }

    [Fact]
    public void BudgetAndRelief()
    {
        var free = Pair(1800);
        var plan = free.EstimateCongestion();
        var c = plan.Plan.Congestion!;
        Assert.Equal(1800, plan.OutDelay, 6);
        Assert.True(c.Periods < TrafficSettings.Steps);
        Assert.True(plan.BackDelay < 1);
        Assert.Equal(3600, plan.OverBudgetWorkers, 6);
        Assert.Equal(0, plan.Plan.JobsFrom[0].InRange);
        Assert.Equal(0, plan.Plan.WorkersFor[1].InRange);
        Assert.Equal(3600, plan.Plan.Limited.Unmatched[0], 6);
        Assert.Equal(plan.Plan.Cost(0,1), plan.Plan.Cost(2,1)); // unassigned opportunity
        Assert.Equal(free.Cost(0,0), plan.Plan.Cost(0,0));
        Assert.Equal(0, c.Outstanding, 7);
        Assert.Equal(1800, c.Resources[0].MaxBacklog, 7);
        Assert.Equal(1, c.SpillbackRisks);
        var relief = Pair(2700).EstimateCongestion();
        Assert.Equal(600, relief.OutDelay, 6);
        Assert.Equal(3600, relief.Plan.Limited.Assigned[0], 6);
        Assert.Equal(3600, relief.Plan.WorkersFor[1].InRange);
        Assert.Equal(0, plan.Plan.Limited.Assigned[0]);
        Assert.Equal(3600, free.Limited.Assigned[0], 6);
        Assert.Equal(0, Pair(0).EstimateCongestion().Plan.JobsFrom[0].InRange);
    }

    [Fact]
    public void Metering()
    {
        static CongestionEstimate Chain(double upstream, double downstream)
        {
            var g = BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
                [(0,1,300,10,upstream),(1,2,300,10,downstream),(2,0,600,10,5000)], [(0,0),(1,2)], 2,0,10);
            return WorkAccess.Calculate(g, [Site(3600,0),Site(0,3600)], Pulse()).EstimateCongestion().Plan.Congestion!;
        }
        var c = Chain(1200,1800);
        Assert.Equal(3600, c.Resources[1].DesiredPerHour, 6);
        Assert.Equal(1200, c.Resources[1].MeteredPerHour, 6);
        Assert.Equal(0, c.Resources[1].MaxBacklog, 6);
        Assert.Equal(0, c.ResidualOffers, 6);
        Assert.Equal(0, c.Hotspot);
        Assert.True(Chain(1800,1800).Resources[0].Delay.Out < Chain(1200,2700).Resources[0].Delay.Out * .6);
        Assert.Equal(0, c.MaxServiceExcess);
    }

    [Fact]
    public void SharedSignal()
    {
        var (g, incoming, _, _) = TrafficFixtures.SignalArms();
        var plan = WorkAccess.Calculate(g, [Site(3000,0),Site(0,1500),Site(0,1500)], Pulse()).EstimateCongestion();
        var c = plan.Plan.Congestion!;
        int left = g.Links.Length + 2 * incoming;
        var a = c.Resources[left];
        var b = c.Resources[left+1];
        Assert.Equal(1500, a.DesiredPerHour, 6);
        Assert.Equal(1500, b.DesiredPerHour, 6);
        Assert.True(a.ServicePerHour/1800 + b.ServicePerHour/3600 <= 1);
        Assert.True(a.MaxBacklog > 0 && b.MaxBacklog > 0);
        Assert.True(c.Resources[incoming].PeakRatio < 1);
        Assert.True(plan.OutDelay > 100);
        Assert.Equal(0, c.MaxServiceExcess);
    }

    [Fact]
    public void SplitAndClosure()
    {
        foreach (bool closed in new[] { false, true })
        {
            var g = TrafficFixtures.Diamond(true, closed);
            var plan = WorkAccess.Calculate(g, [Site(4800,0),Site(0,4800)], Pulse()).EstimateCongestion();
            var c = plan.Plan.Congestion!;
            Assert.Equal(closed ? 0 : 2400, c.Resources[0].DesiredPerHour, 6);
            Assert.Equal(closed ? 4800 : 2400, c.Resources[4].DesiredPerHour, 6);
            Assert.Equal(2400, c.Resources[1].DesiredPerHour, 6);
            Assert.True(closed ? plan.OutDelay > 500 : plan.OutDelay < 2);
            Assert.True(plan.BackDelay < 2);
        }
    }

    [Fact]
    public void WeekdayProfiles()
    {
        // One bin at double capacity, followed by twice the green.
        // First half of arrivals wait 0..300 s, second half wait 300 s.
        Assert.Equal(225, CongestionEstimate.SignalWait([new(0, 200, 100), new(100, 0, 200)], 0), 7);
        var s = Pulse();
        double Delay() => Pair(3600, s).EstimateCongestion().OutDelay;
        double baseCost = Delay();
        s.ShoppingVisitsPercent = 50;
        Assert.True(Delay() > baseCost + 500);
        s.ShoppingVisitsPercent = 0;
        Array.Clear(s.ToWork);
        s.ToWork[0] = 100;
        Assert.True(Delay() > baseCost + 500);
        s.WorkCarModePercent = 0;
        Assert.Equal(0, Delay());
        s.WorkCarModePercent = 100;
        Array.Clear(s.ToWork);
        s.ToWork[^1] = 100;
        var late = Pair(3600, s).EstimateCongestion().Plan.Congestion!;
        Assert.Equal(3000, late.Outstanding, 6);
        Assert.True(late.Deferred > 0);
    }
}

// Isolate a single pricing pass for analytical checks of the turn solver.
internal static class PricingFixture
{
    internal sealed record Snapshot(WorkAccess Plan, double OutDelay, double BackDelay, double OverBudgetWorkers);

    internal static Snapshot EstimateCongestion(this WorkAccess free)
    {
        var routes = new AccessRoutes(free.Network, default);
        var pressure = CongestionEstimate.Price(free, routes, free.Limited, default);
        var (outward, homeward) = routes.Costs(free, pressure.Resources.Select(r => r.Delay).ToArray(), default);
        var plan = new WorkAccess(free.Parcels, free.Settings, outward, homeward, default, free.Network, pressure);
        double total = 0, outwardDelay = 0, returnDelay = 0, over = 0;
        for (int h = 0; h < free.Parcels.Length; h++)
        foreach (var (j,w) in free.Limited.Workplaces[h])
        {
            total += w;
            outwardDelay += w * (outward[h][j] - free.Outward[h][j]);
            returnDelay += w * (homeward[h][j] - free.Homeward[h][j]);
            if (plan.Cost(h,j).Total > Commute.Budget) over += w;
        }
        return new(plan, outwardDelay / total, returnDelay / total, over);
    }
}
