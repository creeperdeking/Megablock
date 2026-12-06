using Xunit;

namespace Megablock.Tests;

public class RoadStoreTests
{
    [Fact]
    public void A_saved_road_can_be_loaded_and_deleted()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-roads-" + Guid.NewGuid().ToString("N"));
        try
        {
            var lanes = new[]
            {
                RoadLane.Barrier,
                RoadLane.Travel(3f) with { Tram = true },
                RoadLane.Transit,
            };
            var saved = new SavedRoad("avenue", "Avenue", 3, 2, lanes);
            RoadStore.Write(directory, saved);

            var loaded = Assert.Single(RoadStore.ReadAll(directory));
            Assert.Equal("Avenue", loaded.Name);
            Assert.Equal(3, loaded.SpeedIndex);
            Assert.Equal(2, loaded.Divider);
            Assert.Equal(lanes, loaded.Lanes);

            RoadStore.Delete(directory, loaded.Id);
            Assert.Empty(RoadStore.ReadAll(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
