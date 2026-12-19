using System.Runtime.CompilerServices;

namespace Megablock.Sim;

public static class FarmlandMap
{
    private const int Side = EditorConstants.MapBlocks;
    internal const double BlockKm = 0.768;
    private const double Radius = 5 / BlockKm;

    // Arrays are shared, read-only masks. Editor snapshots copy the elevation samples.
    private sealed class Fields
    {
        internal readonly bool[] Mask = new bool[Side * Side];
        internal readonly double[] Area = new double[Side * Side];
    }

    private static readonly Fields Empty = new();
    private static readonly ConditionalWeakTable<RiverGraph, TerrainCache> Cache = new();
    private sealed class TerrainCache
    {
        private readonly ConditionalWeakTable<HalfBlockAltitudes, Fields> _fields = new();
        private HalfBlockAltitudes? _last;
        private Fields? _lastFields;
        public Fields Get(HalfBlockAltitudes alt, RiverGraph rivers)
        {
            if (_fields.TryGetValue(alt, out var fields)) return fields;
            lock (_fields)
            {
                if (_fields.TryGetValue(alt, out fields)) return fields;
                fields = _last != null && _last.Step == alt.Step && _last.Columns == alt.Columns &&
                    alt.Meters.AsSpan().SequenceEqual(_last.Meters) ? _lastFields!
                    : Build(alt, rivers);
                _fields.Add(alt, fields);
                _last = alt;
                _lastFields = fields;
                return fields;
            }
        }
    }

    private static Fields Get(HalfBlockAltitudes? alt, RiverGraph? rivers) =>
        alt == null || rivers == null || rivers.Edges.Count == 0 ? Empty :
            Cache.GetOrCreateValue(rivers).Get(alt, rivers);

    public static double[] ComputeFertileKm2(HalfBlockAltitudes? alt, RiverGraph? rivers) => Get(alt, rivers).Area;
    public static bool[] ComputeFertileMask(HalfBlockAltitudes? alt, RiverGraph? rivers) => Get(alt, rivers).Mask;

    // Both the map tint and the employment budget use the same remaining area.
    internal static double[] RemainingKm2(CityDocument city, RiverGraph rivers)
    {
        const int size = EditorConstants.BlockCells;
        var area = ComputeFertileKm2(city.HalfBlockAltitudes, rivers).ToArray();
        var slopes = NuisanceModel.BlockSlopes(city.HalfBlockAltitudes);
        static bool Protected(BlockZoning z) => z.AllowedUses == BlockUses.None || z.AllowedUses.HasFlag(BlockUses.Park);
        foreach (var (key, zone) in city.LandZoning)
            if (Protected(zone)) area[key.By * Side + key.Bx] = 0;
        foreach (var p in city.Placements)
        {
            int i = p.Y / size * Side + p.X / size;
            if (area[i] == 0) continue;
            area[i] *= p.Zoning is { } zone && Protected(zone) ? 0 : CityGrowthEngine.Unbuilt(p.Source, slopes[i]);
        }
        return area;
    }

    private static Fields Build(HalfBlockAltitudes alt, RiverGraph rivers)
    {
        var result = new Fields();
        foreach (var edge in rivers.Edges)
        for (int k = 1; k < edge.Course.Length; k++)
        {
            double ax = edge.Course[k - 1].X * Side, ay = edge.Course[k - 1].Y * Side;
            double bx = edge.Course[k].X * Side, by = edge.Course[k].Y * Side;
            double dx = bx - ax, dy = by - ay, length2 = dx * dx + dy * dy;
            int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, bx) - Radius - 0.5));
            int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, by) - Radius - 0.5));
            for (int y = y0; y < Side && y + 0.5 <= Math.Max(ay, by) + Radius; y++)
            for (int x = x0; x < Side && x + 0.5 <= Math.Max(ax, bx) + Radius; x++)
            {
                int index = y * Side + x;
                if (result.Mask[index]) continue;
                double u = x + 0.5 - ax, v = y + 0.5 - ay;
                double t = length2 == 0 ? 0 : Math.Clamp((u * dx + v * dy) / length2, 0, 1);
                u -= t * dx;
                v -= t * dy;
                if (u * u + v * v > Radius * Radius) continue;
                int i = 2 * x, j = 2 * y;
                if (!alt.TryAt(i + 1, j + 1, out float center) || center <= 0.5 ||
                    !alt.TryAt(i, j, out float a) || !alt.TryAt(i + 2, j, out float b) ||
                    !alt.TryAt(i, j + 2, out float c) || !alt.TryAt(i + 2, j + 2, out float d)) continue;
                float high = Math.Max(center, Math.Max(Math.Max(a, b), Math.Max(c, d)));
                float low = Math.Min(center, Math.Min(Math.Min(a, b), Math.Min(c, d)));
                if (!float.IsFinite(high - low) || high - low > 20) continue;
                result.Mask[index] = true;
                result.Area[index] = BlockKm * BlockKm;
            }
        }
        return result;
    }
}
