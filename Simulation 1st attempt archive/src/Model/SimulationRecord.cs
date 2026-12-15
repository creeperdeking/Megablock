using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Megablock;

internal enum ParameterKind { Rule, Estimate, Proxy, Default, Numerical, Diagnostic, Legacy }

[AttributeUsage(AttributeTargets.Field)]
internal sealed class ParameterAttribute(ParameterKind kind,string unit,string purpose) : Attribute
{
    internal ParameterKind Kind { get; } = kind;
    internal string Unit { get; } = unit;
    internal string Purpose { get; } = purpose;
}

// Build the catalogue once, outside the solver. Access in model equations is
// statically typed and allocation-free. The same fields supply the handbook,
// saved values and deterministic model fingerprint.
internal static class SimulationCatalog
{
    internal sealed record Entry(string Group,string Name,object Value,ParameterAttribute Info);

    internal static readonly IReadOnlyList<Entry> Entries = ReadEntries();
    internal static readonly JsonElement Values = JsonSerializer.SerializeToElement(
        Entries.GroupBy(e=>e.Group).ToDictionary(g=>g.Key,g=>g.ToDictionary(e=>e.Name,e=>e.Value)));
    internal static readonly string Digest = Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Values)));

    private static IReadOnlyList<Entry> ReadEntries()
    {
        var list=new List<Entry>();
        foreach (var group in typeof(SimulationParameters).GetNestedTypes(BindingFlags.NonPublic)
                     .OrderBy(t=>t.Name,StringComparer.Ordinal))
        foreach (var field in group.GetFields(BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Public)
                     .OrderBy(f=>f.Name,StringComparer.Ordinal))
        {
            var info=field.GetCustomAttribute<ParameterAttribute>() ??
                throw new InvalidOperationException($"Missing parameter description for {group.Name}.{field.Name}.");
            list.Add(new(group.Name,field.Name,field.GetValue(null)!,info));
        }
        return list.AsReadOnly();
    }
}

/// <summary>Provenance only. Loading a record never selects a policy, overwrites
/// current settings or advances a turn. Traffic includes the three daily curves.</summary>
public sealed record SimulationRecord(string Version,string ModelHash,JsonElement Values,JsonElement Traffic,
    string Housing,bool SharedLiving,bool RentResponsive,bool BusinessDecisions,bool Evolve,
    string Network,bool Fractional,bool ShadowPricing,int RoundLimit)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShoppingFeedback { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DemographyPaused { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Quadtree { get; init; }

    internal static SimulationRecord Capture(TrafficSettings settings,HousingPolicy housing,bool shared,
        bool responsive,bool decisions,bool evolve,EmploymentFeedback turn) =>
        new(SimulationParameters.Version,SimulationCatalog.Digest,SimulationCatalog.Values,
            JsonSerializer.SerializeToElement(settings),housing.ToString(),shared,responsive,
            evolve && turn.Plan.BusinessDynamics && decisions,evolve,turn.NetworkMode.ToString(),
            turn.Fractional,turn.ShadowPricing,EmploymentFeedback.RoundLimit(turn.Fractional,turn.NetworkMode))
            { Quadtree=turn.Areas!=null,ShoppingFeedback=turn.Plan.ShoppingFeedback,DemographyPaused=turn.DemographyPaused };
}
