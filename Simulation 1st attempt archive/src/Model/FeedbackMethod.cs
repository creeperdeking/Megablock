using P = Megablock.SimulationParameters;

namespace Megablock;

// Select once, before compiling routes. The common loop retains ownership of
// the market, travel observations, independent review and output accounting.
internal abstract class FeedbackMethod
{
    internal static FeedbackMethod Select(bool fractional,NetworkMode mode,bool developing,
        bool shoppingFeedback,bool shadowPricing,double priceGain,bool proportionalRetry)
    {
        if (developing && shoppingFeedback && fractional && mode==NetworkMode.Spillback && !shadowPricing)
            return Live;
        return new ComparisonFeedback(fractional,mode,shoppingFeedback,shadowPricing,priceGain,proportionalRetry);
    }

    internal static FeedbackMethod Live { get; }=new DevelopingTurn();
    internal virtual bool Coordinated => false;
    internal abstract (WorkNetwork? Network,FractionalHiring? Hiring) Open(WorkAccess free,
        AccessRoutes routes,CancellationToken token,TurnAccessibility? sparse=null);
    internal abstract double Weight(FeedbackRound? previous,bool hasExpectations);
    internal virtual void BeforeRouting(WorkNetwork? network,CongestionPrices? prices,
        CongestionEstimate pressure,GateDelay[]? raw) {}

    private sealed class DevelopingTurn : FeedbackMethod
    {
        internal override bool Coordinated => true;

        internal override (WorkNetwork?,FractionalHiring?) Open(WorkAccess free,AccessRoutes routes,CancellationToken token,
            TurnAccessibility? sparse=null)
        {
            var network=new WorkNetwork(free,routes,NetworkMode.Spillback,token,false,sparse) { Coordinate=true };
            return (network,new FractionalHiring { Corridors=network.CreateCorridors() });
        }

        internal override double Weight(FeedbackRound? previous,bool hasExpectations) => P.Solver.NetworkWeight;
    }
}
