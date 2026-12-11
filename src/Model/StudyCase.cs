namespace Megablock;

/// <summary>
/// One frozen exogenous study input. Return legs are offered on their own schedule.
/// They are not released from parked stock and they do not pay an activity credit.
/// </summary>
public sealed class StudyCase
{
    public const string ShoppingWrapRule =
        "ShopBack uses ShoppingReturnFraction: the shopping curve shifted by ShoppingReturnDelayHours and wrapped with modulo into the same day. Mass in the steps before that delay is the wrapped portion. It is an exogenous offer, not parked stock.";

    public PhysicalRunInput Input { get; }
    public StudyLegMode Mode { get; }
    public double ReturnRejected { get; }
    public double WrappedShopBack { get; }
    public string Identity { get; }

    private StudyCase(PhysicalRunInput input, StudyLegMode mode, double rejected, double wrapped, string identity)
    {
        Input = input;
        Mode = mode;
        ReturnRejected = rejected;
        WrappedShopBack = wrapped;
        Identity = identity;
    }

    public static StudyCase Compile(TrafficDemandResult demand, TrafficSettings settings, StudyLegMode mode)
    {
        var rejected = 0d;
        var wrapped = 0d;
        var offers = Array.Empty<ExogenousOffer>();
        if (mode == StudyLegMode.ExogenousBothLegs)
        {
            var plan = TrafficDemand.CompileRoutes(demand, settings);
            var ends = new HashSet<int>();
            foreach (var tour in plan.Tours)
            {
                ends.Add(tour.Home);
                ends.Add(tour.Activity);
            }

            var routing = DestinationRouting.Compile(demand.Graph, ends);
            var delay = settings.ShoppingReturnDelayHours * TrafficSettings.StepsPerHour % TrafficSettings.Steps;
            if (delay < 0)
                delay += TrafficSettings.Steps;
            var list = new List<ExogenousOffer>();
            foreach (var tour in plan.Tours)
            {
                var back = routing.Departure(demand.Graph, tour.Activity, tour.Home);
                if (back.Unserved > 0d || (back.Roads.Length == 0 && back.ZeroRoad <= 0d))
                {
                    rejected += tour.Daily;
                    continue;
                }

                for (var bin = 0; bin < TrafficSettings.Steps; bin++)
                {
                    var fraction = tour.Work
                        ? TrafficSettings.Fraction(settings.FromWork, bin)
                        : settings.ShoppingReturnFraction(bin);
                    if (fraction <= 0d)
                        continue;
                    var mass = tour.Daily * fraction;
                    list.Add(new ExogenousOffer(tour.Activity, tour.Home, tour.Work, true, bin, mass));
                    if (!tour.Work && bin < delay)
                        wrapped += mass;
                }
            }

            offers = list.ToArray();
        }

        var input = PhysicalRunInput.Compile(demand, settings, new PhysicalOptions { Offers = offers });
        return new StudyCase(input, mode, rejected, wrapped, Identify(input, mode, rejected, wrapped));
    }

    public static double[] BucketMass(PhysicalRunInput input, double scale)
    {
        var mass = new double[4];
        var bins = Math.Min(TrafficSettings.Steps, input.QueueRates.Length);
        for (var bin = 0; bin < bins; bin++)
        {
            foreach (var (queue, rate) in input.QueueRates[bin])
            {
                if ((uint)queue >= (uint)input.Queues.Length || rate <= 0d)
                    continue;
                var source = input.Queues[queue];
                mass[source.Purpose * 2 + source.Leg] += rate * RoadFlow.BinSeconds * scale;
            }

            foreach (var item in input.DirectRates[bin])
                mass[item.Purpose * 2 + item.Leg] += item.PerSecond * RoadFlow.BinSeconds * scale;
        }

        return mass;
    }

