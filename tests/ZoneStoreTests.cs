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
            var design = new ZoneDesign(BuildingUse.Residential, 8, 0.55f, 6, 756f);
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
            Assert.Equal(6, loaded.Design.Dwellings);
            Assert.Equal(126f, loaded.Design.DwellingM2, 3);
            Assert.Equal(design, loaded.Design);
            Assert.Equal(0, office.Design.Dwellings);
            Assert.Equal(720, office.Design.UsableAreaM2);

            ZoneStore.Remember(directory, office.Id);
            Assert.Equal(office.Id, ZoneStore.LastId(directory));
            ZoneStore.Delete(directory, loaded.Id);
            ZoneStore.Forget(directory, office.Id);
            Assert.Null(ZoneStore.LastId(directory));
            ZoneStore.Delete(directory, office.Id);
            Assert.Empty(ZoneStore.ReadAll(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
