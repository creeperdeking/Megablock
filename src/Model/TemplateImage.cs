namespace Megablock;

/// <summary>
/// Bakes a template, including stamped children, into one RGBA image.
/// The city view draws that image once per placement.
/// </summary>
public static class TemplateImage
{
    public static Rgba[] Bake(BlockTemplate template, TemplateLibrary library, int pixelsPerCell)
    {
        if (pixelsPerCell < 1)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerCell));
        return Bake(template, library, pixelsPerCell, new HashSet<string>());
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

    private static Rgba[] Bake(BlockTemplate template, TemplateLibrary library, int pixelsPerCell, HashSet<string> visiting)
    {
        var width = template.Width * pixelsPerCell;
        var height = template.Height * pixelsPerCell;
        var pixels = new Rgba[width * height];
        Fill(pixels, CellPalette.Empty);

        if (!visiting.Add(template.Id))
            return pixels;

        try
        {
            for (var y = 0; y < template.Height; y++)
            {
                for (var x = 0; x < template.Width; x++)
                {
                    var cell = template.Get(x, y);
                    if (cell.Kind == CellKind.Empty)
                        continue;
                    PaintCell(pixels, width, x * pixelsPerCell, y * pixelsPerCell, pixelsPerCell, cell);
                }
            }

            foreach (var child in template.Children)
            {
                var stamped = library.Find(child.TemplateId);
                if (stamped == null)
                    continue;
                var childPixels = Bake(stamped, library, pixelsPerCell, visiting);
                Blit(
                    pixels,
                    width,
                    height,
                    childPixels,
                    stamped.Width * pixelsPerCell,
                    stamped.Height * pixelsPerCell,
                    child.X * pixelsPerCell,
                    child.Y * pixelsPerCell);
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
        if (cell.Kind == CellKind.Intersection && pixelsPerCell >= 4)
        {
            FillRect(pixels, imageWidth, originX, originY, pixelsPerCell, pixelsPerCell, CellPalette.Road);
            var inner = Math.Max(1, pixelsPerCell / 2);
            var offset = (pixelsPerCell - inner) / 2;
            FillRect(pixels, imageWidth, originX + offset, originY + offset, inner, inner, CellPalette.Intersection);
            return;
        }

        FillRect(pixels, imageWidth, originX, originY, pixelsPerCell, pixelsPerCell, CellPalette.For(cell));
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

    private static void Blit(
        Rgba[] dest,
        int destWidth,
        int destHeight,
        Rgba[] src,
        int srcWidth,
        int srcHeight,
        int destX,
        int destY)
    {
        for (var y = 0; y < srcHeight; y++)
        {
            var dy = destY + y;
            if (dy < 0 || dy >= destHeight)
                continue;
            for (var x = 0; x < srcWidth; x++)
            {
                var dx = destX + x;
                if (dx < 0 || dx >= destWidth)
                    continue;
                dest[dy * destWidth + dx] = src[y * srcWidth + x];
            }
        }
    }
}
