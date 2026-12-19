using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Megablock.Sim;

public sealed class NuisanceResult(int zones)
{
    public double[] BlockIndPenalty { get; } = new double[NuisanceModel.Area];
    public double[] BlockHwyPenalty { get; } = new double[NuisanceModel.Area];
    public double[] BlockTotalNuisance { get; } = new double[NuisanceModel.Area];
    public double[] BlockGreeneryBonus { get; } = new double[NuisanceModel.Area];
    public double[] BlockCoastBonus { get; } = new double[NuisanceModel.Area];
    public double[] BlockSlope { get; internal set; } = NuisanceModel.Flat;
    public double[] BlockHillBonus { get; internal set; } = NuisanceModel.Flat;
    public double[] ZoneHillBonus { get; } = new double[zones];
    public double[] BlockDesirability { get; } = new double[NuisanceModel.Area];
    public double[] ZoneIndPenalty { get; } = new double[zones];
    public double[] ZoneHwyPenalty { get; } = new double[zones];
    public double[] ZoneGreeneryBonus { get; } = new double[zones];
    public double[] ZoneCoastBonus { get; } = new double[zones];
    public double[] ZoneDesirability { get; } = new double[zones];
}

/// <summary>One instance per solve. Only traffic changes between assignment passes.</summary>
public sealed class NuisanceModel
{
    public const int Side = EditorConstants.MapBlocks;
    public const double BlockKm = 0.768, BlockAreaKm2 = BlockKm * BlockKm;
    internal const int Area = Side * Side;
    private const int Cells = EditorConstants.BlockCells;

    private readonly UnifiedGraph _graph;
    private readonly Zone[] _zones;
    private readonly double[] _source = new double[Area];
    private readonly Kernel _road;
    public NuisanceResult Result { get; }

    public static NuisanceResult Compute(CityDocument city, UnifiedGraph graph, Zone[] zones, double[] edgeFlow)
    {
        return new NuisanceModel(city, graph, zones, edgeFlow).Result;
    }

    public NuisanceModel(CityDocument city, UnifiedGraph graph, Zone[] zones, double[]? edgeFlow = null)
        : this(graph, zones, city.Wind, city.Year, edgeFlow, city) { }

