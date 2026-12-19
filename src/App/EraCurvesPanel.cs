using Godot;
using Megablock.Sim;

namespace Megablock;

public partial class EraCurvesPanel : ScrollContainer
{
    public EditorSession Session { get; set; } = null!;
    private readonly List<EraPlot> _plots = [];
    private int _year;

    public override void _Ready()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 8);
        AddChild(body);
        foreach (var spec in EraCurves.Charts)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
            body.AddChild(card);
            var stack = new VBoxContainer();
            card.AddChild(stack);
            var header = new HBoxContainer();
            var title = UiKit.Body(spec.Title);
            title.AddThemeFontSizeOverride("font_size", 16);
            header.AddChild(title);
            var year = new Label();
            year.AddThemeFontSizeOverride("font_size", 16);
            header.AddChild(year);
            stack.AddChild(header);

            var plot = new EraPlot { Spec = spec };
            _plots.Add(plot);
            stack.AddChild(plot);
            var values = new List<Label>();
            foreach (var series in spec.Series)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 7);
                row.AddChild(new ColorRect
                {
                    Color = new Color(series.HexColor), CustomMinimumSize = new Vector2(14, 4),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter
                });
                var name = UiKit.Body(series.Name);
                name.AddThemeFontSizeOverride("font_size", 14);
                row.AddChild(name);
                var number = new Label();
                number.AddThemeFontSizeOverride("font_size", 14);
                row.AddChild(number);
                values.Add(number);
                stack.AddChild(row);
            }
            plot.YearChanged += (y, hover) =>
            {
                year.Text = y.ToString();
                year.AddThemeColorOverride("font_color", hover ? UiKit.Text : UiKit.Accent);
                for (int i = 0; i < values.Count; i++)
                {
                    var series = spec.Series[i];
                    double value = series.Value(y);
                    values[i].Text = double.IsNaN(value) ? "Unavailable" : value.ToString(series.ValueFormat);
                }
            };
        }
        Session.Changed += Sync;
        Sync(new(true, false));
    }

    private void Sync(SessionNotice notice)
    {
        if (_year == Session.City.Year) return;
        _year = Session.City.Year;
        foreach (var plot in _plots) plot.SetYear(_year);
    }

    public override void _ExitTree() => Session.Changed -= Sync;
}

public partial class EraPlot : Control
{
    public EraChartSpec Spec { get; init; } = null!;
    public event Action<int, bool>? YearChanged;
    private const int FontSize = 12;
    private const float Top = 23;
    private int _year;
    private int? _hover;
    private float _left, _right;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(0, 153);
        MouseFilter = MouseFilterEnum.Pass;
        MouseDefaultCursorShape = CursorShape.Cross;
        MouseExited += () => Scrub(null);
        Resized += QueueRedraw;
    }

    public void SetYear(int year)
    {
        _year = Math.Clamp(year, EraCurves.MinYear, EraCurves.MaxYear);
        Scrub(null, true);
    }

    private void Scrub(int? year, bool force = false)
    {
        if (!force && year == _hover) return;
        _hover = year;
        YearChanged?.Invoke(year ?? _year, year.HasValue);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && _right > _left)
        {
            float t = Mathf.Clamp((motion.Position.X - _left) / (_right - _left), 0, 1);
            Scrub(Mathf.RoundToInt(Mathf.Lerp(EraCurves.MinYear, EraCurves.MaxYear, t)));
        }
    }

    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        float Width(string text) => font.GetStringSize(text, HorizontalAlignment.Left, -1, FontSize).X;
        void Text(string text, float x, float y, Color color) =>
            DrawString(font, new(x, y), text, HorizontalAlignment.Left, -1, FontSize, color);

        string Tick(int i)
        {
            double value = Spec.MinY + (Spec.MaxY - Spec.MinY) * i / 4;
            return Spec.Unit == "%" ? value.ToString("0%") : $"{value:0.#} {Spec.Unit}";
        }
        float bottom = Size.Y - 24;
        _left = Enumerable.Range(0, 5).Max(i => Width(Tick(i))) + 6;
        _right = Size.X - Width("2060") / 2 - 2;
        if (_right <= _left || bottom <= Top) return;
        float X(int y) => _left + (_right - _left) * (y - EraCurves.MinYear) / (EraCurves.MaxYear - EraCurves.MinYear);
        float Y(double v) => bottom - (bottom - Top) * (float)((v - Spec.MinY) / (Spec.MaxY - Spec.MinY));

        for (int i = 0; i <= 4; i++)
        {
            float y = bottom - (bottom - Top) * i / 4;
            string label = Tick(i);
            Text(label, _left - Width(label) - 6, y + 4, UiKit.Muted);
            DrawLine(new(_left, y), new(_right, y), UiKit.PanelEdge);
        }
        for (int year = EraCurves.MinYear; year <= EraCurves.MaxYear; year += 40)
        {
            float x = X(year);
            DrawLine(new(x, bottom), new(x, bottom + 4), UiKit.Muted);
            Text(year.ToString(), x - Width(year.ToString()) / 2, bottom + 18, UiKit.Muted);
        }
        foreach (int milestone in Spec.Milestones)
        {
            float x = X(milestone);
            DrawDashedLine(new(x, Top), new(x, bottom), UiKit.PanelEdge, 1, 3);
        }
        foreach (var series in Spec.Series)
        {
            var color = new Color(series.HexColor);
            var points = new List<Vector2>();
            void Flush()
            {
                if (points.Count > 1) DrawPolyline(points.ToArray(), color, 2, true);
                points.Clear();
            }
            for (int year = EraCurves.MinYear; year <= EraCurves.MaxYear; year++)
            {
                double value = series.Value(year);
                if (double.IsNaN(value)) { Flush(); continue; }
                points.Add(new(X(year), Y(value)));
            }
            Flush();
            if (series.UnlockYear is int unlock)
            {
                float x = X(unlock);
                string label = $"{unlock} unlock";
                Text(label, x - Width(label) / 2, 14, color);
                DrawDashedLine(new(x, 17), new(x, bottom), color, 1, 3);
                DrawCircle(new(x, Y(series.Value(unlock))), 3.5f, color);
            }
        }
        DrawDashedLine(new(X(_year), Top), new(X(_year), bottom), UiKit.Accent, 1.5f, 5);
        if (_hover is int hovered)
            DrawLine(new(X(hovered), Top), new(X(hovered), bottom), UiKit.Text, 1);
        foreach (var series in Spec.Series)
        {
            int year = _hover ?? _year;
            double value = series.Value(year);
            if (!double.IsFinite(value)) continue;
            var point = new Vector2(X(year), Y(value));
            DrawCircle(point, 4, UiKit.Panel);
            DrawCircle(point, 2.8f, new Color(series.HexColor));
        }
    }
}
