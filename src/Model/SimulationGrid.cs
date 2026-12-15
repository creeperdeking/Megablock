using System.Security.Cryptography;

namespace Megablock;

// Only the detailed network can establish exclusion when a representative fails.
internal interface IMemberAccess
{
    (int Possible,int Path) CheckExit(int home,int lowest,CancellationToken token);
}

// One index space for every stage of a turn. In the regular grid the source
// mapping is identity, including rectangular blocks. Only projected grids
// carry explicit membership and a finer network for checking departures.
internal sealed class SimulationGrid
{
    internal BlockStock[] Stocks { get; }
    internal TrafficParcel[] Sites { get; }
    internal PopulationProfile?[]? Ages { get; }
    internal VitalChange[]? Events { get; }
    internal HomeMix?[]? Floors { get; }
    internal ParkingSupply[]? Parking { get; }
    internal BoulevardGraph Graph { get; }
    internal SimulationArea[]? Areas { get; }
    internal IMemberAccess? Members { get; }

    private SimulationGrid(BlockStock[] stocks,TrafficParcel[] sites,PopulationProfile?[]? ages,
        VitalChange[]? events,HomeMix?[]? floors,ParkingSupply[]? parking,BoulevardGraph graph,
        SimulationArea[]? areas=null,IMemberAccess? members=null)
    {
        int n=sites.Length;
        if (stocks.Length!=n || graph.Gates.Length!=n || (ages==null)!=(events==null) ||
            (ages?.Length??n)!=n || (events?.Length??n)!=n || (floors?.Length??n)!=n ||
            (parking?.Length??n)!=n || (areas?.Length??n)!=n)
            throw new ArgumentException("All simulation inputs must use the same site order and count.");
        Stocks=stocks;
        Sites=sites;
        Ages=ages;
        Events=events;
        Floors=floors;
        Parking=parking;
        Graph=graph;
        Areas=areas;
        Members=members;
    }

    internal static SimulationGrid Regular(BlockStock[] stocks,TrafficParcel[] sites,PopulationProfile?[]? ages,
        VitalChange[]? events,HomeMix?[]? floors,ParkingSupply[]? parking,TrafficSettings settings,
        HighwayPlan? highways,PerimeterRoad[] roads)
    {
        using var stage=SimulationProfile.Stage("regular grid");
        return new(stocks,sites,ages,events,floors,parking,BoulevardGraph.FromParcels(sites,settings,highways,roads));
    }

