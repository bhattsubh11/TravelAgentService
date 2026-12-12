using CoupleTravel.Contracts;
namespace CoupleTravel.AgentService.Collection;

// Turns search hits into items to store, without repeats and feed pages.
public static class SearchHits
{
    // A shorter title, such as "Home", does not identify a page.
    private const int MinTitleKeyLength = 25;
    private static readonly string[] TrackingNames = ["fbclid", "gclid", "igshid", "mc_cid", "mc_eid", "ref", "amp"];

    public static IReadOnlyList<CollectedItem> ToItems(IEnumerable<WebSearchHit> hits)
    {
        List<CollectedItem> items = [];
        foreach (var item in hits.Select(ToItem).OfType<CollectedItem>())
            if (!items.Any(x => x.UrlKey == item.UrlKey || item.TitleKey is not null && x.TitleKey == item.TitleKey))
                items.Add(item);
        return items;
    }

    private static CollectedItem? ToItem(WebSearchHit hit)
    {
        if (!Uri.TryCreate(hit.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s.Equals("feed", StringComparison.OrdinalIgnoreCase) || s.Equals("rss", StringComparison.OrdinalIgnoreCase)
            || s.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) return null;
        var parameters = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !IsTracking(p.Split('=')[0])).ToList();
        var url = new UriBuilder(uri) { Query = string.Join('&', parameters), Fragment = "" }.Uri.AbsoluteUri;
        var host = (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host).ToLowerInvariant();
        // The key ignores the scheme, "www", the last slash, an "amp" suffix, and the order of the parameters.
        if (segments is [.., var last] && last.Equals("amp", StringComparison.OrdinalIgnoreCase)) segments = segments[..^1];
        var key = host + "/" + string.Join('/', segments);
        if (parameters.Count > 0) key += "?" + string.Join('&', parameters.Order(StringComparer.Ordinal));
        if (url.Length > 2000 || key.Length > 2000) return null;
        var title = Shorten(string.IsNullOrWhiteSpace(hit.Title) ? host : hit.Title.Trim(), 300);
        var words = new string(title.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return new(url, key, words.Length < MinTitleKeyLength ? null : host + "|" + words,
            title, Shorten(hit.Snippet?.Trim() ?? "", 1000), hit.PublishedAt, hit.IsMock);
    }

    private static bool IsTracking(string name) => name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || TrackingNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    // Do not cut a surrogate pair in half.
    private static string Shorten(string text, int length) => text.Length <= length ? text
        : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
}
