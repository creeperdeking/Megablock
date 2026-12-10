using Godot;

namespace Megablock;

public partial class TrafficPanel : PanelContainer
{
    private readonly SpinBox _employed = PercentSpin(50);
    private readonly SpinBox _attendance = PercentSpin(80);
    private readonly SpinBox _shopping = PercentSpin(30);
    private readonly SpinBox _workCar = PercentSpin(80);
    private readonly SpinBox _shoppingCar = PercentSpin(70);
    private readonly SpinBox _workOccupants = OccupantSpin(1.2);
    private readonly SpinBox _shoppingOccupants = OccupantSpin(1.5);
    private readonly DepartureGraph _graph = new();
    private readonly HSlider _hour = new() { MinValue = 0, MaxValue = 23, Step = 1, Value = 8, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Label _clock;
    private readonly Label _status;
    private readonly Label _legend;
    private readonly Label _blockReport;
    private readonly Label _roadReport;
    private readonly Button _saturation;
    private readonly SpinBox _tauWork = NumberSpin(60, 7200, 1200, 60, true);
    private readonly SpinBox _tauShop = NumberSpin(60, 7200, 480, 60, true);
    private readonly SpinBox _access = NumberSpin(0, 600, 45, 5, true);
    private readonly SpinBox _inside = NumberSpin(1, 1800, 120, 15, true);
    private readonly SpinBox _speed = NumberSpin(10, 130, 50, 5, true);
    private readonly SpinBox _lanes = NumberSpin(1, 6, 2, 1, true);
    private readonly SpinBox _perLane = NumberSpin(100, 4000, 1600, 50, true);
    private readonly SpinBox _delay = NumberSpin(0, 12, 1, 1, true);

    private const string DemandLegend = "Assigned traffic demand, in vehicles per hour. Gray is none, light blue is under 500, blue is 500 to 1,000, and dark blue is above 1,000. The colors stay fixed across the day.";
    private const string SaturationLegend = "Nominal saturation is assigned demand divided by a provisional capacity, 1,600 vehicles per hour per lane unless you change it. Green is under 50%, then yellow-green, orange, red, and dark red above 100%. This is not a queue or a measured speed.";
    private TrafficSettings? _settings;
    private Action? _persist;
    private bool _applying;

    public event Action? CalculateRequested;
    public event Action? OverlayChanged;

    public int Hour => (int)Math.Round(_hour.Value);
    public bool ShowSaturation => _saturation.ButtonPressed;

    public TrafficPanel()
    {
        CustomMinimumSize = new Vector2(520, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        AddChild(scroll);

        var column = new VBoxContainer();
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(column);

        column.AddChild(UiKit.Title("Traffic"));
        var calculate = UiKit.MakeButton("Calculate traffic");
        calculate.CustomMinimumSize = new Vector2(0, 36);
        calculate.Pressed += () => CalculateRequested?.Invoke();
        column.AddChild(calculate);

        var clockRow = new HBoxContainer();
        clockRow.AddThemeConstantOverride("separation", 8);
        _clock = UiKit.Body("08:00");
        _clock.CustomMinimumSize = new Vector2(64, 0);
        clockRow.AddChild(_clock);
        clockRow.AddChild(_hour);
        column.AddChild(clockRow);

        var modes = new HBoxContainer();
        modes.AddThemeConstantOverride("separation", 8);
        var modeGroup = new ButtonGroup();
        var demand = UiKit.MakeButton("Assigned demand", toggle: true, group: modeGroup);
        _saturation = UiKit.MakeButton("Nominal saturation", toggle: true, group: modeGroup);
        demand.ButtonPressed = true;
        demand.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _saturation.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        modes.AddChild(demand);
        modes.AddChild(_saturation);
        column.AddChild(modes);
        _legend = UiKit.Body(DemandLegend, muted: true);
        column.AddChild(_legend);
        _status = UiKit.Body("Calculate traffic to assign weekday demand for this city.", muted: true);
        column.AddChild(_status);
        _blockReport = UiKit.Body("Click a block to see where its workers and shoppers go.");
        column.AddChild(_blockReport);
        _roadReport = UiKit.Body("");
        column.AddChild(_roadReport);

        column.AddChild(UiKit.Body("Employed resident %"));
        column.AddChild(_employed);
        column.AddChild(UiKit.Body("Workers attending their workplace on a typical weekday %"));
        column.AddChild(_attendance);
        column.AddChild(UiKit.Body("Shopping visits per resident per weekday %"));
        column.AddChild(_shopping);

        column.AddChild(UiKit.Body(
            "Share of each kind of trip that starts in the hour. Drag a point and the other hours of that line change so the line still totals 100%.",
            muted: true));
        _graph.CustomMinimumSize = new Vector2(0, 280);
        _graph.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(_graph);

        column.AddChild(UiKit.Body(
            "Work covers the trip to work and the trip home. Shopping covers leaving for shopping.",
            muted: true));
        column.AddChild(ModeTable(_workCar, _shoppingCar, _workOccupants, _shoppingOccupants));
        column.AddChild(UiKit.Body("Provisional. These defaults are uncalibrated.", muted: true));
        column.AddChild(UiKit.Body("Work time sensitivity (seconds)"));
        column.AddChild(_tauWork);
        column.AddChild(UiKit.Body("Shopping time sensitivity (seconds)"));
        column.AddChild(_tauShop);
        column.AddChild(UiKit.Body("Access time (seconds)"));
        column.AddChild(_access);
        column.AddChild(UiKit.Body("Inside-block time (seconds)"));
        column.AddChild(_inside);
        column.AddChild(UiKit.Body("Boulevard speed (km/h)"));
        column.AddChild(_speed);
        column.AddChild(UiKit.Body("Lanes per direction"));
        column.AddChild(_lanes);
        column.AddChild(UiKit.Body("Nominal vehicles per hour per lane"));
        column.AddChild(_perLane);
        column.AddChild(UiKit.Body("Shopping return delay (hours)"));
        column.AddChild(_delay);

        _hour.ValueChanged += value =>
        {
            _clock.Text = $"{(int)Math.Round(value):00}:00";
            OverlayChanged?.Invoke();
        };
        demand.Toggled += pressed =>
        {
            if (!pressed)
                return;
            _legend.Text = DemandLegend;
            OverlayChanged?.Invoke();
        };
        _saturation.Toggled += pressed =>
        {
            if (!pressed)
                return;
            _legend.Text = SaturationLegend;
            OverlayChanged?.Invoke();
        };
        _employed.ValueChanged += value => Commit(settings => settings.EmployedResidentPercent = value);
        _attendance.ValueChanged += value => Commit(settings => settings.WorkplaceAttendancePercent = value);
        _shopping.ValueChanged += value => Commit(settings => settings.ShoppingVisitsPercent = value);
        _workCar.ValueChanged += value => Commit(settings => settings.WorkCarModePercent = value);
        _shoppingCar.ValueChanged += value => Commit(settings => settings.ShoppingCarModePercent = value);
        _workOccupants.ValueChanged += value => Commit(settings => settings.WorkOccupantsPerVehicle = value);
        _shoppingOccupants.ValueChanged += value => Commit(settings => settings.ShoppingOccupantsPerVehicle = value);
        _tauWork.ValueChanged += value => Commit(settings => settings.TauWorkSeconds = value);
        _tauShop.ValueChanged += value => Commit(settings => settings.TauShopSeconds = value);
        _access.ValueChanged += value => Commit(settings => settings.AccessSeconds = value);
        _inside.ValueChanged += value => Commit(settings => settings.IntrablockSeconds = value);
        _speed.ValueChanged += value => Commit(settings => settings.BoulevardSpeedKmh = value);
        _lanes.ValueChanged += value => Commit(settings => settings.BoulevardLanesPerDirection = (int)Math.Round(value));
        _perLane.ValueChanged += value => Commit(settings => settings.BoulevardVehiclesPerHourPerLane = value);
        _delay.ValueChanged += value => Commit(settings => settings.ShoppingReturnDelayHours = (int)Math.Round(value));
        _graph.Changed += () =>
        {
            _persist?.Invoke();
            OverlayChanged?.Invoke();
        };
    }

    public void SetStatus(string text) => _status.Text = text;

    public void ShowBlock(string text) => _blockReport.Text = text;

    public void ShowRoad(string text) => _roadReport.Text = text;

    public void Bind(TrafficSettings settings, Action persist)
    {
        _settings = settings;
        _persist = persist;
        _applying = true;
        _employed.Value = settings.EmployedResidentPercent;
        _attendance.Value = settings.WorkplaceAttendancePercent;
        _shopping.Value = settings.ShoppingVisitsPercent;
        _workCar.Value = settings.WorkCarModePercent;
        _shoppingCar.Value = settings.ShoppingCarModePercent;
        _workOccupants.Value = settings.WorkOccupantsPerVehicle;
        _shoppingOccupants.Value = settings.ShoppingOccupantsPerVehicle;
        _tauWork.Value = settings.TauWorkSeconds;
        _tauShop.Value = settings.TauShopSeconds;
        _access.Value = settings.AccessSeconds;
        _inside.Value = settings.IntrablockSeconds;
        _speed.Value = settings.BoulevardSpeedKmh;
        _lanes.Value = settings.BoulevardLanesPerDirection;
        _perLane.Value = settings.BoulevardVehiclesPerHourPerLane;
        _delay.Value = settings.ShoppingReturnDelayHours;
        _graph.Settings = settings;
        _applying = false;
        _graph.QueueRedraw();
    }

    private void Commit(Action<TrafficSettings> edit)
    {
        if (_applying || _settings == null)
            return;
        edit(_settings);
        _persist?.Invoke();
        OverlayChanged?.Invoke();
    }

    private static SpinBox NumberSpin(double min, double max, double value, double step, bool rounded)
    {
        return new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            Rounded = rounded,
            AllowGreater = false,
            AllowLesser = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 36),
        };
    }