    /// <summary>External grids have no terrain or park observations. All landscape bonuses stay zero.</summary>
    public NuisanceModel(UnifiedGraph graph, Zone[] zones, PrevailingWind wind, int year, double[]? edgeFlow = null)
        : this(graph, zones, wind, year, edgeFlow, null) { }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private NuisanceModel(UnifiedGraph graph, Zone[] zones, PrevailingWind wind, int year,
        double[]? edgeFlow, CityDocument? city)
    {
        _graph = graph;
        _zones = zones;
        Result = new(zones.Length);
        _road = new(wind, 0.65, 2, EraCurves.HighwayNoiseShare, 0.5, 1.5, 0.8, 4,
            EraCurves.HighwayExhaustShare * EraCurves.HighwayExhaustMultiplier(year));
        Parallel.Invoke(() => { if (city != null) Landscape(city); }, () => Industry(wind, year),
            () => { if (edgeFlow != null) Highway(edgeFlow); });
        Combine();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Industry(PrevailingWind wind, int year)
    {
        var source = Result.BlockTotalNuisance; // Reused by Combine after the static fields are ready.
        foreach (var b in _graph.Blocks)
        {
            if (b.Industrial <= 0) continue;
            double dom = Math.Clamp(b.Industrial / Math.Max(1, b.Jobs) / 0.40, 0, 1);
            source[b.By * Side + b.Bx] += b.Industrial * dom * dom / BlockAreaKm2;
        }
        var industry = new Kernel(wind, 1.2, 4, 0.50, 1, 4.5, 2, 11,
            0.50 * EraCurves.IndustrialPollutionMultiplier(year));
        // Disjoint receiver bands keep each accumulation in deterministic source order.
        Parallel.For(0, Side / 16, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (int band) =>
        {
            int top = band * 16;
            industry.Scatter(source, Result.BlockIndPenalty, top, top + 16);
            for (int i = top * Side; i < (top + 16) * Side; i++)
            {
                double signal = Result.BlockIndPenalty[i];
                if (signal > 0) Result.BlockIndPenalty[i] = 0.16 * (1 - Math.Exp(-signal / 1600));
            }
        });
    }

    public void UpdateTraffic(ReadOnlySpan<double> edgeFlow)
    {
        Array.Clear(_source);
        Array.Clear(Result.BlockHwyPenalty);
        Highway(edgeFlow);
        Combine();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Highway(ReadOnlySpan<double> edgeFlow)
    {
        var g = _graph;
        for (int e = 0; e < g.EdgeCount; e++)
        {
            if (g.Layer[e] != EdgeLayer.Highway) continue;
            double flow = edgeFlow[e];
            if (flow <= 0 || !double.IsFinite(flow)) continue;
            int a = g.From[e], b = g.To[e];
            double x = g.NodeX[a] / Cells, y = g.NodeY[a] / Cells;
            double dx = g.NodeX[b] / Cells - x, dy = g.NodeY[b] / Cells - y;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) * 4));
            double weight = flow * (g.LengthMeters[e] / steps) / (BlockKm * 1000);
            for (int s = 0; s < steps; s++)
            {
                double t = (s + 0.5) / steps;
                int bx = Math.Clamp((int)(x + dx * t), 0, Side - 1);
                int by = Math.Clamp((int)(y + dy * t), 0, Side - 1);
                _source[by * Side + bx] += weight;
            }
        }
        _road.Scatter(_source, Result.BlockHwyPenalty);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Combine()
    {
        var r = Result;
        Parallel.For(0, 8, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (int band) =>
        {
            for (int i = band * (Area / 8); i < (band + 1) * (Area / 8); i++)
            {
                double signal = r.BlockHwyPenalty[i];
                double road = signal > 0 ? 0.07 * (1 - Math.Exp(-signal / 12000)) : 0;
                r.BlockHwyPenalty[i] = road;
                double retained = (1 - r.BlockIndPenalty[i]) * (1 - road);
                r.BlockTotalNuisance[i] = 1 - retained;
                r.BlockDesirability[i] = Math.Clamp((1 + r.BlockCoastBonus[i] + r.BlockGreeneryBonus[i] + r.BlockHillBonus[i]) * retained, 0.55, 1.65);
            }
        });

        var g = _graph;
        foreach (var zone in _zones)
        {
            double homes = 0;
            foreach (int b in zone.MemberBlocks) homes += g.Blocks[b].Homes;
            double ind = 0, hwy = 0, green = 0, coast = 0, hill = 0, desirability = 0;
            foreach (int b in zone.MemberBlocks)
            {
                var block = g.Blocks[b];
                int i = block.By * Side + block.Bx;
                double w = homes > 1 ? block.Homes : 1;
                ind += w * r.BlockIndPenalty[i];
                hwy += w * r.BlockHwyPenalty[i];
                green += w * r.BlockGreeneryBonus[i];
                hill += w * r.BlockHillBonus[i];
                coast += w * r.BlockCoastBonus[i];
                desirability += w * r.BlockDesirability[i];
            }
            double total = homes > 1 ? homes : Math.Max(1, zone.MemberBlocks.Length);
            int z = zone.Id;
            r.ZoneIndPenalty[z] = ind / total;
            r.ZoneHwyPenalty[z] = hwy / total;
            r.ZoneGreeneryBonus[z] = green / total;
            r.ZoneHillBonus[z] = hill / total;
            r.ZoneCoastBonus[z] = coast / total;
            r.ZoneDesirability[z] = desirability / total;
        }
    }