    public static StudyLoadResult FreeFlow(PhysicalRunInput input, double scale, double horizon, double abortSeconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new StudyLoadResult
        {
            Status = "COMPLETED",
            MixPolicy = "Conditional free-flow shift. No service delay and no spillback.",
            Limitations = new[] { "CONDITIONAL_FREE_FLOW", "NO_SERVICE_DELAY", "EXOGENOUS_OFFERS" },
            SlotCount = input.SlotCount,
            SourceCount = input.Queues.Length,
            LinkCount = input.LinkCount,
        };
        var offered = new double[4];
        var arrived = new double[4];
        var directMass = new double[4];
        var exposure = 0d;
        var transit = 0d;
        var road = 0d;
        var lost = 0d;
        var early = false;
        var injections = new Dictionary<(int Destination, int Bucket), Dictionary<int, List<RateInterval>>>();
        var directs = new Dictionary<(int Destination, int Bucket), List<RateInterval>>();
        var bins = Math.Min(TrafficSettings.Steps, input.QueueRates.Length);
        for (var bin = 0; bin < bins; bin++)
        {
            var start = bin * RoadFlow.BinSeconds;
            if (start >= horizon)
                break;
            var end = Math.Min(horizon, start + RoadFlow.BinSeconds);
            foreach (var (queue, rate) in input.QueueRates[bin])
            {
                if ((uint)queue >= (uint)input.Queues.Length || rate <= 0d)
                    continue;
                var source = input.Queues[queue];
                var key = (source.Destination, source.Purpose * 2 + source.Leg);
                if (!injections.TryGetValue(key, out var links))
                {
                    links = new Dictionary<int, List<RateInterval>>();
                    injections.Add(key, links);
                }

                if (!links.TryGetValue(source.Link, out var pieces))
                {
                    pieces = new List<RateInterval>();
                    links.Add(source.Link, pieces);
                }

                pieces.Add(new RateInterval(start, end, rate * scale));
            }

            foreach (var item in input.DirectRates[bin])
            {
                if (item.PerSecond <= 0d)
                    continue;
                var key = (item.Destination, item.Purpose * 2 + item.Leg);
                if (!directs.TryGetValue(key, out var pieces))
                {
                    pieces = new List<RateInterval>();
                    directs.Add(key, pieces);
                }

                pieces.Add(new RateInterval(start, end, item.PerSecond * scale));
            }
        }

        var keys = new HashSet<(int Destination, int Bucket)>(injections.Keys);
        keys.UnionWith(directs.Keys);
        foreach (var key in keys)
        {
            if (clock.Elapsed.TotalSeconds > abortSeconds)
            {
                result.Status = "ABORTED_TIME";
                result.Reason = "Free-flow propagation exceeded the loading guard.";
                break;
            }

            var seeded = new List<(int Link, RateInterval[] Profile)>();
            if (injections.TryGetValue(key, out var links))
            {
                foreach (var pair in links)
                    seeded.Add((pair.Key, pair.Value.ToArray()));
            }

            var direct = directs.TryGetValue(key, out var pieces)
                ? pieces.ToArray()
                : Array.Empty<RateInterval>();
            var flow = FreeFlowProfile.PropagateInjected(input.Demand.Graph, input.Routing, key.Destination, seeded, direct, horizon);
            offered[key.Bucket] += flow.Offered;
            arrived[key.Bucket] += flow.SinkMass;
            directMass[key.Bucket] += flow.DirectMass;
            if (flow.SinkMass > 0d && (double.IsNaN(result.EarliestArrival) || flow.EarliestSeconds < result.EarliestArrival))
                result.EarliestArrival = flow.EarliestSeconds;
            road += flow.Offered - flow.DirectMass;
            exposure += flow.TransitExposure.Sum();
            transit += flow.EndTransitMass;
            lost += flow.Lost;
            early |= flow.Early;
        }

        result.OfferedByBucket = offered;
        result.ArrivedByBucket = arrived;
        result.DirectByBucket = directMass;
        result.OfferedRoad = Math.Max(0d, road);
        result.OfferedDirect = directMass.Sum();
        result.Arrived = arrived.Sum();
        result.Transit = transit;
        result.TransitExposure = exposure;
        result.Exposure = exposure;
        result.Residual = lost;
        result.LoadingSeconds = clock.Elapsed.TotalSeconds;
        result.CutoffSeconds = result.Status == "COMPLETED" ? horizon : double.NaN;
        result.NegativeStock = early;
        result.Reason = early ? "A free-flow arrival was earlier than the shortest legal time." : result.Reason;
        return result;
    }

    private static string Identify(PhysicalRunInput input, StudyLegMode mode, double rejected, double wrapped)
    {
        double road = 0d, direct = 0d, green = 0d, capacity = 0d;
        var mass = BucketMass(input, 1d);
        for (var bucket = 0; bucket < mass.Length; bucket++)
            road += mass[bucket];
        direct = input.DirectRates.Sum(row => row.Sum(item => item.PerSecond * RoadFlow.BinSeconds));
        for (var bin = 0; bin < input.LeftGreen.Length; bin++)
        {
            for (var link = 0; link < input.LeftGreen[bin].Length; link++)
                green += (input.LeftGreen[bin][link] + 2d * input.ThroughGreen[bin][link]) * (bin + 1);
        }

        foreach (var link in input.Demand.Graph.Links)
            capacity += link.CapacityPerHour;
        return StudyHash.Numeric(new Dictionary<string, double?>
        {
            ["mode"] = mode == StudyLegMode.OutboundOnly ? 0d : 1d,
            ["slots"] = input.SlotCount,
            ["queues"] = input.Queues.Length,
            ["transitions"] = input.TransitionCount,
            ["served"] = input.ServedVehicles,
            ["rejectedReturn"] = rejected,
            ["wrappedShopBack"] = wrapped,
            ["road"] = road,
            ["direct"] = direct,
            ["bucket0"] = mass[0],
            ["bucket1"] = mass[1],
            ["bucket2"] = mass[2],
            ["bucket3"] = mass[3],
            ["green"] = green,
            ["capacity"] = capacity,
            ["links"] = input.LinkCount,
        });
    }
}
