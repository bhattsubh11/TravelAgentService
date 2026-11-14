using System.Security.Cryptography;
using System.Text;
using CoupleTravel.Contracts;
using CoupleTravel.ExternalGateway.Services;
using Microsoft.Extensions.Options;
namespace CoupleTravel.ExternalGateway.Providers.WebSearch;

public sealed class MockWebSearchProvider(IOptions<SearchOptions> options) : IWebSearchProvider
{
    public async Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct)
    {
        await Task.Delay(options.Value.MockDelayMilliseconds, ct);
        var fixture = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Query)))[..12].ToLowerInvariant();
        return new(Enumerable.Range(1, Math.Min(request.Limit, 3)).Select(i => new WebSearchHit(
            $"MOCK fixture {i}: {request.Query}", $"https://example.com/coupletravel-mock/{fixture}/{i}",
            "Synthetic travel blog/vlog evidence for integration testing. This is not a real source or verified advice.", null, true)).ToList());
    }
}

