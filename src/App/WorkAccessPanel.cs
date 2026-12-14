using Godot;

namespace Megablock;

public enum AccessLayer
{
    Jobs, Workers, FromHome, ToWork, Change, TimeChange, Pressure, Reservations, ParkingDay, ParkingHome,
    Cluster, Productivity, Pay, Prices, Variety, Served, Labour, Customers, Businesses, RetailUse, Viability, Idle,
    OfficeRent, OfficeMargin, RetailRent, RetailMargin,
    HomeBudget, HomeNeed, Vacancy, LandValue,
    AskingRent, PricedOut, AffordableFit, Construction, PopulationChange, JobOpenings, HomeChanges
}

public sealed record AccessMap(WorkAccess Base, WorkAccess Plan, AccessLayer Layer, int Selected,
    CensusReport?[]? Census = null, HomeSize? RentSize = null, DevelopmentPlan? Growth = null)
{
    public int SelectedGate { get; init; } = -1;
    internal CommuteDelay[] Delays { get; init; } = [];
    public int SelectedLink => SelectedGate<0 ? -1 : Plan.Congestion!.Link(SelectedGate);
    public bool Roads => Layer is AccessLayer.Pressure or AccessLayer.Reservations;
    public bool Parking => Layer is AccessLayer.ParkingDay or AccessLayer.ParkingHome;
    private ParkingPeriod Period(BlockParking parking) => Layer==AccessLayer.ParkingDay ? parking.Day : parking.Home;
    internal string ParkingSummary()
    {
        double spaces=0,used=0,away=0,denied=0;
        foreach (var site in Plan.Parcels)
            if (site.Parking is { } p)
            {
                var r=Period(p);
                spaces+=p.Supply.Total;
                used+=r.Used;
                away+=r.Elsewhere;
                denied+=r.Shortage;
            }
        return $"{used:N0} of {spaces:N0} spaces reserved   ·   {away:N0} in other blocks   ·   {denied:N0} requests without parking";
    }

    internal string ParkingDetails(int i)
    {
        if (Plan.Parcels[i].Parking is not { } p) return "";
        var r=Period(p);
        string time=r.Reserved>0 ? $"Search {r.SearchSeconds:N0} s   ·   Walk {r.WalkSeconds/60:N1} min   ·   Extra drive {r.DriveSeconds/60:N1} min" :
            "No parking time measured";
        return $"Block {i}   ·   {p.Supply.Total:N0} spaces\n" +
            $"{p.Supply.Street:N0} curbside   ·   {p.Supply.Homes:N0} homes\n" +
            $"{p.Supply.Jobs.Total:N0} from jobs   ·   {p.Supply.CommercialFloor:N0} from retail floor\n" +
            $"{r.Used:N1} spaces reserved here, including {Math.Max(0,r.Used-r.Reserved+r.Elsewhere):N1} from other blocks\n" +
            $"{r.Requested:N1} requests   ·   {r.Elsewhere:N1} parked elsewhere   ·   {r.Shortage:N1} unmet\n"+time;
    }
    public double[]? Reserved { get; init; }
    public double[]? ReservedWait { get; init; }
    private int ReservedGate(int link)
    {
        var c=Plan.Congestion!;
        int best=link;
        for(int g=c.Left(link);g<=c.Through(link);g++)
            if (Reserved![g]>Reserved[best]) best=g;
        return best;
    }

    public double RoadRatio(int link) => Layer==AccessLayer.Reservations ?
        Reserved![ReservedGate(link)] : Plan.Congestion!.Resources[link].PeakRatio;

    internal Color RoadColor(double ratio)
    {
        if (ratio<=0) return MapScale.Missing;
        if (Layer==AccessLayer.Reservations && ratio>=1-1e-8) return MapScale.Unknown;
        return Scale.ColorFor(ratio*100);
    }
    public bool Economic => Layer >= AccessLayer.Cluster;
    public bool Housing => Layer >= AccessLayer.HomeBudget;
    public bool Renting => Layer is >= AccessLayer.AskingRent and <= AccessLayer.AffordableFit;
    public bool Development => Layer>=AccessLayer.Construction;
    internal bool Markets => Layer is >= AccessLayer.Labour and <= AccessLayer.RetailMargin;
    public bool Office => Layer is AccessLayer.Cluster or AccessLayer.Productivity or AccessLayer.Pay;
    public bool Marker(int i) => Parking ? false : Economic
        ? Office && Plan.Economy![i].OfficeFilled > 0
        : Layer is not (AccessLayer.Change or AccessLayer.TimeChange) && (Employers ? Plan.Workforce[i] : Plan.Jobs[i]) > 0;

    internal MapScale Scale { get; } = MapScale.Create(Layer, Bounds(Plan,Layer,Census,RentSize,Growth), Plan.Congestion?.Spillback != null);

    private static (double,double) Bounds(WorkAccess a, AccessLayer layer,CensusReport?[]? census,HomeSize? size,DevelopmentPlan? growth)
    {
        if (layer is AccessLayer.Jobs or AccessLayer.Workers)
        {
            var sites = layer == AccessLayer.Jobs ? a.JobsFrom : a.WorkersFor;
            return (0, sites.Length == 0 ? 0 : sites.Max(site => site.InRange));
        }
        if (layer < AccessLayer.Cluster || layer >= AccessLayer.Construction || a.Economy == null) return default;
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        for (int i=0;i<a.Economy.Length;i++)
        {
            double v = layer is >= AccessLayer.Labour and <= AccessLayer.RetailMargin
                ? BusinessText.Value(layer,a,i,growth?.Changes[i]) : DisplayValue(a.Economy[i],layer,census?[i],size);
            if (!double.IsFinite(v)) continue;
            lo = Math.Min(lo,v);
            hi = Math.Max(hi,v);
        }
        return (lo,hi);
    }

    private static double DisplayValue(BlockEconomy e, AccessLayer layer,CensusReport? census,HomeSize? size)
    {
        double value = Metric(e,layer,census,size);
        if (layer==AccessLayer.LandValue) return Math.Round(value*LandText.Scale,6);
        // All other economic values except worker counts use base 100.
        return Math.Round(layer==AccessLayer.Cluster ? value : value*100,5);
    }

    private static double Metric(BlockEconomy e, AccessLayer layer,CensusReport? census,HomeSize? size) => layer switch
    {
        AccessLayer.LandValue when census?.Land is { } land => land.PerM2,
        AccessLayer.AskingRent when RentText.Rate(census?.Rents,size) is double rate => Math.Round(rate,3),
        AccessLayer.PricedOut when census?.Rents is { Comparable: >1e-8 } r => r.PricedOut.Total/r.Comparable,
        AccessLayer.AffordableFit when census?.Rents is { Demand: >0 } r => r.Fit/r.Demand,
        AccessLayer.HomeBudget when census?.Income.Budget?.Total is { Count: >0 } b => b.HousingLimit/b.Count,
        AccessLayer.HomeNeed when census?.Housing is { Fit: { } fit, Demand.Total: >0 } h =>
            fit.Unmet.Total/h.Demand.Total,
        AccessLayer.Vacancy when census?.Housing is { Built: >0, Vacant: double vacant } v =>
            vacant/v.Built.Value,
        AccessLayer.Cluster => e.EffectiveOffices,
        AccessLayer.Productivity => e.Productivity,
        AccessLayer.Pay => e.OfficePay,
        AccessLayer.Prices when e.VisitCapacity > 0 => e.BasketPrice,
        AccessLayer.Variety when e.VisitCapacity > 0 => e.Variety,
        AccessLayer.Served when e.VisitsRequested > 0 => e.VisitsServed/e.VisitsRequested,
        _ => double.NaN
    };


    public string DescribeRoad(int gate)
    {
        if (gate < 0 || Plan.Congestion is not { } c) return "";
        int link=c.Link(gate);
        int g=Layer==AccessLayer.Reservations ? ReservedGate(link) : gate;
        if (Layer==AccessLayer.Reservations)
            return $"{c.Kind(g)} {link}   ·   {Reserved![g]:P1} of available work capacity\n" +
                (ReservedWait is {} waits ? $"Peak planned wait {waits[g]/60:N1} min   ·   Limit {TrafficSettings.Minutes} min"
                    : "Peak share reserved after shopping demand.");
        var r = c.Resources[g];
        string title=g==link ? $"{c.Kind(link)} {link}" : $"Road {link}   ·   {c.Kind(g)}";
        if (c.Spillback != null)
            return $"{title}   ·   Peak service use {r.PeakRatio:P0}\n" +
                (c.Resources[link].BlockedEntry ? "Full queue restricted upstream entry" :
                    $"Peak road queue   {c.Resources[link].MaxBacklog:N1} vehicles");
        if (r.PeakRatio == 0) return $"{title}   ·   No estimated demand";
        return $"{title}   ·   {TrafficSettings.Clock(r.PeakBin)}   ·   {r.PeakRatio:P0} of service\n" +
            $"Requested {r.DesiredPerHour:N0}   ·   Metered {r.MeteredPerHour:N0}   ·   Limit {r.ServicePerHour:N0} veh/h";
    }
    public bool Travel => Layer is AccessLayer.FromHome or AccessLayer.ToWork;
    public bool Employers => Layer is AccessLayer.Workers or AccessLayer.ToWork;
    public (int Home, int Job) Pair(int i) => Employers ? (i, Selected) : (Selected, i);
    public double Delta(int i) => Plan.JobsFrom[i].InRange - Base.JobsFrom[i].InRange;
    public double TimeDelta(int i) => Plan.Limited.MeanSeconds(i) - Base.Limited.MeanSeconds(i);
    private double InRange(int i) => (Employers ? Plan.WorkersFor[i] : Plan.JobsFrom[i]).InRange;

    public Color Fill(int i)
    {
        if (Parking && Plan.Parcels[i].Parking is { } p)
        {
            var r=Period(p);
            return r.Shortage>1e-7 ? MapScale.Unknown : p.Supply.Total>0 ?
                Scale.ColorFor(100*r.Used/p.Supply.Total) : r.Elsewhere>0 ? MapScale.AtRisk : MapScale.Missing;
        }
        if (Markets) return Scale.ColorFor(BusinessText.Value(Layer,Plan,i,Growth?.Changes[i]));
        if (Development && Growth is { } growth)
        {
            var change=growth.Changes[i];
            return MapScale.GrowthColor(Layer,change.BuiltShare,change);
        }
        if (Economic)
            return Scale.ColorFor(DisplayValue(Plan.Economy![i],Layer,Census?[i],RentSize));
        if (Layer == AccessLayer.TimeChange)
        {
            double seconds=TimeDelta(i);
            return Math.Abs(seconds)<1 ? MapScale.Neutral : Scale.ColorFor(seconds/60);
        }
        if (Layer == AccessLayer.Change)
        {
            double delta=Delta(i);
            return Math.Abs(delta)<=1e-7 ? MapScale.Missing : Scale.ColorFor(delta);
        }
        if (!Travel) return Scale.ColorFor(InRange(i));
        var (h,j) = Pair(i);
        var c = Plan.Cost(h,j);
        return c.Eligibility switch
        {
            WorkEligibility.Unreachable => MapScale.Missing,
            WorkEligibility.OverBudget => MapScale.Loss,
            WorkEligibility.Feasible => Scale.ColorFor(c.Total/60),
            _ => MapScale.Unknown
        };
    }

    internal SimulationArea[]? Areas { get; init; }

    internal string WithArea(int i,string text)
    {
        if (Areas==null || i<0 || Roads) return text;
        var a=Areas[i];
        string label=a.Quarter>=0 ? $"Block {a.Members[0]}  ·  Quarter {a.Quarter+1}/4"
            : a.Members.Length==1 ? $"Block {a.Members[0]}"
            : $"{a.Side/SimConstants.BlockCells}×{a.Side/SimConstants.BlockCells}  ·  Blocks {string.Join(", ",a.Members)}";
        string prefix=$"Block {i}";
        return text.StartsWith(prefix,StringComparison.Ordinal)
            ? $"{label}\nArea {i}"+text[prefix.Length..] : $"{label}\n{text}";
    }

    public string Describe(int i) => WithArea(i,DescribeSite(i));

    private string DescribeSite(int i)
    {
        if (i < 0) return "";
        if (Parking && Plan.Parcels[i].Parking is { } p)
        {
            var r=Period(p);
            return $"Block {i}   ·   {r.Used:N0} of {p.Supply.Total:N0} reserved here\n" +
                $"{r.Elsewhere:N1} parked elsewhere   ·   {r.Shortage:N1} unmet";
        }
        if (Markets && Growth!=null) return BusinessText.Hover(i,Growth.Changes[i],Layer);
        if (Development && Growth!=null) return GrowthText.Hover(i,Growth.Changes[i]);
        if (Layer==AccessLayer.LandValue) return LandText.Describe(i,Census?[i]?.Land);
        if (Renting) return RentText.Describe(Layer,i,Census?[i],RentSize);
        if (Housing) return HousingText.Describe(Layer,i,Census?[i]);
        if (Economic)
        {
            var e = Plan.Economy![i];
            if (Office) return $"Block {i}   ·   {e.EffectiveOffices:N0} effective office workers\n" +
                $"Output {e.Productivity*100:N1}   ·   Pay {e.OfficePay*100:N1}   ·   {e.OfficeFilled:N0} hired";
            if (Layer == AccessLayer.Served)
                return $"Block {i}   ·   {e.VisitsServed:N1} of {e.VisitsRequested:N1} visits served\n" +
                    $"{e.Unmet:N1} unmet   ·   {e.Unresolved:N2} unresolved" +
                    (e.RoadDenied is >0 ? $"\n{e.RoadDenied:N1} of the unmet visits lacked road capacity" : "");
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
            string count = Scale.Format(InRange(i));
            var change = Layer == AccessLayer.Change ? $"  ({Delta(i):+#,0;-#,0;0})" : "";
            return $"Block {i}   ·   {count} {(Employers ? "workers" : "jobs")} in range{change}";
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
            WorkEligibility.Feasible when Plan.Parcels[h].Parking?.WorkerShare==0 ||
                Plan.Parcels[j].Parking?.JobShare==0 => "no available parking",
            WorkEligibility.Feasible when Plan.Compatibility(h,j) == 0 => "no compatible qualification",
            WorkEligibility.Feasible => $"{Plan.Limited.WorkersAt(h,j):N1} assigned of {Plan.Jobs[j]:N0} positions",
            _ => "unknown cost"
        };
        return $"Home {h}  →  Workplace {j}     ·     {why}\nOut {Leg(cost.Out)}    Back {Leg(cost.Back)}    Day {Leg(cost.Total)}";
    }
}

