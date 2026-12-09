using Godot;

namespace Megablock;

/// <summary>Small chooser shown beside a highway junction.</summary>
public partial class HighwayJunctionMenu : PanelContainer
{
    public event Action<int, int, HighwayJunctionKind>? Chosen;

    private VBoxContainer _rows = null!;
    private Rect2 _hit = new(-1, -1, 0, 0);

    public int NodeX { get; private set; }
    public int NodeY { get; private set; }

    public override void _Ready()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 20;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        _rows = new VBoxContainer();
        _rows.AddThemeConstantOverride("separation", 6);
        AddChild(_rows);
    }

    public void Open(int x, int y, int legs, HighwayJunctionKind current, Vector2 anchor, Vector2 bounds)
    {
        NodeX = x;
        NodeY = y;
        ClearRows();
        foreach (var kind in HighwayJunctions.Choices(legs))
            _rows.AddChild(MakeRow(kind, kind == current));

        var count = _rows.GetChildCount();
        CustomMinimumSize = new Vector2(228, 24 + count * 42 + Math.Max(0, count - 1) * 6);
        Size = CustomMinimumSize;
        var pos = anchor + new Vector2(18, -Size.Y * 0.5f);
        pos.X = Mathf.Clamp(pos.X, 8, Mathf.Max(8, bounds.X - Size.X - 8));
        pos.Y = Mathf.Clamp(pos.Y, 8, Mathf.Max(8, bounds.Y - Size.Y - 8));
        Position = pos;
        Size = CustomMinimumSize;
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        _hit = new Rect2(Position, Size);
    }

    public override void _Process(double delta)
    {
        if (!Visible)
            _hit = new Rect2(-1, -1, 0, 0);
    }

    public void Close()
    {
        if (Visible)
            _hit = new Rect2(Position, Size);
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public bool ContainsLocal(Vector2 local) =>
        (Visible && new Rect2(Position, Size).HasPoint(local)) || _hit.HasPoint(local);

    private void ClearRows()
    {
        while (_rows.GetChildCount() > 0)
        {
            var child = _rows.GetChild(0);
            _rows.RemoveChild(child);
            child.Free();
        }
    }

    private Button MakeRow(HighwayJunctionKind kind, bool current)
    {
        var button = UiKit.MakeButton("", toggle: false);
        button.ClipText = false;
        button.CustomMinimumSize = new Vector2(0, 42);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.Alignment = HorizontalAlignment.Left;
        if (current)
            button.AddThemeColorOverride("font_color", UiKit.Accent);

        var box = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.SetAnchorsPreset(LayoutPreset.FullRect);
        box.OffsetLeft = 8;
        box.OffsetRight = -8;
        box.AddThemeConstantOverride("separation", 8);
        box.Alignment = BoxContainer.AlignmentMode.Center;
        button.AddChild(box);

        box.AddChild(new JunctionIcon { Kind = kind });
        var label = new Label
        {
            Text = HighwayJunctions.Label(kind),
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", 16);
        label.AddThemeColorOverride("font_color", current ? UiKit.Accent : UiKit.Text);
        box.AddChild(label);

        button.Pressed += () =>
        {
            var chosenX = NodeX;
            var chosenY = NodeY;
            var chosen = kind;
            Close();
            Chosen?.Invoke(chosenX, chosenY, chosen);
        };
        return button;
    }
}

public partial class JunctionIcon : Control
{
    public HighwayJunctionKind Kind { get; set; }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(36, 36);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        var size = Size.X < 2 ? CustomMinimumSize : Size;
        var mid = size * 0.5f;
        var road = new Color(0.93f, 0.94f, 0.95f);
        var ramp = UiKit.Accent;
        switch (Kind)
        {
            case HighwayJunctionKind.Stack:
                DrawLine(new Vector2(4, mid.Y), new Vector2(size.X - 4, mid.Y), road, 1.7f);
                DrawLine(new Vector2(mid.X, 4), new Vector2(mid.X, size.Y - 4), road, 1.7f);
                DrawLine(new Vector2(mid.X + 4, mid.Y - 4), new Vector2(size.X - 5, 6), ramp, 1.6f);
                DrawLine(new Vector2(mid.X - 4, mid.Y - 4), new Vector2(5, 6), ramp, 1.6f);
                DrawLine(new Vector2(mid.X + 4, mid.Y + 4), new Vector2(size.X - 5, size.Y - 6), ramp, 1.6f);
                DrawLine(new Vector2(mid.X - 4, mid.Y + 4), new Vector2(5, size.Y - 6), ramp, 1.6f);
                break;
            case HighwayJunctionKind.Cloverleaf:
                DrawLine(new Vector2(4, mid.Y), new Vector2(size.X - 4, mid.Y), road, 1.7f);
                DrawLine(new Vector2(mid.X, 4), new Vector2(mid.X, size.Y - 4), road, 1.7f);
                DrawArc(new Vector2(mid.X + 8, mid.Y - 8), 5.5f, 0, Mathf.Tau, 16, ramp, 1.5f);
                DrawArc(new Vector2(mid.X - 8, mid.Y - 8), 5.5f, 0, Mathf.Tau, 16, ramp, 1.5f);
                DrawArc(new Vector2(mid.X + 8, mid.Y + 8), 5.5f, 0, Mathf.Tau, 16, ramp, 1.5f);
                DrawArc(new Vector2(mid.X - 8, mid.Y + 8), 5.5f, 0, Mathf.Tau, 16, ramp, 1.5f);
                break;
            case HighwayJunctionKind.Trumpet:
                DrawLine(new Vector2(4, mid.Y), new Vector2(size.X - 4, mid.Y), road, 1.7f);
                DrawLine(new Vector2(mid.X, mid.Y), new Vector2(mid.X, size.Y - 4), road, 1.7f);
                DrawArc(new Vector2(mid.X - 7, mid.Y - 6), 6f, 0, Mathf.Tau, 18, ramp, 1.5f);
                break;
            default:
                DrawLine(new Vector2(4, mid.Y), new Vector2(size.X - 4, mid.Y), road, 2.4f);
                DrawLine(new Vector2(mid.X, 4), new Vector2(mid.X, mid.Y - 5), road, 1.7f);
                DrawLine(new Vector2(mid.X, mid.Y + 5), new Vector2(mid.X, size.Y - 4), road, 1.7f);
                break;
        }
    }
}
