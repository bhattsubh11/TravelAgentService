using System.Net;
using System.Net.Http.Json;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
    }
    [Fact]
    public async Task CreationReturnsAcceptedValidationAndProblemDetails()
    {
        var db = new FakeDatabase();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureServices(s => { s.RemoveAll<IDatabaseServiceClient>(); s.AddSingleton<IDatabaseServiceClient>(db); });
        });
        using var client = factory.CreateClient();
        var bad = await client.PostAsJsonAsync("/api/v1/research/jobs", new { destination = "Bali", budget = -1, durationDays = 0, preferences = new[] { "" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(0, db.Created);
        var unsupported = await client.PostAsJsonAsync("/api/v1/research/jobs", new ResearchRequest { Country = "ZZ", Budget = 2000, DurationDays = 7, Preferences = ["beaches"] });
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        Assert.Contains("Country not supported", await unsupported.Content.ReadAsStringAsync());
        var past = await client.PostAsJsonAsync("/api/v1/research/jobs", new ResearchRequest { Country = "ID", Budget = 2000, DurationDays = 7, DepartureDate = new(2020, 1, 1), Preferences = ["beaches"] });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Equal(0, db.Created);
        // A preference must be a fixed topic, and the traveller count has limits.
        var freeText = await client.PostAsJsonAsync("/api/v1/research/jobs", new ResearchRequest { Country = "ID", Budget = 2000, DurationDays = 7, Preferences = ["sunsets"] });
        Assert.Equal(HttpStatusCode.BadRequest, freeText.StatusCode);
        Assert.Contains("Preferences", await freeText.Content.ReadAsStringAsync());
        var crowd = await client.PostAsJsonAsync("/api/v1/research/jobs", new ResearchRequest { Country = "ID", Budget = 2000, DurationDays = 7, Travellers = 21, Preferences = ["beach"] });
        Assert.Equal(HttpStatusCode.BadRequest, crowd.StatusCode);
        var valid = new ResearchRequest { Country = "ID", Budget = 2000, DurationDays = 7, DepartureDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), Preferences = ["beaches"] };
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/v1/research/jobs", valid with { Destination = "Bali" })).StatusCode);
        db.Created = 0;
        var accepted = await client.PostAsJsonAsync("/api/v1/research/jobs", valid);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.NotNull(accepted.Headers.Location);
        Assert.Equal(1, db.Created);
        var missing = await client.GetAsync($"/api/v1/research/jobs/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("correlationId", await missing.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/api/v1/research/jobs/{Guid.NewGuid()}/results")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/v1/research/jobs/{Guid.NewGuid()}/cancel", null)).StatusCode);
        // The website gets each country that can be collected.
        var listed = await client.GetFromJsonAsync<List<CountryInfo>>("/api/v1/countries");
        Assert.Equal(40, listed!.Count);
        Assert.Contains(listed, c => c.Code == "MN" && c.Name == "Mongolia");
        Assert.DoesNotContain(listed, c => c.Code == "PK");
        var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        var openApiText = await openApiResponse.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/countries", openApiText);
        if (Environment.GetEnvironmentVariable("EXPORT_OPENAPI_PATH") is { Length: > 0 } exportPath)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(openApiText);
            var formatted = System.Text.Json.JsonSerializer.Serialize(doc.RootElement, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(exportPath, formatted);
        }
        var countries = await client.GetFromJsonAsync<CountryInfo[]>("/api/v1/countries");
        Assert.Contains(countries!, c => c.Code == "ID" && c.Name == "Indonesia");
    }
}

