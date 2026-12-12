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
    private Label _turn = null!;
    private AgePyramidView _pyramid = null!;
    private Label _unavailable = null!;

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
            SizeFlagsVertical = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        figures.AddThemeConstantOverride("separation", 2);
        column.AddChild(figures);
        figures.AddChild(Caption("Jobs"));
        _jobs = Figure();
        figures.AddChild(_jobs);
        figures.AddChild(new Control { CustomMinimumSize = new Vector2(0, 18), MouseFilter = MouseFilterEnum.Ignore });
        figures.AddChild(Caption("Inhabitants"));
        _inhabitants = Figure();
        figures.AddChild(_inhabitants);
        _turn = UiKit.Body("", true);
        _turn.HorizontalAlignment = HorizontalAlignment.Center;
        figures.AddChild(_turn);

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
        var lines = new List<string>();
        if (city.LastTurn is { Rounds.Length: > 0 } turn)
        {
            var last = turn.Rounds[^1];
            string passes = turn.Rounds.Length == 1 ? "1 round" : $"{turn.Rounds.Length} rounds";
            if (turn.Fractional) passes += turn.ShadowPricing ? " · Priced hiring" : " · Fractional";
            lines.Add($"{turn.Year}   ·   {passes}   ·   {(turn.Settled ? "Settled" : "Unsettled")}");
            lines.Add($"{Main.FormatCount(last.Placed)} placed   ·   {Main.FormatCount(last.Unmatched)} unmatched");
            lines.Add($"{last.ChangedShare:P1} changed matches or status");
            if (turn.Departures.Total > 0)
                lines.Add($"{turn.Departures.Total:N1} left   ·   No feasible commute");
            if (turn.Review is { Filled: > 0 } review)
                lines.Add($"Mean round trip {review.MeanSeconds/60:N1} min\n{review.ShareBelow90:P1} under 90 min");
        }
        if (city.Displaced.People > 0 || city.Displaced.Positions > 0)
            lines.Add($"Displaced   ·   {city.Displaced.People:N1} residents\n{city.Displaced.Positions:N1} jobs removed by edits");
        ShowMessage(string.Join("\n",lines));
        var ready = PopulationStructure.TryForYear(_session.City.Year, inhabitants, out var cohorts);
        _pyramid.Visible = ready;
        _unavailable.Visible = !ready;
        if (ready)
            _pyramid.Show(cohorts);
    }

    public void ShowMessage(string message)
    {
        _turn.Text = message;
        _turn.Visible = message.Length > 0;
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
