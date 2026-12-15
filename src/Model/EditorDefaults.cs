namespace Megablock;

// Road design defaults, existing save fields and the static census shown by the map editor.
internal static class EditorDefaults
{
    internal static class Traffic
    {
        internal const double EmployedResidentPercent = 50;
        internal const double WorkplaceAttendancePercent = 80;
        internal const double ShoppingVisitsPercent = 30;
        internal const double WorkCarModePercent = 80;
        internal const double ShoppingCarModePercent = 70;
        internal const double WorkOccupantsPerVehicle = 1.2;
        internal const double ShoppingOccupantsPerVehicle = 1.5;
        internal const double TauWorkSeconds = 1200;
        internal const double TauShopSeconds = 480;
        internal const double AccessSeconds = 45;
        internal const double IntrablockSeconds = 120;
        internal const double BoulevardSpeedKmh = 50;
        internal const int ShoppingReturnDelayHours = 1;
    }

    internal static class Roads
    {
        internal const double SpeedKmh = 110;
        internal const double MinimumSpacingMeters = 800;
        internal const int Lanes = 3;
        internal const double RampMeters = 250;
        internal const double RampSpeedKmh = 50;
        internal const int ThroughLanes = 2;
        internal const int LeftTurnLanes = 1;
        internal const double SaturationFlowPerLane = 1800;
        internal const double LostSecondsPerPhase = 4;
        internal const double MinimumCycleSeconds = 60;
        internal const double MaximumCycleSeconds = 150;
        internal const double WebsterStartupSeconds = 5;
        internal const double OppositeTolerance = .6;
    }

    internal static class Parking
    {
        internal const float StallMeters = 5f;
    }

    internal static class Population
    {
        internal const double MaleBirthShare = .512;
        internal const double EraStart = 1860;
        internal const double EraDuration = 160;
        internal const double SeparationBase = .04;
        internal const double SeparationIncrease = .19;
        internal const double ChildrenBase = 3.2;
        internal const double ChildrenDecrease = 1.45;
        internal const double CoupleBase = .68;
        internal const double CoupleDecrease = .24;
        internal const double RetiredPartnerShare = .55;
        internal const double OlderRelativeShare = .14;
        internal const double Family18 = .66;
        internal const double Family25 = .395;
        internal const double Family30 = .224;
        internal const double Family35 = .066;
        internal const double OtherKin = .25;
        internal const double PairedGuests = .40;
        internal const double TripleShare = .30;
        internal const double SingleWeight25 = .8;
        internal const double SingleWeight30 = .6;
        internal const double SingleWeight35 = .3;
        internal const double Roommates18 = .70;
        internal const double Roommates25 = .60;
        internal const double Roommates30 = .45;
        internal const double Roommates35 = .22;
    }

    internal static class Employment
    {
        internal static readonly Levels Pay = new(.65,.8,1,1.35,1.9);
        internal static readonly Levels WorkerEarly = new(48,32,14,5,1);
        internal static readonly Levels WorkerLate = new(8,19,37,26,10);
        internal static readonly Levels OfficeEarly = new(12,30,36,17,5);
        internal static readonly Levels OfficeLate = new(2,9,29,42,18);
        internal static readonly Levels RetailEarly = new(58,30,10,2,0);
        internal static readonly Levels RetailLate = new(27,39,25,8,1);
        internal static readonly Levels IndustryEarly = new(56,29,11,3,1);
        internal static readonly Levels IndustryLate = new(12,32,36,16,4);
        internal static readonly Levels ServicesEarly = new(40,26,20,10,4);
        internal static readonly Levels ServicesLate = new(13,20,30,25,12);
        internal static readonly Levels OtherEarly = new(50,30,14,5,1);
        internal static readonly Levels OtherLate = new(12,24,34,22,8);
    }

    internal static class Housing
    {
        internal const double CompactBelow = 50;
        internal const double FamilyFrom = 80;
        internal const double SplitMinimum = 30;
    }
}
