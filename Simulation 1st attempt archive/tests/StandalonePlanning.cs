namespace Megablock;

// Preserve the construction API of standalone regression fixtures. The game
// uses explicit evaluation stages, including on the adaptive grid.
public sealed partial class WorkAccess
{
    // Existing standalone fixtures construct a complete assessment directly.
    internal WorkAccess(TrafficParcel[] parcels, TrafficSettings settings, TravelTable outward,
        TravelTable homeward, CancellationToken cancellation = default, BoulevardGraph? graph = null,
        CongestionEstimate? congestion = null, bool feedback = false, Market? market = null,
        FractionalHiring? hiring = null, WorkNetwork? network = null)
        : this(parcels,settings,outward,homeward,graph,congestion,market,cancellation,feedback,null)
        => RunStages(feedback,cancellation,hiring,network,null);
}

internal sealed partial class Market
{
    internal Market(WorkAccess start, BlockStock[] stocks, TravelTable shopOut, TravelTable shopBack,
        CancellationToken token,bool developing=true,bool businessDynamics=false,bool reservations=false,
        WorkAccess.MarketOpening? opening=null)
        : this(start,stocks,shopOut,shopBack,developing,businessDynamics)
        => SetOffers(start,stocks,opening,reservations,token);
}
