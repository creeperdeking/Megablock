using Godot;

namespace Megablock;

/// <summary>Read-only view of the selected preview or archived turn.</summary>
public partial class BehaviourPanel : ColorRect
{
    private static readonly Color Mint=new("84dfc9"), Blue=new("96c4fa"), Coral=new("f6a58e");
    private static string Time(double? s) => s.HasValue ? $"{s/60:N1}" : "—";
    private static string Share(double? v) => v.HasValue ? $"{v:P1}" : "—";
    private static string Count(double? v) => v.HasValue ? $"{v:N0}" : "—";
    private static string Price(double? v) => v.HasValue ? $"{v:N3}" : "—";

    private static Label Text(Control parent,string text,int size=15,Color? color=null,bool right=false)
    {
        var label=new Label { Text=text, HorizontalAlignment=right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        label.AddThemeFontSizeOverride("font_size",size);
        label.AddThemeColorOverride("font_color",color ?? UiKit.Text);
        parent.AddChild(label);
        return label;
    }

    private static T Box<T>(Control parent,int spacing=4) where T:BoxContainer,new()
    {
        var box=new T { SizeFlagsHorizontal=SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation",spacing);
        parent.AddChild(box);
        return box;
    }

    private static VBoxContainer Card(Control parent)
    {
        var panel=new PanelContainer { SizeFlagsHorizontal=SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel",UiKit.PanelStyle());
        parent.AddChild(panel);
        return Box<VBoxContainer>(panel);
    }

    private static GridContainer Table(Control parent,params string[] headings)
    {
        var table=new GridContainer { Columns=headings.Length };
        table.AddThemeConstantOverride("h_separation",15);
        table.AddThemeConstantOverride("v_separation",3);
        parent.AddChild(table);
        Row(table,UiKit.Muted,headings);
        return table;
    }

    private static void Row(GridContainer table,Color color,params string[] cells)
    {
        for (int i=0;i<cells.Length;i++)
        {
            var label=Text(table,cells[i],14,color,i!=0);
            label.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        }
    }

    private static void Stability(Control body,EconomicStability w,string status,EmploymentFeedback turn)
    {
        var card=Card(body);
        var title=Box<HBoxContainer>(card);
        int n=turn.Rounds.Length;
        Text(title,$"Economic stability   ·   rounds {n-EconomicStability.Length+1}–{n}",17)
            .SizeFlagsHorizontal=SizeFlags.ExpandFill;
        Text(title,status,16,turn.Settled ? Mint : UiKit.Accent);
        var columns=Box<HBoxContainer>(card,30);
        var city=Table(columns,"Citywide range","Observed","Target");
        var local=Table(columns,"Local stability","Coverage","Target");
        static string Percent(double? v) => v.HasValue ? $"{v:P2}" : "—";
        static string Seconds(double? v) => v.HasValue ? $"{v:N1} s" : "—";
        static Color Tone(double? v,bool pass) => !v.HasValue ? UiKit.Muted : pass ? Mint : Coral;
        Row(city,Tone(w.EmploymentChange,w.EmploymentChange<.01),"Filled jobs",Percent(w.EmploymentChange),"< 1%");
        Row(city,Tone(w.MeanSeconds,w.MeanSeconds<120),"Mean commute",Seconds(w.MeanSeconds),"< 120 s");
        Row(city,Tone(w.P90Seconds,w.P90Seconds<180),"90th percentile",Seconds(w.P90Seconds),"< 180 s");
        Row(city,Tone(w.Below90Change,w.Below90Change<.02),"Share under 90 min",
            w.Below90Change is double d ? $"{100*d:N2} pts" : "—","< 2 pts");
        Row(city,Tone(w.DelayChange,w.DelayChange<.05),"Congestion delay",Percent(w.DelayChange),"< 5%");
        Row(local,Tone(w.StableWorkerShare,w.StableWorkerShare>=.95),"Employment within 3 pts",
            Percent(w.StableWorkerShare),"≥ 95%");
        Row(local,Tone(w.StableHomeShare,w.StableHomeShare>=.95),"Land value within 5%",
            Percent(w.StableHomeShare),"≥ 95%");
        local.TooltipText="Share of workers or occupied homes in blocks that pass the five-round test. Land value uses occupied housing before development.";
        city.TooltipText="Maximum minus minimum across five rounds. Percentage changes use the minimum as the base. Points are percentage points.";
        var last=turn.Rounds[^1];
        Text(card,$"Final update   ·   {last.ChangedShare:P1} changed matches or employment status   ·   {last.RouteChangeShare:P1} route change",14,UiKit.Muted);
        var review=turn.Review!;
        Text(card,$"Independent travel check   ·   {(review.PassesEconomicReview ? "Passed" : "Needs review")}   ·   " +
            $"{Time(review.MeanAbsoluteError)} min mean error   ·   {Count(review.Above90)} over 90 min",14,
            review.PassesEconomicReview ? Mint : Coral);
    }

    internal void Open(EmploymentFeedback turn,bool preview,Action close)
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Color=new Color(0.02f,0.03f,0.05f,.79f);
        ZIndex=20;
        var panel=new PanelContainer();
        var style=UiKit.PanelStyle();
        style.BgColor=UiKit.Window;
        panel.AddThemeStyleboxOverride("panel",style);
        AddChild(panel);
        void Layout()
        {
            panel.Size=new(Math.Min(1060,Size.X-32),Math.Min(930,Size.Y-40));
            panel.Position=((Size-panel.Size)/2).Round();
        }
        Resized+=Layout;
        var b=turn.Behaviour!;
        var now=b.Trend[^1];
        var review=turn.Review!;
        var root=Box<VBoxContainer>(panel,10);
        var header=Box<HBoxContainer>(root,14);
        Text(header,$"Travel & housing   /   {now.Year}",22);
        Text(header,(preview ? "Preview" : "Turn")+"   ·   "+WorkAccessPanel.Method(turn.NetworkMode,turn.Fractional),
            15,UiKit.Muted).SizeFlagsHorizontal=SizeFlags.ExpandFill;
        var last=turn.Rounds[^1];
        string status=WorkAccessPanel.StabilityStatus(last,now.Settled);
        Text(header,last.Outcomes==null ? status : $"{turn.Rounds.Length} rounds",16,now.Settled ? Mint : UiKit.Accent);
        var exit=UiKit.MakeButton("Close   Esc");
        exit.CustomMinimumSize=new(114,34);
        exit.Pressed+=close;
        header.AddChild(exit);
        exit.FocusPrevious=exit.FocusNext=new NodePath(".");
        var scroll=new ScrollContainer { SizeFlagsVertical=SizeFlags.ExpandFill };
        root.AddChild(scroll);
        var body=Box<VBoxContainer>(scroll,10);

        var stats=Box<HBoxContainer>(body,10);
        void Metric(string title,string value,string detail,Color color)
        {
            var card=Card(stats);
            Text(card,title,15,UiKit.Muted);
            Text(card,value,26,color);
            Text(card,detail,14);
        }
        var c=b.Commute;
        Metric("Mean round trip",Time(c.Mean)+" min","40–75 min review range",review.NearHour==false ? Coral : Mint);
        Metric("Median",Time(c.Median)+" min",$"P10   {Time(c.P10)} min",UiKit.Text);
        Metric("90th percentile",Time(c.P90)+" min",$"P95   {Time(c.P95)} min",UiKit.Text);
        Metric("Under 90 min",Share(c.ShareBelow90),$"{Count(review.Above90)} over 90 min",Blue);
        Metric("Employed",Share(now.EmploymentRate),$"{Count(c.Workers)} of {Count(b.Workforce)}",Blue);

        if (turn.Stability is { } window) Stability(body,window,status,turn);
        var travel=Card(body);
        var times=Box<HBoxContainer>(travel);
        Text(times,"Workday round trip",17).SizeFlagsHorizontal=SizeFlags.ExpandFill;
        Text(times,$"Outward   {Time(review.OutSeconds)} min       Return   {Time(review.BackSeconds)} min",15,UiKit.Muted);
        if (b.Parts is { } p)
        {
            var bar=Box<HBoxContainer>(travel,2);
            var legend=Box<HBoxContainer>(travel,12);
            void Part(string name,double? seconds,Color color)
            {
                if (seconds>0 && p.Detour.HasValue)
                    bar.AddChild(new ColorRect { Color=color, CustomMinimumSize=new(0,9),
                        SizeFlagsHorizontal=SizeFlags.ExpandFill, SizeFlagsStretchRatio=(float)seconds });
                Text(legend,$"▪  {name}   {Time(seconds)} min",14,color).SizeFlagsHorizontal=SizeFlags.ExpandFill;
            }
            Part("Local access",p.LocalAccess,Blue);
            Part("Free-flow roads",p.FreeRoad,Mint);
            Part("Detour",p.Detour,new("c2abf8"));
            Part("Signals",p.Signals,UiKit.Accent);
            Part("Queues",p.Queues,Coral);
            if (turn.Plan.Parcels.Any(site=>site.Parking!=null))
            {
                legend=Box<HBoxContainer>(travel,12);
                Part("Parking search",p.Search,new("f0a2ce"));
                Part("Walk to and from parking",p.Walk,new("a5d97f"));
                Part("Drive to other blocks",p.ParkingDrive,new("80cbdc"));
            }
            if (!p.Detour.HasValue)
                Text(travel,"The final road volumes cannot support a delay breakdown.",14,UiKit.Accent);
        }
        var detail=$"{Count(now.AccessibleJobs)} compatible jobs in reach per worker before competition";
        detail+=$"    ·    {Count(review.Pending)} pending vehicle equivalents";
        if (review.Spillback is { } spill) detail+=$"    ·    {Count(spill.Held)} held";
        Text(travel,detail,14,UiKit.Muted);

        var groups=Box<HBoxContainer>(body,10);
        void Breakdown(string title,CommuteDistribution[] rows,Func<int,string> name)
        {
            var card=Card(groups);
            Text(card,title,17);
            var grid=Table(card,"Group","Hires","Mean","Median","P90","< 90 min");
            for (int i=0;i<rows.Length;i++)
            {
                var r=rows[i];
                Row(grid,r.Workers>0 ? UiKit.Text : UiKit.Muted,name(i),Count(r.Workers),Time(r.Mean),
                    Time(r.Median),Time(r.P90),Share(r.ShareBelow90));
            }
        }
        Breakdown("Worker qualification   ·   minutes",b.Qualification,Levels.Name);
        string[] labels=["Miserable","Poor","Middle","Upper","Wealthy"];
        Breakdown("Household income   ·   minutes",b.Income,i=>labels[i]);
        Text(body,$"Income is estimated within each home block and qualification.   {Count(b.Income.Sum(x=>x.Workers))} hires covered.   Times use the final assignment before development.",14,UiKit.Muted);

        var lower=Box<HBoxContainer>(body,10);
        var daily=Card(lower);
        Text(daily,"Daily travel per resident",17);
        Text(daily,$"{Time(now.DailySeconds)} min    ·    {Count(b.Residents)} residents",18,Mint);
        double? PerResident(double? seconds) => b.Residents>0 ? seconds/b.Residents : null;
        Text(daily,$"Work   {Time(PerResident(b.WorkSecondsPerDay))} min      Shopping   {Time(PerResident(b.ShopSecondsPerDay))} min");
        Text(daily,$"{Count(b.ServedVisits)} shopping visits served   ·   {Count(b.UnservedVisits)} unmet");
        Text(daily,"Work reflects attendance. Other trip purposes are excluded.",14,UiKit.Muted);
        var housing=Card(lower);
        var h=b.Housing;
        Text(housing,"Housing   ·   daily wage units",17);
        Text(housing,$"Mean budget   {Price(h.MeanBudget)}      Asking rent at affordable fits   {Price(h.MeanAskAtFit)}");
        Text(housing,$"{Count(h.AffordableFits)} potential fits   ·   {Count(h.HouseholdsWithBudget)} budgets   ·   Rent paid unknown",14,UiKit.Muted);
        var sizes=Table(housing,"Homes","< 50 m²","50–79 m²","80+ m²");
        void Homes(string name,HomeMix mix) => Row(sizes,UiKit.Text,name,Count(mix.Compact),Count(mix.Standard),Count(mix.Family));
        Homes("Built",h.Built);
        Homes("Needed",h.Needed);
        if (h.MissingSizeBlocks>0)
            Text(housing,$"Built sizes unavailable for {h.MissingSizeBlocks:N0} blocks.",14,UiKit.Accent);

        if (turn.Growth is { } growth && turn.Census?.Any(r=>r?.Land!=null)==true)
        {
            var moves=Card(body);
            var t=LandText.Trades(growth);
            Text(moves,"Housing choices at turn end",17);
            Text(moves,$"{t.Moved:N1} households chose to move from suitable homes   ·   {t.Longer:N1} accepted a longer commute",16,Mint);
            if (t.Longer>0)
                Text(moves,$"For those commuting farther   ·   +{t.TimeChange/t.Longer/60:N1} min per workday" +
                    $"   ·   {t.AreaChange/t.Longer:+0.0;-0.0;0} m²   ·   Rent change   {100*t.RentChange/t.Longer:+0.0;-0.0;0}% of a daily wage");
            if (growth.Total.Joint is { } joint)
            {
                var j=joint.Decisions;
                Text(moves,$"Job changes proposed   {j.Changes:N1}   ·   With a move   {j.WithMove:N1}   ·   Previously unmatched   {j.FromUnmatched:N1}");
                if (j.Requested>0)
                    Text(moves,$"Previous choices matched   {j.Matched:N1} of {j.Requested:N1} workers",15,Blue);
                Text(moves,$"Next turn   ·   {joint.NextPriority:N1} workers have priority if their chosen job remains available.",15,Blue);
                Text(moves,$"Commuting costs {joint.TimeShare:P0} of hourly pay per earner. Moving costs one month of the new rent.",14,UiKit.Muted);
            }
            else Text(moves,"Estimates use the main workplace of each home block. Jobs are matched again next turn.",14,UiKit.Muted);
        }

        var history=Card(body);
        Text(history,"Recent turns   ·   minutes",17);
        var trends=Table(history,"Year","Method","Mean","P90","< 90 min","Employed","Jobs in reach","Per resident","Rent ask");
        foreach (var point in b.Trend.Reverse())
        {
            string method=point.Fractional ? "Fractional" : point.Method switch {
                NetworkMode.Spillback=>"Spillback",NetworkMode.QueuedBoth=>"Queued",NetworkMode.Reroute=>"Adaptive",_=>point.Method.ToString() };
            Row(trends,point==now ? Mint : UiKit.Text,$"{point.Year}"+(point.Settled ? "" : " *"),method,
                Time(point.Mean),Time(point.P90),Share(point.ShareBelow90),Share(point.EmploymentRate),
                Count(point.AccessibleJobs),Time(point.DailySeconds),Price(point.MeanAskAtFit));
        }
        Text(history,"*  Unsettled estimate      ·      —  Unavailable      ·      Up to 12 turns, including this result. The review range never changes hiring.",14,UiKit.Muted);
        Layout();
        exit.GrabFocus();
    }
}