    // Road, zoning and policy edits preserve elevation. Keep one immutable terrain
    // calculation, comparing samples by value because editor snapshots copy them.
    private sealed record Terrain(int Step, int Columns, float[] Meters, double[] Open, double[] Coast,
        double[] Slope, double[] HillBonus);
    internal static readonly double[] Flat = new double[Area];
    // These shared terrain arrays are read-only to consumers.
    public static double[] BlockSlopes(HalfBlockAltitudes? alt) => alt == null ? Flat : TerrainFields(alt).Slope;
    private static Terrain? _lastTerrain;
    internal static void ClearTerrainCache() => Volatile.Write(ref _lastTerrain, null);

    private static Terrain TerrainFields(HalfBlockAltitudes alt)
    {
        var cached = Volatile.Read(ref _lastTerrain);
        if (cached != null && cached.Step == alt.Step && cached.Columns == alt.Columns &&
            alt.Meters.AsSpan().SequenceEqual(cached.Meters)) return cached;

        var coast = new double[Area];
        var open = new double[Area];
        var elev = new double[Area];
        var slope = new double[Area];
        var hill = new double[Area];
        var samples = new int[Side];
        for (int i = 0; i < Side; i++) samples[i] = (i * Cells + Cells / 2) / alt.Step;
        Parallel.For(0, Side, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (int y) =>
        {
            int row = y * Side;
            int d = Side;
            for (int x = 0; x < Side; x++)
            {
                bool sampled = alt.TryAt(samples[x], samples[y], out float meters);
                elev[row + x] = Math.Max(0, meters);
                if (sampled && meters > 0.5) open[row + x] = 0.75;
                d = sampled && meters <= 0.5 ? 0 : d + 1;
                coast[row + x] = d;
            }
            d = Side;
            for (int x = Side - 1; x >= 0; x--)
            {
                d = Math.Min(d + 1, (int)coast[row + x]);
                coast[row + x] = d * d;
            }
        });
        Parallel.For(0, Side / 16, band => CoastColumns(coast, band * 16, (band + 1) * 16));
        Parallel.For(0, Side, y =>
        {
            for (int x = 0; x < Side; x++)
            {
                int i = y * Side + x;
                double drop = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((uint)(x + dx) >= Side || (uint)(y + dy) >= Side || (dx == 0 && dy == 0)) continue;
                    double diff = Math.Abs(elev[i] - elev[i + dy * Side + dx]);
                    drop = Math.Max(drop, dx * dy == 0 ? diff : diff / Math.Sqrt(2));
                }
                slope[i] = drop;
                hill[i] = 0.10 * (1 - Math.Exp(-drop / 45));
            }
        });
        var terrain = new Terrain(alt.Step, alt.Columns, alt.Meters.ToArray(), open, coast, slope, hill);
        Volatile.Write(ref _lastTerrain, terrain);
        return terrain;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Landscape(CityDocument city)
    {
        var land = Result.BlockDesirability; // Reused by Combine.
        if (city.HalfBlockAltitudes is { } alt)
        {
            var terrain = TerrainFields(alt);
            Result.BlockSlope = terrain.Slope;
            Result.BlockHillBonus = terrain.HillBonus;
            terrain.Open.CopyTo(land, 0);
            terrain.Coast.CopyTo(Result.BlockCoastBonus, 0);
        }
        else Array.Fill(Result.BlockCoastBonus, 0.16 * Math.Exp(-30.0 / 12));

        foreach (var ((x, y), zoning) in city.LandZoning)
            if (zoning.AllowedUses.HasFlag(BlockUses.Park)) land[y * Side + x] = 1;
        foreach (var p in city.Placements)
        {
            if (p.Source is { Homes: 0, Jobs: 0, Residents: 0 }) continue;
            land[p.Y / Cells * Side + p.X / Cells] =
                p.Zoning is { } z && (z.AllowedUses & BlockUses.Park) != 0 ? 1 : 0;
        }

        // Separable Gaussian, renormalized at map boundaries.
        var green = Result.BlockGreeneryBonus;
        var weights = Gaussian(1.5, 4);
        var correction = EdgeCorrection(weights);
        Parallel.For(0, Side / 16, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (int band) =>
        {
            var row = new double[Side];
            for (int y = band * 16; y < (band + 1) * 16; y++)
            {
                Array.Clear(row);
                for (int k = -4; k <= 4; k++)
                    AddScaled(land, y * Side + Math.Max(0, k), row, Math.Max(0, -k),
                        Side - Math.Abs(k), weights[4 + k]);
                row.CopyTo(land, y * Side);
            }
        });
        Parallel.For(0, Side / 16, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (int band) =>
        {
            for (int y = band * 16; y < (band + 1) * 16; y++)
            {
                for (int k = Math.Max(-4, -y); k <= Math.Min(4, Side - 1 - y); k++)
                    AddScaled(land, (y + k) * Side, green, y * Side, Side, weights[k + 4] * 0.08 * correction[y]);
                for (int x = 0; x < 4; x++)
                {
                    green[y * Side + x] *= correction[x];
                    green[(y + 1) * Side - 1 - x] *= correction[x];
                }
            }
        });
    }

