namespace Megablock;

[Flags]
public enum RestoreScope
{
    None = 0, Blocks = 1, Highways = 2, Arterials = 4, Rail = 8, Gateways = 16,
    All = Blocks | Highways | Arterials | Rail | Gateways
}

public sealed record ReferenceDiff(Placement[] MissingBlocks, Placement[] ExtraBlocks,
    InfrastructureLink[] MissingEdges, InfrastructureLink[] ExtraEdges,
    CityGateway[] MissingGateways, CityGateway[] ExtraGateways);

/// <summary>Independent of the active slot and the simulation baseline.</summary>
public sealed class ReferenceCity(string name, CityDocument source)
{
    public string Name { get; } = name;
    private readonly CityDocument _snapshot = source.Snapshot();
    public CityDocument City => _snapshot.Snapshot();
    public ReferenceDiff BuildDiff(CityDocument current) => BuildDiff(current, _snapshot);
    public bool RestoreArea(CityDocument target, int x0, int y0, int x1, int y1, RestoreScope scope) =>
        RestoreArea(target, _snapshot, x0, y0, x1, y1, scope);

    private static RestoreScope Layer(InfrastructureLink link) => link.Kind switch
    {
        InfrastructureKind.Highway => RestoreScope.Highways,
        InfrastructureKind.SurfaceRoad => RestoreScope.Arterials,
        InfrastructureKind.Railway => RestoreScope.Rail,
        _ => RestoreScope.None
    };

    private static InfrastructureLink Road(PerimeterRoad r) => new(InfrastructureKind.SurfaceRoad,
        r.Vertical ? r.At : r.Start, r.Vertical ? r.Start : r.At,
        r.Vertical ? r.At : r.End, r.Vertical ? r.End : r.At, new(r.Lanes, r.Lanes));

    public static ReferenceDiff BuildDiff(CityDocument current, CityDocument reference)
    {
        var missing = new List<InfrastructureLink>();
        var extra = new List<InfrastructureLink>();
        Compare(current.Infrastructure.Links().Where(l => Layer(l) != 0),
            reference.Infrastructure.Links().Where(l => Layer(l) != 0), missing, extra);
        Compare(current.PerimeterRoads.Select(Road), reference.PerimeterRoads.Select(Road), missing, extra);
        return new(reference.Placements.Except(current.Placements).ToArray(),
            current.Placements.Except(reference.Placements).ToArray(), missing.ToArray(), extra.ToArray(),
            reference.Gateways.Except(current.Gateways).ToArray(), current.Gateways.Except(reference.Gateways).ToArray());
    }

    // Sweep each infinite line by profile. A junction or a cut can split an
    // otherwise identical corridor into any number of differently directed links.
    private static void Compare(IEnumerable<InfrastructureLink> current, IEnumerable<InfrastructureLink> reference,
        List<InfrastructureLink> missing, List<InfrastructureLink> extra)
    {
        var events = new Dictionary<(InfrastructureKind, int, int, long, HighwayLanes?, RailSpec?),
            List<(int X, int Y, int Delta)>>();
        void Add(InfrastructureLink s, int sign)
        {
            int dx = s.X1 - s.X0, dy = s.Y1 - s.Y0;
            if (dx == 0 && dy == 0) return;
            bool reverse = dx < 0 || dx == 0 && dy < 0;
            int a = Math.Abs(dx), b = Math.Abs(dy);
            while (b != 0) (a, b) = (b, a % b);
            dx /= reverse ? -a : a;
            dy /= reverse ? -a : a;
            var key = (s.Kind, dx, dy, (long)dx * s.Y0 - (long)dy * s.X0,
                reverse ? s.Lanes?.Reversed() : s.Lanes, s.Rail);
            if (!events.TryGetValue(key, out var cuts)) events[key] = cuts = [];
            cuts.Add((s.X0, s.Y0, reverse ? -sign : sign));
            cuts.Add((s.X1, s.Y1, reverse ? sign : -sign));
        }
        foreach (var s in current) Add(s, -1);
        foreach (var s in reference) Add(s, 1);
        foreach (var ((kind, _, _, _, lanes, rail), cuts) in events)
        {
            cuts.Sort();
            int x = 0, y = 0, balance = 0;
            foreach (var (endX, endY, delta) in cuts)
            {
                if (balance != 0 && (x != endX || y != endY))
                    (balance > 0 ? missing : extra).Add(new(kind, x, y, endX, endY, lanes, rail));
                x = endX;
                y = endY;
                balance += delta;
            }
        }
    }

