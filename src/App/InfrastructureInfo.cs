using System.Globalization;
using Godot;

namespace Megablock;

/// <summary>Popup of facts for the infrastructure under the cursor.</summary>
public partial class InfrastructureInfo : PanelContainer
{
    private VBoxContainer _rows = null!;
    private LineEdit? _name;
    private Action<string>? _onName;
    private Label? _fillLabel;
    private FillSlice[] _slices = [];
    private Action<int>? _onFill;
    private bool _fillSync;
    private Rect2 _hit = new(-1, -1, 0, 0);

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

    public void Open(
        string title,
        IReadOnlyList<string> lines,
        Vector2 anchor,
        Vector2 bounds,
        string? damName = null,
        Action<string>? onName = null,
        FillSlice[]? fills = null,
        Action<int>? onFill = null)
    {
        CommitName();
        ClearRows();
        _onName = onName;
        _name = null;
        _fillLabel = null;
        _slices = fills ?? [];
        _onFill = onFill;
        if (onName != null)
        {
            _rows.AddChild(Line("Dam", accent: true));
            _name = new LineEdit
            {
                Text = damName ?? "",
                PlaceholderText = "Name",
                CustomMinimumSize = new Vector2(0, 36),
            };
            _name.TextSubmitted += _ => CommitName();
            _name.FocusExited += CommitName;
            _rows.AddChild(_name);
        }
        else
        {
            _rows.AddChild(Line(title, accent: true));
        }

        foreach (var line in lines)
            _rows.AddChild(Line(line, accent: false));

        var fill = _slices.Length > 0;
        if (fill)
            AddFill();

        var count = lines.Count + (onName == null ? 1 : 2);
        CustomMinimumSize = new Vector2(fill ? 320 : 280, 16 + count * 32 + (fill ? 108 : 0));
        Size = CustomMinimumSize;
        var pos = anchor + new Vector2(18, 18);
        pos.X = Mathf.Clamp(pos.X, 8, Mathf.Max(8, bounds.X - Size.X - 8));
        pos.Y = Mathf.Clamp(pos.Y, 8, Mathf.Max(8, bounds.Y - Size.Y - 8));
        Position = pos;
        Size = CustomMinimumSize;
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        _hit = new Rect2(Position, Size);
    }

    public void Close()
    {
        CommitName();
        if (Visible)
            _hit = new Rect2(Position, Size);
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    private void AddFill()
    {
        _rows.AddChild(Line("Fill level", accent: false));
        var initial = 0;
        for (var index = 0; index < _slices.Length; index++)
        {
            if (_slices[index].Lakes.Length > 0)
            {
                initial = index;
                break;
            }
        }

        if (_slices.Length > 1)
        {
            var slider = new HSlider
            {
                MinValue = 0,
                MaxValue = _slices.Length - 1,
                Step = 1,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 28),
                MouseFilter = MouseFilterEnum.Stop,
            };
            _fillSync = true;
            slider.Value = _slices.Length - 1 - initial;
            _fillSync = false;
            slider.ValueChanged += OnFill;
            _rows.AddChild(slider);
        }

        _fillLabel = Line("", accent: false);
        _rows.AddChild(_fillLabel);
        ShowFill(initial);
    }

    private void OnFill(double value)
    {
        if (_fillSync || _slices.Length == 0)
            return;
        var index = _slices.Length - 1 - Math.Clamp((int)Math.Round(value), 0, _slices.Length - 1);
        ShowFill(index);
        _onFill?.Invoke(index);
    }

    private void ShowFill(int index)
    {
        if (_fillLabel == null || (uint)index >= (uint)_slices.Length)
            return;
        var slice = _slices[index];
        var meters = (int)MathF.Round(slice.LevelMeters - _slices[^1].LevelMeters);
        _fillLabel.Text = $"{meters} m · {FormatArea(slice.AreaSquareMeters)}\n{FormatVolume(Reservoir.VolumeBelow(_slices, index))} to here";
    }

    private static string FormatArea(float squareMeters)
    {
        if (squareMeters <= 0.5f)
            return "no shoreline";
        var culture = CultureInfo.InvariantCulture;
        if (squareMeters >= 1_000_000f)
            return string.Create(culture, $"{squareMeters / 1_000_000f:0.00} km²");
        if (squareMeters >= 1000f)
            return string.Create(culture, $"{squareMeters:0,0} m²");
        return string.Create(culture, $"{MathF.Round(squareMeters):0} m²");
    }

    private static string FormatVolume(float cubicMeters)
    {
        var culture = CultureInfo.InvariantCulture;
        if (cubicMeters >= 1_000_000_000f)
            return string.Create(culture, $"{cubicMeters / 1_000_000_000f:0.00} km³");
        if (cubicMeters >= 1_000_000f)
            return string.Create(culture, $"{cubicMeters / 1_000_000f:0.00} million m³");
        if (cubicMeters >= 1000f)
            return string.Create(culture, $"{cubicMeters:0,0} m³");
        return string.Create(culture, $"{MathF.Round(cubicMeters):0} m³");
    }

    private void CommitName()
    {
        if (_name == null || _onName == null)
            return;
        var commit = _onName;
        var text = _name.Text;
        _onName = null;
        commit(text);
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
