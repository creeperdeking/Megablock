namespace Megablock.Sim;

public sealed record EraSeriesSpec(string Name, string HexColor, Func<int, double> Value,
    string ValueFormat, int? UnlockYear = null);

public sealed record EraChartSpec(string Title, string Unit, double MinY, double MaxY,
    EraSeriesSpec[] Series, int[] Milestones);

public static class EraCurves
{
    public const int MinYear = 1860;
    public const int MaxYear = 2060;
    private const int CarYear = 1908, BikeYear = 1888;

    private static double Linear(int year, int start, int end, double from, double to) =>
        year <= start ? from : year >= end ? to : from + (to - from) * (year - start) / (end - start);

    public static MultiModeParams ForYear(int year, CityPolicy? policy = null)
    {
        policy ??= CityPolicy.Default;
        // Saved policy levels are relative to the modern baseline. Preserve their percentage-point changes.
        return new(EnableCar: CarAvailable(year), EnableBike: BikeAvailable(year),
            TauWalk: WalkTauMin(year),
            BikeAccessShare: Math.Clamp(BikeAccessShare(year) + (policy.BikeAccessShare - CityPolicy.Default.BikeAccessShare), 0, 1),
            AscWalk: -0.35 - policy.WalkBonus,
            DowntownParkingPenalty: policy.DowntownParkingPenalty, DestParkingCapPerKm2: policy.DestParkingCapPerKm2,
            CarEraCost: CarAvailable(year) ? CarEraCost(year) + policy.CarCostOffset : 0,
            BusSpeedFactor: Math.Max(0.10, BusSpeedFactor(year) + (policy.BusSpeedFactor - CityPolicy.Default.BusSpeedFactor)),
            CommuterRailSpeedKmh: CommuterRailSpeedKmh(year));
    }

    public static bool CarAvailable(int year) => year >= CarYear;
    public static double CarEraCost(int year) => year switch
    {
        < CarYear => double.NaN,
        < 1925 => Linear(year, CarYear, 1925, 5.60, 2.35),
        < 1940 => Linear(year, 1925, 1940, 2.35, 1.45),
        < 1955 => Linear(year, 1940, 1955, 1.45, 0.75),
        _ => Linear(year, 1955, 1980, 0.75, 0.55)
    };

    public static double WalkTauMin(int year) => Linear(year, CarYear, 1940, 11.0, 6.5);

    public static bool BikeAvailable(int year) => year >= BikeYear;
    public static double BikeAccessShare(int year) =>
        year < 1900 ? Linear(year, BikeYear, 1900, 0, 0.30) : Linear(year, 1935, 1955, 0.30, 0.18);

    public static double IndustrialPollutionMultiplier(int year) => year < 1995
        ? Linear(year, 1960, 1995, 1.80, 1.00) : Linear(year, 1995, MaxYear, 1.00, 0.75);

    public static double HighwayExhaustMultiplier(int year) => year < 2000
        ? Linear(year, 1972, 2000, 1.35, 1.00) : Linear(year, 2020, 2050, 1.00, 0.20);

    public const double HighwayNoiseShare = 0.45;
    public const double HighwayExhaustShare = 0.55;
    public static double HighwayNuisanceMultiplier(int year) =>
        HighwayNoiseShare + HighwayExhaustShare * HighwayExhaustMultiplier(year);

    public static double SurfaceSpeedKmh(int year) => Linear(year, 1895, 1935, 18, 25);
    public static double ArterialSpeedFactor(int year) => year switch
    {
        < CarYear => 0.50,
        < 1930 => Linear(year, CarYear, 1930, 0.50, 0.68),
        _ => Linear(year, 1930, 1960, 0.68, 1.00)
    };
    public static double ArterialSpeedKmh(int year) => 48.0 * ArterialSpeedFactor(year);
    public static double BusSpeedFactor(int year) =>
        year < 1900 ? Linear(year, BikeYear, 1900, 0.36, 0.72) : Linear(year, 1930, 1950, 0.72, 0.58);
    public static double CommuterRailSpeedKmh(int year) => year switch
    {
        < 1910 => Linear(year, MinYear, 1910, 40, 52),
        < 1955 => Linear(year, 1910, 1955, 52, 68),
        _ => Linear(year, 2020, 2050, 68, 76)
    };
    public static double HighwaySpeedKmh(int year) => year switch
    {
        < CarYear => double.NaN,
        < 1940 => Linear(year, CarYear, 1940, 60, 90),
        _ => Linear(year, 1940, 1960, 90, 110)
    };

    public static double IndustrialShare(int year) => year < 2020
        ? Linear(year, MinYear, 2020, 0.42, 0.18) : Linear(year, 2020, MaxYear, 0.18, 0.15);
    public static double RetailShare(int year) => year < 2020
        ? Linear(year, MinYear, 2020, 0.34, 0.32) : Linear(year, 2020, MaxYear, 0.32, 0.31);
    public static double OfficeShare(int year) => 1 - IndustrialShare(year) - RetailShare(year);

    public static double BasePeoplePerRoom(int year) => year switch
    {
        < 1920 => Linear(year, MinYear, 1920, 1.28, 1.05),
        < 1970 => Linear(year, 1920, 1970, 1.05, 0.84),
        < 2020 => Linear(year, 1970, 2020, 0.84, 0.76),
        _ => Linear(year, 2020, MaxYear, 0.76, 0.72)
    };

    private const string Teal = "#64DED0", Coral = "#FF937D", Blue = "#98B7FF", Gold = "#E3AD43";

    public static IReadOnlyList<EraChartSpec> Charts { get; } =
    [
        new("Car ownership cost", "pt", 0, 6.0,
            [new("Cost", Teal, CarEraCost, "0.00' pt'", CarYear)], [CarYear, 1925, 1940, 1955, 1980]),
        new("Bikes and buses", "%", 0, 0.8,
            [new("Bike access", Teal, BikeAccessShare, "0.#%", BikeYear),
             new("Bus / street speed", Blue, BusSpeedFactor, "0.#%")], [BikeYear, 1900, 1930, 1935, 1950, 1955]),
        new("Pollution and noise", "×", 0, 2,
            [new("Industrial pollution", Coral, IndustrialPollutionMultiplier, "0.00'×'"),
             new("Highway exhaust", Teal, HighwayExhaustMultiplier, "0.00'×'"),
             new("Highway total", Blue, HighwayNuisanceMultiplier, "0.00'×'")], [1960, 1972, 1995, 2000, 2020, 2050]),
        new("Travel speeds", "km/h", 0, 120,
            [new("Surface streets", Teal, SurfaceSpeedKmh, "0' km/h'"),
             new("Boulevards", Gold, ArterialSpeedKmh, "0' km/h'"),
             new("Commuter rail", Blue, CommuterRailSpeedKmh, "0' km/h'"),
             new("Highway", Coral, HighwaySpeedKmh, "0' km/h'", CarYear)], [1895, CarYear, 1930, 1960, 2020, 2050]),
        new("Employment shares", "%", 0, 0.6,
            [new("Industry", Coral, IndustrialShare, "0.0%"),
             new("Retail", Teal, RetailShare, "0.0%"),
             new("Office", Blue, OfficeShare, "0.0%")], [2020]),
        new("Household density", "/room", 0.6, 1.4,
            [new("People per room", Teal, BasePeoplePerRoom, "0.00")], [1920, 1970, 2020])
    ];
}
