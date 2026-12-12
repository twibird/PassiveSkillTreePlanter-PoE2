namespace PassiveSkillTreePlanter.TreeGraph;

public class Edge(Vertex vertex1, Vertex vertex2)
{
    public Vertex Vertex1 { get; } = vertex1;
    public Vertex Vertex2 { get; } = vertex2;
}
