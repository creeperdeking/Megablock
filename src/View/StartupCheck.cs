using Godot;

namespace Megablock;

public static class StartupCheck
{
    public static void Run()
    {
        var mesh = CityMeshBuilder.Build([new Placement(3, 4)], ViewScale.CellPixels);
        var arrays = mesh.SurfaceGetArrays(0);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        if (vertices.Length != 6)
            throw new InvalidOperationException($"City mesh should hold one quad, got {vertices.Length} vertices.");
    }
}
