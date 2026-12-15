using Godot;

namespace Megablock;

/// <summary>
/// Map column with the city's jobs and inhabitants, and the age pyramid for the current year.
/// </summary>
public partial class CityCensusPanel : PanelContainer
{
    private EditorSession? _session;
    private Label _jobs = null!;
    private Label _inhabitants = null!;
    private Label _households = null!;
    private Label _turn = null!;
    private ScrollContainer _history = null!;
    private AgePyramidView _pyramid = null!;
    private Label _unavailable = null!;
    private readonly OptionButton _mapView = new();
    private readonly MapLegend _legend = new() { Compact = true, Visible = false };
    public event Action<AccessLayer?>? LayerChanged;

    private void MapView()
    {
        AccessLayer? layer=_mapView.Selected switch
        {
            1=>AccessLayer.Construction, 2=>AccessLayer.PopulationChange, 3=>AccessLayer.JobOpenings,
            4=>AccessLayer.HomeChanges, _=>null
        };
        if (layer is { } view) _legend.ShowScale(MapScale.Growth(view));
        _legend.Visible=layer.HasValue;
        LayerChanged?.Invoke(layer);
    }

    public void Bind(EditorSession session)
    {
        _session = session;
        if (IsNodeReady())
            Refresh();
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(320, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());

        var column = new VBoxContainer();
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var figures = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        figures.AddThemeConstantOverride("separation", 2);
        column.AddChild(figures);
        figures.AddChild(Caption("Jobs"));
        _jobs = Figure();
        figures.AddChild(_jobs);
        figures.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore });
        figures.AddChild(Caption("Inhabitants"));
        _inhabitants = Figure();
        figures.AddChild(_inhabitants);
        _households=UiKit.Body("",true);
        _households.MouseFilter=MouseFilterEnum.Pass;
        _households.HorizontalAlignment=HorizontalAlignment.Center;
        _households.AddThemeFontSizeOverride("font_size",15);
        figures.AddChild(_households);
        column.AddChild(new HSeparator());
        _history=new ScrollContainer
        {
            HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical=SizeFlags.ExpandFill,
            SizeFlagsStretchRatio=1.25f
        };
        column.AddChild(_history);
        _turn = UiKit.Body("", true);
        _turn.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        _turn.AddThemeFontSizeOverride("font_size",14);
        _turn.HorizontalAlignment = HorizontalAlignment.Center;
        _history.AddChild(_turn);

        _mapView.AddItem("Map   ·   Zoned blocks");
        _mapView.AddItem("Map   ·   Built share");
        _mapView.AddItem("Last turn   ·   Residents");
        _mapView.AddItem("Last turn   ·   Jobs ±");
        _mapView.AddItem("Last turn   ·   Homes");
        column.AddChild(_mapView);
        column.AddChild(_legend);
        _mapView.ItemSelected+=_=>MapView();
        column.AddChild(new HSeparator());

        var lower = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        column.AddChild(lower);

        _pyramid = new AgePyramidView
        {
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _pyramid.SetAnchorsPreset(LayoutPreset.FullRect);
        lower.AddChild(_pyramid);

        _unavailable = UiKit.Body("The age structure for this year is unavailable.", muted: true);
        _unavailable.SetAnchorsPreset(LayoutPreset.FullRect);
        _unavailable.VerticalAlignment = VerticalAlignment.Center;
        _unavailable.HorizontalAlignment = HorizontalAlignment.Center;
        _unavailable.Visible = false;
        lower.AddChild(_unavailable);

        Refresh();
    }

    public void Refresh()
    {
        if (_jobs == null || _session == null)
            return;
        var totals = _session.City.SumPlacements(_session.Library);
        _jobs.Text = Main.FormatCount(totals.Jobs);
        var inhabitants = (long)Math.Round(Math.Max(0, totals.PopulationCapacity), MidpointRounding.AwayFromZero);
        _inhabitants.Text = Main.FormatCount(inhabitants);
        var city = _session.City;
        bool growth=city.LastTurn?.Growth!=null;
        _mapView.SetItemDisabled(2,!growth);
        _mapView.SetItemDisabled(3,!growth);
        _mapView.SetItemDisabled(4,!growth);
        if (!growth && _mapView.Selected>1) { _mapView.Select(0); MapView(); }
        var lines = new List<string>();
        var census=city.Placements.Aggregate(default(HouseholdCounts),(sum,p)=>sum+(p.Stock?.Counts ?? default));
        _households.Visible=census.Residents>0;
        _households.TooltipText="One occupied dwelling counts as one household.\n"+
            "Latent demand estimates extra households under favourable rents.\n"+
            "Effective demand is the part that could pay the latest local rents.\n"+
            "Preview a turn to estimate rents and budgets. The two demand figures overlap.\n"+
            GrowthText.HouseholdSize(census,false);
        _households.Text=GrowthText.HouseholdSize(census,true,compact:true);
        _households.AddThemeColorOverride("font_color",census.Review ? UiKit.Accent : UiKit.Muted);
        if (city.LastTurn is { Rounds.Length: > 0 } turn)
        {
            var last = turn.Rounds[^1];
            string passes = turn.Rounds.Length == 1 ? "1 round" : $"{turn.Rounds.Length} rounds";
            if (turn.NetworkMode!=NetworkMode.None) passes += " · " + WorkAccessPanel.Method(turn.NetworkMode, turn.Fractional);
            else if (turn.Fractional) passes += turn.ShadowPricing ? " · Priced hiring" : " · Fractional";
            lines.Add($"{turn.Year}   ·   {passes}   ·   {WorkAccessPanel.StabilityStatus(last,turn.Settled)}");
            if (turn.Growth is { } growthReport && growthReport.Vital!=default)
            {
                var v=growthReport.Vital;
                lines.Add($"{Main.FormatCount(v.Births)} births   ·   {Main.FormatCount(v.Deaths)} deaths");
            }
            lines.Add($"{Main.FormatCount(last.Placed)} placed   ·   {last.Unmatched:N1} unmatched");
            if (turn.Growth==null) lines.Add($"{last.ChangedShare:P1} changed matches or status");
            if (turn.Departures.Total > 0)
                lines.Add($"{Main.FormatCount(turn.Departures.Total)} workers left   ·   Commute");
            if (turn.Departures.Children>1e-7)
                lines.Add($"{Main.FormatCount(turn.Departures.Children)} children left with parents");
            if (turn.Review is { Filled: > 0 } review)
                lines.Add($"Mean round trip {review.MeanSeconds/60:N1} min\n{review.ShareBelow90:P1} under 90 min");
            if (turn.Growth is { } g)
            {
                if (g.Changed>0)
                {
                    if (g.Moved+g.Arrivals>1e-7)
                        lines.Add($"{Main.FormatCount(g.Moved)} moved   ·   {Main.FormatCount(g.Arrivals)} arrived");
                    if (g.Chain.Taken>1e-7)
                        lines.Add($"{Main.FormatCount(g.Chain.Arrivals)} arrivals in {Main.FormatCount(g.Chain.Taken)} vacated homes");
                    if (g.HomesBuilt+g.Openings>1e-7)
                        lines.Add($"{Main.FormatCount(g.HomesBuilt)} homes built   ·   {Main.FormatCount(g.Openings)} jobs opened");
                    if (g.HomesSplit>1e-7) lines.Add($"{Main.FormatCount(g.HomesSplit)} homes split into {Main.FormatCount(2*g.HomesSplit)} rentals");
                    if (g.HomesRemoved>1e-7) lines.Add($"{Main.FormatCount(g.HomesRemoved)} homes removed");
                    lines.Add($"{g.Changed:N0} blocks changed");
                }
                else if (g.HomesAtRisk<=1e-7) lines.Add(g.UnbuiltCapacity+g.UnbuiltJobs<=1e-7 ?
                    "Fully built   ·   Zone more blocks" : "No new moves or construction");
                if (g.EntryBarriers is { } barriers) lines.Add(GrowthText.NoEntry(barriers));
                if (g.Business is { } b && b.Closed+b.AtRisk+b.Removed>1e-7)
                {
                    lines.Add($"{Main.FormatCount(b.Closed)} jobs closed   ·   {Main.FormatCount(b.AtRisk)} at risk");
                    if (b.Decisions is { MovedIn.Total: >1e-7 } d)
                        lines.Add($"Includes {Main.FormatCount(d.MovedIn.Total)} relocated jobs");
                    if (b.Removed>1e-7) lines.Add($"{Main.FormatCount(b.Removed)} workspaces removed");
                }
                if (g.HomesAtRisk>1e-7) lines.Add($"{Main.FormatCount(g.HomesAtRisk)} homes at risk next turn");
                if (g.Migration.RetireesLeft>1e-7) lines.Add($"{Main.FormatCount(g.Migration.RetireesLeft)} retirees left");
                if (g.Migration.RetireesWaiting>1e-7) lines.Add($"{Main.FormatCount(g.Migration.RetireesWaiting)} retirees seeking homes");
                if (g.UnknownHousing>0) lines.Add($"{g.UnknownHousing} blocks lack housing data");
            }
            var groups = city.Placements.Select(p=>p.Stock?.Last?.Census)
                .Concat(turn.AreaHistory?.Values.Select(b=>b.Census) ?? []).OfType<CensusReport>().ToArray();
            double homes = groups.Sum(c=>c.Homes.Homes);
            if (homes>0 && turn.Growth is not { Changed: >0 })
            {
                lines.Add($"{Main.FormatCount(homes)} current requests");
                lines.Add($"Income index per group   {100*groups.Sum(c=>c.Income.Current)/homes:N1}");
                var living = LivingSummary.Sum(groups);
                if (living.Assessed>0 && Math.Abs(living.Assessed-homes)<1e-6)
                    lines.Add($"Unit and size gap   {Main.FormatCount(living.Unmet.Total)} homes");
            }
        }
        if (city.Displaced.People > 1e-7 || city.Displaced.Positions > 1e-7)
            lines.Add($"Displaced   ·   {city.Displaced.People:N1} residents\n{city.Displaced.Positions:N1} jobs removed by edits");
        ShowMessage(string.Join("\n",lines));
        var ready = PopulationProfile.TryCity(city, inhabitants, out var cohorts);
        _pyramid.Visible = ready;
        _unavailable.Visible = !ready;
        if (ready)
            _pyramid.Show(cohorts);
    }

    public void ShowMessage(string message)
    {
        _turn.Text = message;
        _history.Visible = message.Length > 0;
        _turn.AddThemeColorOverride("font_color", UiKit.Accent);
    }

    private static Label Caption(string text)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", 15);
        label.AddThemeColorOverride("font_color", UiKit.Muted);
        return label;
    }

    private static Label Figure()
    {
        var label = new Label
        {
            Text = "0",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", 32);
        label.AddThemeColorOverride("font_color", UiKit.Text);
        return label;
    }
}

