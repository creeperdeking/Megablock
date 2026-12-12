using Godot;

namespace Megablock;

public enum AccessLayer
{
    Jobs, Workers, FromHome, ToWork, Change, TimeChange, Pressure,
    Cluster, Productivity, Pay, Prices, Variety, Served
}

public sealed record AccessMap(WorkAccess Base, WorkAccess Plan, AccessLayer Layer, int Selected)
{
    public int SelectedLink { get; init; } = -1;
    public bool Roads => Layer == AccessLayer.Pressure;
    public bool Economic => Layer >= AccessLayer.Cluster;
    public bool Office => Layer is AccessLayer.Cluster or AccessLayer.Productivity or AccessLayer.Pay;
    public bool Marker(int i) => Economic
        ? Office && Plan.Economy![i].OfficeFilled > 0
        : Layer is not (AccessLayer.Change or AccessLayer.TimeChange) && (Employers ? Plan.Workforce[i] : Plan.Jobs[i]) > 0;

    // Scale each preview once. The legend always gives the numeric range.
    public (double Min, double Max) Range { get; } = Bounds(Plan,Layer);
    private static (double,double) Bounds(WorkAccess a, AccessLayer layer)
    {
        if (layer < AccessLayer.Cluster || a.Economy == null) return default;
        if (layer == AccessLayer.Served) return (0,1);
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var e in a.Economy)
        {
            double v = Metric(e,layer);
            if (!double.IsFinite(v)) continue;
            lo = Math.Min(lo,v);
            hi = Math.Max(hi,v);
        }
        return (lo,hi);
    }

    private static double Metric(BlockEconomy e, AccessLayer layer) => layer switch
    {
        AccessLayer.Cluster => e.EffectiveOffices,
        AccessLayer.Productivity => e.Productivity,
        AccessLayer.Pay => e.OfficePay,
        AccessLayer.Prices when e.VisitCapacity > 0 => e.BasketPrice,
        AccessLayer.Variety when e.VisitCapacity > 0 => e.Variety,
        AccessLayer.Served when e.VisitsRequested > 0 => e.VisitsServed/e.VisitsRequested,
        _ => double.NaN
    };

    public string Tick(double v) => Layer switch
    {
        AccessLayer.Cluster => v.ToString("N0"),
        AccessLayer.Served => v.ToString("P0"),
        _ => (v*100).ToString("N1")
    };
    public static readonly Color[] LoadScale = [new("485766"), new("54bdac"), new("edc46f"), new("ea805a"), new("e44457")];

    public static int Severity(double ratio) => ratio switch
    {
        <= 0 => 0, < .8 => 1, <= 1 => 2, <= 1.5 => 3, _ => 4
    };

    public string DescribeRoad(int link)
    {
        if (link < 0 || Plan.Congestion is not { } c) return "";
        int g = c.Critical[link];
        var r = c.Resources[g];
        if (r.PeakRatio == 0) return $"Road {link}   ·   No estimated demand";
        return $"{c.Kind(g)} {link}   ·   {TrafficSettings.Clock(r.PeakBin)}   ·   {r.PeakRatio:P0} of service\n" +
            $"Requested {r.DesiredPerHour:N0}   ·   Metered {r.MeteredPerHour:N0}   ·   Limit {r.ServicePerHour:N0} veh/h";
    }
    public bool Travel => Layer is AccessLayer.FromHome or AccessLayer.ToWork;
    public bool Employers => Layer is AccessLayer.Workers or AccessLayer.ToWork;
    public (int Home, int Job) Pair(int i) => Employers ? (i, Selected) : (Selected, i);
    public double Delta(int i) => Plan.JobsFrom[i].InRange - Base.JobsFrom[i].InRange;
    public double TimeDelta(int i) => Plan.Limited.MeanSeconds(i) - Base.Limited.MeanSeconds(i);
    public double Share(int i, double total) => total <= 0 ? 0 :
        (Employers ? Plan.WorkersFor[i] : Plan.JobsFrom[i]).InRange / total;

    public static readonly Color[] Scale = [new("334051"), new("355e86"), new("318da2"), new("48c3ac"), new("c4e888")];
    public static readonly Color Over = new("dc7557"), Unknown = new("b493d6");
    public Color Fill(int i, double total)
    {
        if (Economic)
        {
            double v = Metric(Plan.Economy![i],Layer);
            if (!double.IsFinite(v)) return Scale[0];
            double fraction = Range.Max > Range.Min ? (v-Range.Min)/(Range.Max-Range.Min) : .5;
            if (Layer == AccessLayer.Prices) fraction = 1-fraction;
            return Scale[Math.Clamp(1+(int)(4*fraction),1,4)];
        }
        if (Layer == AccessLayer.TimeChange)
            return TimeDelta(i) switch { double.NaN => Scale[0], <= -1 => Scale[3], >= 1 => Over, _ => Scale[1] };
        if (Layer == AccessLayer.Change)
            return Delta(i) switch { > 1e-7 => Scale[3], < -1e-7 => Over, _ => Scale[0] };
        if (!Travel)
            return Scale[Share(i, total) switch { <= 0 => 0, < .25 => 1, < .50 => 2, < .75 => 3, _ => 4 }];
        var (h,j) = Pair(i);
        var c = Plan.Cost(h,j);
        return c.Eligibility switch
        {
            WorkEligibility.Unreachable => Scale[0],
            WorkEligibility.OverBudget => Over,
            WorkEligibility.Feasible => Scale[c.Total switch { <= 900 => 4, <= 1800 => 3, <= 3600 => 2, _ => 1 }],
            _ => Unknown
        };
    }

    public string Describe(int i)
    {
        if (i < 0) return "";
        if (Economic)
        {
            var e = Plan.Economy![i];
            if (Office) return $"Block {i}   ·   {e.EffectiveOffices:N0} effective office workers\n" +
                $"Output {e.Productivity*100:N1}   ·   Pay {e.OfficePay*100:N1}   ·   {e.OfficeFilled:N0} hired";
            if (Layer == AccessLayer.Served)
                return $"Block {i}   ·   {e.VisitsServed:N1} of {e.VisitsRequested:N1} visits served\n" +
                    $"{e.Unmet:N1} unmet   ·   {e.Unresolved:N2} unresolved";
            if (e.VisitCapacity <= 0) return $"Block {i}   ·   No staffed retail capacity";
            return $"Block {i}   ·   Basket {e.BasketPrice*100:N1}   ·   Variety {e.Variety*100:N1}\n" +
                $"{e.Customers:N0} of {e.VisitCapacity:N0} daily visits used";
        }
        if (Layer == AccessLayer.TimeChange)
        {
            string Minutes(Employment e) => e.Assigned[i] > 0 ? $"{e.MeanSeconds(i)/60:0.00} min" : "no match";
            return $"Block {i}   ·   {Minutes(Base.Limited)}  →  {Minutes(Plan.Limited)}\n" +
                $"Employed residents   {Base.Limited.Assigned[i]:N1}  →  {Plan.Limited.Assigned[i]:N1}";
        }
        if (!Travel)
        {
            double count = Employers ? Plan.WorkersFor[i].InRange : Plan.JobsFrom[i].InRange;
            var change = Layer == AccessLayer.Change ? $"  ({Delta(i):+#,0;-#,0;0})" : "";
            return $"Block {i}   ·   {count:N0} {(Employers ? "workers" : "jobs")} in range{change}";
        }
        var (h,j) = Pair(i);
        var cost = Plan.Cost(h,j);
        string Leg(double t) => double.IsFinite(t) ? $"{t/60:0.#} min" : double.IsPositiveInfinity(t) ? "no route" : "unknown";
        string why = cost.Eligibility switch
        {
            WorkEligibility.OverBudget => "over 90 min",
            WorkEligibility.Unreachable => "no round trip",
            WorkEligibility.Feasible when Plan.Jobs[j] == 0 => "no positions",
            WorkEligibility.Feasible when Plan.Workforce[h] == 0 => "no resident workers",
            WorkEligibility.Feasible when Plan.Parcels[h].Skills.QualifiedShare == 0 &&
                Plan.Parcels[j].Skills.RequiredShare == 1 => "qualification required",
            WorkEligibility.Feasible => $"{Plan.Limited.WorkersAt(h,j):N1} assigned of {Plan.Jobs[j]:N0} positions",
            _ => "unknown cost"
        };
        return $"Home {h}  →  Workplace {j}     ·     {why}\nOut {Leg(cost.Out)}    Back {Leg(cost.Back)}    Day {Leg(cost.Total)}";
    }
}

