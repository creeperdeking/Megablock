using P = Megablock.SimulationParameters;

namespace Megablock;

// Explicit comparison choices and fixed-input diagnostics. A saved report
// describes a past method and never selects a method for the next turn.
internal sealed class ComparisonFeedback(bool fractional,NetworkMode mode,bool shoppingFeedback,
    bool shadowPricing,double priceGain,bool proportionalRetry) : FeedbackMethod
{
    internal override (WorkNetwork?,FractionalHiring?) Open(WorkAccess free,AccessRoutes routes,CancellationToken token,
        TurnAccessibility? sparse=null)
    {
        var network=mode==NetworkMode.None ? null : new WorkNetwork(free,routes,mode,token,proportionalRetry);
        var prices=shadowPricing ? new CongestionPrices(free,routes.Gates,priceGain) : null;
        return (network,fractional ? new FractionalHiring { Prices=prices } : null);
    }

    // The first unconstrained forecast finds bypasses and sizes greens.
    // With reservations its queues predate rationing.
    internal override double Weight(FeedbackRound? previous,bool hasExpectations)
    {
        if (mode.HasFlag(NetworkMode.Shared)) return previous==null ? 0 : P.Solver.ReservedWeight;
        if (mode!=NetworkMode.None) return P.Solver.NetworkWeight;
        if (!fractional) return hasExpectations ? P.Solver.OrdinaryWeight : 1;
        if (previous==null) return P.Solver.InitialWeight;
        return previous.ChangedShare<=P.Solver.ShareResidual && previous.RawRejected<=P.Solver.FlowResidual
            ? P.Solver.OrdinaryWeight : P.Solver.SlowWeight;
    }

    internal override void BeforeRouting(WorkNetwork? network,CongestionPrices? prices,
        CongestionEstimate pressure,GateDelay[]? raw)
    {
        prices?.Update(pressure.Resources);
        if (shoppingFeedback && mode is NetworkMode.Reroute or NetworkMode.QueuedBoth)
            network!.Reservations!.GuardReopening(raw!);
    }
}
