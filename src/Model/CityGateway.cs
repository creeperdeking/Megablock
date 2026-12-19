namespace Megablock;

public enum CityGatewayKind : byte { Seaport = 0, Airport = 1, BorderPortal = 2, RailDepot = 3 }

public sealed record CityGateway(string Name, CityGatewayKind Kind, int X, int Y, double CapacityWeight = 1.0)
{
    internal static bool TrySnapDepot(CityDocument city, double x, double y, out int gx, out int gy)
    {
        gx = gy = 0;
        double best = Math.Pow(3 * EditorConstants.BlockCells, 2);
        bool found = false;
        var edges = city.Infrastructure.Edges;
        for (int i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            if (edge.Kind != InfrastructureKind.Railway ||
                edge.Rail?.Mode is not (RailMode.CommuterRail or RailMode.FreightRail)) continue;
            if (!city.Infrastructure.TryEnds(edge, out var a, out var b)) continue;
            double d = Project(x, y, a, b, out double px, out double py);
            if (d > best) continue;
            best = d;
            found = true;
            gx = (int)Math.Round(px);
            gy = (int)Math.Round(py);
        }
        return found;
    }

    internal static double Project(double x, double y, InfrastructureNode a, InfrastructureNode b,
        out double px, out double py)
    {
        double dx = b.PlaceX - a.PlaceX, dy = b.PlaceY - a.PlaceY;
        double t = Math.Clamp(((x - a.PlaceX) * dx + (y - a.PlaceY) * dy) /
            Math.Max(1e-12, dx * dx + dy * dy), 0, 1);
        px = a.PlaceX + t * dx;
        py = a.PlaceY + t * dy;
        return (px - x) * (px - x) + (py - y) * (py - y);
    }
}
