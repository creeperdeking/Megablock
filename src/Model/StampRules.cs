namespace Megablock;

public static class StampRules
{
    public static bool Fits(int hostWidth, int hostHeight, int x, int y, int stampWidth, int stampHeight) =>
        x >= 0 && y >= 0 && x + stampWidth <= hostWidth && y + stampHeight <= hostHeight;

    public static bool Overlaps(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh) =>
        ax < bx + bw && ax + aw > bx && ay < by + bh && ay + ah > by;

    public static bool ContainsTemplate(BlockTemplate root, string id, TemplateLibrary library, HashSet<string> stack)
    {
        if (!stack.Add(root.Id))
            return false;

        try
        {
            foreach (var child in root.Children)
            {
                if (child.TemplateId == id)
                    return true;
                var next = library.Find(child.TemplateId);
                if (next != null && ContainsTemplate(next, id, library, stack))
                    return true;
            }

            return false;
        }
        finally
        {
            stack.Remove(root.Id);
        }
    }

    public static bool WouldCycle(TemplateLibrary library, string hostId, string stampId)
    {
        if (hostId == stampId)
            return true;
        var stamp = library.Find(stampId);
        return stamp != null && ContainsTemplate(stamp, hostId, library, new HashSet<string>());
    }

    public static bool CellCovered(BlockTemplate host, TemplateLibrary library, int x, int y) =>
        host.FindTopChildAt(library, x, y) >= 0;

    public static bool IsReferenced(TemplateLibrary library, CityDocument city, string id)
    {
        if (city.Placements.Any(placement => placement.TemplateId == id))
            return true;

        foreach (var template in library.All)
        {
            if (template.Id == id)
                continue;
            if (template.Children.Any(child => child.TemplateId == id))
                return true;
        }

        return false;
    }

    public static bool CanPlaceIntoTemplate(
        BlockTemplate host,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        out string? error)
    {
        var stamp = library.Find(stampId);
        if (stamp == null)
        {
            error = "That block is missing.";
            return false;
        }

        if (WouldCycle(library, host.Id, stampId))
        {
            error = "Stamping that block here would create a loop.";
            return false;
        }

        if (!Fits(host.Width, host.Height, x, y, stamp.Width, stamp.Height))
        {
            error = "The block does not fit there.";
            return false;
        }

        if (OverlapsAny(host.Children, library, x, y, stamp.Width, stamp.Height, null))
        {
            error = "That spot overlaps another block.";
            return false;
        }

        error = null;
        return true;
    }

    public static bool TryPlaceIntoTemplate(
        BlockTemplate host,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        out string? error)
    {
        if (!CanPlaceIntoTemplate(host, library, stampId, x, y, out error))
            return false;

        var stamp = library.Find(stampId)!;
        host.ClearCells(x, y, stamp.Width, stamp.Height);
        host.AddChild(new Placement(stampId, x, y));
        return true;
    }

    public static bool CanPlaceIntoCity(
        CityDocument city,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        out string? error)
    {
        var stamp = library.Find(stampId);
        if (stamp == null)
        {
            error = "That block is missing.";
            return false;
        }

        if (!Fits(city.Width, city.Height, x, y, stamp.Width, stamp.Height))
        {
            error = "The block does not fit in the city.";
            return false;
        }

        if (OverlapsAny(city.Placements, library, x, y, stamp.Width, stamp.Height, null))
        {
            error = "That spot overlaps another block.";
            return false;
        }

        error = null;
        return true;
    }

    public static bool TryPlaceIntoCity(
        CityDocument city,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        out string? error)
    {
        if (!CanPlaceIntoCity(city, library, stampId, x, y, out error))
            return false;

        city.Placements.Add(new Placement(stampId, x, y));
        return true;
    }

    public static bool TryRemoveTop(
        IList<Placement> placements,
        TemplateLibrary library,
        int x,
        int y,
        out Placement? removed)
    {
        for (var i = placements.Count - 1; i >= 0; i--)
        {
            var placement = placements[i];
            var template = library.Find(placement.TemplateId);
            if (template == null)
                continue;
            if (x < placement.X || y < placement.Y || x >= placement.X + template.Width || y >= placement.Y + template.Height)
                continue;
            removed = placement;
            placements.RemoveAt(i);
            return true;
        }

        removed = null;
        return false;
    }

    private static bool OverlapsAny(
        IReadOnlyList<Placement> existing,
        TemplateLibrary library,
        int x,
        int y,
        int width,
        int height,
        Placement? ignore)
    {
        foreach (var placement in existing)
        {
            if (ReferenceEquals(placement, ignore))
                continue;
            var other = library.Find(placement.TemplateId);
            if (other == null)
                continue;
            if (Overlaps(x, y, width, height, placement.X, placement.Y, other.Width, other.Height))
                return true;
        }

        return false;
    }
}
