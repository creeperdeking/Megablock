using System.Security.Cryptography;
using System.Text.Json;

namespace Megablock;

// GP-182. Split the diagnostic at the same boundary as CongestionEstimate.Price.
// The demand checkpoint is local and can only be used for fixed-route pricing.
internal static partial class AreaWork
{
    internal static string Key(BoulevardGraph graph,TrafficSettings settings) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { graph.Nodes,graph.Links,graph.Gates,Settings=settings.Snapshot() })));

    internal static void Freeze(BoulevardGraph graph,TrafficSettings settings,AccessRoutes.Demand demand,CancellationToken token)
    {
        string key=Key(graph,settings);
        Console.WriteLine($"GP-182 network {key}, {demand.Desired.Length} gates, {demand.Arcs.Length} arcs, unmet {demand.UnmetShopping:R}");
        CombinedStudy.Write("movements",writer=>
        {
            void Save(EdgeVolume v)
            {
                writer.Write(v.WorkOut);
                writer.Write(v.WorkBack);
                writer.Write(v.ShopOut);
                writer.Write(v.ShopBack);
            }
            writer.Write(key);
            writer.Write(demand.UnmetShopping);
            writer.Write(demand.Desired.Length);
            foreach (var v in demand.Desired) Save(v);
            writer.Write(demand.Arcs.Length);
            foreach (var a in demand.Arcs)
            {
                writer.Write(a.From);
                writer.Write(a.To);
                Save(a.Demand);
            }
            foreach (int i in demand.Offset) writer.Write(i);
        },token);
    }
}
