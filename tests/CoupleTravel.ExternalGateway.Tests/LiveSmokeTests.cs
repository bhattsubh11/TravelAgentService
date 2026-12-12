using System.ClientModel;
using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Providers.OpenAI;
using CoupleTravel.ExternalGateway.Providers.WebSearch;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI.Chat;
using Xunit;
namespace CoupleTravel.ExternalGateway.Tests;

public sealed class LiveProviderFactAttribute : FactAttribute
{
    public LiveProviderFactAttribute() { if (Environment.GetEnvironmentVariable("COUPLETRAVEL_LIVE_PROVIDER") != "1") Skip = "Paid smoke test requires explicit COUPLETRAVEL_LIVE_PROVIDER=1."; }
}
public sealed class LiveSearchFactAttribute : FactAttribute
{
    public LiveSearchFactAttribute() { if (Environment.GetEnvironmentVariable("COUPLETRAVEL_LIVE_SEARCH") != "1") Skip = "Live search uses one Tavily credit and requires explicit COUPLETRAVEL_LIVE_SEARCH=1."; }
}
public sealed class LiveSmokeTests
{
    [LiveSearchFact, Trait("Category", "LiveProvider")]
    public async Task TavilyReturnsRealLinks()
    {
        var key = Environment.GetEnvironmentVariable("WebSearch__ApiKey") ?? throw new InvalidOperationException("WebSearch__ApiKey required");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var http = new HttpClient();
        var provider = new TavilySearchProvider(http, Options.Create(new SearchOptions { Mode = "Tavily", ApiKey = key }),
            NullLogger<TavilySearchProvider>.Instance);
        var hits = (await provider.SearchAsync(new("Ubud travel guide"), timeout.Token)).Hits;
        Assert.NotEmpty(hits);
        Assert.All(hits, h => { Assert.False(h.IsMock); Assert.StartsWith("http", h.Url); });
    }

    [LiveProviderFact, Trait("Category", "LiveProvider")]
    public async Task ConfiguredOpenAiModelResponds()
    {
        var key = Environment.GetEnvironmentVariable("OpenAI__ApiKey") ?? throw new InvalidOperationException("OpenAI__ApiKey required");
        var model = Environment.GetEnvironmentVariable("OpenAI__Model") ?? throw new InvalidOperationException("OpenAI__Model required");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var provider = new OpenAiProvider(new ChatClient(model, new ApiKeyCredential(key)),
            Options.Create(new OpenAiOptions { Mode = "OpenAI", ApiKey = key, Model = model }));
        Assert.False(string.IsNullOrWhiteSpace((await provider.GenerateAsync(new LlmRequest("Reply with OK."), timeout.Token)).Text));
    }
}

