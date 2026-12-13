using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;
namespace CoupleTravel.AgentService.Clients;

public sealed class DatabaseServiceClient(HttpClient http) : ServiceClient(http), IDatabaseServiceClient
{
    private const string Root = "internal/v1/jobs";
    public Task<JobLease?> ClaimAsync(ClaimJob r, CancellationToken ct) => SendAsync<JobLease?>(HttpMethod.Post, $"{Root}/claim", r, ct, false);
    public async Task RenewAsync(Guid id, LeaseCommand r, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Post, $"{Root}/{id}/lease", r, ct, false);
    public async Task TransitionAsync(Guid id, TransitionCommand r, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Post, $"{Root}/{id}/status", r, ct);
    public async Task EvidenceAsync(Guid id, EvidenceCommand r, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Put, $"{Root}/{id}/evidence", r, ct);
    public async Task CompleteAsync(Guid id, CompleteCommand r, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Put, $"{Root}/{id}/results", r, ct);
    public Task<QueueInfo> QueueAsync(CancellationToken ct) => SendAsync<QueueInfo>(HttpMethod.Get, $"{Root}/queue", null, ct);
}
// No retries: a repeated save or reservation would count a search twice.
public sealed class CollectionClient(HttpClient http) : ServiceClient(http), ICollectionStore, ISearchBudget
{
    private const string Root = "internal/v1/collection";
    public Task<CollectionLease?> StartAsync(StartCollectionRun r, CancellationToken ct) => SendAsync<CollectionLease?>(HttpMethod.Post, $"{Root}/runs", r, ct, false);
    public Task<SavedItems> SaveAsync(Guid runId, SaveCollectedItems r, CancellationToken ct) => SendAsync<SavedItems>(HttpMethod.Post, $"{Root}/runs/{runId}/items", r, ct, false);
    public Task<CollectionRunView> FinishAsync(Guid runId, FinishCollectionRun r, CancellationToken ct) => SendAsync<CollectionRunView>(HttpMethod.Post, $"{Root}/runs/{runId}/finish", r, ct, false);
    public Task<IReadOnlyList<StoredItem>> UnreadAsync(string country, int limit, CancellationToken ct) => SendAsync<IReadOnlyList<StoredItem>>(HttpMethod.Get, $"{Root}/items/unread?country={country}&limit={limit}", null, ct);
    public Task<SavedNotes> SaveNotesAsync(Guid runId, SaveNotes r, CancellationToken ct) => SendAsync<SavedNotes>(HttpMethod.Post, $"{Root}/runs/{runId}/notes", r, ct, false);
    public Task<CountryKnowledge> KnowledgeAsync(string country, CancellationToken ct) => SendAsync<CountryKnowledge>(HttpMethod.Get, $"{Root}/knowledge/{country}", null, ct);
    public Task<CountryContent> ContentAsync(string country, CancellationToken ct) => SendAsync<CountryContent>(HttpMethod.Get, $"{Root}/content/{country}", null, ct);
    public Task<CountryDataPlan> CountryDataAsync(CountryDataRequest r, CancellationToken ct) => SendAsync<CountryDataPlan>(HttpMethod.Post, $"{Root}/country-data", r, ct, !r.Start);
    public Task<SearchReservation> ReserveAsync(CancellationToken ct) => SendAsync<SearchReservation>(HttpMethod.Post, $"{Root}/searches/reserve", null, ct, false);
    public async Task ReleaseAsync(CancellationToken ct) => await SendAsync<bool>(HttpMethod.Post, $"{Root}/searches/release", null, ct, false);
}
public sealed class ExternalGatewayClient(HttpClient http) : ServiceClient(http), IExternalGatewayClient
{
    public Task<WebSearchResponse> SearchAsync(WebSearchRequest r, CancellationToken ct) => SendAsync<WebSearchResponse>(HttpMethod.Post, "internal/v1/search/web", r, ct, false);
    // Generation may incur cost: retries belong to the provider policy and are disabled here.
    public Task<LlmResponse> GenerateAsync(LlmRequest r, CancellationToken ct) => SendAsync<LlmResponse>(HttpMethod.Post, "internal/v1/llm/generate", r, ct, false);
}
