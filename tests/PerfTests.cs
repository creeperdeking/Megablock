using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace Megablock.Tests;

public sealed class PerfTests(ITestOutputHelper output)
{
    [Fact]
    public void Native_LA_edit_operations_stay_interactive()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "data", "city.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(File.ReadAllText(Path.Combine(dir.FullName, "data", "city.json")), warnings);
        Assert.Empty(warnings);
        Assert.Equal(12726, city.Placements.Count);
        Assert.Empty(city.PerimeterRoads);
        var net = city.Infrastructure;
        // Cleaned LA 2019 has 3,910 surface edges and 5,442 edges overall.
        Assert.True(net.Edges.Count(e => e.Kind == InfrastructureKind.SurfaceRoad) > 3800);
        Assert.True(net.Edges.Count > 5300);

        void Check(string name, double budget, Action action)
        {
            action();
            // The median ignores isolated GC pauses and scheduler interruptions.
            double[] samples = new double[5];
            for (int i = 0; i < samples.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                action();
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(samples);
            output.WriteLine($"{name} median {samples[2]:F3} ms");
            Assert.True(samples[2] < budget, $"{name} took {samples[2]:F3} ms (budget {budget} ms)");
        }

#if DEBUG
        const double captureBudget = 200, offsetBudget = 90;
#else
        const double captureBudget = 60, offsetBudget = 50;
#endif
        Check("HighwayPlan.Capture", captureBudget, () => HighwayPlan.Capture(city, MapParcels.CaptureParcels(city)));
        Check("InfrastructureOffset.PrepareAll", offsetBudget, () => InfrastructureOffset.PrepareAll(net.Links()));
        const int block = EditorConstants.BlockCells;
        int y = 110 * block;
        Check("TryConnect", 25, () =>
        {
            y += block / 2;
            Assert.True(net.TryConnect(InfrastructureKind.Highway, 70 * block, y, 130 * block, y));
        });
    }
}
