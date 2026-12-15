using System.Text;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public class ParameterTests
{
    internal static JsonElement Baseline() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(
        Path.Combine(TrafficStudy.ProjectRoot,"docs","traffic","validation","parameter-parity.json")));

    [Fact]
    public void Catalog()
    {
        var fixture=Baseline();
        // Project the changed sharing and population entries back for
        // historical fingerprint checks. No previous solver is executed.
        var legacy=JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>(SimulationCatalog.Values)!;
        var labour=legacy["Labour"]!.AsObject();
        Assert.Equal(1500,labour["DistrictTarget"]!.GetValue<int>());
        Assert.Equal(300,labour["BidSpreadSeconds"]!.GetValue<int>());
        Assert.True(labour.Remove("DistrictTarget"));
        Assert.True(labour.Remove("BidSpreadSeconds"));
        // Preserve the published 1.8.0 hash with only the new fields removed.
        Assert.Equal("04EA78586839C22E434697D291A8EF2BC462F9F418491DA78C36505D90551515",Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(legacy))));
        Assert.True(labour.Remove("ContractTarget"));
        Assert.Equal("0B1E7F484161E359328B31CBB694FF97074BAD267E0A2F11AC16417747B39C5B",Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(legacy))));
        Assert.True(legacy["Housing"]!.AsObject().Remove("SharingSensitivity"));
        Assert.Equal("D72B71BE490B4268E249A6655062F7F5DCF38B3BC626AA784366C269AD9DBDD0",Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(legacy))));
        var population=legacy["Population"]!.AsObject();
        foreach (var key in new[]{"Family35","OtherKin","PairedGuests","TripleShare","SingleWeight25","SingleWeight30","SingleWeight35"})
            Assert.True(population.Remove(key));
        population["Family18"]=.60;
        population["Family25"]=.28;
        population["Family30"]=.10;
        population["Roommates18"]=.50;
        population["Roommates25"]=.40;
        population["Roommates30"]=.30;
        population["Roommates35"]=.10;
        var v14=JsonSerializer.SerializeToElement(legacy);
        Assert.Equal("F40590F265AAFC4F660D5B6FB38E40A96FA47EC778B88E36BC9307C9206EC09C",Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(v14))));
        Assert.Equal("1.0.0",fixture.GetProperty("version").GetString());
        var prior=v14.EnumerateObject().Where(g=>g.Name!="Convergence")
            .ToDictionary(g=>g.Name,g=>g.Value);
        Assert.Equal("8A74CB0CD75542B200285FEA19119B0588CAAF81A1FB09F1F189AEF128FABB04",Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(prior))));
        var original=prior.Where(g=>g.Key!="Labour").ToDictionary(g=>g.Key,g=>g.Value);
        Assert.Equal(fixture.GetProperty("modelHash").GetString(),Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(original))));
        Assert.Equal("1.9.0",SimulationParameters.Version);
        Assert.Equal("7FC5BC94DC8DC3A5AFCF673EECF02EF9401112DF41619B17F1ED2D695C01C5EA",SimulationCatalog.Digest);
        var defaults=JsonSerializer.SerializeToElement(new TrafficSettings());
        var table=new StringBuilder();
        table.AppendLine($"# Turn parameters · {SimulationParameters.Version}");
        table.AppendLine();
        table.AppendLine("See the [assumptions guide](assumptions.md) for units, confidence and evidence. " +
            "Skill vectors run from unskilled to very high. Traffic defaults can be overridden by the city.");
        foreach (var group in SimulationCatalog.Entries.GroupBy(e=>e.Group))
        {
            table.AppendLine();
            table.AppendLine($"## {group.Key}");
            table.AppendLine();
            table.AppendLine("| Parameter | Value | Unit | Class | Role |");
            table.AppendLine("| --- | ---: | --- | --- | --- |");
            foreach (var e in group)
            {
                var value=SimulationCatalog.Values.GetProperty(group.Key).GetProperty(e.Name);
                var info=e.Info;
                Assert.False(string.IsNullOrWhiteSpace(info.Unit));
                Assert.False(string.IsNullOrWhiteSpace(info.Purpose));
                if (group.Key=="Traffic")
                    Assert.Equal(defaults.GetProperty(e.Name).GetDouble(),value.GetDouble());
                var text=e.Value is Levels ?
                    string.Join(", ",value.EnumerateObject().Select(x=>x.Value.GetRawText())) : value.GetRawText();
                table.AppendLine($"| {e.Name} | {text} | {info.Unit} | {info.Kind} | {info.Purpose} |");
            }
        }
        // Optional scratch export. Never rewrite a reference in the repository.
        if (Environment.GetEnvironmentVariable("MEGABLOCK_EXPORT_PARAMETERS")=="1")
        {
            Directory.CreateDirectory(TrafficStudy.Folder);
            File.WriteAllText(Path.Combine(TrafficStudy.Folder,"parameters.md"),table.ToString());
        }
        var path=Path.Combine(TrafficStudy.ProjectRoot,"docs","simulation","parameters.md");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings(),table.ToString());
    }
}
