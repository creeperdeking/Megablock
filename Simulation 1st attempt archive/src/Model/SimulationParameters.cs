using static Megablock.ParameterKind;

namespace Megablock;

// The single source of versioned turn assumptions. Keep derived quantities
// beside their equations. Change the version when simulation semantics change.
// Units, evidence classes and calibration notes are in docs/simulation.
internal static class SimulationParameters
{
    internal const string Version = "1.9.0";

    internal static class Convergence
    {
        [Parameter(Numerical, "fraction", "Maximum share of hires above the daily budget after repricing")]
        internal const double OverBudgetShare = .01;
        [Parameter(Numerical, "s", "Exclusive upper bound on mean combined absolute leg error")]
        internal const double PredictionError = 120;
    }

    internal static class Traffic
    {
        [Parameter(Default, "%", "Workforce participation before age and local limits")]
        internal const double EmployedResidentPercent = 50;
        [Parameter(Default, "%", "Employed workers travelling on a weekday")]
        internal const double WorkplaceAttendancePercent = 80;
        [Parameter(Default, "%", "Visits per resident per weekday")]
        internal const double ShoppingVisitsPercent = 30;
        [Parameter(Default, "%", "Commuters travelling by car")]
        internal const double WorkCarModePercent = 80;
        [Parameter(Default, "%", "Shoppers travelling by car")]
        internal const double ShoppingCarModePercent = 70;
        [Parameter(Default, "people/car", "Work vehicle conversion")]
        internal const double WorkOccupantsPerVehicle = 1.2;
        [Parameter(Default, "people/car", "Shopping vehicle conversion")]
        internal const double ShoppingOccupantsPerVehicle = 1.5;
        [Parameter(Default, "s", "Work attractiveness decay and fallback")]
        internal const double TauWorkSeconds = 1200;
        [Parameter(Default, "s", "Shopping attractiveness decay and fallback")]
        internal const double TauShopSeconds = 480;
        [Parameter(Default, "s", "Legacy block access time per end")]
        internal const double AccessSeconds = 45;
        [Parameter(Default, "s", "Legacy travel within one block")]
        internal const double IntrablockSeconds = 120;
        [Parameter(Default, "km/h", "Free boulevard speed and fallback")]
        internal const double BoulevardSpeedKmh = 50;
        [Parameter(Default, "h", "Offset of shopping return curve")]
        internal const int ShoppingReturnDelayHours = 1;
    }

    internal static class Roads
    {
        [Parameter(Rule, "km/h", "Free highway speed")]
        internal const double SpeedKmh = 110;
        [Parameter(Rule, "m", "Minimum exit separation")]
        internal const double MinimumSpacingMeters = 800;
        [Parameter(Default, "lanes/direction", "Highway through lanes before section overrides")]
        internal const int Lanes = 3;
        [Parameter(Estimate, "m", "Ramp length")]
        internal const double RampMeters = 250;
        [Parameter(Estimate, "km/h", "Ramp speed")]
        internal const double RampSpeedKmh = 50;
        [Parameter(Default, "lanes/direction", "Boulevard through lanes before perimeter edits")]
        internal const int ThroughLanes = 2;
        [Parameter(Rule, "lanes", "Boulevard left turn")]
        internal const int LeftTurnLanes = 1;
        [Parameter(Estimate, "vehicles/h/lane", "Capacity before signal time")]
        internal const double SaturationFlowPerLane = 1800;
        [Parameter(Estimate, "s", "Junction changeover")]
        internal const double LostSecondsPerPhase = 4;
        [Parameter(Rule, "s", "Lower signal cycle bound")]
        internal const double MinimumCycleSeconds = 60;
        [Parameter(Rule, "s", "Upper signal cycle bound")]
        internal const double MaximumCycleSeconds = 150;
        [Parameter(Estimate, "s", "Signal timing formula offset")]
        internal const double WebsterStartupSeconds = 5;
        [Parameter(Estimate, "radians", "Pair opposing approaches")]
        internal const double OppositeTolerance = .6;
    }

