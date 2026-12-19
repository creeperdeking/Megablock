namespace Megablock;

/// <summary>Two-way, at-grade streets. The editor uses the
/// same straight and diagonal strokes as other infrastructure.</summary>
internal static class SurfaceRoad
{
    internal static readonly HighwayLanes Default = new(PerimeterRoad.DefaultLanes,PerimeterRoad.DefaultLanes);
    internal static bool Valid(HighwayLanes lanes) => lanes.Forward is >=1 and <=4 && lanes.Reverse==lanes.Forward;

    internal static bool Straight(int x0,int y0,int x1,int y1) =>
        (x0!=x1 || y0!=y1) && (x0==x1 || y0==y1 || Math.Abs(x1-x0)==Math.Abs(y1-y0));

    private static bool Overlap(int a,int b,int c,int d) =>
        Math.Max(Math.Min(a,b),Math.Min(c,d)) < Math.Min(Math.Max(a,b),Math.Max(c,d));

    internal static bool Overlaps(InfrastructureLink line,InfrastructureLink other)
    {
        long dx=line.X1-line.X0, dy=line.Y1-line.Y0;
        bool Aligned(int x,int y) => (x-line.X0)*dy==(y-line.Y0)*dx;
        return other.Kind==InfrastructureKind.SurfaceRoad && Aligned(other.X0,other.Y0) && Aligned(other.X1,other.Y1)
            && (dx==0 ? Overlap(line.Y0,line.Y1,other.Y0,other.Y1) : Overlap(line.X0,line.X1,other.X0,other.X1));
    }

    internal static string? Check(InfrastructureLink r,CityDocument city)
    {
        bool Outside(int x, int y) => x < 0 || y < 0 || x > city.Width || y > city.Height;
        if (Outside(r.X0, r.Y0) || Outside(r.X1, r.Y1))
            return "The road would leave the map.";
        if (!Straight(r.X0, r.Y0, r.X1, r.Y1))
            return "Draw a straight or 45-degree road.";
        if (!Valid(r.Lanes ?? Default))
            return "Choose 1 to 4 lanes each way.";
        if (city.Infrastructure.OverlapsRoad(r))
            return "A road already covers part of that stretch.";
        return null;
    }
}