public partial class WorkAccessPanel : VBoxContainer
{
    private readonly Button _calculate = UiKit.MakeButton("Calculate access");
    private readonly Button _fit = UiKit.MakeButton("Fit blocks");
    private readonly Button _feedback = UiKit.MakeButton("Preview turn");
    private readonly Button _average = UiKit.MakeButton("Test averaging");
    private readonly OptionButton _hiring = new() { CustomMinimumSize = new Vector2(0,34) };
    private readonly Button _rounds = UiKit.MakeButton("Show hiring rounds",true);
    private readonly HBoxContainer _history = new();
    public event Action? HiringChanged;
    public bool Fractional => _hiring.Selected > 0;
    public bool ShadowPricing => _hiring.Selected == 2;
    public void RestoreHiring(TurnSummary? turn) =>
        _hiring.Select(turn?.ShadowPricing == true ? 2 : turn?.Fractional == true ? 1 : 0);
    private EmploymentFeedback? _turn;
    private int? _turnYear;
    private readonly VBoxContainer _stock = new();
    private readonly Label _inventory = UiKit.Body("");
    private readonly SpinBox[] _shares = new SpinBox[6];
    private Guid? _editing;
    public event Action? FeedbackRequested;
    public event Action? AveragingRequested;
    public Func<int, BlockStock?>? StockAt;
    public event Action<Guid,double,double,double,double,QualificationMix>? EditStock;
    private readonly Label _status = UiKit.Body("", true);
    private readonly Label _city = UiKit.Body("");
    private readonly Label _site = UiKit.Body("");
    private readonly Label _hint = UiKit.Body("", true);
    private readonly Label _pair = UiKit.Body("");
    private readonly HBoxContainer _key = new();
    private readonly VBoxContainer _results = new();
    private readonly Button _from, _to, _jobs, _workers, _change, _timeChange;
    private readonly Dictionary<AccessLayer,Button> _economy = new();
    private readonly HBoxContainer _officeRow, _shopRow;
    private readonly Button _estimate = UiKit.MakeButton("Estimate congestion");
    private readonly Button _pressure;
    private readonly Button _upgrade = UiKit.MakeButton("Test +50% service");
    private readonly Button _worst = UiKit.MakeButton("Top pressure");
    private readonly HBoxContainer _relief, _transfer;
    private readonly Label _note;
    private readonly Label _basis = UiKit.Body("90 min per working day  ·  Free-flow boulevards", true);
    private int _link = -1;
    private readonly SpinBox _amount = new() { MinValue = 0, Step = 0.01, Suffix = " jobs", SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Button _move = UiKit.MakeButton("Move from here");
    private readonly Button _reset = UiKit.MakeButton("Reset");
    private CancellationTokenSource? _running;
    private WorkAccess? _base, _preview, _forecast;
    private int _selected = -1;
    private bool _moving;
    private string _experiment = "";

    public event Action? CalculateRequested;
    public event Action? FitRequested;
    public event Action? Changed;
    public AccessMap? Map { get; private set; }

    public WorkAccessPanel()
    {
        AddThemeConstantOverride("separation", 9);
        AddChild(Row(_calculate, _fit));
        AddChild(Row(_feedback, _average));
        _hiring.AddItem($"Standard hiring  ·  Up to {EmploymentFeedback.Limit} rounds");
        _hiring.AddItem($"Fractional hiring  ·  Up to {FractionalHiring.Limit} rounds");
        _hiring.AddItem($"Fractional + congestion prices  ·  Up to {FractionalHiring.Limit} rounds");
        AddChild(_hiring);
        _hiring.TooltipText = "Applies to Preview turn and Next turn. Fractional hiring adjusts how many workers take each journey. Congestion prices favour jobs that avoid shared bottlenecks. Both options are experimental.";
        _hiring.ItemSelected += _ => HiringChanged?.Invoke();
        _feedback.TooltipText = "Preview pay, shopping, departures and congestion. Next turn saves this preview if the city stays unchanged.";
        _feedback.Pressed += () => FeedbackRequested?.Invoke();
        _average.TooltipText = "Controlled test from free flow with no wage or retail feedback. Uses 14 rounds and one worker group.";
        _average.Pressed += () => AveragingRequested?.Invoke();
        AddChild(_basis);
        AddChild(_status);
        _calculate.Pressed += () =>
        {
            if (_running != null) _running.Cancel();
            else CalculateRequested?.Invoke();
        };
        _fit.Pressed += () => FitRequested?.Invoke();
        AddChild(_results);
        _results.AddThemeConstantOverride("separation", 9);
        _results.Visible = false;
        var group = new ButtonGroup();
        Button Mode(string text)
        {
            var b = UiKit.MakeButton(text, true, group);
            b.Pressed += Refresh;
            return b;
        }
        _jobs = Mode("Jobs in reach");
        _workers = Mode("Worker pool");
        _change = Mode("Job change");
        _pressure = Mode("Road pressure");
        _timeChange = Mode("Time change");
        _from = Mode("From this home");
        _to = Mode("To this workplace");
        _jobs.ButtonPressed = true;
        _results.AddChild(Row(_estimate, _pressure));
        _estimate.Pressed += ToggleCongestion;
        _worst.Pressed += () => SelectLink(Map!.Plan.Congestion!.Hotspot);
        _upgrade.Pressed += () =>
        {
            if (_preview != null)
            {
                ResetPreview();
                return;
            }
            if (_base?.Congestion is not { } c || _link < 0) return;
            int link = _link;
            Run(token => c.UpgradeLink(link, token), $"Preview   ·   {c.Kind(c.Critical[link])} {link}   ·   +50% service");
        };
        _results.AddChild(Row(_jobs, _workers, _change));
        _results.AddChild(Row(_from, _to, _timeChange));
        Button Economic(AccessLayer layer, string title) => _economy[layer] = Mode(title);
        _officeRow = Row(Economic(AccessLayer.Cluster,"Office density"),
            Economic(AccessLayer.Productivity,"Productivity"), Economic(AccessLayer.Pay,"Office pay"));
        _shopRow = Row(Economic(AccessLayer.Prices,"Basket price"),
            Economic(AccessLayer.Variety,"Variety"), Economic(AccessLayer.Served,"Visits served"));
        _results.AddChild(_officeRow);
        _results.AddChild(_shopRow);
        _key.AddThemeConstantOverride("separation", 10);
        _results.AddChild(_key);
        _results.AddChild(_hint);
        _pair.CustomMinimumSize = new Vector2(0, 48);
        _pair.AddThemeColorOverride("font_color", UiKit.Accent);
        _results.AddChild(_pair);
        _relief = Row(_worst, _upgrade);
        _results.AddChild(_relief);
        _results.AddChild(new HSeparator());
        _results.AddChild(_city);
        _results.AddChild(_rounds);
        _results.AddChild(_history);
        _rounds.Toggled += show =>
        {
            _history.Visible = show;
            _rounds.Text = show ? "Hide hiring rounds" : "Show hiring rounds";
        };
        _history.AddThemeConstantOverride("separation",10);
        _results.AddChild(new HSeparator());
        _results.AddChild(_site);
        _results.AddChild(_stock);
        _stock.AddChild(_inventory);
        string[] fields = ["Housing built", "Built housing occupied", "Workplaces built", "Built jobs active",
            "Qualified workers", "Jobs requiring qualification"];
        for (int i = 0; i < fields.Length; i++)
        {
            _shares[i] = new SpinBox { MinValue = 0, MaxValue = 100, Step = .01, Suffix = "%" };
            _stock.AddChild(Row(UiKit.Body(fields[i]), _shares[i]));
        }
        var save = UiKit.MakeButton("Save this block and recalculate access");
        _stock.AddChild(save);
        _stock.AddChild(UiKit.Body("Qualified workers apply for restricted jobs first. Everyone can take general jobs. Both shares default to zero.",true));
        save.Pressed += () =>
        {
            if (_editing is Guid id)
                EditStock?.Invoke(id, _shares[0].Value/100, _shares[1].Value/100,
                    _shares[2].Value/100, _shares[3].Value/100, new(_shares[4].Value/100,_shares[5].Value/100));
        };
        _stock.AddChild(UiKit.Body("Edits change this copy only. Reducing occupancy removes residents from this scenario. Undo is available until the turn advances.", true));
        _transfer = Row(_amount, _move);
        _results.AddChild(_transfer);
        _results.AddChild(_reset);
        _note = UiKit.Body("", true);
        _results.AddChild(_note);
        _move.Pressed += () =>
        {
            _moving = !_moving;
            Refresh();
        };
        _amount.ValueChanged += v => _move.Disabled = v <= 0 || _preview != null;
        _reset.Pressed += ResetPreview;
        InvalidatePlan();
    }

    private void ResetPreview()
    {
        _preview = null;
        _experiment = "";
        _moving = false;
        if (!_pressure.ButtonPressed) _jobs.ButtonPressed = true;
        Refresh();
    }

    private static HBoxContainer Row(params Control[] controls)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        foreach (var control in controls)
        {
            control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            control.CustomMinimumSize = new Vector2(0, 34);
            row.AddChild(control);
        }
        return row;
    }

