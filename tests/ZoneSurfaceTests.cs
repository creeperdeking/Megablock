using Xunit;

namespace Megablock.Tests;

public class ZoneSurfaceTests
{
    [Fact]
    public void A_zone_keeps_its_type_its_borders_and_both_areas()
    {
        var block = new BlockTemplate("parcel", "Parcel", 8, 8);
        block.AddZoneMark(4f, 4f, BuildingUse.Residential, 3);
        var zone = Assert.Single(block.FilledZones());

        Assert.Equal(BuildingUse.Residential, zone.Use);
        Assert.Equal(8d * 8d * 9d, zone.NodeAreaM2, 1);
        Assert.Equal(6d * 6d * 9d, zone.RealAreaM2, 1);
        Assert.Equal(4, zone.Roads.Length);
        Assert.Equal(4, zone.Intersections.Length);
        Assert.All(zone.Intersections, id => Assert.Contains(block.Network.Nodes, node => node.Id == id && node.Outside));
    }

    [Fact]
    public void A_crossing_road_borders_only_the_zone_it_touches()
    {
        var block = new BlockTemplate("split", "Split", 8, 8);
        Assert.True(block.AddRoad(new RoadLine(0, 4, 8, 4, EditorConstants.TwoLaneThicknessMeters)));
        block.AddZoneMark(4f, 2f, BuildingUse.Office, 2);
        var zone = Assert.Single(block.FilledZones());

        Assert.Equal(BuildingUse.Office, zone.Use);
        Assert.Equal(8d * 4d * 9d, zone.NodeAreaM2, 1);
        Assert.Equal(6d * 2d * 9d, zone.RealAreaM2, 1);
        Assert.Equal(4, zone.Roads.Length);
        Assert.Equal(4, zone.Intersections.Length);
        Assert.Contains(zone.Intersections, id => NodeAt(block, id, 0, 4));
        Assert.Contains(zone.Intersections, id => NodeAt(block, id, 8, 4));
        Assert.DoesNotContain(zone.Intersections, id => NodeAt(block, id, 0, 8));
    }

    [Fact]
    public void A_saved_zone_records_its_type_area_roads_and_intersections()
    {
        var directory = Path.Combine(Path.GetTempPath(), "megablock-zone-surface-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new EditorSession(new CityDocument(32, 32));
            var block = new BlockTemplate("parcel", "Parcel", 8, 8);
            block.AddZoneMark(4f, 4f, BuildingUse.Commercial, 4);
            session.AdoptLoaded(block, select: true);
            ProjectStore.Save(session, directory);

            var json = File.ReadAllText(Path.Combine(directory, "templates", block.Id + ".json"));
            Assert.Contains("\"nodeArea\":", json, StringComparison.Ordinal);
            Assert.Contains("\"area\":", json, StringComparison.Ordinal);
            Assert.Contains("\"roads\":", json, StringComparison.Ordinal);
            Assert.Contains("\"intersections\":", json, StringComparison.Ordinal);
            Assert.Contains("\"use\": 4", json, StringComparison.Ordinal);

            var loaded = ProjectStore.Load(directory);
            Assert.Empty(loaded.Warnings);
            var again = Assert.Single(loaded.Session.Editing!.FilledZones());
            Assert.Equal(BuildingUse.Commercial, again.Use);
            Assert.Equal(8d * 8d * 9d, again.NodeAreaM2, 1);
            Assert.Equal(6d * 6d * 9d, again.RealAreaM2, 1);
            Assert.Equal(4, again.Roads.Length);
            Assert.Equal(4, again.Intersections.Length);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static bool NodeAt(BlockTemplate block, int id, int x, int y) =>
        block.Network.Nodes.Any(node => node.Id == id && node.X == x && node.Y == y);
}
