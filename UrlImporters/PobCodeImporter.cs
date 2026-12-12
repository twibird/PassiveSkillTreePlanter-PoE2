using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using PassiveSkillTreePlanter.UrlDecoders;

namespace PassiveSkillTreePlanter.UrlImporters;

public class PobCodeImporter : BaseUrlImporter
{
    protected override string Name => "PoB";
    protected override string InputHint => "Path of Building (PoE2) export code";
    protected override uint UrlMaxLength => 200000;

    protected override Task<List<FetchedTree>> FetchTrees(string url, CancellationToken cancellationToken)
    {
        return Task.FromResult(ParseXml(PobHelpers.CodeToXml(url)));
    }

    protected static List<FetchedTree> ParseXml(string xml)
    {
        var root = XDocument.Parse(xml).Root ?? throw new Exception("PoB code has no xml root");
        if (root.Name.LocalName == "PathOfBuilding")
        {
            throw new Exception("This is a PoE1 Path of Building code; this plugin needs a Path of Building (PoE2) build");
        }

        var tree = root.Element("Tree") ?? throw new Exception("PoB build has no <Tree> element");
        var result = new List<FetchedTree>();
        foreach (var spec in tree.Elements("Spec"))
        {
            var title = (string)spec.Attribute("title");
            HashSet<ushort> nodes = null;
            var nodesAttribute = (string)spec.Attribute("nodes");
            if (!string.IsNullOrWhiteSpace(nodesAttribute) && NodeListDecoder.TryMatch(nodesAttribute, out _, out var listNodes))
            {
                nodes = listNodes;
            }
            else if (spec.Element("URL")?.Value.Trim() is { Length: > 0 } specUrl && PathOfExileUrlDecoder.TryMatch(specUrl, out _, out var urlNodes))
            {
                nodes = urlNodes;
            }

            if (nodes == null)
            {
                continue;
            }

            result.Add(new FetchedTree(nodes.ToList(), string.IsNullOrWhiteSpace(title) ? null : title, "", ESkillTreeType.Character, CanSelectProgress: false));
        }

        return result;
    }

    protected override bool IsValidUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length < 20 || url.Contains("://"))
        {
            return false;
        }

        try
        {
            PobHelpers.DecodeBase64Url(url);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
