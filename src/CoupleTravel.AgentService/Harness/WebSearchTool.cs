using CoupleTravel.Contracts;
using CoupleTravel.AgentService.Application;

namespace CoupleTravel.AgentService.Harness;

// Every web search passes here, so the monthly limit covers research jobs and collection runs.
public sealed class WebResearchService(IExternalGatewayClient external, ISearchBudget budget) : IWebResearchService
{
    public async Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct)
    {
        if (!(await budget.ReserveAsync(ct)).Granted) throw new ToolFailureException("search_budget");
        var response = await external.SearchAsync(request, ct);
        // Mock searches cost nothing. A failed or empty live search stays counted.
        if (response.Hits.Count > 0 && response.Hits.All(h => h.IsMock)) await budget.ReleaseAsync(ct);
        return response;
    }
}
public sealed class WebSearchTool(IWebResearchService research) : IAgentTool<WebSearchRequest, WebSearchResponse>
{
    public ToolMetadata Metadata { get; } = new("web.search", "Search through the configured provider; no crawling or arbitrary URL fetch.", typeof(WebSearchRequest), typeof(WebSearchResponse));
    public Task<WebSearchResponse> InvokeAsync(WebSearchRequest input, CancellationToken ct) => research.SearchAsync(input, ct);
}

