namespace Megablock;

/// <summary>A two-way road on x = At (vertical) or y = At, in map cells.</summary>
public readonly record struct PerimeterRoad(bool Vertical, int At, int Start, int End, int Lanes)
{
    public const int DefaultLanes = EditorDefaults.Roads.ThroughLanes;

    public static string LaneCount(int lanes) => lanes == 1 ? "1 lane" : $"{lanes} lanes";

    public static string Name(int lanes) => lanes switch
    {
        1 => "Local arterial",
        2 => "Boulevard",
        3 => "Major boulevard",
        _ => throw new ArgumentOutOfRangeException(nameof(lanes))
    };

    internal bool Fits(CityDocument city) => Lanes is >= 1 and <= 3 &&
        At >= 0 && At <= (Vertical ? city.Width : city.Height) &&
        Start >= 0 && End > Start && End <= (Vertical ? city.Height : city.Width);

    // Cut once at each block corner and width change. Two frontages on the
    // same interval describe the same road. Overrides cannot create roads.
    internal static List<PerimeterRoad> Edges(IReadOnlyList<MapParcel> parcels,
        IReadOnlyList<PerimeterRoad>? overrides, bool checkInteriors = false)
    {
        var sides = new List<PerimeterRoad>(4 * parcels.Count);
        foreach (bool vertical in new[] { true, false })
        foreach (var p in parcels)
        {
            if (p.Width <= 0 || p.Height <= 0) continue;
            int at = vertical ? p.X : p.Y;
            int start = vertical ? p.Y : p.X;
            int end = start + (vertical ? p.Height : p.Width);
            sides.Add(new(vertical, at, start, end, DefaultLanes));
            sides.Add(new(vertical, at + (vertical ? p.Width : p.Height), start, end, DefaultLanes));
        }

        var changes = overrides?.ToLookup(r => (r.Vertical, r.At));
        var result = new List<PerimeterRoad>();
        foreach (var line in sides.GroupBy(r => (r.Vertical, r.At)))
        {
            var (vertical, at) = line.Key;
            // A whole frontage line can share the same interior candidates.
            // Most grid lines contain none. Keep strict midpoint tests for
            // overlapping or differently sized parcels.
            var interiors=checkInteriors ? parcels.Where(p=>vertical
                ? at>p.X && at<p.X+p.Width : at>p.Y && at<p.Y+p.Height).ToArray() : [];
            // Sweep coverage counts so a long street with many small lots
            // does not rescan all its frontages for every section.
            var cuts = new SortedDictionary<int, (int Frontages, int WidthChange)>();
            void Cut(int point, int count, int change)
            {
                cuts.TryGetValue(point, out var old);
                cuts[point] = (old.Frontages + count, old.WidthChange + change);
            }
            foreach (var side in line)
            {
                Cut(side.Start, 1, 0);
                Cut(side.End, -1, 0);
            }
            foreach (var road in changes?[line.Key] ?? [])
            {
                Cut(road.Start, 0, road.Lanes - DefaultLanes);
                Cut(road.End, 0, DefaultLanes - road.Lanes);
            }

            int start = 0, count = 0, lanes = DefaultLanes;
            foreach (var (end, delta) in cuts)
            {
                if (count > 0 && (!checkInteriors || !InsideBlock(start, end)))
                    result.Add(new(vertical, at, start, end, lanes));
                start = end;
                count += delta.Frontages;
                lanes += delta.WidthChange;
            }

            // Editor placements never overlap, but arbitrary graph inputs may.
            bool InsideBlock(int from, int to)
            {
                double mid = (from + to) * .5;
                double x = vertical ? at : mid, y = vertical ? mid : at;
                foreach (var p in interiors)
                    if (x>p.X && x<p.X+p.Width && y>p.Y && y<p.Y+p.Height) return true;
                return false;
            }
        }
        return result;
    }

    // Drop redundant cuts when adjacent sections return to the same width.
    internal static void Store(List<PerimeterRoad> overrides, IEnumerable<PerimeterRoad> edges)
    {
        overrides.Clear();
        foreach (var edge in edges)
        {
            if (edge.Lanes == DefaultLanes) continue;
            if (overrides.Count > 0 && overrides[^1] is var last && last.Vertical == edge.Vertical &&
                last.At == edge.At && last.End == edge.Start && last.Lanes == edge.Lanes)
                overrides[^1] = last with { End = edge.End };
            else
                overrides.Add(edge);
        }
    }
}
