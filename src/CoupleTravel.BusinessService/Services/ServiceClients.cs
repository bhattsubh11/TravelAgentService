using CoupleTravel.Common;
using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
namespace CoupleTravel.BusinessService.Services;

public sealed class DatabaseServiceClient(HttpClient http) : ServiceClient(http), IDatabaseServiceClient
{
    private const string Root = "internal/v1/jobs";
    public Task<JobView> CreateAsync(CreateJob r, CancellationToken ct) => SendAsync<JobView>(HttpMethod.Post, Root, r, ct);
    public Task<JobView> GetAsync(Guid id, CancellationToken ct) => SendAsync<JobView>(HttpMethod.Get, $"{Root}/{id}", null, ct);
    public Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct) => SendAsync<ResearchResults>(HttpMethod.Get, $"{Root}/{id}/results", null, ct);
    public async Task CancelAsync(Guid id, CancellationToken ct) => await SendAsync<bool>(HttpMethod.Post, $"{Root}/{id}/cancel", null, ct);
}
