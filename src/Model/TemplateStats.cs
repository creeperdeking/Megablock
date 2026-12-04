namespace Megablock;

public readonly record struct TemplateStats(
    double FloorAreaM2,
    double PopulationCapacity,
    double Jobs,
    double RoadCapacityPerHour)
{
    public static TemplateStats Zero => new(0, 0, 0, 0);

    public static TemplateStats operator +(TemplateStats a, TemplateStats b) => new(
        a.FloorAreaM2 + b.FloorAreaM2,
        a.PopulationCapacity + b.PopulationCapacity,
        a.Jobs + b.Jobs,
        a.RoadCapacityPerHour + b.RoadCapacityPerHour);
}
