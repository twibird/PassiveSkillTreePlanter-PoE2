using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PassiveSkillTreePlanter.UrlDecoders;

/// <summary>
/// Plain node id lists, e.g. the nodes="..." attribute of a PoB2 spec. Prefix with "atlas:" for the atlas tree.
/// </summary>
public static class NodeListDecoder
{
    private static readonly Regex ListRegex = new Regex(
        @"^\s*(?:(?<type>character|char|passive|atlas)\s*:\s*)?(?<list>\d+(?:\s*[,;\s]\s*\d+)*)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryMatch(string text, out ESkillTreeType type, out HashSet<ushort> passiveIds)
    {
        var match = ListRegex.Match(text);
        if (!match.Success)
        {
            type = ESkillTreeType.Unknown;
            passiveIds = null;
            return false;
        }

        type = match.Groups["type"].Value.ToLowerInvariant() == "atlas" ? ESkillTreeType.Atlas : ESkillTreeType.Character;
        passiveIds = Regex.Matches(match.Groups["list"].Value, @"\d+")
            .Select(m => int.Parse(m.Value))
            .Where(x => x is > 0 and <= ushort.MaxValue)
            .Select(x => (ushort)x)
            .ToHashSet();
        return true;
    }
}