    private static SpinBox PercentSpin(double value)
    {
        var spin = new SpinBox
        {
            MinValue = 0,
            MaxValue = 100,
            Step = 1,
            Value = value,
            Rounded = true,
            AllowGreater = false,
            AllowLesser = false,
            Suffix = " %",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 36),
        };
        return spin;
    }

    private static SpinBox OccupantSpin(double value)
    {
        return new SpinBox
        {
            MinValue = 1,
            MaxValue = 8,
            Step = 0.1,
            Value = value,
            Rounded = false,
            AllowGreater = false,
            AllowLesser = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(96, 36),
        };
    }

    private static GridContainer ModeTable(SpinBox workCar, SpinBox shoppingCar, SpinBox workOccupants, SpinBox shoppingOccupants)
    {
        var table = new GridContainer { Columns = 3 };
        table.AddThemeConstantOverride("h_separation", 8);
        table.AddThemeConstantOverride("v_separation", 6);
        table.AddChild(new Control());
        table.AddChild(Head("Work"));
        table.AddChild(Head("Shopping"));
        table.AddChild(UiKit.Body("Car mode share"));
        table.AddChild(workCar);
        table.AddChild(shoppingCar);
        table.AddChild(UiKit.Body("Occupants per vehicle"));
        table.AddChild(workOccupants);
        table.AddChild(shoppingOccupants);
        return table;
    }

    private static Label Head(string text)
    {
        var label = UiKit.Body(text);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }
}

