using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.Contracts;

public sealed class LlmRequest(string prompt)
{
    [Required, StringLength(16000, MinimumLength = 1)] public string Prompt { get; init; } = prompt;
}
public sealed record LlmResponse(string Text, string Model, bool IsMock);
public sealed class WebSearchRequest(string query, int limit = 5)
{
    [Required, StringLength(500, MinimumLength = 1)] public string Query { get; init; } = query;
    [Range(1, 10)] public int Limit { get; init; } = limit;
}
public sealed record WebSearchHit(string Title, string Url, string Snippet, DateTimeOffset? PublishedAt, bool IsMock);
public sealed record WebSearchResponse(IReadOnlyList<WebSearchHit> Hits);

