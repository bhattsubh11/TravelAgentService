using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using CoupleTravel.AgentService.Application;
using CoupleTravel.Common;
using Microsoft.Extensions.Options;
namespace CoupleTravel.AgentService.Harness;

public sealed record ToolMetadata(string Name, string Description, Type InputType, Type OutputType, bool UsesAi = false);
public interface IAgentTool { ToolMetadata Metadata { get; } }
public interface IAgentTool<in TInput, TOutput> : IAgentTool
{
    Task<TOutput> InvokeAsync(TInput input, CancellationToken ct);
}
public sealed class ToolFailureException(string code) : Exception(code) { public string Code { get; } = code; }
public sealed class AgentToolHarness : IDisposable
{
    private readonly Dictionary<string, IAgentTool> tools;
    private readonly ToolOptions options;
    private readonly SemaphoreSlim concurrency;
    private readonly ILogger<AgentToolHarness> logger;
    private int invocations;
    public AgentToolHarness(IEnumerable<IAgentTool> registered, IOptions<ToolOptions> limits,
        IOptions<AgentConcurrency> fanout, ILogger<AgentToolHarness> log)
    {
        tools = registered.ToDictionary(t => t.Metadata.Name, StringComparer.Ordinal);
        options = limits.Value; logger = log;
        concurrency = new(fanout.Value.MaxParallelAgentsPerJob);
    }
    public IReadOnlyList<ToolMetadata> Tools => tools.Values.Select(t => t.Metadata).ToList();
    public async Task<TOutput> InvokeAsync<TInput, TOutput>(string name, TInput input, CancellationToken ct) where TInput : notnull
    {
        Validator.ValidateObject(input, new ValidationContext(input), true);
        if (!tools.TryGetValue(name, out var tool) || tool is not IAgentTool<TInput, TOutput> typed)
            throw new ToolFailureException("tool_contract_mismatch");
        if (Interlocked.Increment(ref invocations) > options.MaxInvocationsPerJob) throw new ToolFailureException("tool_limit");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(tool.Metadata.UsesAi ? options.AiTimeoutSeconds : options.TimeoutSeconds));
        var acquired = false;
        var started = Stopwatch.GetTimestamp();
        using var activity = Telemetry.Activities.StartActivity("tool." + name);
        try
        {
            await concurrency.WaitAsync(timeout.Token); acquired = true;
            var result = await typed.InvokeAsync(input, timeout.Token);
            return result is null ? throw new ToolFailureException("empty_tool_result") : result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { activity?.SetStatus(ActivityStatusCode.Error, "timeout"); throw new ToolFailureException("tool_timeout"); }
        catch (HttpRequestException)
        { activity?.SetStatus(ActivityStatusCode.Error, "provider_unavailable"); throw new ToolFailureException("provider_unavailable"); }
        finally
        {
            Telemetry.ToolDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds, new KeyValuePair<string, object?>("tool", name));
            logger.LogInformation("Tool {ToolName} invocation finished", name);
            if (acquired) concurrency.Release();
        }
    }
    public void Dispose() => concurrency.Dispose();
}

