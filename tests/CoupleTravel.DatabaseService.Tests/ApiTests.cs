using System.Net;
using System.Net.Http.Json;
using CoupleTravel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;
namespace CoupleTravel.DatabaseService.Tests;

[Collection("Postgres")]
public sealed class ApiTests
{
    [PostgresFact]
    public async Task InternalApiPersistsRetrievesAndCancelsJobs()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Travel"] = Environment.GetEnvironmentVariable("COUPLETRAVEL_TEST_POSTGRES")
            })));
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        var request = new ResearchRequest { Country = "ID", Destination = "Bali", Budget = 1000, DurationDays = 5, Preferences = ["beach"] };
        var response = await client.PostAsJsonAsync("/internal/v1/jobs", new CreateJob(request, "api-test", Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var job = (await response.Content.ReadFromJsonAsync<JobView>(json))!;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/internal/v1/jobs/{job.JobId}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/internal/v1/jobs/claim", new ClaimJob("worker", 0))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/internal/v1/jobs/{job.JobId}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/internal/v1/jobs/{job.JobId}/results")).StatusCode);
    }
}

