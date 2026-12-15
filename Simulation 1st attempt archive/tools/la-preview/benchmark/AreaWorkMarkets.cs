namespace Megablock;

internal static partial class AreaWork
{
    internal static int Blocks;

    internal static void Paths(BoulevardGraph g,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
    {
        var demand=Thaw(g,settings);
        var routes=new AccessRoutes(g,token,workSites:parcels);
        int n=g.Gates.Length;
        var keep=DirectionalTransfers.ProtectedRoads(g,token);
        var selected=Blocks==0 ? new TransferAreas(g,Roots,token) : null;
        var tiles=new Dictionary<(int,double,double),int>();
        var id=g.Nodes.Select((p,i)=>
        {
            int side=selected?.SideAt(i)??Blocks*SimConstants.BlockCells;
            var key=(side,Math.Floor(p.XCells/side),Math.Floor(p.YCells/side));
            tiles.TryAdd(key,tiles.Count);
            return tiles[key];
        }).ToArray();
        for (int l=0;l<keep.Length;l++)
        {
            var link=g.Links[l];
            keep[l]|=id[link.From]!=id[link.To];
        }
        // Potential market sharing uses the whole set of leaves touched by
        // access nodes. The measured routes still use their actual entrances.
        var sets=new Dictionary<string,int>();
        var groups=g.Gates.Select(a=>
        {
            var key=string.Join(",",a.AccessNodes.Select(i=>id[i]).Distinct().Order());
            sets.TryAdd(key,sets.Count);
            return sets[key];
        }).ToArray();
        Console.WriteLine($"GP-182 path grid {Blocks}, leaves {tiles.Count}, explicit {keep.Count(k=>k)}, site groups {sets.Count}");
        using var r=CombinedStudy.Read("opening");
        if (r.ReadInt32()!=n || r.ReadInt32()!=keep.Length) throw new InvalidDataException("Opening graph mismatch.");
        var amounts=new double[checked(n*n)];
        foreach (bool shopping in new[]{false,true})
        {
            Array.Clear(amounts);
            int records=0,positive=0;
            for (int h=0;h<n;h++)
            {
                int count=r.ReadInt32();
                if ((uint)count>n) throw new InvalidDataException("Invalid demand row size.");
                records+=count;
                for (int i=0;i<count;i++)
                {
                    int j=r.ReadInt32();
                    double v=r.ReadDouble();
                    if ((uint)j>=n || !double.IsFinite(v) || v<0) throw new InvalidDataException("Invalid demand.");
                    if (v>0) positive++;
                    amounts[h*n+j]+=v;
                }
            }
            Console.WriteLine($"GP-182 source shopping {shopping} rows {records} positive {positive}");
            double scale=shopping ? TrafficDemand.Vehicles(1,100,settings.ShoppingCarModePercent,settings.ShoppingOccupantsPerVehicle)
                : TrafficDemand.Vehicles(1,settings.WorkplaceAttendancePercent,settings.WorkCarModePercent,settings.WorkOccupantsPerVehicle);
            var expected=demand.Desired.Take(keep.Length);
            routes.MeasurePaths(keep,groups,amounts,shopping,scale,expected.Sum(v=>shopping?v.ShopOut:v.WorkOut),
                expected.Sum(v=>shopping?v.ShopBack:v.WorkBack),token);
        }
        for (int i=0;i<2*n;i++) r.ReadDouble();
        CombinedStudy.End(r);
        CombinedStudy.Stop();
    }
}
