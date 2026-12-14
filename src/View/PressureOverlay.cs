using Godot;

namespace Megablock;

/// <summary>Road colours belong to directed links. The two signal groups
/// have separate symbols on the incoming side of each intersection.</summary>
internal static class PressureOverlay
{
    private static readonly Color Ink=new("131923");
    private const double Busy=.80;
    private const float MaxScale=1.2f;
    private const float OuterOffset=25,Setback=30,IconRadius=9.5f;
    private static readonly float PickReach=(MathF.Sqrt(OuterOffset*OuterOffset+Setback*Setback)+IconRadius)*MaxScale+1;

    // All layout distances are in screen pixels. Only the coordinate scale
    // differs between drawing (canvas units) and picking (map cells).
    private readonly record struct Approach(Vector2 End,Vector2 Forward,float Length)
    {
        public Vector2 Right => new(-Forward.Y,Forward.X);
        public float Offset => Math.Min(3.35f,Length*.12f);
        public float Size => Math.Min(MaxScale,Length/84);
        public bool Dots => Length<68;

        public Vector2 Center(bool left,float unit)
        {
            if (Dots) return End+(Right*Offset-Forward*Math.Min(12,Length*.31f))*unit;
            return End+(Right*(left ? 5 : OuterOffset)-Forward*Setback)*Size*unit;
        }

        public float Radius => Dots ? Math.Clamp(Length*.125f,1.35f,5) : Size*IconRadius;
    }

    private static Vector2 Point(TrafficNode n,float scale) => new((float)n.XCells*scale,(float)n.YCells*scale);

    // The ramps connect two levels at the same map point. Separate their
    // markers along the diagonal so both directions remain selectable.
    private static Vector2 Ramp(Vector2 center,float unit,bool entering,int side) =>
        center + (new Vector2(9,-9)*(entering ? 1 : -1) + new Vector2(8,8)*side)*unit;

    private static bool Visible(AccessMap map,Approach a,int gate,int other)
    {
        var resources=map.Plan.Congestion!.Resources;
        double ratio=resources[gate].PeakRatio;
        if (gate==map.SelectedGate) return ratio>0;
        if (a.Dots)
        {
            // One dot at overview scale. Ties consistently favour the left group.
            double second=resources[other].PeakRatio;
            return (map.SelectedGate!=other || second==0) && ratio>=Busy && (ratio>second || ratio==second && gate<other);
        }
        return ratio>0 && (ratio>=Busy || a.Length>=82 || map.SelectedGate==other);
    }

    // Test only nearby endpoints. An outer right-turn symbol can be
    // closer to the crossing road than to the approach it actually serves.
    internal static int Hit(AccessMap map,Vector2 cells,float pixelsPerCell)
    {
        var c=map.Plan.Congestion!;
        var graph=c.Graph;
        float unit=1/pixelsPerCell,best=float.PositiveInfinity;
        int hit=-1;
        for (int l=0;l<graph.Links.Length;l++)
        {
            var edge=graph.Links[l];
            var end=Point(graph.Nodes[edge.To],1);
            if (end.DistanceSquaredTo(cells)>PickReach*PickReach*unit*unit) continue;
            if (edge.Kind==RoadKind.Ramp)
            {
                float d=Ramp(end,unit,l<edge.Opposite,edge.RampSide).DistanceSquaredTo(cells);
                if (d<best && d<=49*unit*unit) { best=d; hit=l; }
                continue;
            }
            var delta=end-Point(graph.Nodes[edge.From],1);
            var length=delta.Length();
            if (length==0) continue;
            var a=new Approach(end,delta/length,length*pixelsPerCell);
            for (int k=0;k<2;k++)
            {
                bool left=k==0;
                int gate=left ? c.Left(l) : c.Through(l);
                if (!Visible(map,a,gate,left ? c.Through(l) : c.Left(l))) continue;
                float d=a.Center(left,unit).DistanceSquaredTo(cells);
                float radius=(a.Radius+1)*unit;
                if (d>=best || d>radius*radius) continue;
                best=d;
                hit=gate;
            }
        }
        return hit>=0 ? hit : graph.HitLink(cells.X,cells.Y,Math.Min(10*unit,SimConstants.BlockCells*.18));
    }