    public static bool RestoreArea(CityDocument target, CityDocument reference,
        int x0, int y0, int x1, int y1, RestoreScope scope)
    {
        int left = Math.Max(0, Math.Min(x0, x1)), top = Math.Max(0, Math.Min(y0, y1));
        int right = Math.Min(target.Width, Math.Max(x0, x1)), bottom = Math.Min(target.Height, Math.Max(y0, y1));
        if (scope == RestoreScope.None || left >= right || top >= bottom || target == reference) return false;
        bool Inside(double x, double y) => x >= left && x <= right && y >= top && y <= bottom;
        bool changed = false;

        if (scope.HasFlag(RestoreScope.Blocks))
        {
            // Use the centre so selecting one full tile leaves its neighbours untouched.
            const int half = EditorConstants.BlockCells / 2;
            bool Selected(Placement p) => Inside(p.X + half, p.Y + half);
            changed |= Replace(target.Placements, reference.Placements.Where(p => StampRules.Fits(target, p.X, p.Y)), Selected);
            bool SelectedLand((int Bx, int By) key) => Inside((2 * key.Bx + 1) * half, (2 * key.By + 1) * half);
            foreach (var key in target.LandZoning.Keys.Where(SelectedLand).ToArray())
                if (!reference.LandZoning.ContainsKey(key)) changed |= target.LandZoning.Remove(key);
            foreach (var (key, zone) in reference.LandZoning)
            {
                if (!SelectedLand(key) || !target.IsLand(key.Bx, key.By)) continue;
                if (target.LandZoning.TryGetValue(key, out var old) && old == zone) continue;
                target.LandZoning[key] = zone;
                changed = true;
            }
        }
        if (scope.HasFlag(RestoreScope.Gateways))
            changed |= Replace(target.Gateways, reference.Gateways, g => Inside(g.X, g.Y));

        bool Clip(InfrastructureLink s, out InfrastructureLink part)
        {
            part = default;
            double enter = 0, exit = 1;
            int dx = s.X1 - s.X0, dy = s.Y1 - s.Y0;
            if (!InfrastructureNetwork.ClipAxis(s.X0, dx, left, right, ref enter, ref exit, true) ||
                !InfrastructureNetwork.ClipAxis(s.Y0, dy, top, bottom, ref enter, ref exit, true) || enter >= exit)
                return false;
            part = s with
            {
                X0 = (int)Math.Round(s.X0 + dx * enter), Y0 = (int)Math.Round(s.Y0 + dy * enter),
                X1 = (int)Math.Round(s.X0 + dx * exit), Y1 = (int)Math.Round(s.Y0 + dy * exit)
            };
            return part.X0 != part.X1 || part.Y0 != part.Y1;
        }

        bool Sections(IEnumerable<InfrastructureLink> current, IEnumerable<InfrastructureLink> saved,
            out List<int> removed, out List<InfrastructureLink> pieces)
        {
            removed = [];
            pieces = [];
            var old = new List<InfrastructureLink>();
            var replacement = new List<InfrastructureLink>();
            int i = -1;
            foreach (var s in current)
            {
                i++;
                if ((scope & Layer(s)) == 0 || !Clip(s, out var inside)) continue;
                removed.Add(i);
                old.Add(inside);
                if (s.X0 != inside.X0 || s.Y0 != inside.Y0) pieces.Add(s with { X1 = inside.X0, Y1 = inside.Y0 });
                if (s.X1 != inside.X1 || s.Y1 != inside.Y1) pieces.Add(s with { X0 = inside.X1, Y0 = inside.Y1 });
            }
            foreach (var s in saved)
                if ((scope & Layer(s)) != 0 && Clip(s, out var inside)) replacement.Add(inside);
            var differences = new List<InfrastructureLink>();
            Compare(old, replacement, differences, differences);
            if (differences.Count == 0) return false;
            pieces.AddRange(replacement);
            return true;
        }

        if ((scope & (RestoreScope.Highways | RestoreScope.Arterials | RestoreScope.Rail)) != 0 &&
            Sections(target.Infrastructure.Links(), reference.Infrastructure.Links(), out var cuts, out var sections))
        {
            target.Infrastructure.ReplaceSections(cuts, sections);
            changed = true;
        }
        if (scope.HasFlag(RestoreScope.Arterials) &&
            Sections(target.PerimeterRoads.Select(Road), reference.PerimeterRoads.Select(Road), out var indices, out var roads))
        {
            foreach (int i in indices.OrderDescending()) target.PerimeterRoads.RemoveAt(i);
            foreach (var s in roads)
                target.PerimeterRoads.Add(s.X0 == s.X1 ? new(true, s.X0, s.Y0, s.Y1, s.Lanes!.Value.Forward)
                    : new(false, s.Y0, s.X0, s.X1, s.Lanes!.Value.Forward));
            var ordered = target.PerimeterRoads.OrderBy(r => r.Vertical).ThenBy(r => r.At).ThenBy(r => r.Start).ToArray();
            PerimeterRoad.Store(target.PerimeterRoads, ordered);
            changed = true;
        }
        if (scope.HasFlag(RestoreScope.Highways))
        {
            bool Junction(HighwayJunction j) => Inside(j.X, j.Y);
            var junctions = target.HighwayJunctions.ToArray();
            target.HighwayJunctions.RemoveAll(Junction);
            target.HighwayJunctions.AddRange(reference.HighwayJunctions.Where(Junction)
                .Select(j => j with { Turns = j.Turns?.ToArray() }));
            target.PruneHighways();
            var validJunctions = target.HighwayJunctions.Where(Junction).OrderBy(j => (j.X, j.Y)).ToArray();
            target.HighwayJunctions.Clear();
            target.HighwayJunctions.AddRange(junctions);
            var old = junctions.Where(Junction).OrderBy(j => (j.X, j.Y)).ToArray();
            if (old.Length != validJunctions.Length || old.Zip(validJunctions).Any(pair =>
                pair.First != (pair.Second with { Turns = pair.First.Turns }) ||
                !pair.First.Turns.AsSpan().SequenceEqual(pair.Second.Turns)))
            {
                target.HighwayJunctions.RemoveAll(Junction);
                target.HighwayJunctions.AddRange(validJunctions);
                changed = true;
            }
        }
        return changed;
    }

    private static bool Replace<T>(List<T> current, IEnumerable<T> saved, Func<T, bool> inside)
    {
        var desired = saved.Where(inside).ToArray();
        if (desired.ToHashSet().SetEquals(current.Where(inside))) return false;
        current.RemoveAll(p => inside(p));
        current.AddRange(desired);
        return true;
    }
}
