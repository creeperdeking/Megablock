namespace Megablock;

public readonly record struct TemplateStats(
    double FloorAreaM2,
    double PopulationCapacity,
    double Jobs,
    double RoadCapacityPerHour,
    double OfficeJobs = 0,
    double CommercialJobs = 0,
    double IndustrialJobs = 0,
    double ServicesJobs = 0,
    double CommercialFloorM2 = 0,
    double? Dwellings = null)
{
    public static TemplateStats Zero => new(0, 0, 0, 0);

    public static TemplateStats operator +(TemplateStats a, TemplateStats b) => new(
        a.FloorAreaM2 + b.FloorAreaM2,
        a.PopulationCapacity + b.PopulationCapacity,
        a.Jobs + b.Jobs,
        a.RoadCapacityPerHour + b.RoadCapacityPerHour,
        a.OfficeJobs + b.OfficeJobs,
        a.CommercialJobs + b.CommercialJobs,
        a.IndustrialJobs + b.IndustrialJobs,
        a.ServicesJobs + b.ServicesJobs,
        a.CommercialFloorM2 + b.CommercialFloorM2,
        (a.PopulationCapacity == 0 ? 0 : a.Dwellings) + (b.PopulationCapacity == 0 ? 0 : b.Dwellings));
}
