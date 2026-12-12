using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.ExternalGateway.Services;

public sealed class OpenAiOptions
{
    [RegularExpression("^(Mock|OpenAI)$")] public string Mode { get; init; } = "Mock";
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "";
}
public sealed class SearchOptions
{
    [RegularExpression("^(Mock|Tavily)$")] public string Mode { get; init; } = "Mock";
    public string ApiKey { get; init; } = "";
    [Range(0, 1000)] public int MockDelayMilliseconds { get; init; } = 20;
}
public sealed class ExternalConcurrency
{
    [Range(1, 50)] public int MaxConcurrentOpenAIRequests { get; init; } = 3;
    [Range(1, 50)] public int MaxConcurrentWebSearchRequests { get; init; } = 5;
}
public sealed class ProviderPolicyOptions
{
    [Range(1, 300)] public int TimeoutSeconds { get; init; } = 25;
    [Range(1, 300)] public int OpenAITimeoutSeconds { get; init; } = 60;
    [Range(0, 3)] public int MaxRetries { get; init; } = 2;
    [Range(1, 60)] public int MaxRetryDelaySeconds { get; init; } = 10;
}

