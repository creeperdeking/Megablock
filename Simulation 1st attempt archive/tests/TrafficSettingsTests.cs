using Xunit;

namespace Megablock.Tests;

public class TrafficSettingsTests
{
    [Fact]
    public void Changing_traffic_settings_invalidates_a_turn_preview()
    {
        var city = new CityDocument(512, 512);
        var library = new TemplateLibrary();
        var preview = new TurnSnapshot(city, library);
        Assert.True(preview.Current(city, library));
        city.Traffic.WorkplaceAttendancePercent -= 5;
        Assert.False(preview.Current(city, library));

        var updated = new TurnSnapshot(city, library);
        TrafficSettings.SetKnot(city.Traffic.ToWork, 14, 40);
        Assert.False(updated.Current(city, library));
    }

    [Fact]
    public void A_thirty_minute_point_fills_the_ten_minute_steps_by_interpolation()
    {
        var steps = new double[TrafficSettings.Steps];
        var knots = new double[TrafficSettings.KnotCount];
        knots[1] = 100d;
        TrafficSettings.WriteKnots(knots, steps);

        Assert.Equal(100d, steps.Sum(), 3);
        Assert.Equal(0d, TrafficSettings.KnotShare(steps, 0), 3);
        Assert.Equal(100d, TrafficSettings.KnotShare(steps, 1), 3);
        var start = TrafficSettings.StepsPerKnot;
        Assert.True(steps[start] > steps[start + 1]);
        Assert.True(steps[start + 1] > steps[start + 2]);

        var settings = new TrafficSettings();
        var morning = 7 * (TrafficSettings.KnotCount / TrafficSettings.Hours);
        TrafficSettings.SetKnot(settings.ToWork, morning, 40d);
        Assert.Equal(100d, settings.ToWork.Sum(), 3);
        Assert.Equal(40d, TrafficSettings.KnotShare(settings.ToWork, morning), 3);
    }

    [Fact]
    public void Default_departure_curves_each_total_a_full_day()
    {
        var settings = new TrafficSettings();
        Assert.Equal(100d, settings.ToWork.Sum(), 3);
        Assert.Equal(100d, settings.FromWork.Sum(), 3);
        Assert.Equal(100d, settings.Shopping.Sum(), 3);
    }

    [Fact]
    public void Raising_one_hour_shrinks_the_other_hours_of_that_curve()
    {
        var settings = new TrafficSettings();
        var before = settings.ToWork.ToArray();
        var peak = TrafficSettings.StepOf(7);
        TrafficSettings.SetShare(settings.ToWork, peak, 50);

        Assert.Equal(50d, settings.ToWork[peak], 3);
        Assert.Equal(100d, settings.ToWork.Sum(), 3);
        Assert.True(settings.ToWork[TrafficSettings.StepOf(6)] < before[TrafficSettings.StepOf(6)]);
        Assert.Equal(0d, settings.ToWork[0], 3);
        Assert.Equal(100d, settings.FromWork.Sum(), 3);
    }

    [Fact]
    public void A_hour_set_to_the_whole_day_clears_the_other_hours()
    {
        var hours = new TrafficSettings().Shopping;
        var noon = TrafficSettings.StepOf(12);
        TrafficSettings.SetShare(hours, noon, 100);

        Assert.Equal(100d, hours[noon], 3);
        Assert.Equal(100d, hours.Sum(), 3);
        Assert.All(hours.Where((_, index) => index != noon), hour => Assert.Equal(0d, hour, 3));
    }

    [Fact]
    public void A_flat_curve_shares_the_remainder_when_the_other_hours_were_empty()
    {
        var hours = new double[TrafficSettings.Steps];
        TrafficSettings.SetShare(hours, 8, 31);

        Assert.Equal(31d, hours[8], 3);
        Assert.Equal(100d, hours.Sum(), 3);
        var share = (100d - 31d) / (TrafficSettings.Steps - 1);
        Assert.All(hours.Where((_, index) => index != 8), hour => Assert.Equal(share, hour, 3));
    }

    [Fact]
    public void An_hourly_curve_spreads_across_ten_minute_steps()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var hour = new double[TrafficSettings.Hours];
            hour[7] = 100;
            var curve = string.Join(",", hour);
            File.WriteAllText(
                Path.Combine(directory, "city.json"),
                "{\"version\":1,\"width\":8,\"height\":8,\"placements\":[],\"traffic\":{\"toWork\":[" + curve + "]}}");

            var loaded = ProjectStore.Load(directory).Session.City.Traffic;
            var start = TrafficSettings.StepOf(7);
            Assert.Equal(100d, loaded.ToWork.Skip(start).Take(TrafficSettings.StepsPerHour).Sum(), 3);
            Assert.All(
                loaded.ToWork.Skip(start).Take(TrafficSettings.StepsPerHour),
                step => Assert.Equal(100d / TrafficSettings.StepsPerHour, step, 3));
            Assert.Equal(0d, loaded.ToWork[0], 3);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Traffic_settings_roundtrip_through_the_city_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(8, 8));
            var traffic = session.City.Traffic;
            traffic.EmployedResidentPercent = 41;
            traffic.WorkplaceAttendancePercent = 66;
            traffic.ShoppingVisitsPercent = 22;
            traffic.WorkCarModePercent = 80;
            traffic.ShoppingCarModePercent = 70;
            traffic.WorkOccupantsPerVehicle = 1.2;
            traffic.ShoppingOccupantsPerVehicle = 1.5;
            TrafficSettings.SetShare(traffic.ToWork, 7, 50);
            ProjectStore.Save(session, directory);

            var loaded = ProjectStore.Load(directory).Session.City.Traffic;
            Assert.Equal(41, loaded.EmployedResidentPercent);
            Assert.Equal(66, loaded.WorkplaceAttendancePercent);
            Assert.Equal(22, loaded.ShoppingVisitsPercent);
            Assert.Equal(80, loaded.WorkCarModePercent);
            Assert.Equal(70, loaded.ShoppingCarModePercent);
            Assert.Equal(1.2, loaded.WorkOccupantsPerVehicle, 3);
            Assert.Equal(1.5, loaded.ShoppingOccupantsPerVehicle, 3);
            Assert.Equal(50, loaded.ToWork[7], 3);
            Assert.Equal(100, loaded.ToWork.Sum(), 3);
            Assert.Equal(100, loaded.FromWork.Sum(), 3);
            Assert.Equal(100, loaded.Shopping.Sum(), 3);

            File.WriteAllText(Path.Combine(directory, "city.json"), """{"version":1,"width":8,"height":8,"placements":[]}""");
            var kept = ProjectStore.Load(directory).Session.City.Traffic;
            Assert.Equal(50, kept.EmployedResidentPercent);
            Assert.Equal(100, kept.ToWork.Sum(), 3);
            Assert.Equal(1.2, kept.WorkOccupantsPerVehicle, 3);
            Assert.Equal(1.5, kept.ShoppingOccupantsPerVehicle, 3);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