    public void InvalidatePlan()
    {
        _running?.Cancel();
        _running = null;
        _base = _preview = _forecast = null;
        _turn = null;
        _rounds.Visible = _rounds.ButtonPressed = _history.Visible = false;
        _editing = null;
        _experiment = "";
        _selected = -1;
        _link = -1;
        _basis.Text = "90 min per working day  ·  Free-flow boulevards";
        _moving = false;
        _jobs.ButtonPressed = true;
        _status.Text = "Preview a turn for office pay, retail prices and shopping access. Calculate access for a time-only comparison.";
        _calculate.Text = "Calculate access";
        _results.Visible = false;
        _fit.Disabled = true;
        Map = null;
        Changed?.Invoke();
    }

    public void BeginFeedback(bool advance, bool adaptive)
    {
        InvalidatePlan();
        _calculate.Disabled = true;
        _hiring.Disabled = _average.Disabled = true;
        _feedback.Text = "Cancel";
        _status.Text = adaptive ? "Testing adaptive averaging · 14 rounds and a final check…" :
            (advance ? "Advancing two years" : "Previewing employment") +
            (Fractional ? $" · up to {FractionalHiring.Limit} fractional rounds…" : " · up to three rounds…");
    }

    public void EndFeedback(string? failure)
    {
        _calculate.Disabled = false;
        _hiring.Disabled = _average.Disabled = false;
        _feedback.Text = "Preview turn";
        if (failure != null) _status.Text = failure;
    }