    // Lower envelope of squared distances to the nearest sea-level centre in each row.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void CoastColumns(double[] coast, int from, int to)
    {
        Span<int> rows = stackalloc int[Side];
        Span<double> distance = stackalloc double[Side];
        Span<double> starts = stackalloc double[Side];
        for (int x = from; x < to; x++)
        {
            int last = -1;
            for (int y = 0; y < Side; y++)
            {
                double dx2 = distance[y] = coast[y * Side + x];
                if (dx2 >= Side * Side) continue;
                double start = double.NegativeInfinity;
                while (last >= 0)
                {
                    int prev = rows[last];
                    start = (dx2 - distance[prev] + y * y - prev * prev) / (2 * (y - prev));
                    if (start > starts[last]) break;
                    last--;
                }
                rows[++last] = y;
                starts[last] = start;
            }
            if (last < 0)
            {
                // No ocean on the map. Retain the housing model's 30 km fallback.
                double fallback = 0.16 * Math.Exp(-30.0 / 12);
                for (int y = 0; y < Side; y++) coast[y * Side + x] = fallback;
                continue;
            }
            int k = 0;
            for (int y = 0; y < Side; y++)
            {
                while (k < last && starts[k + 1] <= y) k++;
                int dy = y - rows[k];
                double km = BlockKm * Math.Sqrt(distance[rows[k]] + dy * dy);
                coast[y * Side + x] = 0.16 * Math.Exp(-km / 12);
            }
        }
    }

    private static double[] Gaussian(double sigma, int radius)
    {
        var weights = new double[2 * radius + 1];
        for (int i = -radius; i <= radius; i++)
            weights[radius + i] = Math.Exp(-0.5 * i * i / (sigma * sigma));
        double sum = weights.Sum();
        for (int i = 0; i < weights.Length; i++) weights[i] /= sum;
        return weights;
    }

