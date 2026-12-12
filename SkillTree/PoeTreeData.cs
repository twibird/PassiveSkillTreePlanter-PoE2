using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ExileCore2;
using Newtonsoft.Json;

namespace PassiveSkillTreePlanter.SkillTree;

public class SkillNodeGroup
{
    public Vector2 Position;
}

public record SkillEdge(ushort From, ushort To, int Orbit);

public class SkillNode
{
    public ushort Id;
    public string Name;
    public SkillNodeGroup Group;
    public int Orbit;
    public int OrbitIndex;
    public float Angle;
    public Vector2 Position;
    public float Size;
    public string AscendancyName;
    public bool IsNotable;
    public bool IsKeystone;
    public bool IsJewelSocket;
    public bool IsAttribute;
    public bool IsOnlyImage;
    public bool IsClassStart;
    public bool IsAscendancyStart;
    public List<ushort> LinkedNodes = new();

    /// <summary>Nodes that are never allocated by the player (class starts) or are pure decoration</summary>
    public bool IsIgnored => IsClassStart || IsOnlyImage;
}

/// <summary>
/// Decoder for the tree.json written by Path of Building (PoE2), src/TreeData/&lt;version&gt;/tree.json.
/// Node ids are the same PassiveSkillGraphId values the game reports in ServerData.PassiveSkillIds.
/// </summary>
public class PoeTreeData
{
    public Dictionary<ushort, SkillNode> SkillNodes { get; private set; } = new();
    public List<SkillEdge> Edges { get; private set; } = new();
    public List<int> OrbitRadii { get; private set; } = new();
    public string Source { get; private set; } = "";
    public bool IsLoaded => SkillNodes.Count > 0;

    public static PoeTreeData Decode(string json, string source)
    {
        var settings = new JsonSerializerSettings
        {
            Error = (_, args) =>
            {
                DebugWindow.LogError($"PassiveSkillTreePlanter: error at {args.ErrorContext.Path} while reading tree json: {args.ErrorContext.Error.Message}");
                args.ErrorContext.Handled = true;
            },
        };
        var raw = JsonConvert.DeserializeObject<RawTree>(json, settings) ?? throw new InvalidOperationException("Tree json is empty");
        if (raw.Nodes == null || raw.Groups == null || raw.Constants?.OrbitRadii == null)
        {
            throw new InvalidOperationException("Tree json is missing nodes/groups/constants. Is this a Path of Building (PoE2) tree.json?");
        }

        var groups = raw.Groups.Select(g => g == null ? null : new SkillNodeGroup { Position = new Vector2((float)g.X, (float)g.Y) }).ToList();
        var radii = raw.Constants.OrbitRadii;
        var angles = raw.Constants.OrbitAnglesByOrbit;
        var nodes = new Dictionary<ushort, SkillNode>();
        foreach (var rawNode in raw.Nodes.Values)
        {
            if (rawNode == null || rawNode.Skill is <= 0 or > ushort.MaxValue)
            {
                continue;
            }

            var node = new SkillNode
            {
                Id = (ushort)rawNode.Skill,
                Name = rawNode.Name ?? "",
                Orbit = rawNode.Orbit,
                OrbitIndex = rawNode.OrbitIndex,
                AscendancyName = rawNode.AscendancyName,
                IsNotable = rawNode.IsNotable,
                IsKeystone = rawNode.IsKeystone,
                IsJewelSocket = rawNode.IsJewelSocket,
                IsAttribute = rawNode.IsAttribute,
                IsOnlyImage = rawNode.IsOnlyImage,
                IsClassStart = rawNode.ClassesStart is { Count: > 0 },
                IsAscendancyStart = rawNode.IsAscendancyStart,
            };

            // groups are 1-based in PoB's export
            if (rawNode.Group >= 1 && rawNode.Group <= groups.Count)
            {
                node.Group = groups[rawNode.Group - 1];
            }

            if (node.Group != null)
            {
                node.Angle = GetOrbitAngle(angles, raw.Constants.SkillsPerOrbit, node.Orbit, node.OrbitIndex);
                var radius = node.Orbit >= 0 && node.Orbit < radii.Count ? radii[node.Orbit] : 0;
                node.Position = node.Group.Position + radius * new Vector2(MathF.Sin(node.Angle), -MathF.Cos(node.Angle));
            }

            node.Size = node switch
            {
                { IsKeystone: true } => 120,
                { IsJewelSocket: true } => 76,
                { IsNotable: true, AscendancyName: not null } => 100,
                { IsNotable: true } => 80,
                { AscendancyName: not null } => 80,
                _ => 54,
            };
            nodes[node.Id] = node;
        }

        var edges = new List<SkillEdge>();
        var seen = new HashSet<(ushort, ushort)>();
        foreach (var rawNode in raw.Nodes.Values)
        {
            if (rawNode?.Connections == null || !nodes.TryGetValue((ushort)rawNode.Skill, out var node))
            {
                continue;
            }

            foreach (var connection in rawNode.Connections)
            {
                if (connection.Id is <= 0 or > ushort.MaxValue || !nodes.TryGetValue((ushort)connection.Id, out var other) ||
                    other.Id == node.Id || node.IsOnlyImage || other.IsOnlyImage)
                {
                    continue;
                }

                var key = (Math.Min(node.Id, other.Id), Math.Max(node.Id, other.Id));
                if (!seen.Add(key))
                {
                    continue;
                }

                node.LinkedNodes.Add(other.Id);
                other.LinkedNodes.Add(node.Id);

                // same rules PoB uses for which connections get a visible line
                if (node.AscendancyName == other.AscendancyName && !node.IsClassStart && !other.IsClassStart)
                {
                    edges.Add(new SkillEdge(node.Id, other.Id, (int)Math.Clamp(connection.Orbit, int.MinValue, int.MaxValue)));
                }
            }
        }

        return new PoeTreeData { SkillNodes = nodes, Edges = edges, OrbitRadii = radii, Source = source };
    }

