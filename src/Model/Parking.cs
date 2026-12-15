using P = Megablock.EditorDefaults;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>Design inventory. Only curb spaces exist before construction.</summary>
public readonly record struct ParkingSupply(double Street,double Homes,JobSites Jobs,double CommercialFloor=0)
{
    public const float StallMeters=P.Parking.StallMeters;
    [JsonIgnore] public double Total => Street+Homes+Jobs.Total+CommercialFloor;
    public static ParkingSupply operator +(ParkingSupply a,ParkingSupply b) =>
        new(a.Street+b.Street,a.Homes+b.Homes,a.Jobs+b.Jobs,a.CommercialFloor+b.CommercialFloor);

    internal static double Curbside(IReadOnlyList<RoadLine> roads,TemplateLibrary library)
    {
        int[] lanes=new int[roads.Count];
        for (int i=0;i<roads.Count;i++)
            if (roads[i].DesignId is { } id && library.RoadDesigns.TryGetValue(id,out var road))
                lanes[i]=road.Lanes.Count(l=>l.Kind==LaneKind.Parking);
        if (!lanes.Any(n=>n>0)) return 0;
        // The same uninterrupted painted sections as the renderer, excluding crossing asphalt.
        IntersectionLayout.Plan(roads,null,out var slices,out _,out _);
        double total=0;
        foreach (var s in slices)
        {
            if (s.IsShoulder)
                continue;
            double length=Math.Min(s.Pos1-s.Pos0,s.Neg1-s.Neg0)*SimConstants.CellSizeMeters;
            total+=lanes[s.Road]*Math.Floor(Math.Max(0,length)/StallMeters);
        }
        return total;
    }

    internal ParkingSupply Built(BlockStock stock)
    {
        static double Scale(double spaces,double built,double zoned) => zoned>0 ? spaces*built/zoned : 0;
        var a=stock.BuiltJobs;
        var b=stock.ZonedJobs;
        return new(Street,Scale(Homes*stock.HousingDensity,stock.BuiltResidents,stock.ZonedResidents),
            new JobSites(Scale(Jobs.Office,a.Office,b.Office),Scale(Jobs.Commercial,a.Commercial,b.Commercial),
                Scale(Jobs.Industrial,a.Industrial,b.Industrial),Scale(Jobs.Services,a.Services,b.Services),
                Scale(Jobs.Other,a.Other,b.Other)).Scale(stock.EmploymentDensity),
            Scale(CommercialFloor*stock.EmploymentDensity,a.Commercial,b.Commercial));
    }
}