public partial class DepartureGraph : Control
{
    private static readonly Color ToWork = new(0.29f, 0.56f, 0.94f);
    private static readonly Color FromWork = new(0.42f, 0.73f, 0.40f);
    private static readonly Color Shopping = new(0.90f, 0.52f, 0.28f);
    private static readonly Color Ink = new(0.33f, 0.36f, 0.40f);
    private static readonly Color Grid = new(0.82f, 0.84f, 0.87f);
    private static readonly string[] Names = { "Travelling to work", "Returning from work", "Leaving for shopping" };

    private readonly StyleBoxFlat _surface = new()
    {
        BgColor = new Color(0.975f, 0.978f, 0.984f),
        BorderColor = new Color(0.86f, 0.88f, 0.90f),
    };

    private int _dragSeries = -1;
    private int _dragHour = -1;
    private double _dragAxis = 50;

    public TrafficSettings? Settings { get; set; }
    public Action? Changed { get; set; }

    public DepartureGraph()
    {
        MouseFilter = MouseFilterEnum.Stop;
        _surface.SetBorderWidthAll(1);
        _surface.SetCornerRadiusAll(6);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (Settings == null)
            return;
        var local = GetLocalMousePosition();
        if (@event is InputEventMouseButton button && button.ButtonIndex == MouseButton.Left)
        {
            if (button.Pressed)
            {
                if (Hit(local, out var series, out var hour))
                {
                    _dragSeries = series;
                    _dragHour = hour;
                    _dragAxis = AxisMax(Settings);
                    Apply(local);
                    AcceptEvent();
                }
            }
            else if (_dragSeries >= 0)
            {
                Apply(local);
                _dragSeries = -1;
                _dragHour = -1;
                Changed?.Invoke();
                QueueRedraw();
                AcceptEvent();
            }
        }
        else if (@event is InputEventMouseMotion && _dragSeries >= 0)
        {
            Apply(local);
            AcceptEvent();
        }
        else if (@event is InputEventMouseMotion)
        {
            TooltipText = Hit(local, out var series, out var hour)
                ? $"{Names[series]}, {hour:00}: {Settings.CurveFor(series)[hour]:0.#}%"
                : "";
        }
    }

