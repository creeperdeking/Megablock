using Xunit;

namespace Megablock.Tests;

public class RoadFlowTests
{
    [Fact]
    public void A_standard_link_is_four_cells_and_the_sending_fixture_matches()
    {
        var speed = 50d / 3.6d;
        var cells = RoadFlow.Split(384d, speed, 3600d);
        Assert.Equal(4, cells.Length);
        Assert.All(cells, cell =>
        {
            Assert.Equal(96d, cell.Length, 6);
            Assert.Equal(26.88d, cell.Storage, 4);
            Assert.Equal(1d, cell.Capacity, 4);
        });

        var (dt, steps) = RoadFlow.ChooseStep(cells);
        Assert.Equal(5d, dt, 6);
        Assert.Equal(120, steps);
        Assert.Equal(600d, dt * steps, 6);

        var fixture = FlowCell.Create(100d, 10d, 0.5d, jamPerLane: 0.075d, wave: 5d);
        Assert.Equal(15d, fixture.Storage, 6);
        RoadFlow.SendingReceiving(fixture, 4d, 5d, out var send, out var receive);
        Assert.Equal(2d, send, 6);
        Assert.Equal(2.5d, receive, 6);
    }

    [Fact]
    public void An_empty_corridor_stays_empty_and_a_pulse_is_conserved()
    {
        var cells = RoadFlow.Split(800d, 50d / 3.6d, 3600d);
        var (dt, _) = RoadFlow.ChooseStep(cells);
        var empty = RoadFlow.RunCorridor(cells, dt, 30, _ => 0d);
        Assert.Equal(0d, empty.Exited, 9);
        Assert.Equal(0d, empty.Queue, 9);
        Assert.Equal(0d, empty.Conserved, 9);

        var pulse = RoadFlow.RunCorridor(cells, dt, 400, step => step == 0 ? 10d : 0d);
        Assert.Equal(10d, pulse.Injected, 6);
        Assert.Equal(10d, pulse.Conserved, 4);
        Assert.Equal(10d, pulse.Exited, 3);
        Assert.All(pulse.Stock, stock => Assert.InRange(stock, 0d, cells[0].Storage + 1e-6));
    }

    [Fact]
    public void A_bottleneck_stores_the_vehicles_it_cannot_discharge_and_then_clears()
    {
        var cells = RoadFlow.Split(800d, 50d / 3.6d, 3600d);
        var (dt, stepsPerBin) = RoadFlow.ChooseStep(cells);
        var warm = stepsPerBin * 4;
        var cut = stepsPerBin;
        var recover = stepsPerBin * 8;
        var total = warm + cut + recover;
        var offer = 1200d / 3600d * dt;
        var held = 600d / 3600d * dt;
        var trace = RoadFlow.RunCorridor(
            cells,
            dt,
            total,
            step => step < warm + cut ? offer : 0d,
            step => step >= warm && step < warm + cut ? held : double.PositiveInfinity);

        var discharged = 0d;
        var injected = 0d;
        var exited = 0d;
        for (var step = 0; step < warm; step++)
        {
            injected += offer;
            exited += trace.Sent[step];
        }

        var atCut = injected - exited;
        for (var step = warm; step < warm + cut; step++)
        {
            injected += offer;
            exited += trace.Sent[step];
            discharged += trace.Sent[step];
        }

        Assert.Equal(100d, discharged, 2);
        Assert.Equal(100d, injected - exited - atCut, 2);
        Assert.Equal(trace.Injected, trace.Conserved, 3);
        Assert.Equal(0d, trace.Queue + trace.Stock.Sum(), 2);
        Assert.All(trace.Stock, stock => Assert.True(stock <= cells[0].Storage + 1e-6));
    }

    [Fact]
    public void A_full_receiver_keeps_its_stock_and_a_short_cell_shrinks_the_step()
    {
        var cell = FlowCell.Create(100d, 10d, 1d);
        RoadFlow.SendingReceiving(cell, cell.Storage, 5d, out _, out var receive);
        Assert.Equal(0d, receive, 9);

        var cells = RoadFlow.Split(400d, 10d, 3600d);
        var (dt, steps) = RoadFlow.ChooseStep(cells);
        var jammed = RoadFlow.RunCorridor(cells, dt, steps, _ => 50d);
        Assert.True(jammed.Queue > 1d);
        for (var index = 0; index < jammed.Stock.Length; index++)
            Assert.True(jammed.Stock[index] <= cells[index].Storage + 1e-6);
        Assert.All(jammed.Density[^1], density => Assert.True(density <= cells[0].JamDensity + 1e-6));

        var fast = RoadFlow.Split(20d, 30d, 3600d);
        var (fastDt, fastSteps) = RoadFlow.ChooseStep(fast);
        Assert.True(fastDt < 5d);
        Assert.Equal(600d, fastDt * fastSteps, 6);

        var east = RoadFlow.RunCorridor(cells, dt, 40, step => step == 0 ? 5d : 0d);
        var west = RoadFlow.RunCorridor(cells, dt, 40, _ => 0d);
        Assert.Equal(0d, west.Exited, 9);
        Assert.True(east.Conserved > 0d);
    }

    [Fact]
    public void Receiver_and_signal_budgets_scale_competing_requests()
    {
        var merge = new[] { 3d, 3d };
        DynamicDay.ScaleShares(merge, 4d);
        Assert.Equal(2d, merge[0], 9);
        Assert.Equal(2d, merge[1], 9);

        var fitted = new[] { 1d, 1d };
        DynamicDay.ScaleShares(fitted, 4d);
        Assert.Equal(1d, fitted[0], 9);

        Assert.Equal(2d, DynamicDay.ThroughBudget(0.40d, 5d), 9);
        Assert.Equal(0.5d, DynamicDay.LeftBudget(0.20d, 5d), 9);
    }
}
