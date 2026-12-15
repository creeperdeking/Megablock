using System.Diagnostics;

namespace Megablock;

public sealed partial class TurnSnapshot
{
    private EmploymentFeedback Execute(SimulationGrid input,EmploymentFeedback? cache,CancellationToken token,
        bool fractional,bool shadowPricing,NetworkMode networkMode,Stopwatch clock)
    {
        bool evolve=input.Events!=null;
        int year=checked(_year+2);
        var monitor=evolve && fractional && networkMode==NetworkMode.Spillback
            ? new EconomicMonitor(input.Stocks,year,input.Floors,input.Events!,_rentResponsive,_housing) : null;

        using var stage=SimulationProfile.Stage("transport and markets");
        var result=EmploymentFeedback.RunGrid(input,monitor,_settings,_previous,cache,token,
            fractional,shadowPricing,networkMode,evolve && _shoppingFeedback,clock);
        if (evolve) result=result with
        {
            Areas=input.Areas,VitalChanges=input.Events,DemographyPaused=_pauseDemography
        };

        stage.Next("census and development");
        result=CensusReport.Project(result,input.Stocks,year,token,evolve,input.Floors,input.Parking,
            sharedLiving:_sharedLiving,responsive:_rentResponsive,policy:_housing,businessDecisions:_businessDecisions,
            rentBuffers:monitor?.RentBuffers);

        stage.Next("turn report");
        return result with
        {
            Behaviour=result.Behaviour?.After(_priorReport),
            Parameters=SimulationRecord.Capture(_settings,_housing,_sharedLiving,_rentResponsive,
                _businessDecisions,evolve,result)
        };
    }
}
