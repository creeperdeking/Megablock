namespace Megablock;

// Road design defaults.
internal static class EditorDefaults
{
    internal static class Roads
    {
        internal const double BoulevardSpeedKmh = 50;
        internal const double SpeedKmh = 110;
        internal const double MinimumSpacingMeters = 800;
        internal const int Lanes = 3;
        internal const double RampMeters = 250;
        internal const double RampSpeedKmh = 50;
        internal const int ThroughLanes = 2;
        // The LA infrastructure tools compare widths with the saved ramp ratings.
        internal const double NominalVehiclesPerLaneHour = 1800;
    }

    internal static class Parking
    {
        internal const float StallMeters = 5f;
    }
}