    internal static class Parking
    {
        [Parameter(Rule, "m", "Curb length per parking space")]
        internal const float StallMeters = 5f;
        [Parameter(Rule, "s", "Internal circulation per end")]
        internal const double CirculationSeconds = 50;
        [Parameter(Estimate, "m/s", "Walking between parking and destination")]
        internal const double WalkingSpeed = 1.4;
        [Parameter(Estimate, "s", "Search at zero occupancy")]
        internal const double SearchMinimum = 15;
        [Parameter(Estimate, "s", "Additional search at full occupancy")]
        internal const double SearchExtra = 165;
        [Parameter(Estimate, "exponent", "Search response to occupancy")]
        internal const double SearchPower = 4;
        [Parameter(Estimate, "m", "Walk at zero occupancy")]
        internal const double WalkMinimum = 25;
        [Parameter(Estimate, "m", "Additional walk at full occupancy")]
        internal const double WalkExtra = 275;
        [Parameter(Estimate, "exponent", "Walking response to occupancy")]
        internal const double WalkPower = 3;
        [Parameter(Estimate, "km/h", "Extra driving for off-block parking")]
        internal const double OverflowSpeed = 30;
    }

    internal static class Population
    {
        [Parameter(Proxy, "fraction", "Male fraction of births in reference projection")]
        internal const double MaleBirthShare = .512;
        [Parameter(Estimate, "year", "Start of economic interpolation")]
        internal const double EraStart = 1860;
        [Parameter(Estimate, "years", "Duration to modern economic parameters")]
        internal const double EraDuration = 160;
        [Parameter(Estimate, "fraction", "Initial separated parent rate")]
        internal const double SeparationBase = .04;
        [Parameter(Estimate, "fraction", "Increase by modern era")]
        internal const double SeparationIncrease = .19;
        [Parameter(Estimate, "children/family", "Early child count")]
        internal const double ChildrenBase = 3.2;
        [Parameter(Estimate, "children/family", "Decline by modern cohort")]
        internal const double ChildrenDecrease = 1.45;
        [Parameter(Estimate, "fraction", "Early partnered adults outside families")]
        internal const double CoupleBase = .68;
        [Parameter(Estimate, "fraction", "Decline by modern cohort")]
        internal const double CoupleDecrease = .24;
        [Parameter(Estimate, "fraction", "Retirees in couples")]
        internal const double RetiredPartnerShare = .55;
        [Parameter(Proxy, "fraction", "Older relatives before host limits")]
        internal const double OlderRelativeShare = .14;
        [Parameter(Proxy, "fraction", "Adults aged 18–24 seeking a family home")]
        internal const double Family18 = .66;
        [Parameter(Proxy, "fraction", "Adults aged 25–29 seeking a family home")]
        internal const double Family25 = .395;
        [Parameter(Proxy, "fraction", "Adults aged 30–34 seeking a family home")]
        internal const double Family30 = .224;
        [Parameter(Proxy, "fraction", "Adults aged 35–64 seeking a parental home")]
        internal const double Family35 = .066;
        [Parameter(Estimate, "fraction", "Remaining single adults joining extended family")]
        internal const double OtherKin = .25;
        [Parameter(Estimate, "fraction", "Working-age family guests sharing a host with another guest")]
        internal const double PairedGuests = .40;
        [Parameter(Estimate, "fraction", "Roommate participants in groups of three")]
        internal const double TripleShare = .30;
        [Parameter(Estimate, "ratio", "Single weight relative to ages 18–24, ages 25–29")]
        internal const double SingleWeight25 = .8;
        [Parameter(Estimate, "ratio", "Single weight relative to ages 18–24, ages 30–34")]
        internal const double SingleWeight30 = .6;
        [Parameter(Estimate, "ratio", "Single weight relative to ages 18–24, ages 35–64")]
        internal const double SingleWeight35 = .3;
        [Parameter(Estimate, "fraction", "Roommate candidates aged 18–24")]
        internal const double Roommates18 = .70;
        [Parameter(Estimate, "fraction", "Roommate candidates aged 25–29")]
        internal const double Roommates25 = .60;
        [Parameter(Estimate, "fraction", "Roommate candidates aged 30–34")]
        internal const double Roommates30 = .45;
        [Parameter(Estimate, "fraction", "Roommate candidates aged 35–64")]
        internal const double Roommates35 = .22;
    }

