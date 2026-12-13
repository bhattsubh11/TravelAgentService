using System.ComponentModel.DataAnnotations;
using CoupleTravel.AgentService.Harness;
using CoupleTravel.AgentService.Agents;
using CoupleTravel.AgentService.Application;
using CoupleTravel.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
namespace CoupleTravel.AgentService.Tests;

public sealed class HarnessTests
{
    private sealed class SearchTool : IAgentTool<WebSearchRequest, WebSearchResponse>
    {
        public ToolMetadata Metadata => new("web.search", "test", typeof(WebSearchRequest), typeof(WebSearchResponse));
        public int Active, Peak;
        public async Task<WebSearchResponse> InvokeAsync(WebSearchRequest input, CancellationToken ct)
        {
            var current = Interlocked.Increment(ref Active);
            int old; do { old = Peak; if (old >= current) break; } while (Interlocked.CompareExchange(ref Peak, current, old) != old);
            try { await Task.Delay(60, ct); return new([new("fixture", $"https://example.com/{Uri.EscapeDataString(input.Query)}", "fixture", null, true)]); }
            finally { Interlocked.Decrement(ref Active); }
        }
    }
    private static AgentToolHarness Harness(SearchTool tool, int limit = 100) => new([tool], Options.Create(new ToolOptions { MaxInvocationsPerJob = limit }),
        Options.Create(new AgentConcurrency { MaxParallelAgentsPerJob = 2 }), NullLogger<AgentToolHarness>.Instance);
    [Fact]
    public async Task ContractsAndInvocationLimitsAreEnforced()
    {
        var harness = Harness(new(), 1);
        await Assert.ThrowsAsync<ValidationException>(() => harness.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search", new("", 0), default));
        await Assert.ThrowsAsync<ToolFailureException>(() => harness.InvokeAsync<WebSearchRequest, LlmResponse>("web.search", new("a"), default));
        await harness.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search", new("a"), default);
        var error = await Assert.ThrowsAsync<ToolFailureException>(() => harness.InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search", new("a"), default));
        Assert.Equal("tool_limit", error.Code);
    }
    [Fact]
    public async Task ParallelDestinationResearchIsBoundedAndAggregated()
    {
        var tool = new SearchTool();
        var agent = new MockResearchAgent(Harness(tool), Options.Create(new AgentConcurrency { MaxParallelDestinationsPerJob = 4 }),
            Options.Create(new CollectionOptions()));
        var request = new ResearchRequest { Country = "ID", Destination = "Bali", Budget = 2000, DurationDays = 5, Preferences = ["beach"] };
        var batch = await agent.CollectAsync(request, await agent.DiscoverAsync(request, default), default);
        Assert.Equal(4, batch.Candidates.Count);
        Assert.Equal(2, tool.Peak);
        Assert.Equal(0, tool.Active);
    }
    [Fact]
    public async Task CancellationReachesTools()
    {
        var tool = new SearchTool();
        using var cancel = new CancellationTokenSource(10);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Harness(tool).InvokeAsync<WebSearchRequest, WebSearchResponse>("web.search", new("a"), cancel.Token));
        Assert.Equal(0, tool.Active);
    }
}

