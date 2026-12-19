using Xunit;

namespace Megablock.Tests;

public class MapCatalogTests
{
    [Fact]
    public void Saves_start_from_the_open_city_and_an_empty_map_keeps_its_size()
    {
        var root = Temp();
        try
        {
            var width = EditorConstants.BlockCells * 2;
            var city = new CityDocument(width, width) { Year = 1902 };
            city.Placements.Add(new Placement(0, 0));
            ProjectStore.Save(new EditorSession(city), root);
            var original = File.ReadAllText(Path.Combine(root, "city.json"));

            var catalog = MapCatalog.Open(root);
            Assert.Equal("Los Angeles", catalog.Current.Name);
            Assert.Equal(original, File.ReadAllText(Path.Combine(root, "maps", catalog.CurrentId, "city.json")));

            var again = MapCatalog.Open(root);
            Assert.Equal(catalog.CurrentId, again.CurrentId);
            Assert.Single(again.Maps);

            var losAngeles = catalog.CurrentId;
            var created = catalog.CreateEmpty(root, width, width);
            Assert.Equal("New map", created.Name);
            Assert.Equal(created.Id, catalog.CurrentId);
            Assert.NotEqual(original, File.ReadAllText(Path.Combine(root, "city.json")));
            var opened = ProjectStore.ReadOpenCity(root);
            Assert.Empty(opened.City.Placements);
            Assert.Equal(CityDocument.StartYear, opened.City.Year);
            Assert.Equal(width, opened.City.Width);
            Assert.Equal(width, opened.City.Height);
            Assert.Equal(original, File.ReadAllText(Path.Combine(root, "maps", losAngeles, "city.json")));

            var second = catalog.CreateEmpty(root, width, width);
            Assert.Equal("New map 2", second.Name);
            Assert.True(catalog.Rename(root, second.Id, "  Coast  "));
            Assert.Equal("Coast", catalog.Current.Name);
            Assert.False(catalog.Rename(root, second.Id, "   "));
            Assert.Equal("Coast", catalog.Current.Name);

            Assert.False(catalog.Remove(root, created.Id, width, width));
            Assert.Equal(second.Id, catalog.CurrentId);
            Assert.Equal(2, catalog.Maps.Count);

            Assert.True(catalog.Remove(root, second.Id, width, width));
            Assert.Equal(losAngeles, catalog.CurrentId);
            Assert.Equal(1902, ProjectStore.ReadOpenCity(root).City.Year);
            Assert.Equal(original, File.ReadAllText(Path.Combine(root, "city.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "maps", second.Id)));

            Assert.True(catalog.Remove(root, losAngeles, width, width));
            Assert.Single(catalog.Maps);
            Assert.Equal("New map", catalog.Current.Name);
            Assert.NotEqual(original, File.ReadAllText(Path.Combine(root, "city.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Temp()
    {
        var root = Path.Combine(Path.GetTempPath(), "megablock-maps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
