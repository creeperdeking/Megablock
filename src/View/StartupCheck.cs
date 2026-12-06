using Godot;

namespace Megablock;

public static class StartupCheck
{
    public static void Run()
    {
        var library = new TemplateLibrary();
        var block = new BlockTemplate("check", "Check", 2, 1);
        block.SetCell(0, 0, Cell.Building(3, BuildingUse.Residential));
        block.SetCell(1, 0, Cell.Road);
        library.Add(block);

        var pixels = TemplateImage.Bake(block, library, 1);
        var image = Image.CreateFromData(2, 1, false, Image.Format.Rgba8, TemplateImage.ToBytes(pixels));
        var read = image.GetPixel(0, 0);
        var expected = pixels[0];
        if (Mathf.Abs(read.R - expected.R / 255f) > 0.02f || Mathf.Abs(read.G - expected.G / 255f) > 0.02f)
            throw new InvalidOperationException("Baked block texture did not round-trip through an image.");

        var mesh = CityMeshBuilder.Build(new[] { new Placement(block.Id, 3, 4) }, block.Width, block.Height, ViewScale.CellPixels);
        var arrays = mesh.SurfaceGetArrays(0);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        if (vertices.Length != 6)
            throw new InvalidOperationException($"City mesh should hold one quad, got {vertices.Length} vertices.");
    }
}
