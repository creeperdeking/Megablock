using Godot;

namespace Megablock;

public partial class StampOverlay : Node2D
{
    public WorldCanvas? Canvas { get; set; }

    public override void _Draw()
    {
        Canvas?.DrawGhost(this);
    }
}
