using Godot;

namespace Megablock;

/// <summary>Draft capacity choices locally until the player applies the whole edit.</summary>
public partial class HighwayJunctionMenu : PanelContainer
{
    public EditorSession Session { get; set; } = null!;
    private VBoxContainer _rows = null!;
    private Rect2 _hit;
    public int NodeX { get; private set; }
    public int NodeY { get; private set; }

    public override void _Ready()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 20;
        AddThemeStyleboxOverride("panel", UiKit.PanelStyle());
        _rows = new VBoxContainer();
        _rows.AddThemeConstantOverride("separation", 10);
        AddChild(_rows);
    }

    private void Begin(string title, int x = -1, int y = -1)
    {
        NodeX = x;
        NodeY = y;
        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        var top = Row();
        var label = UiKit.Title(title);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(label);
        ActionButton(top,"Cancel",Close);
    }

    private void Hint(string text)
    {
        var label = UiKit.Body(text,true);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.AddThemeFontSizeOverride("font_size",15);
        _rows.AddChild(label);
    }

    private HBoxContainer Row()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        _rows.AddChild(row);
        return row;
    }

    private static Button ActionButton(Control parent, string title, Action run)
    {
        var button = UiKit.MakeButton(title);
        button.ClipText = false;
        button.Pressed += run;
        parent.AddChild(button);
        return button;
    }

    private void Finish(string title, Action apply, Vector2 anchor, Vector2 bounds, Action? remove = null)
    {
        var row = Row();
        if (remove != null) ActionButton(row,"Remove exit",() => { Close(); remove(); });
        var save = ActionButton(row,title,() => { Close(); apply(); });
        save.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        save.AddThemeColorOverride("font_color",UiKit.Accent);
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(370,0);
        Size = GetCombinedMinimumSize();
        float bottom = bounds.Y - 110;
        float x = anchor.X + 18;
        if (x + Size.X > bounds.X - 8) x = anchor.X - 18 - Size.X;
        Position = new Vector2(Mathf.Clamp(x,8,Mathf.Max(8,bounds.X-Size.X-8)),
            Mathf.Clamp(anchor.Y-Size.Y/2,8,Mathf.Max(8,bottom-Size.Y)));
        _hit = new Rect2(Position,Size);
    }

    private static OptionButton Options(Control row, string label, int current, params (int Value,string Text)[] options)
    {
        var name = new Label { Text = label, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(name);
        var select = new OptionButton { CustomMinimumSize = new Vector2(195,34) };
        foreach (var (value,text) in options) select.AddItem(text,value);
        select.Select(select.GetItemIndex(current));
        row.AddChild(select);
        return select;
    }

    public void OpenLanes(InfrastructureLink? link, Vector2 anchor, Vector2 bounds)
    {
        Begin(link == null ? "New highway" : "Highway section");
        var profile = link == null ? Session.DrawingLanes : link.Value.Lanes ?? HighwayLanes.Standard;
        string forward = "Along trace", reverse = "Return";
        if (link is { } l)
        {
            var arm = HighwayTurn.Arm(l.X1-l.X0,l.Y1-l.Y0);
            forward = HighwayTurn.Arrow(arm) + "  Forward";
            reverse = HighwayTurn.Arrow(HighwayTurn.Opposite(arm)) + "  Return";
        }
        Hint("110 km/h   ·   Capacity per direction");
        var choices = Enumerable.Range(2,6).Select(n =>
            (n,$"{n} lanes   ·   {(n*IntersectionModel.SaturationFlowPerLane).ToString("N0",System.Globalization.CultureInfo.InvariantCulture)} veh/h")).ToArray();
        var a = Options(Row(),forward,profile.Forward,choices);
        var b = Options(Row(),reverse,profile.Reverse,choices);
        if (link == null) Hint("Shift-click a built highway to edit its lanes.");
        Finish(link == null ? "Use for next sections" : "Apply lanes",() =>
        {
            var lanes = new HighwayLanes(a.GetSelectedId(),b.GetSelectedId());
            if (link is { } section) Session.SetHighwayLanes(section,lanes);
            else Session.SetDrawingLanes(lanes);
        },anchor,bounds);
    }

    public void OpenExit(HighwayExit site, bool built, Vector2 anchor, Vector2 bounds)
    {
        Begin("Boulevard exit");
        var separate = new CheckButton { Text = "Separate ramps by travel direction", ButtonPressed = site.Reverse.HasValue };
        _rows.AddChild(separate);
        var arm = HighwayTurn.Arm(site.Dx,site.Dy);
        var direction = new Label();
        _rows.AddChild(direction);
        (int,string)[] choices = [(900,"Minor   ·   900 veh/h"),(1800,"Standard   ·   1,800 veh/h"),(3600,"Major   ·   3,600 veh/h")];
        var first = site.Ramps ?? RampPair.Standard;
        var second = site.Reverse ?? first;
        var on = Options(Row(),"Entrance",first.Entry,choices);
        var off = Options(Row(),"Exit",first.Exit,choices);
        var back = new Label { Text = HighwayTurn.Arrow(HighwayTurn.Opposite(arm)) + "  Reverse" };
        _rows.AddChild(back);
        var onRow = Row();
        var offRow = Row();
        var onBack = Options(onRow,"Entrance",second.Entry,choices);
        var offBack = Options(offRow,"Exit",second.Exit,choices);
        void Refresh(bool split)
        {
            direction.Text = split ? HighwayTurn.Arrow(arm) + "  Forward" : "Shared by both highway directions";
            back.Visible = onRow.Visible = offRow.Visible = split;
            Size = GetCombinedMinimumSize();
            Position = new Vector2(Position.X,Mathf.Min(Position.Y,Mathf.Max(8,bounds.Y-110-Size.Y)));
        }
        separate.Toggled += Refresh;
        Refresh(separate.ButtonPressed);
        Finish(built ? "Apply ramps" : "Build exit",() =>
        {
            var pair = new RampPair(on.GetSelectedId(),off.GetSelectedId());
            RampPair? reverse = separate.ButtonPressed ? new(onBack.GetSelectedId(),offBack.GetSelectedId()) : null;
            Session.SetHighwayExit(site with { Ramps = pair == RampPair.Standard ? null : pair, Reverse = reverse });
        },anchor,bounds,built ? () => Session.SetHighwayExit(site,true) : null);
    }

    public void Open(int x, int y, Vector2 anchor, Vector2 bounds)
    {
        Begin("Freeway interchange",x,y);
        int[] arms = HighwayTurn.Arms(Session.City.Infrastructure,x,y);
        var current = Session.City.HighwayJunctions.FirstOrDefault(j => j.X == x && j.Y == y);
        bool legacy = current.Kind == HighwayJunctionKind.Connected && current.Turns == null;
        if (legacy) Hint("Applying replaces the saved unrestricted turns.");
        Hint("Rows show the approach side on the map.\nColumns show the departure side.");
        var presets = Row();
        var grid = new GridContainer { Columns = arms.Length+1 };
        _rows.AddChild(grid);
        var edits = new Dictionary<(int From,int To),int>();
        var buttons = new Dictionary<(int From,int To),Button>();
        void Cell(string text)
        {
            var label = new Label { Text=text, HorizontalAlignment=HorizontalAlignment.Center,
                SizeFlagsHorizontal=SizeFlags.ExpandFill, VerticalAlignment=VerticalAlignment.Center };
            grid.AddChild(label);
        }
        void Set((int From,int To) key,int lanes)
        {
            edits[key] = lanes;
            var button = buttons[key];
            button.Text = lanes == 0 ? "Off" : lanes.ToString();
            button.AddThemeColorOverride("font_color",lanes == 0 ? UiKit.Muted : UiKit.Accent);
            string description = lanes == 0 ? "Closed" : $"{lanes * IntersectionModel.SaturationFlowPerLane:N0} veh/h";
            button.TooltipText = $"From {HighwayTurn.Arrow(key.From)} to {HighwayTurn.Arrow(key.To)}   ·   {description}";
        }
        Cell("From / To");
        foreach (int to in arms) Cell(HighwayTurn.Arrow(to));
        foreach (int from in arms)
        {
            Cell(HighwayTurn.Arrow(from));
            foreach (int to in arms)
            {
                if (!HighwayTurn.IsTurn(from,to)) { Cell(from == to ? "—" : "Thru"); continue; }
                var key = (from,to);
                buttons[key] = ActionButton(grid,"",() => Set(key,(edits[key]+1)%4));
                buttons[key].CustomMinimumSize = new Vector2(50,34);
                buttons[key].SizeFlagsHorizontal = SizeFlags.ExpandFill;
                Set(key,legacy ? 1 : Array.Find(current.Turns ?? [], t => t.From == from && t.To == to).Lanes);
            }
        }
        for (int i=0;i<=3;i++)
        {
            int lanes=i;
            var preset=ActionButton(presets,i==0 ? "Separate" : i==1 ? "1 lane" : $"{i} lanes",
                () => { foreach (var key in buttons.Keys) Set(key,lanes); });
            preset.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        }
        Hint("Click a turn to cycle lanes. 1,800 veh/h per lane.\nThrough traffic keeps its mainline capacity.");
        Finish("Apply interchange",() => Session.SetHighwayTurns(x,y,edits.Where(e=>e.Value>0)
            .Select(e=>new HighwayTurn(e.Key.From,e.Key.To,e.Value)).ToArray()),anchor,bounds);
    }

    public override void _Process(double delta)
    {
        if (!Visible)
            _hit = new Rect2(-1, -1, 0, 0);
    }

    public void Close()
    {
        if (Visible)
            _hit = new Rect2(Position, Size);
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public bool ContainsLocal(Vector2 local) =>
        Visible ? new Rect2(Position, Size).HasPoint(local) : _hit.HasPoint(local);

}
