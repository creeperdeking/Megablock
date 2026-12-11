namespace Megablock;

/// <summary>
/// Fixed-grid cumulative counts. A sample at delay d = m + r steps before
/// <paramref name="step"/> is (1-r) of step-m plus r of step-m-1. Step 0 is time 0.
/// The delay stored by the runner is tau/dt - 1, so the sample lands on t+dt-tau.
/// </summary>
public static class CumulativeHistory
{
    /// <summary>A fractional step this close to 0 or 1 is treated as an exact tick.</summary>
    public const double FractionSnap = 1e-9;

    public static int RingLength(double forwardDelay, double backwardDelay, double dt)
    {
        var span = Math.Max(forwardDelay, backwardDelay);
        if (!(span > 0d) || double.IsInfinity(span) || !(dt > 0d))
            return 2;
        var quotient = span / dt;
        var nearest = Math.Round(quotient);
        if (Math.Abs(quotient - nearest) <= TimeGrid.QuotientSnap * Math.Max(1d, nearest))
            quotient = nearest;
        var steps = (int)Math.Ceiling(quotient - 1e-15);
        return checked(steps + 2);
    }

    public static double Read(double[] values, long[] tags, int offset, int length, long step)
    {
        if (step < 0)
            return 0d;
        var slot = offset + (int)(step % length);
        if (tags[slot] != step)
            throw new InvalidOperationException($"Cumulative history has no committed value at step {step} (stored {tags[slot]}).");
        return values[slot];
    }

    public static double Delayed(double[] values, long[] tags, int offset, int length, long step, double delaySteps)
    {
        if (delaySteps < 0d)
            delaySteps = 0d;
        var whole = Math.Floor(delaySteps);
        var fraction = delaySteps - whole;
        var skip = (long)whole;
        if (fraction < FractionSnap)
            fraction = 0d;
        else if (1d - fraction < FractionSnap)
        {
            skip++;
            fraction = 0d;
        }

        var newer = Read(values, tags, offset, length, step - skip);
        if (fraction == 0d)
            return newer;
        var older = Read(values, tags, offset, length, step - skip - 1);
        return (1d - fraction) * newer + fraction * older;
    }

    public static void Write(double[] values, long[] tags, int offset, int length, long step, double amount)
    {
        var slot = offset + (int)(step % length);
        values[slot] = amount;
        tags[slot] = step;
    }
}
