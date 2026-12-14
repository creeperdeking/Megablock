using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Megablock.Tests;

// Compare committed stocks, decisions and feedback including fractional OD
// tuples. Ignore only elapsed time and the additive configuration record.
internal sealed record OutcomeFingerprint(string City,string Growth,string Hiring,string Shopping,string Costs)
{
    internal static OutcomeFingerprint Capture(CityDocument city,EmploymentFeedback turn)
    {
        var state=JsonNode.Parse(ProjectStore.CityJson(city))!;
        var summary=state["lastTurn"]!.AsObject();
        summary.Remove("parameters");
        foreach (var r in summary["rounds"]!.AsArray()) r!.AsObject().Remove("seconds");
        var options=new JsonSerializerOptions
        {
            IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        string Digest<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value,options)));
        var a=turn.Plan;
        return new(Digest(state),Digest(turn.Growth!.Changes),Digest(a.Limited),Digest(a.Shops),
            Digest(new { a.Outward,a.Homeward }));
    }
}