public partial class WorkAccessPanel : VBoxContainer
{
    private readonly Button _fit = UiKit.MakeButton("Fit blocks");
    private readonly Button _feedback = UiKit.MakeButton("Preview turn");
    private readonly Button _saved = UiKit.MakeButton("Show turn results");
    private readonly Button _report = UiKit.MakeButton("Travel & housing report");
    public event Action<EmploymentFeedback,bool>? ReportRequested;
    public event Action? SavedRequested;

    public void SavedYear(int? year)
    {
        _saved.Visible = year.HasValue;
        _saved.Text = $"Show {year} results";
    }

    public void HistoryStatus(string text) => _status.Text = text;
    private readonly OptionButton _hiring = new() { CustomMinimumSize = new Vector2(0,34) };
    private readonly Button _rounds = UiKit.MakeButton("Show hiring rounds",true);
    private readonly HBoxContainer _history = new();
    public event Action? HiringChanged;
    private static readonly (NetworkMode Mode, bool Fractional)[] HiringOptions =
    [
        TurnSnapshot.DefaultHiring,
        (NetworkMode.Reroute, false),
        (NetworkMode.QueuedBoth, false),
        (NetworkMode.Spillback, false)
    ];
    public (NetworkMode Mode, bool Fractional) HiringChoice => HiringOptions[_hiring.Selected];

