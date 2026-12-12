using CoupleTravel.Contracts;
namespace CoupleTravel.AgentService.Application;

public interface ITravelAgentOrchestrator { Task ExecuteAsync(JobLease lease, CancellationToken ct); }
public interface IResearchAgent
{
    Task<IReadOnlyList<string>> DiscoverAsync(ResearchRequest request, CancellationToken ct);
    Task<ResearchBatch> CollectAsync(ResearchRequest request, IReadOnlyList<string> destinations, CancellationToken ct);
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
