using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.Contracts;

public sealed class LlmRequest(string prompt)
{
    // Prompt is data. Instructions are the system message. Only internal code sets them.
    [Required, StringLength(16000, MinimumLength = 1)] public string Prompt { get; init; } = prompt;
    [StringLength(4000)] public string? Instructions { get; init; }
    public LlmSchema? Schema { get; init; }
    // Null means the default of the provider adapter (1000).
    [Range(16, 8000)] public int? MaxOutputTokens { get; init; }
}
// Asks for structured output. LlmResponse.Text then holds JSON that matches the schema.
public sealed record LlmSchema(
    [Required, RegularExpression("^[a-zA-Z0-9_-]{1,64}$")] string Name,
    [Required, StringLength(8000, MinimumLength = 2)] string Json);
public sealed record LlmResponse(string Text, string Model, bool IsMock, int InputTokens = 0, int OutputTokens = 0);
public sealed class WebSearchRequest(string query, int limit = 5)
{
    [Required, StringLength(500, MinimumLength = 1)] public string Query { get; init; } = query;
    [Range(1, 10)] public int Limit { get; init; } = limit;
}
public sealed record WebSearchHit(string Title, string Url, string Snippet, DateTimeOffset? PublishedAt, bool IsMock);
public sealed record WebSearchResponse(IReadOnlyList<WebSearchHit> Hits);

