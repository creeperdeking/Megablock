using System.Diagnostics;
using System.Security.Cryptography;

namespace Megablock;

public sealed partial class TurnSnapshot
{
    // An area result deliberately owns fresh site arrays. Prepare cannot
    // publish it as a placement-level history or use it for an ordinary turn.
    public EmploymentFeedback CalculateAdaptive(EmploymentFeedback? cache=null,CancellationToken token=default,
        Action<SimulationArea[]>? onGrid=null)
    {
        token.ThrowIfCancellationRequested();
        if (_parking==null || _usableFloor==null || !_shoppingFeedback)
            throw new InvalidOperationException("Adaptive preview requires a developing turn with shopping feedback.");
        var clock=Stopwatch.StartNew();
        var input=_evolving.Value;
        int year=checked(_year+2);
        var stocks=_placements.Select(p=>p.Stock!).ToArray();
        var grid=new AdaptiveGrid(input.Sites,_settings,_highways,_perimeterRoads,token,stocks);
        onGrid?.Invoke(grid.Areas);
        var n=grid.Areas.Length;
        var sites=new TrafficParcel[n];
        var placements=new Placement[n];
        var ages=new PopulationProfile?[n];
        var events=new VitalChange[n];
        var floors=new HomeMix?[n];
        var parking=new ParkingSupply[n];
        var cityShare=Math.Clamp(_settings.EmployedResidentPercent/100,0,1);
        for (int k=0;k<n;k++)
        {
            token.ThrowIfCancellationRequested();
            var a=grid.Areas[k];
            int i=a.Members[0];
            if (a.Quarter<0 && a.Members.Length==1)
            {
                sites[k]=input.Sites[i];
                placements[k]=_placements[i];
                ages[k]=input.Ages[i];
                events[k]=input.Events[i];
                floors[k]=_usableFloor[i];
                parking[k]=_parking[i];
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
                    floor+=_usableFloor[j]?.Scale(f*s.HousingDensity);
                }
                zoned+=s.ZonedJobs.Scale(f);
                constructed+=s.BuiltJobs.Scale(f);
                active+=s.ActiveJobs.Scale(f);
                workers+=q.Workers*(p.Workers(cityShare)*f);
                required+=q.Required*(p.Jobs*f);
                office+=q.Office*(s.ActiveJobs.Office*f);
                retail+=q.Retail*(s.ActiveJobs.Commercial*f);
                var design=_parking[j];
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
            var id=new Guid(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                $"{stocks[i].Id:N}/{a.Side}/{a.Quarter}")).AsSpan(0,16));
            var stock=new BlockStock(id,_year,capacity,homes,zoned,built,residents,constructed,active,
                Population:ages[k]?.AtYear(_year),ZonedBySize:mix);
            if (a.Quarter>=0)
            {
                var parent=stocks[i];
                stock=stock with
                {
                    Division=parent.Division with { Count=parent.Division.Count*f,Pending=parent.Division.Pending*f },
                    Sharing=parent.Sharing,PendingRemovalCapacity=parent.PendingRemovalCapacity*f,
                    Crowding=parent.Crowding*f,Skills=parent.Skills
                };
            }
            placements[k]=new Placement(_placements[i].TemplateId,a.X,a.Y) { Stock=stock };
            sites[k]=new TrafficParcel(a.X,a.Y,a.Side,a.Side,pop,active.Total,commercial)
            {
                Qualifications=qualifications,ResidentWorkerShare=pop>0 ? Math.Clamp(workers.Total/pop,0,1) : 0,
                Parking=new BlockParking(supply),
                Footprint=a.Members.Length>1 ? a.Members.Select(j=>(_parcels[j].X,_parcels[j].Y)).ToArray() : null
            };
        }

        var monitor=new EconomicMonitor(placements,year,floors,events,_rentResponsive,_housing);
        var result=EmploymentFeedback.Solve(grid.Graph,sites,_settings,_previous,cache,token,clock,cityTurn:true,
            stocks:placements.Select(p=>p.Stock!).ToArray(),fractional:true,networkMode:NetworkMode.Spillback,
            ages:ages,monitor:monitor,shoppingFeedback:true,grid:grid);
        result=result with { Areas=grid.Areas,VitalChanges=events,DemographyPaused=_pauseDemography };
        result=CensusReport.Project(result,placements,year,token,true,floors,parking,
            sharedLiving:_sharedLiving,responsive:_rentResponsive,policy:_housing,businessDecisions:_businessDecisions);
        return result with
        {
            Behaviour=result.Behaviour?.After(_priorReport),
            Parameters=SimulationRecord.Capture(_settings,_housing,_sharedLiving,_rentResponsive,_businessDecisions,true,result)
        };
    }
}