    internal static void Draw(CanvasItem canvas,AccessMap map,float unit,Rect2 bounds)
    {
        var c=map.Plan.Congestion!;
        var graph=c.Graph;
        var selected=map.SelectedLink;
        // Put both directions below all movement symbols regardless of graph ordering.
        for(int pass=0;pass<2;pass++)
        for(int l=0;l<graph.Links.Length;l++)
        {
            var link=graph.Links[l];
            var start=Point(graph.Nodes[link.From],ViewScale.CellPixels);
            var end=Point(graph.Nodes[link.To],ViewScale.CellPixels);
            if (link.Kind==RoadKind.Ramp)
            {
                if (pass==0 || !bounds.HasPoint(end)) continue;
                var center=Ramp(end,unit,l<link.Opposite,link.RampSide);
                canvas.DrawCircle(center,6*unit,selected==l ? Colors.White : Ink,true,-1,true);
                canvas.DrawCircle(center,4.4f*unit,map.RoadColor(map.RoadRatio(l)),true,-1,true);
                continue;
            }
            if (!bounds.Intersects(new Rect2(start,end-start).Abs(),true)) continue;
            var delta=end-start;
            float length=delta.Length();
            if (length<1) continue;
            var a=new Approach(end,delta/length,length/unit);
            if (pass==0)
            {
                double ratio=map.RoadRatio(l);
                float width=Math.Min(ratio>1 ? 4.8f : 3.6f,a.Offset*1.35f)*unit;
                var side=a.Right*a.Offset*unit;
                var p=start+side;
                var q=end+side;
                if (l==selected)
                {
                    canvas.DrawLine(p,q,Ink,width+4*unit);
                    canvas.DrawLine(p,q,Colors.White,width+2.5f*unit);
                }
                canvas.DrawLine(p,q,map.RoadColor(ratio),width);
                if (a.Length>=104 && ratio>0)
                {
                    var tip=p.Lerp(q,.5f)+a.Forward*2*unit;
                    var back=tip-a.Forward*4*unit;
                    var wing=a.Right*2.7f*unit;
                    canvas.DrawLine(back-wing,tip,Colors.White,1.35f*unit,true);
                    canvas.DrawLine(back+wing,tip,Colors.White,1.35f*unit,true);
                }
                continue;
            }
            int left=c.Left(l),through=c.Through(l);
            if (Visible(map,a,left,through)) Mark(canvas,map,a,left,true,unit);
            if (Visible(map,a,through,left)) Mark(canvas,map,a,through,false,unit);
        }
    }

    private static void Mark(CanvasItem canvas,AccessMap map,Approach a,int gate,bool left,float unit)
    {
        var center=a.Center(left,unit);
        bool selected=gate==map.SelectedGate;
        var color=map.RoadColor(map.Plan.Congestion!.Resources[gate].PeakRatio);
        float radius=a.Radius*unit;
        if (selected) Ring(canvas,center,radius+(a.Dots ? 4 : 2)*unit,unit);
        canvas.DrawCircle(center,radius+(a.Dots ? unit : 0),Ink,true,-1,true);
        if (a.Dots) canvas.DrawCircle(center,radius,color,true,-1,true);
        else Icon(canvas,center,a.Forward,a.Size*unit,left,color);
    }

    private static void Ring(CanvasItem canvas,Vector2 center,float radius,float unit)
    {
        canvas.DrawArc(center,radius,0,Mathf.Tau,32,Ink,4*unit,true);
        canvas.DrawArc(center,radius,0,Mathf.Tau,32,Colors.White,1.8f*unit,true);
    }

    // Same symbols on the map, in the legend and in the inspector.
    internal static void Icon(CanvasItem canvas,Vector2 center,Vector2 forward,float scale,bool left,Color color)
    {
        var right=new Vector2(-forward.Y,forward.X);
        Vector2 At(float x,float y) => center+(right*x+forward*y)*scale;
        void Stroke(float x,float y,float x2,float y2) =>
            canvas.DrawLine(At(x,y),At(x2,y2),color,2.1f*scale,true);
        if (left)
        {
            Stroke(3,-5,3,1);
            Stroke(3,1,1,3);
            Stroke(1,3,-5,3);
            Stroke(-5.3f,3.5f,-2,0);
            Stroke(-5.3f,2.5f,-2,6);
        }
        else
        {
            Stroke(-2,-6,-2,5);
            Stroke(-2.5f,5.5f,1,2);
            Stroke(-1.5f,5.5f,-5,2);
            Stroke(-2,-2,5,-2);
            Stroke(2.5f,1,5.5f,-2.5f);
            Stroke(2.5f,-5,5.5f,-1.5f);
        }
    }
}
