using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.Contracts;

// WaitingForCollection: the job waits while the content of its country is collected. Most jobs do not pass it.
public enum JobStatus { Queued, PreparingResearch, WaitingForCollection, DiscoveringDestinations, CollectingSources, EvaluatingSources, RankingDestinations, Completed, Failed, Cancelled }

public sealed record ResearchRequest : IValidatableObject
{
    [Required, RegularExpression("^[A-Z]{2}$", ErrorMessage = "Country must be a two-letter uppercase ISO 3166-1 alpha-2 code.")] public string Country { get; init; } = "";
    [StringLength(120, MinimumLength = 2)] public string? Destination { get; init; }
    [Range(typeof(decimal), "1", "100000000")] public decimal Budget { get; init; }
    [Required, RegularExpression("^[A-Z]{3}$")] public string Currency { get; init; } = "USD";
    [Range(1, 90)] public int DurationDays { get; init; }
    // The budget covers all travellers.
    [Range(1, 20)] public int Travellers { get; init; } = 1;
    public DateOnly? DepartureDate { get; init; }
    [StringLength(120)] public string? Origin { get; init; }
    [Required, MinLength(1), MaxLength(20)] public string[] Preferences { get; init; } = [];
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Preferences is not null && Preferences.Any(p => p is null || !TravelTopics.IsName(p)))
            yield return new($"Each preference must be one of: {string.Join(", ", TravelTopics.Names)}.", [nameof(Preferences)]);
        if (Destination is not null && string.IsNullOrWhiteSpace(Destination)) yield return new("Destination must not be blank.", [nameof(Destination)]);
        if (DepartureDate is { } date && date < DateOnly.FromDateTime(DateTime.UtcNow.Date)) yield return new("DepartureDate must not be in the past.", [nameof(DepartureDate)]);
    }
}

public sealed record JobView(Guid JobId, ResearchRequest Request, JobStatus Status, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, string CorrelationId, int Attempt, string? ErrorCode, IReadOnlyList<StageView> Stages);
public sealed record StageView(JobStatus Status, DateTimeOffset At, int Attempt);
public sealed record JobAccepted(Guid JobId, JobStatus Status, string StatusUrl, string ResultsUrl);
public sealed record CreateJob(ResearchRequest Request, string CorrelationId, Guid IdempotencyKey);
public sealed record ClaimJob(string WorkerId, int LeaseSeconds);
public sealed record JobLease(JobView Job, Guid LeaseToken);
public sealed record LeaseCommand(Guid LeaseToken, int LeaseSeconds = 60);
public sealed record TransitionCommand(Guid LeaseToken, JobStatus Status, string? ErrorCode = null);
public sealed record SourceScores(double Preference, double Quality, double Credibility, double Freshness, double Budget);
// Season is neutral (0.5) when no departure date is supplied or when stored data predates the field.
public sealed record DestinationScores(double Budget, double Romance, double Preferences, double Convenience, double Confidence, double Season = 0.5);
[System.Text.Json.Serialization.JsonConverter(typeof(ExplanationConverter))]
public sealed record Explanation(string Summary, IReadOnlyList<string> Highlights, string Limitations);
public sealed record CountryInfo(string Code, string Name);
// Reads legacy results that stored the explanation as one plain string.
public sealed class ExplanationConverter : System.Text.Json.Serialization.JsonConverter<Explanation>
{
    public override Explanation Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == System.Text.Json.JsonTokenType.String) return new(reader.GetString() ?? "", [], "");
        string summary = "", limitations = "";
        List<string> highlights = [];
        if (reader.TokenType != System.Text.Json.JsonTokenType.StartObject) throw new System.Text.Json.JsonException();
        while (reader.Read() && reader.TokenType != System.Text.Json.JsonTokenType.EndObject)
        {
            var name = reader.GetString() ?? "";
            reader.Read();
            if (name.Equals("summary", StringComparison.OrdinalIgnoreCase)) summary = reader.GetString() ?? "";
            else if (name.Equals("limitations", StringComparison.OrdinalIgnoreCase)) limitations = reader.GetString() ?? "";
            else if (name.Equals("highlights", StringComparison.OrdinalIgnoreCase)) highlights = System.Text.Json.JsonSerializer.Deserialize<List<string>>(ref reader, options) ?? [];
            else reader.Skip();
        }
        return new(summary, highlights, limitations);
    }
    public override void Write(System.Text.Json.Utf8JsonWriter writer, Explanation value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("summary", value.Summary);
        writer.WritePropertyName("highlights");
        System.Text.Json.JsonSerializer.Serialize(writer, value.Highlights, options);
        writer.WriteString("limitations", value.Limitations);
        writer.WriteEndObject();
    }
}
public sealed record SourceEvidence(Guid Id, string Destination, string Title, string Url, string Summary,
    DateTimeOffset RetrievedAt, bool IsMock, SourceScores Scores, double RelevanceScore = 0);
public sealed record CandidateDestination(string Name, decimal? EstimatedCost, string Currency,
    DestinationScores Scores, IReadOnlyList<Guid> EvidenceIds, bool IsMock);
public sealed record RankedDestination(int Rank, string Name, decimal? EstimatedCost, string Currency,
    double Score, DestinationScores Components, Explanation Explanation, IReadOnlyList<SourceEvidence> Evidence, bool IsMock);
public sealed record ResearchResults(Guid JobId, IReadOnlyList<RankedDestination> Destinations, IReadOnlyList<string> Warnings, bool IsMock);
public sealed record EvidenceCommand(Guid LeaseToken, IReadOnlyList<SourceEvidence> Sources, IReadOnlyList<CandidateDestination> Candidates);
public sealed record CompleteCommand(Guid LeaseToken, ResearchResults Results);
public sealed record QueueInfo(int Queued, int Active);

