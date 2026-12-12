using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PassiveSkillTreePlanter.UrlImporters;

public class PobbinTreeImporter : PobCodeImporter
{
    private static readonly Regex PobbinUrlRegex = new Regex(@"^https?://pobb\.in/(?<pobId>[^/?#\s]+)/?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly HttpClient Http = CreateClient();

    protected override string Name => "pobb.in";
    protected override string InputHint => "https://pobb.in/...";
    protected override uint UrlMaxLength => 200;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "PassiveSkillTreePlanter (ExileCore2 plugin)");
        return client;
    }

    protected override async Task<List<FetchedTree>> FetchTrees(string url, CancellationToken cancellationToken)
    {
        var match = PobbinUrlRegex.Match(url.Trim());
        if (!match.Success)
        {
            throw new Exception($"url '{url}' does not match expected regex {PobbinUrlRegex}");
        }

        var code = await Http.GetStringAsync($"https://pobb.in/{match.Groups["pobId"].Value}/raw", cancellationToken);
        return ParseXml(PobHelpers.CodeToXml(code)).Select(x => x with { Url = url.Trim() }).ToList();
    }

    protected override bool IsValidUrl(string url)
    {
        return PobbinUrlRegex.IsMatch(url.Trim());
    }
}