    // Historical reports still name the original comparison method.
    internal static string Method(NetworkMode mode, bool fractional = false) => mode switch
    {
        NetworkMode.Fixed => "Fixed routes",
        NetworkMode.Shared => "Shared capacity",
        NetworkMode.Reroute => "Adaptive routes",
        NetworkMode.Both => "Shared capacity + adaptive routes",
        NetworkMode.Queued => "Queued capacity",
        NetworkMode.QueuedBoth => "Queued capacity + adaptive routes",
        NetworkMode.Spillback when fractional => "Fractional + spillback + adaptive routes",
        NetworkMode.Spillback => "Spillback + adaptive routes",
        _ => "Standard hiring"
    };
    // The last report describes history. It never selects the next forecast.
    public void ResetHiring()
    {
        _hiring.Select(Array.IndexOf(HiringOptions, TurnSnapshot.DefaultHiring));
        _adaptive.Visible = true;
    }
    private EmploymentFeedback? _turn;
    private int? _turnYear;
    private readonly VBoxContainer _stock = new();
    private readonly Label _inventory = UiKit.Body("");
    private readonly SpinBox[] _shares = new SpinBox[6];
    private readonly SpinBox[] _weights = new SpinBox[10];
    private readonly VBoxContainer _legacy = new(), _custom = new();
    private readonly OptionButton _skillMode = new();
    private Guid? _editing;
    public event Action? FeedbackRequested;
    public event Action? AdaptiveRequested;
    private readonly Button _adaptive = UiKit.MakeButton("Adaptive preview  ·  Experimental");
    public Func<int, BlockStock?>? StockAt;
    public event Action<Guid,double,double,double,double,QualificationMix>? EditStock;
    private readonly Label _status = UiKit.Body("", true);
    private readonly Label _city = UiKit.Body("");
    private readonly Label _site = UiKit.Body("");
    private readonly Label _hint = UiKit.Body("", true);
    private readonly Label _pair = UiKit.Body("");
    private readonly HBoxContainer _directions;
    private readonly Button _destinations, _origins;
    private readonly Label _delays = UiKit.Body("");
    private bool _preferOrigins;
    private readonly MapLegend _legend = new();
    private readonly VBoxContainer _results = new();
    private readonly Dictionary<AccessLayer,Button> _layers = new();
    private readonly OptionButton _rentSize = new();
    private readonly List<(Button Tab, VBoxContainer Page, ButtonGroup Modes, Func<bool> Available)> _pages = new();
    private readonly Button _worst = UiKit.MakeButton("Highest peak");
    private readonly Button _delay = UiKit.MakeButton("Most delay");
    private readonly HBoxContainer _hotSpots=new();
    private readonly PressureTable _pressure = new();
    private readonly Label _note;
    private readonly Label _basis = UiKit.Body("Daily commute limit  ·  90 minutes round trip", true);
    private int _gate = -1;
    private int _peak = -1;
    private WorkAccess? _base;
    private int _selected = -1;

    public event Action? FitRequested;
    public event Action? FocusPressureRequested;
    public event Action? Changed;
    public AccessMap? Map { get; private set; }

