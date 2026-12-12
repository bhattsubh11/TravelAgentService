using System.ComponentModel.DataAnnotations;
namespace CoupleTravel.AgentService.Application;

public sealed class AgentConcurrency
{
    [Range(1, 32)] public int MaxConcurrentResearchJobs { get; init; } = 4;
    [Range(1, 16)] public int MaxParallelAgentsPerJob { get; init; } = 3;
    [Range(1, 20)] public int MaxParallelDestinationsPerJob { get; init; } = 4;
}
public sealed class WorkerOptions
{
    public bool Enabled { get; init; } = true;
    [Range(10, 300)] public int LeaseSeconds { get; init; } = 60;
    [Range(1, 60)] public int RenewSeconds { get; init; } = 15;
    [Range(1, 3600)] public int JobTimeoutSeconds { get; init; } = 300;
    [Range(10, 10000)] public int PollMilliseconds { get; init; } = 1000;
}
public sealed class ToolOptions
{
    [Range(1, 300)] public int TimeoutSeconds { get; init; } = 30;
    [Range(1, 300)] public int AiTimeoutSeconds { get; init; } = 70;
    [Range(1, 1000)] public int MaxInvocationsPerJob { get; init; } = 100;
}

