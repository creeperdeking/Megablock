namespace Megablock.Tests;

internal static class RoadChecks
{
    // Connectivity depends only on the directed links between block frontages.
    internal static bool CanReach(RoadGraph graph, int from = 0, int to = 1)
    {
        var visited = new HashSet<int>(graph.AccessNodes[from]);
        var pending = new Stack<int>(visited);
        while (pending.TryPop(out int node))
        {
            if (graph.AccessNodes[to].Contains(node)) return true;
            foreach (int index in graph.Outgoing[node])
            {
                int next = graph.Links[index].To;
                if (visited.Add(next)) pending.Push(next);
            }
        }
        return false;
    }
}
