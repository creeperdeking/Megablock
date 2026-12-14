using Xunit;

namespace Megablock.Tests;

public sealed class TrafficBenchmarkAttribute : FactAttribute
{
    public TrafficBenchmarkAttribute(bool historical = false)
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            Skip = "Opt in with MEGABLOCK_BENCH=1";
        else if (historical && Environment.GetEnvironmentVariable("MEGABLOCK_HISTORICAL") != "1")
            Skip = "Historical comparison. Discuss the older method first. See AGENTS.md.";
    }
}
