namespace Megablock;

/// <summary>One cell of the cell-transmission model. Storage is the two through lanes.</summary>
public readonly struct FlowCell
{
    public double Length { get; init; }
    public double FreeSpeed { get; init; }
    public double Wave { get; init; }
    public double JamDensity { get; init; }
    public double Storage { get; init; }
    public double Capacity { get; init; }

    public static FlowCell Create(double length, double freeSpeed, double capacityPerSecond, double jamPerLane = RoadFlow.JamDensityPerLane, double wave = RoadFlow.WaveSpeed)
        => CreateForLanes(length, freeSpeed, capacityPerSecond, RoadFlow.ThroughLanes, jamPerLane, wave);

    public static FlowCell CreateForLanes(double length, double freeSpeed, double capacityPerSecond,
        int lanes, double jamPerLane = RoadFlow.JamDensityPerLane, double wave = RoadFlow.WaveSpeed)
    {
        if (lanes < 1)
            throw new ArgumentOutOfRangeException(nameof(lanes));
        var jam = lanes * jamPerLane;
        var triangular = freeSpeed * wave * jam / (freeSpeed + wave);
        var capacity = Math.Min(Math.Max(0d, capacityPerSecond), triangular);
        return new FlowCell
        {
            Length = length,
            FreeSpeed = freeSpeed,
            Wave = wave,
            JamDensity = jam,
            Storage = length * jam,
            Capacity = capacity,
        };
    }
}

public static class RoadFlow
{
    public const double TargetCellMeters = 100d;
    public const double JamDensityPerLane = 0.14d;
    public const double WaveSpeed = 5d;
    public const int ThroughLanes = 2;
    public const double BinSeconds = 600d;

    /// <summary>A positive stock at or below this value is dropped and counted as roundoff.</summary>
    public const double RoundoffCutoff = 1e-8;

    public static FlowCell[] Split(double lengthMeters, double freeSpeed, double capacityPerHour) =>
        Split(lengthMeters, freeSpeed, capacityPerHour, TargetCellMeters, ThroughLanes);

    public static FlowCell[] Split(double lengthMeters, double freeSpeed, double capacityPerHour, double targetCellMeters)
        => Split(lengthMeters, freeSpeed, capacityPerHour, targetCellMeters, ThroughLanes);

    public static FlowCell[] Split(double lengthMeters, double freeSpeed, double capacityPerHour,
        double targetCellMeters, int lanes)
    {
        if (lengthMeters <= 1d || freeSpeed <= 0d)
            return Array.Empty<FlowCell>();
        if (lanes < 1)
            throw new ArgumentOutOfRangeException(nameof(lanes));
        var target = targetCellMeters > 1d ? targetCellMeters : TargetCellMeters;
        var count = Math.Max(1, (int)Math.Ceiling(lengthMeters / target));
        var length = lengthMeters / count;
        var capacity = Math.Max(0d, capacityPerHour) / 3600d;
        var cells = new FlowCell[count];
        for (var index = 0; index < count; index++)
            cells[index] = FlowCell.CreateForLanes(length, freeSpeed, capacity, lanes);
        return cells;
    }

    public static (double Dt, int StepsPerBin) ChooseStep(IReadOnlyList<FlowCell> cells, double requestedSeconds = 5d)
    {
        var safe = requestedSeconds;
        foreach (var cell in cells)
        {
            var limit = cell.Length / Math.Max(cell.FreeSpeed, cell.Wave);
            if (limit > 0d && limit < safe)
                safe = limit;
        }

        var steps = Math.Max(1, (int)Math.Ceiling(BinSeconds / Math.Max(1e-6, safe)));
        return (BinSeconds / steps, steps);
    }

    public static void SendingReceiving(in FlowCell cell, double stock, double dt, out double send, out double receive)
    {
        stock = Math.Max(0d, stock);
        var density = cell.Length > 0d ? stock / cell.Length : 0d;
        send = Math.Max(0d, Math.Min(stock, Math.Min(cell.FreeSpeed * density * dt, cell.Capacity * dt)));
        var room = cell.Storage - stock;
        var waveRoom = cell.Wave * (cell.JamDensity - density) * dt;
        receive = Math.Max(0d, Math.Min(room, Math.Min(waveRoom, cell.Capacity * dt)));
    }

    /// <summary>
    /// A line of cells, a source queue, and an optional cap on the last cell's exit.
    /// Injection that does not fit stays in the source queue.
    /// </summary>
    public static CorridorTrace RunCorridor(
        FlowCell[] cells,
        double dt,
        int steps,
        Func<int, double> injection,
        Func<int, double>? exitCap = null)
    {
        var stock = new double[cells.Length];
        var queue = 0d;
        var exited = 0d;
        var injected = 0d;
        var sent = new double[steps];
        var density = new double[steps][];
        for (var step = 0; step < steps; step++)
        {
            var offer = Math.Max(0d, injection(step));
            injected += offer;
            queue += offer;
            var send = new double[cells.Length];
            var receive = new double[cells.Length];
            for (var index = 0; index < cells.Length; index++)
                SendingReceiving(cells[index], stock[index], dt, out send[index], out receive[index]);

            var move = new double[cells.Length];
            var enter = 0d;
            if (cells.Length > 0 && receive[0] > 0d && queue > 0d)
            {
                enter = Math.Min(queue, receive[0]);
                queue -= enter;
            }

            for (var index = 0; index < cells.Length - 1; index++)
                move[index] = Math.Min(send[index], receive[index + 1]);

            var leave = cells.Length == 0 ? 0d : send[^1];
            if (exitCap != null)
                leave = Math.Min(leave, Math.Max(0d, exitCap(step)));
            sent[step] = leave;

            if (cells.Length > 0)
            {
                stock[0] = stock[0] + enter - (cells.Length == 1 ? leave : move[0]);
                for (var index = 1; index < cells.Length - 1; index++)
                    stock[index] = stock[index] + move[index - 1] - move[index];
                if (cells.Length > 1)
                    stock[^1] = stock[^1] + move[^2] - leave;
            }

            exited += leave;
            density[step] = new double[cells.Length];
            for (var index = 0; index < cells.Length; index++)
                density[step][index] = cells[index].Length > 0d ? stock[index] / cells[index].Length : 0d;
        }

        return new CorridorTrace(stock, queue, exited, injected, sent, density);
    }
}

public sealed class CorridorTrace
{
    public CorridorTrace(double[] stock, double queue, double exited, double injected, double[] sent, double[][] density)
    {
        Stock = stock;
        Queue = queue;
        Exited = exited;
        Injected = injected;
        Sent = sent;
        Density = density;
    }

    public double[] Stock { get; }
    public double Queue { get; }
    public double Exited { get; }
    public double Injected { get; }
    public double[] Sent { get; }
    public double[][] Density { get; }

    public double Conserved => Queue + Stock.Sum() + Exited;
}
