using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Megablock;

/// <summary>
/// Half-open rate piece [Start, End), in seconds and vehicles per second.
/// A missing value is not a zero. Callers that lack a measurement omit the key.
/// </summary>
public readonly record struct RateInterval(double Start, double End, double Rate);

public enum StudyClaim
{
    DiagnosticOnly,
    ConditionalFreeFlow,
    ExogenousLegs,
    CompleteDayVirtual,
    CompleteDayPhysical,
}

public static class StudyHash
{
    public static string Numeric(IEnumerable<KeyValuePair<string, double?>> values)
    {
        var lines = values
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key + "=" + Format(pair.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    public static string Format(double? value) =>
        value is double number && double.IsFinite(number)
            ? number.ToString("G17", CultureInfo.InvariantCulture)
            : "NOT_MEASURED";
}

public static class RateSegments
{
    public static RateInterval[] Normalize(IEnumerable<RateInterval> raw)
    {
        var events = new List<(double Time, int Order, double Delta)>();
        var order = 0;
        foreach (var piece in raw)
        {
            if (!double.IsFinite(piece.Start) || !double.IsFinite(piece.End) || !double.IsFinite(piece.Rate))
                throw new ArgumentException("A rate interval must be finite.");
            if (!(piece.End > piece.Start) || piece.Rate == 0d)
                continue;
            events.Add((piece.Start, order++, piece.Rate));
            events.Add((piece.End, order++, -piece.Rate));
        }

        if (events.Count == 0)
            return Array.Empty<RateInterval>();
        events.Sort(static (left, right) =>
        {
            var compare = left.Time.CompareTo(right.Time);
            return compare != 0 ? compare : left.Order.CompareTo(right.Order);
        });

        var built = new List<RateInterval>();
        var rate = 0d;
        var cursor = events[0].Time;
        var index = 0;
        while (index < events.Count)
        {
            var time = events[index].Time;
            if (time > cursor && rate != 0d)
                built.Add(new RateInterval(cursor, time, rate));
            while (index < events.Count && events[index].Time == time)
                rate += events[index++].Delta;
            cursor = time;
        }

        return Merge(built);
    }

    public static RateInterval[] Shift(IReadOnlyList<RateInterval> source, double delay)
    {
        if (!double.IsFinite(delay) || delay < 0d)
            throw new ArgumentException("A travel offset must be a nonnegative finite delay.");
        if (source.Count == 0)
            return Array.Empty<RateInterval>();
        var shifted = new RateInterval[source.Count];
        for (var index = 0; index < source.Count; index++)
        {
            var piece = source[index];
            shifted[index] = new RateInterval(piece.Start + delay, piece.End + delay, piece.Rate);
        }

        return shifted;
    }

    public static RateInterval[] Scale(IReadOnlyList<RateInterval> source, double factor)
    {
        if (source.Count == 0 || factor == 0d)
            return Array.Empty<RateInterval>();
        var scaled = new RateInterval[source.Count];
        for (var index = 0; index < source.Count; index++)
        {
            var piece = source[index];
            scaled[index] = new RateInterval(piece.Start, piece.End, piece.Rate * factor);
        }

        return Normalize(scaled);
    }

    public static RateInterval[] Sum(params IReadOnlyList<RateInterval>[] parts)
    {
        var combined = new List<RateInterval>();
        foreach (var part in parts)
        {
            if (part == null)
                continue;
            foreach (var piece in part)
                combined.Add(piece);
        }

        return Normalize(combined);
    }

    public static RateInterval[] Subtract(IReadOnlyList<RateInterval> total, IReadOnlyList<RateInterval> taken) =>
        Sum(total, Scale(taken, -1d));

    public static double Cumulative(IReadOnlyList<RateInterval> source, double time)
    {
        var total = 0d;
        foreach (var piece in source)
        {
            if (time <= piece.Start)
                continue;
            var until = Math.Min(time, piece.End);
            if (until > piece.Start)
                total += piece.Rate * (until - piece.Start);
        }

        return total;
    }

    public static double Integral(IReadOnlyList<RateInterval> source, double start, double end) =>
        Cumulative(source, end) - Cumulative(source, start);

    public static double RateAt(IReadOnlyList<RateInterval> source, double time)
    {
        foreach (var piece in source)
        {
            if (time >= piece.Start && time < piece.End)
                return piece.Rate;
        }

        return 0d;
    }

    public static (double Exposure, double EndStock) Transit(
        IReadOnlyList<RateInterval> entry, IReadOnlyList<RateInterval> exit, double horizon)
    {
        var times = new SortedSet<double> { 0d, horizon };
        Collect(entry, times, horizon);
        Collect(exit, times, horizon);
        var knots = times.ToArray();
        var stock = 0d;
        var area = 0d;
        for (var index = 0; index < knots.Length - 1; index++)
        {
            var start = knots[index];
            var span = knots[index + 1] - start;
            var next = stock + (RateAt(entry, start) - RateAt(exit, start)) * span;
            area += (stock + next) * span / 2d;
            stock = next;
        }

        return (area, stock);
    }

    private static void Collect(IReadOnlyList<RateInterval> source, SortedSet<double> times, double horizon)
    {
        foreach (var piece in source)
        {
            if (piece.Start > 0d && piece.Start < horizon)
                times.Add(piece.Start);
            if (piece.End > 0d && piece.End < horizon)
                times.Add(piece.End);
        }
    }

    private static RateInterval[] Merge(List<RateInterval> raw)
    {
        var merged = new List<RateInterval>(raw.Count);
        foreach (var piece in raw)
        {
            if (!(piece.End > piece.Start) || Math.Abs(piece.Rate) <= 1e-15)
                continue;
            if (merged.Count > 0)
            {
                var previous = merged[^1];
                var scale = Math.Max(1d, Math.Abs(piece.Rate));
                if (Math.Abs(previous.End - piece.Start) <= 1e-9 && Math.Abs(previous.Rate - piece.Rate) <= 1e-12 * scale)
                {
                    merged[^1] = previous with { End = piece.End };
                    continue;
                }
            }

            merged.Add(piece);
        }

        return merged.ToArray();
    }
}

/// <summary>
/// Independent point queue. This is a diagnostic of one resource. It does not load a journey
/// and its served volume is not an end-to-end arrival.
/// </summary>
public static class PointQueueLaw
{
    public readonly record struct Step(double EndQueue, double Served, double Area, double ClearSeconds);

    public sealed class Trace
    {
        public double Area { get; init; }
        public double Peak { get; init; }
        public double EndQueue { get; init; }
        public double Served { get; init; }
        public double Excess { get; init; }
        public double OverloadedSeconds { get; init; }
        public double PeakRatio { get; init; }
        public string Band { get; init; } = "";
        public RateInterval[] Discharge { get; init; } = Array.Empty<RateInterval>();
    }

    public static Step Advance(double queue, double lambda, double mu, double duration)
    {
        if (!double.IsFinite(queue) || !double.IsFinite(lambda) || !double.IsFinite(mu) || !double.IsFinite(duration)
            || queue < 0d || lambda < 0d || mu < 0d || duration < 0d)
            throw new ArgumentException("Queue state, rates and duration must be finite and nonnegative.");
        var end = Math.Max(0d, queue + (lambda - mu) * duration);
        var served = queue + lambda * duration - end;
        var clear = double.PositiveInfinity;
        double area;
        if (lambda < mu && queue > 0d)
        {
            clear = queue / (mu - lambda);
            area = clear < duration ? queue * clear / 2d : (queue + end) * duration / 2d;
            if (clear > duration)
                clear = double.PositiveInfinity;
        }
        else
        {
            area = (queue + end) * duration / 2d;
        }

        return new Step(end, served, area, clear);
    }

    public static Trace Integrate(
        IReadOnlyList<RateInterval> demand, IReadOnlyList<RateInterval> service, double horizon, double queue = 0d)
    {
        if (!(horizon > 0d))
            throw new ArgumentException("The horizon must be positive.");
        var times = Breaks(demand, service, horizon);
        var discharge = new List<RateInterval>();
        var area = 0d;
        var served = 0d;
        var excess = 0d;
        var overloaded = 0d;
        var peak = queue;
        var peakRatio = 0d;
        var band = "IDLE";
        for (var index = 0; index < times.Count - 1; index++)
        {
            var start = times[index];
            var span = times[index + 1] - start;
            var lambda = RateSegments.RateAt(demand, start);
            var mu = RateSegments.RateAt(service, start);
            var step = Advance(queue, lambda, mu, span);
            Emit(discharge, start, span, queue, lambda, mu, step);
            area += step.Area;
            served += step.Served;
            peak = Math.Max(peak, Math.Max(queue, step.EndQueue));
            if (mu <= 0d && lambda > 0d)
            {
                excess += lambda * span;
                overloaded += span;
                band = "NO_SERVICE_WITH_DEMAND";
                peakRatio = double.PositiveInfinity;
            }
            else if (mu > 0d && lambda > 0d)
            {
                var ratio = lambda / mu;
                if (ratio > peakRatio)
                    peakRatio = ratio;
                if (lambda > mu)
                {
                    excess += (lambda - mu) * span;
                    overloaded += span;
                }

                band = Worse(band, Band(lambda * span, mu * span));
            }
            else if (lambda <= 0d && mu <= 0d && band == "IDLE")
            {
                band = "IDLE";
            }

            queue = step.EndQueue;
        }

        if (peak > 0d && band == "IDLE")
            band = "VULNERABLE";
        return new Trace
        {
            Area = area,
            Peak = peak,
            EndQueue = queue,
            Served = served,
            Excess = excess,
            OverloadedSeconds = overloaded,
            PeakRatio = peakRatio,
            Band = band,
            Discharge = RateSegments.Normalize(discharge),
        };
    }

    public static string Band(double volume, double service)
    {
        if (volume <= 0d && service <= 0d)
            return "IDLE";
        if (service <= 0d && volume > 0d)
            return "NO_SERVICE_WITH_DEMAND";
        var ratio = volume / service;
        if (ratio < 0.6d)
            return "LOW";
        if (ratio < 0.85d)
            return "MODERATE";
        if (ratio <= 1d)
            return "VULNERABLE";
        return "OVERLOADED";
    }

    public static string Spill(double queue, double moving, double storage)
    {
        if (!double.IsFinite(storage))
            return "STORAGE_NOT_COMPARED";
        if (queue > storage)
            return "STORAGE_UNREPRESENTED";
        if (queue + moving >= 0.8d * storage)
            return "SPILLBACK_RISK";
        return "WITHIN_STORAGE_SCREEN";
    }

    private static void Emit(
        List<RateInterval> discharge, double start, double span, double queue, double lambda, double mu, Step step)
    {
        if (!(span > 0d))
            return;
        if (mu <= 0d)
            return;
        if (queue > 0d && lambda < mu && step.ClearSeconds < span)
        {
            discharge.Add(new RateInterval(start, start + step.ClearSeconds, mu));
            discharge.Add(new RateInterval(start + step.ClearSeconds, start + span, lambda));
            return;
        }

        var rate = queue > 0d || lambda > mu ? mu : lambda;
        if (rate > 0d)
            discharge.Add(new RateInterval(start, start + span, rate));
    }

    private static List<double> Breaks(
        IReadOnlyList<RateInterval> demand, IReadOnlyList<RateInterval> service, double horizon)
    {
        var times = new SortedSet<double> { 0d, horizon };
        foreach (var piece in demand.Concat(service))
        {
            if (piece.Start > 0d && piece.Start < horizon)
                times.Add(piece.Start);
            if (piece.End > 0d && piece.End < horizon)
                times.Add(piece.End);
        }

        return times.ToList();
    }

    private static string Worse(string current, string next)
    {
        int Rank(string band) => band switch
        {
            "NO_SERVICE_WITH_DEMAND" => 5,
            "OVERLOADED" => 4,
            "VULNERABLE" => 3,
            "MODERATE" => 2,
            "LOW" => 1,
            _ => 0,
        };
        return Rank(next) > Rank(current) ? next : current;
    }
}

public readonly record struct BprScore(bool Defined, bool Closed, double Ratio, double ExtraSeconds, double VehicleSeconds);

public static class AnalyticalDelay
{
    public static BprScore Bpr(double freeFlowSeconds, double capacityPerSecond, double demandPerSecond, double duration)
    {
        if (!double.IsFinite(freeFlowSeconds) || freeFlowSeconds <= 0d || !double.IsFinite(duration) || duration < 0d
            || !double.IsFinite(demandPerSecond) || demandPerSecond < 0d || !double.IsFinite(capacityPerSecond))
            throw new ArgumentException("BPR inputs must be finite, with positive free-flow time.");
        if (!(capacityPerSecond > 0d))
            return new BprScore(false, demandPerSecond > 0d, double.PositiveInfinity, double.NaN, double.NaN);
        var estimate = VolumeDelay.Estimate(1d, freeFlowSeconds, capacityPerSecond * 3600d, demandPerSecond * 3600d);
        if (!estimate.Available)
            return new BprScore(false, false, double.NaN, double.NaN, double.NaN);
        return new BprScore(true, false, estimate.Ratio, estimate.ExtraDelaySeconds,
            demandPerSecond * duration * estimate.ExtraDelaySeconds);
    }

    /// <summary>
    /// Uniform-arrival signal delay for an undersaturated approach. Not a component of the LTM,
    /// and not added on top of BPR or a residual queue.
    /// </summary>
    public static double? UniformSignalDelay(double cycleSeconds, double greenFraction, double saturation)
    {
        if (!double.IsFinite(cycleSeconds) || !double.IsFinite(greenFraction) || !double.IsFinite(saturation))
            return null;
        if (cycleSeconds <= 0d || greenFraction <= 0d || greenFraction > 1d || saturation < 0d || saturation > 1d)
            return null;
        if (greenFraction >= 1d - 1e-15)
            return 0d;
        var denominator = 1d - saturation * greenFraction;
        if (denominator <= 0d)
            return null;
        return cycleSeconds * (1d - greenFraction) * (1d - greenFraction) / (2d * denominator);
    }
}

public sealed class SerialStage
{
    public string Id { get; init; } = "";
    public RateInterval[] Demand { get; init; } = Array.Empty<RateInterval>();
    public RateInterval[] Service { get; init; } = Array.Empty<RateInterval>();
    public RateInterval[] Side { get; init; } = Array.Empty<RateInterval>();
    public double Storage { get; init; } = double.PositiveInfinity;
    public double Moving { get; init; }
}

public sealed class SerialReport
{
    public string[] Id { get; init; } = Array.Empty<string>();
    public double[] IndependentArea { get; init; } = Array.Empty<double>();
    public double[] MeteredArea { get; init; } = Array.Empty<double>();
    public double[] IndependentPeak { get; init; } = Array.Empty<double>();
    public double[] MeteredPeak { get; init; } = Array.Empty<double>();
    public string[] Label { get; init; } = Array.Empty<string>();
    public string[] Spill { get; init; } = Array.Empty<string>();
    public double RawSum { get; init; }
    public double MeteredSum { get; init; }
    public string Note { get; init; } = "";
}

/// <summary>
/// Independent queues see desired flow. Metered queues see only what the upstream resource can discharge.
/// A positive independent area with a zero metered area is potential pressure, not an active delay.
/// </summary>
public static class SerialScreen
{
    public const string Note =
        "Independent areas are potential pressure on desired flow and must not be summed into a city delay. " +
        "Metered areas follow this declared chain only. Neither figure is a bound on physical delay, and spillback is omitted.";

    public static SerialReport Evaluate(IReadOnlyList<SerialStage> stages, double horizon)
    {
        var count = stages.Count;
        var id = new string[count];
        var independent = new double[count];
        var metered = new double[count];
        var independentPeak = new double[count];
        var meteredPeak = new double[count];
        var label = new string[count];
        var spill = new string[count];
        RateInterval[] discharge = Array.Empty<RateInterval>();
        for (var index = 0; index < count; index++)
        {
            var stage = stages[index];
            var desired = RateSegments.Sum(stage.Demand, stage.Side);
            var alone = PointQueueLaw.Integrate(desired, stage.Service, horizon);
            var inflow = index == 0 ? desired : RateSegments.Sum(discharge, stage.Side);
            var constrained = PointQueueLaw.Integrate(inflow, stage.Service, horizon);
            id[index] = stage.Id;
            independent[index] = alone.Area;
            metered[index] = constrained.Area;
            independentPeak[index] = alone.Peak;
            meteredPeak[index] = constrained.Peak;
            label[index] = alone.Area > 1e-6 && constrained.Area <= 1e-6
                ? "potential pressure, not an active delay"
                : constrained.Area > 1e-6
                    ? "active under capacity-constrained propagation"
                    : "not overloaded";
            spill[index] = PointQueueLaw.Spill(constrained.Peak, stage.Moving, stage.Storage);
            discharge = constrained.Discharge;
        }

        return new SerialReport
        {
            Id = id,
            IndependentArea = independent,
            MeteredArea = metered,
            IndependentPeak = independentPeak,
            MeteredPeak = meteredPeak,
            Label = label,
            Spill = spill,
            RawSum = independent.Sum(),
            MeteredSum = metered.Sum(),
            Note = Note,
        };
    }
}

public readonly record struct BindingSample(
    double Ready,
    double BeforeLocal,
    double AfterLocal,
    double AfterReceiver,
    double ReceiverSpare,
    bool Closed,
    bool StaticOverload,
    double StaticDemand);

/// <summary>
/// Classifies one synthetic denial sample. Denial sums are pressure, not counts of people.
/// A metropolitan trace is a separate measurement and is not implied here.
/// </summary>
public static class BindingClassifier
{
    public static string Classify(in BindingSample sample)
    {
        var localDenial = Math.Max(0d, sample.BeforeLocal - sample.AfterLocal);
        var receiverDenial = Math.Max(0d, sample.AfterLocal - sample.AfterReceiver);
        var material = Math.Max(0.01d, 0.01d * Math.Max(0d, sample.BeforeLocal));
        if (sample.Closed)
            return "CLOSED";
        if (sample.BeforeLocal <= 1e-6 && sample.Ready <= 1e-6)
            return "UNRESOLVED";
        var local = localDenial > material;
        var receiver = receiverDenial > material;
        if (local && (receiver || sample.ReceiverSpare <= material))
            return "MIXED";
        if (local && sample.ReceiverSpare > material)
            return "LOCAL_SERVICE";
        if (receiver)
            return "DOWNSTREAM_RECEIVING";
        if (sample.StaticOverload && sample.Ready + 1e-8 < sample.StaticDemand)
            return "UPSTREAM_STARVED";
        return "UNRESOLVED";
    }
}
