using System.Text.Json.Serialization;

namespace Megablock;

public enum RailMode : byte { LightRail = 0, Subway = 1, CommuterRail = 2, FreightRail = 3 }

[method: JsonConstructor]
public readonly record struct RailSpec(RailMode Mode, int LineCount = 1)
{
    [JsonIgnore] public bool Valid => LineCount is >= 1 and <= 4;
    internal static RailSpec Normalize(RailSpec? rail) => rail is { } r
        ? r with { LineCount = Math.Clamp(r.LineCount, 1, 4) }
        : new(RailMode.Subway);
}