    public WorkAccessPanel()
    {
        AddThemeConstantOverride("separation", 9);
        AddChild(Row(_feedback, _fit));
        AddChild(_saved);
        _saved.Visible = false;
        _saved.TooltipText = "Inspect this year's employment, travel and development estimates without recalculating.";
        _saved.Pressed += () => SavedRequested?.Invoke();
        foreach (var (method, fractional) in HiringOptions)
        {
            int limit = EmploymentFeedback.RoundLimit(fractional, method);
            _hiring.AddItem($"{Method(method, fractional)}  ·  Up to {limit} rounds");
        }
        AddChild(_hiring);
        _hiring.TooltipText = "Preview turn and Next turn let commuters switch routes to avoid congestion. " +
            $"Queued capacity also limits hiring by road and signal capacity, allowing up to {TrafficSettings.Minutes} minutes of planned waiting per road or turn. " +
            "Spillback lets full roads block upstream turns. " +
            "Fractional hiring keeps a share of eligible matches while workers adjust their routes. The default uses up to 30 rounds.";
        AddChild(_adaptive);
        _adaptive.TooltipText = "Pool neighbouring blocks and split dense blocks into quarters. " +
            "Area estimates use fresh market histories for changed areas. Next turn recalculates on the original blocks.";
        _adaptive.Pressed += () => AdaptiveRequested?.Invoke();
        _hiring.ItemSelected += _ =>
        {
            _adaptive.Visible = HiringChoice == TurnSnapshot.DefaultHiring;
            HiringChanged?.Invoke();
        };
        _feedback.TooltipText = "Preview pay, shopping, departures and congestion. Next turn uses this preview if the city stays unchanged.";
        _feedback.Pressed += () => FeedbackRequested?.Invoke();
        AddChild(_basis);
        AddChild(_status);
        _fit.Pressed += () => FitRequested?.Invoke();
        AddChild(_results);
        _results.AddThemeConstantOverride("separation", 9);
        _results.Visible = false;
        _results.AddChild(_report);
        _report.Pressed += () =>
        {
            if (_turn?.Behaviour!=null) ReportRequested?.Invoke(_turn,_turnYear==null);
        };
        var tabs = new HBoxContainer();
        var tabGroup = new ButtonGroup();
        _results.AddChild(tabs);
        void Page(string name, Func<bool> available, params (AccessLayer Layer,string Title)[][] rows)
        {
            var tab=UiKit.MakeButton(name,true,tabGroup);
            tab.SizeFlagsHorizontal=SizeFlags.ExpandFill;
            tab.CustomMinimumSize=new Vector2(0,36);
            tab.AddThemeStyleboxOverride("normal",new StyleBoxEmpty());
            tab.AddThemeStyleboxOverride("pressed",new StyleBoxFlat
            {
                BgColor=UiKit.Panel,BorderColor=UiKit.Accent,BorderWidthBottom=3
            });
            tab.AddThemeColorOverride("font_color",UiKit.Muted);
            tabs.AddChild(tab);
            var page=new VBoxContainer();
            page.AddThemeConstantOverride("separation",6);
            _results.AddChild(page);
            var modes=new ButtonGroup();
            _pages.Add((tab,page,modes,available));
            Button Mode((AccessLayer Layer,string Title) item)
            {
                var button=UiKit.MakeButton(item.Title,true,modes);
                _layers[item.Layer]=button;
                button.Pressed+=Refresh;
                return button;
            }
            foreach (var row in rows) page.AddChild(Row(row.Select(Mode).ToArray()));
            _layers[rows[0][0].Layer].ButtonPressed=true;
            tab.Pressed+=Refresh;
        }
        Page("Access",()=>true,
            [(AccessLayer.Jobs,"Jobs in reach"),(AccessLayer.Workers,"Worker pool"),(AccessLayer.Change,"Job change")],
            [(AccessLayer.FromHome,"From this home"),(AccessLayer.ToWork,"To this workplace"),(AccessLayer.TimeChange,"Time change")],
            [(AccessLayer.Pressure,"Road pressure"),(AccessLayer.Reservations,"Work capacity")],
            [(AccessLayer.ParkingDay,"Day parking"),(AccessLayer.ParkingHome,"Home parking")]);
        Page("Growth",()=>_turn?.Growth!=null,
            [(AccessLayer.Construction,"Built share"),(AccessLayer.HomeChanges,"Homes ±")],
            [(AccessLayer.PopulationChange,"Residents ±"),(AccessLayer.JobOpenings,"Jobs ±")]);
        Page("Business",()=>_base?.Economy!=null,
            [(AccessLayer.Cluster,"Office density"),(AccessLayer.Productivity,"Productivity"),(AccessLayer.Pay,"Office pay")],
            [(AccessLayer.Prices,"Basket price"),(AccessLayer.Variety,"Variety"),(AccessLayer.Served,"Visits served")],
            [(AccessLayer.Labour,"Labour"),(AccessLayer.Customers,"Customers"),(AccessLayer.Businesses,"Businesses")],
            [(AccessLayer.RetailUse,"Retail use"),(AccessLayer.Viability,"Viability"),(AccessLayer.Idle,"Idle space")],
            [(AccessLayer.OfficeRent,"Office rent"),(AccessLayer.OfficeMargin,"Office margin")],
            [(AccessLayer.RetailRent,"Retail rent"),(AccessLayer.RetailMargin,"Retail margin")]);
        Page("Housing",()=>_turn?.Census!=null,
            [(AccessLayer.HomeBudget,"Housing budget"),(AccessLayer.HomeNeed,"Unit and size gap"),(AccessLayer.Vacancy,"Vacancy")],
            [(AccessLayer.AskingRent,"Asking rent"),(AccessLayer.LandValue,"Land value")],
            [(AccessLayer.PricedOut,"Priced out"),(AccessLayer.AffordableFit,"Affordable fit")]);
        void Focus(int gate)
        {
            SelectLink(gate);
            if (Map?.Layer==AccessLayer.Pressure) FocusPressureRequested?.Invoke();
        }
        _worst.Pressed += () => Focus(TopGate());
        _delay.Pressed += () => Focus(DelayGate());
        _delay.TooltipText="Select the road or turn with the most estimated vehicle-hours of delay.";
        _pressure.Chosen+=SelectLink;
        _rentSize.AddItem("All sizes   ·   Mean per built home");
        _rentSize.AddItem("Compact   ·   Below 50 m²");
        _rentSize.AddItem("Standard   ·   50 to below 80 m²");
        _rentSize.AddItem("Family   ·   80 m² or more");
        _rentSize.ItemSelected += _ => Refresh();
        _results.AddChild(_rentSize);
        _results.AddChild(_legend);
        _results.AddChild(_pressure);
        _hint.AddThemeFontSizeOverride("font_size",15);
        _results.AddChild(_hint);
        _pair.CustomMinimumSize = new Vector2(0, 48);
        _pair.AddThemeColorOverride("font_color", UiKit.Accent);
        _results.AddChild(_pair);
        var directions = new ButtonGroup();
        _destinations = UiKit.MakeButton("Destinations", true, directions);
        _origins = UiKit.MakeButton("Origins", true, directions);
        _destinations.Pressed += () => { _preferOrigins = false; Refresh(); };
        _origins.Pressed += () => { _preferOrigins = true; Refresh(); };
        _directions = Row(_destinations, _origins);
        _results.AddChild(_directions);
        _results.AddChild(_delays);
        _worst.SizeFlagsHorizontal=_delay.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        _hotSpots.AddChild(_worst);
        _hotSpots.AddChild(_delay);
        _results.AddChild(_hotSpots);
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
            (i<4 ? _stock : _legacy).AddChild(Row(UiKit.Body(fields[i]), _shares[i]));
        }
        _skillMode.AddItem("Qualifications by cohort and job sector");
        _skillMode.AddItem("Custom qualification weights");
        _skillMode.AddItem("Two levels · legacy shares");
        _stock.AddChild(_skillMode);
        _stock.AddChild(_legacy);
        _stock.AddChild(_custom);
        _skillMode.ItemSelected += _ => ShowSkillFields();
        _custom.AddChild(Row(UiKit.Body("Level"),UiKit.Body("Workers"),UiKit.Body("Jobs")));
        for (int q=0;q<Levels.Count;q++)
        {
            SpinBox Field(int index) => _weights[index] = new SpinBox { MinValue=0, MaxValue=100, Step=.01 };
            _custom.AddChild(Row(UiKit.Body(Levels.Name(q)), Field(q), Field(q+5)));
        }
        _custom.AddChild(UiKit.Body("Weights are relative within each column. Leave a column at zero to use the cohort or sector mix.",true));
        _legacy.AddChild(UiKit.Body("The two groups use the lowest and highest levels. Two zero shares restore automatic estimates.",true));
        var save = UiKit.MakeButton("Apply to this block and preview turn");
        _stock.AddChild(save);
        _stock.AddChild(UiKit.Body("The highest requirements fill first. Workers can take jobs at or below their level.",true));
        save.Pressed += () =>
        {
            if (_editing is Guid id)
            {
                double housing=_shares[0].Value/100,occupied=_shares[1].Value/100;
                // The controls round percentages. An edit to jobs alone must
                // preserve the exact dwelling stocks and any shared homes.
                if (StockAt?.Invoke(_selected) is { ZonedHomes: >0 } s && s.Id==id)
                {
                    double original=s.BuiltResidents/s.ZonedResidents;
                    if (Math.Abs(housing-original)<=.000050001) housing=original;
                    if (s.BuiltHomes is >0 && s.OccupiedHomes is double used)
                    {
                        double share=used/s.BuiltHomes.Value;
                        if (Math.Abs(occupied-share)<=.000050001) occupied=share;
                    }
                }
                EditStock?.Invoke(id,housing,occupied,_shares[2].Value/100,_shares[3].Value/100,ReadQualifications());
            }
        };
        _stock.AddChild(UiKit.Body("Edits change this copy only. Reducing occupancy removes residents from this scenario. Undo is available until the turn advances.", true));
        _note = UiKit.Body("", true);
        _results.AddChild(_note);
        InvalidatePlan();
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

    private void SelectLayer(AccessLayer layer)
    {
        var mode=_layers[layer];
        _pages.First(p=>p.Modes==mode.ButtonGroup).Tab.ButtonPressed=true;
        mode.ButtonPressed=true;
    }

    public void InvalidatePlan()
    {
        _base = null;
        _turn = null;
        _rounds.Visible = _rounds.ButtonPressed = _history.Visible = false;
        _editing = null;
        _selected = -1;
        _preferOrigins = false;
        _gate = _peak = -1;
        _basis.Text = "Daily commute limit  ·  90 minutes round trip";
        SelectLayer(AccessLayer.Jobs);
        _status.Text = "Preview employment, congestion, shopping, housing and growth without advancing the year.";
        _results.Visible = false;
        _fit.Disabled = true;
        Map = null;
        Changed?.Invoke();
    }

    public void BeginFeedback(bool advance,bool adaptive=false)
    {
        InvalidatePlan();
        _saved.Disabled = true;
        _adaptive.Disabled = true;
        _hiring.Disabled = true;
        _feedback.Text = "Cancel";
        _status.Text = (advance ? "Advancing two years" : adaptive ? "Previewing adaptive grid" : "Previewing employment") +
            $" · {Method(HiringChoice.Mode, HiringChoice.Fractional)}…";
    }

    public void EndFeedback(string? failure)
    {
        _saved.Disabled = false;
        _adaptive.Disabled = false;
        _hiring.Disabled = false;
        _feedback.Text = "Preview turn";
        if (failure != null) _status.Text = failure;
    }

    public void ShowFeedback(EmploymentFeedback result, int? year)
    {
        _turn = result;
        _turnYear = year;
        _report.Disabled = result.Behaviour==null;
        _report.TooltipText = result.Behaviour==null ? "This turn predates the travel report." :
            "Compare round trips, job access, shopping and housing across recent turns.";
        _base = result.Plan;
        _fit.Disabled = false;
        _results.Visible = true;
        var c=result.Plan.Congestion!;
        _peak=-1;
        for (int i=0;i<c.Resources.Length;i++)
            if (c.Resources[i].PeakRatio>(_peak<0 ? 0 : c.Resources[_peak].PeakRatio)) _peak=i;
        _gate=c.Hotspot>=0 ? c.Critical[c.Hotspot] : _peak;
        ShowRounds(result.Rounds);
        if (result.Growth?.Total is { HomesRemoved: >1e-7 } or { HomesSplit: >1e-7 } or { Changed: 0, HomesAtRisk: >1e-7 })
            SelectLayer(AccessLayer.HomeChanges);
        else if (result.Growth?.Total.Changed>0) SelectLayer(AccessLayer.PopulationChange);
        else SelectLayer(AccessLayer.Jobs);
        Refresh();
    }