    internal static class Labour
    {
        [Parameter(Numerical, "offers", "Gravity sample target per home and skill before reopening remaining vacancies")]
        internal const int ContractTarget = 64;
        [Parameter(Numerical, "districts", "Target workplace districts for pooled completion bids")]
        internal const int DistrictTarget = 1500;
        [Parameter(Numerical, "s", "Maximum daily commute spread within a pooled bid")]
        internal const int BidSpreadSeconds = 300;
        [Parameter(Numerical, "s", "Full route and hiring response up to this directional delay error")]
        internal const double FullResponseSeconds = 60;
        [Parameter(Numerical, "fraction", "Minimum response to a shared delay shock")]
        internal const double MinimumResponse = .005;
        [Parameter(Rule, "share", "Lower end of uniform reservation pay up to the local skill wage")]
        internal const double ReservationFloor = .85;
    }

    internal static class Employment
    {
        [Parameter(Rule, "s", "Inclusive expected work round trip per day")]
        internal const double Budget = 5400;
        [Parameter(Estimate, "wages", "Base pay by required skill")]
        internal static readonly Levels Pay = new(.65,.8,1,1.35,1.9);
        [Parameter(Estimate, "weights", "Early worker skills")]
        internal static readonly Levels WorkerEarly = new(48,32,14,5,1);
        [Parameter(Estimate, "weights", "Modern worker skills")]
        internal static readonly Levels WorkerLate = new(8,19,37,26,10);
        [Parameter(Estimate, "weights", "Early office requirements")]
        internal static readonly Levels OfficeEarly = new(12,30,36,17,5);
        [Parameter(Estimate, "weights", "Modern office requirements")]
        internal static readonly Levels OfficeLate = new(2,9,29,42,18);
        [Parameter(Estimate, "weights", "Early retail requirements")]
        internal static readonly Levels RetailEarly = new(58,30,10,2,0);
        [Parameter(Estimate, "weights", "Modern retail requirements")]
        internal static readonly Levels RetailLate = new(27,39,25,8,1);
        [Parameter(Estimate, "weights", "Early industry requirements")]
        internal static readonly Levels IndustryEarly = new(56,29,11,3,1);
        [Parameter(Estimate, "weights", "Modern industry requirements")]
        internal static readonly Levels IndustryLate = new(12,32,36,16,4);
        [Parameter(Estimate, "weights", "Early service requirements")]
        internal static readonly Levels ServicesEarly = new(40,26,20,10,4);
        [Parameter(Estimate, "weights", "Modern service requirements")]
        internal static readonly Levels ServicesLate = new(13,20,30,25,12);
        [Parameter(Estimate, "weights", "Early miscellaneous requirements")]
        internal static readonly Levels OtherEarly = new(50,30,14,5,1);
        [Parameter(Estimate, "weights", "Modern miscellaneous requirements")]
        internal static readonly Levels OtherLate = new(12,24,34,22,8);
    }