    private static float GetOrbitAngle(List<List<double>> anglesByOrbit, List<int> skillsPerOrbit, int orbit, int orbitIndex)
    {
        if (anglesByOrbit != null && orbit >= 0 && orbit < anglesByOrbit.Count && orbitIndex >= 0 && orbitIndex < anglesByOrbit[orbit].Count)
        {
            return (float)anglesByOrbit[orbit][orbitIndex];
        }

        if (skillsPerOrbit != null && orbit >= 0 && orbit < skillsPerOrbit.Count && skillsPerOrbit[orbit] > 0)
        {
            return MathF.PI * 2 * orbitIndex / skillsPerOrbit[orbit];
        }

        return 0;
    }

    /// <summary>
    /// Returns the circle a connection is drawn along, in tree coordinates, or null for a straight line.
    /// Mirrors PassiveTreeClass:BuildConnector in PoB.
    /// </summary>
    public (Vector2 Center, float Radius)? GetArc(SkillEdge edge)
    {
        var node1 = SkillNodes[edge.From];
        var node2 = SkillNodes[edge.To];
        var orbit = Math.Abs((long)edge.Orbit);
        if (edge.Orbit != 0 && orbit < OrbitRadii.Count)
        {
            float r = OrbitRadii[(int)orbit];
            var d = node2.Position - node1.Position;
            var dist = d.Length();
            if (dist <= 0 || dist >= r * 2)
            {
                return null;
            }

            var perp = MathF.Sqrt(r * r - dist * dist / 4) * (edge.Orbit > 0 ? 1 : -1);
            var center = node1.Position + d / 2 + perp * new Vector2(d.Y / dist, -d.X / dist);
            return (center, r);
        }

        if (edge.Orbit == 0 && node1.Group != null && node1.Group == node2.Group && node1.Orbit == node2.Orbit &&
            node1.Orbit > 0 && node1.Orbit < OrbitRadii.Count)
        {
            return (node1.Group.Position, OrbitRadii[node1.Orbit]);
        }

        return null;
    }

    private class RawTree
    {
        public Dictionary<string, RawNode> Nodes { get; set; }
        public List<RawGroup> Groups { get; set; }
        public RawConstants Constants { get; set; }
    }

    private class RawGroup
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    private class RawConstants
    {
        public List<int> OrbitRadii { get; set; }
        public List<int> SkillsPerOrbit { get; set; }
        public List<List<double>> OrbitAnglesByOrbit { get; set; }
    }

    private class RawConnection
    {
        public long Id { get; set; }
        public long Orbit { get; set; }
    }

    private class RawNode
    {
        public long Skill { get; set; }
        public string Name { get; set; }
        public int Group { get; set; }
        public int Orbit { get; set; }
        public int OrbitIndex { get; set; }
        public List<RawConnection> Connections { get; set; }
        public string AscendancyName { get; set; }
        public bool IsNotable { get; set; }
        public bool IsKeystone { get; set; }
        public bool IsJewelSocket { get; set; }
        public bool IsAttribute { get; set; }
        public bool IsOnlyImage { get; set; }
        public bool IsAscendancyStart { get; set; }
        public List<string> ClassesStart { get; set; }
    }
}
