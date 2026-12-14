using System.IO.Compression;

namespace Megablock.RoadPreview;

/// <summary>
/// Renders the same road picture the block editor bakes, for a handful of crossings.
/// </summary>
public static class Program
{
    public static void Main()
    {
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "out"));
        Directory.CreateDirectory(output);

        const int ppc = 16;
        const int size = 16;
        Save(output, "01-horizontal", ppc, Stroke(size, (1, 8, 14, 8, 1)));
        Save(output, "02-diagonal", ppc, Stroke(size, (2, 2, 12, 12, 1)));
        Save(output, "03-tee", ppc, Stroke(size, (1, 8, 14, 8, 1), (3, 3, 8, 8, 1)));
        Save(output, "04-plus", ppc, Stroke(size, (1, 8, 14, 8, 1), (8, 1, 8, 14, 1)));
        Save(output, "05-x", ppc, Stroke(size, (2, 2, 12, 12, 1), (2, 12, 12, 2, 1)));
        Save(output, "06-tee-two", ppc, Stroke(size, (1, 7, 14, 7, 2), (2, 2, 8, 8, 2)));
        Save(output, "07-x-two", ppc, Stroke(size, (1, 1, 12, 12, 2), (1, 14, 12, 2, 2)));
        Save(output, "08-tee-end", ppc, Stroke(size, (1, 8, 14, 8, 1), (4, 4, 8, 8, 1)));
        Save(output, "09-mirrored", ppc, MirroredWedge());
        Save(output, "10-cross-vertical", ppc, Stroke(size, (8, 1, 8, 14, 2), (1, 1, 14, 14, 2)));
        SaveZoom(output, "10-zoom", ppc, Stroke(size, (8, 1, 8, 14, 2), (1, 1, 14, 14, 2)), 6, 5, 13, 12);
        Save(output, "11-cross-vertical-one", ppc, Stroke(size, (8, 1, 8, 14, 1), (1, 1, 14, 14, 1)));
        SaveDressed(output, "13-elbow-sidewalk", ppc, Stroke(size, (2, 2, 10, 10, 2), (10, 10, 10, 15, 2)));
        SaveDressed(output, "14-tee-sidewalk", ppc, Stroke(size, (8, 1, 8, 15, 2), (1, 1, 8, 8, 2)));
        SaveDressed(output, "15-cross-sidewalk", ppc, Stroke(size, (1, 8, 15, 8, 2), (1, 1, 15, 15, 2)));
        SaveDressed(output, "16-other-diagonal", ppc, Stroke(size, (1, 8, 15, 8, 2), (1, 15, 15, 1, 2)));
        SaveDressed(output, "17-wide-stem", ppc, Stroke(size, (1, 8, 15, 8, 1), (2, 2, 8, 8, 2)));
        SaveDressed(output, "18-square", ppc, Stroke(size, (1, 8, 15, 8, 2), (8, 1, 8, 15, 2)));
        SaveDressed(output, "19-stub-elbow", ppc, Stroke(size, (1, 2, 15, 2, 2), (6, 2, 6, 8, 2), (6, 8, 2, 12, 2), (10, 2, 10, 8, 2), (10, 8, 14, 12, 2)));
        SaveDressed(output, "20-elbow-gap", 28, Stroke(14, (5, 1, 5, 7, 2), (5, 7, 12, 13, 2)));
        SaveDressed(output, "21-fork", ppc, Stroke(size, (8, 8, 8, 15, 2), (8, 8, 1, 1, 2), (8, 8, 15, 1, 2)));
        Save(output, "22-fork-wide", 24, Stroke(20, (10, 10, 10, 19, 2), (10, 10, 1, 1, 2), (10, 10, 19, 1, 2)));
        var zoned = ZonedDiagonal(size);
        Save(output, "12-zone-edge", ppc, zoned);
        SavePixels(output, "12-zone-pixels", 4, zoned, 2, 0, 10, 8);
        Console.WriteLine(output);
    }

    private static BlockTemplate Stroke(int size, params (int X0, int Y0, int X1, int Y1, int Lanes)[] strokes)
    {
        var block = new BlockTemplate("preview", "Preview", size, size);
        foreach (var stroke in strokes)
        {
            if (RoadGeometry.TryLine(stroke.X0, stroke.Y0, stroke.X1, stroke.Y1, size, size, RoadGeometry.ThicknessMeters(stroke.Lanes), out var line))
                block.AddRoad(line);
        }

        return block;
    }

    private static BlockTemplate ZonedDiagonal(int size)
    {
        var block = Stroke(size, (2, 2, 12, 12, 1));
        for (var i = 2; i <= 12; i++)
        {
            for (var depth = 1; depth <= 4; depth++)
                PaintBuilding(block, i, i - depth);
        }

        return block;
    }

    private static void PaintBuilding(BlockTemplate block, int x, int y)
    {
        if (block.InBounds(x, y))
            block.SetCell(x, y, Cell.Building(1, BuildingUse.Residential));
    }

    private static BlockTemplate MirroredWedge()
    {
        const int size = 32;
        var block = new BlockTemplate("wedge", "Wedge", size, size);
        foreach (var stroke in new (int, int, int, int, int)[] { (2, 12, 10, 12, 1), (4, 12, 10, 6, 1) })
        {
            if (RoadGeometry.TryLine(stroke.Item1, stroke.Item2, stroke.Item3, stroke.Item4, size, size, RoadGeometry.ThicknessMeters(stroke.Item5), out var line)
                && BlockSymmetry.IsEditableVertex(line.X0, line.Y0, size)
                && BlockSymmetry.IsEditableVertex(line.X1, line.Y1, size))
                block.AddRoad(line);
        }

        BlockSymmetry.Reflect(block);
        return block;
    }

    private static void SavePixels(string directory, string name, int pixelsPerCell, BlockTemplate block, int x0, int y0, int x1, int y1)
    {
        var library = new TemplateLibrary();
        library.Add(block);
        var pixels = TemplateImage.Bake(block, library, pixelsPerCell);
        var imageWidth = block.Width * pixelsPerCell;
        var lines = new List<string>();
        for (var y = y0 * pixelsPerCell; y < y1 * pixelsPerCell; y++)
        {
            var line = "";
            for (var x = x0 * pixelsPerCell; x < x1 * pixelsPerCell; x++)
            {
                var pixel = pixels[y * imageWidth + x];
                line += pixel == CellPalette.Residential ? "R" : pixel == CellPalette.Road ? "#" : pixel == CellPalette.Intersection ? "Y" : ".";
            }

            lines.Add(line);
        }

        File.WriteAllText(Path.Combine(directory, name + ".txt"), string.Join(Environment.NewLine, lines));
    }

    private static void SaveZoom(string directory, string name, int pixelsPerCell, BlockTemplate block, int x0, int y0, int x1, int y1)
    {
        var library = new TemplateLibrary();
        library.Add(block);
        var pixels = TemplateImage.Bake(block, library, pixelsPerCell);
        var imageWidth = block.Width * pixelsPerCell;
        var lines = new List<string>();
        for (var y = y0 * pixelsPerCell; y < y1 * pixelsPerCell; y += 2)
        {
            var line = "";
            for (var x = x0 * pixelsPerCell; x < x1 * pixelsPerCell; x += 2)
            {
                var pixel = pixels[y * imageWidth + x];
                line += pixel == CellPalette.Intersection ? "Y" : pixel == CellPalette.Road ? "#" : ".";
            }

            lines.Add(line);
        }

        File.WriteAllText(Path.Combine(directory, name + ".txt"), string.Join(Environment.NewLine, lines));
    }

    private static void SaveDressed(string directory, string name, int pixelsPerCell, BlockTemplate block)
    {
        var dressed = new BlockTemplate(block.Id, block.Name, block.Width, block.Height);
        foreach (var road in block.Roads)
            dressed.AddRoad(road with { DesignId = "walk" });
        var library = new TemplateLibrary();
        library.Add(dressed);
        var sidewalks = new Dictionary<string, SidewalkDepth> { ["walk"] = new(0.55f, 0.55f) };
        var pixels = TemplateImage.Bake(dressed, library, pixelsPerCell, sidewalks: sidewalks);
        DrawGrid(pixels, dressed.Width * pixelsPerCell, dressed.Height * pixelsPerCell, pixelsPerCell);
        var path = Path.Combine(directory, name + ".png");
        Png.Write(path, pixels, dressed.Width * pixelsPerCell, dressed.Height * pixelsPerCell);
        Console.WriteLine(path);
    }

    private static void Save(string directory, string name, int pixelsPerCell, BlockTemplate block)
    {
        var library = new TemplateLibrary();
        library.Add(block);
        var pixels = TemplateImage.Bake(block, library, pixelsPerCell);
        DrawGrid(pixels, block.Width * pixelsPerCell, block.Height * pixelsPerCell, pixelsPerCell);
        var path = Path.Combine(directory, name + ".png");
        Png.Write(path, pixels, block.Width * pixelsPerCell, block.Height * pixelsPerCell);
        var report = Silhouette(pixels, block.Width, block.Height, pixelsPerCell)
            + Environment.NewLine
            + "lines " + string.Join(" | ", block.Roads.Select(road => $"{road.X0},{road.Y0}->{road.X1},{road.Y1} {road.ThicknessMeters:0.0}m"))
            + Environment.NewLine
            + "junctions " + string.Join(" ", RoadGeometry.Junctions(block.Roads).Select(mark => $"{mark.X:0},{mark.Y:0}"));
        File.WriteAllText(Path.Combine(directory, name + ".txt"), report);
        Console.WriteLine(path);
    }

    private static string Silhouette(Rgba[] pixels, int cellsWide, int cellsHigh, int pixelsPerCell)
    {
        var lines = new List<string>();
        for (var y = 0; y < cellsHigh; y++)
        {
            var line = "";
            for (var x = 0; x < cellsWide; x++)
            {
                var filled = 0;
                var total = pixelsPerCell * pixelsPerCell;
                for (var py = 0; py < pixelsPerCell; py++)
                {
                    for (var px = 0; px < pixelsPerCell; px++)
                    {
                        var pixel = pixels[(y * pixelsPerCell + py) * (cellsWide * pixelsPerCell) + x * pixelsPerCell + px];
                        if (pixel == CellPalette.Road || pixel == CellPalette.Intersection)
                            filled++;
                    }
                }

                line += filled == 0 ? "." : filled > total * 0.85 ? "#" : filled > total * 0.45 ? "+" : "-";
            }

            if (line.Contains('#') || line.Contains('+') || line.Contains('-'))
                lines.Add(y.ToString("00") + " " + line);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static void DrawGrid(Rgba[] pixels, int width, int height, int step)
    {
        var line = new Rgba(70, 76, 90, 255);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (x % step != 0 && y % step != 0)
                    continue;
                var index = y * width + x;
                if (pixels[index] == CellPalette.Empty)
                    pixels[index] = line;
            }
        }
    }
}

internal static class Png
{
    public static void Write(string path, Rgba[] pixels, int width, int height)
    {
        using var output = File.Create(path);
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Chunk(output, "IHDR", Header(width, height));
        Chunk(output, "IDAT", Image(pixels, width, height));
        Chunk(output, "IEND", Array.Empty<byte>());
    }

    private static byte[] Header(int width, int height)
    {
        var data = new byte[13];
        WriteInt(data, 0, width);
        WriteInt(data, 4, height);
        data[8] = 8;
        data[9] = 6;
        return data;
    }

    private static byte[] Image(Rgba[] pixels, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var pixel = pixels[y * width + x];
                    var offset = 1 + x * 4;
                    row[offset] = pixel.R;
                    row[offset + 1] = pixel.G;
                    row[offset + 2] = pixel.B;
                    row[offset + 3] = pixel.A;
                }

                zlib.Write(row);
            }
        }

        return raw.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        WriteInt(length, 0, data.Length);
        output.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = Crc(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        WriteInt(crcBytes, 0, crc);
        output.Write(crcBytes);
    }

    private static int Crc(byte[] type, byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var part in new[] { type, data })
        {
            foreach (var value in part)
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return (int)~crc;
    }

    private static void WriteInt(Span<byte> target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }
}
