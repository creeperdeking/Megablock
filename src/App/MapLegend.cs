using Godot;

namespace Megablock;

/// <summary>A segmented bar with a shared numeric axis. Hover a segment for both bounds.</summary>
internal partial class MapLegend : Control
{
    private MapScale? _scale;
    private readonly StyleBoxFlat _card = new() { BgColor=new Color("191e28"), BorderColor=new Color("394252") };
    private readonly StyleBoxFlat _swatch = new();
    private const float Pad=14, BarY=40, BarHeight=19;
    private int _hover=-1;
    private bool _pressure;
    internal bool Compact { get; init; }

    public MapLegend()
    {
        SizeFlagsHorizontal=SizeFlags.ExpandFill;
        MouseFilter=MouseFilterEnum.Pass;
        _card.SetCornerRadiusAll(9);
        _card.SetBorderWidthAll(1);
        _swatch.SetCornerRadiusAll(3);
        MouseExited+=()=>Highlight(-1);
    }

    internal void ShowScale(MapScale scale,bool pressure=false)
    {
        _pressure=pressure;
        _scale=scale;
        _hover=-1;
        float height = Compact ? 15 : BarY;
        if (scale.Stops.Length>1) height+=BarHeight+33;
        else if (scale.Stops.Length==1) height+=26;
        if (scale.Keys.Length>0) height+=24;
        CustomMinimumSize=new Vector2(0,height+9);
        QueueRedraw();
    }

    private void Highlight(int band)
    {
        if (_hover==band) return;
        _hover=band;
        TooltipText=Compact && band>=0 ? _scale!.Interval(band) : "";
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseMotion m || _scale is not { Stops.Length: >1 }) return;
        float y=Compact ? 15 : BarY;
        float fraction=(m.Position.X-Pad)/(Size.X-2*Pad);
        Highlight(fraction>=0 && fraction<1 && m.Position.Y>=y && m.Position.Y<=y+BarHeight ?
            (int)(fraction*MapScale.Count) : -1);
    }

    public override void _Draw()
    {
        if (_scale is not { } scale || Size.X<=2*Pad) return;
        DrawStyleBox(_card,new Rect2(Vector2.Zero,Size));
        var font=GetThemeDefaultFont();
        float width=Size.X-2*Pad;
        float TextWidth(string text,int size) => font.GetStringSize(text,HorizontalAlignment.Left,-1,size).X;
        void Text(string text,float x,float y,int size,Color color) =>
            DrawString(font,new Vector2(Mathf.Round(x),y),text,HorizontalAlignment.Left,-1,size,color);
        void Chip(Color color,float x,float y)
        {
            _swatch.BgColor=color;
            DrawStyleBox(_swatch,new Rect2(x,y,12,12));
        }
        float top=Compact ? 15 : BarY;
        if (!Compact)
        {
            Text(scale.Title,Pad,26,17,UiKit.Text);
            string caption=_hover>=0 ? scale.Interval(_hover) : scale.Units;
            float size=TextWidth(caption,14);
            if (size+TextWidth(scale.Title,17)+10<=width)
                Text(caption,Size.X-Pad-size,25,14,_hover>=0 ? UiKit.Accent : UiKit.Muted);
        }
        if (scale.Stops.Length>1)
        {
            float Edge(int i) => Pad+Mathf.Round(width*i/MapScale.Count);
            for (int i=0;i<MapScale.Count;i++)
            {
                var rect=new Rect2(Edge(i)+1,top,Edge(i+1)-Edge(i)-2,BarHeight);
                _swatch.BgColor=scale.Colors[i];
                if (i==_hover) DrawRect(rect.Grow(2),Colors.White);
                DrawStyleBox(_swatch,rect);
            }
            // Label alternate boundaries when space permits. Always retain both ends.
            int[] ticks=double.IsNegativeInfinity(scale.Stops[0]) ? [1,3,5,7,9] :
                double.IsPositiveInfinity(scale.Stops[^1]) ? [0,2,4,6,8,9] : [0,2,4,6,8,10];
            int size=Compact ? 13 : 14;
            float Left(int i) => Mathf.Clamp(Edge(i)-TextWidth(scale.Tick(i),size)/2,Pad,Size.X-Pad-TextWidth(scale.Tick(i),size));
            for (int i=1;i<ticks.Length;i++)
                if (Left(ticks[i])-Left(ticks[i-1])<TextWidth(scale.Tick(ticks[i-1]),size)+6)
                {
                    ticks=[ticks[0],5,ticks[^1]];
                    break;
                }
            foreach (int i in ticks)
            {
                DrawLine(new(Edge(i),top+BarHeight+2),new(Edge(i),top+BarHeight+6),UiKit.Muted);
                Text(scale.Tick(i),Left(i),top+BarHeight+22,size,UiKit.Text);
            }
            top+=BarHeight+33;
        }
        else if (scale.Stops.Length==1)
        {
            Chip(scale.ColorFor(scale.Stops[0]),Pad,top+2);
            Text(scale.Tick(0)+"   ·   All measured blocks",Pad+20,top+14,14,UiKit.Text);
            top+=26;
        }
        float x=Pad;
        foreach (var (color,label) in scale.Keys)
        {
            int size=Compact ? 12 : 14;
            Chip(color,x,top+3);
            Text(label,x+17,top+15,size,UiKit.Muted);
            x+=17+TextWidth(label,size)+(Compact ? 8 : 20);
        }
        if (_pressure)
        {
            var color=UiKit.Text;
            DrawLine(new(x,top+9),new(x+15,top+9),color,3);
            Text("Road",x+21,top+15,14,UiKit.Muted);
            x+=72;
            PressureOverlay.Icon(this,new(x+7,top+9),Vector2.Up,1,true,color);
            Text("Left",x+20,top+15,14,UiKit.Muted);
            x+=57;
            PressureOverlay.Icon(this,new(x+7,top+9),Vector2.Up,1,false,color);
            Text("Through / right",x+20,top+15,14,UiKit.Muted);
            x+=135;
            DrawCircle(new(x+4,top+10),4,UiKit.Accent);
            Text("Busy turn ≥80%",x+14,top+15,14,UiKit.Muted);
        }
    }
}
