using Xunit;

namespace Megablock.Tests;

public class ZoneStoreTests
{
    [Fact]
    public void A_saved_zone_can_be_loaded_and_deleted()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-zones-" + Guid.NewGuid().ToString("N"));
        try
        {
            var design = new ZoneDesign(BuildingUse.Residential, 8, 22f, 0.55f, 2f, 6f, 1.5f, 6, 3.5f, 36f, 1.5f, 30f);
            ZoneStore.Write(directory, new SavedZone("lot", "Courtyard", design));

            var loaded = Assert.Single(ZoneStore.ReadAll(directory));
            Assert.Equal("Courtyard", loaded.Name);
            Assert.Equal(BuildingUse.Residential, loaded.Design.Use);
            Assert.Equal(8, loaded.Design.MaxFloors);
            Assert.Equal(22f, loaded.Design.LotWidthMeters);
            Assert.Equal(30f, loaded.Design.LotDepthMeters);
            Assert.Equal(0.55f, loaded.Design.Coverage, 3);
            Assert.Equal(2f, loaded.Design.FrontSetbackMeters);
            Assert.Equal(6f, loaded.Design.BackSetbackMeters);
            Assert.Equal(1.5f, loaded.Design.SideSetbackMeters);
            Assert.Equal(6, loaded.Design.Households);
            Assert.Equal(3.5f, loaded.Design.PeoplePerHousehold, 3);
            Assert.Equal(36f, loaded.Design.LivingSpacePerPersonM2, 3);
            Assert.Equal(1.5f, loaded.Design.ParkingPerHousehold, 3);
            Assert.Equal(80_000f, loaded.Design.HouseholdWealth, 3);
            Assert.Equal(45f, loaded.Design.ConstructionDollarsPerHour, 3);
            Assert.Equal(18f, loaded.Design.ElectricityCentsPerKwh, 3);
            Assert.Equal(9f, loaded.Design.ParkingSpaces, 3);

            ZoneStore.Delete(directory, loaded.Id);
            Assert.Empty(ZoneStore.ReadAll(directory));

            File.WriteAllText(
                Path.Combine(directory, "old.json"),
                """
                {
                  "id": "old",
                  "name": "Shared",
                  "use": 0,
                  "floors": 3,
                  "lotWidth": 18,
                  "coverage": 0.5,
                  "setback": 4
                }
                """);
            var legacy = Assert.Single(ZoneStore.ReadAll(directory));
            Assert.Equal(4f, legacy.Design.FrontSetbackMeters);
            Assert.Equal(4f, legacy.Design.BackSetbackMeters);
            Assert.Equal(4f, legacy.Design.SideSetbackMeters);
            Assert.Equal(1, legacy.Design.Households);
            Assert.Equal(2.5f, legacy.Design.PeoplePerHousehold, 3);
            Assert.Equal(0.5f * 18f * 48f * 3f / 2.5f, legacy.Design.LivingSpacePerPersonM2, 2);
            Assert.Equal(1f, legacy.Design.ParkingPerHousehold, 3);
            Assert.Equal(80_000f, legacy.Design.HouseholdWealth, 3);
            Assert.Equal(30f, legacy.Design.TransportDollarsPerTon, 3);

            File.WriteAllText(
                Path.Combine(directory, "cubic.json"),
                """
                {
                  "id": "cubic",
                  "name": "Cubic",
                  "use": 0,
                  "floors": 5,
                  "lotWidth": 18,
                  "coverage": 0.6,
                  "front": 3,
                  "back": 3,
                  "side": 3,
                  "households": 4,
                  "people": 2.5,
                  "living": 300
                }
                """);
            var cubic = ZoneStore.ReadAll(directory).Single(zone => zone.Id == "cubic");
            Assert.Equal(300f / 3f / 2.5f, cubic.Design.LivingSpacePerPersonM2, 2);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
