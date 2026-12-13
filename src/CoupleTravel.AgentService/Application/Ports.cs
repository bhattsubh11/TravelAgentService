using CoupleTravel.Contracts;
namespace CoupleTravel.AgentService.Application;

public interface ITravelAgentOrchestrator { Task ExecuteAsync(JobLease lease, CancellationToken ct); }
// Throws RequestRejectedException or GatekeeperUnavailableException. Both stop the job.
public interface IGatekeeperAgent
{
    Task CheckAsync(Guid jobId, ResearchRequest request, CancellationToken ct);
    // These return the texts that pass. They throw when the AI gives no usable answer.
    Task<IReadOnlyList<StoredItem>> CheckPagesAsync(Guid runId, IReadOnlyList<StoredItem> pages, CancellationToken ct);
    Task<IReadOnlyList<string>> CheckQuestionsAsync(Guid runId, IReadOnlyList<string> questions, CancellationToken ct);
}
public sealed class RequestRejectedException(string reason) : Exception("request_rejected") { public string Reason { get; } = reason; }
public sealed class GatekeeperUnavailableException() : Exception("gatekeeper_unavailable");
// The stored content has no place that fits the request. NoContent: nothing is stored for the country.
public sealed class TooLittleContentException(bool noContent = false) : Exception("too_little_content") { public bool NoContent { get; } = noContent; }
// The country has no stored content, and it could not be collected. Code is the job error code.
public sealed class CountryUnavailableException(string code) : Exception(code) { public string Code { get; } = code; }
public interface ICountryData
{
    // Returns when the stored content of the country can be ranked. onWait runs before a wait for a collection.
    // Null: the content is new enough. Else: the reason why it could not be collected again.
    Task<string?> EnsureAsync(string country, Func<Task> onWait, CancellationToken ct);
}
// Name is shown to the user. SearchName goes into search queries and never holds user free text.
public sealed record Place(string Name, string SearchName);
public interface IResearchAgent
{
    Task<IReadOnlyList<Place>> DiscoverAsync(ResearchRequest request, CancellationToken ct);
    Task<ResearchBatch> CollectAsync(ResearchRequest request, IReadOnlyList<Place> destinations, CancellationToken ct);
}
public sealed record ResearchBatch(IReadOnlyList<SourceEvidence> Sources, IReadOnlyList<CandidateDestination> Candidates, IReadOnlyList<string> Warnings);
public interface IRankingAgent
{
    ResearchBatch RankSources(ResearchBatch batch);
    ResearchResults RankDestinations(Guid jobId, ResearchBatch batch);
}
public interface IWebResearchService { Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct); }
public interface IDestinationRankingService
{
    double SourceScore(SourceScores scores);
    double DestinationScore(DestinationScores scores);
}
public interface IExternalGatewayClient
{
    Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct);
    Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct);
}
public interface ICollectionStore
{
    // Null when a weekly run is not due, or when another run is active.
    Task<CollectionLease?> StartAsync(StartCollectionRun request, CancellationToken ct);
    Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems request, CancellationToken ct);
    Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun request, CancellationToken ct);
    Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct);
    Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes request, CancellationToken ct);
    Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct);
    Task<CountryContent> ContentAsync(string country, CancellationToken ct);
    // Fresh, or the lease of a new on-demand run, or the reason why no run starts.
    Task<CountryDataPlan> CountryDataAsync(CountryDataRequest request, CancellationToken ct);
}
// The monthly count of web searches. The Database Service stores it.
public interface ISearchBudget
{
    Task<SearchReservation> ReserveAsync(CancellationToken ct);
    Task ReleaseAsync(CancellationToken ct);
}
// Worker calls only. The Business Service owns the public job calls.
public interface IDatabaseServiceClient
{
    Task<JobLease?> ClaimAsync(ClaimJob request, CancellationToken ct);
    Task RenewAsync(Guid id, LeaseCommand request, CancellationToken ct);
    Task TransitionAsync(Guid id, TransitionCommand request, CancellationToken ct);
    Task EvidenceAsync(Guid id, EvidenceCommand request, CancellationToken ct);
    Task CompleteAsync(Guid id, CompleteCommand request, CancellationToken ct);
    Task<QueueInfo> QueueAsync(CancellationToken ct);
}