    internal static class Markets
    {
        [Parameter(Estimate, "s", "Wage premium conversion for job ranking")]
        internal const double PaySeconds = 28800;
        [Parameter(Estimate, "s", "Shopping price conversion")]
        internal const double BasketSeconds = 14400;
        [Parameter(Estimate, "fraction", "Maximum basket price deviation")]
        internal const double BasketSpread = .03;
        [Parameter(Estimate, "s", "Mean one-way meeting half-life")]
        internal const double OfficeHalfLife = 600;
        [Parameter(Estimate, "s", "Mean one-way retail spillover half-life")]
        internal const double DistrictHalfLife = 300;
        [Parameter(Estimate, "staff", "Office concentration scale")]
        internal const double OfficeScale = 10000;
        [Parameter(Estimate, "visits/day", "Retail concentration scale")]
        internal const double RetailScale = 10000;
        [Parameter(Estimate, "exponent", "Office output response")]
        internal const double ProductivityElasticity = .083;
        [Parameter(Estimate, "exponent", "Office pay response")]
        internal const double WageElasticity = .04;
        [Parameter(Estimate, "exponent", "Retail variety response")]
        internal const double VarietyElasticity = .25;
        [Parameter(Rule, "visits/day", "Staffed retail capacity")]
        internal const double VisitsPerEmployee = 2;
        [Parameter(Rule, "visits/day", "Sales support per active retail position")]
        internal const double SustainableVisits = 1.5;
        [Parameter(Legacy, "visits/day", "Fixed comparison capacity")]
        internal const double LegacyVisits = 20;
        [Parameter(Estimate, "visits/day/m²", "Retail floor limit")]
        internal const double VisitsPerSquareMetre = .5;
    }

    internal static class Households
    {
        [Parameter(Estimate, "wages", "Nonlabour income by worker skill")]
        internal static readonly Levels CapitalPerWorker = new(.005,.01,.025,.08,.42);
        [Parameter(Estimate, "wages", "Initial pension")]
        internal const double PensionBase = .04;
        [Parameter(Estimate, "wages", "Increase in pension by modern era")]
        internal const double PensionIncrease = .42;
        [Parameter(Estimate, "wages", "Non-pension income per retiree")]
        internal const double RetiredCapital = .12;
        [Parameter(Estimate, "wages", "Initial income support")]
        internal const double SupportBase = .02;
        [Parameter(Estimate, "wages", "Increase in support by modern era")]
        internal const double SupportIncrease = .1;
        [Parameter(Estimate, "fraction", "Current income in permanent income update")]
        internal const double CurrentWeight = .4;
        [Parameter(Estimate, "wages", "Essential goods per person at reference prices")]
        internal const double BasicGoods = .15;
        [Parameter(Estimate, "wages", "Commute cost per attended job")]
        internal const double DailyTravel = .05;
        [Parameter(Estimate, "fraction", "Permanent income ceiling before housing equity")]
        internal const double HousingShare = .30;
        [Parameter(Proxy, "fraction", "LA-inspired owner share among retiree households")]
        internal const double OwnerShare = .58;
        [Parameter(Estimate, "wages", "Portable housing allowance per owner household")]
        internal const double OwnerCredit = .18;
        [Parameter(Estimate, "wages", "Equivalised income reference")]
        internal const double Reference = .8;
        [Parameter(Rule, "s", "Inclusive shopping round trip for retirees")]
        internal const double RetailBudgetSeconds = 1800;
        [Parameter(Estimate, "s", "Round-trip band for proximity to previous home")]
        internal const double NeighbourhoodSeconds = 600;
        [Parameter(Estimate, "s", "First-pass relocation radius in round-trip time")]
        internal const double NearbySeconds = 1200;
    }

