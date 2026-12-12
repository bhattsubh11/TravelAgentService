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
public sealed class ExternalGatewayClient(HttpClient http) : ServiceClient(http), IExternalGatewayClient
{
    public Task<WebSearchResponse> SearchAsync(WebSearchRequest r, CancellationToken ct) => SendAsync<WebSearchResponse>(HttpMethod.Post, "internal/v1/search/web", r, ct, false);
    // Generation may incur cost: retries belong to the provider policy and are disabled here.
    public Task<LlmResponse> GenerateAsync(LlmRequest r, CancellationToken ct) => SendAsync<LlmResponse>(HttpMethod.Post, "internal/v1/llm/generate", r, ct, false);
}