    private static double[] EdgeCorrection(double[] weights)
    {
        var scale = new double[Side];
        Array.Fill(scale, 1);
        double sum = 1;
        for (int x = weights.Length / 2 - 1; x >= 0; x--)
        {
            sum -= weights[weights.Length / 2 - x - 1];
            scale[x] = scale[Side - 1 - x] = 1 / sum;
        }
        return scale;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AddScaled(double[] src, int from, double[] dst, int to, int count, double weight)
    {
        var scale = new Vector<double>(weight);
        ref double input = ref src[from];
        ref double output = ref dst[to];
        int i = 0;
        for (; i <= count - Vector<double>.Count; i += Vector<double>.Count)
        {
            var value = Vector.LoadUnsafe(ref input, (nuint)i);
            var sum = Vector.LoadUnsafe(ref output, (nuint)i) + value * scale;
            sum.StoreUnsafe(ref output, (nuint)i);
        }
        for (; i < count; i++) dst[to + i] += src[from + i] * weight;
    }

    // Linearity lets us scatter noise and airborne pollution together. Only
    // the local noise is renormalized at the boundary, as in the wind study.
    private sealed class Kernel
    {
        private readonly int _radius, _width;
        private readonly double[] _combined, _noise, _correction;
        private readonly int[] _rowStart;
        private readonly (int Offset, Vector<double> Weight)[] _runs;

        public Kernel(PrevailingWind wind, double sigma, int local, double noiseShare,
            double up, double down, double cross, int radius, double airShare)
        {
            _radius = radius;
            _width = radius * 2 + 1;
            _combined = new double[_width * _width];
            _noise = new double[_combined.Length];
            var w = Gaussian(sigma, local);
            _correction = EdgeCorrection(w);
            double length = Math.Sqrt(wind.Dx * wind.Dx + wind.Dy * wind.Dy);
            double wx = length > 0 ? wind.Dx / length : 0, wy = length > 0 ? wind.Dy / length : 0;
            double sum = 0;
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                int i = (y + radius) * _width + x + radius;
                if (Math.Abs(x) <= local && Math.Abs(y) <= local)
                    _noise[i] = noiseShare * w[x + local] * w[y + local];
                double along = x * wx + y * wy, across = y * wx - x * wy;
                double spread = along >= 0 ? down : up;
                double d2 = 0.5 * (along * along / (spread * spread) + across * across / (cross * cross));
                if (length == 0) d2 = 0.5 * (x * x + y * y) / (up * up);
                if (length == 0 ? x * x + y * y > radius * radius : d2 > 6.5) continue;
                sum += _combined[i] = Math.Exp(-d2);
            }
            for (int i = 0; i < _combined.Length; i++)
                _combined[i] = _noise[i] + airShare * _combined[i] / sum;

            // Pack only non-zero stretches of the kernel for interior sources.
            _rowStart = new int[_width + 1];
            var runs = new List<(int, Vector<double>)>();
            Span<double> lanes = stackalloc double[Vector<double>.Count];
            for (int y = 0; y < _width; y++)
            {
                for (int x = 0; x < _width;)
                {
                    if (_combined[y * _width + x] == 0) { x++; continue; }
                    lanes.Clear();
                    _combined.AsSpan(y * _width + x, Math.Min(lanes.Length, _width - x)).CopyTo(lanes);
                    runs.Add((y * Side + x, new Vector<double>(lanes)));
                    x += lanes.Length;
                }
                _rowStart[y + 1] = runs.Count;
            }
            _runs = runs.ToArray();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Scatter(double[] source, double[] target, int top = 0, int bottom = Side)
        {
            ref double field = ref MemoryMarshal.GetArrayDataReference(target);
            int end = Math.Min(Side, bottom + _radius) * Side;
            for (int i = Math.Max(0, top - _radius) * Side; i < end; i++)
            {
                double value = source[i];
                if (value == 0) continue;
                int x = i % Side - _radius, y = i / Side - _radius;
                // Include zero padding in the row bound so no vector can touch a neighbouring band.
                if (x >= 0 && y >= 0 && x + _width + Vector<double>.Count - 1 <= Side && y + _width <= Side)
                {
                    int limit = _rowStart[Math.Min(_width, bottom - y)];
                    var scale = new Vector<double>(value);
                    for (int j = _rowStart[Math.Max(0, top - y)]; j < limit; j++)
                    {
                        ref readonly var run = ref _runs[j];
                        nuint index = (nuint)(y * Side + x + run.Offset);
                        var sum = Vector.LoadUnsafe(ref field, index) + scale * run.Weight;
                        sum.StoreUnsafe(ref field, index);
                    }
                    continue;
                }
                for (int ty = Math.Max(top, y); ty < Math.Min(bottom, y + _width); ty++)
                for (int tx = Math.Max(0, x); tx < Math.Min(Side, x + _width); tx++)
                {
                    int k = (ty - y) * _width + tx - x;
                    target[ty * Side + tx] += value * (_combined[k] + _noise[k] * (_correction[tx] * _correction[ty] - 1));
                }
            }
        }
    }
}
