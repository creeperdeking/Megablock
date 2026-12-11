using System.Text;

namespace Megablock;

public static class TrafficText
{
    public static string Summary(TrafficDemandResult result)
    {
        var assigned = result.Blocks.Sum(block => block.AssignedWorkers);
        var unmatched = result.Blocks.Sum(block => block.UnmatchedWorkers);
        var vacant = result.Blocks.Sum(block => block.VacantJobs);
        var unmetShopping = result.Blocks.Sum(block => block.UnmetShopping);
        var residual = result.Blocks.Sum(block => block.IterationResidual);
        var text = $"Assigned traffic demand. {result.Parcels.Length} blocks, {assigned:N0} workers assigned, {unmatched:N0} unmatched, {vacant:N0} vacant jobs, {unmetShopping:N0} unmet shopping visits.";
        if (residual > 0.5)
            text += $" {residual:N0} workers stopped at the iteration limit while jobs were still open.";
        return text;
    }

    public static string Block(TrafficDemandResult result, int index)
    {
        var block = result.Blocks[index];
        var parcel = result.Parcels[index];
        var text = new StringBuilder();
        text.AppendLine($"Block {index} at cell {parcel.X}, {parcel.Y}");
        text.AppendLine($"Workforce {block.Workforce:N1}    assigned {block.AssignedWorkers:N1}    unmatched {block.UnmatchedWorkers:N1}");
        if (block.IterationResidual > 0.05)
            text.AppendLine($"Iteration limit left {block.IterationResidual:N1} workers unplaced while jobs were still open.");
        text.AppendLine($"Jobs {block.Jobs:N1}    vacant {block.VacantJobs:N1}");
        foreach (var trip in block.Workplaces.Take(6))
        {
            var minutes = result.OutwardSeconds[index][trip.Destination] / 60d;
            var where = trip.Destination == index ? "in this block" : $"block {trip.Destination}";
            text.AppendLine($"  {trip.Workers:N1} to {where}, {minutes:0.#} min free-flow");
        }

        text.AppendLine($"Shopping visits {block.ShoppingVisits:N1}    unmet {block.UnmetShopping:N1}");
        foreach (var trip in block.Shops.Take(4))
        {
            var where = trip.Destination == index ? "in this block" : $"block {trip.Destination}";
            text.AppendLine($"  {trip.Visits:N1} to {where}");
        }

        return text.ToString().TrimEnd();
    }

    public static string Edge(TrafficDemandResult result, int link, int hour, TrafficSettings settings, TrafficOverlay overlay = TrafficOverlay.Demand, DynamicReport? day = null)
    {
        var volume = result.Volumes[link];
        var edge = result.Graph.Links[link];
        var from = result.Graph.Nodes[edge.From];
        var to = result.Graph.Nodes[edge.To];
        var demand = volume.VehiclesPerHour(hour, settings);
        var rate = TrafficSettings.StepsPerHour;
        var workOut = volume.WorkOut * TrafficSettings.Fraction(settings.ToWork, hour) * rate;
        var workBack = volume.WorkBack * TrafficSettings.Fraction(settings.FromWork, hour) * rate;
        var shopOut = volume.ShopOut * TrafficSettings.Fraction(settings.Shopping, hour) * rate;
        var shopBack = volume.ShopBack * settings.ShoppingReturnFraction(hour) * rate;
        var capacity = edge.CapacityPerHour > 0d ? $"{edge.CapacityPerHour:N0} veh/h" : "unavailable";
        var saturation = edge.CapacityPerHour > 0d ? $"{demand / edge.CapacityPerHour:P0}" : "—";
        var text = $"Assigned demand {demand:N0} veh/h at {TrafficSettings.Clock(hour)}\n"
            + $"{from.XCells:0}, {from.YCells:0} → {to.XCells:0}, {to.YCells:0}\n"
            + $"To work {workOut:N0}    returning {workBack:N0}\n"
            + $"Shopping out {shopOut:N0}    shopping return {shopBack:N0}\n"
            + $"Through capacity {capacity}    saturation {saturation}";
        foreach (var junction in result.Junctions)
        {
            foreach (var approach in junction.Approaches)
            {
                if (approach.IncomingLink != link)
                    continue;
                var timing = IntersectionModel.Evaluate(junction, movement => movement.Daily.VehiclesPerHour(hour, settings));
                foreach (var timed in timing.Approaches)
                {
                    if (timed.IncomingLink != link)
                        continue;
                    text += $"\nAssigned signal {Ratio(Math.Max(timed.LeftSaturation, timed.ThroughSaturation))} (left {Ratio(timed.LeftSaturation)}, through {Ratio(timed.ThroughSaturation)})";
                }
            }
        }

        if (overlay == TrafficOverlay.EstimatedSpeed)
        {
            var estimate = VolumeDelay.Estimate(edge, demand);
            text += estimate.Available
                ? $"\nEstimated {estimate.TimeSeconds:0.0} s ({estimate.ExtraDelaySeconds:0.0} s extra), {estimate.RelativeSpeed:P0} of free-flow"
                : "\nEstimated speed unavailable";
        }
        else if (overlay is TrafficOverlay.DynamicFlow or TrafficOverlay.DynamicSpeed or TrafficOverlay.DynamicOccupancy)
        {
            if (day == null || day.Failed)
                text += "\nRun the dynamic day to see discharge, speed, and occupancy.";
            else
            {
                var speed = day.Speed(link, hour);
                var occupancy = day.Occupancy(link, hour);
                var speedText = double.IsNaN(speed) ? "no traffic" : $"{speed * 3.6:0.0} km/h";
                var occupancyText = double.IsNaN(occupancy) ? "no traffic" : occupancy.ToString("P0");
                text += $"\nDynamic discharge {day.DischargeRate(link, hour):N0} veh/h, speed {speedText}, occupancy {occupancyText}";
            }
        }

        return text;
    }

    public static string Junction(Junction junction, int step, TrafficSettings settings)
    {
        var timing = IntersectionModel.Evaluate(junction, movement => movement.Daily.VehiclesPerHour(step, settings));
        var saturation = double.IsPositiveInfinity(timing.Saturation)
            ? "oversaturated"
            : $"{timing.Saturation:P0} saturated";
        var text = $"Intersection assigned signal saturation {saturation} at {TrafficSettings.Clock(step)}\n";
        if (timing.Phases == 0)
            text += "No traffic is using this crossing.";
        else if (double.IsPositiveInfinity(timing.Saturation))
            text += $"{timing.Phases} phases, critical flow ratio {timing.CriticalRatio:0.00}. The branches ask for more green than the cycle has.";
        else
            text += $"Cycle {timing.CycleSeconds:0} s, {timing.Phases} phases, critical flow ratio {timing.CriticalRatio:0.00}.";
        foreach (var approach in timing.Approaches)
        {
            text += $"\n{Bound(approach.Heading)} left {approach.LeftPerHour:N0} ({Ratio(approach.LeftSaturation)}), through {approach.ThroughPerHour:N0} and right {approach.RightPerHour:N0} ({Ratio(approach.ThroughSaturation)})";
        }

        return text;
    }

    private static string Ratio(double ratio) =>
        double.IsPositiveInfinity(ratio) ? "oversaturated" : ratio.ToString("P0");

    private static string Bound(double heading)
    {
        var degrees = heading * (180d / Math.PI);
        if (degrees >= -45d && degrees < 45d)
            return "Eastbound";
        if (degrees >= 45d && degrees < 135d)
            return "Southbound";
        if (degrees >= -135d && degrees < -45d)
            return "Northbound";
        return "Westbound";
    }
}
