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
        return checked((int)Math.Ceiling(quotient - 1e-15) + 2);
    }

    public static double Read(double[] values, long[] tags, int offset, int length, long step)
    {
        if (step < 0)
            return 0d;
        return ReadSlot(values, tags, offset + (int)(step % length), step);
    }

    private static double ReadSlot(double[] values, long[] tags, int slot, long step)
    {
        if (tags[slot] != step)
            throw new InvalidOperationException($"Cumulative history has no committed value at step {step} (stored {tags[slot]}).");
        return values[slot];
    }

    internal static (long Skip, double Fraction) SplitDelay(double delaySteps)
    {
        if (delaySteps < 0d)
            delaySteps = 0d;
        var whole = Math.Floor(delaySteps);
        var fraction = delaySteps - whole;
        var skip = checked((long)whole);
        if (fraction < FractionSnap)
            fraction = 0d;
        else if (1d - fraction < FractionSnap)
        {
            skip++;
            fraction = 0d;
        }

        return (skip, fraction);
    }

    public static double Delayed(double[] values, long[] tags, int offset, int length, long step, double delaySteps)
    {
        var (skip, fraction) = SplitDelay(delaySteps);
        var newer = Read(values, tags, offset, length, step - skip);
        if (fraction == 0d)
            return newer;
        var older = Read(values, tags, offset, length, step - skip - 1);
        return (1d - fraction) * newer + fraction * older;
    }

    // Both ends of a link share the current slot. The compiled delay fits the
    // ring, so each read needs at most one wrap, even for fractional samples.
    internal static double Sample(double[] values, long[] tags, int offset, int length, int current, int step,
        (long Skip, double Fraction) delay)
    {
        if (step < delay.Skip)
            return 0d;
        var tick = step - (int)delay.Skip;
        var slot = current - (int)delay.Skip;
        if (slot < 0)
            slot += length;
        var newer = ReadSlot(values, tags, offset + slot, tick);
        if (delay.Fraction == 0d)
            return newer;
        var older = tick == 0 ? 0d : ReadSlot(values, tags, offset + (slot == 0 ? length - 1 : slot - 1), tick - 1);
        return (1d - delay.Fraction) * newer + delay.Fraction * older;
    }

    public static void Write(double[] values, long[] tags, int offset, int length, long step, double amount)
    {
        var slot = offset + (int)(step % length);
        values[slot] = amount;
        tags[slot] = step;
    }
}
