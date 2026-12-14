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
    private readonly SpinBox _tauWork = NumberSpin(60, 7200, 1200, 60, true);
    private readonly SpinBox _tauShop = NumberSpin(60, 7200, 480, 60, true);
    private readonly SpinBox _speed = NumberSpin(10, 130, 50, 5, true);
    private readonly SpinBox _delay = NumberSpin(0, 12, 1, 1, true);

    private TrafficSettings? _settings;
    private Action? _markChanged;
    private bool _applying;

    public event Action? SettingsChanged;
    public WorkAccessPanel Access { get; } = new();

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
        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 10);
        AddChild(root);
        var group = new ButtonGroup();
        var simulation = ModeButton("City simulation", group);
        var settings = ModeButton("Traffic settings", group);
        simulation.ButtonPressed = true;
        root.AddChild(ModeRow(simulation, settings));
        root.AddChild(scroll);
        var pages = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(pages);
        pages.AddChild(Access);
        var column = new VBoxContainer { Visible = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 8);
        pages.AddChild(column);
        simulation.Toggled += active =>
        {
            Access.Visible = active;
            column.Visible = !active;
            scroll.ScrollVertical = 0;
        };

        column.AddChild(UiKit.Title("Weekday travel"));
        column.AddChild(UiKit.Body("Changes apply to Preview turn and Next turn. Run a new preview to see their effects.", muted: true));
        column.AddChild(UiKit.Body("Employed resident %"));
        column.AddChild(_employed);
        column.AddChild(UiKit.Body("Workers attending their workplace on a typical weekday %"));
        column.AddChild(_attendance);
        column.AddChild(UiKit.Body("Shopping visits per resident per weekday %"));
        column.AddChild(_shopping);

        column.AddChild(UiKit.Body(
            "Share of each kind of trip that starts in each 30 minutes. The 10 minutes between the points are filled in. Drag a point and the other points of that line change so the line still totals 100%.",
            muted: true));
        _graph.CustomMinimumSize = new Vector2(0, 280);
        _graph.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(_graph);

        column.AddChild(UiKit.Body(
            "Work covers the trip to work and the trip home. Shopping covers leaving for shopping.",
            muted: true));
        column.AddChild(ModeTable(_workCar, _shoppingCar, _workOccupants, _shoppingOccupants));
        column.AddChild(UiKit.Body("Provisional. These defaults are uncalibrated.", muted: true));
        column.AddChild(UiKit.Title("Travel times"));
        column.AddChild(UiKit.Body("Work time sensitivity (seconds)"));
        column.AddChild(_tauWork);
        column.AddChild(UiKit.Body("Shopping time sensitivity (seconds)"));
        column.AddChild(_tauShop);
        column.AddChild(UiKit.Body("Block circulation"));
        column.AddChild(UiKit.Body("400 m at 30 km/h ≈ 50 s per block end. Same-block trips use one crossing. Parking and walking depend on available spaces.",true));
        column.AddChild(UiKit.Body("Boulevard speed (km/h)"));
        column.AddChild(_speed);
        column.AddChild(UiKit.Body("Shopping return delay (hours)"));
        column.AddChild(_delay);

        _employed.ValueChanged += value => Commit(settings => settings.EmployedResidentPercent = value);
        _attendance.ValueChanged += value => Commit(settings => settings.WorkplaceAttendancePercent = value);
        _shopping.ValueChanged += value => Commit(settings => settings.ShoppingVisitsPercent = value);
        _workCar.ValueChanged += value => Commit(settings => settings.WorkCarModePercent = value);
        _shoppingCar.ValueChanged += value => Commit(settings => settings.ShoppingCarModePercent = value);
        _workOccupants.ValueChanged += value => Commit(settings => settings.WorkOccupantsPerVehicle = value);
        _shoppingOccupants.ValueChanged += value => Commit(settings => settings.ShoppingOccupantsPerVehicle = value);
        _tauWork.ValueChanged += value => Commit(settings => settings.TauWorkSeconds = value);
        _tauShop.ValueChanged += value => Commit(settings => settings.TauShopSeconds = value);
        _speed.ValueChanged += value => Commit(settings => settings.BoulevardSpeedKmh = value);
        _delay.ValueChanged += value => Commit(settings => settings.ShoppingReturnDelayHours = (int)Math.Round(value));
        _graph.Changed += () =>
        {
            _markChanged?.Invoke();
            SettingsChanged?.Invoke();
        };
    }

    public bool TryUndoCurves() => !Access.Visible && _graph.TryUndo();

    public bool TryRedoCurves() => !Access.Visible && _graph.TryRedo();

    public void Bind(TrafficSettings settings, Action markChanged)
    {
        _settings = settings;
        _markChanged = markChanged;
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
        _speed.Value = settings.BoulevardSpeedKmh;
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
        _markChanged?.Invoke();
        SettingsChanged?.Invoke();
    }

    private static Button ModeButton(string label, ButtonGroup group)
    {
        var button = UiKit.MakeButton(label, toggle: true, group: group);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return button;
    }

    private static HBoxContainer ModeRow(params Button[] buttons)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        foreach (var button in buttons)
            row.AddChild(button);
        return row;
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

    private const int UndoLimit = 64;

    private int _dragSeries = -1;
    private int _dragStep = -1;
    private int _hoverSeries = -1;
    private int _hoverStep = -1;
    private double _dragAxis = 20;
    private double[][]? _gesture;
    private readonly List<double[][]> _undo = new();
    private readonly List<double[][]> _redo = new();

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
        {
            _dragSeries = -1;
            return;
        }
        var local = GetLocalMousePosition();
        if (@event is InputEventMouseButton button && button.ButtonIndex == MouseButton.Left)
        {
            if (button.Pressed)
            {
                if (Hit(local, out var series, out var step))
                {
                    _dragSeries = series;
                    _dragStep = step;
                    _dragAxis = AxisMax(Settings);
                    _gesture = Snapshot(Settings);
                    Apply(local);
                    AcceptEvent();
                }
            }
            else if (_dragSeries >= 0)
            {
                Apply(local);
                CommitGesture();
                _dragSeries = -1;
                _dragStep = -1;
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
            var hit = Hit(local, out var series, out var step);
            _hoverSeries = hit ? series : -1;
            _hoverStep = hit ? step : -1;
            TooltipText = hit
                ? $"{Names[series]}, {TrafficSettings.Clock(step * TrafficSettings.StepsPerKnot)}: {TrafficSettings.KnotShare(Settings.CurveFor(series), step):0.#}%"
                : "";
            QueueRedraw();
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationMouseExit || _dragSeries >= 0)
            return;
        _hoverSeries = -1;
        _hoverStep = -1;
        QueueRedraw();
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
        var grid = AxisGrid(axis);
        for (var mark = 0d; mark <= axis + grid * 0.01d; mark += grid)
        {
            var y = YOf(plot, mark, axis);
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), Grid);
            var label = grid < 1d ? $"{mark:0.#}%" : $"{mark:0}%";
            DrawString(font, new Vector2(6, y + 4), label, fontSize: 11, modulate: Ink);
        }

        for (var hour = 0; hour < TrafficSettings.Hours; hour += 2)
        {
            var x = XOf(plot, hour * (TrafficSettings.KnotCount / TrafficSettings.Hours));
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
        TrafficSettings.SetKnot(settings.CurveFor(_dragSeries), _dragStep, share);
        TooltipText = $"{Names[_dragSeries]}, {TrafficSettings.Clock(_dragStep * TrafficSettings.StepsPerKnot)}: {TrafficSettings.KnotShare(settings.CurveFor(_dragSeries), _dragStep):0.#}%";
        QueueRedraw();
    }

    private void DrawSeries(double[] hours, Color color, Rect2 plot, double axis, bool active)
    {
        var points = new Vector2[TrafficSettings.KnotCount];
        for (var knot = 0; knot < points.Length; knot++)
            points[knot] = new Vector2(XOf(plot, knot), YOf(plot, TrafficSettings.KnotShare(hours, knot), axis));
        DrawPolyline(points, color, active ? 2.6f : 2f, true);
        foreach (var point in points)
        {
            DrawCircle(point, 3.2f, Colors.White);
            DrawArc(point, 3.2f, 0, Mathf.Tau, 16, color, 1.6f, true);
        }

        var shown = active ? _dragStep : -1;
        if (!active && SameCurve(hours))
            shown = _hoverStep;
        if (shown < 0 || shown >= points.Length)
            return;
        DrawCircle(points[shown], 5f, Colors.White);
        DrawArc(points[shown], 5f, 0, Mathf.Tau, 20, color, 2f, true);
    }

    private bool SameCurve(double[] hours)
    {
        var settings = Settings;
        if (settings == null || _hoverSeries < 0)
            return false;
        return ReferenceEquals(hours, settings.CurveFor(_hoverSeries));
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
            for (var step = 0; step < TrafficSettings.KnotCount; step++)
            {
                var point = new Vector2(XOf(plot, step), YOf(plot, TrafficSettings.KnotShare(settings.CurveFor(index), step), axis));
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
        for (var knot = 0; knot < TrafficSettings.KnotCount; knot++)
        {
            peak = Math.Max(peak, TrafficSettings.KnotShare(settings.ToWork, knot));
            peak = Math.Max(peak, TrafficSettings.KnotShare(settings.FromWork, knot));
            peak = Math.Max(peak, TrafficSettings.KnotShare(settings.Shopping, knot));
        }

        if (peak >= 100d)
            return 100d;
        if (peak <= 0d)
            return 10d;
        var unit = peak switch
        {
            <= 1d => 0.5d,
            <= 4d => 1d,
            <= 10d => 2d,
            <= 25d => 5d,
            _ => 10d,
        };
        var axis = Math.Ceiling((peak * 1.25d) / unit) * unit;
        return Math.Clamp(axis, unit, 100d);
    }

    private static double AxisGrid(double axis) => axis switch
    {
        <= 1d => 0.2d,
        <= 2d => 0.5d,
        <= 5d => 1d,
        <= 10d => 2d,
        <= 20d => 5d,
        _ => 10d,
    };

    public bool TryUndo()
    {
        if (Settings == null || _undo.Count == 0)
            return false;
        _redo.Add(Snapshot(Settings));
        Restore(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
        Changed?.Invoke();
        QueueRedraw();
        return true;
    }

    public bool TryRedo()
    {
        if (Settings == null || _redo.Count == 0)
            return false;
        _undo.Add(Snapshot(Settings));
        Restore(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
        Changed?.Invoke();
        QueueRedraw();
        return true;
    }

    private void CommitGesture()
    {
        if (Settings == null || _gesture == null)
            return;
        var now = Snapshot(Settings);
        if (!Same(_gesture, now))
        {
            _undo.Add(_gesture);
            if (_undo.Count > UndoLimit)
                _undo.RemoveAt(0);
            _redo.Clear();
        }

        _gesture = null;
    }

    private void Restore(double[][] shot)
    {
        if (Settings == null)
            return;
        Copy(shot[0], Settings.ToWork);
        Copy(shot[1], Settings.FromWork);
        Copy(shot[2], Settings.Shopping);
    }

    private static double[][] Snapshot(TrafficSettings settings) => new[]
    {
        (double[])settings.ToWork.Clone(),
        (double[])settings.FromWork.Clone(),
        (double[])settings.Shopping.Clone(),
    };

    private static void Copy(double[] source, double[] target)
    {
        for (var index = 0; index < target.Length && index < source.Length; index++)
            target[index] = source[index];
    }

    private static bool Same(double[][] left, double[][] right)
    {
        for (var series = 0; series < left.Length; series++)
        {
            for (var index = 0; index < left[series].Length; index++)
            {
                if (Math.Abs(left[series][index] - right[series][index]) > 1e-6)
                    return false;
            }
        }

        return true;
    }

    private static float XOf(Rect2 plot, int knot) =>
        plot.Position.X + (knot + 0.5f) / TrafficSettings.KnotCount * plot.Size.X;

    private static float YOf(Rect2 plot, double percent, double axis) =>
        plot.End.Y - (float)(Math.Clamp(percent, 0d, axis) / axis) * plot.Size.Y;
}
