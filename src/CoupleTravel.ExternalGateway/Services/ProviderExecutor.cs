using System.Diagnostics;
using CoupleTravel.Common;
using CoupleTravel.ExternalGateway.Providers;
using Microsoft.Extensions.Options;
namespace CoupleTravel.ExternalGateway.Services;

public enum ProviderKind { OpenAI, WebSearch }
public sealed class ProviderExecutor(IOptions<ExternalConcurrency> concurrency, IOptions<ProviderPolicyOptions> policy) : IDisposable
{
    private readonly SemaphoreSlim llm = new(concurrency.Value.MaxConcurrentOpenAIRequests);
    private readonly SemaphoreSlim search = new(concurrency.Value.MaxConcurrentWebSearchRequests);
    public async Task<T> ExecuteAsync<T>(ProviderKind kind, Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        var gate = kind == ProviderKind.OpenAI ? llm : search;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(kind == ProviderKind.OpenAI ? policy.Value.OpenAITimeoutSeconds : policy.Value.TimeoutSeconds));
        var acquired = false;
        using var activity = Telemetry.Activities.StartActivity("provider." + kind);
        try
        {
            await gate.WaitAsync(timeout.Token); acquired = true;
            for (var attempt = 0; ; attempt++)
            {
                try { return await operation(timeout.Token); }
                catch (ProviderFailure e) when (attempt < policy.Value.MaxRetries &&
                    (e.Status == 429 || kind == ProviderKind.WebSearch && e.Status is 502 or 503 or 504))
                {
                    var delay = e.RetryAfter ?? TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt));
                    // Never retry sooner than Retry-After. Large waits fail back to caller.
                    if (delay > TimeSpan.FromSeconds(policy.Value.MaxRetryDelaySeconds)) throw new ApiException(429, "provider_throttled");
                    Telemetry.Retries.Add(1, new KeyValuePair<string, object?>("provider", kind.ToString()));
                    await Task.Delay(delay + TimeSpan.FromMilliseconds(Random.Shared.Next(25, 100)), timeout.Token);
                }
            }
        }
        catch (ProviderFailure e)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "provider_error");
            throw new ApiException(e.Status == 429 ? 429 : 502, e.Status == 429 ? "provider_throttled" : "provider_error");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { activity?.SetStatus(ActivityStatusCode.Error, "timeout"); throw new ApiException(504, "provider_timeout"); }
        finally { if (acquired) gate.Release(); }
    }
    public void Dispose() { llm.Dispose(); search.Dispose(); }
}