    // Include every member so a regrouped neighbourhood cannot inherit an
    // unrelated market or a hiring preference aimed at a different area.
    internal static Guid AreaId(SimulationArea a,BlockStock[] stocks)
    {
        if (a.Quarter<0 && a.Members.Length==1) return stocks[a.Members[0]].Id;
        var members=string.Join("/",a.Members.Select(i=>stocks[i].Id.ToString("N")));
        return new Guid(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            $"{members}/{a.Side}/{a.Quarter}")).AsSpan(0,16));
    }

    internal static SimulationGrid Adaptive(int openingYear,BlockStock[] stocks,
        (TrafficParcel[] Sites,PopulationProfile?[] Ages,VitalChange[] Events) input,
        HomeMix?[] usableFloor,ParkingSupply[] parkingDesign,TrafficSettings settings,
        HighwayPlan? highways,PerimeterRoad[] roads,CancellationToken token,Action<SimulationArea[]>? onGrid,
        Dictionary<Guid,BlockEmployment>? history=null)
    {
        using var stage=SimulationProfile.Stage("adaptive grid");
        int year=checked(openingYear+2);
        var grid=new AdaptiveGrid(input.Sites,settings,highways,roads,token,stocks);
        onGrid?.Invoke(grid.Areas);
        token.ThrowIfCancellationRequested();
        var n=grid.Areas.Length;
        var sites=new TrafficParcel[n];
        var projected=new BlockStock[n];
        var ages=new PopulationProfile?[n];
        var events=new VitalChange[n];
        var floors=new HomeMix?[n];
        var parking=new ParkingSupply[n];
        var cityShare=Math.Clamp(settings.EmployedResidentPercent/100,0,1);
        for (int k=0;k<n;k++)
        {
            token.ThrowIfCancellationRequested();
            var a=grid.Areas[k];
            int i=a.Members[0];
            if (a.Quarter<0 && a.Members.Length==1)
            {
                sites[k]=input.Sites[i];
                projected[k]=stocks[i];
                ages[k]=input.Ages[i];
                events[k]=input.Events[i];
                floors[k]=usableFloor[i];
                parking[k]=parkingDesign[i];
                continue;
            }

            // Extensive quantities are summed before computing any shares.
            // Apply local density to design floor and parking exactly once.
            double f=a.Quarter<0 ? 1 : .25;
            double pop=0,commercial=0,capacity=0,built=0,residents=0;
            double? homes=0;
            HomeMix? mix=new HomeMix(),floor=new HomeMix();
            JobSites zoned=default,constructed=default,active=default;
            ParkingSupply supply=default;
            Levels workers=default,required=default,office=default,retail=default;
            var bins=new double[PopulationProfile.Ages*2];
            var fallback=input.Sites[i].Qualifications!;
            foreach (int j in a.Members)
            {
                var p=input.Sites[j];
                var s=stocks[j];
                var q=p.Qualifications!;
                pop+=p.Population*f;
                commercial+=p.CommercialFloorM2*f;
                capacity+=s.ZonedResidents*f;
                built+=s.BuiltResidents*f;
                residents+=s.Residents*f;
                if (s.ZonedResidents>0 || s.ZonedHomes>0)
                {
                    homes+=s.ZonedHomes*f;
                    mix+=s.ZonedBySize?.Scale(f);
                    floor+=usableFloor[j]?.Scale(f*s.HousingDensity);
                }
                zoned+=s.ZonedJobs.Scale(f);
                constructed+=s.BuiltJobs.Scale(f);
                active+=s.ActiveJobs.Scale(f);
                workers+=q.Workers*(p.Workers(cityShare)*f);
                required+=q.Required*(p.Jobs*f);
                office+=q.Office*(s.ActiveJobs.Office*f);
                retail+=q.Retail*(s.ActiveJobs.Commercial*f);
                var design=parkingDesign[j];
                parking[k]+=new ParkingSupply(design.Street*f,design.Homes*s.HousingDensity*f,
                    design.Jobs.Scale(s.EmploymentDensity*f),design.CommercialFloor*s.EmploymentDensity*f);
                var actual=p.Parking!.Supply;
                supply+=new ParkingSupply(actual.Street*f,actual.Homes*f,actual.Jobs.Scale(f),actual.CommercialFloor*f);
                if (input.Ages[j] is { } profile)
                    for (int b=0;b<bins.Length;b++) bins[b]+=profile.Shares.Span[b]*p.Population*f;
                var e=input.Events[j];
                events[k]=new(events[k].Births+e.Births*f,events[k].Deaths+e.Deaths*f);
            }
            if (pop>0)
            {
                for (int b=0;b<bins.Length;b++) bins[b]/=pop;
                ages[k]=new PopulationProfile(year,bins);
            }
            floors[k]=floor;
            var qualifications=new QualificationPlan(workers.Valid()?workers.Shares():fallback.Workers,
                required.Valid()?required.Shares():fallback.Required,office.Valid()?office.Shares():fallback.Office,
                retail.Valid()?retail.Shares():fallback.Retail);
            var id=AreaId(a,stocks);
            var prior=history?.GetValueOrDefault(id);
            var stock=new BlockStock(id,openingYear,capacity,homes,zoned,built,residents,constructed,active,Last:prior,
                Population:ages[k]?.AtYear(openingYear),ZonedBySize:mix);
            if (a.Quarter>=0)
            {
                var parent=stocks[i];
                stock=stock with
                {
                    Division=parent.Division with { Count=parent.Division.Count*f,Pending=parent.Division.Pending*f },
                    Labour=parent.Labour,Skills=parent.Skills
                };
            }
            stock=AreaStocks.Open(stock,a,stocks,f);
            projected[k]=stock;
            sites[k]=new TrafficParcel(a.X,a.Y,a.Side,a.Side,pop,active.Total,commercial)
            {
                Qualifications=qualifications,ResidentWorkerShare=pop>0 ? Math.Clamp(workers.Total/pop,0,1) : 0,
                Parking=new BlockParking(supply),
                Footprint=a.Members.Length>1 ? a.Members.Select(j=>(input.Sites[j].X,input.Sites[j].Y)).ToArray() : null
            };
        }

        return new(projected,sites,ages,events,floors,parking,grid.Graph,grid.Areas,grid);
    }
}
