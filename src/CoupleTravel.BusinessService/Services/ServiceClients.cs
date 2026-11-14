using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
namespace CoupleTravel.BusinessService.Services;

public abstract class ServiceClient(HttpClient http)
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    protected async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct, bool retry = true)
    {
        async Task<T> Send(CancellationToken token)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body, options: Json);
            using var response = await http.SendAsync(request, token);
            if (response.StatusCode == HttpStatusCode.NoContent) return default!;
            if ((int)response.StatusCode >= 500) throw new HttpRequestException("Downstream unavailable", null, response.StatusCode);
            if (!response.IsSuccessStatusCode) throw new ApiException((int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Conflict ? "job_conflict" : response.StatusCode == HttpStatusCode.NotFound ? "job_not_found" : "downstream_rejected");
            if (typeof(T) == typeof(bool)) return (T)(object)true;
            return (await response.Content.ReadFromJsonAsync<T>(Json, token))!;
        }
        return retry ? await SafeRetry.ExecuteAsync(Send, ct) : await Send(ct);
    }
}
public sealed class DatabaseServiceClient(HttpClient http) : ServiceClient(http), IDatabaseServiceClient
{
    private const string Root = "internal/v1/jobs";
    public Task<JobView> CreateAsync(CreateJob r, CancellationToken ct) => SendAsync<JobView>(HttpMethod.Post, Root, r, ct);
    public Task<JobView> GetAsync(Guid id, CancellationToken ct) => SendAsync<JobView>(HttpMethod.Get, $"{Root}/{id}", null, ct);
    public Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct) => SendAsync<ResearchResults>(HttpMethod.Get, $"{Root}/{id}/results", null, ct);
    public async Task CancelAsync(Guid id, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Post, $"{Root}/{id}/cancel", null, ct);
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

