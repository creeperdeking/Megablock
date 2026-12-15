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
            ProjectStore.WriteEmptyCity(Path.Combine(root, "city.json"), width, width);
            var original = File.ReadAllText(Path.Combine(root, "city.json"));
            original = original.Replace($"\"year\": {CityDocument.StartYear}", "\"year\": 1902", StringComparison.Ordinal);
            original = original.Replace("\"placements\": null", "\"placements\": [ { \"templateId\": \"kept\", \"x\": 0, \"y\": 0 } ]", StringComparison.Ordinal);
            if (!original.Contains("\"placements\"", StringComparison.Ordinal))
            {
                original = original.TrimEnd();
                original = original[..^1] + ",\n  \"placements\": [ { \"templateId\": \"kept\", \"x\": 0, \"y\": 0 } ]\n}";
            }

            File.WriteAllText(Path.Combine(root, "city.json"), original);

            var catalog = MapCatalog.Open(root);
            Assert.Equal("Los Angeles", catalog.Current.Name);
            Assert.Contains("kept", File.ReadAllText(Path.Combine(root, "maps", catalog.CurrentId, "city.json")), StringComparison.Ordinal);

            var again = MapCatalog.Open(root);
            Assert.Equal(catalog.CurrentId, again.CurrentId);
            Assert.Single(again.Maps);

            var losAngeles = catalog.CurrentId;
            var created = catalog.CreateEmpty(root, width, width);
            Assert.Equal("New map", created.Name);
            Assert.Equal(created.Id, catalog.CurrentId);
            Assert.DoesNotContain("kept", File.ReadAllText(Path.Combine(root, "city.json")), StringComparison.Ordinal);
            var opened = ProjectStore.ReadOpenCity(root, new TemplateLibrary());
            Assert.Empty(opened.City.Placements);
            Assert.Equal(CityDocument.StartYear, opened.City.Year);
            Assert.Equal(width, opened.City.Width);
            Assert.Equal(width, opened.City.Height);
            Assert.Contains("kept", File.ReadAllText(Path.Combine(root, "maps", losAngeles, "city.json")), StringComparison.Ordinal);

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
            Assert.Equal(1902, ProjectStore.ReadOpenCity(root, new TemplateLibrary()).City.Year);
            Assert.Contains("kept", File.ReadAllText(Path.Combine(root, "city.json")), StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(root, "maps", second.Id)));

            Assert.True(catalog.Remove(root, losAngeles, width, width));
            Assert.Single(catalog.Maps);
            Assert.Equal("New map", catalog.Current.Name);
            Assert.DoesNotContain("kept", File.ReadAllText(Path.Combine(root, "city.json")), StringComparison.Ordinal);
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
