using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace CoupleTravel.Gateway.Tests;

public sealed class GatewayTests
{
    [Fact]
    public async Task ProxyPreservesMethodBodyStatusAndCorrelationAndRejectsInternalRoutes()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var downstream = builder.Build();
        downstream.MapPost("/api/v1/research/jobs", async context =>
        {
            Assert.Equal("test-id", context.Request.Headers["X-Correlation-ID"]);
            Assert.Contains("bali", await new StreamReader(context.Request.Body).ReadToEndAsync());
            context.Response.StatusCode = 202;
            await context.Response.WriteAsJsonAsync(new { jobId = "fixture" });
        });
        downstream.MapGet("/api/v1/research/jobs/missing", () => Results.Problem(statusCode: 404, title: "job_not_found"));
        downstream.MapGet("/api/v1/countries", () => Results.Json(new[] { new { code = "ID", name = "Indonesia" } }));
        downstream.MapGet("/openapi/v1.json", () => Results.Json(new { openapi = "3.1.0" }));
        await downstream.StartAsync();
        var address = downstream.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["ReverseProxy:Clusters:business:Destinations:primary:Address"] = address })));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "test-id");
        var response = await client.PostAsJsonAsync("/api/v1/research/jobs", new { destination = "bali" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("test-id", response.Headers.GetValues("X-Correlation-ID").Single());
        Assert.Contains("fixture", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/research/jobs/missing")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/internal/v1/jobs/claim", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/countries")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/openapi.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        await downstream.StopAsync();
    }
    [Fact]
    public async Task PublicRouteIsRateLimited()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var downstream = builder.Build();
        downstream.MapGet("/api/v1/research/jobs/none", () => Results.Ok());
        await downstream.StartAsync();
        var address = downstream.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["ReverseProxy:Clusters:business:Destinations:primary:Address"] = address })));
        using var client = factory.CreateClient();
        HttpResponseMessage? response = null;
        for (var i = 0; i < 61; i++)
        {
            response?.Dispose(); response = await client.GetAsync("/api/v1/research/jobs/none");
        }
        using (response) Assert.Equal(HttpStatusCode.TooManyRequests, response!.StatusCode);
        await downstream.StopAsync();
    }
}

