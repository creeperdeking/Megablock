namespace Megablock;

/// <summary>
/// Bakes a template, including stamped children, into one RGBA image.
/// The city view draws that image once per placement.
/// </summary>
public static class TemplateImage
{
    public static Rgba[] Bake(BlockTemplate template, TemplateLibrary library, int pixelsPerCell, IReadOnlyDictionary<string, RoadTile>? roads = null, IReadOnlyDictionary<string, SidewalkDepth>? sidewalks = null)
    {
        if (pixelsPerCell < 1)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerCell));
        return Bake(template, library, pixelsPerCell, roads, sidewalks, new HashSet<string>());
    }

    public static byte[] ToBytes(Rgba[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (var i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].R;
            bytes[i * 4 + 1] = pixels[i].G;
            bytes[i * 4 + 2] = pixels[i].B;
            bytes[i * 4 + 3] = pixels[i].A;
        }

        return bytes;
    }

    private static Rgba[] Bake(BlockTemplate template, TemplateLibrary library, int pixelsPerCell, IReadOnlyDictionary<string, RoadTile>? roads, IReadOnlyDictionary<string, SidewalkDepth>? sidewalks, HashSet<string> visiting)
    {
        var width = template.Width * pixelsPerCell;
        var height = template.Height * pixelsPerCell;
        var pixels = new Rgba[width * height];
        Fill(pixels, CellPalette.Empty);

        if (!visiting.Add(template.Id))
            return pixels;

        try
        {
            foreach (var filled in template.FilledZones())
                PaintZone(pixels, width, height, filled, pixelsPerCell);
            foreach (var (cell, polygon) in RoadGeometry.Pieces(template))
                PaintPolygon(pixels, width, height, polygon, pixelsPerCell, CellPalette.For(cell));

            foreach (var survey in template.Surveys)
                PaintSurvey(pixels, width, height, survey, template.Roads, pixelsPerCell);
            foreach (var joint in RoadGeometry.Joints(template.Roads))
                PaintJoint(pixels, width, height, joint, template.Roads, pixelsPerCell, roads);
            var dress = new SidewalkDepth[template.Roads.Count];
            for (var i = 0; i < template.Roads.Count; i++)
            {
                var id = template.Roads[i].DesignId;
                if (id != null && sidewalks != null && sidewalks.TryGetValue(id, out var depth))
                    dress[i] = depth;
            }

            IntersectionLayout.Plan(template.Roads, dress, out var slices, out var openings, out var corners);
            foreach (var opening in openings)
            {
                if (!opening.Cover)
                    PaintPolygon(pixels, width, height, opening.Polygon, pixelsPerCell, CellPalette.Road);
            }

            foreach (var slice in slices)
            {
                if (slice.IsShoulder)
                    PaintShoulder(pixels, width, height, template.Roads[slice.Road], pixelsPerCell, roads, slice);
                else
                    PaintRoad(pixels, width, height, template.Roads[slice.Road], pixelsPerCell, roads, slice.Pos0, slice.Neg0, slice.Pos1, slice.Neg1);
            }

            foreach (var corner in corners)
                PaintPolygon(pixels, width, height, corner.Polygon, pixelsPerCell, CellPalette.Sidewalk);
            foreach (var opening in openings)
                PaintPolygon(pixels, width, height, opening.Polygon, pixelsPerCell, CellPalette.Road);

            foreach (var (linkX, linkY) in RoadGeometry.ExternalConnections(template.Width, template.Height))
                PaintDisc(pixels, width, height, linkX, linkY, 0.32f, pixelsPerCell, CellPalette.BorderLink);
            foreach (var (linkX, linkY) in RoadGeometry.BorderConnections(template.Roads, template.Width, template.Height))
                PaintDisc(pixels, width, height, linkX, linkY, 0.32f, pixelsPerCell, CellPalette.BorderLink);

            foreach (var child in template.Children)
            {
                var stamped = library.Find(child.TemplateId);
                if (stamped == null)
                    continue;
                var childPixels = Bake(stamped, library, pixelsPerCell, roads, sidewalks, visiting);
                BlitOriented(
                    pixels,
                    width,
                    height,
                    childPixels,
                    stamped.Width * pixelsPerCell,
                    stamped.Height * pixelsPerCell,
                    child.X * pixelsPerCell,
                    child.Y * pixelsPerCell,
                    child.Symmetry);
            }
        }
        finally
        {
            visiting.Remove(template.Id);
        }

        return pixels;
    }

    private static void PaintCell(Rgba[] pixels, int imageWidth, int originX, int originY, int pixelsPerCell, Cell cell)
    {
        var color = cell.Kind == CellKind.Intersection ? CellPalette.Road : CellPalette.For(cell);
        FillRect(pixels, imageWidth, originX, originY, pixelsPerCell, pixelsPerCell, color);
    }

    private static void PaintZone(Rgba[] pixels, int imageWidth, int imageHeight, FilledZone zone, int pixelsPerCell)
    {
        var color = CellPalette.For(Cell.Building(zone.Floors, zone.Use));
        var minX = zone.Face.Outer.Min(point => point.X);
        var maxX = zone.Face.Outer.Max(point => point.X);
        var minY = zone.Face.Outer.Min(point => point.Y);
        var maxY = zone.Face.Outer.Max(point => point.Y);
        var x0 = Math.Max(0, (int)Math.Floor(minX * pixelsPerCell));
        var y0 = Math.Max(0, (int)Math.Floor(minY * pixelsPerCell));
        var x1 = Math.Min(imageWidth - 1, (int)Math.Ceiling(maxX * pixelsPerCell) - 1);
        var y1 = Math.Min(imageHeight - 1, (int)Math.Ceiling(maxY * pixelsPerCell) - 1);
        for (var py = y0; py <= y1; py++)
        {
            for (var px = x0; px <= x1; px++)
            {
                var x = (px + 0.5f) / pixelsPerCell;
                var y = (py + 0.5f) / pixelsPerCell;
                if (zone.Face.Contains(x, y))
                    pixels[py * imageWidth + px] = color;
            }
        }
    }

    private static void PaintSurvey(Rgba[] pixels, int imageWidth, int imageHeight, SurveyLine line, IReadOnlyList<RoadLine> roads, int pixelsPerCell)
    {
        if (!SurveyGeometry.TryVisible(line, roads, out var x0, out var y0, out var x1, out var y1))
            return;
        var color = new Rgba(242, 158, 72, 255);
        const float pad = 0.2f;
        var minX = Math.Min(x0, x1);
        var maxX = Math.Max(x0, x1);
        var minY = Math.Min(y0, y1);
        var maxY = Math.Max(y0, y1);
        var left = Math.Max(0, (int)Math.Floor((minX - pad) * pixelsPerCell));
        var top = Math.Max(0, (int)Math.Floor((minY - pad) * pixelsPerCell));
        var right = Math.Min(imageWidth - 1, (int)Math.Ceiling((maxX + pad) * pixelsPerCell));
        var bottom = Math.Min(imageHeight - 1, (int)Math.Ceiling((maxY + pad) * pixelsPerCell));
        for (var py = top; py <= bottom; py++)
        {
            for (var px = left; px <= right; px++)
            {
                var x = (px + 0.5f) / pixelsPerCell;
                var y = (py + 0.5f) / pixelsPerCell;
                if (DistanceToSegment(x, y, x0, y0, x1, y1) <= 0.12f)
                    pixels[py * imageWidth + px] = color;
            }
        }
    }

    private static float DistanceToSegment(float x, float y, float x0, float y0, float x1, float y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var length = dx * dx + dy * dy;
        if (length < 1e-6f)
            return MathF.Sqrt((x - x0) * (x - x0) + (y - y0) * (y - y0));
        var t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / length, 0f, 1f);
        var px = x0 + t * dx - x;
        var py = y0 + t * dy - y;
        return MathF.Sqrt(px * px + py * py);
    }

    private static void PaintJoint(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        RoadGeometry.Joint joint,
        IReadOnlyList<RoadLine> roads,
        int pixelsPerCell,
        IReadOnlyDictionary<string, RoadTile>? tiles)
    {
        RoadLine? widest = null;
        foreach (var road in roads)
        {
            if (!RoadPattern.OnCenterline(road, (int)MathF.Round(joint.X), (int)MathF.Round(joint.Y)))
                continue;
            if (widest == null || road.HalfWidthCells > widest.Value.HalfWidthCells)
                widest = road;
        }

        if (widest is { } source
            && source.DesignId != null
            && tiles != null
            && tiles.TryGetValue(source.DesignId, out var tile)
            && RoadPattern.TryAxes(source, out var length, out var ax, out var ay, out var px, out var py))
        {
            RoadPattern.Map(source, joint.X, joint.Y, tile.PeriodMeters, length, ax, ay, px, py, out _, out var v);
            PaintDisc(pixels, imageWidth, imageHeight, joint.X, joint.Y, joint.RadiusCells, pixelsPerCell, (x, y) =>
            {
                RoadPattern.Map(source, x, y, tile.PeriodMeters, length, ax, ay, px, py, out var u, out _);
                return tile.Sample(u, v);
            });
            return;
        }

        PaintDisc(pixels, imageWidth, imageHeight, joint.X, joint.Y, joint.RadiusCells, pixelsPerCell, CellPalette.Road);
    }

    private static void PaintRoad(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        RoadLine road,
        int pixelsPerCell,
        IReadOnlyDictionary<string, RoadTile>? tiles,
        float pos0,
        float neg0,
        float pos1,
        float neg1)
    {
        if (!RoadPattern.TryAxes(road, out var length, out var ax, out var ay, out var px, out var py))
            return;
        var half = road.HalfWidthCells;
        (float X, float Y) At(float along, float side) => (
            road.X0 + ax * along + px * side,
            road.Y0 + ay * along + py * side);
        var corners = new[] { At(pos0, half), At(pos1, half), At(neg1, -half), At(neg0, -half) };
        if (road.DesignId != null
            && tiles != null
            && tiles.TryGetValue(road.DesignId, out var tile))
        {
            PaintPolygon(pixels, imageWidth, imageHeight, corners, pixelsPerCell, (x, y) =>
            {
                RoadPattern.Map(road, x, y, tile.PeriodMeters, length, ax, ay, px, py, out var u, out var v);
                return tile.Sample(u, v);
            });
            return;
        }

        PaintPolygon(pixels, imageWidth, imageHeight, corners, pixelsPerCell, CellPalette.Road);
    }

    private static void PaintShoulder(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        RoadLine road,
        int pixelsPerCell,
        IReadOnlyDictionary<string, RoadTile>? tiles,
        RoadSlice slice)
    {
        if (!RoadPattern.TryAxes(road, out var length, out var ax, out var ay, out var px, out var py))
            return;
        (float X, float Y) At(float along, float side) => (
            road.X0 + ax * along + px * side,
            road.Y0 + ay * along + py * side);
        var corners = new[]
        {
            At(slice.Along0, slice.NearAcross),
            At(slice.Along1, slice.NearAcross),
            At(slice.Along1, slice.FarAcross),
        };
        if (road.DesignId != null
            && tiles != null
            && tiles.TryGetValue(road.DesignId, out var tile))
        {
            PaintPolygon(pixels, imageWidth, imageHeight, corners, pixelsPerCell, (x, y) =>
            {
                RoadPattern.Map(road, x, y, tile.PeriodMeters, length, ax, ay, px, py, out var u, out var v);
                return tile.Sample(u, v);
            });
            return;
        }

        PaintPolygon(pixels, imageWidth, imageHeight, corners, pixelsPerCell, CellPalette.Road);
    }

    private static void PaintPolygon(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        (float X, float Y)[] polygon,
        int pixelsPerCell,
        Rgba color) =>
        PaintPolygon(pixels, imageWidth, imageHeight, polygon, pixelsPerCell, (_, _) => color);

    private static void PaintPolygon(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        (float X, float Y)[] polygon,
        int pixelsPerCell,
        Func<float, float, Rgba> color)
    {
        if (polygon.Length < 3)
            return;
        var minX = polygon.Min(point => point.X);
        var maxX = polygon.Max(point => point.X);
        var minY = polygon.Min(point => point.Y);
        var maxY = polygon.Max(point => point.Y);
        var x0 = Math.Max(0, (int)Math.Floor(minX * pixelsPerCell));
        var y0 = Math.Max(0, (int)Math.Floor(minY * pixelsPerCell));
        var x1 = Math.Min(imageWidth - 1, (int)Math.Ceiling(maxX * pixelsPerCell) - 1);
        var y1 = Math.Min(imageHeight - 1, (int)Math.Ceiling(maxY * pixelsPerCell) - 1);
        for (var py = y0; py <= y1; py++)
        {
            for (var px = x0; px <= x1; px++)
            {
                var x = (px + 0.5f) / pixelsPerCell;
                var y = (py + 0.5f) / pixelsPerCell;
                if (RoadGeometry.ContainsPoint(polygon, x, y))
                    pixels[py * imageWidth + px] = color(x, y);
            }
        }
    }

    private static void PaintDisc(Rgba[] pixels, int imageWidth, int imageHeight, float centerX, float centerY, float radiusCells, int pixelsPerCell, Rgba color) =>
        PaintDisc(pixels, imageWidth, imageHeight, centerX, centerY, radiusCells, pixelsPerCell, (_, _) => color);

    private static void PaintDisc(
        Rgba[] pixels,
        int imageWidth,
        int imageHeight,
        float centerX,
        float centerY,
        float radiusCells,
        int pixelsPerCell,
        Func<float, float, Rgba> color)
    {
        var radius = radiusCells * pixelsPerCell;
        var x0 = Math.Max(0, (int)Math.Floor((centerX - radiusCells) * pixelsPerCell));
        var y0 = Math.Max(0, (int)Math.Floor((centerY - radiusCells) * pixelsPerCell));
        var x1 = Math.Min(imageWidth - 1, (int)Math.Ceiling((centerX + radiusCells) * pixelsPerCell));
        var y1 = Math.Min(imageHeight - 1, (int)Math.Ceiling((centerY + radiusCells) * pixelsPerCell));
        var cx = centerX * pixelsPerCell;
        var cy = centerY * pixelsPerCell;
        for (var py = y0; py <= y1; py++)
        {
            for (var px = x0; px <= x1; px++)
            {
                var dx = px + 0.5f - cx;
                var dy = py + 0.5f - cy;
                if (dx * dx + dy * dy > radius * radius)
                    continue;
                var x = (px + 0.5f) / pixelsPerCell;
                var y = (py + 0.5f) / pixelsPerCell;
                pixels[py * imageWidth + px] = color(x, y);
            }
        }
    }

    private static void Fill(Rgba[] pixels, Rgba color)
    {
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = color;
    }

    private static void FillRect(Rgba[] pixels, int imageWidth, int x, int y, int width, int height, Rgba color)
    {
        var imageHeight = pixels.Length / imageWidth;
        for (var row = 0; row < height; row++)
        {
            var dy = y + row;
            if (dy < 0 || dy >= imageHeight)
                continue;
            for (var col = 0; col < width; col++)
            {
                var dx = x + col;
                if (dx < 0 || dx >= imageWidth)
                    continue;
                pixels[dy * imageWidth + dx] = color;
            }
        }
    }

    private static void BlitOriented(
        Rgba[] dest,
        int destWidth,
        int destHeight,
        Rgba[] src,
        int srcWidth,
        int srcHeight,
        int destX,
        int destY,
        int symmetry)
    {
        for (var y = 0; y < srcHeight; y++)
        {
            for (var x = 0; x < srcWidth; x++)
            {
                var (dx, dy) = BlockSymmetry.MapPixel(x, y, srcWidth, srcHeight, symmetry);
                var targetX = destX + dx;
                var targetY = destY + dy;
                if (targetX < 0 || targetY < 0 || targetX >= destWidth || targetY >= destHeight)
                    continue;
                dest[targetY * destWidth + targetX] = src[y * srcWidth + x];
            }
        }
    }
}
