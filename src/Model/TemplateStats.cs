namespace Megablock;

/// <summary>Physical design preview. The city has no buildings or occupants just because a plan exists.</summary>
public readonly record struct TemplateStats(
    double FloorAreaM2,
    double Dwellings,
    double CurbSpaces,
    double UnspecifiedLandM2)
{
    public static TemplateStats operator +(TemplateStats a, TemplateStats b) => new(
        a.FloorAreaM2 + b.FloorAreaM2,
        a.Dwellings + b.Dwellings,
        a.CurbSpaces + b.CurbSpaces,
        a.UnspecifiedLandM2 + b.UnspecifiedLandM2);
}