    internal static class Housing
    {
        [Parameter(Rule, "m²", "Upper boundary of compact dwellings")]
        internal const double CompactBelow = 50;
        [Parameter(Rule, "m²", "Lower boundary of family dwellings")]
        internal const double FamilyFrom = 80;
        [Parameter(Rule, "m²", "Minimum living area after subdivision")]
        internal const double SplitMinimum = 30;
        [Parameter(Estimate, "m²", "Compact area fallback")]
        internal const double CompactArea = 40;
        [Parameter(Estimate, "m²", "Reference area and standard fallback")]
        internal const double StandardM2 = 65;
        [Parameter(Estimate, "m²", "Family area fallback")]
        internal const double FamilyArea = 100;
        [Parameter(Rule, "fraction", "Value of commuting time relative to wages")]
        internal const double TimeShare = .35;
        [Parameter(Rule, "s", "Convert daily pay to time value")]
        internal const double WorkdaySeconds = 28800;
        [Parameter(Rule, "months", "Spread one month of destination rent over a turn")]
        internal const double MovingMonths = 24;
        [Parameter(Estimate, "fraction", "Relative value of additional living space")]
        internal const double SpaceWeight = .8;
        [Parameter(Estimate, "fraction", "Fitted households responding to an improvement")]
        internal const double MoveResistance = .15;
        [Parameter(Estimate, "fraction", "Bound on sharing adjustment around age rates")]
        internal const double MaxChange = .5;
        [Parameter(Estimate, "fraction", "Step toward target sharing rate")]
        internal const double SharingAdjustment = .5;
        [Parameter(Estimate, "fraction", "Extra sharing response near the solo rent limit")]
        internal const double SharingSensitivity = 1;
        [Parameter(Estimate, "fraction", "Rent adjustment per commit")]
        internal const double Adjustment = .35;
        [Parameter(Estimate, "fraction", "Marginal slice of supply used in rent target")]
        internal const double MarginalShare = .20;
        [Parameter(Estimate, "wages", "Compact rent floor")]
        internal const double CompactReserve = .08;
        [Parameter(Estimate, "wages", "Standard rent floor")]
        internal const double StandardReserve = .12;
        [Parameter(Estimate, "wages", "Family rent floor")]
        internal const double FamilyReserve = .16;
        [Parameter(Estimate, "fraction", "Maximum weight of outside bids")]
        internal const double ComparableWeight = .65;
        [Parameter(Estimate, "wages", "Work opportunity dispersion")]
        internal const double Dispersion = .045;
        [Parameter(Estimate, "wages", "Maximum local shopping premium per daily visit")]
        internal const double ShoppingBenefit = .12;
        [Parameter(Estimate, "positions", "Workplace accessibility scale")]
        internal const double JobScale = 1000;
        [Parameter(Estimate, "visits/day", "Shopping accessibility scale")]
        internal const double ShopScale = 1000;
        [Parameter(Estimate, "fraction", "Citywide mean housing limit used in anchor")]
        internal const double AnchorShare = .8;
    }

    internal static class Development
    {
        [Parameter(Estimate, "fraction", "Zoning release per turn")]
        internal const double BuildRate = .20;
        [Parameter(Estimate, "fraction", "Resident move allowance per turn")]
        internal const double MoveRate = .10;
        [Parameter(Estimate, "fraction", "Outside worker allowance per turn")]
        internal const double EntryRate = .04;
        [Parameter(Estimate, "workers", "Minimum size of entry allowance")]
        internal const double MinimumEntrants = 100;
        [Parameter(Estimate, "fraction", "Turnover allowance and rent pressure scale")]
        internal const double NormalVacancy = .10;
    }

    internal static class Businesses
    {
        [Parameter(Estimate, "wages", "Reference daily job space rent")]
        internal const double ReferenceAsk = .15;
        [Parameter(Estimate, "wages", "Reference payroll per retail worker")]
        internal const double ReferenceRetailPay = .85;
        [Parameter(Estimate, "multiplier", "Base office output relative to payroll")]
        internal const double OfficeOutput = 1.09;
        [Parameter(Estimate, "workers", "Rent pressure from accessible labour")]
        internal const double LabourScale = 100000;
        [Parameter(Estimate, "staff", "Rent pressure from nearby offices")]
        internal const double OfficeScale = 40000;
        [Parameter(Estimate, "visits/day", "Rent pressure from accessible customers")]
        internal const double CustomerScale = 20000;
        [Parameter(Rule, "fraction", "Withdrawal cap for repeated operating losses")]
        internal const double LossCutRate = .5;
    }

