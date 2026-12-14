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
        out string? error) =>
        CanPlaceIntoTemplate(host, library, stampId, x, y, MirrorMode.Four, out error);

    public static bool CanPlaceIntoTemplate(
        BlockTemplate host,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        MirrorMode mirror,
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

        if (host.Width == host.Height && !BlockSymmetry.LiesInOneWedge(x, y, stamp.Width, stamp.Height, host.Width, mirror))
        {
            error = mirror == MirrorMode.Four
                ? "Place the block inside one quadrant. It is mirrored to the other three."
                : "Place the block inside one wedge. It is mirrored to the others.";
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
        out string? error) =>
        TryPlaceIntoTemplate(host, library, stampId, x, y, MirrorMode.Four, out error);

    public static bool TryPlaceIntoTemplate(
        BlockTemplate host,
        TemplateLibrary library,
        string stampId,
        int x,
        int y,
        MirrorMode mirror,
        out string? error)
    {
        if (!CanPlaceIntoTemplate(host, library, stampId, x, y, mirror, out error))
            return false;

        var stamp = library.Find(stampId)!;
        var copies = host.Width == host.Height
            ? BlockSymmetry.StampCopies(x, y, stamp.Width, stamp.Height, host.Width, mirror)
            : new List<StampCopy> { new(x, y, stamp.Width, stamp.Height, 0) };
        for (var i = 0; i < copies.Count; i++)
        {
            for (var j = i + 1; j < copies.Count; j++)
            {
                if (Overlaps(copies[i].X, copies[i].Y, copies[i].Width, copies[i].Height, copies[j].X, copies[j].Y, copies[j].Width, copies[j].Height))
                {
                    error = "That block overlaps its mirror. Keep it off the dividing lines.";
                    return false;
                }
            }

            if (i > 0 && OverlapsAny(host.Children, library, copies[i].X, copies[i].Y, copies[i].Width, copies[i].Height, null))
            {
                error = "A mirrored copy overlaps another block.";
                return false;
            }
        }

        foreach (var copy in copies)
        {
            host.ClearCells(copy.X, copy.Y, copy.Width, copy.Height);
            host.AddChild(new Placement(stampId, copy.X, copy.Y, copy.Symmetry));
        }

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

        if (city.Infrastructure.Edges.Any(e=>e.Kind==InfrastructureKind.SurfaceRoad) &&
            city.Infrastructure.Links().Any(r=>r.Kind==InfrastructureKind.SurfaceRoad &&
                SurfaceRoad.CutsBlock(r,x,y,stamp.Width,stamp.Height)))
        {
            error = "Move or remove the surface road before building over it.";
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
        out string? error,
        bool zoned = false)
    {
        if (!CanPlaceIntoCity(city, library, stampId, x, y, out error))
            return false;

        var stamp = library.Find(stampId)!;
        if (city.Placements.Any(p => p.X == x && p.Y == y && p.TemplateId == stampId)) return true;
        int before = city.Placements.Count;
        RemoveOverlapping(city, library, x, y, stamp.Width, stamp.Height);
        var stock = BlockStock.Full(stamp.Stats,city.Year);
        city.Placements.Add(new Placement(stampId,x,y) { Stock = zoned ? stock.SetShares(0,0,0,0) : stock });
        if (city.Placements.Count <= before) city.PrunePerimeterRoads(library);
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
            var (width, height) = BlockSymmetry.OrientedSize(template.Width, template.Height, placement.Symmetry);
            if (x < placement.X || y < placement.Y || x >= placement.X + width || y >= placement.Y + height)
                continue;
            removed = placement;
            placements.RemoveAt(i);
            return true;
        }

        removed = null;
        return false;
    }

    private static void RemoveOverlapping(CityDocument city, TemplateLibrary library, int x, int y, int width, int height)
    {
        var placements = city.Placements;
        for (var i = placements.Count - 1; i >= 0; i--)
        {
            var placement = placements[i];
            var other = library.Find(placement.TemplateId);
            if (other == null)
                continue;
            var (otherWidth, otherHeight) = BlockSymmetry.OrientedSize(other.Width, other.Height, placement.Symmetry);
            if (Overlaps(x, y, width, height, placement.X, placement.Y, otherWidth, otherHeight))
            {
                if (placement.Stock is { } stock) city.Displaced = city.Displaced.Removed(stock);
                placements.RemoveAt(i);
            }
        }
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
            var (otherWidth, otherHeight) = BlockSymmetry.OrientedSize(other.Width, other.Height, placement.Symmetry);
            if (Overlaps(x, y, width, height, placement.X, placement.Y, otherWidth, otherHeight))
                return true;
        }

        return false;
    }
}
