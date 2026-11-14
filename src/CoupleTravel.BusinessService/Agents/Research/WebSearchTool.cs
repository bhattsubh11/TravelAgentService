using CoupleTravel.Contracts;
using CoupleTravel.BusinessService.Application;
using CoupleTravel.BusinessService.Agents.Harness;
namespace CoupleTravel.BusinessService.Agents.Research;

public sealed class WebResearchService(IExternalGatewayClient external) : IWebResearchService
{
    public Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct) => external.SearchAsync(request, ct);
}
public sealed class WebSearchTool(IWebResearchService research) : IAgentTool<WebSearchRequest, WebSearchResponse>
{
    public ToolMetadata Metadata { get; } = new("web.search", "Search through the configured provider; no crawling or arbitrary URL fetch.", typeof(WebSearchRequest), typeof(WebSearchResponse));
    public Task<WebSearchResponse> InvokeAsync(WebSearchRequest input, CancellationToken ct) => research.SearchAsync(input, ct);
}

