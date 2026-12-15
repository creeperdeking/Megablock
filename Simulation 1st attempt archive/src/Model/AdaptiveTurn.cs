namespace Megablock;

// A live binding to one snapshot. Neither a diagnostic nor an archived
// report has authority to publish changes to the underlying placements.
internal sealed record TurnProjection(TurnSnapshot Owner,SimulationArea[] Areas,
    TrafficParcel[] Sites,BlockStock[] Stocks);

public sealed partial class TurnSnapshot
{
    // Single entry point for the game, including explicitly selected comparisons.
    public EmploymentFeedback CalculateTurn(EmploymentFeedback? cache=null,CancellationToken token=default,
        (NetworkMode Mode,bool Fractional)? method=null,Action<SimulationArea[]>? onGrid=null) =>
        RunAdaptive(cache,token,method ?? DefaultHiring,onGrid,true);

    // Keep the original read-only experiment for regression measurements.
    public EmploymentFeedback CalculateAdaptive(EmploymentFeedback? cache=null,CancellationToken token=default,
        Action<SimulationArea[]>? onGrid=null) => RunAdaptive(cache,token,DefaultHiring,onGrid,false);

    private EmploymentFeedback RunAdaptive(EmploymentFeedback? cache,CancellationToken token,
        (NetworkMode Mode,bool Fractional) method,Action<SimulationArea[]>? onGrid,bool publishable)
    {
        token.ThrowIfCancellationRequested();
        var clock=EmploymentFeedback.BeginGrid();
        if (_parking==null || _usableFloor==null || !_shoppingFeedback)
            throw new InvalidOperationException("Quadtree turns require development and shopping feedback.");
        var input=SimulationGrid.Adaptive(_year,_stocks,_evolving.Value,_usableFloor,_parking,
            _settings,_highways,_perimeterRoads,token,onGrid,_areaHistory);
        var result=Execute(input,cache,token,method.Fractional,false,method.Mode,clock);
        return publishable ? result with
        {
            Projection=new(this,input.Areas!,input.Sites,input.Stocks)
        } : result;
    }
}
