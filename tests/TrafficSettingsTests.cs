using Xunit;

namespace Megablock.Tests;

public class TrafficSettingsTests
{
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
        TrafficSettings.SetShare(settings.ToWork, 7, 50);

        Assert.Equal(50d, settings.ToWork[7], 3);
        Assert.Equal(100d, settings.ToWork.Sum(), 3);
        Assert.True(settings.ToWork[6] < before[6]);
        Assert.Equal(0d, settings.ToWork[0], 3);
        Assert.Equal(100d, settings.FromWork.Sum(), 3);
    }

    [Fact]
    public void A_hour_set_to_the_whole_day_clears_the_other_hours()
    {
        var hours = new TrafficSettings().Shopping;
        TrafficSettings.SetShare(hours, 12, 100);

        Assert.Equal(100d, hours[12], 3);
        Assert.Equal(100d, hours.Sum(), 3);
        Assert.All(hours.Where((_, index) => index != 12), hour => Assert.Equal(0d, hour, 3));
    }

    [Fact]
    public void A_flat_curve_shares_the_remainder_when_the_other_hours_were_empty()
    {
        var hours = new double[TrafficSettings.Hours];
        TrafficSettings.SetShare(hours, 8, 31);

        Assert.Equal(31d, hours[8], 3);
        Assert.Equal(100d, hours.Sum(), 3);
        Assert.All(hours.Where((_, index) => index != 8), hour => Assert.Equal(3d, hour, 3));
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
