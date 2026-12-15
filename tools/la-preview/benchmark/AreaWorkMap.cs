using System.Text.Json;

namespace Megablock;

// GP-185 map. Run the ordinary partition only, after the measured preview.
internal static class AreaWorkMap
{
    internal static void Export(EditorSession session,EmploymentFeedback turn,string input)
    {
        var city=session.City;
        var areas=turn.Areas!;
        var plan=turn.Plan;
        var work=plan.Limited;
        const int unit=AdaptiveGrid.Side;
        if (areas.Any(a=>a.Quarter>=0) || MacroGrid.Blocks==16 && areas.Length!=140 || city.Placements.Count!=12726 ||
            !areas.SelectMany(a=>a.Members).Order().SequenceEqual(Enumerable.Range(0,city.Placements.Count)) ||
            city.Placements.Any(p=>p.X%unit!=0 || p.Y%unit!=0))
            throw new InvalidDataException("Expected the LA 2019 GP-185 whole-block partition.");
        SimulationArea[] ordinary=[];
        int blocks=MacroGrid.Blocks;
        try
        {
            MacroGrid.Blocks=0;
            new TurnSnapshot(city,session.Library).CalculateTurn(onGrid:grid=>
            {
                ordinary=grid;
                throw new Probe.DiagnosticStop();
            });
        }
        catch (Probe.DiagnosticStop) when (ordinary.Length>0) {}
        finally { MacroGrid.Blocks=blocks; }
        if (ordinary.Length!=5638) throw new InvalidDataException("Unexpected LA reference grid.");
        var fine=new int[city.Placements.Count];
        for (int i=0;i<ordinary.Length;i++)
            foreach (int j in ordinary[i].Members)
                fine[j]=ordinary[i].Quarter<0 ? i+1 : -(i+1-ordinary[i].Quarter);
        var nodes=city.Infrastructure.Nodes.ToDictionary(n=>n.Id);
        var data=new
        {
            input, year=city.Year, blocks, splitAbove=MacroGrid.SplitAbove, rounds=turn.Rounds.Length, sweeps=AreaWork.SupplyAt,
            settled=turn.Settled, ordinary=ordinary.Length,
            highways=city.Infrastructure.Edges.Where(e=>e.Kind==InfrastructureKind.Highway).Select(e=>
                new[]{nodes[e.From].PlaceX/unit,nodes[e.From].PlaceY/unit,nodes[e.To].PlaceX/unit,nodes[e.To].PlaceY/unit}),
            areas=areas.Select((a,h)=>new
            {
                x=a.X/unit,y=a.Y/unit,side=a.Side/unit,
                cells=a.Members.Select(i=>new[]{city.Placements[i].X/unit,city.Placements[i].Y/unit,fine[i]}),
                residents=plan.Parcels[h].Population,jobs=plan.Jobs[h],workers=plan.Workforce[h],
                assigned=work.Assigned[h],local=work.Workplaces[h].Where(p=>p.Destination==h).Sum(p=>p.Workers),
                seconds=a.Gate.IntrablockSeconds,
                top=work.Workplaces[h].Where(p=>p.Destination!=h && p.Workers>0)
                    .OrderByDescending(p=>p.Workers).Take(5).Select(p=>new[]{p.Destination,Math.Round(p.Workers,2)})
            })
        };
        string file=blocks==16?"gp185-map":$"gp186-map-{MacroGrid.SplitAbove}";
        File.WriteAllText($"tools/la-preview/out/{file}.json",JsonSerializer.Serialize(data));
    }
}
