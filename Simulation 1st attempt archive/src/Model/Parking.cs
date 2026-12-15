using P = Megablock.SimulationParameters;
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

/// <summary>Requests and successful reservations belong to the destination.
/// Used counts spaces physically located here, including other blocks' overflow.</summary>
public readonly record struct ParkingPeriod(double Requested,double Reserved,double Used,double Elsewhere,
    double SearchSeconds,double WalkSeconds,double DriveSeconds)
{
    [JsonIgnore] public double Share => Requested>0 ? Math.Clamp(Reserved/Requested,0,1) : 1;
    [JsonIgnore] public double Shortage => Math.Max(0,Requested-Reserved);
    [JsonIgnore] public double Leave => WalkSeconds+DriveSeconds;
    [JsonIgnore] public double Arrive => Leave+SearchSeconds;
}

public sealed record BlockParking(ParkingSupply Supply, ParkingPeriod Home=default, ParkingPeriod Day=default,
    double WorkCarShare=0,double ShopCarShare=0,double? VisitLimit=null)
{
    [JsonIgnore] public double WorkerShare => WorkCarShare>0 ? Home.Share : 1;
    [JsonIgnore] public double JobShare => WorkCarShare>0 ? Day.Share : 1;
    [JsonIgnore] public double CustomerShare => ShopCarShare>0 ? Home.Share : 1;

    internal static GateDelay Costs(BlockParking? home,BlockParking? destination,bool shopping=false)
    {
        if (home==null || destination==null) return default;
        double share=shopping ? home.ShopCarShare : home.WorkCarShare;
        var a=home.Home;
        var b=destination.Day;
        return new((a.Leave+b.Arrive)*share,(b.Leave+a.Arrive)*share);
    }
}

/// <summary>Two frozen parking periods, with fractional spaces and no vehicle simulation.
/// Local demand has first claim. Distribute scarce overflow capacity proportionally
/// within each connected neighbourhood before choosing where to park.</summary>
internal static class ParkingPlan
{
    internal const double CirculationSeconds=P.Parking.CirculationSeconds;
    private const double WalkingSpeed=P.Parking.WalkingSpeed;

    internal static double PeakVisits(TrafficSettings s)
    {
        int bins=Math.Clamp(s.ShoppingReturnDelayHours,0,24)*TrafficSettings.StepsPerHour;
        var fractions=Enumerable.Range(0,TrafficSettings.Steps).Select(i=>TrafficSettings.Fraction(s.Shopping,i)).ToArray();
        double peak=0;
        for (int i=0;i<TrafficSettings.Steps;i++)
        {
            double sum=0;
            for (int t=0;t<Math.Max(1,bins);t++)
                sum+=fractions[(i+t)%TrafficSettings.Steps];
            peak=Math.Max(peak,sum);
        }
        return peak;
    }

    internal static TrafficParcel[] Assign(TrafficParcel[] sites,BlockStock[] stocks,TrafficSettings s,
        TravelTable outward,TravelTable homeward,CancellationToken token,double serviceRate=Market.VisitsPerEmployee)
    {
        int n=sites.Length;
        var supply=sites.Select(p=>p.Parking!.Supply.Total).ToArray();
        var home=new double[n];
        var day=new double[n];
        var slots=new double[n];
        double worker=TrafficDemand.Vehicles(1,s.WorkplaceAttendancePercent,s.WorkCarModePercent,s.WorkOccupantsPerVehicle);
        double visitor=TrafficDemand.Vehicles(1,100,s.ShoppingCarModePercent,s.ShoppingOccupantsPerVehicle)*PeakVisits(s);
        double visits=Math.Clamp(s.ShoppingVisitsPercent/100,0,1);
        double totalVisits=sites.Sum(p=>p.Population)*visits;
        for (int i=0;i<n;i++)
            slots[i]=Math.Min(sites[i].CommercialFloorM2*Market.VisitsPerSquareMetre,
                stocks[i].ActiveJobs.Commercial*serviceRate);
        double totalSlots=slots.Sum();
        double share=totalSlots>0 ? Math.Min(1,totalVisits/totalSlots) : 0;
        for (int i=0;i<n;i++)
        {
            var p=sites[i];
            double workers=p.Workers(Math.Clamp(s.EmployedResidentPercent/100,0,1));
            home[i]=worker*workers+visitor*p.Population*visits;
            day[i]=worker*p.Jobs+visitor*slots[i]*share;
        }
        var near=Neighbours(sites,outward,homeward,token);
        var nights=Reserve(sites,near,supply,home,token);
        var days=Reserve(sites,near,supply,day,token);
        var result=new TrafficParcel[n];
        for (int i=0;i<n;i++)
        {
            var p=sites[i];
            var parking=new BlockParking(p.Parking!.Supply,nights[i],days[i],
                worker>0 ? Math.Clamp(s.WorkCarModePercent/100,0,1) : 0,
                visitor>0 ? Math.Clamp(s.ShoppingCarModePercent/100,0,1) : 0,
                visitor>0 ? slots[i]*share*days[i].Share+Math.Max(0,supply[i]-days[i].Used)/visitor : null);
            result[i]=p with { Parking=parking };
        }
        return result;
    }

