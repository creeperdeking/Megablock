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

    public static string Edge(TrafficDemandResult result, int link, int hour, TrafficSettings settings)
    {
        var volume = result.Volumes[link];
        var edge = result.Graph.Links[link];
        var from = result.Graph.Nodes[edge.From];
        var to = result.Graph.Nodes[edge.To];
        var demand = volume.VehiclesPerHour(hour, settings);
        var workOut = volume.WorkOut * TrafficSettings.Fraction(settings.ToWork, hour);
        var workBack = volume.WorkBack * TrafficSettings.Fraction(settings.FromWork, hour);
        var shopOut = volume.ShopOut * TrafficSettings.Fraction(settings.Shopping, hour);
        var shopBack = volume.ShopBack * settings.ShoppingReturnFraction(hour);
        var capacity = edge.CapacityPerHour > 0d ? $"{edge.CapacityPerHour:N0} veh/h" : "unavailable";
        var saturation = edge.CapacityPerHour > 0d ? $"{demand / edge.CapacityPerHour:P0}" : "—";
        return $"Assigned demand {demand:N0} veh/h at {hour:00}:00\n"
            + $"{from.XCells:0}, {from.YCells:0} → {to.XCells:0}, {to.YCells:0}\n"
            + $"To work {workOut:N0}    returning {workBack:N0}\n"
            + $"Shopping out {shopOut:N0}    shopping return {shopBack:N0}\n"
            + $"Nominal capacity {capacity}    saturation {saturation}";
    }
}
