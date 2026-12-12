using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.Extensions.Options;
namespace CoupleTravel.ExternalGateway.Providers.WebSearch;

public sealed class TavilySearchProvider(HttpClient client, IOptions<SearchOptions> options, ILogger<TavilySearchProvider> logger) : IWebSearchProvider
{
    private const int MaxTitleLength = 300;
    private const int MaxSnippetLength = 1000;
    private static readonly Uri Endpoint = new("https://api.tavily.com/search");
    // The rules of these sites limit collection (RESEARCH_PLAN.md, Decisions).
    private static readonly string[] ExcludedDomains = ["reddit.com", "linkedin.com", "youtube.com", "youtu.be"];

    public async Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            // A basic search costs one credit. No answer and no full page text.
            Content = JsonContent.Create(new SearchBody(request.Query, "basic", request.Limit, ExcludedDomains))
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ApiKey);
        try
        {
            using var response = await client.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode)
            {
                // Log the status only. The provider body can repeat the request.
                logger.LogWarning("Web search provider returned status {Status}.", (int)response.StatusCode);
                throw new ProviderFailure((int)response.StatusCode, RetryAfter(response));
            }
            var body = await response.Content.ReadFromJsonAsync<SearchResult>(ct);
            if (body?.Results is not { } results) throw new ProviderFailure(500);
            return new(results.Select(ToHit).OfType<WebSearchHit>().Take(request.Limit).ToList());
        }
        catch (HttpRequestException) { throw new ProviderFailure(502); }
        // A status that is not retried: a second call would cost a second credit.
        catch (JsonException) { throw new ProviderFailure(500); }
    }

    private static WebSearchHit? ToHit(SearchItem item)
    {
        if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || IsExcluded(url.Host))
            return null;
        var title = string.IsNullOrWhiteSpace(item.Title) ? url.Host : item.Title.Trim();
        DateTimeOffset? published = DateTimeOffset.TryParse(item.PublishedDate, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
        return new(Shorten(title, MaxTitleLength), url.AbsoluteUri, Shorten(item.Content?.Trim() ?? "", MaxSnippetLength), published, false);
    }

    private static bool IsExcluded(string host) => ExcludedDomains.Any(d =>
        host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));

    // Do not cut a surrogate pair in half.
    private static string Shorten(string text, int length) => text.Length <= length ? text
        : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private static TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date > DateTimeOffset.UtcNow ? date - DateTimeOffset.UtcNow : TimeSpan.Zero,
        _ => null
    };

    private sealed record SearchBody(
        [property: JsonPropertyName("query")] string Query,
        [property: JsonPropertyName("search_depth")] string SearchDepth,
        [property: JsonPropertyName("max_results")] int MaxResults,
        [property: JsonPropertyName("exclude_domains")] string[] ExcludeDomains)
    {
        // Automatic parameters can change the depth to advanced, which costs two credits.
        [JsonPropertyName("auto_parameters")] public bool AutoParameters => false;
        [JsonPropertyName("include_published_date")] public bool IncludePublishedDate => true;
        [JsonPropertyName("include_answer")] public bool IncludeAnswer => false;
        [JsonPropertyName("include_raw_content")] public bool IncludeRawContent => false;
    }
    private sealed record SearchResult([property: JsonPropertyName("results")] List<SearchItem>? Results);
    private sealed record SearchItem(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("content")] string? Content,
        [property: JsonPropertyName("published_date")] string? PublishedDate);
}
