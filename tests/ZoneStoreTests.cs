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
            var design = new ZoneDesign(BuildingUse.Residential, 8, 0.55f, 6, 3.5f, 36f);
            ZoneStore.Write(directory, new SavedZone("lot", "Courtyard", design));

            var loaded = Assert.Single(ZoneStore.ReadAll(directory));
            Assert.Equal("Courtyard", loaded.Name);
            Assert.Equal(BuildingUse.Residential, loaded.Design.Use);

            ZoneStore.Write(directory, new SavedZone("work", "Offices", ZoneDesign.For(BuildingUse.Office)));
            var office = ZoneStore.ReadAll(directory).Single(zone => zone.Id == "work");
            Assert.Equal(BuildingUse.Office, office.Design.Use);
            Assert.Equal(8, loaded.Design.MaxFloors);
            Assert.Equal(48f, loaded.Design.DepthMeters, 2);
            Assert.Equal(loaded.Design.Building().Width, loaded.Design.LotWidthMeters, 2);
            Assert.Equal(0.55f, loaded.Design.Coverage, 3);
            Assert.Equal(6, loaded.Design.Households);
            Assert.Equal(3.5f, loaded.Design.PeoplePerHousehold, 3);
            Assert.Equal(36f, loaded.Design.LivingSpacePerPersonM2, 3);
            Assert.Equal(SimConstants.SquareMetersPerJob, loaded.Design.SquareMetersPerJob);

            ZoneStore.Remember(directory, office.Id);
            Assert.Equal(office.Id, ZoneStore.LastId(directory));
            ZoneStore.Delete(directory, loaded.Id);
            ZoneStore.Forget(directory, office.Id);
            Assert.Null(ZoneStore.LastId(directory));
            ZoneStore.Delete(directory, office.Id);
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
            Assert.Equal(1, legacy.Design.Households);
            Assert.Equal(2.5f, legacy.Design.PeoplePerHousehold, 3);
            Assert.Equal(0.5f * 18f * 48f * 3f / 2.5f, legacy.Design.LivingSpacePerPersonM2, 2);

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
                  "living": 300,
                  "wealth": 60000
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