    public void ShowFeedback(EmploymentFeedback result, int? year)
    {
        _turn = result;
        _turnYear = year;
        _base = result.Plan;
        _fit.Disabled = false;
        _results.Visible = true;
        _link = result.Plan.Congestion!.Hotspot;
        ShowRounds(result.Rounds);
        _jobs.ButtonPressed = true;
        Refresh();
    }

    private void ShowRounds(FeedbackRound[] rounds)
    {
        _rounds.Visible = true;
        foreach (var child in _history.GetChildren())
        {
            _history.RemoveChild(child);
            child.QueueFree();
        }
        void Column(string title, string hint, Func<FeedbackRound,int,string> format)
        {
            var label = UiKit.Body(title+"\n"+string.Join("\n",rounds.Select(format)));
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.HorizontalAlignment = HorizontalAlignment.Right;
            label.MouseFilter = MouseFilterEnum.Pass;
            label.TooltipText = hint;
            _history.AddChild(label);
        }
        Column("#","Matching round",(_,i)=>(i+1).ToString());
        Column("Filled","Workers assigned after this round",(r,_)=>$"{r.Placed:N0}");
        Column("Changed","Share of workers changing workplace or employment status",(r,_)=>$"{r.ChangedShare:P1}");
        Column("Lost","Assignments above 90 minutes at updated expected times",(r,_)=>$"{r.RejectedWorkers:N0}");
        Column("Restored","Flow back to a workplace after a reduction in the preceding round",
            (r,i)=>i == 0 ? "—" : $"{r.ReturningWorkers:N0}");
    }

    public void Calculate(TrafficParcel[] parcels, TrafficSettings settings)
    {
        InvalidatePlan();
        if (parcels.Length == 0)
        {
            _status.Text = "Place blocks on the map first.";
            return;
        }
        Run(token => WorkAccess.Calculate(parcels, settings, token), "");
    }

    private void ToggleCongestion()
    {
        if (_base is not { } plan || _preview != null) return;
        _moving = false;
        if (plan.Congestion is { } estimate)
        {
            if (_turnYear == null && _turn?.Departures.Any(d => d.Total > 0) == true)
            {
                CalculateRequested?.Invoke();
                return;
            }
            if (_turn != null)
            {
                var free = estimate.Free;
                InvalidatePlan();
                Run(token =>
                {
                    token.ThrowIfCancellationRequested();
                    _ = free.Unrestricted;
                    return free;
                }, "");
                return;
            }
            _base = estimate.Free;
            _link = -1;
            _jobs.ButtonPressed = true;
            Refresh();
        }
        else if (_forecast != null)
        {
            _base = _forecast;
            _link = _forecast.Congestion!.Hotspot;
            _pressure.ButtonPressed = true;
            Refresh();
        }
        else Run(plan.EstimateCongestion, "", estimate: true);
    }

