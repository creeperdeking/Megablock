using Xunit;

namespace Megablock.Tests;

public class MaturityCalendarTests
{
    [Theory]
    [InlineData(27.648, 5, 5, 1.8816)]
    [InlineData(27.648, 20, 1, 2.4704)]
    [InlineData(10, 5, 2, 4)]
    [InlineData(10.00000000001, 5, 2, 4)]
    [InlineData(9.99999999999, 5, 2, 4)]
    public void Exact_and_fractional_maturity(double delay, double dt, int due, double first)
    {
        var calendar = new MaturityCalendar(new CommodityDef[1],
            new[] { CumulativeHistory.SplitDelay(delay / dt - 1) }, 10000);
        var received = 0d;
        for (var n = 0; n < 100; n++)
        {
            calendar.Mature(n, (_, a) => received += a);
            Assert.Equal(n < due ? 0 : n == due ? first : 4, received, 10);
            if (n == 0) calendar.Admit(n, 0, 4);
        }
        Assert.Equal(0, calendar.Resident);
        Assert.Equal(0, calendar.NonemptyBuckets);
    }

    [Fact]
    public void Independent_piecewise_linear_oracle_tracks_each_label_through_wraps()
    {
        double[] delays = { 1, 5.5296, 14.4, 5.5296 };
        var slots = delays.Select((_, i) => new CommodityDef { Link = i }).ToArray();
        var lag = delays.Select(d => CumulativeHistory.SplitDelay(d - 1)).ToArray();
        var calendar = new MaturityCalendar(slots, lag, 100000);
        var random = new Random(753);
        var counts = new double[slots.Length, 5001];
        var actual = new double[slots.Length];
        for (var n = 0; n < 5000; n++)
        {
            calendar.Mature(n, (k, mass) => actual[k] += mass);
            for (var k = 0; k < slots.Length; k++)
            {
                double position = Math.Max(0, n + 1 - delays[k]);
                var lo = (int)position;
                var expected = counts[k, lo] + (position - lo) * (counts[k, lo + 1] - counts[k, lo]);
                Assert.Equal(expected, actual[k], 8);
                var amount = n is < 1500 or >= 3000 and < 4700 ? random.NextDouble() : 0;
                counts[k, n + 1] = counts[k, n] + amount;
                calendar.Admit(n, k, amount);
            }
        }
        Assert.Equal(0, calendar.Resident);
        Assert.Throws<InvalidOperationException>(() => new MaturityCalendar(slots, lag, 1));
        calendar.Admit(5000, 0, 1);
        Assert.Throws<InvalidOperationException>(() => calendar.Admit(5003, 0, 1));
    }
}
