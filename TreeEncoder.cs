using System;
using System.Collections.Generic;
using ExileCore2;
using PassiveSkillTreePlanter.UrlDecoders;

namespace PassiveSkillTreePlanter;

public static class TreeEncoder
{
    public static (HashSet<ushort> Nodes, ESkillTreeType Type) DecodeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return default;
        }

        try
        {
            if (PathOfExileUrlDecoder.TryMatch(url, out var type, out var passiveIds) ||
                NodeListDecoder.TryMatch(url, out type, out passiveIds))
            {
                return (passiveIds, type);
            }
        }
        catch (Exception ex)
        {
            DebugWindow.LogError($"Failed to decode url {url}:\n{ex}");
        }

        return default;
    }
}
