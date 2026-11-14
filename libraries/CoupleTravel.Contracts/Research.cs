using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.Contracts;

public enum JobStatus { Queued, PreparingResearch, DiscoveringDestinations, CollectingSources, EvaluatingSources, RankingDestinations, Completed, Failed, Cancelled }

public sealed record ResearchRequest : IValidatableObject
{
    [Required, StringLength(120, MinimumLength = 2)] public string Destination { get; init; } = "";
    [Range(typeof(decimal), "1", "100000000")] public decimal Budget { get; init; }
    [Required, RegularExpression("^[A-Z]{3}$")] public string Currency { get; init; } = "USD";
    [Range(1, 90)] public int DurationDays { get; init; }
    [StringLength(120)] public string? Origin { get; init; }
    [Required, MinLength(1), MaxLength(20)] public string[] Preferences { get; init; } = [];
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Preferences is not null && Preferences.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > 100))
            yield return new("Preferences must contain nonempty strings of at most 100 characters.", [nameof(Preferences)]);
        if (string.IsNullOrWhiteSpace(Destination)) yield return new("Destination is required.", [nameof(Destination)]);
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
public sealed record DestinationScores(double Budget, double Romance, double Preferences, double Convenience, double Confidence);
public sealed record SourceEvidence(Guid Id, string Destination, string Title, string Url, string Summary,
    DateTimeOffset RetrievedAt, bool IsMock, SourceScores Scores, double RelevanceScore = 0);
public sealed record CandidateDestination(string Name, decimal? EstimatedCost, string Currency,
    DestinationScores Scores, IReadOnlyList<Guid> EvidenceIds, bool IsMock);
public sealed record RankedDestination(int Rank, string Name, decimal? EstimatedCost, string Currency,
    double Score, DestinationScores Components, string Explanation, IReadOnlyList<SourceEvidence> Evidence, bool IsMock);
public sealed record ResearchResults(Guid JobId, IReadOnlyList<RankedDestination> Destinations, IReadOnlyList<string> Warnings, bool IsMock);
public sealed record EvidenceCommand(Guid LeaseToken, IReadOnlyList<SourceEvidence> Sources, IReadOnlyList<CandidateDestination> Candidates);
public sealed record CompleteCommand(Guid LeaseToken, ResearchResults Results);
public sealed record QueueInfo(int Queued, int Active);

