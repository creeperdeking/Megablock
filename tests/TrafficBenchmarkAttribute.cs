using Xunit;

namespace Megablock.Tests;

public sealed class TrafficBenchmarkAttribute : FactAttribute
{
    public TrafficBenchmarkAttribute()
    {
        if (Environment.GetEnvironmentVariable("MEGABLOCK_BENCH") != "1")
            Skip = "Opt in with MEGABLOCK_BENCH=1";
    }
}
