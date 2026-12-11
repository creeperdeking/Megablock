using Xunit;

namespace Megablock.Tests;

public class VolumeDelayTests
{
    [Fact]
    public void A_384_metre_boulevard_follows_the_bureau_of_public_roads_table()
    {
        const double length = 384d;
        const double free = 27.648d;
        const double capacity = 3600d;
        Assert.Equal(free, length / (50d / 3.6d), 9);

        Expect(0d, 0d, free, 1d);
        Expect(1800d, 0.5d, 27.9072d, 0.990712d);
        Expect(3600d, 1d, 31.7952d, 0.869565d);
        Expect(5400d, 1.5d, 48.6432d, 0.568384d);
        Expect(7200d, 2d, 94.0032d, 0.294118d);

        var previous = 0d;
        foreach (var demand in new[] { 0d, 1800d, 3600d, 5400d, 7200d })
        {
            var time = VolumeDelay.Estimate(length, free, capacity, demand).TimeSeconds;
            Assert.True(time >= previous);
            previous = time;
        }

        void Expect(double demand, double ratio, double time, double relative)
        {
            var estimate = VolumeDelay.Estimate(length, free, capacity, demand);
            Assert.True(estimate.Available);
            Assert.Equal(ratio, estimate.Ratio, 6);
            Assert.Equal(time, estimate.TimeSeconds, 5);
            Assert.InRange(estimate.RelativeSpeed, relative - 1e-5, relative + 1e-5);
            Assert.Equal(time - free, estimate.ExtraDelaySeconds, 5);
            Assert.Equal(length / time, estimate.SpeedMetersPerSecond, 5);
        }
    }

    [Fact]
    public void Closed_capacity_is_unavailable_and_free_flow_time_stays_put()
    {
        var link = new TrafficLink(0, 1, 384d, 27.648d, 0d, 0, -1);
        var closed = VolumeDelay.Estimate(link, 100d);
        Assert.False(closed.Available);

        var open = new TrafficLink(0, 1, 384d, 27.648d, 3600d, 0, -1);
        var estimate = VolumeDelay.Estimate(open, 0d);
        Assert.True(estimate.Available);
        Assert.Equal(27.648d, estimate.TimeSeconds, 6);
        Assert.Equal(1d, estimate.RelativeSpeed, 6);
        Assert.Equal(27.648d, open.TimeSeconds);
    }

    [Fact]
    public void Five_percent_of_a_ten_minute_bin_displays_as_180_vehicles_per_hour()
    {
        var settings = new TrafficSettings();
        Array.Clear(settings.ToWork, 0, settings.ToWork.Length);
        settings.ToWork[10] = 5d;
        settings.ToWork[11] = 95d;
        var volume = new EdgeVolume { WorkOut = 600d };
        Assert.Equal(0.05d, TrafficSettings.Fraction(settings.ToWork, 10), 9);
        Assert.Equal(180d, volume.VehiclesPerHour(10, settings), 6);
    }
}