    internal static class Solver
    {
        [Parameter(Numerical, "min", "Service interval")]
        internal const int Minutes = 10;
        [Parameter(Numerical, "options", "Development shortlist and bounded retries")]
        internal const int Candidates = 8;
        [Parameter(Numerical, "rounds", "Fixed-route comparison")]
        internal const int FixedRounds = 3;
        [Parameter(Numerical, "rounds", "Adaptive and reservation methods")]
        internal const int NetworkRounds = 5;
        [Parameter(Numerical, "waves", "Reservation passes")]
        internal const int Waves = 3;
        [Parameter(Numerical, "rounds", "Fixed-route fractional comparison")]
        internal const int FractionalRounds = 14;
        [Parameter(Numerical, "rounds", "Fractional adaptive spillback")]
        internal const int SpillbackLimit = 30;
        [Parameter(Numerical, "passes", "Delay estimation limit")]
        internal const int Sweeps = 192;
        [Parameter(Numerical, "passes", "Spillback estimation limit")]
        internal const int MaxSweeps = 384;
        [Parameter(Numerical, "passes", "Capacity allocation limit")]
        internal const int IterationLimit = 48;
        [Parameter(Numerical, "flow units", "Capacity allocation tolerance")]
        internal const double Tolerance = 1e-4;
        [Parameter(Numerical, "s", "Route tie tolerance")]
        internal const double TieSeconds = 1e-4;
        [Parameter(Numerical, "s", "Optional hiring penalty limit")]
        internal const double PriceCeiling = 1800;
        [Parameter(Numerical, "s", "Optional hiring penalty gain")]
        internal const double PriceGain = 1200;
        [Parameter(Numerical, "fraction", "Adaptive travel update")]
        internal const double NetworkWeight = .25;
        [Parameter(Numerical, "fraction", "Reserved travel update after initial forecast")]
        internal const double ReservedWeight = .65;
        [Parameter(Numerical, "fraction", "First fixed fractional update")]
        internal const double InitialWeight = .25;
        [Parameter(Numerical, "fraction", "Unstable fixed fractional update")]
        internal const double SlowWeight = .125;
        [Parameter(Numerical, "fraction", "Stable fractional or ordinary fixed update")]
        internal const double OrdinaryWeight = .5;
        [Parameter(Numerical, "rounds", "Observations for macro stability")]
        internal const int Window = 5;
        [Parameter(Numerical, "fraction", "Relative city employment spread")]
        internal const double EmploymentSpread = .01;
        [Parameter(Numerical, "s", "Mean commute spread")]
        internal const double MeanSpread = 120;
        [Parameter(Numerical, "s", "P90 commute spread")]
        internal const double TailSpread = 180;
        [Parameter(Numerical, "fraction", "Change in share strictly below budget")]
        internal const double CoverageSpread = .02;
        [Parameter(Numerical, "fraction", "Minimum stable workers and dwellings")]
        internal const double StableShare = .95;
        [Parameter(Numerical, "fraction", "Relative delay spread")]
        internal const double DelaySpread = .05;
        [Parameter(Numerical, "fraction", "Local employment rate spread")]
        internal const double LocalEmployment = .03;
        [Parameter(Numerical, "fraction", "Relative local land value spread")]
        internal const double LocalValue = .05;
        [Parameter(Numerical, "units", "Maximum residual in the relevant flow units")]
        internal const double FlowResidual = .01;
        [Parameter(Numerical, "fraction", "Maximum assignment or route change in comparison methods")]
        internal const double ShareResidual = .01;
        [Parameter(Numerical, "s", "Price and time consistency threshold")]
        internal const double CostResidual = 30;
        [Parameter(Numerical, "vehicles", "Analytical service tolerance")]
        internal const double ServiceResidual = 1e-7;
    }

    internal static class Review
    {
        [Parameter(Diagnostic, "people/home", "Lower occupancy review bound")]
        internal const double MinimumHousehold = 2.5;
        [Parameter(Diagnostic, "people/home", "Upper occupancy review bound")]
        internal const double MaximumHousehold = 3.5;
        [Parameter(Diagnostic, "s", "Lower mean round-trip review bound")]
        internal const double MinimumCommute = 2400;
        [Parameter(Diagnostic, "s", "Upper mean round-trip review bound")]
        internal const double MaximumCommute = 4500;
        [Parameter(Diagnostic, "fraction", "Review coverage strictly below work budget")]
        internal const double BelowBudgetShare = .9;
    }
}