    internal static string StabilityStatus(FeedbackRound round,bool settled)
    {
        if (round.Outcomes==null) return settled ? "Settled" : "Unsettled";
        if (settled) return "Stable economy";
        if (round.Outcomes.Window?.Stable==true) return "Stable economy · Travel uncertain";
        return round.Outcomes.Window is { StableHomeShare: not null, MeanSeconds: not null } ?
            "Economy changing" : "Stability unmeasured";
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

    // Pressure picks a road or either movement group. The reservation view
    // continues to pick a whole directed link.
    public void SelectLink(int gate)
    {
        if (gate < 0 || Map?.Roads != true) return;
        _gate = gate;
        Refresh();
    }

    public void SelectBlock(int i)
    {
        if (_base == null) return;
        _selected = i;
        Refresh();
    }

    public void Hover(string text)
    {
        _pair.Text = text.Length > 0 ? text :
            Map?.Roads == true ? Map.DescribeRoad(_gate) :
            Map?.Parking == true ? (_selected>=0 ? Map.Describe(_selected) : "Point to a block to see parking demand and overflow.") :
            Map?.Development == true && _selected < 0 ? "Point to a block to see its turn changes." :
            Map?.Economic == true ? (_selected >= 0 ? Map.Describe(_selected) : "Point to a block for its economic estimates.") :
            Map?.Travel == true ? "Point to another block to see the round trip." :
            Map?.Layer == AccessLayer.TimeChange ? (_selected >= 0 ? Map.Describe(_selected) :
                "Select a block to see its top three commute delays.") :
            "Point to a block for its exact catchment.";
    }

    private int DelayGate() => Map?.Plan.Congestion is { Hotspot: >=0 } c ? c.Critical[c.Hotspot] : -1;

    private int TopGate()
    {
        if (Map?.Plan.Congestion is not { } c) return -1;
        if (Map.Layer!=AccessLayer.Reservations || Map.Reserved is not { Length: >0 } v) return _peak;
        double peak=v.Max();
        return peak>0 ? c.Link(Array.IndexOf(v,peak)) : -1;
    }

    private CommuteDelay[] ShowDelays(WorkAccess plan, WorkAccess free, AccessLayer layer)
    {
        _directions.Visible = _delays.Visible = layer == AccessLayer.TimeChange && _selected >= 0;
        if (!_directions.Visible) return [];

        _destinations.Text = $"Destinations from {_selected}";
        _origins.Text = $"Origins to {_selected}";
        _destinations.Disabled = plan.Limited.Assigned[_selected] <= 0;
        _origins.Disabled = plan.Jobs[_selected] <= 0;
        bool origins = !_origins.Disabled && (_preferOrigins || _destinations.Disabled);
        (origins ? _origins : _destinations).ButtonPressed = true;
        var delays = plan.TopDelays(free, _selected, origins);
        _delays.Text = delays.Length == 0 ? "No extra commute time found between blocks." :
            string.Join("\n", delays.Select((d, rank) =>
                $"{rank + 1}    Block {(origins ? d.Home : d.Job)}    ·    {d.Workers:N1} workers    ·    +{d.ExtraSeconds/60:N1} min each"));
        return delays;
    }

    private void Refresh()
    {
        if (_base == null) return;
        var a = _base;
        var c = a.Congestion;
        foreach (var page in _pages) page.Tab.Visible=page.Available();
        _layers[AccessLayer.Reservations].Visible = _turn?.ReservedShare!=null;
        for (var k=AccessLayer.Labour;k<=AccessLayer.Idle;k++)
            _layers[k].Visible=_turn?.Growth?.Total.Business!=null;
        var quotes=_turn?.Growth?.Changes.Any(c=>c.Business?.OfficeRent!=null || c.Business?.RetailRent!=null)==true;
        for (var k=AccessLayer.OfficeRent;k<=AccessLayer.RetailMargin;k++)
            _layers[k].Visible=quotes;
        _layers[AccessLayer.LandValue].Visible = _turn?.Census?.Any(r=>r?.Land!=null)==true;
        _layers[AccessLayer.ParkingDay].Visible=_layers[AccessLayer.ParkingHome].Visible=
            a.Parcels.Length>0 && a.Parcels[0].Parking!=null;
        _layers[AccessLayer.FromHome].Disabled = _layers[AccessLayer.ToWork].Disabled = _selected < 0;
        _layers[AccessLayer.Pressure].Disabled = c == null;
        var active=_pages.First(p=>p.Tab.ButtonPressed);
        var layer=_layers.First(kv=>kv.Value.ButtonGroup==active.Modes && kv.Value.ButtonPressed).Key;
        if (!active.Tab.Visible || !_layers[layer].Visible || _layers[layer].Disabled)
        {
            layer=AccessLayer.Jobs;
            SelectLayer(layer);
        }
        foreach (var page in _pages) page.Page.Visible=page.Tab.ButtonPressed;
        _rentSize.Visible = layer==AccessLayer.AskingRent;
        HomeSize? size = _rentSize.Visible && _rentSize.Selected>0 ? (HomeSize)(_rentSize.Selected-1) : null;
        Map = new AccessMap(c!.Free, a, layer, _selected,_turn?.Census,size,_turn?.Growth)
            { Areas = _turn?.Areas, SelectedGate = _gate, Reserved = _turn?.ReservedShare, ReservedWait = _turn?.ReservedWait,
                Delays=ShowDelays(a, c.Free, layer) };
        _hotSpots.Visible = Map.Roads;
        _worst.TooltipText = layer != AccessLayer.Pressure ? "" : c.Spillback != null
            ? "Zoom to the highest estimated share of service used in ten minutes."
            : "Zoom to the highest 10-minute ratio of metered demand to estimated service.";
        _worst.Text = layer==AccessLayer.Reservations ? "Highest reserved share" : "Highest peak";
        _worst.Disabled = !Map.Roads || TopGate()<0;
        _delay.Visible = layer==AccessLayer.Pressure;
        _delay.Disabled = DelayGate()<0;
        _pressure.ShowSelection(Map);
        _basis.Text = c == null ? "Daily commute limit  ·  90 minutes round trip" :
            "90 min per working day  ·  Estimated congestion";
        if (_turn != null)
        {
            string mode = _turnYear is int year ? $"Turn {year}" : "Turn preview";
            if (_turn.Areas is { } areas)
                mode = $"Adaptive preview  ·  {areas.Length:N0} areas";
            if (_turn.NetworkMode!=NetworkMode.None) mode = Method(_turn.NetworkMode, _turn.Fractional) + "\n" + mode;
            else if (_turn.Fractional) mode += _turn.ShadowPricing ? " · Priced hiring" : " · Fractional";
            string passes = _turn.Rounds.Length == 1 ? "1 round" : $"{_turn.Rounds.Length} rounds";
            _status.Text = $"{mode}   ·   {passes}   ·   {StabilityStatus(_turn.Rounds[^1],_turn.Settled)}" +
                $"\n{(_turn.Warm ? "Prior expectations" : "Free-flow start")}   ·   Jobs updated after hiring";
            if (_turn.Areas!=null)
                _status.Text += "\nNext turn recalculates on original blocks.";
            double far = _turn.Departures.Sum(d => d.TooFar);
            double cut = _turn.Departures.Sum(d => d.NoReturnPath);
            if (far+cut>0)
                _status.Text += $"\n{far+cut:N1} workers {(_turnYear == null ? "would leave" : "left")}   ·   {far:N1} too far   ·   {cut:N1} cut off";
        }
        if (Map.Layer==AccessLayer.HomeChanges && Map.Growth?.Total is { } growth)
            _status.Text += $"\nHomes   ·   {growth.HomesBuilt:N1} built   ·   {growth.HomesRemoved:N1} removed" +
                (growth.HomesSplit>1e-7 ? $"   ·   {growth.HomesSplit:N1} split" : "") + GrowthText.Risk(growth.HomesAtRisk);
        else if (a.UsesQualifications && layer is AccessLayer.Jobs or AccessLayer.Workers)
            _status.Text += "\nReach shows average compatible opportunities.";
        if (c?.Unsettled == true) _status.Text += "\nUnsettled queues. Times and benefits are uncertain.";
        _status.AddThemeColorOverride("font_color", c?.Unsettled == true || _turn?.Settled == false ? UiKit.Accent : UiKit.Muted);
        Legend(Map);
        Hover("");
        bool housing = Map.Housing && _turn?.Census!=null;
        _city.Text = Map.Markets ? BusinessText.City(Map.Growth!.Total.Business!,layer) :
            Map.Parking ? Map.ParkingSummary() :
            Map.Development ? GrowthText.City(_turn!.Growth!.Total,_turnYear.HasValue) :
            layer==AccessLayer.LandValue ? LandText.City(_turn!) :
            Map.Renting ? RentText.City(_turn!.Census!,_turn.Settled) :
            housing ? HousingText.City(_turn!.Census!,_turn.Settled) : Summary(a);
        if (!Map.Markets && !Map.Parking && !housing && a.Limited.BySkill is { } groups && QualificationGap.City(groups) is { Minimum: >0 } gap)
        {
            var minimum = Levels.Name(gap.Minimum) + (gap.Minimum==Levels.Count-1 ? "" : " or higher");
            _city.Text += $"\n{minimum}   ·   {gap.Required:N0} jobs   ·   {gap.Available:N0} eligible workers" +
                $"\nAt least {gap.Vacancies:N1} jobs would remain vacant even with instant travel.";
        }
        _site.Text = Map.Roads ? PressureDetails(c!) :
            _selected < 0 ? (Map.Areas==null ? "Select a block to inspect its estimates or edit occupancy."
                : "Select an area to see its estimates and original blocks. Use Preview turn to edit occupancy.") :
            Map.Markets ? BusinessText.Block(_selected,a,Map.Growth!.Changes[_selected],layer) :
            Map.Parking ? Map.ParkingDetails(_selected) :
            Map.Development ? GrowthText.Block(_selected,_turn!.Growth!.Changes[_selected]) :
            layer==AccessLayer.LandValue ? LandText.Block(_selected,_turn!) :
            Map.Renting ? RentText.Block(_selected,_turn!.Census![_selected]) :
            housing ? HousingText.Block(_selected,_turn!.Census![_selected]) : Details(a, _selected);
        _site.Text = Map.WithArea(_selected,_site.Text);
        _stock.Visible = _turn?.Areas==null && !Map.Roads && _selected >= 0;
        if (_stock.Visible) ShowStock();
        _note.Text = "Worker departures require an infeasible commute to every compatible job. The road map shows the last matching round. The final check uses the resulting trips. " +
            (c?.Spillback == null ? "Spillback is omitted." :
                "Experimental spillback estimates queues every ten minutes. A full road limits entry from upstream.");
        if (housing)
            _note.Text = "The gap assumes one suitable home per housing group in its current block. Occupancy stays unchanged. Housing limits estimate what households could pay.";
        if (Map.Renting)
            _note.Text = "Local bids, dwelling size, access to jobs and shops, and spare supply shape rents. Existing asking rents move halfway toward the target per turn.";
        if (_turn?.Growth!=null)
            _note.Text = Map.Development ? "Moves and construction take effect at turn end. Retirees seek affordable homes within a 30-minute round trip of staffed shops. After four years without a suitable option they leave." :
                _note.Text+" Employment, rents and occupancy describe conditions before end-of-turn development.";
        if (layer==AccessLayer.LandValue)
            _note.Text = "Before and after use the same asking rents. Only occupied homes count. The comparison uses the estimated size mix and excludes business premises.";
        Changed?.Invoke();
    }

    private void ShowSkillFields()
    {
        _custom.Visible = _skillMode.Selected==1;
        _legacy.Visible = _skillMode.Selected==2;
    }

    private QualificationMix ReadQualifications()
    {
        Levels? Column(int i)
        {
            var weights = new Levels(_weights[i].Value,_weights[i+1].Value,_weights[i+2].Value,
                _weights[i+3].Value,_weights[i+4].Value);
            return weights.Total>0 ? weights : null;
        }
        return _skillMode.Selected switch
        {
            1 => new(0,0,Column(0),Column(5)),
            2 => new(_shares[4].Value/100,_shares[5].Value/100),
            _ => default
        };
    }

    private void ShowStock()
    {
        if (StockAt?.Invoke(_selected) is not { } s) { _stock.Visible = false; return; }
        if (_editing == s.Id) return;
        _editing = s.Id;
        _inventory.Text = $"This copy   ·   {s.Residents:N1} residents\n" +
            (s.ZonedHomes.HasValue ? $"Homes   {s.OccupiedHomes:N1} occupied of {s.BuiltHomes:N1} built   ·   {s.PotentialHomes:N1} possible" :
            s.ZonedResidents > 0 ? "Dwelling count unknown · resident capacity only" : "No housing") +
            $"\nJobs   {s.ActiveJobs.Total:N1} active of {s.BuiltJobs.Total:N1} built   ·   {s.ZonedJobs.Total:N1} zoned";
        if (s.Division.Count>1e-7) _inventory.Text+=$"\n{2*s.Division.Count:N1} rentals from {s.Division.Count:N1} family homes";
        if (s.Residents>0) _inventory.Text+="\n"+GrowthText.HouseholdSize(s.Counts,false);
        if (s.Crowding>1e-7)
            _inventory.Text+=$"\n{s.Crowding:N1} residents above built capacity";
        if (s.Last is { } last)
            _inventory.Text += $"\n{last.Year}   ·   {last.Employed:N1} employed residents   ·   {last.Filled:N1} jobs filled";
        if (s.Last?.Economy is { } prev)
            _inventory.Text += $"\nLast turn   ·   {prev.OfficeFilled:N0} office workers   ·   {prev.Customers:N0} retail visits";
        if (s.TryCohorts(out var cohorts))
            _inventory.Text += $"\n{s.Population?.Year ?? s.SeedYear} age profile   ·   " + string.Join("   ", cohorts.Select(b => $"{b.Range}y {b.Total:N0}"));
        void Set(int i, double value, double max)
        {
            _shares[i].Value = max > 0 ? 100*value/max : 0;
        }
        Set(0,s.BuiltResidents,s.ZonedResidents);
        Set(1,s.OccupiedHomes ?? Math.Min(s.Residents,s.BuiltResidents),s.BuiltHomes ?? s.BuiltResidents);
        Set(2,s.BuiltJobs.Total,s.ZonedJobs.Total);
        Set(3,s.ActiveJobs.Total,s.BuiltJobs.Total);
        _shares[4].Value = 100*s.Skills.QualifiedShare;
        _shares[5].Value = 100*s.Skills.RequiredShare;
        _skillMode.Select(s.Skills.Binary ? 2 : s.Skills==default ? 0 : 1);
        for (int q=0;q<Levels.Count;q++)
        {
            _weights[q].Value = s.Skills.WorkerWeights?[q] ?? 0;
            _weights[5+q].Value = s.Skills.JobWeights?[q] ?? 0;
        }
        ShowSkillFields();
    }

    private void Legend(AccessMap map)
    {
        _legend.ShowScale(map.Scale,pressure:map.Layer==AccessLayer.Pressure);
        _hint.Visible=map.Layer!=AccessLayer.Pressure;
        _hint.Text = map.Layer switch
        {
            AccessLayer.ParkingDay => "Workers and peak shoppers share spaces. Select a block for estimated search, walking and overflow driving times per arrival.",
            AccessLayer.ParkingHome => "Space reserved for returning residents. Full blocks can use connected neighbours. Purple indicates unmet requests at the destination.",
            AccessLayer.Construction => "Mixed blocks average housing and workplace completion.",
            AccessLayer.HomeChanges => $"The city allows {100*DevelopmentPlan.NormalVacancy:0}% vacancy for turnover. Surplus homes come down after two turns. Zoning stays in place.",
            AccessLayer.PopulationChange => "Births minus deaths, plus net migration and local moves. Select a block for details.",
            AccessLayer.JobOpenings => "Positions opened minus closures. Next turn’s hiring uses the new total.",
            AccessLayer.Labour => "Workers within a 90-minute daily commute, weighted by travel time. Select a block for the qualification mix.",
            AccessLayer.Customers => "Potential daily visits weighted by shopping time, before competition for customers or space.",
            AccessLayer.Businesses => "Filled positions weighted by meeting time. A 20-minute round trip counts half.",
            AccessLayer.RetailUse => "Daily visits as a share of staffed capacity. Each employee can serve up to two visits.",
            AccessLayer.Viability => "Share of active positions supported by staffing and sales. Retail needs 1.5 daily visits per position.",
            AccessLayer.Idle => "Vacant workplace spaces after this turn. Two further turns without reuse remove the premises.",
            AccessLayer.OfficeRent => "Estimated daily rent for one office space. Nearby offices, labour access and vacancy affect the ask.",
            AccessLayer.RetailRent => "Estimated daily rent for one retail job space. Customer access and sales per built space affect the ask.",
            AccessLayer.OfficeMargin => "Estimated office output less payroll and rent per active space. Red indicates a loss.",
            AccessLayer.RetailMargin => "Estimated contribution from served visits less payroll and rent per active space. Red indicates a loss.",
            AccessLayer.Cluster => "Office workers weighted by meeting time. Dots mark staffed offices.",
            AccessLayer.Pay => "Potential daily pay relative to a base of 100. Dots mark staffed offices.",
            AccessLayer.Productivity => "Potential output per office worker relative to a base of 100. Dots mark staffed offices.",
            AccessLayer.Prices => "Lighter blocks have cheaper baskets. The base price is 100.",
            AccessLayer.Variety => "Product variety at staffed shops relative to a base of 100.",
            AccessLayer.HomeBudget => "Daily housing budget per group including retiree home equity where applicable. A medium wage equals 100.",
            AccessLayer.HomeNeed => "Current requests beyond local supply by count or size, before checking rents. Lighter means a smaller gap.",
            AccessLayer.Vacancy => "Share of built homes that are vacant before development.",
            AccessLayer.LandValue => "End of turn. Occupied homes at asking rent per m² of block land. One unit is 1/1,000 of a medium daily wage.",
            AccessLayer.AskingRent => "Daily rent per home. A medium wage equals 100. Lighter blocks are cheaper.",
            AccessLayer.PricedOut => "Lighter blocks have fewer housing groups priced out before competition.",
            AccessLayer.AffordableFit => "Housing groups that could afford a suitable local home, counting each home once.",
            AccessLayer.Served => "Share of requested shopping visits served, by home block.",
            AccessLayer.Reservations when map.ReservedWait!=null =>
                $"Full means another hire could exceed the {TrafficSettings.Minutes} min wait limit. Select a road to inspect peak planned waits.",
            AccessLayer.Reservations => "Peak work reservations on a road or its busiest turn. Full means no spare work capacity in at least one period.",
            AccessLayer.FromHome or AccessLayer.ToWork =>
                $"Daily round trip {(map.Employers ? "to" : "from")} {(map.Areas==null ? "block" : "area")} {_selected}. White dots mark {(map.Employers ? "homes" : "jobs")}.",
            AccessLayer.TimeChange => "Colors show the change in residents’ mean daily commute. Arrows rank total extra time vs. free flow for the same trips.",
            AccessLayer.Change => "Change in jobs within 90 minutes compared with free flow. Green means gains.",
            AccessLayer.Workers => "Workers who can commute here. The scale ends at the largest worker pool. White dots mark homes.",
            _ => "Jobs reachable from here. The scale ends at the highest count on the map. White dots mark job sites."
        };
    }

    private string PressureDetails(CongestionEstimate c)
    {
        if (_gate < 0) return "No road demand to inspect.";
        int link=c.Link(_gate);
        if (Map?.Layer==AccessLayer.Reservations && Map.Reserved is { } reserved)
        {
            string Value(int gate) => Map.ReservedWait is {} waits
                ? $"{reserved[gate]:P1}   ·   {waits[gate]/60:N1} min peak wait"
                : $"{reserved[gate]:P1}";
            return $"Work reservations on road {link}   ·   {Value(link)}\n" +
                $"Left turn   {Value(c.Left(link))}\nThrough / right   {Value(c.Through(link))}";
        }
        int g = _gate;
        var r = c.Resources[g];
        string signals = "";
        if (r.RedWait != default || r.GreenSaving != default)
        {
            string label = c.Spillback == null ? "Red wait included" : "Extra red wait";
            signals = $"\n{label}   {r.RedWait.Out:N1} s out   ·   {r.RedWait.Back:N1} s back";
            if (r.GreenSaving.Out >= .05 || r.GreenSaving.Back >= .05)
                signals += $"\nGreen wave saves   {r.GreenSaving.Out:N1} s out   ·   {r.GreenSaving.Back:N1} s back";
        }
        if (c.Spillback != null)
        {
            var approach = c.Resources[link];
            double storage = c.Graph.Links[link].LengthMeters * c.Graph.Links[link].Lanes * RoadFlow.JamDensityPerLane;
            return $"{c.Kind(g)} {link}   ·   Peak service use {r.PeakRatio:P0}\n" +
                $"Peak road queue   {approach.MaxBacklog:N1} of {storage:N1} vehicles\n" +
                (approach.BlockedEntry ? "Full queue restricted upstream entry" : "No upstream turns blocked") +
                $"\nRoad delay   {approach.Delay.Out/60:N1} min out   ·   {approach.Delay.Back/60:N1} min back" + signals;
        }
        string Wait(double seconds) => seconds >= 120 ? $"{seconds/60:N1} min" : $"{seconds:0.#} s";
        string selected = $"Selected   ·   {c.Kind(g)} {link}   ·   Peak {r.PeakRatio:P0}\n" +
            $"Estimated delay   {r.ExposureHours:N1} vehicle-hours\n" +
            $"Local delay   {Wait(r.Delay.Out)} out   ·   {Wait(r.Delay.Back)} back" + signals;
        if (_turn?.HiringPrices is { } prices && c == _turn.Plan.Congestion)
            selected += $"\nHiring penalty   {Wait(prices[g].Out)} out   ·   {Wait(prices[g].Back)} back" +
                "\nEquivalent time used only to compare jobs.";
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
        var c = a.Congestion!;
        var turn = _turn!;
        var r = turn.Rounds[^1];
        var review = turn.Review;
        string check = review?.Filled > 0
            ? $"Final check   ·   {review.MeanSeconds/60:N1} min average   ·   {review.ShareBelow90:P1} under 90 min\n" +
              $"Review   ·   40–75 min   ·   At least 90% under 90 min\n" +
              $"{review.PositionCoverage:P1} of all positions filled under 90 min\n"
            : "Final check   ·   No assigned commutes\n";
        if (review is { Spillback: not null, Pending: > .01 })
            check += $"Unfinished at midnight   ·   {review.Pending:N0} vehicles\n" +
                "Estimated travel times exclude waiting after midnight.\n";
        if (review?.MeanAbsoluteError is double error)
        {
            string gap = error < 60 ? $"{error:N1} s" : $"{error/60:N1} min";
            string warning = (turn.Fractional || turn.NetworkMode!=NetworkMode.None) && error > 30 ? "   ·   Above 30 s" : "";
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
            $"\n{review?.Above90:N0} commutes over 90 min in the final check";
        if (c.Spillback is { } storage && review?.Spillback is { } final)
            text += $"\nLast round   ·   {storage.FullRoads:N0} full roads   ·   {storage.BlockedRoads:N0} restricted entry" +
                $"\nFinal check   ·   {final.BlockedRoads:N0} roads blocked upstream turns" +
                $"\nAt midnight   ·   {final.Queued:N1} queued   ·   {final.Held:N1} waiting to enter";
        else
            text += $"\n{c.Overloaded:N0} overloads   ·   {c.SpillbackRisks:N0} spillback risks" +
            $"\nGate offers   {r.Pending:N0} pending   ·   {r.MeterResidual:N0} unresolved   ·   {c.Deferred:N0} deferred";
        if (r.MeanChangeSeconds is double seconds && r.MeanPayChange is double wage)
            text += $"\nMean commute shifted by {seconds/60:N2} min   ·   Mean pay by {wage:P2}";
        if (turn.Fractional)
            text += $"\n{r.Retained:N0} hires retained   ·   Trial reduction of {r.QuantityCut:N1} hires";
        if (m.BelowReservation is { } searching)
            text += $"\nOf those unmatched, {searching.Sum():N0} found no job worth the trip";
        if (r.Corridors is {} roads)
            text += $"\n{roads.OversubscribedRoads:N0} roads over capacity in initial bids   ·   {roads.Withheld:N0} proposed hires held back" +
                $"\n{roads.Accepted:N0} hired after sharing road capacity";
        else if (r.DeferredHires is double deferred)
            text += $"\nRoad delay changes deferred {deferred:N1} proposed hires this round";
        if (turn.ReservedShare!=null)
        {
            text += $"\n{r.BindingGates:N0} full work limits   ·   {r.FirstWaveDenied:N0} first offers cut" +
                $"\n{r.Refilled:N0} hires used spare capacity on retry.";
            if (review?.Queue is {} q)
                text += $"\n{q.QueuedGates:N0} roads or turns with planned queues" +
                    $"\nPeak wait {q.PeakSeconds/60:N1} min   ·   Limit {TrafficSettings.Minutes} min per road or turn" +
                    $"\nPeak local queue {q.PeakBacklog:N1} vehicles   ·   {q.EndBacklog:N2} left at midnight";
            if (review?.ShoppingOverlap>1e-7)
                text += review.Queue==null
                    ? $"\nRevised shopping exceeds reserved space by up to {review.ShoppingOverlap:G3} vehicles per 10 min."
                    : $"\nAfter shopping changes, up to {review.ShoppingOverlap:G3} vehicles miss a local queue deadline.";
        }
        if (turn.NetworkMode.HasFlag(NetworkMode.Reroute))
            text += $"\n{r.DetourLegs:N0} alternative commute legs   ·   {r.RouteChangeShare:P1} route shift";
        if (turn.ShadowPricing)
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
            check += $"Office pay factor {office}   ·   Mean wage index {resident}\n" +
                $"Shopping   {served:N0} served   ·   {blocks.Sum(b=>b.Unmet):N0} unmet" + shop +
                $"\n{r.ShoppingChanged:P1} changed visits   ·   {r.ShoppingResidual:N2} unresolved\n";
            double denied=blocks.Sum(b=>b.RoadDenied ?? 0);
            if (denied>0) check += $"{denied:N0} of the unmet visits lacked road capacity\n";
            if (turn.Census is { } reports)
            {
                var known = reports.OfType<CensusReport>().ToArray();
                double homes = known.Sum(v=>v.Homes.Homes);
                if (homes>0)
                {
                    check += $"Housing groups   {homes:N0}   ·   Income index per group   {100*known.Sum(v=>v.Income.Current)/homes:N1}\n" +
                        ClassText(known.Aggregate(default(IncomeClasses),(sum,v)=>sum+v.Income.Classes))+"\n" +
                        "Select a housing layer for budgets, rents and demand.\n";
                }
                if (known.Length<reports.Length) check += "Some household estimates are unavailable.\n";
            }
        }
        else if (c.UnmetShopping > 0) text += $"\n{c.UnmetShopping:N0} unmet shopping visits";
        if (review != null && (review.Pending > .01 || review.MeterResidual > .01))
            text += $"\nFinal check uncertain   ·   {review.Pending:N1} pending   ·   {review.MeterResidual:N1} unresolved";
        return check + text;
    }

    private static string ClassText(IncomeClasses c) =>
        $"Miserable {c.Miserable:N1}   ·   Poor {c.Poor:N1}   ·   Middle class {c.Middle:N1}\n" +
        $"Upper class {c.Upper:N1}   ·   Wealthy {c.Wealthy:N1}";

    private static string CensusText(CensusReport report)
    {
        var h = report.Homes;
        var p = report.Income;
        if (h.Homes<=0) return h.Youth>0 ? "\nNo adult households for the remaining dependants." : "";
        double scale = 100/h.Homes;
        return $"\nHousing groups   {h.Homes:N1}   ·   Potential households {h.Potential:N1}   ·   Dependants {h.Youth:N1}" +
            (h.UnsupportedYouth>0 ? $"\n{h.UnsupportedYouth:N1} dependants without a working-age carer" : "") +
            $"\nParent pairs   {h.Together:N1} together   ·   {h.Apart:N1} apart" +
            $"\nOther couples {h.Couples:N1}   ·   Singles {h.Singles:N1}   ·   Retirees {h.Retirees:N1}" +
            $"\nIncome per housing group   ·   100 = one medium base wage" +
            $"\nLabour {p.Labour*scale:N1}   ·   Capital {p.Capital*scale:N1}   ·   Transfers {p.Transfers*scale:N1}" +
            $"\nCurrent {p.Current*scale:N1}   ·   Permanent {p.Permanent*scale:N1}\n"+ClassText(p.Classes);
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
        if (m.BelowReservation is { } searching)
            text += $"\nOf those unmatched, {searching[i]:N1} found no job worth the trip";
        if (m.BySkill?[i] is { } levels)
        {
            text += "\nQualification   ·   Employed / workers   ·   Filled / jobs";
            for (int q=0;q<Levels.Count;q++)
                text += $"\n{Levels.Name(q)}   ·   {levels.Employed[q]:N1} / {levels.Workers[q]:N1}   ·   {levels.Filled[q]:N1} / {levels.Jobs[q]:N1}";
        }
        if (_turn?.Census?[i] is { } census) text += CensusText(census);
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
            if (b.RoadDenied is >0)
                text += $"\n{b.RoadDenied:N1} of the unmet visits lacked road capacity";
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
            text += $"\n{_turn.Departures[i].People:N1} {(_turnYear == null ? "would leave" : "left")} with family   ·   {a.Parcels[i].Population:N1} remaining before growth";
        if (m.Assigned[i] > 0)
        {
            text += $"\nMean commute   {m.OutSeconds[i]/m.Assigned[i]/60:0.#} min out   ·   {m.BackSeconds[i]/m.Assigned[i]/60:0.#} min back";
            var bands = new double[3];
            foreach (var (work, count) in m.Workplaces[i])
                bands[a.Cost(i, work).Total switch { <= 1800 => 0, <= 3600 => 1, _ => 2 }] += count / m.Assigned[i];
            text += $"\nDaily   ≤30 min {bands[0]:P0}   ·   30–60 {bands[1]:P0}   ·   60–90 {bands[2]:P0}";
        }
        if (jobs.Unknown > 0) text += $"\n{jobs.Unknown:N1} positions with unknown travel time";
        if (a.Congestion != null)
            text += $"\nBefore   {Map!.Base.JobsFrom[i].InRange:N0} in reach   ·   {Map.Base.Limited.Assigned[i]:N1} placed";
        return text;
    }
}
