namespace Megablock.Tests;

internal static class TrafficStudy
{
    internal static string ProjectRoot { get; } = FindProjectRoot();
    internal static string Folder
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("MEGABLOCK_RESULTS");
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Path.GetTempPath(), "traffic-" + Environment.ProcessId)
                : Path.GetFullPath(configured, ProjectRoot);
        }
    }
    // Graph-only and historical controls do not run the developing
    // policy. Keep their explicit method flags with the benchmark.
    internal static object Inputs(TrafficSettings traffic) => new
    {
        SimulationParameters.Version,ModelHash=SimulationCatalog.Digest,SimulationCatalog.Values,Traffic=traffic
    };

    private static string FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Megablock.csproj"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not find Megablock.csproj above the test assembly.");
    }
}
