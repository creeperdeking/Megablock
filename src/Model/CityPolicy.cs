namespace Megablock;

public sealed record CityPolicy(double BikeAccessShare = 0.18, double WalkBonus = 0.0,
    double DowntownParkingPenalty = 0.0, double DestParkingCapPerKm2 = 5500.0,
    double CarCostOffset = 0.0, double BusSpeedFactor = 0.58,
    ResidentialDensityTier DefaultResidentialTier = ResidentialDensityTier.Townhouse42,
    bool TransitStationUpzoning = false, bool SeparateHeavyIndustry = false)
{
    public static CityPolicy Default { get; } = new();
}