    private async void Run(Func<CancellationToken, WorkAccess> compute, string transfer, bool estimate = false)
    {
        using var request = new CancellationTokenSource();
        _running = request;
        _status.Text = estimate ? "Estimating road and signal delays…" : "Calculating job access and matching workers…";
        _results.Visible = false;
        _calculate.Text = "Cancel";
        try
        {
            var result = await Task.Run(() => compute(request.Token), request.Token);
            if (request.IsCancellationRequested || !IsInsideTree()) return;
            if (estimate)
            {
                _forecast = _base = result;
                _link = result.Congestion!.Hotspot;
                _pressure.ButtonPressed = true;
            }
            else if (transfer == "") _base = result;
            else
            {
                _preview = result;
                _experiment = transfer;
                bool changed = Enumerable.Range(0, result.Parcels.Length)
                    .Any(i => Math.Abs(result.JobsFrom[i].InRange - _base!.JobsFrom[i].InRange) > 1e-7);
                (result.Congestion?.Upgrade >= 0 ? _pressure : changed ? _change : _timeChange).ButtonPressed = true;
            }
            Refresh();
            if (!estimate && transfer == "") FitRequested?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsInsideTree() && _running == request) _status.Text = ex.Message;
        }
        finally
        {
            if (_running == request && IsInsideTree())
            {
                _running = null;
                _calculate.Text = "Calculate access";
                if (request.IsCancellationRequested) _status.Text = "Calculation cancelled.";
                _results.Visible = _base != null;
                _fit.Disabled = _base == null;
            }
        }
    }

    public override void _ExitTree() => _running?.Cancel();

    public void SelectLink(int link)
    {
        if (_running != null || link < 0 || Map?.Roads != true) return;
        _link = link;
        Refresh();
    }

    public void SelectBlock(int i)
    {
        if (_base == null || _running != null) return;
        if (_moving)
        {
            if (i == _selected) return;
            _moving = false;
            var source = _selected;
            var amount = Math.Min(_amount.Value, _base.Jobs[source]);
            var original = _base;
            _move.Text = "Move from here";
            _amount.Editable = true;
            Run(token => original.MoveJobs(source, i, amount, token),
                $"Preview   ·   {amount:N2} jobs moved from {source} to {i}");
            return;
        }
        _selected = i;
        if (_preview == null)
        {
            _amount.MaxValue = Math.Ceiling(_base.Jobs[i] * 100) / 100;
            _amount.Value = _amount.MaxValue;
        }
        Refresh();
    }

    public void Hover(string text)
    {
        _pair.Text = _moving ? "Click another block to receive the jobs." : text.Length > 0 ? text :
            Map?.Roads == true ? Map.DescribeRoad(_link) :
            Map?.Economic == true ? (_selected >= 0 ? Map.Describe(_selected) : "Point to a block for its economic estimates.") :
            Map?.Travel == true ? "Point to another block to see the round trip." :
            Map?.Layer == AccessLayer.TimeChange ? "Point to a block to compare daily commutes." :
            "Point to a block for its exact catchment.";
    }

    private void Refresh()
    {
        if (_base == null) return;
        var a = _preview ?? _base;
        var c = a.Congestion;
        _officeRow.Visible = _shopRow.Visible = a.Economy != null;
        var layer = _pressure.ButtonPressed ? AccessLayer.Pressure : _timeChange.ButtonPressed ? AccessLayer.TimeChange :
            _change.ButtonPressed ? AccessLayer.Change : _workers.ButtonPressed ? AccessLayer.Workers :
            _from.ButtonPressed ? AccessLayer.FromHome : _to.ButtonPressed ? AccessLayer.ToWork : AccessLayer.Jobs;
        if (a.Economy != null)
            foreach (var (key,button) in _economy)
                if (button.ButtonPressed) layer = key;
        Map = new AccessMap(_preview == null ? c?.Free ?? _base : _base, a, layer, _selected) { SelectedLink = _link };
        if (Map.Roads) _moving = false;
        _estimate.Text = c == null ? "Estimate congestion" : "Return to free flow";
        _estimate.Disabled = _preview != null;
        _pressure.Disabled = c == null;
        _relief.Visible = Map.Roads;
        _transfer.Visible = !Map.Roads && _turn == null;
        _upgrade.Visible = _turn == null;
        _reset.Visible = _preview != null && !Map.Roads;
        _reset.Text = _preview?.Congestion?.Upgrade >= 0 ? "Undo service test" : "Reset job move";
        _worst.Disabled = c == null || c.Hotspot < 0;
        _upgrade.Text = _preview != null ? _reset.Text : "Test +50% service";
        _upgrade.Disabled = _preview == null && (c == null || _link < 0 || c.Resources[c.Critical[_link]].PeakRatio == 0);
        _basis.Text = c == null ? "90 min per working day  ·  Free-flow boulevards" :
            "90 min per working day  ·  Estimated congestion";
        _from.Disabled = _to.Disabled = _selected < 0;
        _change.Disabled = _timeChange.Disabled = _preview == null && c == null;
        _move.Disabled = _selected < 0 || _preview != null || _amount.Value <= 0;
        _move.Text = _moving ? "Cancel move" : "Move from here";
        _amount.Editable = _selected >= 0 && !_moving && _preview == null && _amount.MaxValue > 0;
        _status.Text = _experiment != "" ? _experiment : c == null ?
            "Includes access at both ends. No congestion." : "Fixed routes and demand   ·   No spillback or feedback";
        if (_turn != null)
        {
            string mode = _turnYear is int year ? $"Saved {year}" : "Turn preview";
            if (_turn.Experimental) mode = "Averaging test";
            if (_turn.Fractional) mode += _turn.ShadowPricing ? " · Priced hiring" : " · Fractional";
            string passes = _turn.Rounds.Length == 1 ? "1 round" : $"{_turn.Rounds.Length} rounds";
            _status.Text = $"{mode}   ·   {passes}   ·   {(_turn.Settled ? "Settled" : "Unsettled")}" +
                $"\n{(_turn.Warm ? "Prior expectations" : "Free-flow start")}   ·   Fixed job supply";
            if (_turn.Experimental) _status.Text += "\nPreview only. No wage or shopping feedback.";
            double far = _turn.Departures.Sum(d => d.TooFar);
            double cut = _turn.Departures.Sum(d => d.NoReturnPath);
            if (far+cut>0)
                _status.Text += $"\n{far+cut:N1} {(_turnYear == null ? "would leave" : "left")}   ·   {far:N1} too far   ·   {cut:N1} cut off";
        }
        if (a.UsesQualifications) _status.Text += "\nReach shows average compatible opportunities.";
        if (c?.Unsettled == true) _status.Text += "\nUnsettled queues. Times and benefits are uncertain.";
        _status.AddThemeColorOverride("font_color", c?.Unsettled == true || _turn?.Settled == false ? UiKit.Accent : UiKit.Muted);
        Legend(Map);
        Hover("");
        _city.Text = Summary(a);
        _site.Text = Map.Roads ? PressureDetails(c!) :
            _selected < 0 ? "Select a block to inspect employment or edit its occupancy." : Details(a, _selected);
        _stock.Visible = !Map.Roads && _selected >= 0 && _preview == null;
        if (_stock.Visible) ShowStock();
        _note.Text = Map.Roads ? "Tests hold trips and routes fixed. Spillback and later traffic from delayed trips are omitted." :
            "Moving jobs holds roads and residents fixed. Previews leave the save and weekday traffic unchanged.";
        if (_turn != null)
            _note.Text = "Only workers with no possible commute to any compatible job leave. Expected times guide job choice. The road map shows the last matching round. The final check uses the resulting trips. Spillback is omitted.";
        Changed?.Invoke();
    }

    private void ShowStock()
    {
        if (StockAt?.Invoke(_selected) is not { } s) { _stock.Visible = false; return; }
        if (_editing == s.Id) return;
        _editing = s.Id;
        _inventory.Text = $"This copy   ·   {s.Residents:N1} residents   ·   {s.ZonedResidents:N1} capacity\n" +
            (s.ZonedHomes.HasValue ? $"Homes   {s.OccupiedHomes:N1} occupied of {s.BuiltHomes:N1} built   ·   {s.ZonedHomes:N1} zoned" :
            s.ZonedResidents > 0 ? "Dwelling count unknown · resident capacity only" : "No housing") +
            $"\nJobs   {s.ActiveJobs.Total:N1} active of {s.BuiltJobs.Total:N1} built   ·   {s.ZonedJobs.Total:N1} zoned";
        if (s.Last is { } last)
            _inventory.Text += $"\n{last.Year}   ·   {last.Employed:N1} employed residents   ·   {last.Filled:N1} jobs filled";
        if (s.Last?.Economy is { } prev)
            _inventory.Text += $"\nLast turn   ·   {prev.OfficeFilled:N0} office workers   ·   {prev.Customers:N0} retail visits";
        if (s.TryCohorts(out var cohorts))
            _inventory.Text += $"\n{s.SeedYear} age profile   ·   " + string.Join("   ", cohorts.Select(b => $"{b.Range}y {b.Total:N0}"));
        void Set(int i, double value, double max)
        {
            _shares[i].Value = max > 0 ? 100*value/max : 0;
        }
        Set(0,s.BuiltResidents,s.ZonedResidents);
        Set(1,s.Residents,s.BuiltResidents);
        Set(2,s.BuiltJobs.Total,s.ZonedJobs.Total);
        Set(3,s.ActiveJobs.Total,s.BuiltJobs.Total);
        _shares[4].Value = 100*s.Skills.QualifiedShare;
        _shares[5].Value = 100*s.Skills.RequiredShare;
    }

    private void Legend(AccessMap map)
    {
        foreach (var child in _key.GetChildren()) { _key.RemoveChild(child); child.QueueFree(); }
        void Key(Color color, string text)
        {
            var label = UiKit.Body("■ " + text);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.AddThemeColorOverride("font_color", color.Lightened(.44f));
            label.AddThemeFontSizeOverride("font_size", 14);
            _key.AddChild(label);
        }
        var s = AccessMap.Scale;
        if (map.Economic)
        {
            var (low,high) = map.Range;
            if (map.Layer == AccessLayer.Prices) (low,high) = (high,low);
            if (!double.IsFinite(low)) Key(s[0],"No applicable blocks");
            else if (low == high) Key(s[3],map.Tick(low));
            else for (int k=0; k<4; k++)
                Key(s[k+1],(high>low ? "≥" : "≤") + map.Tick(low+(high-low)*k/4));
            _hint.Text = map.Layer switch
            {
                AccessLayer.Cluster => "Office workers weighted by meeting time. Dots mark staffed offices.",
                AccessLayer.Pay => "Potential daily office pay. Base 100. Dots mark staffed offices.",
                AccessLayer.Productivity => "Potential output per office worker. Base 100. Dots mark staffed offices.",
                AccessLayer.Prices => "Basket price, base 100. Lighter is cheaper. Grey means no staffed shop.",
                AccessLayer.Variety => "Product variety, base 100. Grey means no staffed shop.",
                _ => "Share of shopping visits served by home. Grey means no demand."
            };
        }
        else if (map.Roads)
        {
            var colors = AccessMap.LoadScale;
            Key(colors[0],"Idle"); Key(colors[1],"<80%"); Key(colors[2],"≤100%"); Key(colors[3],"≤150%"); Key(colors[4],">150%");
            _hint.Text = "Peak demand vs service. Select a direction to test relief.";
        }
        else if (map.Travel)
        {
            Key(s[4],"≤15"); Key(s[3],"≤30"); Key(s[2],"≤60"); Key(s[1],"≤90"); Key(AccessMap.Over,">90"); Key(s[0],"No route");
            _hint.Text = $"Round trip in minutes {(map.Employers ? "to" : "from")} block {_selected}. White dots mark {(map.Employers ? "homes" : "jobs")}.";
        }
        else if (map.Layer == AccessLayer.TimeChange)
        {
            Key(s[3],"Shorter"); Key(AccessMap.Over,"Longer"); Key(s[1],"Within 1 s"); Key(s[0],"No comparison");
            _hint.Text = "Mean daily commute of matched residents compared with " + (_preview == null ? "free flow." : "the original plan.");
        }
        else if (map.Layer == AccessLayer.Change)
        {
            Key(AccessMap.Over,"Lost access"); Key(s[0],"Unchanged"); Key(s[3],"Gained access");
            _hint.Text = "Change in jobs within 90 minutes compared with " + (_preview == null ? "free flow." : "the original plan.");
        }
        else
        {
            Key(s[0],"None"); Key(s[1],"<25%"); Key(s[2],"<50%"); Key(s[3],"<75%"); Key(s[4],"75–100%");
            _hint.Text = map.Employers ? "Share of all workers who can commute here. Dots mark homes." :
                "Share of all jobs reachable from here. White dots mark job sites.";
        }
    }

    private string PressureDetails(CongestionEstimate c)
    {
        if (_link < 0) return "No road demand to inspect.";
        int g = c.Critical[_link];
        var r = c.Resources[g];
        string Wait(double seconds) => seconds >= 120 ? $"{seconds/60:N1} min" : $"{seconds:0.#} s";
        string selected = $"Selected   ·   {c.Kind(g)} {_link}   ·   Peak {r.PeakRatio:P0}\n" +
            $"Local delay   {Wait(r.Delay.Out)} out   ·   {Wait(r.Delay.Back)} back";
        if (_turn?.HiringPrices is { } prices && c == _turn.Plan.Congestion)
            selected += $"\nHiring penalty   {Wait(prices[g].Out)} out   ·   {Wait(prices[g].Back)} back" +
                "\nEquivalent time used only to compare jobs.";
        if (c.Upgrade >= 0 && _base?.Congestion is { } before)
        {
            double change = c.OutDelay + c.BackDelay - before.OutDelay - before.BackDelay;
            string effect = Math.Abs(change) >= 120 ? $"{change/60:+0.0;-0.0;0} min" : $"{change:+0.00;-0.00;0} s";
            selected += $"\nPer worker   {effect}   ·   Change over limit   {c.OverBudgetWorkers-before.OverBudgetWorkers:+#,0;-#,0;0}" +
                $"\nChange of ≥1 s   ·   {c.FasterWorkers:N0} faster   ·   {c.SlowerWorkers:N0} slower";
        }
        return selected;
    }

    private string Summary(WorkAccess a)
    {
        string Line(string title, Employment m)
        {
            var assigned = m.Assigned.Sum();
            var minutes = assigned > 0 ? $"{(m.OutSeconds.Sum()+m.BackSeconds.Sum())/assigned/60:0.#} min" : "—";
            return $"{title}   {assigned:N0} placed   ·   {m.Unmatched.Sum():N0} unmatched   ·   {minutes}";
        }
        var m = a.Limited;
        if (a.Congestion is { } c)
        {
            if (_turn != null)
            {
                var r = _turn.Rounds[^1];
                var review = _turn.Review;
                string check = review?.Filled > 0
                    ? $"Final check   ·   {review.MeanSeconds/60:N1} min average   ·   {review.ShareBelow90:P1} under 90 min\n" +
                      $"Target   ·   About 60 min   ·   At least 90% under 90 min\n" +
                      $"{review.PositionCoverage:P1} of all positions filled under 90 min\n"
                    : "Final check   ·   No assigned commutes\n";
                if (review?.Response is { } response)
                    check += $"{response.ChangedShare:P1} would switch without averaging\n";
                if (review?.MeanAbsoluteError is double error)
                {
                    string gap = error < 60 ? $"{error:N1} s" : $"{error/60:N1} min";
                    string warning = _turn.Fractional && error > 30 ? "   ·   Above 30 s" : "";
                    check += $"Expected vs final   ·   Mean error {gap}{warning}\n";
                }
                string text = Line("Expected",m) + $"\n{m.Vacant.Sum():N0} vacant   ·   {r.Unresolved:N2} workers unresolved" +
                    $"\nLast round   ·   {r.ChangedShare:P1} changed matches or status" +
                    $"\n{r.RejectedWorkers:N0} lost eligibility   ·   {r.OtherChanges:N0} other changes" +
                    $"\n{r.ReturningWorkers:N0} assignments restored at earlier workplaces" +
                    $"\n{r.PlacementChange:P2} net change in employment as share of workforce" +
                    $"\nMean absolute change   {r.OutChange/60:N1} min out   ·   {r.BackChange/60:N1} back" +
                    $"\nPotential trips   ·   {r.OpportunityChange/60:N1} min mean absolute change" +
                    $"\nPairs crossing 90 min   {r.LostPairs:N0} lost   ·   {r.RestoredPairs:N0} restored" +
                    $"\n{r.RawRejected:N0} previous matches over 90 min before smoothing" +
                    $"\n{review?.Above90:N0} commutes over 90 min in the final check" +
                    $"\n{c.Overloaded:N0} overloads   ·   {c.SpillbackRisks:N0} spillback risks" +
                    $"\nGate offers   {r.Pending:N0} pending   ·   {r.MeterResidual:N0} unresolved   ·   {c.Deferred:N0} deferred";
                if (r.MeanChangeSeconds is double seconds && r.MeanPayChange is double wage)
                    text += $"\nMean commute shifted by {seconds/60:N2} min   ·   Mean pay by {wage:P2}";
                if (_turn.Fractional)
                    text += $"\n{r.Retained:N0} reserved   ·   Trial reduction of {r.QuantityCut:N1} hires";
                if (_turn.ShadowPricing)
                    text += $"\n{r.PricedGates:N0} priced roads and turns" +
                        $"\nLargest price change   ·   {r.MaxPriceChange:N1} s   ·   Limit 30 s" +
                        $"\nMean hiring penalty   ·   {r.MeanPenalty/60:N1} min equivalent" +
                        "\nPrices affect hiring only. Travel times exclude them.";
                if (a.Economy is { } blocks)
                {
                    double staff = blocks.Sum(b => b.OfficeFilled), served = blocks.Sum(b => b.VisitsServed);
                    string office = staff > 0 ? $"{100*blocks.Sum(b => b.OfficeFilled*b.OfficePay)/staff:N1}" : "—";
                    string resident = r.Placed > 0 ? $"{100*blocks.Sum(b => b.ResidentPayTotal)/r.Placed:N1}" : "—";
                    string shop = served > 0 ? $"\nBasket {100*blocks.Sum(b => b.BasketTotal)/served:N1}" +
                        $"   ·   Variety {100*blocks.Sum(b => b.Variety*b.Customers)/served:N1}" +
                        $"   ·   {blocks.Sum(b => b.ShopSeconds)/served/60:N1} min round trip" : "";
                    check += $"Pay index   ·   Office {office}   ·   All jobs {resident}\n" +
                        $"Shopping   {served:N0} served   ·   {blocks.Sum(b=>b.Unmet):N0} unmet" + shop +
                        $"\n{r.ShoppingChanged:P1} changed visits   ·   {r.ShoppingResidual:N2} unresolved\n";
                }
                else if (c.UnmetShopping > 0) text += $"\n{c.UnmetShopping:N0} unmet shopping visits";
                if (review != null && (review.Pending > .01 || review.MeterResidual > .01))
                    text += $"\nFinal check uncertain   ·   {review.Pending:N1} pending   ·   {review.MeterResidual:N1} unresolved";
                return check + text;
            }
            string delay = double.IsFinite(c.OutDelay) ?
                $"Extra time   {c.OutDelay/60:N1} min out   ·   {c.BackDelay/60:N1} min back" : "No matched baseline trips";
            var summary = $"{delay}\n{c.OverBudgetWorkers:N0} of {c.Free.Limited.Assigned.Sum():N0} original workers over 90 min\n" +
                $"{c.Overloaded:N0} overloaded resources   ·   {c.SpillbackRisks:N0} spillback risks\n" +
                $"Trial rematch   {m.Assigned.Sum():N0} placed   ·   {m.Unmatched.Sum():N0} unmatched";
            if (c.Unsettled)
                summary += $"\nGate estimates   {c.Outstanding:N0} pending   ·   {c.ResidualOffers:N0} unresolved";
            if (Map?.Roads == true && c.Deferred >= 1)
                summary += $"\n{c.Deferred:N0} deferred road or signal requests";
            if (m.Residual.Sum() > 0.01) summary += $"\n{m.Residual.Sum():N1} worker matches unresolved";
            return summary;
        }
        var result = $"City   ·   {a.Workforce.Sum():N0} workers   ·   {a.Jobs.Sum():N0} jobs\n" +
            Line("No cap", a.Unrestricted) + "\n" + Line("90 min", m) +
            $"\n{a.Unrestricted.AboveBudget.Sum():N0} previously over limit   ·   {m.Vacant.Sum():N0} vacancies";
        if (m.Recovered > 0) result += $"\n{m.Recovered:N1} extra matches from job exchanges.";
        if (m.Residual.Sum() > 0.000001) result += $"\n{m.Residual.Sum():G3} workers unresolved.";
        if (_preview != null) result += "\n" + Line("Before", _base!.Limited);
        return result;
    }

    private string Details(WorkAccess a, int i)
    {
        var m = a.Limited;
        var jobs = a.JobsFrom[i];
        var pool = a.WorkersFor[i];
        var text = $"Block {i}   ·   {jobs.InRange:N0} jobs in reach   ·   {pool.InRange:N0} workers in reach\n" +
            $"Jobs   {jobs.LastFiveMinutes:N0} at 85–90 min   ·   {jobs.OverBudget:N0} over   ·   {jobs.Unreachable:N0} cut off\n" +
            $"Residents   {m.Assigned[i]:N1} placed   ·   {m.Unmatched[i]:N1} unmatched\n" +
            $"Workplace   {a.Jobs[i]-m.Vacant[i]:N1} filled   ·   {m.Vacant[i]:N1} vacant";
        if (m.Bands is { } skills)
            text += $"\nQualified   {skills.QualifiedEmployed[i]:N1} employed   ·   {skills.RequiredFilled[i]:N1} restricted jobs filled";
        if (a.Economy?[i] is { } b)
        {
            text += $"\nOffices   {b.OfficeFilled:N1} filled   ·   {b.EffectiveOffices:N0} effective nearby" +
                $"\nPotential   ·   Output {100*b.Productivity:N1}   ·   Office pay {100*b.OfficePay:N1}";
            if (m.Assigned[i] > 0)
                text += $"\nMean pay of employed residents   {100*b.ResidentPayTotal/m.Assigned[i]:N1}";
            if (b.VisitCapacity > 0)
                text += $"\nRetail   {b.RetailFilled:N1} staff   ·   {b.Customers:N1} of {b.VisitCapacity:N1} visits" +
                    $"\nBasket {100*b.BasketPrice:N1}   ·   Variety {100*b.Variety:N1}   ·   Market {b.CustomerMarket:N0}";
            if (b.VisitsRequested > 0)
                text += $"\nShopping   {b.VisitsServed:N1} served   ·   {b.Unmet:N1} unmet   ·   {b.Unresolved:N2} unresolved";
            if (b.VisitsServed > 0)
                text += $"\nMean basket paid {100*b.BasketTotal/b.VisitsServed:N1}   ·   {b.ShopSeconds/b.VisitsServed/60:N1} min round trip";
            if (a.ShoppingAccess(i) is { } reach)
            {
                text += reach.NearestSeconds is double seconds
                    ? $"\nNearest shop   {seconds/60:N1} min round trip   ·   {reach.Capacity:N0} slots in reach"
                    : "\nNo known round trip to a staffed shop";
                if (reach.Disconnected + reach.Unknown > 0)
                    text += $"\nRetail slots   {reach.Disconnected:N0} cut off   ·   {reach.Unknown:N0} unknown";
            }
        }
        if (_turn != null && _turn.Departures[i].Total > 0)
            text += $"\n{_turn.Departures[i].Total:N1} {(_turnYear == null ? "would leave" : "left")}   ·   {a.Parcels[i].Population:N1} residents remaining";
        if (m.Assigned[i] > 0)
        {
            text += $"\nMean commute   {m.OutSeconds[i]/m.Assigned[i]/60:0.#} min out   ·   {m.BackSeconds[i]/m.Assigned[i]/60:0.#} min back";
            var bands = new double[3];
            foreach (var (work, count) in m.Workplaces[i])
                bands[a.Cost(i, work).Total switch { <= 1800 => 0, <= 3600 => 1, _ => 2 }] += count / m.Assigned[i];
            text += $"\nDaily   ≤30 min {bands[0]:P0}   ·   30–60 {bands[1]:P0}   ·   60–90 {bands[2]:P0}";
        }
        if (_turn == null && a.Unrestricted.AboveBudget[i] > 0)
            text += $"\nNo cap   {a.Unrestricted.Assigned[i]:N1} placed   ·   {a.Unrestricted.AboveBudget[i]:N1} over limit";
        if (jobs.Unknown > 0) text += $"\n{jobs.Unknown:N1} positions with unknown travel time";
        if (_preview != null || a.Congestion != null)
            text += $"\nBefore   {Map!.Base.JobsFrom[i].InRange:N0} in reach   ·   {Map.Base.Limited.Assigned[i]:N1} placed";
        return text;
    }
}
