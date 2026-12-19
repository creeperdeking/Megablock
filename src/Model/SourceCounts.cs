namespace Megablock;

/// <summary>Imported observations tied to a location. Sector counts retain the source classification.</summary>
public sealed record SourceCounts(double Residents, double Homes, double Jobs,
    double Office, double Commercial, double Industrial, double Services, double Rooms = 0, double HomeAge = 15);
