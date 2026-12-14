using Godot;

namespace Megablock;

/// <summary>Compare three independently timed peaks for one approach.</summary>
internal partial class PressureTable : Control
{
    private AccessMap? _map;
    private const int Top=29, Height=29;
    private int _hover=-1;
    private readonly StyleBoxFlat _panel=new() { BgColor=new Color("191e28") };
    private readonly StyleBoxFlat _row=new();
    public event Action<int>? Chosen;

    public PressureTable()
    {
        CustomMinimumSize=new(0,Top+Height*3+5);
        MouseFilter=MouseFilterEnum.Pass;
        MouseDefaultCursorShape=CursorShape.PointingHand;
        _panel.SetCornerRadiusAll(8);
        _row.SetCornerRadiusAll(5);
        MouseExited+=()=>Highlight(-1);
        TooltipText="Choose a row to highlight it. Each peak uses its own 10-minute interval. Above 100%, estimated demand exceeds service.";
    }

    internal void ShowSelection(AccessMap map)
    {
        Visible=map.Layer==AccessLayer.Pressure && map.SelectedLink>=0;
        _map=Visible ? map : null;
        _hover=-1;
        QueueRedraw();
    }

    private void Highlight(int row)
    {
        if (_hover==row) return;
        _hover=row;
        QueueRedraw();
    }

    private int Gate(int row)
    {
        int l=_map!.SelectedLink;
        var c=_map.Plan.Congestion!;
        return row==0 ? l : row==1 ? c.Left(l) : c.Through(l);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (_map==null || e is not InputEventMouse mouse) return;
        int row=Mathf.FloorToInt((mouse.Position.Y-Top)/Height);
        Highlight(row is >=0 and <3 ? row : -1);
        if (_hover<0 || e is not InputEventMouseButton { Pressed:true,ButtonIndex:MouseButton.Left }) return;
        Chosen?.Invoke(Gate(_hover));
        AcceptEvent();
    }

    public override void _Draw()
    {
        if (_map==null) return;
        var font=GetThemeDefaultFont();
        DrawStyleBox(_panel,new Rect2(Vector2.Zero,Size));
        void Text(string s,float x,int y,Color color,bool alignRight=false,int size=15)
        {
            if (alignRight) x-=font.GetStringSize(s,HorizontalAlignment.Left,-1,size).X;
            DrawString(font,new(Mathf.Round(x),y),s,HorizontalAlignment.Left,-1,size,color);
        }
        float peak=Size.X*.47f,time=Size.X*.63f,right=Size.X-14;
        Text($"Road {_map.SelectedLink}",14,20,UiKit.Muted,false,14);
        Text("Peak",peak,20,UiKit.Muted,true,14);
        Text("Time",time,20,UiKit.Muted,true,14);
        Text(_map.Plan.Congestion!.Spillback != null ? "Served / limit · veh/h" : "Metered / limit · veh/h",right,20,UiKit.Muted,true,14);
        for (int i=0;i<3;i++)
        {
            int gate=Gate(i),y=Top+i*Height;
            var r=_map.Plan.Congestion!.Resources[gate];
            bool idle=r.PeakRatio<=0,selected=gate==_map.SelectedGate;
            if (selected || _hover==i)
            {
                _row.BgColor=selected ? new Color("374050") : new Color("272f3b");
                DrawStyleBox(_row,new Rect2(5,y,Size.X-10,Height-1));
            }
            var tint=_map.RoadColor(r.PeakRatio);
            var center=new Vector2(22,y+14);
            if (i==0) DrawLine(center-Vector2.Right*7,center+Vector2.Right*7,tint,4);
            else PressureOverlay.Icon(this,center,Vector2.Up,1,i==1,tint);
            Text(i==0 ? "Road" : i==1 ? "Left turn" : "Through / right",39,y+19,selected ? UiKit.Accent : UiKit.Text);
            Text(idle ? "Idle" : $"{100*r.PeakRatio:N0}%",peak,y+19,idle ? UiKit.Muted : UiKit.Text,true);
            Text(idle ? "—" : TrafficSettings.Clock(r.PeakBin),time,y+19,UiKit.Muted,true);
            Text(idle ? "—" : $"{r.MeteredPerHour:N0} / {r.ServicePerHour:N0}",right,y+19,UiKit.Text,true);
        }
    }
}