/// <summary>
/// Males on the left, females on the right. Bar height is the years in the band.
/// Bar length is people per year of age.
/// </summary>
public partial class AgePyramidView : Control
{
    private static readonly Color Male = new(0.16f, 0.55f, 0.58f);
    private static readonly Color Female = new(0.82f, 0.36f, 0.24f);
    private static readonly Color Track = new(1f, 1f, 1f, 0.07f);

    private AgeCohort[] _cohorts = [];

    public void Show(AgeCohort[] cohorts)
    {
        _cohorts = cohorts;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_cohorts.Length == 0 || Size.X < 40f || Size.Y < 48f)
            return;

        var font = ThemeDB.FallbackFont;
        const float top = 22f;
        const float bottom = 36f;
        var plotTop = top;
        var plotHeight = Math.Max(8f, Size.Y - top - bottom);
        const float side = 28f;
        var center = Size.X * 0.5f;
        var usable = Math.Max(40f, Size.X - side * 2f);
        var gutter = Mathf.Clamp(usable * 0.24f, 46f, 64f);
        var maxBar = Math.Max(8f, (usable - gutter) * 0.5f);
        var maleEdge = center - gutter * 0.5f;
        var femaleEdge = center + gutter * 0.5f;

        DrawString(font, new Vector2(maleEdge - maxBar, 16f), "Male", HorizontalAlignment.Left, maxBar, 13, Male);
        DrawString(font, new Vector2(center - gutter * 0.5f, 16f), "Age", HorizontalAlignment.Center, gutter, 13, UiKit.Muted);
        DrawString(font, new Vector2(femaleEdge, 16f), "Female", HorizontalAlignment.Right, maxBar, 13, Female);
        DrawLine(new Vector2(center, plotTop), new Vector2(center, plotTop + plotHeight), new Color(1f, 1f, 1f, 0.22f), 1f);

