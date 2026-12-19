using Godot;
using Megablock.Sim;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Megablock;

public partial class SimulationPanel : ScrollContainer
{
    public EditorSession Session { get; set; } = null!;
    public WorldCanvas Canvas { get; set; } = null!;
    public event Action<SimLegend?>? LegendChanged;

    private SimulationOverlay? _current, _baseline;
    private SimOverlayKind _kind;
    private int _selected = -1;
    private (int X, int Y)? _anchor;
    private sealed record RunResult(SimulationOverlay Overlay, GrowthStepResult? Step = null);
    private Task<RunResult>? _solve;
    private GrowthWarmState? _warm;
    private int _turns, _startYear;
    private double _startPopulation;
    private bool _applying;
    private readonly Button _two = ButtonFor("+2 yr");
    private readonly Button _ten = ButtonFor("+10 yr");
    private readonly Button _play = ButtonFor("Play");
    private readonly Label _growth = Caption("");
    private CancellationTokenSource? _cancel;
    private readonly Stopwatch _timer = new();
    private int _target, _revision, _started, _solved;
    private Action<bool>? _captureDone;
    private readonly OptionButton _resolution = new();
    private readonly OptionButton _overlays = new();
    private readonly Button _run = ButtonFor("Run simulation");
    private readonly Button _stop = ButtonFor("Cancel");
    private readonly Button _pin = ButtonFor("Pin baseline");
    private readonly Button _clear = ButtonFor("Clear baseline");
    private readonly Label _status = Caption("Not run yet");
    private readonly Label _badge = Caption("");
    private readonly VBoxContainer _summary = new();
    private readonly VBoxContainer _inspector = new();
    private readonly VBoxContainer _details = new();

    private static Button ButtonFor(string title)
    {
        var b = UiKit.MakeButton(title);
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        b.AddThemeFontSizeOverride("font_size", 14);
        return b;
    }

