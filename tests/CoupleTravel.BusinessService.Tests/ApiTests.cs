using System.Net;
using System.Net.Http.Json;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
namespace CoupleTravel.BusinessService.Tests;

public sealed class ApiTests
{
    private sealed class FakeDatabase : IDatabaseServiceClient
    {
        public int Created;
        public Task<JobView> CreateAsync(CreateJob r, CancellationToken ct) { Created++; return Task.FromResult(new JobView(Guid.NewGuid(), r.Request, JobStatus.Queued, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, r.CorrelationId, 0, null, [])); }
        public Task<JobView> GetAsync(Guid id, CancellationToken ct) => throw new CoupleTravel.Common.ApiException(404, "job_not_found");
        public Task<ResearchResults> ResultsAsync(Guid id, CancellationToken ct) => throw new CoupleTravel.Common.ApiException(409, "results_not_ready");
        public Task CancelAsync(Guid id, CancellationToken ct) => Task.CompletedTask;
        public Task<JobLease?> ClaimAsync(ClaimJob r, CancellationToken ct) => throw new NotSupportedException();
        public Task RenewAsync(Guid id, LeaseCommand r, CancellationToken ct) => throw new NotSupportedException();
        public Task TransitionAsync(Guid id, TransitionCommand r, CancellationToken ct) => throw new NotSupportedException();
        public Task EvidenceAsync(Guid id, EvidenceCommand r, CancellationToken ct) => throw new NotSupportedException();
        public Task CompleteAsync(Guid id, CompleteCommand r, CancellationToken ct) => throw new NotSupportedException();
        public Task<QueueInfo> QueueAsync(CancellationToken ct) => throw new NotSupportedException();
    }
    [Fact]
    public async Task CreationReturnsAcceptedValidationAndProblemDetails()
    {
        var db = new FakeDatabase();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Worker:Enabled"] = "false" }));
            b.ConfigureServices(s => { s.RemoveAll<IDatabaseServiceClient>(); s.AddSingleton<IDatabaseServiceClient>(db); });
        });
        using var client = factory.CreateClient();
        var bad = await client.PostAsJsonAsync("/api/v1/research/jobs", new { destination = "Bali", budget = -1, durationDays = 0, preferences = new[] { "" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(0, db.Created);
        var valid = new ResearchRequest { Destination = "Bali", Budget = 2000, DurationDays = 7, Preferences = ["beaches"] };
        var accepted = await client.PostAsJsonAsync("/api/v1/research/jobs", valid);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.NotNull(accepted.Headers.Location);
        Assert.Equal(1, db.Created);
        var missing = await client.GetAsync($"/api/v1/research/jobs/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("correlationId", await missing.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/api/v1/research/jobs/{Guid.NewGuid()}/results")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/v1/research/jobs/{Guid.NewGuid()}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}

