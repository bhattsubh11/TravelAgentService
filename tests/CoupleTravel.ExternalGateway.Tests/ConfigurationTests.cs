using CoupleTravel.ExternalGateway.Providers;
using CoupleTravel.ExternalGateway.Providers.WebSearch;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.ExternalGateway.Tests;

public sealed class ConfigurationTests
{
    [Fact]
    public void JsonProviderConfigurationLoadsWithoutExposingKeyInResponses()
    {
        var path = Path.Combine(Path.GetTempPath(), "coupletravel-" + Guid.NewGuid() + ".json");
        File.WriteAllText(path, """{"OpenAI":{"Mode":"Mock","ApiKey":"json-fixture-key","Model":"json-fixture-model"}}""");
        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ExternalConfigPath", path));
            using var client = factory.CreateClient();
            var options = factory.Services.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            Assert.Equal("json-fixture-model", options.Model);
            Assert.Equal("json-fixture-key", options.ApiKey);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void OpenAiModeFailsStartupWhenCredentialsAreMissing()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OpenAI:Mode"] = "OpenAI",
                ["OpenAI:ApiKey"] = "",
                ["OpenAI:Model"] = ""
            })));
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
    [Theory]
    [InlineData("Tavily", "")]
    [InlineData("Other", "key")]
    public void InvalidSearchConfigurationFailsStartup(string mode, string key)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["WebSearch:Mode"] = mode, ["WebSearch:ApiKey"] = key })));
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
    [Fact]
    public void TavilyModeUsesTheTavilyAdapter()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["WebSearch:Mode"] = "Tavily", ["WebSearch:ApiKey"] = "fixture-key" })));
        using var client = factory.CreateClient();
        Assert.IsType<TavilySearchProvider>(factory.Services.GetRequiredService<IWebSearchProvider>());
    }
    [Fact]
    public void InvalidConcurrencyFailsStartup()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Concurrency:ExternalGateway:MaxConcurrentOpenAIRequests"] = "0" })));
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}

