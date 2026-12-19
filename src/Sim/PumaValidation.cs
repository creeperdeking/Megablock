using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace Megablock.Sim;

public sealed record ApiPumaValidation(double RentLogR, double ValLogR, double? CarR, double? CarMae);

internal static class PumaValidation
{
    // Match NuisanceStudy's centroid crosswalk and home-weighted rents. Vehicle observations
    // are a separate optional export. Car MAE is in fractions of households, like CarOwnership.
    internal static ApiPumaValidation? Compute(string dataDir, CitySimulationResult sim, ApiZoneDto[] zones)
    {
        string dir = Path.Combine(dataDir, "..", "tools", "network-bench", "out");
        string PathOf(string name) => Path.Combine(dir, name + ".csv");
        if (!File.Exists(PathOf("zone_pumas")) || !File.Exists(PathOf("block_zones")) ||
            !File.Exists(PathOf("la_puma_truth"))) return null;
        static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var pumas = File.ReadLines(PathOf("zone_pumas")).Skip(1).Select(line => line.Split(',', 3))
            .ToDictionary(c => c[0], c => c[1].Trim());
        var blocks = File.ReadLines(PathOf("block_zones")).Skip(1).Select(line => line.Split(','))
            .ToDictionary(c => (int.Parse(c[0]), int.Parse(c[1])), c => pumas.GetValueOrDefault(c[2]));
        var truth = Rows(PathOf("la_puma_truth")).ToDictionary(c => c[0], c => (Rent: Number(c[4]), Value: Number(c[6])));
        var cars = File.Exists(PathOf("la_puma_veh"))
            ? Rows(PathOf("la_puma_veh")).ToDictionary(c => c[0], c => Number(c[3])) : [];
        string? Puma(ApiZoneDto zone)
        {
            var b = sim.Graph.Blocks[sim.Zones[zone.Id].CentroidBlock];
            return blocks.GetValueOrDefault((b.Bx, b.By));
        }
        var rent = new List<(double, double)>();
        var value = new List<(double, double)>();
        var car = new List<(double, double)>();
        foreach (var group in zones.GroupBy(Puma))
        {
            if (group.Key is not { } code) continue;
            double homes = group.Sum(z => z.Homes);
            if (homes > 0 && truth.TryGetValue(code, out var observed))
            {
                double predicted = Math.Log(Math.Max(1, group.Sum(z => z.Homes * z.Rent) / homes));
                if (observed.Rent > 0) rent.Add((predicted, Math.Log(observed.Rent)));
                if (observed.Value > 0) value.Add((predicted, Math.Log(observed.Value)));
            }
            if (cars.TryGetValue(code, out double share))
                car.Add((group.Sum(z => Math.Max(1, z.Homes) * z.CarOwnership) / group.Sum(z => Math.Max(1, z.Homes)), share));
        }
        if (Correlation(rent) is not double r || Correlation(value) is not double v) return null;
        return new(r, v, Correlation(car), car.Count == 0 ? null : car.Average(pair => Math.Abs(pair.Item1 - pair.Item2)));
    }

    private static double? Correlation(List<(double X, double Y)> pairs)
    {
        if (pairs.Count < 3) return null;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y), xy = 0, xx = 0, yy = 0;
        foreach (var (x, y) in pairs)
        {
            xy += (x - mx) * (y - my);
            xx += (x - mx) * (x - mx);
            yy += (y - my) * (y - my);
        }
        return xx > 0 && yy > 0 ? xy / Math.Sqrt(xx * yy) : null;
    }

    private static IEnumerable<string[]> Rows(string path)
    {
        using var csv = new TextFieldParser(path);
        csv.SetDelimiters(",");
        csv.ReadFields();
        while (!csv.EndOfData) yield return csv.ReadFields()!;
    }
}
