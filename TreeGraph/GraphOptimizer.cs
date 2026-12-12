using System.Collections.Generic;
using System.Linq;

namespace PassiveSkillTreePlanter.TreeGraph;

/// <summary>
/// Approximate node-weighted Steiner tree: picks a small set of vertices connecting all the required ones.
/// </summary>
public static class GraphOptimizer
{
    public static List<Vertex> ReduceGraph(Graph g, List<Vertex> requiredVertices)
    {
        var remainingSlack = new Dictionary<Vertex, float>();
        var pickedOrder = new List<Vertex>();
        var componentSet = new DisjointSet<Vertex>();

        foreach (var requiredVertex in requiredVertices)
        {
            PickVertex(requiredVertex);
        }

        while (remainingSlack.Any() && componentSet.Count > 1)
        {
            var ratios = remainingSlack.Select(x => (x, ratio: x.Value / g.GetAdjacent(x.Key)
                    .Where(componentSet.IsMapped)
                    .Select(componentSet.FindSetId)
                    .Distinct()
                    .DefaultIfEmpty()
                    .Count()))
                .ToList();
            var minRatio = ratios.Min(x => x.ratio);
            foreach (var ((vertex, slack), ratio) in ratios)
            {
                if (ratio <= minRatio)
                {
                    remainingSlack.Remove(vertex);
                    pickedOrder.Add(vertex);
                    PickVertex(vertex);
                }
                else
                {
                    remainingSlack[vertex] = slack * (1f - minRatio / ratio);
                }
            }
        }

        // prune vertices that turned out to be unnecessary, newest first
        pickedOrder.Reverse();
        var result = componentSet.Keys.ToHashSet();
        foreach (var vertex in pickedOrder)
        {
            if (result.Remove(vertex) && !EnsureConnected(g, result, requiredVertices))
            {
                result.Add(vertex);
            }
        }

        return result.ToList();

        void PickVertex(Vertex vertex)
        {
            if (componentSet.IsMapped(vertex))
            {
                return;
            }

            componentSet.AddComponent(vertex);
            remainingSlack.Remove(vertex);
            foreach (var adjacent in g.GetAdjacent(vertex))
            {
                if (componentSet.IsMapped(adjacent))
                {
                    componentSet.MergeSets(adjacent, vertex);
                }
                else
                {
                    remainingSlack.TryAdd(adjacent, 1f);
                }
            }
        }
    }

    private static bool EnsureConnected(Graph g, HashSet<Vertex> availableVertices, List<Vertex> verticesToCheck)
    {
        if (verticesToCheck.Count <= 1)
        {
            return true;
        }

        var queue = new Queue<Vertex>();
        queue.Enqueue(verticesToCheck[0]);
        availableVertices = availableVertices.ToHashSet();
        availableVertices.Remove(verticesToCheck[0]);
        var remaining = verticesToCheck.Skip(1).ToHashSet();
        while (queue.TryDequeue(out var current))
        {
            if (remaining.Remove(current) && remaining.Count == 0)
            {
                return true;
            }

            foreach (var adjacent in g.GetAdjacent(current).Where(availableVertices.Remove))
            {
                queue.Enqueue(adjacent);
            }
        }

        return false;
    }
}
