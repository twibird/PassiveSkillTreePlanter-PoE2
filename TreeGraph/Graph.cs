using System.Collections.Generic;
using System.Linq;

namespace PassiveSkillTreePlanter.TreeGraph;

public class Graph(Dictionary<Vertex, List<Vertex>> adjacentVertexMap)
{
    private List<Edge> _edges;

    public List<Edge> Edges => _edges ??= adjacentVertexMap
        .SelectMany(kv => kv.Value.Select(v => new Edge(kv.Key, v)))
        .ToList();

    public List<Vertex> GetAdjacent(Vertex v)
    {
        return adjacentVertexMap.TryGetValue(v, out var list) ? list : [];
    }
}