    private static List<int>[] Neighbours(TrafficParcel[] sites,TravelTable outward,TravelTable homeward,CancellationToken token)
    {
        var near=sites.Select(_=>new List<int>()).ToArray();
        for (int i=0;i<sites.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var a=sites[i];
            for (int j=0;j<i;j++)
            {
                var b=sites[j];
                int x=Math.Min(a.X+a.Width,b.X+b.Width)-Math.Max(a.X,b.X);
                int y=Math.Min(a.Y+a.Height,b.Y+b.Height)-Math.Max(a.Y,b.Y);
                if (!((x==0 && y>0) || (y==0 && x>0)) || !double.IsFinite(outward[i][j]+homeward[i][j])) continue;
                if ((a.Footprint!=null || b.Footprint!=null) &&
                    !a.Pieces().Any(p=>b.Pieces().Any(q=>Adjacent(p,q)))) continue;
                near[i].Add(j);
                near[j].Add(i);
            }
        }
        return near;

        static bool Adjacent(TrafficParcel p,TrafficParcel q)
        {
            int dx=Math.Min(p.X+p.Width,q.X+q.Width)-Math.Max(p.X,q.X);
            int dy=Math.Min(p.Y+p.Height,q.Y+q.Height)-Math.Max(p.Y,q.Y);
            return dx==0 && dy>0 || dy==0 && dx>0;
        }
    }

    private readonly record struct Transfer(int Destination,int Host,double Spaces,double Metres);

    internal static ParkingPeriod[] Reserve(TrafficParcel[] sites,List<int>[] near,double[] supply,double[] demand,
        CancellationToken token)
    {
        int n=demand.Length;
        var used=new double[n];
        var local=new double[n];
        var visited=new bool[n];
        var queue=new int[n];
        var distances=new double[n];
        var transfers=new List<Transfer>();
        for (int i=0;i<n;i++) used[i]=local[i]=Math.Min(demand[i],supply[i]);

        for (int seed=0;seed<n;seed++)
        {
            if (visited[seed]) continue;
            visited[seed]=true;
            int count=1;
            queue[0]=seed;
            double deficit=0, spare=0;
            for (int k=0;k<count;k++)
            {
                int i=queue[k];
                deficit+=demand[i]-used[i];
                spare+=supply[i]-used[i];
                foreach (int j in near[i])
                    if (!visited[j]) { queue[count++]=j; visited[j]=true; }
            }
            if (deficit<=0 || spare<=0) continue;
            double fraction=Math.Min(1,spare/deficit);
            // Among equally near blocks, prefer the one with more free curb or lot space.
            var targets=new PriorityQueue<int,(double Cost,double Fill,int Id)>();
            for (int k=0;k<count;k++)
            {
                int d=queue[k];
                double left=(demand[d]-local[d])*fraction;
                if (left<=0) continue;
                token.ThrowIfCancellationRequested();
                Array.Fill(distances,double.PositiveInfinity);
                distances[d]=0;
                targets.Clear();
                targets.Enqueue(d,(0,1,d));
                while (left>1e-10 && targets.TryDequeue(out int i,out var priority))
                {
                    if (priority.Cost>distances[i]) continue;
                    double amount=Math.Min(left,supply[i]-used[i]);
                    if (amount>0)
                    {
                        transfers.Add(new(d,i,amount,distances[i]));
                        used[i]+=amount;
                        left-=amount;
                    }
                    // Search through full blocks, without driving around each one.
                    foreach (int j in near[i])
                    {
                        var a=sites[i];
                        var b=sites[j];
                        double dx=a.X-b.X+(a.Width-b.Width)*.5;
                        double dy=a.Y-b.Y+(a.Height-b.Height)*.5;
                        double next=distances[i]+SimConstants.CellSizeMeters*Math.Sqrt(dx*dx+dy*dy);
                        if (next>=distances[j]) continue;
                        distances[j]=next;
                        targets.Enqueue(j,(next,supply[j]>0 ? used[j]/supply[j] : 1,j));
                    }
                }
            }
        }

        var result=new ParkingPeriod[n];
        void Add(int d,int host,double amount,double distance)
        {
            if (amount<=0) return;
            double full=Math.Clamp(used[host]/supply[host],0,1);
            double search=P.Parking.SearchMinimum+P.Parking.SearchExtra*Math.Pow(full,P.Parking.SearchPower);
            double walk=(P.Parking.WalkMinimum+P.Parking.WalkExtra*Math.Pow(full,P.Parking.WalkPower)+distance)/WalkingSpeed;
            double drive=distance/(P.Parking.OverflowSpeed/3.6);
            var p=result[d];
            result[d]=new(demand[d],p.Reserved+amount,used[d],p.Elsewhere+(d==host ? 0 : amount),
                p.SearchSeconds+amount*search,p.WalkSeconds+amount*walk,p.DriveSeconds+amount*drive);
        }
        for (int i=0;i<n;i++) Add(i,i,local[i],0);
        foreach (var t in transfers) Add(t.Destination,t.Host,t.Spaces,t.Metres);
        for (int i=0;i<n;i++)
        {
            var p=result[i];
            if (used[i]>supply[i]+1e-7 || p.Reserved>demand[i]+1e-7 || !double.IsFinite(used[i]+p.Reserved))
                throw new InvalidOperationException("Parking reservations exceed available spaces or requests.");
            double w=p.Reserved>0 ? 1/p.Reserved : 0;
            result[i]=new(demand[i],p.Reserved,used[i],p.Elsewhere,p.SearchSeconds*w,p.WalkSeconds*w,p.DriveSeconds*w);
        }
        if (Math.Abs(used.Sum()-result.Sum(p=>p.Reserved))>Math.Max(1e-7,1e-10*used.Sum()))
            throw new InvalidOperationException("Parking reservations do not balance.");
        return result;
    }
}
