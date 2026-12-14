namespace Megablock;

/// <summary>Two-way, at-grade streets between blocks. The editor uses the
/// same straight and diagonal strokes as other infrastructure.</summary>
internal static class SurfaceRoad
{
    internal static readonly HighwayLanes Default = new(PerimeterRoad.DefaultLanes,PerimeterRoad.DefaultLanes);
    internal static bool Valid(HighwayLanes lanes) => lanes.Forward is >=1 and <=3 && lanes.Reverse==lanes.Forward;

    internal static bool Straight(int x0,int y0,int x1,int y1) =>
        (x0!=x1 || y0!=y1) && (x0==x1 || y0==y1 || Math.Abs(x1-x0)==Math.Abs(y1-y0));

    // Clip against the open rectangle. A contact at a corner or along a
    // frontage is legal. No line can pass through the interior of a block.
    internal static bool CutsBlock(InfrastructureLink r,int x,int y,int width,int height)
    {
        double low=0, high=1;
        bool Clip(int a,int b,int start,int end)
        {
            if (a==b) return a>start && a<end;
            double t0=(start-a)/(double)(b-a), t1=(end-a)/(double)(b-a);
            low=Math.Max(low,Math.Min(t0,t1));
            high=Math.Min(high,Math.Max(t0,t1));
            return low<high;
        }
        return Clip(r.X0,r.X1,x,x+width) && Clip(r.Y0,r.Y1,y,y+height);
    }

    private static bool Overlap(int a,int b,int c,int d) =>
        Math.Max(Math.Min(a,b),Math.Min(c,d)) < Math.Min(Math.Max(a,b),Math.Max(c,d));

    internal static bool Overlaps(InfrastructureLink line,InfrastructureLink other)
    {
        long dx=line.X1-line.X0, dy=line.Y1-line.Y0;
        bool Aligned(int x,int y) => (x-line.X0)*dy==(y-line.Y0)*dx;
        return other.Kind==InfrastructureKind.SurfaceRoad && Aligned(other.X0,other.Y0) && Aligned(other.X1,other.Y1)
            && (dx==0 ? Overlap(line.Y0,line.Y1,other.Y0,other.Y1) : Overlap(line.X0,line.X1,other.X0,other.X1));
    }

    internal static string? Check(InfrastructureLink r,CityDocument city,TemplateLibrary library)
    {
        if (r.X1<0 || r.Y1<0 || r.X1>city.Width || r.Y1>city.Height)
            return "The road would leave the map.";
        foreach (var p in city.Placements)
        {
            if (library.Find(p.TemplateId) is not { } template) continue;
            var (w,h)=BlockSymmetry.OrientedSize(template.Width,template.Height,p.Symmetry);
            if (CutsBlock(r,p.X,p.Y,w,h)) return "Route around the block or end the road at its edge.";
            if ((r.X0==r.X1 && (r.X0==p.X || r.X0==p.X+w) && Overlap(r.Y0,r.Y1,p.Y,p.Y+h)) ||
                (r.Y0==r.Y1 && (r.Y0==p.Y || r.Y0==p.Y+h) && Overlap(r.X0,r.X1,p.X,p.X+w)))
                return "This follows a block edge. Use Block edges to change its lanes.";
        }
        return null;
    }
}
