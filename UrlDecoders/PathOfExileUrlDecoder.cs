using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PassiveSkillTreePlanter.UrlDecoders;

/// <summary>
/// The official tree link format. PoE2 has no official planner, but Path of Building (PoE2) still writes
/// its specs as https://www.pathofexile.com/passive-skill-tree/... links in this format, and that is what
/// the plugin uses to store trees in build files.
/// </summary>
public static class PathOfExileUrlDecoder
{
    private static readonly Regex UrlRegex = new Regex(
        @"^(https?:\/\/|)(\w*\.|)pathofexile\.com\/(fullscreen-|)(?<type>atlas|passive)-skill-tree\/(\d+(\.\d+)+\/)?(?<build>[\w\-=]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryMatch(string buildUrl, out ESkillTreeType type, out HashSet<ushort> passiveIds)
    {
        var match = UrlRegex.Match(buildUrl.Trim());
        if (!match.Success)
        {
            type = ESkillTreeType.Unknown;
            passiveIds = null;
            return false;
        }

        type = match.Groups["type"].Value.ToLowerInvariant() switch
        {
            "atlas" => ESkillTreeType.Atlas,
            _ => ESkillTreeType.Character,
        };
        passiveIds = Decode(match.Groups["build"].Value);
        return true;
    }

    private static HashSet<ushort> Decode(string buildCode)
    {
        var bytes = Convert.FromBase64String(PadBase64(buildCode.Replace('-', '+').Replace('_', '/')));
        if (bytes.Length < 6)
        {
            throw new FormatException("Tree link is too short");
        }

        var version = (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
        var nodesStart = version >= 4 ? 7 : 6;
        var nodesEnd = bytes.Length;
        if (version >= 5)
        {
            // byte 6 is the node count, followed by the cluster and mastery sections we don't care about
            nodesStart = 7;
            nodesEnd = Math.Min(bytes.Length, nodesStart + bytes[6] * 2);
        }

        var result = new HashSet<ushort>();
        for (var i = nodesStart; i + 1 < nodesEnd; i += 2)
        {
            result.Add((ushort)((bytes[i] << 8) | bytes[i + 1]));
        }

        return result;
    }

    private static string PadBase64(string s)
    {
        return (s.Length % 4) switch
        {
            2 => s + "==",
            3 => s + "=",
            _ => s,
        };
    }

    public static string Encode(IEnumerable<ushort> nodes, ESkillTreeType type)
    {
        var prefix = type switch
        {
            ESkillTreeType.Atlas => "https://www.pathofexile.com/fullscreen-atlas-skill-tree/",
            ESkillTreeType.Character => "https://www.pathofexile.com/fullscreen-passive-skill-tree/",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
        var nodeList = nodes.Distinct().OrderBy(x => x).Take(255).ToList();
        var bytes = new List<byte> { 0, 0, 0, 6, 0, 0, (byte)nodeList.Count };
        foreach (var node in nodeList)
        {
            bytes.Add((byte)(node >> 8));
            bytes.Add((byte)node);
        }

        // empty cluster and mastery sections
        bytes.Add(0);
        bytes.Add(0);
        return prefix + Convert.ToBase64String(bytes.ToArray()).Replace('+', '-').Replace('/', '_');
    }
}
