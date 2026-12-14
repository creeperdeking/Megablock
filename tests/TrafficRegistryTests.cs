using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class TrafficRegistryTests
{
    [Fact]
    public void ScenariosHaveContractsAndExecutableTests()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TrafficStudy.ProjectRoot,
            "docs/traffic/validation/scenarios.json")));
        var ids = new HashSet<string>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string Field(string key) => row.GetProperty(key).GetString()!;
            Assert.Matches(@"^GP-[0-9]{3}[A-Z]?$", Field("id"));
            Assert.True(ids.Add(Field("id")), Field("id"));
            Assert.Contains(Field("tier"), new[] { "fast", "extended", "benchmark", "empirical" });
            Assert.Contains(Field("mode"), new[] { "fixed_routing", "end_to_end", "observed_data" });
            Assert.Contains(Field("status"), new[] { "ACTIVE", "CHARACTERIZATION", "NOT_IMPLEMENTED", "ARCHIVED" });
            foreach (var field in new[] { "title","baseline","intervention","metrics","tolerances","limitations" })
                Assert.False(string.IsNullOrWhiteSpace(Field(field)));
            foreach (var field in new[] { "requires", "assertions" })
            {
                var values = row.GetProperty(field).EnumerateArray().ToArray();
                Assert.NotEmpty(values);
                Assert.All(values, v => Assert.False(string.IsNullOrWhiteSpace(v.GetString())));
            }
            if (Field("status") == "ARCHIVED")
            {
                Assert.Equal("codex/archive-traffic-diagnostics", Field("branch"));
                Assert.False(string.IsNullOrWhiteSpace(Field("test")));
                continue;
            }
            if (Field("status") == "NOT_IMPLEMENTED")
            {
                Assert.Null(Field("test"));
                continue;
            }
            Verify(Field("test"));
            if (row.TryGetProperty("companions", out var companions))
                foreach (var test in companions.EnumerateArray()) Verify(test.GetString()!);
        }
        foreach (var n in Enumerable.Range(1,27).Where(n => n != 16)) Assert.Contains($"GP-{n:000}",ids);
        Assert.Contains("GP-016A",ids);
        Assert.Contains("GP-016B",ids);
    }

    private static void Verify(string name)
    {
        var parts = name.Split('.');
        var method = typeof(TrafficRegistryTests).Assembly.GetType("Megablock.Tests." + parts[0])?.GetMethod(parts[1]);
        Assert.True(method?.IsDefined(typeof(FactAttribute),true) == true, name);
    }
}
