using System.Net;
using CoupleTravel.AgentService.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class StartupTests
{
    [Fact]
    public async Task HostResolvesTheWorkflowAndExposesNoPublicApi()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Worker:Enabled"] = "false" })));
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/countries")).StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITravelAgentOrchestrator>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDatabaseServiceClient>());
    }
}
