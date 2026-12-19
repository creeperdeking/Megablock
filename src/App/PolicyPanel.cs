using Godot;

namespace Megablock;

public partial class PolicyPanel : ScrollContainer
{
    public EditorSession Session { get; set; } = null!;
    private readonly List<(SpinBox Field, Func<CityPolicy, double> Read)> _fields = [];
    private bool _syncing;
    private static readonly CityPolicy Transit = new(0.50, 0.65, 0.90, 3500, 0.55, 0.72,
        ResidentialDensityTier.LowRise90, TransitStationUpzoning: true, SeparateHeavyIndustry: true);
    private readonly OptionButton _tier = new();
    private readonly CheckBox _stations = new() { Text = "Upzone near rail stations" };
    private readonly CheckBox _separate = new() { Text = "Separate heavy industry" };

    public override void _Ready()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        AddChild(panel);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 8);
        panel.AddChild(body);
        body.AddChild(UiKit.Title("Metropolitan policy"));
        var presets = new HBoxContainer();
        body.AddChild(presets);
        void Preset(string title, CityPolicy policy)
        {
            var button = UiKit.MakeButton(title);
            button.ClipText = false;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.AddThemeFontSizeOverride("font_size", 14);
            button.Pressed += () => Session.SetPolicy(policy);
            presets.AddChild(button);
        }
        Preset("US Baseline", CityPolicy.Default);
        Preset("European / Transit", Transit);
        body.AddChild(new HSeparator());
        body.AddChild(UiKit.Title("Zoning rules"));
        body.AddChild(UiKit.Body("Default residential limit · homes/ha"));
        foreach (var label in new[] { "None", "Detached 15", "Duplex 26", "Townhouse 42", "Low-rise 90", "Mid-rise 180", "High-rise 360" })
            _tier.AddItem(label);
        _tier.ItemSelected += i => Session.SetPolicy(Session.City.Policy with { DefaultResidentialTier = (ResidentialDensityTier)i });
        _stations.Toggled += on => Session.SetPolicy(Session.City.Policy with { TransitStationUpzoning = on });
        _separate.Toggled += on => Session.SetPolicy(Session.City.Policy with { SeparateHeavyIndustry = on });
        _stations.TooltipText = "Allow 180 homes/ha within one block of a station, 360 at hubs. Painted zoning takes priority.";
        _separate.TooltipText = "New factories require explicit industrial zoning.";
        body.AddChild(_tier);
        body.AddChild(_stations);
        body.AddChild(_separate);
        body.AddChild(new HSeparator());
        var note = UiKit.Body("Bike and bus settings use modern levels. Changes from US Baseline shift the Eras curves by the same percentage points.", true);
        note.AddThemeFontSizeOverride("font_size", 14);
        body.AddChild(note);

        void Lever(string label, double min, double max, double step, Func<CityPolicy, double> read,
            Func<CityPolicy, double, CityPolicy> write)
        {
            var title = UiKit.Body(label);
            title.AddThemeFontSizeOverride("font_size", 14);
            body.AddChild(title);
            var field = new SpinBox { MinValue = min, MaxValue = max, Step = step };
            field.ValueChanged += value => { if (!_syncing) Session.SetPolicy(write(Session.City.Policy, value)); };
            _fields.Add((field, read));
            body.AddChild(field);
        }
        Lever("Bike access · % of commuters", 0, 100, 1, p => p.BikeAccessShare * 100,
            (p, v) => p with { BikeAccessShare = v / 100 });
        Lever("Walking bonus · utility points", 0, 3, 0.05, p => p.WalkBonus,
            (p, v) => p with { WalkBonus = v });
        Lever("Downtown parking penalty · points", 0, 5, 0.05, p => p.DowntownParkingPenalty,
            (p, v) => p with { DowntownParkingPenalty = v });
        Lever("Destination parking · cars/km²", 100, 30000, 100, p => p.DestParkingCapPerKm2,
            (p, v) => p with { DestParkingCapPerKm2 = v });
        Lever("Car ownership cost offset · points", -2, 5, 0.05, p => p.CarCostOffset,
            (p, v) => p with { CarCostOffset = v });
        Lever("Bus speed · % of surface car speed", 10, 150, 1, p => p.BusSpeedFactor * 100,
            (p, v) => p with { BusSpeedFactor = v / 100 });
        body.AddChild(UiKit.Body("Run the simulation to see the effects. Higher penalties and costs discourage driving.", true));
        Session.Changed += Sync;
        Sync(new(true, false));
    }

    private void Sync(SessionNotice notice)
    {
        if (!notice.RebuildCity && !notice.Persist) return;
        _syncing = true;
        _tier.Select((int)Session.City.Policy.DefaultResidentialTier);
        _stations.SetPressedNoSignal(Session.City.Policy.TransitStationUpzoning);
        _separate.SetPressedNoSignal(Session.City.Policy.SeparateHeavyIndustry);
        foreach (var (field, read) in _fields) field.Value = read(Session.City.Policy);
        _syncing = false;
    }

    public override void _ExitTree() => Session.Changed -= Sync;
}
