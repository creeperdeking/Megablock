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
    private readonly HSlider _hour = new()
    {
        MinValue = 0,
        MaxValue = TrafficSettings.Steps - 1,
        Step = 1,
        Value = 8 * TrafficSettings.StepsPerHour,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
    };
    private readonly Label _clock;
    private readonly Label _status;
    private readonly Label _legend;
    private readonly Label _blockReport;
    private readonly Label _roadReport;
    private readonly Button _calculate;
    private readonly Button _run;
    private readonly ProgressBar _runBar;
    private readonly Label _runPercent;
    private readonly Label _runClock;
    private readonly VBoxContainer _runProgress;
    private DynamicProgress? _progress;
    private readonly Button _saturation;
    private readonly Button _estimate;
    private readonly Button _dynamicFlow;
    private readonly Button _dynamicOccupancy;
    private readonly SpinBox _tauWork = NumberSpin(60, 7200, 1200, 60, true);
    private readonly SpinBox _tauShop = NumberSpin(60, 7200, 480, 60, true);
    private readonly SpinBox _access = NumberSpin(0, 600, 45, 5, true);
    private readonly SpinBox _inside = NumberSpin(1, 1800, 120, 15, true);
    private readonly SpinBox _speed = NumberSpin(10, 130, 50, 5, true);
    private readonly SpinBox _delay = NumberSpin(0, 12, 1, 1, true);

    private const string DemandLegend = "Assigned traffic demand, in vehicles per hour. Gray is none, light blue is under 500, blue is 500 to 1,000, and dark blue is above 1,000. The colors stay fixed across the day. Dots are the assigned signal saturation for this time.";
    private const string SaturationLegend = "Roads compare demand with through capacity, 3,600 vehicles per hour: two lanes at 1,800. Dots are the crossings of a 4-lane boulevard with a dedicated left-turn lane. Green time is split across the branches, so one busy turn raises the whole crossing. Green is under 50%, then yellow-green, orange, red, and dark red above 100%.";
    private const string EstimateLegend = "Estimated speed from the assigned flow, using a volume-delay curve. Green is at least 85% of free-flow, yellow is 65%, orange is 40%, and red is slower. Dots stay the assigned signal saturation.";
    private const string FlowLegend = "Weekday discharge includes outbound and return traffic. It counts vehicles that actually left each road during these 10 minutes, drawn as vehicles per hour. Gray means this view has no finished weekday. Dots stay the assigned signal saturation.";
    private const string OccupancyLegend = "Mean occupancy shows the share of the two through lanes' storage in use across both legs. It does not measure delay. The same green-to-red scale as saturation. Gray means no finished weekday. Dots stay the assigned signal saturation.";
    private TrafficSettings? _settings;
    private Action? _persist;
    private bool _applying;

    public event Action? CalculateRequested;
    public event Action? OverlayChanged;
    public event Action? DynamicRequested;
    public event Action? AccessChanged;
    public WorkAccessPanel Access { get; } = new() { Visible = false };
    public bool Planning => Access.Visible;

    public int Step => (int)Math.Round(_hour.Value);
    public TrafficOverlay Overlay
    {
        get
        {
            if (_saturation.ButtonPressed)
                return TrafficOverlay.Saturation;
            if (_estimate.ButtonPressed)
                return TrafficOverlay.EstimatedSpeed;
            if (_dynamicFlow.ButtonPressed)
                return TrafficOverlay.DynamicFlow;
            if (_dynamicOccupancy.ButtonPressed)
                return TrafficOverlay.DynamicOccupancy;
            return TrafficOverlay.Demand;
        }
    }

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

        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(root);
        var group = new ButtonGroup();
        var traffic = ModeButton("Traffic", group);
        var access = ModeButton("Job access", group);
        traffic.ButtonPressed = true;
        root.AddChild(ModeRow(traffic, access));
        root.AddChild(Access);
        var column = new VBoxContainer();
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddThemeConstantOverride("separation", 8);
        root.AddChild(column);
        access.Toggled += active =>
        {
            Access.Visible = active;
            column.Visible = !active;
            AccessChanged?.Invoke();
        };

        column.AddChild(UiKit.Title("Traffic"));
        _calculate = UiKit.MakeButton("Calculate traffic");
        _calculate.CustomMinimumSize = new Vector2(0, 36);
        _calculate.Pressed += () => CalculateRequested?.Invoke();
        column.AddChild(_calculate);

        var clockRow = new HBoxContainer();
        clockRow.AddThemeConstantOverride("separation", 8);
        _clock = UiKit.Body("08:00");
        _clock.AutowrapMode = TextServer.AutowrapMode.Off;
        _clock.CustomMinimumSize = new Vector2(72, 0);
        clockRow.AddChild(_clock);
        clockRow.AddChild(_hour);
        column.AddChild(clockRow);

        var modeGroup = new ButtonGroup();
        var demand = ModeButton("Assigned demand", modeGroup);
        _saturation = ModeButton("Saturation", modeGroup);
        _estimate = ModeButton("Estimate", modeGroup);
        _dynamicFlow = ModeButton("Discharge", modeGroup);
        _dynamicOccupancy = ModeButton("Occupancy", modeGroup);
        demand.ButtonPressed = true;
        column.AddChild(ModeRow(demand, _saturation, _estimate));
        column.AddChild(ModeRow(_dynamicFlow, _dynamicOccupancy));
        _run = UiKit.MakeButton("Run representative weekday");
        _run.CustomMinimumSize = new Vector2(0, 36);
        _run.Pressed += () =>
        {
            if (_progress == null) DynamicRequested?.Invoke();
            else _progress.Cancel();
        };
        column.AddChild(_run);
        _runBar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0,
            ShowPercentage = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 18),
        };
        var track = new StyleBoxFlat { BgColor = new Color(0.10f, 0.11f, 0.13f), BorderColor = UiKit.PanelEdge };
        track.SetBorderWidthAll(1);
        track.SetCornerRadiusAll(4);
        var fill = new StyleBoxFlat { BgColor = UiKit.Accent };
        fill.SetCornerRadiusAll(3);
        _runBar.AddThemeStyleboxOverride("background", track);
        _runBar.AddThemeStyleboxOverride("fill", fill);
        _runPercent = UiKit.Body("");
        _runPercent.AutowrapMode = TextServer.AutowrapMode.Off;
        _runPercent.HorizontalAlignment = HorizontalAlignment.Right;
        _runPercent.CustomMinimumSize = new Vector2(64, 0);
        _runPercent.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        var barRow = new HBoxContainer();
        barRow.AddThemeConstantOverride("separation", 8);
        barRow.AddChild(_runBar);
        barRow.AddChild(_runPercent);
        _runClock = UiKit.Body("Preparing routes and signals", muted: true);
        _runProgress = new VBoxContainer();
        _runProgress.AddThemeConstantOverride("separation", 4);
        _runProgress.Visible = false;
        _runProgress.AddChild(barRow);
        _runProgress.AddChild(_runClock);
        column.AddChild(_runProgress);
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
        column.AddChild(UiKit.Body("Shopping return delay (hours)"));
        column.AddChild(_delay);

        _hour.ValueChanged += value =>
        {
            _clock.Text = TrafficSettings.Clock((int)Math.Round(value));
            OverlayChanged?.Invoke();
        };
        foreach (var button in new[] { demand, _saturation, _estimate, _dynamicFlow, _dynamicOccupancy })
        {
            button.Toggled += pressed =>
            {
                if (!pressed)
                    return;
                _legend.Text = Legend(Overlay);
                OverlayChanged?.Invoke();
            };
        }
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
        _delay.ValueChanged += value => Commit(settings => settings.ShoppingReturnDelayHours = (int)Math.Round(value));
        _graph.Changed += () =>
        {
            _persist?.Invoke();
            OverlayChanged?.Invoke();
        };
    }

    public void BeginRun(DynamicProgress progress)
    {
        _progress = progress;
        _runProgress.Visible = true;
        _runBar.Value = 0;
        _runPercent.Text = "";
        _runClock.Text = "Preparing routes and signals";
        SetRunLocked(true);
    }

    public void EndRun()
    {
        _progress = null;
        _runProgress.Visible = false;
        SetRunLocked(false);
    }

    public override void _Process(double delta)
    {
        var progress = _progress;
        if (progress == null)
            return;
        var total = progress.TotalSteps;
        var done = progress.Completed;
        if (total <= 0)
        {
            _runBar.Value = 0;
            _runPercent.Text = "";
            _runClock.Text = "Preparing routes and signals";
            return;
        }

        var ratio = Math.Clamp((double)done / total, 0d, 1d);
        _runBar.Value = ratio;
        _runPercent.Text = $"{ratio * 100d:0.0}%";
        var index = Math.Clamp(done, 0, total - 1);
        var perBin = Math.Max(1, progress.StepsPerBin);
        var bin = index / perBin;
        _runClock.Text = TrafficSettings.Clock(bin);
    }

    private void SetRunLocked(bool locked)
    {
        _calculate.Disabled = locked;
        _run.Text = locked ? "Cancel weekday" : "Run representative weekday";
        _graph.Locked = locked;
        foreach (var spin in new[]
        {
            _employed, _attendance, _shopping, _workCar, _shoppingCar, _workOccupants, _shoppingOccupants,
            _tauWork, _tauShop, _access, _inside, _speed, _delay,
        })
            spin.Editable = !locked;
    }

    public bool TryUndoCurves() => _graph.TryUndo();

    public bool TryRedoCurves() => _graph.TryRedo();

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

    private static string Legend(TrafficOverlay overlay) => overlay switch
    {
        TrafficOverlay.Saturation => SaturationLegend,
        TrafficOverlay.EstimatedSpeed => EstimateLegend,
        TrafficOverlay.DynamicFlow => FlowLegend,
        TrafficOverlay.DynamicOccupancy => OccupancyLegend,
        _ => DemandLegend,
    };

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
    public bool Locked { get; set; }
    public Action? Changed { get; set; }

    public DepartureGraph()
    {
        MouseFilter = MouseFilterEnum.Stop;
        _surface.SetBorderWidthAll(1);
        _surface.SetCornerRadiusAll(6);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (Locked || Settings == null)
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
        if (Locked || Settings == null || _undo.Count == 0)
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
        if (Locked || Settings == null || _redo.Count == 0)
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
