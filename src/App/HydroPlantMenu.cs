using System.Globalization;
using Godot;

namespace Megablock;

/// <summary>Sets the power of a hydro plant and shows the head and the flow that power needs.</summary>
public partial class HydroPlantMenu : PanelContainer
{
    public event Action<int, int, float>? PowerChanged;

    private VBoxContainer _rows = null!;
    private SpinBox _power = null!;
    private Label _difference = null!;
    private Label _flow = null!;
    private bool _syncing;
    private float? _head;
    private int _plantX;
    private int _plantY;

    public override void _Ready()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 20;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        _rows = new VBoxContainer();
        _rows.AddThemeConstantOverride("separation", 4);
        AddChild(_rows);
    }

    public void Open(HydroPlant plant, HydroReport report, Vector2 anchor, Vector2 bounds)
    {
        _plantX = plant.X;
        _plantY = plant.Y;
        _head = report.DifferenceMeters;
        if (_rows.GetChildCount() == 0)
            Build();

        _difference.Text = report.Note ?? DifferenceText(report.DifferenceMeters);
        _syncing = true;
        _power.Value = report.PowerMegawatts;
        _syncing = false;
        _flow.Text = FlowText(report.FlowCubicMetersPerSecond);
        CustomMinimumSize = new Vector2(280, 168);
        Size = CustomMinimumSize;
        var pos = anchor + new Vector2(18, 18);
        pos.X = Mathf.Clamp(pos.X, 8, Mathf.Max(8, bounds.X - Size.X - 8));
        pos.Y = Mathf.Clamp(pos.Y, 8, Mathf.Max(8, bounds.Y - Size.Y - 8));
        Position = pos;
        Size = CustomMinimumSize;
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public void Close()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public bool ContainsLocal(Vector2 local) =>
        Visible && new Rect2(Position, Size).HasPoint(local);

    private void Build()
    {
        _rows.AddChild(Line("Hydro powerplant", accent: true));
        _difference = Line("", accent: false);
        _rows.AddChild(_difference);
        _rows.AddChild(Line("Maximum power", accent: false));
        _power = new SpinBox
        {
            MinValue = 0,
            MaxValue = 5000,
            Step = 1,
            Rounded = true,
            Suffix = " MW",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _power.ValueChanged += OnPower;
        _rows.AddChild(_power);
        _flow = Line("", accent: false);
        _rows.AddChild(_flow);
    }

    private void OnPower(double value)
    {
        if (_syncing)
            return;
        float? flow = _head is float head && head > 0f
            ? HydroPower.Flow((float)value * 1_000_000f, head)
            : null;
        _flow.Text = FlowText(flow);
        PowerChanged?.Invoke(_plantX, _plantY, (float)value);
    }

    private static string DifferenceText(float? meters)
    {
        if (meters is not float value)
            return "Altitude difference —";
        return $"Altitude difference {(int)MathF.Round(value)} m";
    }

    private static string FlowText(float? cubicMetersPerSecond)
    {
        if (cubicMetersPerSecond is not float value)
            return "Water flow —";
        var culture = CultureInfo.InvariantCulture;
        return value >= 100f
            ? string.Create(culture, $"Water flow {value:0,0} m³/s")
            : string.Create(culture, $"Water flow {value:0.0} m³/s");
    }

    private static Label Line(string text, bool accent)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", accent ? 18 : 16);
        label.AddThemeColorOverride("font_color", accent ? UiKit.Accent : UiKit.Text);
        return label;
    }
}