        var totalYears = 0;
        var peak = 0d;
        foreach (var cohort in _cohorts)
        {
            totalYears += cohort.Years;
            peak = Math.Max(peak, Density(cohort.Male, cohort.Years));
            peak = Math.Max(peak, Density(cohort.Female, cohort.Years));
        }

        if (totalYears <= 0)
            return;
        var scale = peak <= 0 ? 1d : peak;
        var y = plotTop;
        foreach (var cohort in _cohorts.Reverse())
        {
            var height = cohort.Years / (float)totalYears * plotHeight;
            DrawBand(font, cohort, y, height, scale, maxBar, maleEdge, femaleEdge, center, gutter);
            y += height;
        }

        var tickY = plotTop + plotHeight + 16f;
        foreach (var fraction in new[] { 0.5d, 1d })
        {
            var offset = (float)fraction * maxBar;
            var label = FormatTick(scale * fraction);
            DrawString(font, new Vector2(maleEdge - offset - 24f, tickY), label, HorizontalAlignment.Center, 48f, 11, UiKit.Muted);
            DrawString(font, new Vector2(femaleEdge + offset - 24f, tickY), label, HorizontalAlignment.Center, 48f, 11, UiKit.Muted);
        }

        DrawString(font, new Vector2(0f, Size.Y - 4f), "People per year of age", HorizontalAlignment.Center, Size.X, 12, UiKit.Muted);
    }

    private void DrawBand(
        Font font,
        AgeCohort cohort,
        float y,
        float height,
        double scale,
        float maxBar,
        float maleEdge,
        float femaleEdge,
        float center,
        float gutter)
    {
        var inset = Math.Min(2f, height * 0.08f);
        var barY = y + inset;
        var barHeight = Math.Max(1f, height - inset * 2f);
        DrawSex(cohort.Male, cohort.Years, scale, maxBar, maleEdge, barY, barHeight, male: true);
        DrawSex(cohort.Female, cohort.Years, scale, maxBar, femaleEdge, barY, barHeight, male: false);
        var baseline = y + height * 0.5f + 4f;
        DrawString(font, new Vector2(center - gutter * 0.5f, baseline), cohort.Range, HorizontalAlignment.Center, gutter, 12, UiKit.Muted);
    }

    private void DrawSex(long count, int years, double scale, float maxBar, float edge, float y, float height, bool male)
    {
        var width = scale <= 0 ? 0f : (float)(Density(count, years) / scale) * maxBar;
        width = Mathf.Clamp(width, 0f, maxBar);
        var trackX = male ? edge - maxBar : edge;
        DrawRect(new Rect2(trackX, y, maxBar, height), Track);
        if (width <= 0f)
            return;
        var x = male ? edge - width : edge;
        DrawRect(new Rect2(x, y, width, height), male ? Male : Female);
    }

    private static double Density(long count, int years) => years <= 0 ? 0 : count / (double)years;

    private static string FormatTick(double value)
    {
        if (value >= 100d)
            return Math.Round(value).ToString("N0");
        return value.ToString("0.#");
    }
}
