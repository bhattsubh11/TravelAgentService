using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Providers;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.AspNetCore.Mvc;
namespace CoupleTravel.ExternalGateway.Controllers;

[ApiController, Route("internal/v1")]
public sealed class ProvidersController(ILlmProvider llm, IWebSearchProvider search, ProviderExecutor executor) : ControllerBase
{
    [HttpPost("llm/generate")]
    public Task<LlmResponse> Generate(LlmRequest request, CancellationToken ct) =>
        executor.ExecuteAsync(ProviderKind.OpenAI, token => llm.GenerateAsync(request, token), ct);
    [HttpPost("search/web")]
    public Task<WebSearchResponse> Search(WebSearchRequest request, CancellationToken ct) =>
        executor.ExecuteAsync(ProviderKind.WebSearch, token => search.SearchAsync(request, token), ct);
}