    private static Label Caption(string text, bool heading = false)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", heading ? 15 : 14);
        label.AddThemeColorOverride("font_color", heading ? UiKit.Accent : UiKit.Muted);
        return label;
    }

    private static HBoxContainer Row(params Control[] controls)
    {
        var row = new HBoxContainer();
        foreach (var child in controls) row.AddChild(child);
        return row;
    }

    public override void _Ready()
    {
        Busy(false);
        HorizontalScrollMode = ScrollMode.Disabled;
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        AddChild(panel);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 5);
        panel.AddChild(body);

        body.AddChild(Caption("Growth (1860–2060)", true));
        _two.TooltipText = "Advance one turn. Undo reverses each turn. Save game writes changes.";
        _ten.TooltipText = "Run five turns. Pause cancels the turn in progress.";
        _two.Pressed += () => Grow(1);
        _ten.Pressed += () => Grow(5);
        _play.Pressed += () =>
        {
            if (_turns > 0) PauseGrowth();
            else Grow(int.MaxValue);
        };
        body.AddChild(Row(_two, _ten, _play));
        _growth.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddChild(_growth);
        body.AddChild(new HSeparator());
        _resolution.AddItem("Fast (400z)");
        _resolution.AddItem("Full (1200z)");
        _resolution.Selected = 0;
        _resolution.AddThemeFontSizeOverride("font_size", 14);
        _run.AddThemeColorOverride("font_color", UiKit.Accent);
        _run.Pressed += Run;
        _stop.Pressed += () =>
        {
            _cancel?.Cancel();
            _stop.Disabled = true;
        };
        body.AddChild(Row(_run, _resolution, _stop));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddChild(_status);
        body.AddChild(Row(_pin, _clear));
        body.AddChild(_badge);
        _pin.Pressed += () => SetBaseline(_current);
        _clear.Pressed += () => SetBaseline(null);
        body.AddChild(Caption("Map overlay", true));
        _overlays.AddThemeFontSizeOverride("font_size", 14);
        foreach (var kind in Enum.GetValues<SimOverlayKind>())
            _overlays.AddItem(OverlayName(kind));
        _overlays.ItemSelected += index => Choose((SimOverlayKind)index);
        body.AddChild(_overlays);
        _summary.AddThemeConstantOverride("separation", 2);
        _details.AddThemeConstantOverride("separation", 2);
        body.AddChild(_summary);
        body.AddChild(_inspector);
        _inspector.AddChild(_details);
        var origins = ButtonFor("Where workers live");
        var destinations = ButtonFor("Where residents work");
        origins.Pressed += () => Choose(SimOverlayKind.CommuteOrigins);
        destinations.Pressed += () => Choose(SimOverlayKind.CommuteDestinations);
        _inspector.AddChild(origins);
        _inspector.AddChild(destinations);
        Refresh();
    }

    private static string OverlayName(SimOverlayKind kind) => kind switch
    {
        SimOverlayKind.TrafficVc => "Traffic · v/c",
        SimOverlayKind.FlowDiff => "Traffic change · veh/h",
        SimOverlayKind.Rent => "Rent · $/room/mo",
        SimOverlayKind.PollutionNoise => "Pollution & noise · % penalty",
        SimOverlayKind.Desirability => "Desirability · amenity index",
        SimOverlayKind.CarOwnership => "Car ownership · %",
        SimOverlayKind.TransitShare => "Transit share · %",
        SimOverlayKind.RailShare => "Rail share · %",
        SimOverlayKind.WalkBikeShare => "Walk + bike · %",
        SimOverlayKind.CommuteTime => "Mean commute · min",
        SimOverlayKind.JobAccess => "Job access",
        SimOverlayKind.FreightAccess => "Freight access",
        SimOverlayKind.CommuteOrigins => "Where workers live",
        SimOverlayKind.CommuteDestinations => "Where residents work",
        SimOverlayKind.RentDiff => "Rent change · $/room/mo",
        SimOverlayKind.CarOwnDiff => "Car ownership change · pp",
        _ => "None"
    };

    public void CityEdited()
    {
        _revision++;
        if (_applying) return;
        PauseGrowth();
        _warm = null;
        _growth.Text = "";
        Busy(_solve != null);
        if (_current != null && _solve == null) ShowResultStatus();
    }

    private void ShowResultStatus()
    {
        _status.Text = _current == null ? "Not run yet" :
            _solved != _revision ? "City edited — re-run to update" :
            $"Solved · {_current.Zones.Length} zones · {_current.Result.SolveMs / 1000:F1} s";
    }

    public void RunCapture(SimOverlayKind layer, Action<bool> done)
    {
        _kind = layer;
        _captureDone = done;
        _resolution.Selected = 0;
        Run();
    }

    public void PauseGrowth()
    {
        if (_turns > 0) _cancel?.Cancel();
    }

    private void Grow(int turns)
    {
        if (_solve != null || Session.City.Year >= EraCurves.MaxYear) return;
        _turns = turns;
        _startYear = Session.City.Year;
        _startPopulation = Session.City.SourceTotals().Residents;
        Run();
    }

    private void Run()
    {
        if (_solve != null) return;
        var city = Session.City.Snapshot();
        _started = _revision;
        _target = _resolution.Selected == 0 ? 400 : 1200;
        var options = new CitySimOptions(_target);
        _cancel = new();
        var ct = _cancel.Token;
        var warm = _warm;
        bool growing = _turns > 0;
        _timer.Restart();
        _solve = Task.Run(() =>
        {
            var step = growing ? CityGrowthEngine.Step(city, warm: warm, ct: ct) : null;
            var result = step?.Simulation ?? CitySimulation.Solve(city, options, ct);
            ct.ThrowIfCancellationRequested();
            return new RunResult(new SimulationOverlay(result), step);
        }, ct);
        Busy(true);
    }

    private void Busy(bool busy)
    {
        bool growing = busy && _turns > 0;
        bool finished = Session.City.Year >= EraCurves.MaxYear;
        _two.Disabled = _ten.Disabled = busy || finished;
        _play.Disabled = !growing && (busy || finished);
        _play.Text = growing ? "Pause" : "Play";
        _growth.Visible = _growth.Text.Length > 0;
        _stop.Visible = busy && !growing;
        _stop.Disabled = false;
        _resolution.Visible = !busy;
        _run.Disabled = busy;
        SetProcess(busy);
    }

    // Poll only during a run. All changes to the scene tree stay on the main thread.
    public override void _Process(double delta)
    {
        if (_solve == null || _cancel == null) return;
        if (!_solve.IsCompleted)
        {
            var message = _cancel.IsCancellationRequested ? "Cancelling" :
                _turns > 0 ? $"Growing from {Session.City.Year}" : $"Solving ({_target} zones)";
            _status.Text = $"{message}… {_timer.Elapsed.TotalSeconds:F1} s";
            return;
        }

        var task = _solve;
        bool cancelled = _cancel.IsCancellationRequested || task.IsCanceled;
        _solve = null;
        _cancel.Dispose();
        _cancel = null;
        var done = _captureDone;
        _captureDone = null;
        if (task.Exception != null || cancelled)
        {
            _turns = 0;
            Busy(false);
            ShowResultStatus();
            string reason = cancelled ? "Cancelled" : task.Exception!.GetBaseException().Message;
            _status.Text = _current == null ? reason : $"{reason}\n{_status.Text}";
            if (!cancelled) GD.PushWarning(task.Exception!.GetBaseException().ToString());
            done?.Invoke(false);
            return;
        }
        if (task.Result.Step is { } step)
        {
            // Any intervening edit cancels the worker. Never overwrite newer edits.
            if (_started != _revision) { _turns = 0; Busy(false); ShowResultStatus(); return; }
            _applying = true;
            try { Session.ApplyGrowthStep(step.City); }
            finally { _applying = false; }
            _warm = step.Warm;
            var s = step.Summary;
            _growth.Text = $"{_startYear} → {s.Year} · {(s.Population - _startPopulation) / 1000:+0.#;-0.#;0}k pop" +
                $" · {s.BuiltBlocks:N0} blocks · {_timer.Elapsed.TotalSeconds:F2} s/turn";
            _turns = s.Year >= EraCurves.MaxYear ? 0 : _turns - 1;
            _started = _revision;
        }
        Busy(false);
        _current = task.Result.Overlay;
        _solved = _started;
        _selected = _anchor is { } p ? _current.ZoneAt(p.X, p.Y) : -1;
        if (done != null)
        {
            if (SimulationOverlay.NeedsBaseline(_kind)) _baseline = _current;
            SelectBusiest();
        }
        ShowResultStatus();
        Refresh();
        done?.Invoke(true);
        if (_turns > 0) Run();
    }

    private void AbandonRun()
    {
        if (_solve == null) return;
        var source = _cancel!;
        source.Cancel();
        _ = _solve.ContinueWith(t =>
        {
            _ = t.Exception;
            source.Dispose();
        }, TaskScheduler.Default);
        _solve = null;
        _cancel = null;
    }

    public override void _ExitTree() => AbandonRun();

    public void ResetMap()
    {
        AbandonRun();
        _turns = 0;
        _warm = null;
        _growth.Text = "";
        Busy(false);
        _current = _baseline = null;
        _kind = SimOverlayKind.None;
        _selected = -1;
        _anchor = null;
        ShowResultStatus();
        Refresh();
    }

    private void SetBaseline(SimulationOverlay? baseline)
    {
        _baseline = baseline;
        if (_baseline == null && SimulationOverlay.NeedsBaseline(_kind)) _kind = SimOverlayKind.None;
        Refresh();
    }

    public void SelectZone(int zone, int x, int y)
    {
        _selected = zone;
        _anchor = (x, y);
        Choose(_kind);
        Callable.From(() => EnsureControlVisible(_inspector)).CallDeferred();
    }

    private void SelectBusiest()
    {
        var data = _current!;
        _selected = data.BusiestZone;
        var block = data.Result.Graph.Blocks[data.Result.Zones[_selected].CentroidBlock];
        _anchor = (block.Bx, block.By);
    }

    private void Choose(SimOverlayKind kind)
    {
        _kind = kind;
        if (SimulationOverlay.NeedsZone(kind) && _selected < 0) SelectBusiest();
        _overlays.Selected = (int)kind;
        LegendChanged?.Invoke(Canvas.ShowSimulation(_current, kind, _selected, _baseline));
        ShowInspector();
    }

    private void Refresh()
    {
        _pin.Disabled = _current == null || _baseline == _current;
        _clear.Disabled = _baseline == null;
        _badge.Visible = _baseline != null;
        _badge.Text = _baseline == null ? "" : $"Baseline pinned ({_baseline.Zones.Length}z) · Δ vs pinned";
        _overlays.Disabled = _current == null;
        foreach (var kind in Enum.GetValues<SimOverlayKind>().Where(SimulationOverlay.NeedsBaseline))
        {
            _overlays.SetItemDisabled((int)kind, _baseline == null);
            _overlays.GetPopup().SetItemTooltip((int)kind, _baseline == null ? "Pin a baseline to compare runs." : "");
        }
        ShowSummary();
        Choose(_kind);
    }

    private static void ClearRows(VBoxContainer box)
    {
        foreach (var node in box.GetChildren())
        {
            box.RemoveChild(node);
            node.QueueFree();
        }
    }

    private static GridContainer Table(VBoxContainer parent, string title)
    {
        parent.AddChild(Caption(title, true));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("v_separation", 0);
        grid.AddThemeConstantOverride("h_separation", 6);
        parent.AddChild(grid);
        return grid;
    }

    private static void Metric(GridContainer grid, string label, double value, double? previous,
        string unit = "", int decimals = 1, int direction = 0)
    {
        var name = Caption(label);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        grid.AddChild(name);
        string Format(double v) => v.ToString("N" + decimals);
        var number = Caption(Format(value) + unit);
        number.HorizontalAlignment = HorizontalAlignment.Right;
        number.AddThemeColorOverride("font_color", UiKit.Text);
        grid.AddChild(number);
        var delta = Caption("");
        delta.HorizontalAlignment = HorizontalAlignment.Right;
        if (previous is double old)
        {
            double change = Math.Round(value - old, decimals);
            delta.Text = (change > 0 ? "+" : "") + Format(change == 0 ? 0 : change) + (unit == "%" ? " pp" : "");
            if (direction * change != 0)
                delta.AddThemeColorOverride("font_color", direction * change > 0 ? new Color("72d6a0") : UiKit.Accent);
        }
        grid.AddChild(delta);
    }

    private void ShowSummary()
    {
        ClearRows(_summary);
        var grid = Table(_summary, "Metro scorecard");
        if (_current == null)
        {
            _summary.AddChild(UiKit.Body("Run a simulation to inspect travel, housing and freight.", true));
            return;
        }
        var r = _current.Result;
        var b = _baseline?.Result;
        Metric(grid, "Mean commute", r.MeanCommuteMin, b?.MeanCommuteMin, " min", direction: -1);
        Metric(grid, "Distance", r.MeanCommuteKm, b?.MeanCommuteKm, " km", direction: -1);
        Metric(grid, "Car ownership", 100 * r.MetroCarOwnership, 100 * b?.MetroCarOwnership, "%");
        Metric(grid, "Rent · $/rm/mo", r.MeanRent, b?.MeanRent, "", 0, -1);
        grid = Table(_summary, "Road VMT split");
        Metric(grid, "Highway", 100 * r.HighwayVmtShare, 100 * b?.HighwayVmtShare, "%");
        Metric(grid, "Arterial", 100 * r.ArterialVmtShare, 100 * b?.ArterialVmtShare, "%");
        Metric(grid, "Local", 100 * r.LocalVmtShare, 100 * b?.LocalVmtShare, "%");
        grid = Table(_summary, "Commute mode shares");
        void Mode(string name, TravelMode mode) =>
            Metric(grid, name, 100 * r.ModeShares[(int)mode], 100 * b?.ModeShares[(int)mode], "%");
        Mode("Car", TravelMode.Car);
        Mode("Urban rail", TravelMode.UrbanRail);
        Mode("Comm. rail", TravelMode.CommuterRail);
        Mode("Bus", TravelMode.Bus);
        Mode("Walk", TravelMode.Walk);
        Mode("Bike", TravelMode.Bike);
        grid = Table(_summary, "Freight · trips/h");
        Metric(grid, "Heavy trucks", r.Freight.HeavyTruckTrips, b?.Freight.HeavyTruckTrips, "", 0);
        Metric(grid, "Freight rail", r.Freight.HeavyRailTrips, b?.Freight.HeavyRailTrips, "", 0);
        static double Diversion(FreightResult f) => 100 * f.HeavyRailTrips / Math.Max(1, f.HeavyRailTrips + f.HeavyTruckTrips);
        Metric(grid, "Rail diversion", Diversion(r.Freight), b == null ? null : Diversion(b.Freight), "%");
    }

    private void ShowInspector()
    {
        ClearRows(_details);
        if (_current == null || _selected < 0)
        {
            _details.AddChild(Caption("Selected zone", true));
            _details.AddChild(UiKit.Body("Use Select and click a populated block.", true));
            _inspector.Visible = _current != null;
            foreach (var child in _inspector.GetChildren().OfType<Button>()) child.Visible = false;
            return;
        }
        _inspector.Visible = true;
        foreach (var child in _inspector.GetChildren().OfType<Button>()) child.Visible = true;
        var z = _current.Zones[_selected];
        var b = _baseline == null ? null : _current.PreviousStats(_selected, _baseline);
        var grid = Table(_details, $"Zone #{z.Id} · {z.Blocks} {(z.Blocks == 1 ? "block" : "blocks")}");
        if (_baseline != null && b?.Blocks != z.Blocks)
            _details.AddChild(Caption($"Baseline covers {b?.Blocks ?? 0} of {z.Blocks} blocks"));
        Metric(grid, "Residents", z.Residents, b?.Residents, "", 0);
        Metric(grid, "Homes", z.Homes, b?.Homes, "", 0);
        Metric(grid, "Jobs", z.Jobs, b?.Jobs, "", 0);
        Metric(grid, "Mean commute", z.CommuteMin, b?.CommuteMin, " min", direction: -1);
        Metric(grid, "Rent · $/rm/mo", z.Rent, b?.Rent, "", 0, -1);
        Metric(grid, "Car ownership", z.CarOwnership, b?.CarOwnership, "%");
        Metric(grid, "Transit", z.TransitShare, b?.TransitShare, "%");
        Metric(grid, "Rail", z.RailShare, b?.RailShare, "%");
        Metric(grid, "Walk + bike", z.WalkBikeShare, b?.WalkBikeShare, "%");
        Metric(grid, "Job access", z.JobAccess, b?.JobAccess, "", 0, 1);
        Metric(grid, "Freight access", z.FreightAccess, b?.FreightAccess, "", 2, 1);
        Metric(grid, "Airport access", z.AirportAccess, b?.AirportAccess, "", 2, 1);
        Metric(grid, "Wage index", z.Wage, b?.Wage, "", 2);
        grid = Table(_details, "Local amenities and penalties");
        Metric(grid, "Desirability", z.Desirability, b?.Desirability, "", 3, 1);
        Metric(grid, "Coast", z.Coast, b?.Coast, "%", 2, 1);
        Metric(grid, "Parks/Green", z.Greenery, b?.Greenery, "%", 2, 1);
        Metric(grid, "Hills & views", z.HillBonus, b?.HillBonus, "%", 2, 1);
        Metric(grid, "Industry nuisance", z.IndustryNuisance, b?.IndustryNuisance, "%", 2, -1);
        Metric(grid, "Highway noise/exhaust", z.HighwayNuisance, b?.HighwayNuisance, "%", 2, -1);
        if (_current.Result.ZoneDecisions is { } decisions)
        {
            var decision = decisions[z.Id];
            var block = _current.Result.Graph.Blocks[_current.Result.Zones[z.Id].CentroidBlock];
            _details.AddChild(Caption($"Developer · block {block.Bx}, {block.By}", true));
            var reason = Caption($"{decision.Action} · {decision.ChosenTypology}\n{decision.Reason}");
            reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _details.AddChild(reason);
        }
    }
}

public partial class SimLegendPanel : PanelContainer
{
    private readonly VBoxContainer _body = new() { MouseFilter = MouseFilterEnum.Ignore };
    private SimLegend? _shown;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        AddChild(_body);
    }

    public void Display(SimLegend? legend)
    {
        if (legend == _shown) return;
        _shown = legend;
        Visible = legend != null;
        foreach (var child in _body.GetChildren())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }
        if (legend == null) return;
        var title = new Label { Text = legend.Title };
        title.AddThemeFontSizeOverride("font_size", 14);
        title.AddThemeColorOverride("font_color", UiKit.Accent);
        _body.AddChild(title);
        foreach (var (c, label) in legend.Swatches)
        {
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(new ColorRect
            {
                Color = Color.Color8(c.R, c.G, c.B, c.A), CustomMinimumSize = new Vector2(26, 13),
                MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter
            });
            var value = new Label { Text = label };
            value.AddThemeFontSizeOverride("font_size", 14);
            row.AddChild(value);
            _body.AddChild(row);
        }
    }
}
