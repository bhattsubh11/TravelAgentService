using CoupleTravel.Contracts;
namespace CoupleTravel.ExternalGateway.Providers;

public interface ILlmProvider { Task<LlmResponse> GenerateAsync(LlmRequest request, CancellationToken ct); }
public interface IWebSearchProvider { Task<WebSearchResponse> SearchAsync(WebSearchRequest request, CancellationToken ct); }
public interface IExternalContentProvider { Task<string> ExtractAsync(Uri permittedUri, CancellationToken ct); }
public sealed class DisabledContentProvider : IExternalContentProvider
{
    public Task<string> ExtractAsync(Uri permittedUri, CancellationToken ct) => throw new NotSupportedException("Content extraction requires a provider with explicit extraction permissions.");
}
public sealed class ProviderFailure(int status, TimeSpan? retryAfter = null) : Exception("provider_failure")
{
    public int Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

