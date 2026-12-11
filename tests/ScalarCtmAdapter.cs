namespace Megablock.Tests;

/// <summary>
/// Scalar cell-transmission adapter used only to compare with the link-transmission model.
/// It calls the existing sending and receiving function and does not change production code.
/// </summary>
static class ScalarCtmAdapter
{
    public static CtmRun Run(FlowCell[] cells, double dt, int steps, double[] offer, double[] exitCap, int cut = -1, double[]? midCap = null)
    {
        var count = cells.Length;
        var stock = new double[count];
        var send = new double[count];
        var receive = new double[count];
        var move = new double[Math.Max(0, count - 1)];
        var exit = new double[steps + 1];
        var queueTrace = new double[steps + 1];
        var roadTrace = new double[steps + 1];
        var queue = 0d;
        var exited = 0d;
        var offered = 0d;
        var roadSeconds = 0d;
        var queueSeconds = 0d;
        for (var step = 0; step < steps; step++)
        {
            var arriving = step < offer.Length ? offer[step] : 0d;
            offered += arriving;
            queue += arriving;
            queueSeconds += queue * dt;
            var road = 0d;
            for (var cell = 0; cell < count; cell++)
                road += stock[cell];
            roadSeconds += road * dt;
            for (var cell = 0; cell < count; cell++)
                RoadFlow.SendingReceiving(cells[cell], stock[cell], dt, out send[cell], out receive[cell]);

            var enter = 0d;
            if (count > 0)
            {
                enter = Math.Min(queue, receive[0]);
                queue -= enter;
            }

            for (var cell = 0; cell < count - 1; cell++)
            {
                var flow = Math.Min(send[cell], receive[cell + 1]);
                if (cell + 1 == cut && midCap != null)
                    flow = Math.Min(flow, midCap[step]);
                move[cell] = flow;
            }

            var leave = count == 0 ? 0d : send[count - 1];
            if (step < exitCap.Length)
                leave = Math.Min(leave, exitCap[step]);
            if (count > 0)
            {
                var leaving = count == 1 ? leave : move[0];
                stock[0] = stock[0] + enter - leaving;
                for (var cell = 1; cell < count - 1; cell++)
                    stock[cell] = stock[cell] + move[cell - 1] - move[cell];
                if (count > 1)
                    stock[count - 1] = stock[count - 1] + move[count - 2] - leave;
            }

            exited += leave;
            exit[step + 1] = exited;
            queueTrace[step + 1] = queue;
            road = 0d;
            for (var cell = 0; cell < count; cell++)
                road += stock[cell];
            roadTrace[step + 1] = road;
        }

        return new CtmRun(exit, queueTrace, roadTrace, queue, exited, offered, roadSeconds, queueSeconds, (double[])stock.Clone());
    }

    public static FlowCell[] Cells(LinkDiagram link, int count)
    {
        var length = link.Length / count;
        var jamPerLane = link.JamDensity / RoadFlow.ThroughLanes;
        var cells = new FlowCell[count];
        for (var index = 0; index < count; index++)
            cells[index] = FlowCell.Create(length, link.FreeSpeed, link.Capacity, jamPerLane, link.WaveSpeed);
        return cells;
    }
}

readonly struct CtmRun
{
    public CtmRun(double[] exit, double[] queue, double[] road, double queueEnd, double exited, double offered, double roadSeconds, double queueSeconds, double[] stock)
    {
        Exit = exit;
        Queue = queue;
        Road = road;
        QueueEnd = queueEnd;
        Exited = exited;
        Offered = offered;
        RoadSeconds = roadSeconds;
        QueueSeconds = queueSeconds;
        Stock = stock;
    }

    public double[] Exit { get; }
    public double[] Queue { get; }
    public double[] Road { get; }
    public double QueueEnd { get; }
    public double Exited { get; }
    public double Offered { get; }
    public double RoadSeconds { get; }
    public double QueueSeconds { get; }
    public double[] Stock { get; }
}