    public override void _Draw()
    {
        var settings = Settings;
        if (settings == null)
            return;
        DrawStyleBox(_surface, new Rect2(Vector2.Zero, Size));
        var plot = Plot();
        if (plot.Size.X < 24 || plot.Size.Y < 24)
            return;

        var font = GetThemeFont("font", "Label") ?? ThemeDB.FallbackFont;
        var axis = _dragSeries >= 0 ? _dragAxis : AxisMax(settings);
        for (var mark = 0; mark <= axis; mark += 10)
        {
            var y = YOf(plot, mark, axis);
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), Grid);
            DrawString(font, new Vector2(6, y + 4), $"{mark:0}%", fontSize: 11, modulate: Ink);
        }

        for (var hour = 0; hour < TrafficSettings.Hours; hour++)
        {
            var x = XOf(plot, hour);
            if (hour % 2 == 0)
                DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), new Color(Grid, 0.65f));
            var label = $"{hour:00}";
            var width = font.GetStringSize(label, fontSize: 10).X;
            DrawString(font, new Vector2(x - width * 0.5f, plot.End.Y + 16), label, fontSize: 10, modulate: Ink);
        }

        DrawSeries(settings.Shopping, Shopping, plot, axis, _dragSeries == 2);
        DrawSeries(settings.FromWork, FromWork, plot, axis, _dragSeries == 1);
        DrawSeries(settings.ToWork, ToWork, plot, axis, _dragSeries == 0);
        DrawLegend(font, plot);
    }

    private void Apply(Vector2 local)
    {
        var settings = Settings;
        if (settings == null || _dragSeries < 0)
            return;
        var plot = Plot();
        var axis = _dragAxis;
        var share = plot.Size.Y <= 1
            ? 0
            : (plot.End.Y - local.Y) / plot.Size.Y * axis;
        TrafficSettings.SetShare(settings.CurveFor(_dragSeries), _dragHour, share);
        TooltipText = $"{Names[_dragSeries]}, {_dragHour:00}: {settings.CurveFor(_dragSeries)[_dragHour]:0.#}%";
        QueueRedraw();
    }

    private void DrawSeries(double[] hours, Color color, Rect2 plot, double axis, bool active)
    {
        var points = new Vector2[hours.Length];
        for (var hour = 0; hour < hours.Length; hour++)
            points[hour] = new Vector2(XOf(plot, hour), YOf(plot, hours[hour], axis));
        DrawPolyline(points, color, active ? 2.6f : 2f, true);
        foreach (var point in points)
        {
            DrawCircle(point, active ? 5f : 4.2f, Colors.White);
            DrawArc(point, active ? 5f : 4.2f, 0, Mathf.Tau, 20, color, 2f, true);
        }
    }

    private void DrawLegend(Font font, Rect2 plot)
    {
        var colors = new[] { ToWork, FromWork, Shopping };
        var x = plot.Position.X;
        var y = plot.End.Y + 36;
        var limit = Size.X - 8;
        for (var series = 0; series < Names.Length; series++)
        {
            var width = font.GetStringSize(Names[series], fontSize: 12).X + 28;
            if (x > plot.Position.X && x + width > limit)
            {
                x = plot.Position.X;
                y += 18;
            }

            DrawCircle(new Vector2(x + 5, y - 4), 5, colors[series]);
            DrawString(font, new Vector2(x + 14, y), Names[series], fontSize: 12, modulate: Ink);
            x += width;
        }
    }

    private bool Hit(Vector2 local, out int series, out int hour)
    {
        series = -1;
        hour = -1;
        var settings = Settings;
        if (settings == null)
            return false;
        var plot = Plot();
        var axis = AxisMax(settings);
        var best = 14f * 14f;
        for (var index = 0; index < 3; index++)
        {
            var curve = settings.CurveFor(index);
            for (var step = 0; step < curve.Length; step++)
            {
                var point = new Vector2(XOf(plot, step), YOf(plot, curve[step], axis));
                var distance = local.DistanceSquaredTo(point);
                if (distance > best)
                    continue;
                best = distance;
                series = index;
                hour = step;
            }
        }

        return series >= 0;
    }

    private Rect2 Plot()
    {
        return new Rect2(46, 14, Math.Max(0, Size.X - 58), Math.Max(0, Size.Y - 78));
    }

    private static double AxisMax(TrafficSettings settings)
    {
        var peak = 0d;
        foreach (var hour in settings.ToWork)
            peak = Math.Max(peak, hour);
        foreach (var hour in settings.FromWork)
            peak = Math.Max(peak, hour);
        foreach (var hour in settings.Shopping)
            peak = Math.Max(peak, hour);
        if (peak >= 100d)
            return 100d;
        return Math.Min(100d, Math.Max(50d, Math.Ceiling((peak + 10d) / 10d) * 10d));
    }

    private static float XOf(Rect2 plot, int hour) =>
        plot.Position.X + (hour + 0.5f) / TrafficSettings.Hours * plot.Size.X;

    private static float YOf(Rect2 plot, double percent, double axis) =>
        plot.End.Y - (float)(Math.Clamp(percent, 0d, axis) / axis) * plot.Size.Y;
}
